using System.Text;

namespace Pmvni.App;

/// <summary>2026-12-07 (usuário: "NUNCA salve nada em pastas locais no email, sempre no imap"; um e-mail enviado ficou em
/// Pastas Locais › Enviados e não aparecia nos Enviados nem na busca). O Thunderbird grava em Pastas Locais quando a pasta de
/// enviados da identidade aponta para lá ou quando a cópia no IMAP falha (o MessageSend cria "Pasta-Conta" em
/// Pastas Locais). A cada abertura do e-mail o Editor instala na pasta do programa um <c>autoconfig</c> que, já com o Thunderbird
/// aberto, aponta enviados, rascunhos, modelos e arquivo de cada identidade IMAP para pastas do próprio servidor e move para lá
/// mensagens locais de origem inequívoca. Repete a cada 10 minutos e registra contagens em <c>Perfil\pmvni-imap.log</c>.
/// 2026-12-11: o mesmo <c>autoconfig</c> trava ligada a preferência que carrega o <c>userChrome.css</c> do tema.</summary>
internal static class CorreioSoImap
{
    internal const string NomeCfg = "pmvni.cfg";
    internal const string NomePreferencias = "pmvni-autoconfig.js";

    internal const string Preferencias = """
        pref("general.config.filename", "pmvni.cfg");
        pref("general.config.obscure_value", 0);
        pref("general.config.sandbox_enabled", false);

        """;

    internal static void Instalar(string executavel)
    {
        var pasta = Path.GetDirectoryName(executavel)!;
        Gravar(Path.Combine(pasta, "defaults", "pref", NomePreferencias), Preferencias);
        Gravar(Path.Combine(pasta, NomeCfg), Script + "\n" + EstiloDoCorreio.Script);
    }

