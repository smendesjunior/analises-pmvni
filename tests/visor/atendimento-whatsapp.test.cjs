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
const atendimento = ler("atendimento-whatsapp.js");
const assinatura = "Atendimento: Teste A | Prefeitura de teste";
const assinar = (texto, nome = "Teste A") => texto + "\n\nAtendimento: " + nome + " | Prefeitura de teste";
const executar = (alvo, acao, dados = null) => alvo.evaluate("(" + atendimento + ")(" +
    JSON.stringify(acao) + "," + JSON.stringify(dados) + ")");
const quadro = p => p.evaluate(() => new Promise(ok => requestAnimationFrame(() => requestAnimationFrame(() => ok(true)))));

// O documento é o mesmo durante a troca de atendente e nas reaplicações da configuração.
const montar = (p, opcoes = {}) => executar(p, "configurar", {
    enabled: true,
    attendants: [{id:"a",name:"Teste A"}, {id:"b",name:"Teste B"}],
    activeAttendantId: "a",
    companyName: "Prefeitura de teste",
    signatureEnabled: true,
    signatureTemplate: "Atendimento: {atendente} | {empresa}",
    signatureCooldownMinutes: 0,
    signatureEveryMessages: 1,
    conversationResetMinutes: 30,
    shortcuts: [{label:"Opção",text:"Não inserir"}],
    ...opcoes
});

