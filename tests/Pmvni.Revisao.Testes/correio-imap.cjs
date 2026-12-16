const assert = require("node:assert/strict");
const fs = require("node:fs");
const vm = require("node:vm");

// Executa o autoconfig gravado pelo Editor com contas, mensagens e pastas fictícias.
const codigo = fs.readFileSync(process.argv[2], "utf8");

// O estilo da janela incorporada não pode vazar para o instalador ou para mensagens.
function simularEstilo(modo, incorporado) {
    const ambiente = { PMVNI_EDITOR_NAV: incorporado ? "1" : "", PMVNI_EDITOR_THEME: modo };
    const folhas = [];
    const observadores = [];
    const temporizadores = [];
    const travadas = new Map();
    const registro = {
        USER_SHEET: 1,
        sheetRegistered: uri => folhas.includes(uri),
        loadAndRegisterSheet(uri, tipo) { assert.equal(tipo, 1); folhas.push(uri); }
    };
    const contexto = {
        lockPref: (nome, valor) => travadas.set(nome, valor),
        Cc: {
            "@mozilla.org/process/environment;1": { getService: () => ({ get: nome => ambiente[nome] }) },
            "@mozilla.org/content/style-sheet-service;1": { getService: () => registro }
        },
        Ci: { nsMsgFolderFlags: { Inbox: 4096 }, nsIMsgCompType: { ReplyToSender: 1, ReplyAll: 2, ForwardInline: 3 },
            nsIMsgCompFormat: { Default: 0 } }, Cu: { reportError: erro => { throw erro; } },
        ChromeUtils: { importESModule(id) {
            if (!id.endsWith("/Timer.sys.mjs")) throw new Error("Módulo indisponível no teste");
            return { setTimeout: fn => temporizadores.push(fn) };
        } },
        Services: { io: { newURI: uri => uri }, obs: { addObserver(ouvir, assunto) {
            if (assunto === "document-element-inserted") observadores.push(ouvir);
        } } }
    };
    vm.runInNewContext(codigo, contexto);
    assert.equal(travadas.get("mail.shell.checkDefaultClient"), false);
    assert.equal(travadas.get("mail.winsearch.firstRunDone"), true);
    if (modo === "light") {
        testarArranqueOculto(observadores, temporizadores, incorporado);
        testarMenuDeContas(observadores, incorporado);
        testarNomesDeContas(observadores, incorporado);
        testarProgresso(observadores, incorporado);
        testarMolduraDaComposicao(observadores, incorporado);
        testarBarraDeAbas(observadores, incorporado);
        testarColunasDaPesquisa(observadores, incorporado);
    }
    vm.runInNewContext(codigo, contexto);
    assert.equal(folhas.length, incorporado ? 1 : 0);
    if (!incorporado) return;
    assert.match(folhas[0], /^data:text\/css;charset=UTF-8,/);
    const css = decodeURIComponent(folhas[0].split(",")[1]);
    // As regras podem compartilhar uma janela. Manter a lista exata e limitar os
    // prefixos às páginas de configuração. A folha não altera o conteúdo redigido.
    const enderecos = expressao => new Set(Array.from(css.matchAll(expressao), m => m[1]));
    assert.deepEqual(enderecos(/url\("([^"]+)"\)/g), new Set([
        "about:3pane", "about:message", "about:addressbook",
        "chrome://messenger/content/messenger.xhtml",
        "chrome://messenger/content/glodaFacetView.xhtml",
        "chrome://messenger/content/about3Pane.xhtml",
        "chrome://messenger/content/aboutMessage.xhtml",
        "chrome://messenger/content/addressbook/aboutAddressBook.xhtml",
        "chrome://messenger/content/preferences/preferences.xhtml",
        "chrome://messenger/content/messengercompose/messengercompose.xhtml",
        "chrome://messenger/content/messengercompose/sendProgress.xhtml"
    ]));
    assert.deepEqual(enderecos(/url-prefix\("([^"]+)"\)/g), new Set([
        "about:preferences", "about:accountsettings",
        "chrome://messenger/content/preferences/preferences.xhtml",
        "chrome://messenger/content/AccountManager.xhtml",
        "chrome://messenger/content/am-", "chrome://messenger-newsblog/content/am-"
    ]));
    assert.match(css, /pm-aguardar-faixa/);
    assert.doesNotMatch(css, /msgcomposeWindow:not\(\[data-pm-compose-tab\]\)\s*>\s*body\s*\{[^}]*animation:/);
    assert.doesNotMatch(css, /:not\(:has\(#tabmail-tabs/);
    assert.match(css, /#tabs-toolbar\s*\{[^}]*display:\s*flex !important;[^}]*visibility:\s*visible !important;/);
    assert.match(css, /\.pmvni-search-columns, facet-result-message\.message\)\s*\{[^}]*grid-template-columns:/);
    assert.match(css, /\.message-attachments:has\(\.message-attachment\)\s*\{[^}]*flex-wrap:\s*wrap/);
    assert.match(css, /box-shadow:\s*inset 4px 0 color-mix\(in srgb, var\(--fc-owner-line\)/);
    assert.match(css, /#mailContext-tagpopup[^}]*menuitem\[type="checkbox"\]\[value\][^}]*color-mix\(in srgb, currentColor/);
    assert.match(css, /\.menu-text, \.menu-icon, \.menu-accel, \.menu-highlightable-text\)[^}]*color: var\(--pm-nome-etiqueta\)/);
    assert.match(css, /\.fc-tag, #expandedtagsBox \.tag, \.message-tags \.message-tag\)[^}]*background-image:/);
    assert.ok(css.includes(".pm-conv-head :is(.pm-conv-back, .pm-conv-reply):enabled {"));
    assert.match(css, /#fc-mail-commands, #fc-reader-ribbon[^{]*\{[^}]*box-shadow: 0 -/);
    assert.match(css, /--pm-sombra-faixa: 0 -/);
    assert.ok(css.includes('[id="dialog.progress"]::-moz-progress-bar'));
    testarJanelasDeComposicao(css);
    assert.match(css, /prefers-reduced-motion: reduce/);
    assert.match(css, /forced-colors: active/);
    assert.match(css, /:focus-visible/);
    if (modo === "system") assert.doesNotMatch(css, /color-scheme:/);
    else assert.ok(css.includes("color-scheme: " + modo + " !important"));
}

// Só o progresso usa transparência. A composição permanece opaca mesmo com o Mica ativo.
function testarJanelasDeComposicao(css) {
    const janelas = css.slice(css.indexOf('@-moz-document url("chrome://messenger/content/messengercompose/'));
    assert.match(janelas, /--pm-flutuante:\s*light-dark\(#[0-9a-f]+,\s*#[0-9a-f]+\)/);
    assert.match(janelas, /@media \(-moz-windows-mica\) and \(prefers-reduced-transparency: no-preference\) and \(forced-colors: none\)\s*\{\s*:root\s*\{[^}]*--pm-flutuante:\s*light-dark\(rgb\(/);
    assert.match(janelas, /@media \(forced-colors: active\)\s*\{\s*:root\s*\{[^}]*--pm-flutuante: Canvas;[^}]*--pm-sombra-faixa: none;[^}]*--pm-sombra-folha: none;/);
    assert.match(janelas, /#messageArea\s*\{[^}]*background: var\(--pm-folha\)/);
    assert.doesNotMatch(janelas, /about:blank\?compose/);
    const compor = janelas.slice(janelas.lastIndexOf('@-moz-document url("chrome://messenger/content/messengercompose/messengercompose.xhtml")'));
    assert.doesNotMatch(compor, /-moz-windows-mica|--pm-(?:flutuante|papel|folha):[^;]*rgba?\(/);
    assert.match(compor, /--pm-papel:\s*light-dark\(#[0-9a-f]+,\s*#[0-9a-f]+\)/);
    assert.match(janelas, /#pm-compose-heading\s*\{[^}]*-moz-window-dragging: drag/);
    assert.match(janelas, /#pm-controles-composicao \.titlebar-button\s*\{[^}]*-moz-window-dragging: no-drag/);
    assert.match(janelas, /#msgSubjectContainer, #msgIdentity, \.address-container\)\s*\{[^}]*background: var\(--pm-papel\)/);
    assert.match(janelas, /#status-bar\s*\{[^}]*background: var\(--pm-rodape\)/);
}

function testarMolduraDaComposicao(observadores, incorporado) {
    const acoes = [], botoes = [];
    let ajustar, titulo, controles;
    const janela = new EventTarget();
    janela.matchMedia = consulta => ({ matches: consulta === "(-moz-platform: windows)" });
    janela.MutationObserver = class {
        constructor(fn) { ajustar = fn; }
        observe() {}
        disconnect() {}
    };
    for (const nome of ["minimize", "maximize", "restore"]) janela[nome] = () => acoes.push(nome);
    janela.goDoCommand = nome => acoes.push(nome);
    const atributos = new Map();
    const faixa = { querySelector: id => id === "#pm-compose-heading" && titulo };
    const doc = janela.document = new EventTarget();
    Object.assign(doc, {
        defaultView: janela, documentURI: "chrome://messenger/content/messengercompose/messengercompose.xhtml",
        documentElement: {
            hasAttribute: k => atributos.has(k), setAttribute: (k, v) => atributos.set(k, v),
            removeAttribute: k => atributos.delete(k)
        },
        getElementById: id => id === "compose-toolbox" ? faixa : null,
        body: { append(el) { controles = el; el.isConnected = true; } },
        createXULElement(tipo) {
            const el = Object.assign(new EventTarget(), {
                append() {}, setAttribute(k, v) { this[k] = v; }, remove() { this.isConnected = false; }
            });
            if (tipo === "toolbarbutton") botoes.push(el);
            return el;
        }
    });
    for (const observar of observadores) observar(doc);
    janela.dispatchEvent(new Event("load"));
    assert.equal(atributos.has("customtitlebar"), false);
    if (!incorporado) return assert.equal(botoes.length, 0);
    atributos.set("data-pm-compose-tab", "message");
    titulo = {};
    ajustar();
    assert.equal(atributos.get("customtitlebar"), "true");
    assert.ok(controles.isConnected);
    assert.deepEqual(botoes.map(b => b["titlebar-btn"]), ["min", "max", "max", "close"]);
    for (const b of botoes) b.dispatchEvent(new Event("command"));
    assert.deepEqual(acoes, ["minimize", "maximize", "restore", "cmd_close"]);
    titulo = null;
    ajustar();
    assert.equal(atributos.has("customtitlebar"), false);
    assert.equal(controles.isConnected, false);
}

// A extensão cria as colunas depois que a janela da Pesquisa carrega.
function testarColunasDaPesquisa(observadores, incorporado) {
    const janela = new EventTarget();
    let atualizar;
    janela.MutationObserver = class {
        constructor(fn) { atualizar = fn; }
        observe(raiz, opcoes) { assert.deepEqual([...opcoes.attributeFilter], ["data-pmvni-gloda"]); }
    };
    let colunas;
    const doc = {
        documentURI: "chrome://messenger/content/glodaFacetView.xhtml", defaultView: janela,
        documentElement: {}, querySelector: css => css === ".pmvni-search-columns" ? colunas : null,
        createElementNS: () => ({style: {}})
    };
    for (const observar of observadores) observar(doc);
    janela.dispatchEvent(new Event("load"));
    colunas = {
        children: ["De", "Assunto", "Recebido"].map(textContent => ({ textContent })),
        insertBefore(novo, antes) { this.children.splice(this.children.indexOf(antes), 0, novo); }
    };
    atualizar?.();
    atualizar?.();
    assert.deepEqual(colunas.children.map(c => c.textContent), incorporado
        ? ["Remetente", "Responsável / etiqueta", "Assunto / mensagem", "Recebido"]
        : ["De", "Assunto", "Recebido"]);
    testarMenuDaPesquisa(janela, incorporado);
}

function testarMenuDaPesquisa(janela, incorporado) {
    class Elemento extends EventTarget {
        children = [];
        style = {};
        setAttribute(k, v) { this[k] = String(v); }
        removeAttribute(k) { delete this[k]; }
        append(...filhos) { this.children.push(...filhos); }
        replaceChildren(...filhos) { this.children = filhos; }
        openPopupAtScreen(x, y) { this.ponto = [x, y]; }
        remove() { menu = null; }
        buscar(acao) {
            if (this["data-acao"] === acao) return this;
            for (const filho of this.children) {
                const item = filho.buscar(acao);
                if (item) return item;
            }
        }
    }
    let menu, aberta;
    const composicoes = [];
    const raiz = {
        document: {
            getElementById: id => id === "mainPopupSet" ? {append(el) {menu = el;}} : menu,
            createXULElement: () => new Elemento()
        },
        OpenMessageInNewTab(hdr) { aberta = hdr; },
        MsgDisplayMessageInFolderTab(hdr) { aberta = hdr; },
        ComposeMessage(tipo, formato, pasta, [uri]) { composicoes.push([tipo, formato, pasta.URI, uri]); }
    };
    janela.FacetContext = {rootWin: raiz};
    janela.MailServices = {tags: {getAllTags: () => [{key: "setor", tag: "Equipe", color: "#e00"}]}};
    const pasta = {
        URI: "imap://exemplo.invalid/INBOX",
        getUriForMsg(h) { return this.URI + "#" + h.messageKey; },
        markMessagesRead([h], valor) { h.isRead = valor; },
        markMessagesFlagged([h], valor) { h.isFlagged = valor; },
        addKeywordsToMessages([h], k) { h.chaves.add(k); },
        removeKeywordsFromMessages([h], k) { h.chaves.delete(k); }
    };
    function resultado(messageKey) {
        const hdr = {folder: pasta, messageKey, messageId: String(messageKey), isRead: false,
            chaves: new Set(["$NotJunk"]), getStringProperty() { return [...this.chaves].join(" "); }};
        return Object.assign(new Elemento(), {isConnected: true, tags: new Elemento(), star: new Elemento(),
            message: {folderMessage: hdr, subject: "Mesmo assunto"}});
    }
    const a = resultado(1), b = resultado(2);
    function clicar(linha) {
        const ev = new Event("contextmenu", {cancelable: true});
        Object.defineProperty(ev, "target", {value: {closest: css => css.includes("facet-result-message") && linha}});
        janela.dispatchEvent(Object.assign(ev, {screenX: 45, screenY: 88}));
        return ev.defaultPrevented;
    }
    assert.equal(clicar(null), false, "o menu de edição do campo de pesquisa continua intacto");
    assert.equal(clicar(b), incorporado, "clique direito em resultado da pesquisa");
    if (!incorporado) return assert.equal(menu, undefined);
    assert.deepEqual(menu.ponto, [45, 88]);
    const acionar = acao => menu.buscar(acao).dispatchEvent(new Event("command"));
    acionar("leitura");
    assert.equal(b.message.folderMessage.isRead, true);
    assert.equal(a.message.folderMessage.isRead, false);
    menu.dispatchEvent(new Event("popuphidden"));
    assert.equal(menu, null);
    clicar(a);
    acionar("abrir");
    assert.equal(aberta, a.message.folderMessage);
    menu.dispatchEvent(new Event("popuphidden"));
    for (const acao of ["responder", "todos", "encaminhar", "pasta", "estrela", "etiqueta"]) {
        clicar(b);
        acionar(acao);
        menu.dispatchEvent(new Event("popuphidden"));
    }
    assert.deepEqual(composicoes, [1, 2, 3].map(tipo => [tipo, 0, pasta.URI, pasta.URI + "#2"]));
    assert.equal(aberta, b.message.folderMessage);
    assert.equal(b.star.starred, "true");
    assert.equal(b.tags.children[0].textContent, "Equipe");
    assert.equal(a.tags.children.length, 0);
    clicar(b);
    assert.equal(menu.buscar("etiqueta").checked, "true");
    acionar("limpar");
    assert.deepEqual([...b.message.folderMessage.chaves], ["$NotJunk"], "preserva marcadores IMAP");
    assert.equal(b.tags.children.length, 0);
    menu.dispatchEvent(new Event("popuphidden"));
    clicar(b);
    const original = b.message.folderMessage;
    b.message.folderMessage = a.message.folderMessage;
    acionar("leitura");
    assert.equal(a.message.folderMessage.isRead, false, "a linha mudou enquanto o menu estava aberto");
    assert.equal(original.isRead, true);
}

// Facetas e resultados em lista usam o mesmo type glodaSearch. O botão permanece
// fora da área rolável e reutiliza a aba de e-mail sem fechar a pesquisa.
function testarBarraDeAbas(observadores, incorporado) {
    const janela = new EventTarget();
    const teclas = [];
    const ouvir = janela.addEventListener.bind(janela);
    janela.addEventListener = (tipo, fn, opcoes) => {
        if (tipo === "keydown" && (opcoes === true || opcoes?.capture)) teclas.push(fn);
        ouvir(tipo, fn, opcoes);
    };
    const botoes = [];
    const entrada = { URI: "imap://exemplo.invalid/INBOX" };
    const servidor = { rootFolder: { getFolderWithFlags(flag) { assert.equal(flag, 4096); return entrada; } } };
    const arvore = { selectedIndices: [1], focus() {} };
    const painel = {
        gFolder: { URI: "imap://exemplo.invalid/outro", server: servidor },
        document: { getElementById: id => id === "threadTree" ? arvore : null },
        displayFolder(pasta) { this.gFolder = pasta; }
    };
    const abas = ["mail3PaneTab", "glodaFacet", "glodaTableList", "mailMessageTab", "contentTab"]
        .map(name => ({mode: {name}}));
    const tabmail = {
        tabInfo: abas.slice(), currentTabInfo: abas[1],
        get currentAbout3Pane() { return this.currentTabInfo === abas[0] ? painel : null; },
        switchToTab(aba) { this.currentTabInfo = aba; }
    };
    const barra = { prepend: botao => botoes.unshift(botao) };
    const doc = janela.document = {
        documentURI: "chrome://messenger/content/messenger.xhtml", defaultView: janela,
        getElementById: id => ({"tabs-toolbar": barra, tabmail}[id] || botoes.find(b => b.id === id)),
        createElementNS: () => new EventTarget()
    };
    for (const observar of observadores) observar(doc);
    janela.dispatchEvent(new Event("load"));
    assert.equal(botoes.length, incorporado ? 1 : 0);
    if (!incorporado) return;
    assert.match(botoes[0].textContent, /Entrada/);
    // O Editor pode iniciar o Thunderbird oculto e pedir a Entrada muito depois da montagem.
    function pedirEntrada(opcoes = {}) {
        let tratado = false;
        const evento = { isTrusted: true, keyCode: 124, preventDefault() {}, stopImmediatePropagation() { tratado = true; }, ...opcoes };
        for (const ouvir of teclas) ouvir(evento);
        return tratado;
    }
    assert.equal(pedirEntrada({isTrusted: false}), false);
    assert.equal(pedirEntrada({ctrlKey: true}), false);
    assert.equal(pedirEntrada({keyCode: 125}), false);
    assert.equal(tabmail.currentTabInfo, abas[1]);
    painel.gFolder = { URI: "imap://exemplo.invalid", isServer: true, server: servidor };
    assert.equal(pedirEntrada(), true);
    assert.equal(tabmail.currentTabInfo, abas[0]);
    assert.equal(painel.gFolder, entrada);
    tabmail.currentTabInfo = abas[0];
    painel.gFolder = { URI: "imap://exemplo.invalid", isServer: true, server: servidor };
    assert.equal(pedirEntrada(), true);
    assert.equal(painel.gFolder, entrada);
    assert.deepEqual(tabmail.tabInfo, abas);
    for (const aba of abas.slice(1)) {
        tabmail.currentTabInfo = aba;
        painel.gFolder = { URI: "imap://exemplo.invalid/outro", server: servidor };
        botoes[0].dispatchEvent(new Event("click"));
        assert.equal(tabmail.currentTabInfo, abas[0]);
        assert.equal(painel.gFolder, entrada);
        assert.deepEqual(tabmail.tabInfo, abas);
    }
}

// O mesmo diálogo é usado para enviar e salvar. Só acrescentar o título da operação,
// sem copiar o assunto nem substituir o progresso ou os comandos nativos.
function testarProgresso(observadores, incorporado) {
    for (const salvar of [false, true]) {
        const janela = new EventTarget();
        janela.itsASaveOperation = salvar;
        janela.gBundle = { GetStringFromName: chave => ({titleSaveMsg: "Salvando", titleSendMsg: "Enviando"})[chave] };
        janela.sizeToContent = () => {};
        const titulos = [], atributos = {};
        const estilos = [];
        const dialogo = { prepend: titulo => titulos.push(titulo), shadowRoot: { append: el => estilos.push(el) } };
        const barra = { setAttribute: (nome, valor) => atributos[nome] = valor };
        const doc = janela.document = {
            documentURI: "chrome://messenger/content/messengercompose/sendProgress.xhtml",
            defaultView: janela, title: "Mensagem - Assunto privado",
            createElementNS: (_, tipo) => ({ tipo }),
            getElementById: id => ({sendProgress: dialogo, "dialog.progress": barra})[id]
        };
        for (const observar of observadores) observar(doc);
        janela.dispatchEvent(new Event("load"));
        assert.equal(titulos.length, incorporado ? 1 : 0);
        assert.equal(estilos.length, incorporado ? 1 : 0);
        if (!incorporado) continue;
        assert.ok(estilos[0].textContent.includes('button[dlgtype="cancel"]'));
        assert.match(estilos[0].textContent, /\.dialog-button-box\s*\{[^}]*background: var\(--pm-rodape\)/);
        assert.equal(titulos[0].textContent, salvar ? "Salvando" : "Enviando");
        assert.ok(titulos[0].id);
        assert.equal(atributos["aria-labelledby"], titulos[0].id);
        assert.equal(doc.title, "Mensagem - Assunto privado");
    }
}

// O Editor aguarda a extensão de correio antes de exibir a janela. Simula a espera circular
// da versão 161 com o primeiro desenho suprimido e o caminho normal quando o desenho chega.
function testarArranqueOculto(observadores, temporizadores, incorporado) {
    for (const caso of ["oculta", "visivel", "fechada", "trocada", "sem-callback"]) {
        let iniciadas = 0;
        const janela = new EventTarget();
        const doc = janela.document = {documentURI: "chrome://messenger/content/messenger.xhtml", defaultView: janela};
        const inicializar = () => {
            janela.removeEventListener("MozAfterPaint", inicializar);
            janela.gMailInit._boundDelayedStartup = null;
            iniciadas++;
        };
        janela.gMailInit = caso === "sem-callback" ? {} : {_boundDelayedStartup: inicializar};
        janela.addEventListener("MozAfterPaint", inicializar);
        for (const observar of observadores) observar(doc);
        janela.dispatchEvent(new Event("load"));
        if (caso === "visivel") janela.dispatchEvent(new Event("MozAfterPaint"));
        if (caso === "fechada") janela.closed = true;
        if (caso === "trocada") janela.document = {};
        for (const executar of temporizadores.splice(0)) executar();
        const esperadas = caso === "visivel" || (incorporado && caso === "oculta") ? 1 : 0;
        assert.equal(iniciadas, esperadas, "arranque " + caso);
        if (esperadas) {
            janela.dispatchEvent(new Event("MozAfterPaint"));
            assert.equal(iniciadas, 1, "sem inicialização dupla");
        }
    }
}

function testarNomesDeContas(observadores, incorporado) {
    let mudar;
    const janela = Object.assign(new EventTarget(), {
        MutationObserver: class {
            constructor(fn) { mudar = fn; }
            observe() {}
            disconnect() { mudar = null; }
        }
    });
    function conta(serverType, nome) {
        const linha = { dataset: { serverType }, nodeType: 1, matches: () => !!serverType, querySelectorAll: () => [] };
        linha.nameLabel = {
            parentElement: { parentElement: linha }, classList: { contains: classe => classe === "name" },
            children: [], get childElementCount() { return this.children.length; },
            get textContent() { return this.children.length ? this.children.map(el => el.textContent).join("") : nome; },
            set textContent(novo) { nome = novo; this.children = []; },
            replaceChildren(...partes) { this.children = partes; }
        };
        return linha;
    }
    const longa = conta("imap", "equipe.tecnica@example.invalid");
    const curta = conta("pop3", "a@b.co");
    const local = conta("none", "local@example.invalid");
    const nome = conta("imap", "Equipe técnica");
    const pasta = conta(undefined, "pasta@example.invalid");
    const arvore = { querySelectorAll: () => [longa, curta, local, nome] };
    const doc = Object.assign(new EventTarget(), {
        documentURI: "about:3pane", defaultView: janela,
        createElementNS: () => ({}), getElementById: id => id === "folderTree" ? arvore : null
    });
    for (const observar of observadores) observar(doc);
    doc.dispatchEvent(new Event("DOMContentLoaded"));
    const partes = linha => linha.nameLabel.children.map(el => el.textContent);
    assert.deepEqual(partes(longa), incorporado ? ["equipe.tecnica", "@example.invalid"] : []);
    assert.equal(longa.nameLabel.textContent, "equipe.tecnica@example.invalid", "o nome real continua inteiro");
    assert.deepEqual(partes(curta), incorporado ? ["a", "@b.co"] : []);
    assert.deepEqual(partes(local), []);
    assert.deepEqual(partes(nome), []);
    if (!incorporado) return;
    const nova = conta("ews", "teste@exemplo.com");
    mudar([{ target: arvore, addedNodes: [nova] }]);
    assert.deepEqual(partes(nova), ["teste", "@exemplo.com"]);
    nome.nameLabel.textContent = "novo@exemplo.com";
    mudar([nome, pasta].map(l => ({ target: l.nameLabel, addedNodes: [] })));
    assert.deepEqual(partes(nome), ["novo", "@exemplo.com"]);
    assert.deepEqual(partes(pasta), [], "uma pasta com @ não é uma conta");
    janela.dispatchEvent(new Event("unload"));
    assert.equal(mudar, null);
}

function testarMenuDeContas(observadores, incorporado) {
    // Na captura no documento o Cartões Fluent tenta abrir o menu e consome o clique.
    // Com a janela ainda inativa o Gecko recusa a abertura sem lançar exceção.
    function pagina(documentURI = "about:accountsettings") {
        const quadros = [];
        const janela = Object.assign(new EventTarget(), { AbortController, requestAnimationFrame: fn => quadros.push(fn) });
        const botao = { isConnected: true, disabled: false, closest: seletor => seletor === "#accountTreeCreateAccount" ? botao : null };
        const menu = Object.assign(new EventTarget(), { state: "closed", tentativas: 0, openPopup(ancora, opcoes) {
            assert.equal(ancora, botao);
            assert.equal(opcoes.position, "after_start");
            this.tentativas++;
            if (!doc.hasFocus()) return;
            this.state = "showing";
            this.dispatchEvent(new Event("popupshowing"));
        } });
        const doc = Object.assign(new EventTarget(), {
            documentURI, defaultView: janela, ativo: false, hasFocus: () => doc.ativo,
            getElementById: id => id === "accountAddPopup" ? menu : null
        });
        for (const observar of observadores) observar(doc);
        function clicar(button = 0, alvo = botao) {
            const evento = Object.assign(new Event("click", { cancelable: true }), { button });
            Object.defineProperty(evento, "target", { value: alvo });
            janela.dispatchEvent(evento);
            if (!evento.defaultPrevented && !button && alvo === botao && !botao.disabled && menu.state === "closed")
                menu.openPopup(botao, { position: "after_start", triggerEvent: evento });
        }
        const quadro = () => quadros.splice(0).forEach(fn => fn());
        return { janela, doc, botao, menu, clicar, quadro };
    }
    for (const uri of ["about:accountsettings", "chrome://messenger/content/AccountManager.xhtml#conta", "about:message"]) {
        const p = pagina(uri);
        p.clicar();
        p.doc.ativo = true;
        p.quadro();
        assert.equal(p.menu.state, incorporado && uri !== "about:message" ? "showing" : "closed",
            "um clique abre Adicionar conta quando a janela recebe o foco, só nos ajustes incorporados");
    }
    if (!incorporado) return;
    const lenta = pagina();
    lenta.clicar();
    lenta.quadro();
    assert.equal(lenta.menu.tentativas, 1, "aguardar o foco sem abrir em segundo plano");
    lenta.doc.ativo = true;
    lenta.quadro();
    assert.equal(lenta.menu.state, "showing", "o foco pode chegar depois do primeiro quadro");
    lenta.menu.state = "closed";
    lenta.quadro();
    assert.equal(lenta.menu.tentativas, 2, "não insistir se a nova tentativa também falhar");

    const p = pagina();
    p.doc.ativo = true;
    p.clicar();
    p.quadro();
    assert.equal(p.menu.tentativas, 1, "abertura normal sem duplicação");
    p.menu.state = "open";
    p.menu.dispatchEvent(new Event("popupshown"));
    p.clicar();
    p.menu.state = "closed";
    p.quadro();
    assert.equal(p.menu.tentativas, 1, "não reabrir um menu que já estava aberto");
    for (const cancelar of [
        q => q.janela.dispatchEvent(Object.assign(new Event("keydown"), { key: "Escape" })),
        q => q.janela.dispatchEvent(new Event("pointerdown")),
        q => q.janela.dispatchEvent(new Event("pagehide")),
        q => q.menu.dispatchEvent(new Event("popupshown")),
        q => q.doc.hidden = true,
        q => q.botao.isConnected = false,
        q => q.botao.disabled = true
    ]) {
        const q = pagina();
        q.clicar();
        cancelar(q);
        q.doc.ativo = true;
        q.quadro();
        assert.equal(q.menu.state, "closed", "uma ação cancelada não abre o menu mais tarde");
    }
    const q = pagina();
    q.clicar(2);
    q.clicar(0, { closest: () => null });
    q.botao.disabled = true;
    q.clicar();
    q.botao.disabled = false;
    q.doc.ativo = true;
    q.quadro();
    assert.equal(q.menu.tentativas, 0, "ignorar clique direito, outro controle e botão desabilitado");
}

const flags = { SentMail: 1, Drafts: 2, Templates: 4, Archive: 8, Inbox: 16, Trash: 32 };
const porUri = new Map();
function criarConta(nome) {
    const server = { type: "imap", prettyName: nome, rootFolder: { URI: "imap://" + nome, descendants: [] } };
    function criarPasta(nomePasta, flag) {
        const pasta = { name: nomePasta, localizedName: flag === flags.SentMail ? "Enviados" : nomePasta,
            URI: server.rootFolder.URI + "/" + nomePasta,
            getFlag: valor => !!(flag & valor), server };
        server.rootFolder.descendants.push(pasta);
        porUri.set(pasta.URI, pasta);
        return pasta.URI;
    }
    criarPasta("Sent", 0);
    const enviados = criarPasta("Oficial", flags.SentMail);
    criarPasta("Archives", flags.Archive);
    const identidade = { email: nome + "@example.invalid", draftsFolderURI: criarPasta("MeuRascunho", flags.Drafts) };
    return { incomingServer: server, identities: [identidade], defaultIdentity: identidade, enviados };
}

async function simular(contas, pastas) {
    const raiz = { URI: "mailbox://local", descendants: pastas };
    for (const pasta of pastas) {
        pasta.parent ??= raiz;
        pasta.getFlag = flag => !!(pasta.flags & flag);
        pasta.messages = pasta.autores.map(author => ({ author, subject: "assunto privado" }));
    }
    let iniciar, executar;
    const movimentos = [], registros = [];
    const MailServices = {
        accounts: { accounts: contas, localFoldersServer: { rootFolder: raiz, rootMsgFolder: raiz } },
        headerParser: { extractHeaderAddressMailboxes: autor => autor },
        folderLookup: { getFolderForURL: uri => porUri.get(uri) },
        copy: { copyMessages(origem, itens, destino, mover, ouvinte) {
            movimentos.push([origem.name, destino.URI, mover, Array.from(itens, item => item.author)]);
            ouvinte.onStopCopy(0);
        } }
    };
    const fluxo = { createInstance: () => ({ init() {}, close() {}, writeString: linha => registros.push(linha) }) };
    vm.runInNewContext(codigo, {
        ChromeUtils: { importESModule: uri => uri.includes("MailServices") ? { MailServices } :
            { setTimeout: cb => { executar = cb; }, setInterval() {} }, generateQI() {} },
        Services: { obs: { addObserver: cb => { iniciar = cb; }, removeObserver() {} },
            prefs: { savePrefFile() {} }, dirsvc: { get: () => ({ append() {} }) } },
        Cc: { "@mozilla.org/network/file-output-stream;1": fluxo, "@mozilla.org/intl/converter-output-stream;1": fluxo },
        Ci: { nsMsgFolderFlags: flags }, Components: { isSuccessCode: status => status === 0 }
    });
    iniciar();
    executar();
    await new Promise(setImmediate);
    return { movimentos, registros };
}

async function testar() {
    simularEstilo("light", false);
    for (const modo of ["light", "dark", "system"]) simularEstilo(modo, true);
    const primeira = criarConta("primeira"), segunda = criarConta("segunda");
    const a = primeira.defaultIdentity.email, b = segunda.defaultIdentity.email;
    const autores = [a, b, "externo@example.invalid", "", a + ", " + b];
    const unica = await simular([primeira], [
        { name: "Sent", flags: flags.SentMail, autores },
        { name: "Sent-arquivo-pessoal", autores },
        { name: "Arquivo", autores },
        { name: "Rascunhos", flags: flags.Drafts, autores },
        { name: "MeuRascunho-primeira", autores },
        { name: "Enviados-primeira", autores },
        { name: "Enviados-primeira", parent: { URI: "mailbox://local/privado" }, autores },
        { name: "Lixeira", flags: flags.Trash | flags.SentMail, autores },
        { name: "Ambígua", flags: flags.Drafts | flags.SentMail, autores }
    ]);
    assert.deepEqual(unica.movimentos, [
        ["Sent", primeira.enviados, true, [a]],
        ["Rascunhos", primeira.defaultIdentity.draftsFolderURI, true, [a]],
        ["MeuRascunho-primeira", primeira.defaultIdentity.draftsFolderURI, true, [a]],
        ["Enviados-primeira", primeira.enviados, true, [a]]
    ]);
    assert.ok(unica.registros.some(r => r.includes("movidas")));
    assert.doesNotMatch(unica.registros.join("\n"), /assunto privado|@example\.invalid|imap:\/\//);

    const contas = [primeira, segunda];
    for (const conta of contas) conta.identities.push({ email: "duplo@example.invalid" });
    autores.push("duplo@example.invalid");
    const duas = await simular(contas, [
        { name: "Sent", flags: flags.SentMail, autores },
        { name: "Enviados-segunda", autores },
        { name: "Enviados-outra-conta", autores }
    ]);
    assert.deepEqual(duas.movimentos, [
        ["Sent", primeira.enviados, true, [a]],
        ["Sent", segunda.enviados, true, [b]],
        ["Enviados-segunda", segunda.enviados, true, [b]]
    ]);
    for (const conta of contas) {
        assert.equal(conta.defaultIdentity.fccFolderURI, conta.enviados);
        assert.equal(conta.defaultIdentity.draftsFolderURI, conta.incomingServer.rootFolder.URI + "/MeuRascunho");
    }
    segunda.incomingServer.prettyName = "primeira";
    const iguais = await simular(contas, [{ name: "Enviados-primeira", autores }]);
    assert.deepEqual(iguais.movimentos, []);
}

testar().catch(erro => { console.error(erro); process.exitCode = 1; });
