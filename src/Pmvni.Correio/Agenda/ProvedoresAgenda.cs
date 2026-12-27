namespace Pmvni.Correio.Agenda;

internal static class ProvedoresAgenda
{
    internal static Uri Validar(ProvedorCorreio provedor)
    {
        bool diretorio = provedor.Tipo == TipoProvedor.Ldap;
        if (provedor.Tipo is not (TipoProvedor.CardDav or TipoProvedor.CalDav or TipoProvedor.Ics or TipoProvedor.Ldap))
            throw new InvalidOperationException("O protocolo foi preservado para revisão e não aceita conexão nesta versão.");
        if (string.IsNullOrWhiteSpace(provedor.Nome) || string.IsNullOrWhiteSpace(provedor.Id) ||
            string.IsNullOrWhiteSpace(provedor.ContaId))
            throw new FormatException("Informe o nome do provedor e a conta de destino.");
        if (!Uri.TryCreate(provedor.Endereco, UriKind.Absolute, out var uri) ||
            uri.Scheme != (diretorio ? "ldaps" : Uri.UriSchemeHttps) || uri.Host.Length == 0 ||
            uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0 ||
            provedor.Endereco.Contains('\\') || provedor.Endereco.Any(char.IsControl))
            throw new FormatException(diretorio
                ? "Informe ldaps://servidor/base, sem credenciais ou parâmetros."
                : "Informe a URL HTTPS da coleção ou do arquivo ICS, sem credenciais nem parâmetros.");
        if (provedor.Usuario.Any(char.IsControl) || !diretorio && provedor.Usuario.Contains(':'))
            throw new FormatException("Confira o nome de usuário do provedor.");
        if (diretorio && !Uri.UnescapeDataString(uri.AbsolutePath).Contains('='))
            throw new FormatException("Informe o caminho da base LDAP, por exemplo dc=exemplo,dc=invalid.");
        if (provedor.Tipo is TipoProvedor.CardDav or TipoProvedor.CalDav && !uri.AbsolutePath.EndsWith('/'))
            return new Uri(uri.AbsoluteUri + "/");
        return uri;
    }

    internal static void VerificarAcesso(ProvedorCorreio provedor, string? senha)
    {
        if (!provedor.Ativo) throw new InvalidOperationException("Ative e autentique o provedor antes de usar.");
        if (provedor.Tipo == TipoProvedor.Ics && provedor.Usuario.Length == 0 && string.IsNullOrEmpty(senha)) return;
        if (string.IsNullOrWhiteSpace(provedor.Usuario) || string.IsNullOrEmpty(senha) || senha.Contains('\0'))
            throw new InvalidOperationException("Informe o usuário e a senha deste provedor.");
    }

    internal static bool MesmaConexao(ProvedorCorreio a, ProvedorCorreio b) =>
        a.Id == b.Id && a.ContaId == b.ContaId && a.Tipo == b.Tipo &&
        a.Endereco == b.Endereco && a.Usuario == b.Usuario;

    internal static string Chave(ProvedorCorreio p) => "autenticacao/agenda/" +
        Conversas.ChaveLocal(p.ContaId, $"{p.Tipo}\n{p.Id}\n{p.Endereco}\n{p.Usuario}");

    internal static Preferencias Configurar(Preferencias atuais, string conta, ProvedorCorreio? anterior, ProvedorCorreio novo)
    {
        if (novo.ContaId != conta || !atuais.Contas.Any(c => c.Id == conta)) throw CatalogoAgenda.Conflito();
        if (string.IsNullOrWhiteSpace(novo.Nome)) throw new FormatException("Informe o nome do provedor.");
        if (novo.Ativo) _ = Validar(novo);
        var outro = atuais.Provedores.FirstOrDefault(p => p.Id == novo.Id);
        if (anterior != outro || anterior != null && (!CatalogoAgenda.DaConta(anterior.ContaId, conta) ||
            anterior.Tipo != novo.Tipo || anterior.Id != novo.Id)) throw CatalogoAgenda.Conflito();
        if (anterior != null && !MesmaConexao(anterior, novo) &&
            (atuais.Pessoas.Any(p => p.Remoto?.ProvedorId == novo.Id) || atuais.Agenda.Any(a => a.Remoto?.ProvedorId == novo.Id)))
            throw new InvalidOperationException("Crie outro provedor para trocar de coleção ou usuário. Os vínculos atuais serão preservados.");
        return atuais with { Provedores = anterior == null ? [.. atuais.Provedores, novo] :
            [.. atuais.Provedores.Select(p => p.Id == novo.Id ? novo : p)] };
    }

    internal static void Conferir(Preferencias atuais, ProvedorCorreio provedor)
    {
        if (!provedor.Ativo || !atuais.Provedores.Contains(provedor) || !atuais.Contas.Any(c => c.Id == provedor.ContaId))
            throw CatalogoAgenda.Conflito();
    }
}

/// <summary>Uma leitura incompleta não é aplicável. Ausência no índice remoto preserva uma cópia identificada.</summary>
internal sealed record LeituraDav(ProvedorCorreio Provedor, PessoaCorreio[] AntesPessoas, Compromisso[] AntesAgenda,
    PessoaCorreio[] Pessoas, Compromisso[] Agenda, int RecursosLidos, int RecursosReusados)
{
    internal int Ausentes => Pessoas.Count(p => p.Remoto?.Ausente == true) + Agenda.Count(a => a.Remoto?.Ausente == true);

    internal Preferencias Aplicar(Preferencias atuais)
    {
        ProvedoresAgenda.Conferir(atuais, Provedor);
        bool Pessoa(PessoaCorreio p) => p.ContaId == Provedor.ContaId && p.Remoto?.ProvedorId == Provedor.Id;
        bool Evento(Compromisso a) => a.ContaId == Provedor.ContaId && a.Remoto?.ProvedorId == Provedor.Id;
        if (!atuais.Pessoas.Where(Pessoa).SequenceEqual(AntesPessoas) || !atuais.Agenda.Where(Evento).SequenceEqual(AntesAgenda) ||
            Pessoas.Any(p => !Pessoa(p)) || Agenda.Any(a => !Evento(a))) throw CatalogoAgenda.Conflito();
        return atuais with
        {
            Pessoas = [.. atuais.Pessoas.Where(p => !Pessoa(p)), .. Pessoas],
            Agenda = [.. atuais.Agenda.Where(a => !Evento(a)), .. Agenda]
        };
    }
}
