const {test} = require('node:test');
const assert = require('node:assert/strict');
const {join} = require('node:path');
let chromium;
try { ({chromium} = require(process.env.PLAYWRIGHT_PATH || 'playwright')); } catch {}
const base = join(__dirname, '../../src/Pmvni.Imoveis/Visor');

// O Editor envia dimensões em DIPs, incluindo a moldura de um pixel do WebView.
// Só há formas sintéticas nestes testes. Nenhum serviço de mapas é consultado.
const pontos = ['Praça das Flores','Parque do Lago','Praça das Acácias','Jardim Municipal','Parque das Águas'].map((nome,i)=>({
    id:'exemplo-'+i,nome,categoria:'praca',bairro:'Exemplo',prioridade:1,aliases:[],modelos:[],
    situacao:'Demonstração',utm:[270040+24*i,7750030+8*i],confianca:{},levantamento:'dados de teste'
}));
const caixa=(x,y,w,h)=>[x,y,x+w,y,x+w,y+h,x,y+h,x,y];
const camadas={origem:[270000,7750000],extensao:[0,0,1600,900],bairros:[],camadas:[
    {id:'limite',nome:'Limite',tipo:'poligono',visivel:true,f:[{g:[caixa(0,0,1600,900)]}]},
    {id:'lotes',nome:'Lotes',tipo:'poligono',visivel:true,f:Array.from({length:40},(_,i)=>({
        g:[caixa(i%8*200,Math.floor(i/8)*180,180,160)]
    }))},
    {id:'hidro',nome:'Rio',tipo:'linha',visivel:true,f:[{g:[[0,40,530,130,840,335,1060,380,1600,760]],w:10}]}
]};

async function arrastar(pagina,alca,delta){
    const {x,y,width,height}=await alca.boundingBox();
    assert.equal(width,10);
    assert.ok(await alca.evaluate(e=>{
        const a=e.getBoundingClientRect(), p=e.parentElement.getBoundingClientRect();
        const conteudo=e.parentElement.querySelector('#conteudoCena,section:not([hidden])');
        const s=getComputedStyle(e,'::before');
        return p.right-a.right===1 && conteudo.getBoundingClientRect().right<=a.left
            && s.justifySelf==='end' && s.marginRight==='2px' && s.width==='3px';
    }));
    await pagina.mouse.move(x+width/2,y+height/2);
    await pagina.mouse.down();
    await pagina.mouse.move(x+width/2+delta,y+height/2,{steps:5});
    await pagina.mouse.up();
}

// O texto preserva 16 px de distância da moldura, inclusive na última linha rolável.
async function conferirMargens(conteudo){
    const medidas=await conteudo.evaluate(e=>{
        const p=e.parentElement.getBoundingClientRect(),r=e.getBoundingClientRect();
        const antes=e.scrollTop;
        e.scrollTop=e.scrollHeight;
        const sobra=e.scrollHeight-e.scrollTop-e.clientHeight;
        e.scrollTop=antes;
        return [r.top-p.top,r.left-p.left,p.bottom-r.bottom,p.right-r.right+parseFloat(getComputedStyle(e).paddingRight),
            e.scrollWidth-e.clientWidth,Math.round(sobra)];
    });
    for(const folga of medidas.slice(0,4))assert.ok(folga>=16,'Margens do painel '+medidas);
    assert.deepEqual(medidas.slice(4),[0,0]);
}

