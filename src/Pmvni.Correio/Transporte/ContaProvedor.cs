using MimeKit;

namespace Pmvni.Correio.Transporte;

internal enum UsoCredencial { Compartilhar, Confirmar, Separar }

/// <summary>Preenche o formulário. Nunca seleciona ou mescla uma conta já existente pelo endereço.</summary>
public static class ContaProvedor
{
    public static Conta? Sugerir(string endereco)
    {
        if (string.IsNullOrWhiteSpace(endereco) || endereco.Any(char.IsControl) ||
            !MailboxAddress.TryParse(endereco.Trim(), out var caixa) ||
            !string.Equals(endereco.Trim(), caixa.Address, StringComparison.OrdinalIgnoreCase))
            return null;

        var email = caixa.Address;
        var dominio = email[(email.LastIndexOf('@') + 1)..].ToLowerInvariant();
        return dominio switch
        {
            "vendanova.es.gov.br" => Nova("email-ssl.com.br", "email-ssl.com.br", Autenticacao.Senha, CopiaEnviados.Confirmar),
            "gmail.com" or "googlemail.com" => Nova("imap.gmail.com", "smtp.gmail.com", Autenticacao.OAuth2, CopiaEnviados.Servidor),
            "outlook.com" or "outlook.com.br" or "hotmail.com" or "hotmail.com.br" or "live.com" or "msn.com" =>
                Nova("outlook.office365.com", "smtp-mail.outlook.com", Autenticacao.OAuth2, CopiaEnviados.Servidor, startTls: true),
            _ => null
        };

        Conta Nova(string imap, string smtp, Autenticacao autenticacao, CopiaEnviados copia, bool startTls = false) =>
            new(Guid.NewGuid().ToString("N"), email, new Servidor(imap, 993, email, Tls.Direto, autenticacao),
                new Servidor(smtp, startTls ? 587 : 465, email, startTls ? Tls.StartTls : Tls.Direto, autenticacao))
            {
                Identidades = [new Identidade("", email)],
                Copia = copia
            };
    }

    internal static void Validar(Servidor servidor)
    {
        if (string.IsNullOrWhiteSpace(servidor.Host) || servidor.Host.Any(char.IsWhiteSpace) ||
            servidor.Host.Any(char.IsControl) || Uri.CheckHostName(servidor.Host) == UriHostNameType.Unknown ||
            servidor.Porta is < 1 or > 65535 || string.IsNullOrWhiteSpace(servidor.Usuario) ||
            servidor.Usuario.Any(char.IsControl) || !Enum.IsDefined(servidor.Autenticacao) || !Enum.IsDefined(servidor.Tls))
            throw new ArgumentException("Confira o servidor, a porta, a autenticação e o usuário da conta.");
    }

    // As identidades e os aliases pertencem ao envelope. A decisão de autenticação
    // usa os dois servidores e os logins efetivos, inclusive após uma importação.
    internal static UsoCredencial CredencialSmtp(Conta conta)
    {
        Validar(conta.Imap);
        Validar(conta.Smtp);
        if (conta.Imap.Autenticacao != conta.Smtp.Autenticacao) return UsoCredencial.Separar;
        static bool MesmoDestino(Servidor real, Servidor sugerido) =>
            real.Host.Equals(sugerido.Host, StringComparison.OrdinalIgnoreCase) &&
            real.Porta == sugerido.Porta && real.Tls == sugerido.Tls;
        return conta.Imap.Usuario == conta.Smtp.Usuario && Sugerir(conta.Endereco) is { } padrao &&
            MesmoDestino(conta.Imap, padrao.Imap) && MesmoDestino(conta.Smtp, padrao.Smtp)
            ? UsoCredencial.Compartilhar : UsoCredencial.Confirmar;
    }

    internal static Autorizacao AcessoManual(Conta conta, string imap, string? smtp, bool confirmouUso)
    {
        var uso = CredencialSmtp(conta);
        if (string.IsNullOrEmpty(imap) || smtp is { Length: 0 })
            throw new ArgumentException("Informe as credenciais dos dois serviços.");
        if (uso == UsoCredencial.Separar && (smtp == null || imap == smtp))
            throw new ArgumentException("Os métodos de autenticação são diferentes. Informe uma credencial para cada serviço.");
        if (smtp == null && uso == UsoCredencial.Confirmar && !confirmouUso)
            throw new InvalidOperationException("Confirme os usuários e os servidores antes de reutilizar a credencial.");
        return new(imap, smtp ?? imap);
    }
}
