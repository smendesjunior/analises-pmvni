using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pmvni.Correio.Migracao;

namespace Pmvni.Correio.Testes.Migracao;

internal sealed class PerfilSintetico : IDisposable
{
    readonly Temporarios temporarios = new();
    internal string Raiz => Path.Combine(temporarios.Pasta, "PMVNI", "Correio");
    internal string Perfil => Path.Combine(Raiz, "Perfil");
    internal MigradorCorreio Migrador => new(Raiz);
    internal int Sessoes { get; private set; }
    internal CentralCorreio Abrir() => new(new CofreCorreio(Path.Combine(Raiz, "Nativo")), (_, _) =>
    {
        Sessoes++;
        throw new InvalidOperationException("Uma migração nunca deve iniciar sessões de rede.");
    });

    internal string Gravar(string relativo, string texto)
    {
        string arquivo = Path.Combine(Perfil, relativo);
        Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
        File.WriteAllText(arquivo, texto, new UTF8Encoding(false));
        return arquivo;
    }

    internal string[] Resumo(string pasta)
    {
        return Directory.EnumerateFiles(pasta, "*", SearchOption.AllDirectories).Order()
            .Select(caminho =>
            {
                using var arquivo = File.OpenRead(caminho);
                return Path.GetRelativePath(pasta, caminho) + "=" + Convert.ToHexString(SHA256.HashData(arquivo));
            }).ToArray();
    }

    internal void Preencher()
    {
        var prefs = new Dictionary<string, object>
        {
            ["mail.accountmanager.accounts"] = "account1,account2",
            ["mail.account.account1.server"] = "server1",
            ["mail.account.account1.identities"] = "id1,id2",
            ["mail.account.account2.server"] = "server2",
            ["mail.server.server2.type"] = "none",
            ["mail.server.server1.type"] = "imap",
            ["mail.server.server1.hostname"] = "imap.exemplo.invalid",
            ["mail.server.server1.userName"] = "ana@exemplo.invalid",
            ["mail.server.server1.socketType"] = 3,
            ["mail.server.server1.authMethod"] = 10,
            ["mail.server.server1.port"] = 993,
            ["mail.server.server1.name"] = "Equipe",
            ["mail.server.server1.password"] = "segredo-descartado",
            ["mail.server.server1.directory-rel"] = "[ProfD]ImapMail/caixa",
            ["mail.server.server1.namespace.personal"] = "\"INBOX.\"",
            ["mail.identity.id1.useremail"] = "ana@exemplo.invalid",
            ["mail.identity.id1.fullName"] = "Ana",
            ["mail.identity.id1.htmlSigText"] = "<b>Equipe</b><script>ignorar()</script>",
            ["mail.identity.id1.htmlSigFormat"] = true,
            ["mail.identity.id1.reply_to"] = "coletivo@exemplo.invalid",
            ["mail.identity.id1.fcc_folder"] = "imap://ana%40exemplo.invalid@imap.exemplo.invalid/INBOX/Sent",
            ["mail.identity.id1.draft_folder"] = "imap://ana%40exemplo.invalid@imap.exemplo.invalid/INBOX/MeuRascunho",
            ["mail.identity.id1.smtpServer"] = "smtp1",
            ["mail.identity.id1.sign_mail"] = true,
            ["mail.identity.id1.signing_cert_name"] = "Certificado de teste",
            ["mail.identity.id2.useremail"] = "alias@exemplo.invalid",
            ["mail.identity.id2.fullName"] = "Equipe",
            ["mail.identity.id2.attach_signature"] = true,
            ["mail.identity.id2.sig_file-rel"] = "[ProfD]assinatura.txt",
            ["mail.identity.id2.openpgp_key_id"] = "12345678",
            ["mail.smtp.defaultserver"] = "smtp1",
            ["mail.smtpserver.smtp1.hostname"] = "smtp.exemplo.invalid",
            ["mail.smtpserver.smtp1.username"] = "ana@exemplo.invalid",
            ["mail.smtpserver.smtp1.try_ssl"] = 3,
            ["mail.smtpserver.smtp1.port"] = 465,
            ["mailnews.tags.dono.tag"] = "PROCESSOS EQUIPE A",
            ["mailnews.tags.dono.color"] = "#123456",
            ["mailnews.tags.dono.ordinal"] = "0",
            ["mailnews.tags.outra.tag"] = "Acompanhar",
            ["mail.uidensity"] = 0,
            ["extensions.cartoes-fluent.conversationNewestFirst"] = true,
            ["mail.biff.show_alert"] = false,
            ["calendar.registry.agenda.type"] = "caldav",
            ["calendar.registry.agenda.uri"] = "https://agenda.exemplo.invalid/cal",
            ["calendar.registry.insegura.type"] = "ics",
            ["calendar.registry.insegura.uri"] = "https://agenda.exemplo.invalid/cal?chave=segredo-descartado",
            ["ldap_2.servers.grupo.carddav.url"] = "https://diretorio.exemplo.invalid/pessoas",
            ["messenger.account.chat.protocol"] = "prpl-irc",
            ["messenger.account.chat.options.server"] = "chat.exemplo.invalid",
            ["messenger.account.chat.name"] = "apelido"
        };
        Gravar("prefs.js", "// Perfil isolado\n" + string.Join("\n", prefs.Select(p =>
            $"user_pref({JsonSerializer.Serialize(p.Key)}, {JsonSerializer.Serialize(p.Value)});")) +
            "\nuser_pref(\"mail.account.incerta.server\", executar());\n");
        Gravar("assinatura.txt", "Assinatura de texto");
        Gravar("logins.json", "segredo-descartado");
        Gravar("ImapMail/caixa/msgFilterRules.dat", """
            version="9"
            logging="no"
            name="Organizar"
            enabled="yes"
            type="17"
            action="Move to folder"
            actionValue="imap://ana%40exemplo.invalid@imap.exemplo.invalid/INBOX/Acompanhamento"
            action="AddTag"
            actionValue="outra"
            condition="AND (from,contains,@teste.invalid) AND (subject,contains,Parecer)"
            name="Encaminhamento"
            enabled="yes"
            action="Forward"
            actionValue="alguem@teste.invalid"
            condition="ALL"
            """);
        Gravar("ImapMail/caixa/INBOX", "From - Sun Dec 20 11:10:00 2026\r\nFrom: ana@exemplo.invalid\r\n\r\ncache\r\n");
    }

    public void Dispose() => temporarios.Dispose();
}
