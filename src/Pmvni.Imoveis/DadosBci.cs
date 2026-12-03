using System.Globalization;
using System.Text.RegularExpressions;

namespace Pmvni.Imoveis;

/// <summary>2026-12-02: as linhas da ficha do lote que vêm do BCI (Ficha do Contribuinte no GPI). O BCI é mais novo que a base QGIS, então
/// cada linha daqui substitui a de mesmo rótulo da base (contribuinte, endereço, bairro, situação, quadra e lote, loteamento, áreas...).
/// Os campos fora das abas numeradas chegam na aba <see cref="AbaCadastro"/> como "GPI - tid" (o atributo tid do GPI).</summary>
public static partial class DadosBci
{
    public const string AbaCadastro = "0 - CADASTRO DO GPI";
    static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Ignora os identificadores de menus, abas e botões do GPI capturados pelas versões anteriores.
    /// O valor do campo não participa da decisão: por exemplo, “Cadastros” pode ser texto cadastral legítimo.</summary>
    public static bool CampoDoCadastro(string chave)
    {
        var tid = chave.StartsWith("GPI - ", StringComparison.OrdinalIgnoreCase) ? chave[6..] : chave;
        return !tid.StartsWith("acesso_navegacao_", StringComparison.OrdinalIgnoreCase)
            && !tid.Equals("btnFechar", StringComparison.OrdinalIgnoreCase)
            && !tid.Equals("Contribuintes Manutenção", StringComparison.OrdinalIgnoreCase)
            && !tid.Equals("tid_Contribuinte", StringComparison.OrdinalIgnoreCase)
            && !tid.Equals("tid_Ficha do Contribuinte", StringComparison.OrdinalIgnoreCase);
    }

    public static void LimparCabecalho(Dictionary<string, Dictionary<string, string>> dados)
    {
        if (dados.TryGetValue(AbaCadastro, out var cabecalho))
            foreach (var chave in cabecalho.Keys.Where(chave => !CampoDoCadastro(chave)).ToArray())
                cabecalho.Remove(chave);
    }

    public static IReadOnlyList<LinhaFicha> Linhas(IReadOnlyDictionary<string, Dictionary<string, string>>? dados)
    {
        var linhas = new List<LinhaFicha>();
        if (dados is null) return linhas;
        void L(string rotulo, string? valor, string? tom = null)
        {
            if (!string.IsNullOrWhiteSpace(valor) && !linhas.Any(l => l.Rotulo == rotulo)) linhas.Add(new(rotulo, "(BCI) " + valor.Trim(), tom));
        }

        // Campos do cadastro pelo tid: primeiro os do próprio imóvel (TrbContribuinteCadastro, o mesmo objeto da inscrição municipal), depois
        // qualquer um; sem código, id nem tipo (o nome, não o código do bairro).
        var cab = dados.TryGetValue(AbaCadastro, out var c)
            ? c.Select(p => (Tid: p.Key.StartsWith("GPI - ", StringComparison.Ordinal) ? p.Key[6..] : p.Key, p.Value)).ToList()
            : [];
        string? Tid(Regex padrao, bool soImovel = false)
        {
            foreach (var proprio in soImovel ? new[] { true } : [true, false])
                foreach (var (tid, valor) in cab)
                {
                    var campo = tid.Split('.').Last();
                    if (proprio != tid.StartsWith("TrbContribuinteCadastro.", StringComparison.OrdinalIgnoreCase)) continue;
                    if (Codigo().IsMatch(campo) || !padrao.IsMatch(campo) || string.IsNullOrWhiteSpace(valor)) continue;
                    return valor.Trim();
                }
            return null;
        }
        // 2026-12-02: no GPI real, nome, logradouro, bairro e situação não vêm como input[tid]: a leitura guarda também os campos pelo
        // rótulo da tela ("GPI - Rótulo - Nome"). Vale o tid; sem ele, o rótulo.
        static string SemAcento(string t) => new string(t.Normalize(System.Text.NormalizationForm.FormD)
            .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray()).ToUpperInvariant().Trim();
        string? Rotulo(params string[] nomes)
        {
            var alvos = nomes.Select(SemAcento).ToHashSet();
            foreach (var (tid, valor) in cab)
                if (tid.StartsWith("Rótulo - ", StringComparison.Ordinal) && alvos.Contains(SemAcento(tid[9..])) && !string.IsNullOrWhiteSpace(valor))
                    return valor.Trim();
            return null;
        }
        // Campos das abas numeradas ("9.26 - OCUPACAO") pelo nome.
        string? Campo(params string[] nomes) => dados.Values.SelectMany(a => a)
            .Where(p => nomes.Contains(p.Key.Split(" - ", 2).Last().Trim().ToUpper(Br)))
            .Select(p => p.Value).FirstOrDefault(v => v is { Length: > 0 } and not "Sem preenchimento" and not "Opção marcada sem descrição");

        L("Contribuinte", Tid(Contribuinte()) ?? Rotulo("Nome", "Contribuinte", "Nome do Contribuinte", "Proprietário", "Nome/Razão Social", "Razão Social"));
        var logradouro = Tid(Logradouro(), soImovel: true) ?? Rotulo("Logradouro", "Endereço", "Endereço do Imóvel");
        var numero = Tid(Numero(), soImovel: true) ?? Rotulo("Número", "Nº", "Numero");
        var complemento = Tid(Complemento(), soImovel: true) ?? Rotulo("Complemento");
        if (logradouro is not null)
            L("Endereço", string.Join(", ", new[] { logradouro.TrimStart('-', ' '), numero, complemento }.Where(x => !string.IsNullOrWhiteSpace(x))));
        L("Bairro", Tid(Bairro(), soImovel: true) ?? Rotulo("Bairro"));
        var situacao = Tid(Situacao(), soImovel: true) ?? Rotulo("Situação", "Situação do Cadastro", "Estado", "Estado do Cadastro");
        L("Situação", situacao, situacao is null || situacao.Equals("Ativo", StringComparison.OrdinalIgnoreCase) ? null : "alerta");
        var quadra = Tid(Quadra(), soImovel: true);
        var lote = Tid(Lote(), soImovel: true);
        if (quadra is not null && lote is not null) L("Quadra e lote", $"Quadra {quadra} · Lote {lote}");
        L("Loteamento", Tid(Loteamento()) ?? Rotulo("Loteamento"));
        L("Utilização", Campo("ULTILIZACAO DO IMOVEL", "UTILIZACAO DO IMOVEL"));
        L("Ocupação", Campo("OCUPACAO"));
        foreach (var medida in RelatorioHtml.MedidasBci(dados))
            if (!linhas.Any(l => l.Rotulo == medida.Rotulo)) linhas.Add(medida);
        return linhas;
    }

