const assert = require("node:assert/strict");
const fs = require("node:fs");
const vm = require("node:vm");

// Executa o autoconfig gravado pelo Editor com contas, mensagens e pastas fictícias.
const codigo = fs.readFileSync(process.argv[2], "utf8");

// O estilo da janela incorporada não pode vazar para o instalador ou para mensagens.
function simularEstilo(modo, incorporado) {
    const ambiente = { PMVNI_EDITOR_NAV: incorporado ? "1" : "", PMVNI_EDITOR_THEME: modo };
    const folhas = [];
    const registro = {
        USER_SHEET: 1,
        sheetRegistered: uri => folhas.includes(uri),
        loadAndRegisterSheet(uri, tipo) { assert.equal(tipo, 1); folhas.push(uri); }
    };
    const contexto = {
        Cc: {
            "@mozilla.org/process/environment;1": { getService: () => ({ get: nome => ambiente[nome] }) },
            "@mozilla.org/content/style-sheet-service;1": { getService: () => registro }
        },
        Ci: {}, Cu: { reportError: erro => { throw erro; } },
        Services: { io: { newURI: uri => uri }, obs: { addObserver() {} } }
    };
    vm.runInNewContext(codigo, contexto);
    vm.runInNewContext(codigo, contexto);
    assert.equal(folhas.length, incorporado ? 1 : 0);
    if (!incorporado) return;
    assert.match(folhas[0], /^data:text\/css;charset=UTF-8,/);
    const css = decodeURIComponent(folhas[0].split(",")[1]);
    // As regras podem compartilhar uma janela. Manter a lista exata e limitar os
    // prefixos às páginas de configuração, sem atingir o documento da mensagem.
    const enderecos = expressao => new Set(Array.from(css.matchAll(expressao), m => m[1]));
    assert.deepEqual(enderecos(/url\("([^"]+)"\)/g), new Set([
        "about:3pane", "about:message", "about:addressbook",
        "chrome://messenger/content/messenger.xhtml",
        "chrome://messenger/content/about3Pane.xhtml",
        "chrome://messenger/content/aboutMessage.xhtml",
        "chrome://messenger/content/addressbook/aboutAddressBook.xhtml",
        "chrome://messenger/content/preferences/preferences.xhtml",
        "chrome://messenger/content/messengercompose/messengercompose.xhtml"
    ]));
    assert.deepEqual(enderecos(/url-prefix\("([^"]+)"\)/g), new Set([
        "about:preferences", "about:accountsettings",
        "chrome://messenger/content/preferences/preferences.xhtml",
        "chrome://messenger/content/AccountManager.xhtml",
        "chrome://messenger/content/am-", "chrome://messenger-newsblog/content/am-"
    ]));
    assert.match(css, /pm-aguardar-faixa/);
    assert.match(css, /prefers-reduced-motion: reduce/);
    assert.match(css, /forced-colors: active/);
    assert.match(css, /:focus-visible/);
    if (modo === "system") assert.doesNotMatch(css, /color-scheme:/);
    else assert.ok(css.includes("color-scheme: " + modo + " !important"));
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
