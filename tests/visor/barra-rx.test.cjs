const test = require("node:test");
const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const { join } = require("node:path");
const { execFileSync } = require("node:child_process");

// A liberação também aceita o Playwright distribuído com o pacote Python.
function navegador() {
    if (process.env.PLAYWRIGHT_PATH) return require(process.env.PLAYWRIGHT_PATH);
    try { return require("playwright"); }
    catch (e) {
        if (e.code !== "MODULE_NOT_FOUND") throw e;
        const caminho = execFileSync("python", ["-X", "utf8", "-c",
            "import pathlib,playwright; print(pathlib.Path(playwright.__file__).parent/'driver'/'package')"], { encoding: "utf8" });
        return require(caminho.trim());
    }
}
const ler = nome => readFileSync(join(__dirname, "../../src/Pmvni.App/Recursos", nome), "utf8");
const ponte = ler("barra-rx.js");
const ausente = { presente: false, ativo: false, nome: "", painel: "" };
const estado = (painel = "", nome = "Teste A", ativo = true) => ({ presente: true, ativo, nome, painel });
const executar = (alvo, acao, x = 0.5) => alvo.evaluate("(" + ponte + ")(" + JSON.stringify(acao) + "," + x + ")");
const quadro = p => p.evaluate(() => new Promise(ok => requestAnimationFrame(() => requestAnimationFrame(() => ok(true)))));

// Somente DOM sintético e memória local. O roteador responde até à navegação inicial sem sair do processo.
async function montar(p, opcoes={}) {
    await p.addStyleTag({ content: ler("RXAssistente/content.css") });
    await p.evaluate(({css,opcoes}) => {
        const folha = new CSSStyleSheet();
        folha.replaceSync(css);
        document.adoptedStyleSheets = [folha];
        const local = { enabled: true, activeAttendantId: "a", signatureStateSchema: "contact-label-v1" };
        const sync = {
            rxSyncInitialized: true, attendants: [{id:"a",name:"Teste A"},{id:"b",name:"Teste B"}],
            shortcuts: Array.from({length:20},(_,i) => ({label:"Opção "+i,text:"Não inserir"})),
            ...opcoes
        };
        window.avisos = [];
        window.acoes = [];
        window.chrome.webview = { postMessage: aviso => avisos.push(aviso) };
        window.chrome.storage = {
            local: { get: async () => ({...local}), set: async dados => Object.assign(local, dados) },
            sync: { get: async () => sync },
            onChanged: { addListener: fn => window.ativar = value => { local.enabled = value; fn({}, "local"); } }
        };
        document.addEventListener("click", e => {
            if (e.target.closest("#rxwa-shortcut-panel, #rxwa-settings")) acoes.push("indevida");
            if (e.target.closest("#rxwa-toolbar")) acoes.push(e.target.id);
        }, true);
        document.addEventListener("pointerdown", e => {
            if (e.target.closest("#rxwa-toolbar")) acoes.push("guardar");
        }, true);
    },{css:ler("tema-whatsapp.css"),opcoes});
    // Mesmo código do RX incluído no Editor, sem carregar extensão, serviço em segundo plano ou conta.
    await p.evaluate(ler("RXAssistente/content.js"));
    await p.waitForSelector('#rxwa-toolbar[data-active="true"]', {state:"attached"});
}

