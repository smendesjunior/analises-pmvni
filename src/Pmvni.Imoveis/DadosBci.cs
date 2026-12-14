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
        L("Contribuinte", Tid(Contribuinte(), soImovel: true) ?? Rotulo("Nome", "Contribuinte", "Nome do Contribuinte", "Proprietário", "Nome/Razão Social", "Razão Social") ?? Tid(Contribuinte()));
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
        L("Utilização", RelatorioHtml.CampoBci(dados, "ULTILIZACAO DO IMOVEL", "UTILIZACAO DO IMOVEL"));
        L("Ocupação", RelatorioHtml.CampoBci(dados, "OCUPACAO"));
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

    /// <summary>O texto que o leitor da ficha grava numa aba que não respondeu (MainWindow.Bci.cs, LerAbasAsync).</summary>
    public const string AbaSemCampos = "Aba sem campos legíveis";

    /// <summary>2026-12-07 (usuário): o relatório cadastral só sai com o BCI lido por inteiro. Null quando a ficha está completa; senão, o
    /// motivo em uma frase: ficha não lida, sem as abas numeradas, ou uma aba que ficou sem campos (o GPI não respondeu a tempo).</summary>
    public static string? MotivoIncompleto(IReadOnlyDictionary<string, Dictionary<string, string>>? dados)
    {
        if (dados is null || dados.Count == 0) return "A Ficha do Contribuinte do GPI não foi lida.";
        var abas = dados.Where(a => a.Key != AbaCadastro).ToList();
        if (abas.Count == 0) return "A Ficha do Contribuinte veio só com o cabeçalho, sem as abas numeradas do BCI.";
        // O leitor do GPI identifica a aba pelo número e cada campo por "aba.campo - rótulo".
        // Um painel da aba anterior ou só uma mensagem de estado não prova que a aba foi lida.
        static bool TemCamposDaAba(string aba, Dictionary<string, string>? campos)
        {
            var numero = Regex.Match(aba, @"^\s*([0-9]+)\s*-\s*\S");
            if (!numero.Success || campos is null || campos.Count == 0) return false;
            return campos.Keys.All(k => k.StartsWith(numero.Groups[1].Value + ".", StringComparison.Ordinal)
                && Regex.IsMatch(k, @"^[0-9]+\.[0-9]+\s*-\s*\S"));
        }
        var semCampos = abas.Where(a => !TemCamposDaAba(a.Key, a.Value) ||
            a.Value.Any(c => c.Value == AbaSemCampos) || a.Value.Values.All(string.IsNullOrWhiteSpace)).Select(a => a.Key.Trim()).ToList();
        if (semCampos.Count > 0)
            return $"O GPI não respondeu {(semCampos.Count == 1 ? "a aba" : "as abas")} {string.Join(", ", semCampos)} da Ficha do Contribuinte.";
        return null;
    }

    static IEnumerable<string> InscricoesDaFicha(IReadOnlyDictionary<string, Dictionary<string, string>>? dados) =>
        dados is not null && dados.TryGetValue(AbaCadastro, out var cab) && cab is not null
            ? cab.Where(p => p.Key.Equals("GPI - TrbContribuinteCadastro.inscricaoMunicipal", StringComparison.OrdinalIgnoreCase)
                || p.Key.Equals("TrbContribuinteCadastro.inscricaoMunicipal", StringComparison.OrdinalIgnoreCase)).Select(p => p.Value)
            : [];

    static bool ConfereComTodas(IEnumerable<string> inscricoes, string inscricao)
    {
        if (ChaveDoGpi(inscricao) is not { Length: Inscricoes.Digitos } esperada) return false;
        var achou = false;
        foreach (var numero in inscricoes)
        {
            if (ChaveDoGpi(numero) != esperada) return false;
            achou = true;
        }
        return achou;
    }

    static string? ChaveDoGpi(string? valor) =>
        valor is not null && valor.All(c => char.IsAsciiDigit(c) || c is '.' or '-' || char.IsWhiteSpace(c))
            ? string.Concat(valor.Where(char.IsAsciiDigit)) : null;

    /// <summary>A inscrição anterior e os números escritos no memorial não identificam o boletim.</summary>
    public static bool BoletimConfere(string primeiraPagina, string inscricao) =>
        PaginaDoBoletimConfere(primeiraPagina, inscricao, exigirInscricao: true);

    /// <summary>Uma continuação pode omitir a inscrição. Se o GPI repetir o campo, ele deve continuar identificando o mesmo imóvel.</summary>
    public static bool PaginaDoBoletimConfere(string pagina, string inscricao, bool exigirInscricao)
    {
        var memorial = Regex.Match(pagina, @"\bMEMORIAL\b", RegexOptions.IgnoreCase);
        var cabecalho = (memorial.Success ? pagina[..memorial.Index] : pagina).Normalize();
        var campos = InscricaoNoBoletim().Matches(cabecalho);
        if (!exigirInscricao && campos.Count == 0) return true;
        return ConfereComTodas(campos.Select(c => c.Groups[1].Value), inscricao);
    }

    /// <summary>A leitura pode ter parado após uma ou mais abas. Uma falha do GPI nunca é sucesso parcial nem entra no cache.
    /// Na consulta remota, confira os 14 algarismos sem as correções territoriais permitidas nos desenhos antigos.</summary>
    public static string? FalhaDaLeitura(IReadOnlyDictionary<string, Dictionary<string, string>>? dados, string inscricao, string? aviso)
    {
        if (!string.IsNullOrWhiteSpace(aviso)) return aviso;
        if (MotivoIncompleto(dados) is { } motivo) return motivo;
        return ConfereComTodas(InscricoesDaFicha(dados), inscricao)
            ? null : "A inscrição do imóvel não foi confirmada no cabeçalho da Ficha do Contribuinte.";
    }

    /// <summary>O boletim complementa apenas esta emissão. A mesma ficha pode estar em uso pelo visor ou sendo gravada no cache.</summary>
    public static Dictionary<string, Dictionary<string, string>> CopiarParaRelatorio(
        IReadOnlyDictionary<string, Dictionary<string, string>> ficha) =>
        ficha.ToDictionary(a => a.Key, a => new Dictionary<string, string>(a.Value, a.Value.Comparer));

    /// <summary>Complete apenas as lacunas da cópia desta emissão com o boletim já conferido.
    /// O endereço de correspondência do proprietário não é o endereço do imóvel.</summary>
    public static void CompletarComBoletim(Dictionary<string, Dictionary<string, string>> dados, IReadOnlyDictionary<string, string> secoes)
    {
        if (!dados.TryGetValue(AbaCadastro, out var cadastro)) return;
        var presentes = Linhas(dados).Select(l => l.Rotulo).ToHashSet();
        foreach (var (titulo, texto) in secoes)
        {
            var proprietario = Regex.IsMatch(titulo, @"^INFORMA[CÇ][OÕ]ES SOBRE O PROPRIET[AÁ]RIO$", RegexOptions.IgnoreCase);
            if (!proprietario && !Regex.IsMatch(titulo, @"^INFORMA[CÇ][OÕ]ES DA INSCRI[CÇ][AÃ]O$", RegexOptions.IgnoreCase)) continue;

            void Completar(string rotulo, string campo, string padrao)
            {
                if (presentes.Contains(rotulo)) return;
                var valor = Regex.Match(texto, padrao, RegexOptions.IgnoreCase | RegexOptions.Multiline).Groups[1].Value.Trim();
                var chave = "GPI - Rótulo - " + campo;
                if (valor.Length is > 0 and <= 160 && valor != "-" && !valor.Contains(':') &&
                    string.IsNullOrWhiteSpace(cadastro.GetValueOrDefault(chave)))
                    cadastro[chave] = valor;
            }
            if (proprietario)
            {
                Completar("Contribuinte", "Nome", @"^Contribuinte[ ]*:[ ]*(.+?)(?=[ ]+(?:CPF|CNPJ)\b|$)");
                continue;
            }
            Completar("Endereço", "Logradouro", @"^Endere[cç]o[ ]*:[ ]*(.+?)(?=[ ]+Inscri[cç][aã]o Anterior[ ]*:|$)");
            Completar("Número", "Número", @"^N[uú]mero[ ]*:[ ]*(.+?)(?=[ ]+Complemento[ ]*:|$)");
            Completar("Complemento", "Complemento", @"^N[uú]mero[ ]*:.*?\bComplemento[ ]*:[ ]*(.+)$");
            Completar("Bairro", "Bairro", @"^Bairro[ ]*:[ ]*(.+?)(?=[ ]+Cidade[ ]*:|$)");
            Completar("Situação", "Situação", @"\bEstado Do Cadastro[ ]*:[ ]*(.+?)(?=[ ]+(?:Data|Tipo) Do Cadastro[ ]*:|$)");
        }
    }

    /// <summary>2026-12-07 (usuário): o cadastro do imóvel consolidado para o relatório — o BCI (mais novo) prevalece em cada dado e o QGIS
    /// só preenche o que o BCI não tem. Cada valor leva a origem na frente ("(BCI) " ou "(QGis) ", como as linhas da ficha do Visualizador);
    /// null quando nenhuma das duas fontes tem o dado.</summary>
    public static CadastroConsolidado Consolidar(RegistroCadastro r, IReadOnlyDictionary<string, Dictionary<string, string>>? bci)
    {
        // Uma ficha antiga pode não ter cabeçalho. Se o GPI informou a inscrição do imóvel,
        // conferir antes de usar qualquer campo da ficha na capa, no mapa ou nas tabelas.
        var inscricoes = InscricoesDaFicha(bci).ToArray();
        if (inscricoes.Length > 0 && !ConfereComTodas(inscricoes, r.InscricaoMunicipal))
            throw new BciIncompletoException("A inscrição da Ficha do Contribuinte não confere com a do imóvel consultado. Reabra o imóvel para reler a ficha.");
        var doBci = Linhas(bci).ToDictionary(l => l.Rotulo, l => l.Valor, StringComparer.Ordinal);
        string? Qgis(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : "(QGis) " + valor.Trim();
        string? Dado(string rotulo, string? qgis) => doBci.TryGetValue(rotulo, out var v) ? v : Qgis(qgis);
        var areaUnidadeQgis = AnaliseImovel.Numero(r.Campo("area_unidade_m2")) is { } au ? au.ToString("N2", Br) + " m²" : r.Campo("area_da_unidade");
        return new CadastroConsolidado
        {
            Inscricao = inscricoes.Length > 0 ? "(BCI) " + r.InscricaoMunicipal : Qgis(r.InscricaoMunicipal) ?? "",
            Contribuinte = Dado("Contribuinte", r.Contribuinte),
            Endereco = Dado("Endereço", r.Endereco),
            Bairro = Dado("Bairro", r.Bairro),
            Situacao = Dado("Situação", r.Situacao),
            Utilizacao = Dado("Utilização", r.Campo("ultilizacao_do_imovel")),
            Ocupacao = Dado("Ocupação", r.Campo("ocupacao")),
            QuadraLote = doBci.GetValueOrDefault("Quadra e lote"),
            Loteamento = Dado("Loteamento", r.Campo("loteamento")),
            AreaTerreno = doBci.GetValueOrDefault("Área do terreno"),
            AreaUnidade = Dado("Área da unidade", areaUnidadeQgis),
            AreaConstruida = doBci.GetValueOrDefault("Área construída"),
            Testada = doBci.GetValueOrDefault("Testada"),
        };
    }

    /// <summary>O valor sem a marca de origem ("(BCI) X" → "X").</summary>
    public static string Texto(string? valor) => valor is null ? "" : valor.StartsWith("(BCI) ", StringComparison.Ordinal) ? valor[6..]
        : valor.StartsWith("(QGis) ", StringComparison.OrdinalIgnoreCase) ? valor[7..] : valor;

    public static bool DoBci(string? valor) => valor is not null && valor.StartsWith("(BCI) ", StringComparison.Ordinal);

    // No texto do PDF do GPI o título pode vir colado a "Inscrição", sem espaço ou quebra entre as duas palavras.
    // Vírgulas, barras e algarismos adicionais não são parte de uma inscrição válida. Não normalizar como chave de mapa.
    [GeneratedRegex(@"Inscri[cç][aã]o(?:\s*(?:Municipal|Imobili[aá]ria))?\s*:\s*([0-9]+(?:[ \t\u00a0]*[.,/-][ \t\u00a0]*[0-9]+|[ \t\u00a0]+[0-9]+)*\S*)", RegexOptions.IgnoreCase)]
    private static partial Regex InscricaoNoBoletim();
    [GeneratedRegex(@"^(cod|codigo|id|tipo|cd)[A-Z_]|^(cod|codigo|id)$|Codigo|Cod$|^seq", RegexOptions.IgnoreCase)] private static partial Regex Codigo();
    [GeneratedRegex(@"^(nome|nomeContribuinte|nomeProprietario|razaoSocial|nomeRazaoSocial|contribuinte|proprietario)$", RegexOptions.IgnoreCase)] private static partial Regex Contribuinte();
    [GeneratedRegex(@"^(logradouro|nomeLogradouro|endereco|descricaoLogradouro)$", RegexOptions.IgnoreCase)] private static partial Regex Logradouro();
    [GeneratedRegex(@"^(numero|numeroImovel|numeroLogradouro|num|nro)$", RegexOptions.IgnoreCase)] private static partial Regex Numero();
    [GeneratedRegex(@"^complemento(?:Logradouro)?$", RegexOptions.IgnoreCase)] private static partial Regex Complemento();
    [GeneratedRegex(@"^(bairro|nomeBairro|descricaoBairro)$", RegexOptions.IgnoreCase)] private static partial Regex Bairro();
    [GeneratedRegex(@"^(estado|estadoCadastro|estadoDoCadastro|situacao|situacaoCadastro|status)$", RegexOptions.IgnoreCase)] private static partial Regex Situacao();
    [GeneratedRegex(@"^quadra$", RegexOptions.IgnoreCase)] private static partial Regex Quadra();
    [GeneratedRegex(@"^lote$", RegexOptions.IgnoreCase)] private static partial Regex Lote();
    [GeneratedRegex(@"^(loteamento|nomeLoteamento)$", RegexOptions.IgnoreCase)] private static partial Regex Loteamento();
}

