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
    await t.test("o visual integrado só aparece com a lista e preserva o editor, o papel de parede e as mensagens", async () => {
        const p = await pagina();
        await p.setContent('<!doctype html><style>' +
            '#app>div{--WDS-background-wash-plain:#fff;--WDS-background-wash-inset:#f7f5f3;' +
            '--WDS-components-surface-nav-bar:#f7f5f3;--WDS-systems-chat-background-wallpaper:#f5f1eb;' +
            '--WDS-surface-highlight:rgba(194,189,184,.15)}' +
            'button{background:var(--WDS-surface-highlight);border-radius:16px}' +
            '#app>div>nav{background:var(--WDS-components-surface-nav-bar)}' +
            '#intro{background:var(--WDS-background-wash-inset)}' +
            '#main{background:var(--WDS-systems-chat-background-wallpaper)}.message-in{background:white}' +
            '</style><div id="app"><div><nav></nav><div id="side"><div role="tablist"><button role="tab" aria-selected="true">Tudo</button></div></div>' +
            '<div id="intro"><button>Enviar documento</button></div><div role="dialog"><button>Cancelar</button></div>' +
            '<div id="main"><div class="message-in">Olá</div><footer><div contenteditable="true">Rascunho</div></footer></div></div></div>');
        const visual = ligado => p.evaluate(valor => document.documentElement.classList.toggle("pmvni-wa-fluent", valor), ligado);
        const cor = seletor => p.locator(seletor).evaluate(el => getComputedStyle(el).backgroundColor);
        await p.evaluate(css => {
            const folha = new CSSStyleSheet();
            folha.replaceSync(css);
            document.adoptedStyleSheets = [folha];
        }, ler("tema-whatsapp.css"));
        const original = await cor("#intro"), botao = await cor("#intro button");
        const papel = await cor("#main"), mensagem = await cor(".message-in");
        await visual(true);
        assert.equal(await cor("#intro"), original); // acesso por QR sem lista
        await p.evaluate(() => {
            document.querySelector("#side").appendChild(document.createElement("div")).id = "pane-side";
            const caixa = document.querySelector("[contenteditable]");
            caixa.focus();
            getSelection().setBaseAndExtent(caixa.firstChild,1,caixa.firstChild,5);
        });
        assert.notEqual(await cor("#intro"), original);
        assert.notEqual(await cor("nav"), original);
        assert.equal(await cor("#intro button"), botao);
        assert.equal(await cor("#main"), papel);
        assert.equal(await cor(".message-in"), mensagem);
        await visual(false);
        assert.equal(await cor("#intro"), original);
        assert.equal(await cor("nav"), original);
        assert.deepEqual(await p.evaluate(() => [document.activeElement.innerText, getSelection().toString()]), ["Rascunho","ascu"]);
        await p.locator("#main").evaluate(el => el.remove());
        await visual(true);
        assert.notEqual(await cor("#intro button"), botao);
        assert.equal(await cor('[role="dialog"] button'), botao);
        assert.equal(await p.locator('[role="tab"]').evaluate(el => getComputedStyle(el).borderRadius), "6px");
        const claro = await cor('[role="tab"]');
        await p.emulateMedia({colorScheme: "dark"});
        assert.notEqual(await cor('[role="tab"]'), claro);
        await p.emulateMedia({forcedColors: "active"});
        assert.equal(await p.locator("#intro").evaluate(el => getComputedStyle(el).getPropertyValue("--WDS-background-wash-inset")), "#f7f5f3");
        assert.equal(await p.locator('[role="tab"]').evaluate(el => getComputedStyle(el).borderRadius), "16px");
        assert.equal(await p.locator("#intro button").evaluate(el => getComputedStyle(el).getPropertyValue("--WDS-surface-highlight")), "rgba(194,189,184,.15)");
        await p.close();
    });
    await t.test("o aviso anima só posição e opacidade e respeita movimento reduzido", async () => {
        const p = await pagina();
        await montar(p);
        const transicao = () => p.evaluate(() => {
            let aviso = document.getElementById("rxwa-toast");
            if (!aviso) {
                aviso = document.createElement("div");
                aviso.id = "rxwa-toast";
                document.body.append(aviso);
            }
            return getComputedStyle(aviso).transitionProperty;
        });
        await p.emulateMedia({ reducedMotion: "no-preference" });
        assert.equal(await transicao(), "opacity, transform");
        await p.emulateMedia({ reducedMotion: "reduce" });
        assert.equal(await transicao(), "none");
        await p.close();
    });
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
    await t.test("o RX ignora atualizações da conversa e não consulta o editor quando desligado", async () => {
        const p = await prepararConversa("Texto em edição");
        await p.locator("[contenteditable]").focus();
        for (const ligado of [true, false]) {
            await p.evaluate(valor => ativar(valor), ligado);
            await quadro(p);
            const leituras = await p.evaluate(async ligado => {
                const campo = document.querySelector("[contenteditable]");
                const painel = document.getElementById("outro");
                const medir = campo.getBoundingClientRect;
                let total = 0;
                campo.getBoundingClientRect = () => { total++; return medir.call(campo); };
                for (let n = 0; n < 40; n++) {
                    painel.textContent = String(n);
                    await Promise.resolve();
                }
                if (!ligado) {
                    campo.dispatchEvent(new InputEvent("input", {bubbles:true}));
                    campo.dispatchEvent(new KeyboardEvent("keydown", {key:"Enter",bubbles:true}));
                    document.querySelector("footer button").click();
                }
                return total;
            }, ligado);
            assert.equal(leituras, 0);
        }
        assert.deepEqual(await p.evaluate(() => cliques), [["Alfa", "Texto em edição"]]);
        await p.close();
    });
    await t.test("ao substituir a conversa o RX só consulta o novo editor no próximo comando", async () => {
        const p = await prepararConversa("Rascunho antigo");
        await p.evaluate(() => {
            const antigo = document.querySelector("[contenteditable]");
            antigo.focus();
            window.consultasAntigas = 0;
            antigo.getBoundingClientRect = () => { consultasAntigas++; return new DOMRect(); };
            antigo.remove();
        });
        await quadro(p);
        await p.evaluate(() => {
            document.querySelector("footer").insertAdjacentHTML("afterbegin",
                '<div contenteditable="true" role="textbox">Novo texto</div>');
        });
        await p.locator("footer button").click();
        await p.waitForFunction(() => cliques.length > 0);
        assert.deepEqual(await p.evaluate(() => cliques), [["Alfa", "Novo texto\nAtendimento: Teste A |"]]);
        assert.equal(await p.evaluate(() => consultasAntigas), 0);
        await p.close();
    });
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
    for(const [momento,trocar,esperado] of [
        ["controle",false,"Atalho"],
        ["deleteContentBackward",true,""],
        ["insertFromPaste",true,"Rascunho de Beta"],
        ["insertFromPaste",false,"Atalho editado"]
    ]) await t.test("atalho preserva a conversa e a digitação após "+momento+" / "+esperado,async()=>{
        const p=await prepararConversa("",{shortcuts:[{label:"Teste",text:"Atalho"}]});
        await p.evaluate(({momento,trocar,esperado})=>{
            const campo=document.querySelector("[contenteditable]");
            campo.addEventListener("input",function mudou(e){
                if(e.inputType!==momento) return;
                campo.removeEventListener("input",mudou);
                if(trocar) document.querySelector("#main header").innerHTML='<span title="Beta">Beta</span>';
                campo.innerText=esperado;
            });
        },{momento,trocar,esperado});
        await executar(p,"atalhos");
        await p.locator("#rxwa-shortcut-panel button").first().click();
        await p.waitForSelector("#rxwa-toast.show");
        assert.equal(await p.locator("[contenteditable]").innerText(),esperado);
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

test("Avisos de mensagens no WhatsApp do Editor, sem depender da extensão RX", async t => {
    const script=ler("avisos-whatsapp.js");
    const browser=await navegador().chromium.launch({channel:"msedge",headless:true});
    t.after(()=>browser.close());
    const contexto=await browser.newContext({offline:true,serviceWorkers:"block"});
    const erros=[];
    const html=`<!doctype html><meta charset="utf-8"><title>(15) WhatsApp</title>
        <div id="pane-side"><div role="row" id="equipe">
            <img width="40" height="40"><span dir="auto" title="Equipe">Equipe</span>
            <span data-testid="last-msg">Anterior</span><span aria-label="2 mensagens não lidas">2</span>
        </div></div>
        <div id="main"><header><span title="Equipe">Equipe</span></header>
            <div class="message-in" data-id="false_chat_1"><span class="selectable-text">Anterior</span></div>
        </div>`;
    await contexto.route("**/*",rota=>rota.fulfill({contentType:"text/html",body:html}));
    await contexto.addInitScript(()=>{
        window.eventos=[];
        window.configurar=(previa=true,foco=false)=>window.config?.({data:{tipo:"pmvni-whatsapp-config",previa,foco}});
        window.chrome.webview={
            postMessage:e=>eventos.push(e),
            addEventListener:(nome,fn)=>{if(nome==="message")window.config=fn;}
        };
        window.receber=(texto,n)=>{
            document.querySelector("#equipe [data-testid]").textContent=texto;
            const selo=document.querySelector("#equipe [aria-label]");
            selo.setAttribute("aria-label",n+" mensagens não lidas");
            selo.textContent=String(n);
        };
    });
    const pagina=async(url="https://web.whatsapp.com/",iniciar=true)=>{
        const p=await contexto.newPage();
        p.setDefaultTimeout(3000);
        p.on("pageerror",e=>erros.push(e.message));
        await p.addInitScript({content:script});
        await p.goto(url);
        await p.evaluate(async iniciar=>{
            const avatar=document.querySelector("img");
            avatar.src=document.createElement("canvas").toDataURL();
            await avatar.decode();
            if(iniciar) configurar();
        },iniciar);
        return p;
    };
    await t.test("ignora páginas externas e iframes mesmo com a mesma lista",async()=>{
        const p=await pagina("https://web.whatsapp.com.exemplo.invalid/");
        const f=await Promise.all([p.waitForEvent("framenavigated",{predicate:f=>f!==p.mainFrame()}),
            p.evaluate(()=>{const f=document.createElement("iframe");f.src="https://web.whatsapp.com/";document.body.append(f);})]);
        await f[0].waitForSelector("#equipe");
        for(const alvo of [p,f[0]]){
            await alvo.evaluate(()=>{configurar();receber("Outra origem",3);});
            await quadro(alvo);
            assert.deepEqual(await alvo.evaluate(()=>eventos),[]);
        }
        await p.close();
    });
    await t.test("ignora a carga inicial e avisa cada aumento na mesma conversa sem esperar pelo título",async()=>{
        const p=await pagina();
        assert.deepEqual(await p.evaluate(()=>eventos),[{tipo:"pmvni-whatsapp-pronto"}]);
        await p.evaluate(()=>receber("Texto novo",3));
        await p.waitForFunction(()=>eventos.length===2);
        await p.evaluate(()=>receber("Texto novo",4));
        await p.waitForFunction(()=>eventos.length===3);
        const [a,b]=await p.evaluate(()=>eventos.slice(1));
        assert.equal(a.tipo,"pmvni-whatsapp-aviso");
        assert.equal(a.nome,"Equipe");
        assert.equal(a.mensagem,"Texto novo");
        assert.notEqual(a.id,b.id);
        assert.match(a.foto,/^data:image\/png;base64,/);
        assert.deepEqual(await p.evaluate(async src=>{
            const img=new Image();img.src=src;await img.decode();return [img.width,img.height];
        },a.foto),[64,64]);
        await p.close();
    });
    await t.test("a própria linha traz o contador depois do nome e da hora, sem selo separado",async()=>{
        const p=await pagina(undefined,false);
        await p.evaluate(()=>{
            const item=document.querySelector("#equipe");
            item.setAttribute("role","listitem");
            item.querySelector("[aria-label]").remove();
            item.setAttribute("aria-label","Sala 12, 10:45, 1 mensagem não lida");
            configurar();
            item.querySelector("[data-testid]").textContent="Chegou na linha";
            item.setAttribute("aria-label","Sala 12, 10:46, 2 mensagens não lidas");
        });
        await p.waitForFunction(()=>eventos.length>1);
        await p.evaluate(()=>document.querySelector("#equipe").setAttribute("aria-label","Sala 12, 11:00, 2 mensagens não lidas"));
        await quadro(p);
        assert.deepEqual(await p.evaluate(()=>eventos.slice(1).map(e=>[e.tipo,e.nome,e.mensagem])),
            [["pmvni-whatsapp-aviso","Equipe","Chegou na linha"]]);
        await p.close();
    });
    await t.test("saída e rascunho cancelam o aviso pelo contador sem expor detalhes mesmo com prévias ocultas",async()=>{
        const p=await pagina();
        await p.evaluate(()=>{
            configurar(false,false);
            document.querySelector("#equipe").insertAdjacentHTML("beforeend",'<i data-icon="msg-dblcheck"></i>');
            receber("Enviada",3);
        });
        await p.waitForFunction(()=>eventos.length>1);
        await p.evaluate(()=>{
            document.querySelector("[data-icon]").remove();
            receber("Rascunho: texto reservado",4);
        });
        await p.waitForFunction(()=>eventos.length>2);
        assert.deepEqual(await p.evaluate(()=>eventos.slice(1)),
            [{tipo:"pmvni-whatsapp-silenciado"},{tipo:"pmvni-whatsapp-silenciado"}]);
        await p.close();
    });
    await t.test("a prévia da lista separa o texto do título do ícone e do contador de não lidas",async()=>{
        const p=await pagina();
        await p.evaluate(()=>receber("Anterior",1));
        await quadro(p);
        await p.evaluate(()=>{
            document.querySelector("#equipe").innerHTML='<span dir="auto" title="Equipe">Equipe</span>'+
                '<span dir="ltr"><span data-icon="status-dblcheck"><svg><title>wds-ic-delivered</title></svg></span>'+
                '<span dir="auto">Recebemos seu pedido.</span><span aria-label="2 mensagens não lidas"><span>2</span></span></span>';
        });
        await p.waitForFunction(()=>eventos.length>=2);
        assert.deepEqual(await p.evaluate(()=>eventos.slice(1).map(e=>e.mensagem)),["Recebemos seu pedido."]);
        await p.close();
    });
    await t.test("mantém emoji e número da mensagem mesmo quando o contador tem o mesmo valor",async()=>{
        const p=await pagina();
        await p.evaluate(()=>{
            document.querySelector("#equipe").innerHTML='<span dir="auto" title="Equipe">Equipe</span>'+
                '<span data-testid="cell-frame-secondary"><svg><title>wds-ic-read</title></svg>'+
                '<span>Ana: <img class="emoji" alt="👍"><br>Portão 3</span><span data-testid="unread-count">3</span></span>';
        });
        await p.waitForFunction(()=>eventos.length>=2);
        assert.deepEqual(await p.evaluate(()=>eventos.slice(1).map(e=>e.mensagem)),["Ana: 👍 Portão 3"]);
        await p.close();
    });
    await t.test("ignora o número dentro do selo e aceita uma mensagem só de números",async()=>{
        const p=await pagina();
        await p.evaluate(()=>{
            document.querySelector("#equipe").innerHTML='<span dir="auto" title="Equipe">Equipe</span>'+
                '<span aria-label="3 mensagens não lidas"><span dir="auto">3</span></span><span dir="auto">2026</span>';
        });
        await p.waitForFunction(()=>eventos.length>=2);
        assert.deepEqual(await p.evaluate(()=>eventos.slice(1).map(e=>e.mensagem)),["2026"]);
        await p.close();
    });
    await t.test("não avisa por rolagem, conversa silenciada ou em foco e respeita a opção de privacidade",async()=>{
        const p=await pagina();
        await p.evaluate(()=>{
            const outra=document.querySelector("#equipe").cloneNode(true);
            outra.id="outra";outra.querySelector("[title]").title="Histórico";
            document.querySelector("#pane-side").prepend(outra);
            document.querySelector("#equipe").insertAdjacentHTML("beforeend",'<i data-icon="muted"></i>');
            receber("Silenciada",3);
        });
        await p.waitForFunction(()=>eventos.length>1);
        assert.deepEqual(await p.evaluate(()=>eventos.slice(1)),[{tipo:"pmvni-whatsapp-silenciado"}]);
        await p.evaluate(()=>{
            document.querySelector("[data-icon]").remove();
            configurar(true,true);receber("Em foco",4);
        });
        await quadro(p);
        await p.evaluate(()=>{configurar(false,false);receber("Não expor",5);});
        await p.waitForFunction(()=>eventos.length>=3);
        const avisos=await p.evaluate(()=>eventos.slice(2));
        assert.equal(avisos.length,1);
        assert.deepEqual(avisos[0],{tipo:"pmvni-whatsapp-aviso",id:avisos[0].id,nome:"",mensagem:"",foto:""});
        await p.close();
    });
    await t.test("em foco avisa uma vez quando a primeira conversa fica pronta e ignora a carga inicial",async()=>{
        const p=await pagina(undefined,false);
        await p.evaluate(()=>{
            const lista=document.querySelector("#pane-side");
            lista.remove();
            configurar(true,true);
            document.body.prepend(lista);
        });
        await p.waitForFunction(()=>eventos.length>0);
        await p.evaluate(()=>receber("Já lida",3));
        await quadro(p);
        assert.deepEqual(await p.evaluate(()=>eventos),[{tipo:"pmvni-whatsapp-pronto"}]);
        await p.close();
    });
    await t.test("em foco dispensa as varreduras, ao sair captura a lista e o painel atuais antes de avisar",async()=>{
        const p=await pagina();
        await p.evaluate(()=>{
            configurar(true,true);
            window.varreduras=0;
            const consultar=Element.prototype.querySelectorAll;
            Element.prototype.querySelectorAll=function(...args) {
                if (this.id==="pane-side" || this.id==="main") varreduras++;
                return consultar.apply(this,args);
            };
            receber("Lida em foco",3);
            document.querySelector("#main").insertAdjacentHTML("beforeend",
                '<div class="message-in" data-id="false_chat_2"><span class="selectable-text">Em foco</span></div>');
        });
        await quadro(p);
        await p.evaluate(()=>receber("Ainda em foco",4));
        await quadro(p);
        assert.equal(await p.evaluate(()=>varreduras),0);
        await p.evaluate(()=>{configurar(true,false);receber("Chegou depois",5);});
        await p.waitForFunction(()=>eventos.length===2);
        await p.evaluate(()=>document.querySelector("#main").insertAdjacentHTML("beforeend",
            '<div class="message-in" data-id="false_chat_3"><span class="selectable-text">Nova no painel</span></div>'));
        await p.waitForFunction(()=>eventos.length===3);
        assert.deepEqual(await p.evaluate(()=>eventos.slice(1).map(e=>e.mensagem)),["Chegou depois","Nova no painel"]);
        await p.close();
    });
    await t.test("reconhece contato novo abaixo de uma conversa fixada e o título pode chegar depois",async()=>{
        const p=await pagina();
        await p.evaluate(()=>document.querySelector("#pane-side").insertAdjacentHTML("beforeend",
            '<div role="listitem"><span dir="auto" title="Outro">Outro</span>'+
            '<span title="Bom dia">Bom dia</span><span aria-label="1 unread message">1</span></div>'));
        await quadro(p);
        assert.equal(await p.evaluate(()=>eventos.length),1);
        await p.evaluate(()=>{document.title="(16) WhatsApp";});
        await quadro(p);
        assert.deepEqual(await p.evaluate(()=>eventos.slice(1).map(e=>[e.nome,e.mensagem,e.foto])),
            [["Outro","Bom dia",""]]);
        await p.close();
    });
    await t.test("não anuncia histórico sincronizado com data antiga ou conteúdo de uma citação",async()=>{
        const p=await pagina();
        await p.evaluate(()=>{
            receber("Histórico",6);
            document.querySelector("#equipe").insertAdjacentHTML("beforeend",
                '<span data-testid="cell-frame-meta">Ontem</span>');
            document.querySelector("#main").insertAdjacentHTML("beforeend",
                '<div class="message-in" data-id="false_chat_5"><div data-pre-plain-text="[10:05, 01/02/2021]">'+
                '<span class="selectable-text">Mais uma antiga</span></div></div>');
        });
        await p.waitForFunction(()=>eventos.length>1);
        assert.deepEqual(await p.evaluate(()=>eventos.slice(1)),[{tipo:"pmvni-whatsapp-silenciado"}]);
        await p.evaluate(()=>document.querySelector("#main").insertAdjacentHTML("beforeend",
            '<div class="message-in" data-id="false_chat_6"><div data-testid="quoted-message">'+
            '<span class="selectable-text">Texto citado</span></div><span class="selectable-text">Mensagem atual</span></div>'));
        await p.waitForFunction(()=>eventos.length>2);
        assert.deepEqual(await p.evaluate(()=>eventos.slice(2).map(e=>e.mensagem)),["Mensagem atual"]);
        await p.close();
    });
    await t.test("painel em segundo plano ignora histórico, saída, troca e duplicação pela lista",async()=>{
        const p=await pagina();
        await p.evaluate(()=>{
            const painel=document.querySelector("#main");
            painel.querySelector(".message-in").insertAdjacentHTML("beforebegin",
                '<div class="message-in" data-id="false_chat_0">Antiga</div>');
            painel.insertAdjacentHTML("beforeend",'<div class="message-out" data-id="true_chat_2">Saída</div>');
        });
        await quadro(p);
        await p.evaluate(()=>document.querySelector("#main").insertAdjacentHTML("beforeend",
            '<div class="message-in" data-id="false_chat_3"><span class="selectable-text">Chegou</span></div>'));
        await p.waitForFunction(()=>eventos.length>=2);
        await p.evaluate(()=>receber("Chegou",3));
        await quadro(p);
        await p.evaluate(()=>{
            document.querySelector("header span").title="Outra";
            document.querySelector("#main").insertAdjacentHTML("beforeend",
                '<div class="message-in" data-id="false_outra_1"><span class="selectable-text">Histórico</span></div>');
        });
        await quadro(p);
        assert.deepEqual(await p.evaluate(()=>eventos.slice(1).map(e=>[e.nome,e.mensagem])),[["Equipe","Chegou"]]);
        await p.close();
    });
    assert.deepEqual(erros,[]);
});