    /// <summary>A ficha da base com as linhas do BCI por cima: a de mesmo rótulo é trocada no lugar; as que a base não tem entram no fim.</summary>
    public static List<LinhaFicha> Sobrepor(IReadOnlyList<LinhaFicha> daBase, IReadOnlyList<LinhaFicha> doBci)
    {
        var r = daBase.ToList();
        foreach (var l in doBci)
        {
            var i = r.FindIndex(x => x.Rotulo == l.Rotulo);
            if (i >= 0) r[i] = l; else r.Add(l);
        }
        return r;
    }

    [GeneratedRegex(@"^(cod|codigo|id|tipo|cd)[A-Z_]|^(cod|codigo|id)$|Codigo|Cod$|^seq", RegexOptions.IgnoreCase)] private static partial Regex Codigo();
    [GeneratedRegex(@"^(nome|nomeContribuinte|nomeProprietario|razaoSocial|nomeRazaoSocial|contribuinte|proprietario)$", RegexOptions.IgnoreCase)] private static partial Regex Contribuinte();
    [GeneratedRegex(@"^(logradouro|nomeLogradouro|endereco|descricaoLogradouro)$", RegexOptions.IgnoreCase)] private static partial Regex Logradouro();
    [GeneratedRegex(@"^(numero|numeroImovel|numeroLogradouro|num|nro)$", RegexOptions.IgnoreCase)] private static partial Regex Numero();
    [GeneratedRegex(@"^complemento$", RegexOptions.IgnoreCase)] private static partial Regex Complemento();
    [GeneratedRegex(@"^(bairro|nomeBairro|descricaoBairro)$", RegexOptions.IgnoreCase)] private static partial Regex Bairro();
    [GeneratedRegex(@"^(estado|estadoCadastro|estadoDoCadastro|situacao|situacaoCadastro|status)$", RegexOptions.IgnoreCase)] private static partial Regex Situacao();
    [GeneratedRegex(@"^quadra$", RegexOptions.IgnoreCase)] private static partial Regex Quadra();
    [GeneratedRegex(@"^lote$", RegexOptions.IgnoreCase)] private static partial Regex Lote();
    [GeneratedRegex(@"^(loteamento|nomeLoteamento)$", RegexOptions.IgnoreCase)] private static partial Regex Loteamento();
}