async function abrirVisor(t,perfil=''){
    const navegador=await chromium.launch({channel:'msedge',headless:true});
    t.after(()=>navegador.close());
    const pagina=await navegador.newPage({viewport:{width:960,height:620}});
    const erros=[];
    pagina.on('pageerror',e=>erros.push(e.message));
    await pagina.route('**/*',rota=>{
        const url=new URL(rota.request().url()),nome=url.pathname.slice(1);
        if(url.host!=='visor.test')return rota.abort();
        if(perfil && /^(visor|cena3d)\.html$/.test(nome)){
            const html=require('node:fs').readFileSync(join(base,nome),'utf8');
            return rota.fulfill({contentType:'text/html; charset=utf-8',
                body:html.replace('</style>','</style><style id="pmvni-perfil" media="screen">'+perfil+'</style>')});
        }
        if(nome==='camadas.json')return rota.fulfill({json:camadas});
        if(nome==='lugares.json')return rota.fulfill({json:{crs:31984,origem:[0,0],pontos}});
        if(nome==='trevos.json'||nome==='alturas.json')return rota.fulfill({json:[]});
        if(nome==='municipio3d.json')return rota.fulfill({json:{
            ox:270000,oy:7750090,nx:16,ny:16,dx:10,dy:10,buildings:[],roads:[],terrain:Buffer.alloc(512).toString('base64')
        }});
        if(/^[\w.-]+\.(?:html|js)$/.test(nome))return rota.fulfill({path:join(base,nome)});
        return rota.abort();
    });
    await pagina.addInitScript(()=>{
        window.chrome??={};
        window.pedidosEspaco=0;
        window.chrome.webview={
            addEventListener(_,f){window.receber=data=>f({data});},
            postMessage(m){if(m.tipo==='focarBusca')window.pedidosEspaco++;}
        };
    });
    await pagina.goto('https://visor.test/visor.html');
    const reservar=(direita,esquerda=0,estreita=false,botoes=[])=>pagina.evaluate(
        ([direita,esquerda,estreita,botoes])=>receber({tipo:'paineis',margem:6,borda:1,direita,esquerda,
            estreita,botoes,topoCamadas:estreita?85:45,baseCamadas:37,recuo:345,camadas:!!botoes.length}),
        [direita,esquerda,estreita,botoes]);
    t.after(()=>assert.deepEqual(erros,[]));
    return {pagina,reservar};
}

