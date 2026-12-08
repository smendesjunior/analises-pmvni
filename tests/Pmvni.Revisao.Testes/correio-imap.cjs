const assert = require("node:assert/strict");
const fs = require("node:fs");
const vm = require("node:vm");

// Executa o autoconfig gravado pelo Editor com duas contas e apenas pastas de teste.
const flags = { SentMail: 1, Drafts: 2, Templates: 4, Archive: 8, Inbox: 16 };
const porUri = new Map();
function criarConta(nome) {
    const server = { type: "imap", rootFolder: { URI: "imap://" + nome, descendants: [] } };
    function criarPasta(nomePasta, flag) {
        const pasta = { name: nomePasta, URI: server.rootFolder.URI + "/" + nomePasta,
            getFlag: valor => !!(flag & valor), server };
        server.rootFolder.descendants.push(pasta);
        porUri.set(pasta.URI, pasta);
        return pasta.URI;
    }
    criarPasta("Sent", 0);
    const enviados = criarPasta("Oficial", flags.SentMail);
    const identidade = { email: nome + "@example.invalid", draftsFolderURI: server.rootFolder.URI + "/MeuRascunho" };
    return { incomingServer: server, identities: [identidade], defaultIdentity: identidade, enviados };
}

const contas = ["primeira", "segunda"].map(criarConta);
const [primeira, segunda] = contas;
const mensagens = [primeira.defaultIdentity.email, segunda.defaultIdentity.email, "externo@example.invalid", "duplo@example.invalid"]
    .map(author => ({ author }));
for (const conta of contas) conta.identities.push({ email: "duplo@example.invalid" });
const local = { name: "Sent", getFlag: valor => valor === flags.SentMail, messages: mensagens };
const movimentos = [];
let iniciar, executar;
const MailServices = {
    accounts: { accounts: contas, defaultAccount: primeira, localFoldersServer: { rootFolder: { descendants: [local] } } },
    headerParser: { extractHeaderAddressMailboxes: autor => autor },
    folderLookup: { getFolderForURL: uri => porUri.get(uri) },
    copy: { copyMessages(origem, itens, destino, mover, ouvinte) {
        assert.equal(origem, local);
        assert.equal(mover, true);
        movimentos.push([destino.URI, Array.from(itens, item => item.author)]);
        ouvinte.onStopCopy(0);
    } }
};
vm.runInNewContext(fs.readFileSync(process.argv[2], "utf8"), {
    ChromeUtils: { importESModule: uri => uri.includes("MailServices") ? { MailServices } :
        { setTimeout: cb => { executar = cb; }, setInterval() {} }, generateQI() {} },
    Services: { obs: { addObserver: cb => { iniciar = cb; }, removeObserver() {} }, prefs: { savePrefFile() {} } },
    Ci: { nsMsgFolderFlags: flags }, Components: { isSuccessCode: status => status === 0 }
});
iniciar();
executar();
setImmediate(() => {
    assert.deepEqual(movimentos, contas.map(c => [c.enviados, [c.defaultIdentity.email]]));
    for (const conta of contas) {
        assert.equal(conta.defaultIdentity.fccFolderURI, conta.enviados);
        assert.equal(conta.defaultIdentity.draftsFolderURI, conta.incomingServer.rootFolder.URI + "/MeuRascunho");
    }
});
