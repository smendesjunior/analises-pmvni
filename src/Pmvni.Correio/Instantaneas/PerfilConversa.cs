using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Instantaneas;

internal enum ProtocoloConversa { Irc, Xmpp }
internal enum TipoLinha { Recebida, Enviada, Aviso, Presenca, Erro }
internal sealed record LinhaConversa(TipoLinha Tipo, string Destino, string Autor, string Texto,
    bool Sala = false, DateTimeOffset? Data = null)
{
    internal DateTimeOffset Quando { get; } = Data ?? DateTimeOffset.Now;
}

internal sealed record PerfilConversa(string Id, string Nome, string ContaId, ProtocoloConversa Protocolo, Servidor Servidor)
{
    public override string ToString() => $"{Nome} · {Protocolo.ToString().ToUpperInvariant()}";

    internal static PerfilConversa? Ler(ProvedorCorreio origem)
    {
        if (origem.Tipo != TipoProvedor.Conversa) return null;
        var protocolo = (origem.Protocolo ?? origem.Nome).ToLowerInvariant() switch
        {
            "prpl-irc" or "irc" => ProtocoloConversa.Irc,
            "prpl-jabber" or "prpl-xmpp" or "xmpp" => ProtocoloConversa.Xmpp,
            _ => (ProtocoloConversa?)null
        };
        if (protocolo == null) return null;
        var irc = protocolo == ProtocoloConversa.Irc;
        var tls = irc ? Tls.Direto : origem.Seguranca ?? Tls.StartTls;
        var porta = origem.Porta ?? (irc ? 6697 : tls == Tls.StartTls ? 5222 : 5223);
        return new(origem.Id, origem.Nome, origem.ContaId, protocolo.Value,
            new Servidor(origem.Endereco, porta, origem.Usuario, tls));
    }

    internal ProvedorCorreio Salvar()
    {
        Validar();
        return new ProvedorCorreio(Id, TipoProvedor.Conversa, Nome.Trim(), Servidor.Host, Servidor.Usuario, ContaId)
        {
            Protocolo = Protocolo.ToString(), Seguranca = Servidor.Tls, Porta = Servidor.Porta
        };
    }

    internal void Validar()
    {
        ContaProvedor.Validar(Servidor);
        if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Nome) || Nome.Any(char.IsControl) ||
            Nome.Length > 120 || !Enum.IsDefined(Protocolo))
            throw new ArgumentException("Informe um nome para identificar a conexão.");
        if (Protocolo == ProtocoloConversa.Irc)
        {
            if (Servidor.Tls != Tls.Direto) throw new ArgumentException("Use TLS direto para IRC.");
            if (!Apelido(Servidor.Usuario)) throw new ArgumentException("Confira o apelido de IRC.");
        }
        else if (!Jid(Servidor.Usuario)) throw new ArgumentException("Informe o endereço XMPP, como nome@domínio.");
    }

    static bool Apelido(string nome) => nome.Length is > 0 and <= 64 &&
        !char.IsDigit(nome[0]) && nome[0] != '-' &&
        nome.All(c => char.IsAsciiLetterOrDigit(c) || @"[]\^{|}_-".Contains(c) || c == (char)96);

    static bool Jid(string jid)
    {
        var i = jid.IndexOf('@');
        return i is > 0 and <= 1023 && jid.Length < 2048 && i == jid.LastIndexOf('@') &&
            !jid.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || "\"&'/:<>".Contains(c)) &&
            Uri.CheckHostName(jid[(i + 1)..]) == UriHostNameType.Dns;
    }

    internal void ValidarDestino(string destino, bool sala)
    {
        if (Protocolo == ProtocoloConversa.Xmpp)
        {
            if (!Jid(destino)) throw new ArgumentException("Informe um endereço XMPP sem o recurso.");
        }
        else if (sala)
        {
            if (destino.Length is < 2 or > 64 || destino[0] is not ('#' or '&') ||
                destino.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || ",:".Contains(c)))
                throw new ArgumentException("Informe o canal IRC, por exemplo #equipe.");
        }
        else if (!Apelido(destino)) throw new ArgumentException("Informe um apelido de IRC válido.");
    }
}
