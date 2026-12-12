// Detalhes interpretativos dos marcos. As medidas em metros são estimadas.
// O contorno municipal é aplicado uma última vez por ajustarPecas, em marcos.js.
(function (raiz) {
'use strict';

const nome = s => 'detalhe · ' + s;
const dist = (a,b) => Math.hypot(b[0]-a[0], b[1]-a[1]);

// Face orientada com o interior à direita em X leste / Z sul. A alvenaria
// recua 65 mm em marcos.js. As cinco profundidades evitam faces coincidentes.
function plano(m, a, b, recuo=.061) {
    const p=m.local(a,b), L=dist(a,b);
    function placa(tipo, cor, x, X, y, Y, d=.014) {
        const u=p(x,recuo-d), v=p(X,recuo-d);
        m.face(nome(tipo),cor,[...u,y],[...u,Y],[...v,Y],[...v,y]);
    }
    function perfil(tipo, cor, x, X, y, Y, d=.058, fundo=0) {
        const v=recuo>0 ? Math.max(.002,recuo-d) : -d, w=recuo-fundo;
        m.prisma(nome(tipo),[p(x,v),p(X,v),p(X,w),p(x,w)],y,Y,cor,cor,true);
    }
    function inclinado(tipo, cor, x, X, y, Y, d, D, esp) {
        // Travessa inclinada, inclusive nas diagonais das treliças.
        const a=p(x,recuo-d), b=p(X,recuo-D);
        m.face(nome(tipo),cor,[...a,y],[...a,y+esp],[...b,Y+esp],[...b,Y]);
    }
    return {p,L,placa,perfil,inclinado};
}

function janela(f,x,X,y,Y,cor,metal,folhas=2,bandeira=.33) {
    const {placa,perfil}=f;
    placa('aro rebaixado','#384449',x,X,y,Y,.012);
    placa('vidro',cor,x+.085,X-.085,y+.085,Y-.085,.024);
    const h=Y-bandeira;
    placa('bandeira','#a1bdc2',x+.085,X-.085,h,Y-.085,.035);
    placa('travessa',metal,x+.05,X-.05,h-.06,h,.038);
    for(let j=1;j<folhas;j++){
        const u=x+(X-x)*j/folhas;
        placa('montante',metal,u-.035,u+.035,y+.045,Y-.045,.046);
    }
    perfil('peitoril','#d6d2c4',x-.055,X+.055,y-.1,y+.018);
}

function porta(f,x,X,y,Y,cor='#466c73') {
    const {placa,perfil}=f, centro=(x+X)/2;
    placa('batente','#394949',x,X,y,Y,.013);
    for(let i=0;i<2;i++){
        const u=i?centro:x, v=i?X:centro;
        placa('folha de vidro',cor,u+.08,v-.08,y+.12,Y-.34,.024);
        placa('bandeira da porta','#8aa9a9',u+.08,v-.08,Y-.28,Y-.06,.024);
        placa('faixa fosca','#bbd3cf',u+.08,v-.08,y+.99,y+1.08,.036);
        const t=centro+(i ? .17 : -.17);
        perfil('puxador','#d1bf92',t-.027,t+.027,y+.83,y+1.45,.06,.027);
    }
    perfil('soleira','#b8b3a4',x-.04,X+.04,y-.09,y+.015);
}

function prefeitura(m,r) {
    const verde='#325b50', cobre='#a07649', claro='#dbd1b7';
    // As quatro galerias, pilotis e volumes já constam na malha da sede.
    // Os vãos da lateral norte acompanham as aberturas dessa malha.
    const oeste=plano(m,r[6],r[7]), norte=plano(m,r[7],r[0]), sul=plano(m,r[5],r[6]);
    // As galerias e os pilotis ficam para dentro do anel. Usar o mesmo eixo
    // da restituição mantém os montantes alinhados mesmo com a revisão do SHP.
    const interno=d=>plano(m,m.inicial[0],m.inicial[1],d);
    const galeria=interno(.036), pano=interno(1.87);
    const cubos=[[3.836,4.82,6.16],[6.478,7.486,8.844],[9.17,10.15,11.51],[11.84,12.85,14.13]];
    for(const [piso,guarda,teto] of cubos){
        for(let i=0;i<7;i++){
            const u=1.85+i*3.04;
            janela(oeste,u-.97,u+.97,piso+.77,teto-.1,'#64898e',claro,3);
        }
        for(const u of [.88,6.04,11.34,16.64])
            janela(norte,u-.80,u+.80,piso+.84,teto-.12,'#668a8d',claro);
        for(const u of [1.75,4.75,7.75,10.75])
            janela(sul,u-.89,u+.89,piso+.73,teto-.12,'#628486',claro);
        // Borda de alumínio e corrimão sobre o guarda-corpo existente.
        galeria.perfil('corrimão das galerias',verde,.26,23.34,guarda+.01,guarda+.105,.028,-.05);
        for(const x of [.37,5.97,11.72,17.47,23.23]){
            galeria.placa('junta do parapeito',cobre,x-.045,x+.045,piso,guarda,.018);
            galeria.placa('apoio do corrimão',verde,x-.036,x+.036,guarda,guarda+.08,.011);
        }
        galeria.placa('filete das galerias','#f4e5bf',.36,23.27,guarda-.2,guarda-.135,.014);
        for(let j=0;j<15;j++){
            const x=.329+j*1.56, X=Math.min(23,x+1.48);
            pano.placa('vidro das galerias',j%3===1?'#456663':'#537a78',x,X,piso+.11,teto-.39,.021);
            pano.placa('bandeira das galerias','#84a29b',x,X,teto-.35,teto-.05,.021);
        }
        pano.placa('travessa das galerias','#aab7ab',.29,23.02,teto-.4,teto-.34,.034);
    }
    // O terreno cai cerca de dois metros em relação à média do perímetro.
    // A soleira de cada vão segue a cota local. A verga permanece horizontal.
    const entrada=interno(2.55), pilotis=interno(.403);
    const nivel=x=>m.solo(entrada.p(x,2.57))+.16;
    for(const [x,X] of [[9.74,11.51],[11.98,13.75]]){
        const y=nivel((x+X)/2);
        porta(entrada,x,X,y,y+2.81,'#48747a');
        entrada.placa('vidro acima da porta','#89adae',x,X,y+2.83,3.42,.023);
        entrada.perfil('verga da porta',claro,x-.04,X+.04,y+2.75,y+2.85);
    }
    for(const [a,b] of [[.21,9.72],[13.77,23.05]]){
        for(let j=0;j<6;j++){
            const x=a+(b-a)*j/6, X=a+(b-a)*(j+1)/6, y=nivel((x+X)/2);
            entrada.placa('rodapé da vitrine',verde,x,X,y-.3,y+.32,.018);
            entrada.placa('vidro da vitrine',j%3===1?'#5e8789':'#52797b',x+.04,X-.04,y+.32,1.28,.027);
            entrada.placa('faixa da vitrine','#9ebbb3',x+.04,X-.04,y+.98,y+1.06,.036);
            entrada.placa('bandeira da vitrine','#81a19e',x+.04,X-.04,1.34,3.43,.027);
            entrada.perfil('montante da vitrine','#c0bfae',x-.034,x+.034,y+.08,3.45);
        }
        entrada.perfil('travessa da vitrine',claro,a,b,1.26,1.35);
    }
    for(const u of [.65,6.03,11.74,17.45,23.04]){
        const chao=m.solo(pilotis.p(u,.41));
        pilotis.perfil('base dos pilotis',verde,u-.255,u+.255,chao-.07,chao+.48,.033,-.025);
        pilotis.perfil('friso dos pilotis',claro,u-.26,u+.26,chao+.45,chao+.53,.041,-.025);
        pilotis.perfil('capitel dos pilotis',claro,u-.28,u+.28,3.25,3.48,.042,-.026);
    }
    for(const u of [1.85,4.89,7.93,10.97,14.01,17.05,20.09])
        janela(oeste,u-1,u+1,1.11,3.09,'#456668',claro,3);
    for(const u of [3.4,8.7,14]) janela(norte,u-.94,u+.94,1.13,3.08,'#527577',claro);
    // Anexo bordô recuado da borda cadastral. Aresta interna da malha legada.
    const anexo=plano(m,[9158.797,5361.845],[9147.629,5366.806],0);
    for(const y of [1.05,4.11,7.08,10.14])
        for(const x of [1.45,4.55,7.65,10.75])
            janela(anexo,x-.83,x+.83,y,y+1.68,'#668388',claro);
}

function hospital(m,r) {
    // Anel em sentido contrário. A face 1→0 coincide com o eixo da marquise.
    const frente=plano(m,r[1],r[0],.060), azul='#54808a', metal='#d3ddd8';
    const vidro=plano(m,r[1],r[0],.052);
    const y=m.solo(frente.p(6,0))+.13;
    if(y<1.04) porta(vidro,4.46,7.54,y,Math.min(3.15,y+2.87));
    for(const x of [2.07,7.67]) janela(vidro,x,x+2.26,.55,3.14,'#648b93',metal);
    for(const x of [1.78,4.86,7.94,11.02,14.1]) janela(frente,x-1,x+1,4.7,6.64,azul,metal);
    frente.perfil('verga da marquise','#568b8e',.95,11,3.57,3.83);
    frente.placa('painel de acesso','#368088',4.36,7.64,3.91,4.37,.027);
    for(const u of [1.83,10.17]) frente.placa('ombreiras',metal,u-.1,u+.1,y,3.16,.036);
    // Distância entre eixos independente nas alas de internação e na passagem.
    for(const [lado,n,passagem=false] of [
        [1,8],[2,3,true],[3,3],[4,3],[5,8],[6,3],[8,4],[10,7,true],
        [12,7,true],[14,14],[15,4],[16,22]
    ]){
        const f=plano(m,r[(lado+1)%r.length],r[lado]), passo=f.L/n;
        f.placa('embasamento esmaltado','#91b1ad',.09,f.L-.09,.18,.56,.024);
        f.perfil('cinta entre pavimentos','#bcc8bf',.08,f.L-.08,3.63,3.83);
        f.placa('linha de beiral','#907661',.06,f.L-.06,7.5,7.72,.037);
        for(let i=0;i<n;i++){
            const x=(i+.5)*passo, w=passo*(passagem ? .37 : .302);
            for(const h of [0,3.9]) {
                const pe=h+(passagem?1.41:1.03);
                if(pe<m.solo(f.p(x,0))+.14)continue;
                janela(f,x-w,x+w,pe,h+2.8,passagem?'#749398':'#507681',metal,passagem?3:2);
            }
            if(i && i%2===0)
                f.placa('pilastra da ala','#dccfba',i*passo-.11,i*passo+.11,.57,7.45,.029);
        }
    }
}

function matriz(m,r) {
    // O adro se encontra acima do nível médio da implantação. A torre e
    // as esquadrias acompanham o nivelamento da nave aplicado em marcos.js.
    const h=m.nivelNave??0;
    nave({
        ...m,
        face:(tipo,cor,...pts)=>m.face(tipo,cor,...pts.map(([x,z,y])=>[x,z,y+h])),
        prisma:(tipo,anel,y,Y,...opcoes)=>m.prisma(tipo,anel,y+h,Y+h,...opcoes)
    },r);
    const aro='#645446', luz='#f4e8cf', pedra='#c6b498';
    for(const [i,n] of [[0,15],[45,10],[49,3],[7,4]]){
        const f=plano(m,r[i],r[(i+1)%r.length]), passo=f.L/n;
        for(let j=0;j<n;j++){
            const u=passo*(j+.5), piso=m.solo(f.p(u,0));
            if(i===45 && (j===2||j===7)) porta(f,u-1.09,u+1.09,piso+.17,Math.min(4.42,piso+3.14));
            else janela(f,u-1.29,u+1.29,Math.max(1.25,piso+.71),4.21,'#729197',aro,3,.68);
            if(j) f.placa('coluna da galeria',luz,j*passo-.15,j*passo+.15,piso+.06,5.61,.04);
        }
        f.perfil('verga da galeria',pedra,.15,f.L-.15,4.59,4.79);
    }
}

function nave(m,r) {
    // Superfícies internas extraídas do painel, porta e torre da malha municipal.
    // Desenho de vitral abstrato, sem atribuir iconografia à igreja.
    const pedra='#c6b498', aro='#645446', luz='#f4e8cf';
    const painel=plano(m,[9256.937,5357.76],[9255.002,5354.374],0);
    const vidro=['#466a72','#5e8d96','#8fb7ad','#cba76a'];
    for(let i=0;i<5;i++){
        const x=.09+i*.75;
        for(let j=0;j<6;j++){
            const y=4.52+j*.81;
            const tom=Math.abs(2-i)+Math.abs(2-j);
            painel.placa('vitral central',vidro[Math.max(0,3-tom)],x,x+.704,y,y+.76,.026);
        }
    }
    for(const x of [.02,3.814]) painel.perfil('ombreira do vitral',pedra,x,x+.067,4.4,9.5);
    painel.perfil('lintel do vitral',luz,.012,3.883,9.5,9.67);
    const portaNave=plano(m,[9258.204,5359.454],[9255.129,5354.072],0);
    for(let j=0;j<6;j++){
        const u=.09+j*1.01;
        portaNave.placa('porta de madeira',aro,u,u+.966,.18,2.91,.027);
        for(const h of [.39,1.64])
            portaNave.placa('almofada de madeira','#936540',u+.085,u+.881,h,h+1.065,.043);
        const t=u+(j%2 ? .11 : .86);
        portaNave.perfil('ferragem de latão','#ceb16b',t-.025,t+.025,.99,1.52,.066,.039);
    }
    const torre=[[9258.085,5357.794],[9259.474,5360.225],[9262.078,5358.737],[9260.689,5356.306]];
    for(let i=0;i<4;i++){
        const f=plano(m,torre[(i+1)%4],torre[i],0), meio=f.L/2;
        for(const x of [.13,f.L-.26]) f.perfil('nervura da torre',luz,x,x+.13,11.81,21.41,.048);
        f.perfil('coroamento do campanário',pedra,.04,f.L-.04,21.38,21.55);
        f.perfil('friso do campanário',luz,.04,f.L-.04,18.02,18.19);
        for(const h of [18.4,19.8]){
            // Na frente há venezianas escuras de 1,55 × 0,88 m no modelo original.
            const g=i===0?plano(m,[9259.107,5359.744],[9258.338,5358.398],0):f;
            const c=i===0?g.L/2:meio;
            g.placa('vão do sino','#343d40',c-.75,c+.75,h,h+.875,.018);
            for(let n=0;n<4;n++) {
                const v=h+.116+n*.183;
                g.placa('veneziana da torre','#8e8678',c-.715,c+.715,v,v+.061,.045);
            }
            g.placa('divisão da veneziana',aro,c-.035,c+.035,h,h+.875,.054);
        }
    }
    const fachada=plano(m,[9259.2,5361.56],[9252.941,5350.606],0);
    fachada.perfil('friso frontal',pedra,.04,fachada.L-.04,11.32,11.56);
    for(const x of [.4,2.1,9.54,11.62]){
        fachada.placa('rebaixo vertical',pedra,x,x+.30,4.37,10.99,.026);
        fachada.placa('nervura frontal',luz,x+.034,x+.18,4.37,10.99,.047);
    }
    // Os três lados longos da nave são independentes das galerias do adro.
    for(const [i,n,inicio] of [[41,8,2.1],[12,4,.74],[26,2,.85]]){
        const f=plano(m,r[i],r[i+1]), passo=(f.L-inicio-.7)/n;
        f.perfil('cornija da nave',pedra,inicio,f.L-.65,8.87,9.09);
        for(let j=0;j<n;j++){
            const u=inicio+passo*(j+.5);
            f.placa('caixilho alto',aro,u-.99,u+.99,2.04,8.21,.011);
            for(let k=0;k<3;k++){
                const x=u-.91+k*.62;
                f.placa('vitral lateral',vidro[k===1?1:0],x,x+.568,2.14,8.11,.025);
                f.placa('bandeira do vitral',vidro[2],x,x+.568,6.84,8.11,.036);
            }
            for(const h of [3.52,5.18,6.76])
                f.placa('travessa do vitral',pedra,u-.93,u+.93,h,h+.081,.047);
            f.perfil('peitoril da nave',pedra,u-1.08,u+1.08,1.88,2.05);
            if(j) f.perfil('pilastra da nave',luz,u-passo/2-.12,u-passo/2+.12,.41,8.85);
        }
    }
}

function polentao(m,r) {
    // Malha histórica aberta, 11 pares de apoios com modulação longitudinal
    // já indicada nas treliças. Não acrescentar paredes entre os pilares.
    const aco='#69777e', zincado='#b0b7b5';
    for(const i of [1,3]){
        const f=plano(m,r[i],r[(i+1)%4],1.1), passo=(f.L-2.5)/10;
        for(let j=0;j<=10;j++){
            const x=1.25+j*passo, chao=m.solo(f.p(x,1.1));
            const base=(w,h,y,cor,tipo)=>m.prisma(nome(tipo),[
                f.p(x-w,1.1-w),f.p(x+w,1.1-w),f.p(x+w,1.1+w),f.p(x-w,1.1+w)
            ],h,y,cor);
            base(.405,null,chao+.67,'#a59d8b','pedestal do pavilhão');
            base(.385,chao+.67,chao+.79,aco,'chapa de base');
            base(.36,9.88,10.17,aco,'consolo de apoio');
            if(j===10)continue;
            const a=x+.31,b=x+passo-.31;
            for(const y of [9.95,10.82])f.perfil('banzo longitudinal',aco,a,b,y,y+.14,.09,-.08);
            for(let k=0;k<8;k++){
                const t=a+(b-a)*k/8, u=a+(b-a)*(k+1)/8;
                f.inclinado('diagonal metálica',zincado,t,u,k%2?10.8:10.06,k%2?10.06:10.8,.025,.025,.13);
            }
        }
    }
    for(let i=0;i<4;i++){
        const f=plano(m,r[i],r[(i+1)%4]);
        f.placa('arremate da testeira','#555f69',.09,f.L-.09,11.09,11.24,.05);
        f.placa('passadeira metálica','#b6bbbd',.09,f.L-.09,12.23,12.42,.056);
        const n=Math.round(f.L/2.8);
        for(let j=1;j<n;j++) {
            const x=f.L*j/n;
            f.placa('junta da testeira','#888f95',x-.048,x+.048,11.25,12.22,.056);
        }
    }
}

function ifes(m,r) {
    // A frente convexa tem quatro panos de vidro já individualizados. A
    // bandeira, os montantes e as soleiras respeitam os três níveis originais.
    const metal='#c2d3cb';
    for(const i of [1,2,3,4]){
        const f=plano(m,r[i],r[i+1]), L=f.L;
        for(const [y,Y] of [[1.15,3.65],[4.28,7.02],[7.62,9.35]]){
            f.placa('bandeira curva','#709297',.145,L-.145,Y-.39,Y-.085,.027);
            f.placa('travessa da cortina',metal,.125,L-.125,Y-.455,Y-.39,.038);
            for(let k=0;k<=4;k++){
                if(i===3 && y===1.15 && k===2) continue;
                const x=.145+(L-.29)*k/4;
                f.placa('montante da cortina',metal,x-.031,x+.031,y,Y,.051);
            }
            if(i===3 && y===1.15){
                f.perfil('pingadeira da cortina','#8baca0',.112,L/2-1.32,y-.12,y+.012);
                f.perfil('pingadeira da cortina','#8baca0',L/2+1.32,L-.112,y-.12,y+.012);
            }else f.perfil('pingadeira da cortina','#8baca0',.112,L-.112,y-.12,y+.012);
        }
    }
    const central=plano(m,r[3],r[4]), u=central.L*.5;
    const y=m.solo(central.p(u,0))+.15, h=Math.min(3.02,y+2.91);
    porta(central,u-1.21,u+1.21,y,h,'#294f5a');
    central.perfil('verga da porta',metal,u-1.32,u+1.32,h,h+.09);
    for(const x of [u-1.32,u+1.32]) central.perfil('pilar do acesso',metal,x-.052,x+.052,y-.11,3.61);
}

function ginasio(m,r) {
    const metal='#88a499';
    for(const i of [5,13]){
        const f=plano(m,r[i],r[(i+1)%r.length]), passo=f.L/10;
        for(let j=1;j<10;j++){
            const x=passo*j;
            f.perfil('pilastra do ginásio',metal,x-.122,x+.122,.1,7.26);
        }
        f.placa('base do ginásio','#9fb8aa',.08,f.L-.08,.15,.63,.037);
        f.perfil('arremate dos vãos de ventilação',metal,.11,f.L-.11,5.66,5.82);
    }
}

const programas=new Map([
    [2043,[50,matriz]],[3295,[8,prefeitura]],[3809,[18,hospital]],
    [5886,[4,polentao]],[7627,[14,ifes]],[7632,[14,ginasio]]
]);
function compor(m,original) {
    const programa=programas.get(original);
    // No SHP vigente os dois últimos vértices do Hospital foram unidos.
    const hospitalRevisto=original===3809 && m.r.length===17;
    if(!programa || (!hospitalRevisto && m.r.length!==programa[0])) return false;
    programa[1](m,m.r);
    return true;
}
// Av. Evandi, 441. Vista oblíqua enviada em 12/12/2026. As faixas curvas
// ficam dentro da projeção. As cotas e a divisão de panos são estimadas.
const alasPerim=new Map([
    // vértices, início da testada, posição na fachada
    [3335,[20,12,'esquerda']], [3336,[4,0,'esquerda']],
    [3334,[6,2,'centro']], [3332,[12,10,'direita']], [3331,[6,5,'quina']]
]);
function perimCenter(m,id) {
    const ala=alasPerim.get(id);
    if(!ala || m.r.length!==ala[0])return false;
    const {r}=m;
    // Mesma referência vertical nas alas contíguas, com o térreo na testada.
    const nivel=m.solo([9111,5301]),h=nivel+18.55,terreo=nivel+3.05,andar=3.1;
    m.prisma('corpo do Perim Center',r,null,h,'#e3e2d9','#ffffff');
    function pano(i,lado){
        const f=plano(m,r[i],r[(i+1)%r.length],.122);
        const {L,p,placa,perfil}=f;
        const eixo=lado==='centro', lateral=lado==='lateral';
        const n=Math.round(L/1.18), passo=L/n;
        const areia='#dcc8a9', bronze='#506766';
        placa('base do Perim Center',lateral?areia:'#426363',.015,L-.015,nivel+.02,terreo,.024);
        if(!lateral){
            for(let j=1;j<n;j++)placa('caixilho térreo','#c7d1cb',j*passo-.03,j*passo+.03,nivel+.15,nivel+2.64,.044);
            perfil('marquise da agência','#dfdfd9',.04,L-.04,nivel+2.6,nivel+3.04,.12,.02);
            if(eixo)porta(plano(m,r[i],r[(i+1)%r.length],.078),L*.5-1.45,L*.5+1.45,nivel+.12,nivel+2.57);
            if(lado==='quina'){
                // Placa azul e verde do acesso no térreo.
                perfil('painel azul','#20437e',L-2.6,L-1.7,nivel+.15,nivel+2.58,.113,.05);
                placa('sinal verde','#60b399',L-2.47,L-1.83,nivel+2.08,nivel+2.22,.119);
                placa('sinal branco','#e3eeea',L-2.47,L-1.83,nivel+2.26,nivel+2.41,.119);
            }
        }
        for(let k=0;k<5;k++){
            const y=terreo+k*andar, Y=y+andar;
            const topo=eixo?Y:Y-.36*andar;
            placa('juntas dos vidros',bronze,.01,L-.01,y,topo,.026);
            for(let j=0;j<n;j++){
                const x=j*passo+.018, X=(j+1)*passo-.018;
                const cor=['#739c93','#88afa8','#98bfba','#a2c9c7','#b2d1ce'][k];
                placa('vidro refletivo',cor,x,X,y+.02,topo-.02,.042);
                if(k===0 && ((lado==='quina'&&[n-3,n-5,3].includes(j))||(lateral&&j===n-3))){
                    const a=p(x,.008), b=p(X,.008), c=p(X,.075), d=p(x,.075);
                    m.face(nome('folha maxim-ar'),'#4b736d',[...a,y+.09],[...d,topo-.04],[...c,topo-.04],[...b,y+.09]);
                    for(const [u,v] of [[a,d],[b,c]])
                        m.face(nome('vão lateral da folha'),'#20383a',[...u,y+.09],[...v,topo-.04],[...v,y+.09]);
                }
            }
            if(eixo)continue;
            placa('peitoril de pedra',areia,.01,L-.01,topo,Y,.035);
            // Na esquina, o friso termina antes da dobra do pano de vidro.
            const a=lateral?1.85:.08,b=L-(lado==='quina'?1.85:.08);
            const arco=t=>p(a+t*(b-a),.008+.065*(2*t-1)**2);
            for(let j=0;j<12;j++){
                const u=arco(j/12),v=arco((j+1)/12);
                const z=topo-.14;
                m.face(nome('faixa curva de pedra'),areia,[...u,z],[...u,Y],[...v,Y],[...v,z]);
                m.face(nome('friso inferior'),'#645f55',[...u,z-.08],[...u,z],[...v,z],[...v,z-.08]);
            }
        }
    }
    pano(ala[1],ala[2]);
    if(id===3331)pano(0,'lateral');
    return true;
}
// Edifício comercial Esmig. As duas vistas do pátio recebidas em 12/12/2026
// mostram duas faixas de escritórios, condensadoras e lojas sob marquise.
// Pares de quinas da testada municipal, em ordem SE → NO (interior à direita).
const testadasEsmig=new Map([
    [2207,[[8974.6,5033.1],[8964.12,5022.24]]],
    [2208,[[8977.9,5036.6],[8974.6,5033.1]]],
    [7872,[[8981.4,5040.1],[8977.9,5036.6]]],
    [7873,[[8986.5,5039.8],[8984.2,5037.4]]],
    [2209,[[8989.9,5043.5],[8986.5,5039.8]]],
    [2210,[[8993.2,5047.2],[8989.9,5043.5]]],
    [2211,[[8996.5,5050.9],[8993.2,5047.2]]],
    [2212,[[8999.9,5054.6],[8996.5,5050.9]]],
    [2213,[[9003.2,5058.3],[8999.9,5054.6]]],
    [2214,[[9006.6,5062],[9003.2,5058.3]]]
]);
function comercialEsmig(m,id){
    const frente=testadasEsmig.get(id);
    if(!frente)return false;
    const {r,solo,prisma,face}=m;
    const [a,b]=frente.map(q=>r.reduce((u,v)=>dist(u,q)<dist(v,q)?u:v));
    const delta=Math.abs(r.indexOf(a)-r.indexOf(b));
    if((delta!==1&&delta!==r.length-1)||dist(a,frente[0])>.85||dist(b,frente[1])>.85)return false;
    // Mesma cota absoluta nos dez cadastros, inclusive sobre o declive do DEM.
    const nivel=solo([8989.9,5043.5]),h=nivel+14;
    prisma('corpo comercial Esmig',r,null,h,'#e3e2d9','#ffffff');
    const f=plano(m,a,b,.128),{L,p,placa,perfil}=f;
    const n=id===2207?3:1,passo=L/n;
    const meio=solo(p(L/2,0))+.18;
    const base=Math.min(nivel+2.55,meio);
    const marquise=nivel+4.04;
    const metal='#b7bcbd';
    placa('lojas Esmig','#5e7978',.08,L-.08,base,marquise,.04);
    for(let j=0;j<=n*4;j++){
        const x=.12+(L-.24)*j/(n*4);
        placa('caixilhos das lojas',metal,x-.04,x+.04,base,marquise,.06);
    }
    perfil('pilar entre lojas','#d6d6d4',.02,.25,base,marquise,.119);
    placa('travessa das vitrines',metal,.08,L-.08,marquise-.75,marquise-.66,.083);
    // Faixa de sombra e face inclinada da marquise, contidas no anel.
    placa('sombra sob marquise','#424d51',.02,L-.02,marquise-.32,marquise,.091);
    face(nome('marquise das lojas'),'#a3afb6',...[ [.02,.008,0],[.02,.107,.92],[L-.02,.107,.92],[L-.02,.008,0] ]
        .map(([x,d,y])=>[...p(x,d),marquise+y]));
    perfil('testeira das lojas','#ced3d6',.02,L-.02,marquise-.14,marquise,.126,.044);
    if([2207,2208,7872,2209].includes(id)){
        const cor=id===2209?'#e5a432':id===7872?'#28383f':'#efede7';
        placa('painel comercial',cor,.14,L-.14,marquise+1,marquise+1.87,.071);
    }
    for(let k=0;k<2;k++)for(let i=0;i<n;i++){
        const x=i*passo+.44,X=(i+1)*passo-.44,y=nivel+6.55+3.52*k,Y=y+1.62;
        placa('esquadro dos escritórios','#a8abaa',x-.07,X+.07,y-.07,Y+.07,.036);
        placa('janelas dos escritórios','#5d7176',x,X,y,Y,.052);
        for(let j=0;j<5;j++){
            const u=x+(X-x)*j/5,v=x+(X-x)*(j+1)/5;
            placa('folha de vidro',j===1||j===3?'#3a4d54':'#51646b',u+.024,v-.024,y+.04,Y-.04,.065);
        }
        placa('travessa das janelas',metal,x,X,Y-.42,Y-.37,.076);
        perfil('pingadeira',metal,x-.09,X+.09,y-.1,y-.015,.091);
        // Distribuição aproximada dos equipamentos visíveis nas fotos.
        if(id===2207||id===7873||(k===1&&[2208,2213].includes(id)))continue;
        const u=X-.49,v=y-.53;
        perfil('condensadora','#a8aca9',u-.42,u+.42,v-.26,v+.26,.113,.021);
        const aro=t=>[...p(u+.12+.211*Math.cos(t),.009),v+.211*Math.sin(t)];
        for(let j=0;j<12;j++)face(nome('ventilador da condensadora'),'#40494a',
            [...p(u+.12,.009),v],aro(j*Math.PI/6),aro((j+1)*Math.PI/6));
        for(let j=-2;j<=2;j++)placa('grade do ventilador',metal,u-.06,u+.30,v+.066*j,v+.066*j+.015,.124);
    }
    return true;
}
raiz.DetalhesVNI=Object.freeze({compor,perimCenter,comercialEsmig});
})(globalThis);
