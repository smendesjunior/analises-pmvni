using System.Xml.Linq;
using MailKit.Security;

namespace Pmvni.Correio.Instantaneas;

// RFC 6120/6121, XEP-0045 e XEP-0199. A identidade do certificado é o domínio do JID.
internal sealed class SessaoXmpp(PerfilConversa perfil, CancellationToken vida, byte[]? certificado) :
    SessaoInstantanea(perfil, vida, certificado)
{
    static readonly XNamespace Cliente = "jabber:client", Seguro = "urn:ietf:params:xml:ns:xmpp-tls",
        Autenticacao = "urn:ietf:params:xml:ns:xmpp-sasl", Vinculo = "urn:ietf:params:xml:ns:xmpp-bind",
        Sala = "http://jabber.org/protocol/muc", PresencaSala = "http://jabber.org/protocol/muc#user",
        Ping = "urn:xmpp:ping", Sessao = "urn:ietf:params:xml:ns:xmpp-session", Atraso = "urn:xmpp:delay";
    readonly string usuario = perfil.Servidor.Usuario.Split('@')[0];
    readonly string dominio = perfil.Servidor.Usuario.Split('@')[1];
    FluxoXmpp? fluxo;

    Task TransmitirAsync(XElement elemento, CancellationToken ct) =>
        EscreverAsync(elemento.ToString(SaveOptions.DisableFormatting), ct);

    async Task<XElement> AbrirAsync(CancellationToken ct)
    {
        fluxo?.Dispose();
        fluxo = new FluxoXmpp(Rede);
        await EscreverAsync($"<stream:stream to='{dominio}' version='1.0' xmlns='{Cliente}' xmlns:stream='{FluxoXmpp.Fluxos}'>",
            ct).ConfigureAwait(false);
        var recursos = await fluxo.ReceberAsync(ct).ConfigureAwait(false);
        if (recursos.Name != FluxoXmpp.Fluxos + "features")
            throw new InvalidDataException("O servidor não informou os recursos XMPP.");
        return recursos;
    }

    protected override async Task AutenticarAsync(string senha, CancellationToken ct)
    {
        var recursos = await AbrirAsync(ct).ConfigureAwait(false);
        if (Perfil.Servidor.Tls == Tls.StartTls)
        {
            if (recursos.Element(Seguro + "starttls") == null)
                throw new InvalidOperationException("O servidor não oferece STARTTLS. Nenhuma senha foi enviada.");
            await TransmitirAsync(new XElement(Seguro + "starttls"), ct).ConfigureAwait(false);
            if ((await fluxo!.ReceberAsync(ct).ConfigureAwait(false)).Name != Seguro + "proceed")
                throw new InvalidOperationException("O servidor rejeitou a proteção TLS. Nenhuma senha foi enviada.");
            await ProtegerAsync(ct).ConfigureAwait(false);
            recursos = await AbrirAsync(ct).ConfigureAwait(false);
        }
        var mecanismos = recursos.Element(Autenticacao + "mechanisms")?.Elements(Autenticacao + "mechanism")
            .Select(m => m.Value.Trim()).ToHashSet() ?? [];
        SaslMechanism mecanismo = mecanismos.Contains("SCRAM-SHA-256") ? new SaslMechanismScramSha256(usuario, senha) :
            mecanismos.Contains("PLAIN") ? new SaslMechanismPlain(usuario, senha) :
            throw new InvalidOperationException("O servidor não oferece SCRAM-SHA-256 nem PLAIN por TLS.");
        await TransmitirAsync(new XElement(Autenticacao + "auth", new XAttribute("mechanism", mecanismo.MechanismName),
            await mecanismo.ChallengeAsync(null, ct).ConfigureAwait(false)), ct).ConfigureAwait(false);
        var resposta = await fluxo!.ReceberAsync(ct).ConfigureAwait(false);
        while (resposta.Name == Autenticacao + "challenge" && !mecanismo.IsAuthenticated)
        {
            string valor = await mecanismo.ChallengeAsync(resposta.Value, ct).ConfigureAwait(false);
            await TransmitirAsync(new XElement(Autenticacao + "response", valor), ct).ConfigureAwait(false);
            resposta = await fluxo.ReceberAsync(ct).ConfigureAwait(false);
        }
        if (resposta.Name != Autenticacao + "success") throw new InvalidOperationException("O servidor rejeitou a conta XMPP.");
        if (!mecanismo.IsAuthenticated && resposta.Value.Length > 0)
            await mecanismo.ChallengeAsync(resposta.Value, ct).ConfigureAwait(false);
        if (!mecanismo.IsAuthenticated) throw new InvalidDataException("A autenticação XMPP não foi confirmada.");

        recursos = await AbrirAsync(ct).ConfigureAwait(false);
        if (recursos.Element(Vinculo + "bind") == null) throw new InvalidDataException("Não foi possível vincular o recurso XMPP.");
        var vinculo = await DefinirAsync(new XElement(Vinculo + "bind"), ct).ConfigureAwait(false);
        string jid = vinculo.Element(Vinculo + "bind")?.Element(Vinculo + "jid")?.Value ?? "";
        if (!jid.StartsWith(Perfil.Servidor.Usuario + "/", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A identidade vinculada não confere com a conta XMPP.");
        if (recursos.Element(Sessao + "session") is { } antiga && antiga.Element(Sessao + "optional") == null)
            await DefinirAsync(new XElement(Sessao + "session"), ct).ConfigureAwait(false);
        await TransmitirAsync(new XElement(Cliente + "presence"), ct).ConfigureAwait(false);
    }

    async Task<XElement> DefinirAsync(XElement conteudo, CancellationToken ct)
    {
        string id = Guid.NewGuid().ToString("N");
        await TransmitirAsync(new XElement(Cliente + "iq", new XAttribute("id", id), new XAttribute("type", "set"), conteudo),
            ct).ConfigureAwait(false);
        var resposta = await fluxo!.ReceberAsync(ct).ConfigureAwait(false);
        if (resposta.Name == Cliente + "iq" && (string?)resposta.Attribute("id") == id &&
            (string?)resposta.Attribute("type") == "result") return resposta;
        throw new InvalidDataException("O servidor não confirmou a abertura da sessão XMPP.");
    }

    protected override async Task<LinhaConversa?> LerAsync(CancellationToken ct)
    {
        var item = await fluxo!.ReceberAsync(ct).ConfigureAwait(false);
        string de = (string?)item.Attribute("from") ?? "";
        string tipo = (string?)item.Attribute("type") ?? "";
        var partes = de.Split('/', 2);
        string jid = partes[0];
        if (item.Name == Cliente + "iq")
        {
            if (tipo is "get" or "set" && item.Attribute("id") is { } id)
            {
                bool ping = tipo == "get" && item.Element(Ping + "ping") != null;
                await TransmitirAsync(new XElement(Cliente + "iq", new XAttribute(id),
                    de.Length == 0 ? null : new XAttribute("to", de),
                    new XAttribute("type", ping ? "result" : "error"),
                    ping ? null : new XElement(Cliente + "error", new XAttribute("type", "cancel"),
                        new XElement(XName.Get("service-unavailable", "urn:ietf:params:xml:ns:xmpp-stanzas")))),
                    ct).ConfigureAwait(false);
            }
            return null;
        }
        bool sala = tipo == "groupchat" || item.Element(PresencaSala + "x") != null;
        string autor = sala && partes.Length > 1 ? partes[1] : jid;
        if (tipo == "error")
            return new(TipoLinha.Erro, jid, "XMPP", "O servidor não aceitou a última operação para este destino.", sala);
        if (item.Name == Cliente + "presence" && tipo is "" or "unavailable")
        {
            string estado = tipo == "unavailable" ? "Desconectado" : item.Element(Cliente + "show")?.Value switch
            {
                "away" or "xa" => "Ausente", "dnd" => "Ocupado", _ => "Disponível"
            };
            return new(TipoLinha.Presenca, jid, autor, estado, sala);
        }
        if (item.Name != Cliente + "message" || item.Element(Cliente + "body") is not { } corpo) return null;
        if (sala && autor == usuario && item.Element(Atraso + "delay") == null) return null;
        DateTimeOffset? quando = DateTimeOffset.TryParse((string?)item.Element(Atraso + "delay")?.Attribute("stamp"),
            out var data) ? data : null;
        return new(TipoLinha.Recebida, jid, autor, corpo.Value, sala, quando);
    }

    protected override Task MensagemAsync(string destino, string texto, bool sala, CancellationToken ct) =>
        TransmitirAsync(new XElement(Cliente + "message", new XAttribute("to", destino),
            new XAttribute("type", sala ? "groupchat" : "chat"), new XAttribute("id", Guid.NewGuid().ToString("N")),
            new XElement(Cliente + "body", texto)), ct);

    protected override Task ParticiparAsync(string sala, bool entrar, CancellationToken ct) =>
        TransmitirAsync(new XElement(Cliente + "presence", new XAttribute("to", sala + "/" + usuario),
            entrar ? new XElement(Sala + "x") : new XAttribute("type", "unavailable")), ct);

    protected override void Liberar() => fluxo?.Dispose();
}