test("Barra nativa do RX no Edge, com a extensão local e sem rede", async t => {
    const browser = await navegador().chromium.launch({channel:"msedge",headless:true});
    t.after(() => browser.close());
    const contexto = await browser.newContext({ offline:true,serviceWorkers:"block",viewport:{width:1000,height:640} });
    const erros = [];
    const html = '<!doctype html><body><button id="fora">Fora</button><div id="outro">Outro painel</div>' +
        '<footer><div contenteditable="true" role="textbox">Rascunho</div></footer></body>';
    await contexto.route("**/*", route => route.fulfill({contentType:"text/html",body:html}));
    const pagina = async (url="https://web.whatsapp.com/") => {
        const p=await contexto.newPage();
        p.setDefaultTimeout(3000);
        p.on("pageerror", e=>erros.push(e.message));
        await p.goto(url);
        return p;
    };
    await t.test("ignora outra origem e quadro secundário mesmo com o RX montado", async () => {
        const p=await pagina("https://web.whatsapp.com.exemplo.invalid/");
        await montar(p);
        const quadroSecundario = p.waitForEvent("framenavigated", { predicate: frame=>frame!==p.mainFrame() });
        await p.evaluate(() => {
            const f=document.createElement("iframe");
            f.src="https://web.whatsapp.com/";
            document.body.append(f);
        });
        const f=await quadroSecundario;
        await montar(f);
        for(const alvo of [p,f]){
            assert.deepEqual(await executar(alvo,"atendente"),ausente);
            assert.ok(await alvo.locator("#rxwa-toolbar").isVisible());
            assert.deepEqual(await alvo.evaluate(()=>acoes),[]);
        }
        await p.close();
    });
    await t.test("integra somente os controles completos, acompanha a reinjeção e solta sem duplicar", async () => {
        const p=await pagina();
        assert.deepEqual(await executar(p,"estado"),ausente);
        await montar(p);
        const barra=p.locator("#rxwa-toolbar");
        assert.ok(await barra.isHidden());
        assert.deepEqual(await executar(p,"estado"),estado());
        await p.evaluate(()=>{window.controle=document.querySelector("#rxwa-settings");controle.remove()});
        assert.deepEqual(await executar(p,"atalhos"),ausente);
        assert.ok(await barra.isVisible());
        await barra.evaluate(b=>b.append(controle));
        assert.ok(await barra.isHidden());
        await p.evaluate(()=>ativar(false));
        assert.deepEqual(await executar(p,"atalhos"),estado("","Teste A",false));
        assert.deepEqual(await p.evaluate(()=>acoes),[]);
        await barra.evaluate(b=>b.remove());
        await quadro(p);
        assert.deepEqual(await executar(p,"atalhos"),estado("","Teste A",false));
        assert.ok(await barra.isHidden());
        assert.deepEqual(await p.evaluate(()=>acoes),[]);
        await p.evaluate(()=>ativar(true));
        await barra.evaluate(b=>b.remove());
        await quadro(p);
        assert.deepEqual(await executar(p,"atendente"),estado("atendente"));
        assert.deepEqual(await executar(p,"fechar"),estado());
        assert.ok(await barra.isHidden());
        for(let i=0;i<3;i++){
            assert.deepEqual(await executar(p,"estado"),estado());
            assert.deepEqual(await executar(p,"soltar"),ausente);
            assert.ok(await barra.isVisible());
        }
        await p.locator("#rxwa-attendant").click();
        await quadro(p);
        assert.ok((await p.locator("#rxwa-attendant-panel").boundingBox()).y>50);
        await p.keyboard.press("Escape");
        assert.ok(await p.locator("#rxwa-attendant-panel").isVisible());
        assert.deepEqual(await executar(p,"estado"),estado("atendente"));
        await executar(p,"soltar");
        assert.ok(await barra.isVisible());
        assert.equal(await p.locator("#rxwa-attendant-panel").count(),0);
        await p.close();
    });
    await t.test("usa os comandos originais, mantém seleção, alinha e limita os dois menus ao redimensionar", async () => {
        const p=await pagina();
        await montar(p);
        await p.locator("[contenteditable]").focus();
        await p.evaluate(()=>getSelection().collapse(document.activeElement.firstChild,4));
        const executarRx = (acao,x)=>executar(p,acao,x);
        assert.deepEqual(await executarRx("estado"),estado());
        for(const [nome,id,x] of [["atendente","attendant",0.35],["atalhos","shortcut",0.75]]){
            const menu=p.locator("#rxwa-"+id+"-panel");
            assert.deepEqual(await executarRx(nome,x),estado(nome));
            assert.deepEqual(await executarRx("estado"),estado(nome));
            await quadro(p);
            const caixa=await menu.boundingBox();
            assert.equal(caixa.y,6);
            assert.ok(Math.abs(caixa.x+caixa.width/2-x*1000)<1);
            assert.equal(await p.locator("#rxwa-attendant-panel,#rxwa-shortcut-panel").count(),1);
            assert.deepEqual(await p.evaluate(()=>[document.activeElement.textContent,getSelection().anchorOffset]),["Rascunho",4]);
        }
        assert.deepEqual(await p.evaluate(()=>acoes),["guardar","rxwa-attendant","guardar","rxwa-shortcuts"]);
        await p.setViewportSize({width:210,height:128});
        await quadro(p);
        const menu=p.locator("#rxwa-shortcut-panel");
        const caixa=await menu.boundingBox();
        assert.ok(caixa.x>=8 && caixa.y===6 && caixa.x+caixa.width<=202 && caixa.y+caixa.height<=122);
        assert.ok(await menu.evaluate(b=>b.scrollHeight>b.clientHeight));
        assert.deepEqual(await executarRx("atalhos"),estado());
        await p.setViewportSize({width:800,height:500});
        for(const x of [0,1]){
            await executarRx("atalhos",x);
            await quadro(p);
            const caixa=await menu.boundingBox();
            assert.ok(Math.abs((x ? 800-caixa.x-caixa.width : caixa.x)-8)<1);
            assert.deepEqual(await executarRx("fechar"),estado());
        }
        assert.equal(await p.locator("#outro").textContent(),"Outro painel");
        assert.equal(await p.locator("[contenteditable]").textContent(),"Rascunho");
        assert.ok(!(await p.evaluate(()=>acoes)).includes("indevida"));
        await p.close();
    });
    await t.test("troca manual de atendente, Escape e clique fora avisam uma vez, as consultas não avisam", async () => {
        const p=await pagina();
        await montar(p);
        const executarRx = acao=>executar(p,acao);
        await executarRx("estado");
        await executarRx("atendente");
        await p.locator("#rxwa-attendant-panel button").last().click();
        await p.waitForFunction(()=>document.getElementById("rxwa-attendant-name").textContent==="Teste B");
        assert.deepEqual(await executarRx("estado"),estado("","Teste B"));
        await executarRx("atalhos");
        await p.keyboard.press("Escape");
        assert.deepEqual(await executarRx("estado"),estado("","Teste B"));
        await executarRx("atendente");
        await p.locator("#fora").click();
        for(let i=0;i<5;i++)assert.deepEqual(await executarRx("estado"),estado("","Teste B"));
        assert.deepEqual(await p.evaluate(()=>avisos),Array(3).fill("pmvni-rx-alterado"));
        assert.ok(!(await p.evaluate(()=>acoes)).includes("indevida"));
    });
    async function prepararConversa(texto, opcoes) {
        const p=await pagina();
        await montar(p,opcoes);
        await p.evaluate(texto=>{
            const rodape=document.querySelector("footer");
            const principal=document.createElement("div");
            principal.id="main";
            principal.innerHTML='<header><span title="Alfa">Alfa</span></header>';
            document.body.append(principal);
            principal.append(rodape);
            rodape.querySelector("[contenteditable]").innerText=texto;
            rodape.insertAdjacentHTML("beforeend",'<button aria-label="Enviar">Alfa</button>');
            window.cliques=[];
            document.addEventListener("click",e=>{
                if(e.target.matches('[aria-label="Enviar"]'))
                    cliques.push([e.target.textContent,document.querySelector("[contenteditable]").innerText]);
            });
        },texto);
        return p;
    }
    // O editor controlado desfaz mudanças diretas no DOM. A colagem de texto
    // simples passa pelo modelo e usa a última seleção que ele recebeu.
    async function conversaControlada(modo) {
        const p=await prepararConversa("boa tarde",modo==="paragrafos" ?
            {signatureTemplate:"{atendente}\nSetor de teste"} : {});
        await p.evaluate(modo=>{
            const campo=document.querySelector("[contenteditable]");
            campo.dataset.lexicalEditor="true";
            campo.innerHTML='<p dir="auto"><span data-lexical-text="true">boa tarde</span></p>';
            let modelo=campo.innerHTML;
            let noFim=false;
            window.colagens=[];
            document.addEventListener("selectionchange",()=>{
                const s=getSelection();
                noFim=s.isCollapsed && s.anchorNode===campo &&
                    s.anchorOffset===campo.childNodes.length;
            });
            campo.addEventListener("input",()=>{ campo.innerHTML=modelo; });
            campo.addEventListener("paste",e=>{
                e.preventDefault();
                const texto=e.clipboardData.getData("text/plain");
                colagens.push(texto);
                if(modo==="recusar" || !noFim) return;
                let paragrafo=campo.querySelector("p");
                texto.split("\n").forEach((linha,i)=>{
                    if(i && modo==="paragrafos"){
                        paragrafo=document.createElement("p");
                        campo.append(paragrafo);
                    } else if(i) paragrafo.append(document.createElement("br"));
                    if(linha) paragrafo.append(linha);
                });
                modelo=campo.innerHTML;
                if(modo==="editar") campo.querySelector("span").textContent="boa noite";
                if(modo==="trocar") document.querySelector("header span").title="Beta";
            });
            campo.focus();
            getSelection().collapse(campo.querySelector("span").firstChild,0);
        },modo);
        return p;
    }
    await t.test("insere só a assinatura no fim do editor controlado, pelo Enter e pelo botão",async()=>{
        for(const usarBotao of [false,true]){
            const p=await conversaControlada("aceitar");
            if(usarBotao) await p.locator("footer button").click();
            else await p.locator("[contenteditable]").press("Enter");
            await p.waitForFunction(()=>cliques.length || document.querySelector("#rxwa-toast[data-kind=error]"));
            assert.deepEqual(await p.evaluate(()=>cliques),[["Alfa","boa tarde\nAtendimento: Teste A |"]]);
            assert.deepEqual(await p.evaluate(()=>colagens),["\nAtendimento: Teste A |"]);
            assert.equal(await p.locator("#rxwa-toast").count(),0);
            await p.close();
        }
    });
    await t.test("reconhece a assinatura de várias linhas quando a colagem cria parágrafos",async()=>{
        const p=await conversaControlada("paragrafos");
        await p.locator("[contenteditable]").press("Enter");
        await p.waitForFunction(()=>cliques.length || document.querySelector("#rxwa-toast[data-kind=error]"));
        assert.deepEqual(await p.evaluate(()=>cliques),[["Alfa","boa tarde\n\nTeste A\n\nSetor de teste"]]);
        assert.deepEqual(await p.evaluate(()=>colagens),["\nTeste A\nSetor de teste"]);
        await p.close();
    });
    await t.test("distingue a recusa da assinatura de alteração real no rascunho ou no destinatário",async()=>{
        for(const modo of ["recusar","editar","trocar"]){
            const p=await conversaControlada(modo);
            await p.locator("[contenteditable]").press("Enter");
            await p.waitForFunction(()=>cliques.length || document.querySelector("#rxwa-toast[data-kind=error]"));
            assert.deepEqual(await p.evaluate(()=>cliques),[]);
            assert.match(await p.locator("#rxwa-toast").innerText(),
                modo==="recusar" ? /inserir a assinatura/ : /conversa ou a mensagem mudou/);
            assert.equal(await p.locator("[contenteditable] span").innerText(),modo==="editar"?"boa noite":"boa tarde");
            assert.equal(await p.evaluate(()=>colagens.length),1);
            await p.close();
        }
    });
    await t.test("conserva a citação da assinatura no corpo da mensagem e assina só no fim",async()=>{
        const texto="Digite Atendimento: Teste A | Prefeitura para buscar.";
        const p=await prepararConversa(texto);
        await p.locator("[contenteditable]").press("Enter");
        await p.waitForFunction(()=>cliques.length>0);
        assert.deepEqual(await p.evaluate(()=>cliques),[["Alfa",texto+"\nAtendimento: Teste A |"]]);
        await p.close();
    });
    await t.test("preserva parágrafos e evita o envio duplicado enquanto prepara a assinatura",async()=>{
        const p=await prepararConversa("Proposta");
        await p.locator("[contenteditable]").evaluate(el=>{
            el.innerHTML='<p dir="auto"><strong>Proposta</strong></p>';
            const botao=document.querySelector('footer button');
            botao.click();
            botao.click();
        });
        await p.waitForFunction(()=>cliques.length>0);
        const cliques=await p.evaluate(()=>window.cliques);
        assert.equal(cliques.length,1);
        assert.match(cliques[0][1],/^Proposta\n{1,2}Atendimento: Teste A \|$/);
        assert.equal(await p.locator("[contenteditable] strong").first().innerText(),"Proposta");
        await p.close();
    });
    await t.test("mantém um atalho exato e não duplica o sufixo em uma nova tentativa",async()=>{
        for(const texto of ["Não inserir","Resposta\nAtendimento: Teste A |"]){
            const p=await prepararConversa(texto);
            await p.locator("[contenteditable]").press("Enter");
            await p.waitForFunction(()=>cliques.length>0);
            assert.deepEqual(await p.evaluate(()=>cliques),[["Alfa",texto]]);
            await p.close();
        }
    });
    await t.test("não aciona Enviar de outro painel ou Enviar áudio ao faltar o botão da mensagem",async()=>{
        const p=await prepararConversa("Mensagem");
        await p.evaluate(()=>{
            const botao=document.querySelector('footer button');
            document.body.append(botao);
            const audio=document.createElement("button");
            audio.setAttribute("aria-label","Enviar áudio");
            audio.textContent="Áudio";
            audio.addEventListener("click",()=>cliques.push("áudio"));
            document.querySelector("footer").append(audio);
        });
        await p.locator("[contenteditable]").press("Enter");
        await p.waitForFunction(()=>cliques.length>0 || document.querySelector("#rxwa-toast[data-kind=error]"));
        assert.deepEqual(await p.evaluate(()=>cliques),[]);
        await p.close();
    });
    await t.test("interrompe o envio se a conversa mudar durante o preparo da assinatura",async()=>{
        for(const trocarCaixa of [false,true]){
            const p=await prepararConversa("Mensagem de Alfa");
            await p.evaluate(trocar=>{
                document.querySelector("[contenteditable]").addEventListener("input",()=>{
                    setTimeout(()=>{
                        const principal=document.querySelector("#main");
                        if(trocar) principal.innerHTML=principal.innerHTML;
                        principal.querySelector("header").innerHTML='<span title="Beta">Beta</span>';
                        principal.querySelector("button").textContent="Beta";
                        principal.querySelector("[contenteditable]").innerText="Rascunho de Beta";
                    },180);
                },{once:true});
            },trocarCaixa);
            await p.locator("[contenteditable]").press("Enter");
            await p.waitForFunction(()=>cliques.length>0 || document.querySelector("#rxwa-toast[data-kind=error]"));
            assert.deepEqual(await p.evaluate(()=>cliques),[]);
            assert.equal(await p.locator("[contenteditable]").innerText(),"Rascunho de Beta");
            await p.close();
        }
    });
    assert.deepEqual(erros,[]);
});
