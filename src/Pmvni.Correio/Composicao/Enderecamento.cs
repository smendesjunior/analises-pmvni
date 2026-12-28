using System.Globalization;
using System.Text.RegularExpressions;
using MimeKit;
using MimeKit.Utils;

namespace Pmvni.Correio.Composicao;

internal sealed record RemetenteDeEscrita(string ContaId, string EnderecoConta, Identidade Identidade, bool Ativa)
{
    internal string Rotulo
    {
        get
        {
            var nome = Identidade.Nome;
            var texto = string.IsNullOrWhiteSpace(nome) || nome == Identidade.Endereco
                ? Identidade.Endereco : $"{Identidade.Endereco} · {nome}";
            if (!EnderecoConta.Equals(Identidade.Endereco, StringComparison.OrdinalIgnoreCase))
                texto += $" · via {EnderecoConta}";
            return Ativa ? texto : $"Conectar · {texto}";
        }
    }

    internal static RemetenteDeEscrita[] Listar(IEnumerable<Conta> contas, string atual) =>
        [.. contas.OrderByDescending(c => c.Id == atual).ThenByDescending(c => c.Ativa)
            .SelectMany(c => Enderecamento.Identidades(c).Select(i =>
                new RemetenteDeEscrita(c.Id, c.Endereco, i, c.Ativa)))];
}

internal sealed record Enderecamento(MailboxAddress[] Para, MailboxAddress[] Cc, MailboxAddress[] Cco)
{
    static readonly StringComparer Igual = StringComparer.OrdinalIgnoreCase;
    static readonly ParserOptions Sintaxe = new()
    {
        AddressParserComplianceMode = RfcComplianceMode.Strict
    };

    internal static IReadOnlyList<Identidade> Identidades(Conta conta)
    {
        var identidades = conta.Identidades.ToList();
        if (!identidades.Any(i => Igual.Equals(i.Endereco, conta.Endereco)))
            identidades.Insert(0, new(conta.Nome, conta.Endereco));
        return identidades;
    }

    // O mesmo domínio pode vir em Unicode no cadastro e em Punycode no MIME.
    // Compare as duas formas, mas use sempre a identidade cadastrada para o envio.
    static string Chave(MailboxAddress email) => DominioNormalizado(email) is { } dominio
        ? email.LocalPart + "@" + dominio : email.Address;

    static string Chave(string endereco) =>
        MailboxAddress.TryParse(Sintaxe, endereco, out var email) && Igual.Equals(email.Address, endereco)
            ? Chave(email) : endereco;

    internal static bool MesmaCaixa(Identidade identidade, MailboxAddress email) =>
        Igual.Equals(Chave(identidade.Endereco), Chave(email));

    // A conta já foi indicada pelo chamador. Aqui só se escolhe uma das identidades dessa conta.
    internal static Identidade Escolher(Conta conta, IEnumerable<MailboxAddress> candidatos)
    {
        var opcoes = Identidades(conta);
        foreach (var email in candidatos)
            if (opcoes.FirstOrDefault(i => MesmaCaixa(i, email)) is { } identidade)
                return identidade;
        return opcoes[0];
    }

    internal static Enderecamento Resposta(Conta conta, MimeMessage original, bool todos)
    {
        var vistos = new HashSet<string>(Identidades(conta).Select(i => Chave(i.Endereco)), Igual);
        var diretos = original.ReplyTo.Mailboxes.Any() ? original.ReplyTo.Mailboxes : original.From.Mailboxes;
        var para = diretos.Where(i => vistos.Add(Chave(i))).ToArray();
        // Ao complementar uma mensagem de autoria própria, mantenha os destinatários visíveis.
        if (para.Length == 0 && original.From.Mailboxes.Any(i => vistos.Contains(Chave(i))))
            para = original.To.Mailboxes.Where(i => vistos.Add(Chave(i))).ToArray();
        var cc = todos ? original.To.Mailboxes.Concat(original.Cc.Mailboxes)
            .Where(i => vistos.Add(Chave(i))).ToArray() : [];
        if (para.Length == 0 && cc.Length > 0)
            (para, cc) = (cc[..1], cc[1..]);
        return new(para, cc, []);
    }

    internal static string Assunto(string? original, bool encaminhar)
    {
        var texto = (original ?? "").Trim();
        string padrao = encaminhar ? @"^(?:fw[d]?|enc|encaminhad[ao])\s*:" : @"^(?:re|res)(?:\[\d+\])?\s*:";
        return Regex.IsMatch(texto, padrao, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(100)) ? texto : (encaminhar ? "Enc: " : "Re: ") + texto;
    }

    internal static string Exibir(IEnumerable<MailboxAddress> enderecos) =>
        string.Join(", ", enderecos.Select(i => i.ToString(false)));

    internal static Enderecamento Validar(string para, string cc, string cco)
    {
        MailboxAddress[] Ler(string campo, string texto)
        {
            if (!TentarLer(texto, out var lista))
                throw new AvisoComposicao($"Confira os endereços de {campo}. Separe-os com vírgula ou ponto e vírgula.");
            return lista;
        }

        var vistos = new HashSet<string>(Igual);
        var principais = Ler("Para", para).Where(i => vistos.Add(Chave(i))).ToArray();
        var copias = Ler("Cc", cc).Where(i => vistos.Add(Chave(i))).ToArray();
        var ocultos = Ler("Cco", cco);
        if (ocultos.Any(i => vistos.Contains(Chave(i))))
            throw new AvisoComposicao("Um endereço de Cco também está em Para ou Cc. Retire-o de um dos campos antes de enviar.");
        ocultos = ocultos.Where(i => vistos.Add(Chave(i))).ToArray();
        if (vistos.Count == 0)
            throw new AvisoComposicao("Informe pelo menos um destinatário.");
        return new(principais, copias, ocultos);
    }