test("Atendimento integrado no Edge com conversas simuladas, sem rede", async t => {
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
    await t.test("o visual só aparece com a lista, preserva o rascunho e restaura as cores ao desligar", async () => {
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
        assert.equal(await cor("#main"), "rgb(255, 255, 255)");
        assert.equal(await cor(".message-in"), "rgb(238, 238, 238)");
        await visual(false);
        assert.equal(await cor("#main"), papel);
        assert.equal(await cor(".message-in"), mensagem);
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
    await t.test("o tema do Editor colore só os balões, inclusive os agrupados e os inseridos depois", async () => {
        const p = await pagina();
        await p.setContent('<!doctype html><div id="app"><div><div id="pane-side"></div><div id="main">' +
            '<div data-asset-chat-background style="background:linear-gradient(red,blue)"></div>' +
            '<div class="message-in"><div data-testid="msg-container"><span data-icon="tail-in"></span>' +
            '<span data-testid="msg-text">Recebida</span></div></div>' +
            '<div class="message-out"><div id="grupo" style="background:#d9fdd3">' +
            '<span class="selectable-text" style="color:black">Enviada <a href="#">link</a></span>' +
            '<span data-testid="msg-meta">16:00</span></div><button>Reagir</button></div>' +
            '<footer style="background:#abc"><div contenteditable="true">Teste</div></footer></div></div></div>');
        await p.evaluate(() => {
            window.chrome ??= {};
            window.chrome.webview = {addEventListener(tipo, fn) {
                if (tipo === "message") window.visual = integrado => fn({data:{tipo:"pmvni-whatsapp-visual", integrado}});
            }};
        });
        const script = ler("../MainWindow.WhatsApp.cs").match(/static string ScriptTemaWhatsApp\(\)[\s\S]*?return \$\$"""([\s\S]*?)""";/)[1]
            .replace("{{JsonSerializer.Serialize(leitor.ReadToEnd())}}", () => JSON.stringify(ler("tema-whatsapp.css")));
        await p.evaluate(script);
        await p.evaluate(() => visual(true));
        const estilo = (seletor, nome = "background-color") =>
            p.locator(seletor).evaluate((el, prop) => getComputedStyle(el).getPropertyValue(prop), nome);
        for (const colorScheme of ["light", "dark"]) {
            await p.emulateMedia({colorScheme});
            assert.equal(await estilo("[data-asset-chat-background]", "background-image"), "none");
            assert.equal(await estilo("[data-testid=msg-container]"), "rgb(238, 238, 238)");
            assert.equal(await estilo("[data-icon=tail-in]", "color"), "rgb(238, 238, 238)");
            assert.equal(await estilo("[data-testid=msg-text]", "color"), "rgb(10, 10, 10)");
            assert.equal(await estilo("#grupo"), "rgb(60, 80, 58)");
            assert.equal(await estilo("#grupo a", "color"), "rgb(255, 255, 255)");
            assert.equal(await estilo("[data-testid=msg-meta]", "color"), "rgb(216, 220, 216)");
            assert.equal(await estilo(".message-out"), "rgba(0, 0, 0, 0)");
            assert.equal(await estilo("footer"), "rgb(170, 187, 204)");
        }
        const inserir = id => p.locator("#main").evaluate((main, id) =>
            main.insertAdjacentHTML("beforeend", '<div data-id="true_exemplo"><div id="' + id +
                '" style="background:orange"><span data-pre-plain-text>Teste</span></div></div>'), id);
        await inserir("nova");
        assert.equal(await estilo("#nova"), "rgb(60, 80, 58)");
        await p.evaluate(() => visual(false));
        await inserir("desligada");
        assert.equal(await p.locator("#desligada[data-pmvni-balao]").count(), 0);
        assert.equal(await estilo("#grupo"), "rgb(217, 253, 211)");
        await p.evaluate(() => visual(true));
        assert.equal(await estilo("#desligada"), "rgb(60, 80, 58)");
        await p.emulateMedia({forcedColors:"active"});
        await quadro(p);
        assert.equal(await estilo("#main", "--pmvni-wa-enviada"), "");
        await inserir("contraste");
        assert.equal(await p.locator("#contraste[data-pmvni-balao]").count(), 0);
        await p.close();
    });
    await t.test("ignora outro domínio e quadro secundário mesmo na origem do WhatsApp", async () => {
        const p = await pagina("https://web.whatsapp.com.exemplo.invalid/");
        const quadroSecundario = p.waitForEvent("framenavigated", { predicate: frame => frame !== p.mainFrame() });
        await p.evaluate(() => {
            const f = document.createElement("iframe");
            f.src = "https://web.whatsapp.com/";
            document.body.append(f);
        });
        const f = await quadroSecundario;
        for (const alvo of [p, f]) {
            assert.equal(await montar(alvo), false);
            assert.equal(await executar(alvo, "estado"), false);
            assert.equal(await executar(alvo, "atalho", "Não inserir"), false);
            assert.equal(await alvo.locator("[contenteditable]").innerText(), "Rascunho");
        }
        await p.close();
    });
    await t.test("reaplicar as opções mantém a seleção e apenas um manipulador de envio", async () => {
        const p = await prepararConversa("Rascunho");
        await p.locator("[contenteditable]").evaluate(el => {
            el.focus();
            getSelection().setBaseAndExtent(el.firstChild, 1, el.firstChild, 5);
        });
        for (let i = 0; i < 3; i++) {
            await montar(p, { activeAttendantId: "b" });
            assert.equal(await executar(p, "estado"), true);
        }
        assert.deepEqual(await p.evaluate(() => [document.activeElement.innerText, getSelection().toString()]), ["Rascunho", "ascu"]);
        await p.locator("footer button").click();
        await p.waitForFunction(() => cliques.length > 0);
        assert.deepEqual(await p.evaluate(() => cliques), [["Alfa",assinar("Rascunho", "Teste B")]]);
        await p.close();
    });
    await t.test("não escolhe o primeiro atendente sem um perfil ativo", async () => {
        for (const activeAttendantId of ["", "ausente"]) {
            const p = await prepararConversa("Atenção", { activeAttendantId });
            await p.locator("[contenteditable]").press("Enter");
            await p.waitForSelector("#pmvni-atendimento-aviso[data-kind=error]");
            assert.equal(await p.locator("[contenteditable]").innerText(), "Atenção");
            assert.deepEqual(await p.evaluate(() => cliques), []);
            await p.close();
        }
    });
    await t.test("não intercepta Shift, Ctrl, Alt, Meta ou composição com Enter", async () => {
        const p = await prepararConversa("Mensagem");
        const liberadas = await p.locator("[contenteditable]").evaluate(el =>
            ["shiftKey", "ctrlKey", "altKey", "metaKey", "isComposing"].map(tecla =>
                el.dispatchEvent(new KeyboardEvent("keydown", {key:"Enter", [tecla]: true, cancelable: true, bubbles: true}))));
        assert.deepEqual(liberadas, [true,true,true,true,true]);
        assert.deepEqual(await p.evaluate(() => cliques), []);
        await p.close();
    });
    async function prepararConversa(texto, opcoes) {
        const p=await pagina();
        await p.evaluate(() => localStorage.removeItem("pmvni.atendimento.estado"));
        assert.equal(await executar(p, "estado"), false);
        assert.equal(await montar(p, opcoes), true);
        assert.equal(await executar(p, "estado"), true);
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
                if(!e.target.matches('[aria-label="Enviar"],[aria-label="Send"]')) return;
                const contexto=e.target.closest('footer,[role=dialog]') || document;
                const campo=contexto.querySelector("[contenteditable]");
                // O innerText do Edge coloca duas quebras entre parágrafos adjacentes.
                // No modelo enviado, cada parágrafo corresponde a uma linha, inclusive <p><br></p>.
                const blocos=[...campo.childNodes];
                const corpo=blocos.length && blocos.every(el=>el.nodeName==="P")
                    ? blocos.map(el=>el.innerText==="\n" ? "" : el.innerText).join("\n")
                    : campo.innerText;
                cliques.push([e.target.textContent,corpo]);
            });
        },texto);
        return p;
    }
    await t.test("o atendimento ignora atualizações da conversa e não consulta o editor quando desligado", async () => {
        const p = await prepararConversa("Texto em edição");
        await p.locator("[contenteditable]").focus();
        for (const ligado of [true, false]) {
            await montar(p, {enabled: ligado});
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
    await t.test("ao substituir a conversa o atendimento só consulta o novo editor no próximo comando", async () => {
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
        assert.deepEqual(await p.evaluate(() => cliques), [["Alfa", assinar("Novo texto")]]);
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
                        if(!linha) paragrafo.append(document.createElement("br"));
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
            await p.waitForFunction(()=>cliques.length || document.querySelector("#pmvni-atendimento-aviso[data-kind=error]"));
            assert.deepEqual(await p.evaluate(()=>cliques),[["Alfa",assinar("boa tarde")]]);
            assert.deepEqual(await p.evaluate(()=>colagens),["\n\n"+assinatura]);
            assert.equal(await p.locator("#pmvni-atendimento-aviso").count(),0);
            await p.close();
        }
    });
    await t.test("reconhece a assinatura de várias linhas quando a colagem cria parágrafos",async()=>{
        const p=await conversaControlada("paragrafos");
        await p.locator("[contenteditable]").press("Enter");
        await p.waitForFunction(()=>cliques.length || document.querySelector("#pmvni-atendimento-aviso[data-kind=error]"));
        assert.deepEqual(await p.evaluate(()=>cliques),[["Alfa","boa tarde\n\nTeste A\nSetor de teste"]]);
        assert.deepEqual(await p.evaluate(()=>colagens),["\n\nTeste A\nSetor de teste"]);
        assert.equal(await p.locator("[contenteditable] > p:nth-child(2) > br:only-child").count(), 1);
        assert.deepEqual(await p.locator("[contenteditable] > p").allTextContents(), ["boa tarde","","Teste A","Setor de teste"]);
        await p.close();
    });
    await t.test("uma tentativa já assinada no Lexical mantém o parágrafo vazio sem colar outra assinatura",async()=>{
        const p=await conversaControlada("paragrafos");
        await p.locator("[contenteditable]").evaluate(el => {
            el.insertAdjacentHTML("beforeend",'<p><br></p><p>Teste A</p><p>Setor de teste</p>');
        });
        await p.locator("footer button").click();
        await p.waitForFunction(()=>cliques.length || document.querySelector("#pmvni-atendimento-aviso[data-kind=error]"));
        assert.deepEqual(await p.evaluate(()=>cliques),[["Alfa","boa tarde\n\nTeste A\nSetor de teste"]]);
        assert.deepEqual(await p.evaluate(()=>colagens),[]);
        await p.close();
    });
    await t.test("o Lexical recupera a separação antiga sem reescrever os trechos em negrito", async () => {
        const p = await prepararConversa("");
        await p.locator("[contenteditable]").evaluate((campo, assinatura) => {
            campo.dataset.lexicalEditor = "true";
            campo.innerHTML = '<p><strong>Texto</strong></p><p><strong>' + assinatura + '</strong></p>';
            const ultimo = campo.lastElementChild;
            window.colagens = [];
            campo.addEventListener("paste", e => {
                e.preventDefault();
                const s = getSelection();
                const texto = e.clipboardData.getData("text/plain");
                colagens.push(texto);
                if (texto === "\n" && s.isCollapsed && s.anchorOffset === 0 && ultimo.contains(s.anchorNode))
                    ultimo.insertAdjacentHTML("beforebegin", "<p><br></p>");
            });
        }, assinatura);
        await p.locator("[contenteditable]").press("Enter");
        await p.waitForFunction(() => cliques.length || document.querySelector("#pmvni-atendimento-aviso[data-kind=error]"));
        assert.deepEqual(await p.evaluate(() => colagens), ["\n"]);
        assert.deepEqual(await p.evaluate(() => cliques), [["Alfa", assinar("Texto")]]);
        assert.deepEqual(await p.locator("[contenteditable] strong").allTextContents(), ["Texto", assinatura]);
        await p.close();
    });
    await t.test("distingue a recusa da assinatura de alteração real no rascunho ou no destinatário",async()=>{
        for(const modo of ["recusar","editar","trocar"]){
            const p=await conversaControlada(modo);
            await p.locator("[contenteditable]").press("Enter");
            await p.waitForFunction(()=>cliques.length || document.querySelector("#pmvni-atendimento-aviso[data-kind=error]"));
            assert.deepEqual(await p.evaluate(()=>cliques),[]);
            assert.match(await p.locator("#pmvni-atendimento-aviso").innerText(),
                modo==="recusar" ? /inserir a assinatura/ : /conversa ou a mensagem mudou/);
            assert.equal(await p.locator("[contenteditable] span").innerText(),modo==="editar"?"boa noite":"boa tarde");
            assert.equal(await p.evaluate(()=>colagens.length),1);
            await p.close();
        }
    });
    await t.test("conserva a citação da assinatura no corpo da mensagem e assina só no fim",async()=>{
        const texto="Digite Atendimento: Teste A | Prefeitura de teste para buscar.";
        const p=await prepararConversa(texto);
        await p.locator("[contenteditable]").press("Enter");
        await p.waitForFunction(()=>cliques.length>0);
        assert.deepEqual(await p.evaluate(()=>cliques),[["Alfa",assinar(texto)]]);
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
        assert.equal(cliques[0][1],assinar("Proposta"));
        assert.equal(await p.locator("[contenteditable] strong").first().innerText(),"Proposta");
        await p.close();
    });
    await t.test("uma nova tentativa mantém só uma assinatura e uma linha em branco",async()=>{
        for(const texto of ["Resposta\n"+assinatura,assinar("Resposta")]){
            const p=await prepararConversa(texto);
            await p.locator("[contenteditable]").press("Enter");
            await p.waitForFunction(()=>cliques.length>0);
            assert.deepEqual(await p.evaluate(()=>cliques),[["Alfa",assinar("Resposta")]]);
            await p.close();
        }
    });
    for (const editar of [false,true]) await t.test("troca de atendente após falha, assinatura editada="+editar, async()=>{
        const corpo = "Citação: " + assinatura + "\nResposta";
        const p = await prepararConversa(corpo);
        const campo = p.locator("[contenteditable]");
        await p.locator("footer button").evaluate(el => el.disabled=true);
        await campo.press("Enter");
        await p.waitForSelector("#pmvni-atendimento-aviso[data-kind=error]");
        assert.equal(await campo.innerText(),assinar(corpo));
        await montar(p,{activeAttendantId:"b"});
        await p.evaluate(()=>{
            document.querySelector("footer button").disabled=false;
            document.getElementById("pmvni-atendimento-aviso").remove();
        });
        if (editar) await campo.evaluate(el=>el.lastChild.appendData(" editada"));
        await campo.press("Enter");
        await p.waitForFunction(()=>cliques.length || document.querySelector("#pmvni-atendimento-aviso[data-kind=error]"));
        if (editar) {
            assert.equal(await campo.innerText(),assinar(corpo)+" editada");
            assert.deepEqual(await p.evaluate(()=>cliques),[]);
        } else assert.deepEqual(await p.evaluate(()=>cliques),[["Alfa",assinar(corpo,"Teste B")]]);
        await campo.fill("Novo rascunho");
        await campo.press("Enter");
        await p.waitForFunction(()=>cliques.at(-1)?.[1].startsWith("Novo rascunho"));
        assert.deepEqual(await p.evaluate(()=>cliques.at(-1)),["Alfa",assinar("Novo rascunho","Teste B")]);
        await p.close();
    });
    await t.test("atalho insere junto à seleção sem apagar a seleção, a formatação ou o rascunho",async()=>{
        const p = await prepararConversa("Início");
        const campo = p.locator("[contenteditable]");
        await campo.evaluate(el=>{
            el.innerHTML="<strong>Início</strong> e fim";
            el.focus();
            getSelection().setBaseAndExtent(el.lastChild,0,el.lastChild,2);
        });
        await executar(p,"atalho"," aqui");
        await p.waitForSelector("#pmvni-atendimento-aviso");
        assert.equal(await campo.innerText(),"Início e aqui fim");
        assert.equal(await campo.locator("strong").innerText(),"Início");
        assert.deepEqual(await p.evaluate(()=>cliques),[]);
        await p.close();
    });
    await t.test("recusa do atalho pelo editor controlado mantém integralmente o rascunho",async()=>{
        const p = await conversaControlada("recusar");
        await executar(p,"atalho","Atalho");
        await p.waitForSelector("#pmvni-atendimento-aviso[data-kind=error]");
        assert.equal(await p.locator("[contenteditable]").innerText(),"boa tarde");
        await p.close();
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
        await p.waitForFunction(()=>cliques.length>0 || document.querySelector("#pmvni-atendimento-aviso[data-kind=error]"));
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
        await executar(p, "atalho", "Atalho");
        await p.waitForSelector("#pmvni-atendimento-aviso");
        assert.equal(await p.locator("[contenteditable]").innerText(),esperado);
        assert.deepEqual(await p.evaluate(()=>cliques),[]);
        await p.close();
    });
    await t.test("recusa atalhos inválidos, com atendimento desligado ou sem conversa aberta", async () => {
        const p = await prepararConversa("Rascunho", {enabled:false});
        assert.equal(await executar(p, "atalho", "Teste"), false);
        await montar(p);
        for (const valor of [null, "   ", {text:"Teste"}])
            assert.equal(await executar(p, "atalho", valor), false);
        assert.equal(await p.locator("[contenteditable]").innerText(), "Rascunho");
        await p.locator("footer").evaluate(el => el.remove());
        assert.equal(await executar(p, "atalho", "Teste"), false);
        assert.deepEqual(await p.evaluate(() => cliques), []);
        await p.close();
    });
    await t.test("o atalho preserva as linhas e só recebe a assinatura ao confirmar o envio", async () => {
        const texto = "Bom dia\n\nDocumentos do processo\n• Projeto\n• Memorial";
        const p = await prepararConversa("", {shortcuts:[{label:"Documentos",text:texto}]});
        assert.equal(await executar(p, "atalho", texto), true);
        assert.equal(await executar(p, "atalho", texto), false);
        await p.waitForSelector("#pmvni-atendimento-aviso");
        assert.equal(await p.locator("[contenteditable]").innerText(), texto);
        assert.deepEqual(await p.evaluate(() => cliques), []);
        await p.locator("[contenteditable]").press("Enter");
        await p.waitForFunction(() => cliques.length > 0);
        assert.deepEqual(await p.evaluate(() => cliques), [["Alfa",assinar(texto)]]);
        await p.close();
    });
    await t.test("assina todos os envios seguidos mesmo com frequência ou desativação antigas e ao trocar de atendente", async () => {
        const antigas = {signatureEveryMessages: 100, signatureCooldownMinutes: 120, conversationResetMinutes: 60};
        const p = await prepararConversa("", antigas);
        const esperados = [];
        for (const [indice, texto] of ["Um", "Dois", "Três", "Quatro", "Cinco"].entries()) {
            if (indice === 2) await montar(p, {...antigas, signatureEnabled:false});
            if (indice === 4) await montar(p, {activeAttendantId:"b"});
            const campo = p.locator("[contenteditable]");
            await campo.fill(texto);
            if (indice % 2) await p.locator("footer button").click();
            else await campo.press("Enter");
            await p.waitForFunction(n => cliques.length > n, indice);
            esperados.push(["Alfa", assinar(texto, indice === 4 ? "Teste B" : "Teste A")]);
            assert.deepEqual(await p.evaluate(() => cliques), esperados);
        }
        assert.equal(await p.evaluate(() => localStorage.getItem("pmvni.atendimento.estado")), null);
        await p.close();
    });
    await t.test("assina mesmo sem nome ou telefone do contato e preserva os parágrafos digitados", async () => {
        const texto = "Bom dia!\n\nA análise está em andamento.\nRetornaremos em breve.";
        const p = await prepararConversa(texto);
        await p.locator("#main header").evaluate(el => el.remove());
        await p.locator("footer button").click();
        await p.waitForFunction(() => cliques.length > 0);
        assert.deepEqual(await p.evaluate(() => cliques), [["Alfa", assinar(texto)]]);
        await p.close();
    });
    await t.test("assina a legenda no diálogo de mídia sem enviar o rascunho da conversa", async () => {
        for (const [placeholder, acao] of [["Adicione uma legenda","Enviar"], ["Add a caption","Send"]]) {
            const p = await prepararConversa("Rascunho principal");
            await p.locator("footer [contenteditable]").focus();
            await p.evaluate(({placeholder, acao}) => {
                document.body.insertAdjacentHTML("beforeend", '<div role="dialog"><div role="textbox" ' +
                    'contenteditable="true" aria-placeholder="' + placeholder + '">Planta revisada</div>' +
                    '<button aria-label="' + acao + '">Mídia</button></div>');
            }, {placeholder, acao});
            if (acao === "Enviar") await p.locator("[role=dialog] button").click();
            else await p.locator("[role=dialog] [contenteditable]").press("Enter");
            await p.waitForFunction(() => cliques.length || document.querySelector("#pmvni-atendimento-aviso[data-kind=error]"));
            assert.deepEqual(await p.evaluate(() => cliques), [["Mídia", assinar("Planta revisada")]]);
            assert.equal(await p.locator("footer [contenteditable]").innerText(), "Rascunho principal");
            await p.close();
        }
    });
    await t.test("uma prévia de mídia com duas ações Enviar não dispara o envio em outro painel", async () => {
        const p = await prepararConversa("Rascunho principal");
        await p.evaluate(() => document.body.insertAdjacentHTML("beforeend",
            '<div role="dialog"><div contenteditable="true" aria-placeholder="Adicione uma legenda">Legenda</div>' +
            '<button aria-label="Enviar">Mídia 1</button><button aria-label="Enviar">Mídia 2</button></div>'));
        await p.locator("[role=dialog] [contenteditable]").press("Enter");
        await p.waitForFunction(() => cliques.length || document.querySelector("#pmvni-atendimento-aviso[data-kind=error]"));
        assert.deepEqual(await p.evaluate(() => cliques), []);
        assert.equal(await p.locator("footer [contenteditable]").innerText(), "Rascunho principal");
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
            await p.waitForFunction(()=>cliques.length>0 || document.querySelector("#pmvni-atendimento-aviso[data-kind=error]"));
            assert.deepEqual(await p.evaluate(()=>cliques),[]);
            assert.equal(await p.locator("[contenteditable]").innerText(),"Rascunho de Beta");
            await p.close();
        }
    });
    assert.deepEqual(erros,[]);
});