async function conferirVidro(elemento,pseudo=null){
    const [alfa,filtro]=await elemento.evaluate((e,p)=>{
        const s=getComputedStyle(e,p);
        const ctx=document.createElement('canvas').getContext('2d');
        ctx.fillStyle=s.backgroundColor;ctx.fillRect(0,0,1,1);
        return [ctx.getImageData(0,0,1,1).data[3],s.backdropFilter];
    },pseudo);
    assert.ok(alfa>0 && alfa<230);
    assert.match(filtro,/blur\([1-9]/);
}

test('busca e Street View mantêm contraste sobre o mapa, inclusive sem lote selecionado',
    {skip: !chromium && 'Requer Playwright e Edge'}, async t => {
    const {pagina,reservar}=await abrirVisor(t);
    await reservar(0,0,false,[100,96,120]);
    const xaml=require('node:fs').readFileSync(join(__dirname,'../../src/Pmvni.App/Paginas/PaginaImoveis.xaml'),'utf8');
    const temas=await pagina.evaluate(fonte=>{
        const xml=new DOMParser().parseFromString(fonte,'application/xml');
        const rua=[...xml.getElementsByTagName('Button')].find(e=>e.getAttribute('x:Name')==='AbrirStreetViewVisor');
        return Object.fromEntries([...rua.getElementsByTagName('ResourceDictionary')].filter(d=>d.hasAttribute('x:Key'))
            .map(d=>[d.getAttribute('x:Key'),Object.fromEntries([...d.children].map(e=>[e.getAttribute('x:Key'),e.getAttribute('Color')]))]));
    },xaml);
    assert.match(temas.HighContrast.ButtonForegroundDisabled,/SystemColorGrayTextColor/);
    const luz=v=>v<=10?v/3294.6:((v/255+.055)/1.055)**2.4;
    const contraste=(a,b)=>(luz(Math.max(a,b))+.05)/(luz(Math.min(a,b))+.05);
    for(const escuro of [false,true]){
        await pagina.emulateMedia({colorScheme:escuro?'dark':'light'});
        const barra=await pagina.evaluate(()=>{
            const busca=document.getElementById('campoBusca'),lupa=document.querySelector('#busca svg');
            const campo=getComputedStyle(busca),dica=getComputedStyle(busca,'::placeholder');
            const botoes=[...document.querySelectorAll('#vidroBotoes span')].map(e=>getComputedStyle(e).backgroundColor);
            const centro=e=>e.getBoundingClientRect().top+e.getBoundingClientRect().height/2;
            return {cores:[campo.color,dica.color,getComputedStyle(lupa).stroke],opacidade:dica.opacity,
                desvio:Math.abs(centro(busca)-centro(lupa)),botoes};
        });
        assert.deepEqual(barra.cores,Array(3).fill(escuro?'rgb(255, 255, 255)':'rgb(27, 27, 27)'));
        assert.equal(barra.opacidade,'1');
        assert.equal(barra.desvio,0);
        assert.equal(barra.botoes[2],barra.botoes[1]);
        // Mistura dos pincéis ARGB do WinUI com o pior fundo possível, antes mesmo de chegar o vidro.
        const tema=escuro?temas.Default:temas.Light;
        const fundo=tema.ButtonBackgroundDisabled,opacidade=parseInt(fundo.slice(1,3),16)/255;
        const canal=cor=>parseInt(cor.slice(-2),16);
        const composto=opacidade*canal(fundo)+(1-opacidade)*(escuro?255:0);
        assert.ok(contraste(composto,canal(tema.ButtonForegroundDisabled))>=4.5);
    }
});

test('o vidro acompanha cada controle do WinUI, sem cobrir o mapa nem interceptar cliques',
    {skip: !chromium && 'Requer Playwright e Edge'}, async t => {
    const {pagina,reservar}=await abrirVisor(t);
    const ficha=pagina.locator('#vidroFicha'),camadas=pagina.locator('#vidroCamadas'),botoes=pagina.locator('#vidroBotoes span');
    const barra=pagina.locator('#ferramentas');
    await reservar(306,270,false,[100,96,120]);
    assert.deepEqual(await ficha.boundingBox(),{x:655,y:5,width:300,height:610});
    assert.deepEqual(await camadas.boundingBox(),{x:5,y:45,width:264,height:538});
    assert.deepEqual(await botoes.nth(2).boundingBox(),{x:217,y:5,width:120,height:32});
    assert.equal(await pagina.evaluate(()=>document.elementFromPoint(810,160).id),'tela');
    for(const el of [ficha,camadas,barra,botoes.first()])await conferirVidro(el);
    const sombras=()=>pagina.locator('#vidroFicha,#vidroCamadas,#vidroBotoes span:visible')
        .evaluateAll(itens=>itens.map(e=>getComputedStyle(e).boxShadow));
    const normais=await sombras();
    assert.equal(normais.length,5);
    for(const sombra of normais)assert.doesNotMatch(sombra,/none|inset/);
    await conferirVidro(pagina.locator('#busca'),'::before');
    await reservar(286,222,true,[36,0,36]);
    assert.deepEqual(await camadas.boundingBox(),{x:5,y:85,width:216,height:498});
    assert.equal(await botoes.nth(1).isVisible(),false);
    assert.deepEqual(await botoes.nth(2).boundingBox(),{x:49,y:45,width:36,height:32});
    await pagina.emulateMedia({colorScheme:'dark'});
    await conferirVidro(ficha);
    const solido=async el=>assert.deepEqual(await el.evaluate(e=>{
        const s=getComputedStyle(e);
        return [s.backdropFilter,s.backgroundColor.startsWith('rgb(')];
    }),['none',true]);
    await pagina.emulateMedia({forcedColors:'active'});
    await solido(ficha);
    await solido(barra);
    assert.deepEqual(await sombras(),['none','none','none','none']);
    await pagina.emulateMedia({forcedColors:'none'});
    await pagina.addStyleTag({content:':root{--pmvni-desfoque:none;--pmvni-vidro:#fff}'});
    await solido(ficha);
    await solido(barra);
    await reservar(0,0,false,[]);
    assert.equal(await pagina.locator('#vidroNativo :visible:not(#vidroBotoes)').count(),0);
});

test('o rodapé do mapa usa a última posição do quadro sem reescrever a mesma coordenada',
    {skip: !chromium && 'Requer Playwright e Edge'}, async t => {
    const {pagina}=await abrirVisor(t);
    await pagina.locator('#aviso').waitFor({state:'hidden'});
    const escritas=await pagina.evaluate(async()=>{
        const alvo=document.getElementById('tela'),campo=document.getElementById('cursor');
        const observador=new MutationObserver(registros=>total+=registros.length);
        let total=0;
        observador.observe(campo,{childList:true,characterData:true});
        const mover=x=>alvo.dispatchEvent(new PointerEvent('pointermove',{clientX:x,clientY:150,isPrimary:true}));
        for(let x=30;x<=400;x++)mover(x);
        await new Promise(ok=>requestAnimationFrame(ok));
        const ultimo=campo.textContent;
        mover(400);
        await new Promise(ok=>requestAnimationFrame(ok));
        observador.disconnect();
        return [total,!!ultimo && campo.textContent===ultimo];
    });
    assert.deepEqual(escritas,[1,true]);
});

test('o vidro da cena 3D acompanha a preferência ao abrir, mudar e reabrir o mapa',
    {skip: !chromium && 'Requer Playwright e Edge'}, async t => {
    const {pagina}=await abrirVisor(t,':root{--pmvni-desfoque:blur(4px)}');
    await pagina.locator('#aviso').waitFor({state:'hidden'});
    const mudar=valor=>pagina.locator('#pmvni-perfil').evaluate((e,v)=>e.textContent=':root{--pmvni-desfoque:'+v+'}',valor);
    const verificar=async valor=>{
        const painel=pagina.frameLocator('#cena3d').locator('aside');
        await painel.locator('[role="separator"][aria-valuetext]').waitFor();
        assert.equal(await painel.evaluate(e=>getComputedStyle(e).backdropFilter),valor);
    };
    await mudar('none');
    await pagina.locator('#modo3d').click();
    await verificar('none');
    await mudar('blur(21px)');
    await verificar('blur(21px)');
    await pagina.locator('#modo3d').click();
    await pagina.locator('#modo3d').click();
    await verificar('blur(21px)');
});

test('as alças de Lugares, da identificação e da legenda 3D respeitam a ficha nativa',
    {skip: !chromium && 'Requer Playwright e Edge'}, async t => {
    const {pagina,reservar}=await abrirVisor(t);
    const painel=pagina.locator('#cartaoLugares'),alca=painel.getByRole('separator');
    const largura=async el=>(await el.boundingBox()).width;
    await reservar(306,270);
    await pagina.locator('#abrirLugares').click();
    await conferirVidro(painel);
    assert.equal((await painel.boundingBox()).x,275);
    await conferirMargens(pagina.locator('#painelLugares'));
    const pedidos=()=>pagina.evaluate(()=>window.pedidosEspaco);
    assert.equal(await pedidos(),0);
    // O painel de 264 e a ficha de 300 cabiam antes de estreitar a janela.
    await pagina.locator('#buscarLugar').fill('Parque');
    await pagina.setViewportSize({width:638,height:500});
    await pagina.waitForFunction(()=>window.pedidosEspaco===1,null,{timeout:3000});
    await reservar(306,270);
    await reservar(306,270);
    assert.equal(await pedidos(),1);
    await reservar(306);
    assert.ok(await largura(painel)>=216);
    assert.equal(await pagina.locator('#buscarLugar').inputValue(),'Parque');
    await pagina.locator('#buscarLugar').fill('');
    await pagina.locator('#fecharLugares').click();
    await reservar(306,270);
    assert.equal(await pedidos(),1,'Lugares fechado não recolhe Camadas');
    await pagina.setViewportSize({width:960,height:620});
    await reservar(306,400);
    await pagina.locator('#abrirLugares').click();
    assert.equal(await pedidos(),2);
    await reservar(0);
    assert.equal((await painel.boundingBox()).x,5);
    assert.equal((await pagina.locator('#busca').boundingBox()).y,5);
    await arrastar(pagina,alca,80);
    assert.equal(await largura(painel),402);
    await alca.press('ArrowLeft');
    assert.equal(await largura(painel),386);
    await pagina.locator('#listaLugares button').first().click();
    assert.ok(await pagina.locator('#lugarAtual').isVisible());
    assert.equal(await largura(painel),386);
    await reservar(306);
    // Camadas abre por último enquanto a identificação do lugar está visível.
    const nome=await pagina.locator('#lugarAtual h2').innerText();
    await pagina.setViewportSize({width:638,height:500});
    await reservar(306,270);
    await reservar(306,270);
    assert.equal(await pedidos(),3);
    await reservar(306);
    assert.equal(await pagina.locator('#lugarAtual h2').innerText(),nome);
    assert.ok(await largura(painel)>=216);
    await pagina.locator('#lugarAtual .fecharLugar').click({trial:true});
    await pagina.setViewportSize({width:580,height:370});
    await conferirMargens(pagina.locator('#lugarAtual'));
    const ferramentas=await pagina.locator('#ferramentas').boundingBox();
    assert.ok(5+await largura(painel)+8<=ferramentas.x);
    assert.equal(ferramentas.x+ferramentas.width,580-306-5);
    await pagina.setViewportSize({width:960,height:620});
    await reservar(0);
    assert.equal(await largura(painel),386);
    await pagina.emulateMedia({forcedColors:'active'});
    assert.equal(await alca.evaluate(e=>getComputedStyle(e,'::before').width),'3px');
    await alca.dblclick();
    assert.equal(await largura(painel),322);
    await pagina.emulateMedia({forcedColors:'none'});
    await pagina.locator('#modo3d').click();
    const cena=pagina.frameLocator('#cena3d'),legenda=cena.locator('aside');
    for(const el of [legenda,cena.locator('#home'),cena.locator('.zoom')])await conferirVidro(el);
    await cena.getByText('Camadas 3D',{exact:true}).click();
    await arrastar(pagina,legenda.getByRole('separator'),-50);
    assert.equal(await largura(legenda),272);
    const foto=await painel.boundingBox();
    assert.ok(foto.y+foto.height<=(await legenda.boundingBox()).y);
    await pagina.locator('#modo3d').click();
    await pagina.locator('#modo3d').click();
    // O iframe recriado mostra o aside com a largura CSS antes de carregar
    // os scripts. Espere a primeira medição da alça, sem antecipar o valor.
    await legenda.locator('[role="separator"][aria-valuetext]').waitFor();
    assert.equal(await largura(legenda),272);
    await legenda.getByRole('separator').press('Home');
    assert.equal(await largura(legenda),322);
    await pagina.emulateMedia({colorScheme:'dark'});
    await pagina.setViewportSize({width:406,height:476});
    await arrastar(pagina,legenda.getByRole('separator'),-100);
    await cena.locator('#ajuda summary').click();
    await conferirMargens(cena.locator('#conteudoCena'));
    const canto=await legenda.boundingBox(),credito=await pagina.locator('#creditoLugares').boundingBox();
    assert.ok(canto.y+canto.height<=credito.y,'A legenda 3D não deve encobrir a atribuição do mapa.');
    await pagina.locator('#modo3d').click();
});