    internal static bool TentarLer(string texto, out MailboxAddress[] enderecos)
    {
        enderecos = [];
        if (string.IsNullOrWhiteSpace(texto)) return true;
        if (texto.Length > 65536 || texto.Any(char.IsControl)) return false;
        var partes = Separar(texto);
        var validados = new List<MailboxAddress>();
        for (int i = 0; i < partes.Count; i++)
        {
            string parte = partes[i].Trim();
            if (i == partes.Count - 1 && parte.Length == 0) break;
            if (!MailboxAddress.TryParse(Sintaxe, parte, out var email) ||
                string.IsNullOrEmpty(email.Domain) || string.IsNullOrEmpty(email.LocalPart) ||
                email.Address.Any(char.IsControl) || !EnderecoSmtpValido(email))
                return false;
            validados.Add(email);
        }
        enderecos = [.. validados];
        return enderecos.Length > 0;
    }

    static bool EnderecoSmtpValido(MailboxAddress caixa)
    {
        if (SmtpUtf8AddressValidator.IsValid(caixa)) return true;
        // MimeKit distingue os rótulos A (ASCII, xn--) dos rótulos Unicode no
        // validador SMTPUTF8. Só aceite a variante ASCII após conferir seu IDN.
        if (!caixa.Domain.Contains("xn--", StringComparison.OrdinalIgnoreCase) ||
            !SmtpAddressValidator.IsValid(caixa)) return false;
        try
        {
            var idn = new IdnMapping { UseStd3AsciiRules = true };
            return Igual.Equals(idn.GetAscii(idn.GetUnicode(caixa.Domain)), caixa.Domain);
        }
        catch (ArgumentException) { return false; }
    }

    // "Pessoa, Nome" <pessoa@exemplo.invalid> precisa continuar sendo uma única sugestão.
    internal static List<string> Separar(string texto)
    {
        List<string> partes = [];
        int inicio = 0, comentario = 0;
        bool aspas = false, escape = false;
        for (int i = 0; i < texto.Length; i++)
        {
            var c = texto[i];
            if (escape) { escape = false; continue; }
            if ((aspas || comentario > 0) && c == '\\') { escape = true; continue; }
            if (c == '"' && comentario == 0) aspas = !aspas;
            if (aspas) continue;
            if (c == '(') comentario++;
            if (c == ')' && comentario > 0) comentario--;
            if (comentario > 0 || c is not (',' or ';')) continue;
            partes.Add(texto[inicio..i]);
            inicio = i + 1;
        }
        partes.Add(texto[inicio..]);
        return partes;
    }

    internal IEnumerable<MailboxAddress> Todos => Para.Concat(Cc).Concat(Cco);

    static string? DominioNormalizado(MailboxAddress caixa)
    {
        var valor = caixa.Domain;
        if (string.IsNullOrEmpty(valor) || valor.Length > 253 || !valor.Contains('.') || valor.EndsWith('.')) return null;
        try
        {
            var ascii = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(valor);
            return Uri.CheckHostName(ascii) == UriHostNameType.Dns ? ascii.ToLowerInvariant() : null;
        }
        catch (ArgumentException) { return null; }
    }

    // O alias escolhido não define o perímetro de revisão. Na dúvida todos os
    // destinatários são exibidos, inclusive os de cópia e cópia oculta.
    internal string[] Externos(Conta conta, out string? dominio)
    {
        var referencia = TentarLer(conta.Endereco, out var titular) && titular.Length == 1
            ? DominioNormalizado(titular[0]) : null;
        dominio = referencia;
        return Todos.Where(i => referencia == null || referencia != DominioNormalizado(i)).Select(i => i.Address).ToArray();
    }

    internal static IEnumerable<SugestaoDeContato> Sugerir(IReadOnlyList<SugestaoDeContato> contatos, string texto)
    {
        var busca = Separar(texto)[^1].Trim();
        return busca.Length == 0 ? [] : contatos.Where(c => Contem(c.Nome, busca) || Contem(c.Enderecos, busca)).Take(12);
    }

    internal static bool Contem(string texto, string busca) =>
        CultureInfo.GetCultureInfo("pt-BR").CompareInfo.IndexOf(texto, busca, CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreCase) >= 0;

    internal static string Completar(string texto, SugestaoDeContato contato)
    {
        if (!TentarLer(contato.Enderecos, out var correios)) throw new AvisoComposicao("O contato possui endereço inválido.");
        var ultimo = Separar(texto)[^1];
        var prefixo = texto[..(texto.Length - ultimo.Length)].TrimEnd();
        if (correios.Length == 1 && string.IsNullOrWhiteSpace(correios[0].Name) && !contato.Nome.Any(char.IsControl))
            correios[0].Name = contato.Nome;
        return (prefixo.Length == 0 ? "" : prefixo + " ") + Exibir(correios) + "; ";
    }

    internal static bool MencionaAnexo(string texto) =>
        Regex.IsMatch(texto, @"\b(anex[oa]s?|anexei|anexad[oa]s?|anexando|segue[m]? (o |os |a |as )?(arquivo|documento|pdf)s?)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
}

/// <summary>Mensagem preparada para o usuário, sem corpo do e-mail, credenciais ou caminhos.</summary>
internal sealed class AvisoComposicao(string mensagem) : InvalidOperationException(mensagem);