test("Avisos de mensagens no WhatsApp do Editor, sem rede", async t => {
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
    for (const comId of [true,false]) await t.test("homônimos, reordenação e rolagem, identidade="+comId,async()=>{
        const p=await pagina(undefined,false);
        await p.evaluate(comId=>{
            const primeira=document.getElementById("equipe");
            const outra=primeira.cloneNode(true);
            outra.id="outra";
            outra.querySelector("[aria-label]").setAttribute("aria-label","5 mensagens não lidas");
            if (comId) { primeira.dataset.chatId="contato1"; outra.dataset.chatId="contato2"; }
            primeira.after(outra);
            configurar();
        },comId);
        await p.evaluate(()=>document.getElementById("equipe").before(document.getElementById("outra")));
        await quadro(p);
        await p.evaluate(()=>document.getElementById("equipe").after(document.getElementById("outra")));
        await quadro(p);
        assert.equal(await p.evaluate(()=>eventos.length),1);
        await p.evaluate(()=>receber("Texto de uma",3));
        await quadro(p);
        await p.evaluate(()=>document.querySelector("#outra [aria-label]").setAttribute("aria-label","6 mensagens não lidas"));
        await quadro(p);
        const eventos=await p.evaluate(()=>window.eventos.slice(1));
        assert.equal(eventos.length,2);
        assert.notEqual(eventos[0].id,eventos[1].id);
        assert.equal(eventos[0].mensagem,comId ? "Texto de uma" : "");
        if(!comId) assert.ok(eventos.every(e=>!e.foto && !e.nome));
        await p.evaluate(()=>{window.outraLinha=document.getElementById("outra"); outraLinha.remove();});
        await quadro(p);
        await p.evaluate(()=>document.getElementById("equipe").after(outraLinha));
        await quadro(p);
        assert.equal(await p.evaluate(()=>window.eventos.length),3);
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