/// <summary>O cadastro do imóvel com o BCI por cima do QGIS (<see cref="DadosBci.Consolidar"/>). Cada valor traz a origem na frente.</summary>
public sealed class CadastroConsolidado
{
    public string Inscricao { get; init; } = "";
    public string? Contribuinte { get; init; }
    public string? Endereco { get; init; }
    public string? Bairro { get; init; }
    public string? Situacao { get; init; }
    public string? Utilizacao { get; init; }
    public string? Ocupacao { get; init; }
    public string? QuadraLote { get; init; }
    public string? Loteamento { get; init; }
    public string? AreaTerreno { get; init; }
    public string? AreaUnidade { get; init; }
    public string? AreaConstruida { get; init; }
    public string? Testada { get; init; }

    /// <summary>"Endereço, Bairro" sem as marcas de origem (para o mapa e os títulos).</summary>
    public string EnderecoCompleto => string.Join(", ", new[] { DadosBci.Texto(Endereco), DadosBci.Texto(Bairro) }.Where(x => x.Length > 0));
}

/// <summary>2026-12-07 (usuário): o relatório cadastral não sai com o BCI pela metade (ficha incompleta ou boletim sem leitura); a tela diz
/// por quê e oferece tentar de novo.</summary>
public sealed class BciIncompletoException(string motivo) : InvalidOperationException(motivo);