    static void Gravar(string arquivo, string conteudo)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
        conteudo = conteudo.Replace("\r\n", "\n");
        if (File.Exists(arquivo) && File.ReadAllText(arquivo) == conteudo) return;
        var temporario = arquivo + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporario, conteudo, new UTF8Encoding(false));
            File.Move(temporario, arquivo, overwrite: true);
        }
        finally { File.Delete(temporario); }
    }

    internal const string Script = """
        // PMVNI: enviados, rascunhos, modelos e arquivo sempre no IMAP; nada em Pastas Locais.
        // Gerado pelo Editor PMVNI a cada abertura do e-mail. Não editar: será sobrescrito.
        // 2026-12-11: o userChrome.css do tema só vale com esta preferência ligada. Travada aqui (pasta do programa), ela não
        // depende do user.js nem do prefs.js do perfil.
        try { lockPref("toolkit.legacyUserProfileCustomizations.stylesheets", true); } catch (e) {}
        // O Thunderbird abre o mesmo diálogo para oferecer o cliente padrão ou a primeira integração com o Windows Search.
        // Dispensa as duas perguntas nesta cópia do Correio sem alterar associações do Windows nem ligar a indexação.
        try { lockPref("mail.shell.checkDefaultClient", false); } catch (e) {}
        try { lockPref("mail.winsearch.firstRunDone", true); } catch (e) {}
        try {
          (function () {
            const { MailServices } = ChromeUtils.importESModule("resource:///modules/MailServices.sys.mjs");
            const { setTimeout, setInterval } = ChromeUtils.importESModule("resource://gre/modules/Timer.sys.mjs");
            const F = Ci.nsMsgFolderFlags;
            const TIPOS = [
              { chave: "enviados", flag: F.SentMail, padrao: "Sent", uri: "fccFolderURI", modo: "fccFolderPickerMode",
                nomes: ["enviados", "itens enviados", "e-mails enviados", "sent", "sent items", "sent messages", "sent mail"] },
              { chave: "rascunhos", flag: F.Drafts, padrao: "Drafts", uri: "draftsFolderURI", modo: "draftsFolderPickerMode",
                nomes: ["drafts", "rascunhos", "draft", "rascunho"] },
              { chave: "modelos", flag: F.Templates, padrao: "Templates", uri: "templatesFolderURI", modo: "templatesFolderPickerMode",
                nomes: ["templates", "modelos"] },
              { chave: "arquivo", flag: F.Archive, padrao: "Archives", uri: "archivesFolderURI", modo: "archivesFolderPickerMode",
                nomes: ["archives", "archive", "arquivo", "arquivos", "arquivados"] },
            ];

            function registrar(texto) {
              try {
                const arquivo = Services.dirsvc.get("ProfD", Ci.nsIFile);
                arquivo.append("pmvni-imap.log");
                const fluxo = Cc["@mozilla.org/network/file-output-stream;1"].createInstance(Ci.nsIFileOutputStream);
                fluxo.init(arquivo, 0x02 | 0x08 | 0x10, 0o644, 0);
                const conv = Cc["@mozilla.org/intl/converter-output-stream;1"].createInstance(Ci.nsIConverterOutputStream);
                conv.init(fluxo, "UTF-8");
                conv.writeString(new Date().toISOString() + " " + texto + "\n");
                conv.close();
              } catch (e) {}
            }

            function descendentes(raiz) {
              try { return raiz.descendants.filter(f => !f.getFlag(F.ImapNoselect) && !f.getFlag(F.Virtual)); } catch (e) { return []; }
            }

            function nome(pasta) { return String(pasta.name || "").toLowerCase(); }

            function contasImap() {
              return MailServices.accounts.accounts.filter(c => c.incomingServer && c.incomingServer.type == "imap");
            }

            function pastaDoServidor(servidor, tipo) {
              const pastas = descendentes(servidor.rootFolder);
              const marcada = pastas.find(p => p.getFlag(tipo.flag));
              if (marcada) return marcada;
              for (const n of tipo.nomes) {
                const achada = pastas.find(p => nome(p) == n);
                if (achada) return achada;
              }
              return null;
            }

            function uriPadrao(servidor, tipo) {
              const raiz = servidor.rootFolder;
              const entrada = descendentes(raiz).find(p => p.getFlag(F.Inbox));
              // Servidores com o espaço de nomes INBOX. (Locaweb) só aceitam pastas dentro da caixa de entrada.
              const temFilhas = entrada && descendentes(raiz).some(p => p.parent == entrada);
              return (temFilhas ? entrada.URI : raiz.URI) + "/" + tipo.padrao;
            }

            function existe(servidor, uri) {
              let pasta = null;
              try { pasta = MailServices.folderLookup.getFolderForURL(uri); } catch (e) {}
              return !!pasta && descendentes(servidor.rootFolder).some(p => p == pasta || p.URI == pasta.URI);
            }

            function ajustarIdentidades() {
              for (const conta of contasImap()) {
                const servidor = conta.incomingServer;
                const base = servidor.rootFolder.URI + "/";
                for (const identidade of conta.identities) {
                  for (const tipo of TIPOS) {
                    const atual = identidade[tipo.uri] || "";
                    const noServidor = atual.startsWith(base);
                    // Enviados e rascunhos precisam existir: uma pasta inexistente faz o Thunderbird gravar em Pastas Locais.
                    const precisaExistir = tipo.chave == "enviados" || tipo.chave == "rascunhos";
                    if (noServidor && (!precisaExistir || existe(servidor, atual))) continue;
                    const pasta = pastaDoServidor(servidor, tipo);
                    // Durante uma abertura offline o servidor ainda pode não ter listado as pastas.
                    if (noServidor && !pasta) continue;
                    const nova = pasta ? pasta.URI : uriPadrao(servidor, tipo);
                    if (nova == atual) continue;
                    identidade[tipo.uri] = nova;
                    identidade[tipo.modo] = "1";
                    registrar("pasta IMAP ajustada: " + tipo.chave);
                  }
                  if (!identidade.doFcc) { identidade.doFcc = true; registrar("cópia em Enviados ligada"); }
                  if (identidade.fccReplyFollowsParent) {
                    identidade.fccReplyFollowsParent = false;
                    registrar("resposta deixa de seguir a pasta da mensagem original");
                  }
                }
              }
              try { Services.prefs.savePrefFile(null); } catch (e) {}
            }

            function destinosDoRemetente(cabecalho, porEmail) {
              try {
                const email = MailServices.headerParser.extractHeaderAddressMailboxes(cabecalho.author || "").trim().toLowerCase();
                if (!email || email.includes(",")) return null;
                return porEmail.get(email);
              } catch (e) { return null; }
            }

            function indexarDestinos(conta, identidade, recuperacoes) {
              const destinos = new Map();
              const servidor = conta.incomingServer;
              for (const tipo of TIPOS) {
                const uri = identidade[tipo.uri];
                if (!uri || !uri.startsWith(servidor.rootFolder.URI + "/")) continue;
                let destino;
                try { destino = MailServices.folderLookup.getFolderForURL(uri); } catch (e) { continue; }
                if (!destino || destino.server != servidor || destino.URI != uri) continue;
                destinos.set(tipo, destino);
                // MessageSend._getLocalFallbackUri no Thunderbird 161 usa exatamente estes dois nomes.
                if (!destino.localizedName || !servidor.prettyName) continue;
                const nomeLocal = destino.localizedName + "-" + servidor.prettyName;
                const anterior = recuperacoes.get(nomeLocal);
                if (anterior === undefined) recuperacoes.set(nomeLocal, { tipo, uri });
                else if (anterior && (anterior.tipo != tipo || anterior.uri != uri)) recuperacoes.set(nomeLocal, null);
              }
              return destinos;
            }

            function mover(origem, cabecalhos, destino) {
              return new Promise(resolve => {
                try {
                  MailServices.copy.copyMessages(origem, cabecalhos, destino, true, {
                    QueryInterface: ChromeUtils.generateQI(["nsIMsgCopyServiceListener"]),
                    onStartCopy() {}, onProgress() {}, setMessageKey() {},
                    getMessageId() { return null; },
                    onStopCopy(status) { resolve(Components.isSuccessCode(status)); },
                  }, null, false);
                } catch (e) { resolve(false); }
              });
            }

            let migrando = false;
            async function migrarPastasLocais() {
              if (migrando) return;
              migrando = true;
              try {
                const locais = MailServices.accounts.localFoldersServer;
                if (!locais) return;
                const porEmail = new Map();
                const recuperacoes = new Map();
                for (const conta of contasImap())
                  for (const identidade of conta.identities) {
                    const email = String(identidade.email || "").trim().toLowerCase();
                    if (!email) continue;
                    const destinos = indexarDestinos(conta, identidade, recuperacoes);
                    // O mesmo endereço pode estar configurado em duas contas. Nesse caso a origem é ambígua.
                    if (porEmail.has(email)) porEmail.set(email, null);
                    else porEmail.set(email, destinos);
                  }

                for (const pasta of descendentes(locais.rootFolder)) {
                  if (pasta.getFlag(F.Inbox) || pasta.getFlag(F.Trash) || pasta.getFlag(F.Queue) || pasta.getFlag(F.Junk)) continue;
                  const marcas = TIPOS.filter(t => pasta.getFlag(t.flag));
                  const recuperacao = recuperacoes.get(pasta.name);
                  if (marcas.length > 1 || recuperacao === null) continue;
                  if (recuperacao && (pasta.parent?.URI != locais.rootMsgFolder.URI || (marcas.length && marcas[0] != recuperacao.tipo))) continue;
                  const tipo = recuperacao?.tipo ?? marcas[0];
                  if (!tipo) continue;
                  let cabecalhos = [];
                  try { cabecalhos = [...pasta.messages]; } catch (e) { continue; }
                  if (!cabecalhos.length) continue;
                  const grupos = new Map();
                  for (const cabecalho of cabecalhos) {
                    const destino = destinosDoRemetente(cabecalho, porEmail)?.get(tipo);
                    if (!destino || (recuperacao && recuperacao.uri != destino.URI)) continue;
                    if (!grupos.has(destino.URI)) grupos.set(destino.URI, { destino, itens: [] });
                    grupos.get(destino.URI).itens.push(cabecalho);
                  }
                  for (const { destino, itens } of grupos.values()) {
                    const ok = await mover(pasta, itens, destino);
                    registrar((ok ? "movidas " : "FALHA ao mover ") + itens.length + " mensagem(ns): " + tipo.chave);
                  }
                }
              } catch (e) {
                registrar("erro na migração: " + e.name);
              } finally {
                migrando = false;
              }
            }

            function executar() {
              try { ajustarIdentidades(); } catch (e) { registrar("erro ao ajustar identidades: " + e.name); }
              migrarPastasLocais();
            }

            Services.obs.addObserver(function aoIniciar() {
              Services.obs.removeObserver(aoIniciar, "mail-startup-done");
              // Dá tempo de o Thunderbird listar as pastas do servidor antes de conferir.
              setTimeout(executar, 15000);
              setInterval(executar, 10 * 60 * 1000);
            }, "mail-startup-done");
          })();
        } catch (e) {}

        """;
}
