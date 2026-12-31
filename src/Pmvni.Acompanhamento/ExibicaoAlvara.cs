using System.Globalization;
using System.Text.RegularExpressions;

namespace Pmvni.Acompanhamento;

/// <summary>Separa as anotações de situação que algumas abas gravam no assunto ou no campo de metragem.</summary>
public sealed partial record ExibicaoAlvara(string Assunto, string Area, string Situacao, string Observacao, string Endereco = "")
{
    [GeneratedRegex(@"(?:^|[\s;:–—-]+)(?<situacao>(?:alvar[áa] n[ãa]o concedido|anulad[oa]|indeferid[oa]|cancelad[oa])(?:\s+em\s+(?:\d{1,2}[/.-]\d{1,2}[/.-])?\d{4})?)[.!]?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SituacaoNoFim();

    // A palavra final pode descrever um ato anterior, uma hipótese ou uma negação. Conservar o texto
    // completo nesses casos. "Alvará não concedido" já é uma expressão inteira em SituacaoNoFim.
    [GeneratedRegex(@"\b(?:nao|nunca|jamais|sem|exceto|se|caso|anterior(?:es)?|anteriormente|antig[oa]s?|historico|original|revogacao|revisao|recurso|reconsideracao|substituicao|revalidacao|cancelamento|indeferimento|possivel|seria|teria)\b", RegexOptions.CultureInvariant)]
    private static partial Regex ContextoAmbiguo();

    static bool SituacaoAtual(string texto, Match fim) =>
        fim.Success && !ContextoAmbiguo().IsMatch(Planilha.Normal(texto[..fim.Index]));

    [GeneratedRegex(@"^(?<situacao>cancelad[oa]|indeferid[oa]|anulad[oa])\s*[-–—:]\s*(?<area>\d.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SituacaoComArea();

    const string Medida = @"(?:\d{1,3}(?:\.\d{3})+(?:,\d+)?|\d+(?:[,.]\d+)?)";
    const string Unidade = @"[^\S\r\n]*m[^\S\r\n]*[²2](?![\p{L}\d])";
    const RegexOptions OpcoesArea = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static readonly CultureInfo CulturaArea = CultureInfo.GetCultureInfo("pt-BR");

    [GeneratedRegex(@"(?<![\w.,])(?<medida>" + Medida + ")" + Unidade, OpcoesArea)]
    private static partial Regex MedidaComUnidade();

    [GeneratedRegex(@"^\s*" + Medida + @"(?:\s*(?:[+;/]|\be\b|,\s+)\s*" + Medida + @")*\s*$", OpcoesArea)]
    private static partial Regex ListaDeMedidas();

    [GeneratedRegex(Medida)]
    private static partial Regex NumeroDeArea();

    static string FormatarMedida(string texto)
    {
        // Na notação brasileira, o ponto antes de um grupo de três dígitos separa milhares.
        // Algumas células de texto usam ponto decimal sem agrupamento (ex.: 80.5).
        int ponto = texto.IndexOf('.');
        var cultura = ponto >= 0 && !texto.Contains(',') && texto.Length - ponto - 1 != 3 && texto.LastIndexOf('.') == ponto
            ? CultureInfo.InvariantCulture : CulturaArea;
        return decimal.TryParse(texto, NumberStyles.Number, cultura, out var area) ? area.ToString("N2", CulturaArea) : texto;
    }

    [GeneratedRegex(@"\s+(?:na|no|em)\s+(?<endereco>(?:rua|avenida|av\.?|estrada|rodovia|travessa|alameda|praça)\s+\S[\s\S]*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EnderecoNoAssunto();

    [GeneratedRegex(@"\s*\(\s*(?<endereco>(?:rua|r\.|avenida|av\.?|estrada|rodovia|travessa|alameda|praça)\s+[^()]+)\s*\)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EnderecoEntreParenteses();

    public static ExibicaoAlvara De(Alvara alvara)
    {
        var assunto = alvara.Tipo;
        var area = alvara.Area;
        var situacao = "";
        var obs = alvara.Obs;
        var fim = SituacaoNoFim().Match(assunto);
        var preservarAssunto = fim.Success && !SituacaoAtual(assunto, fim);
        if (fim.Success && !preservarAssunto)
        {
            situacao = fim.Groups["situacao"].Value;
            assunto = assunto[..fim.Index].TrimEnd();
        }
        // O cancelamento também pode vir depois da metragem ou sozinho na coluna de observações.
        var fimArea = SituacaoNoFim().Match(area);
        if (SituacaoAtual(area, fimArea) && (fimArea.Index == 0 || area[..fimArea.Index].Any(char.IsDigit)))
        {
            situacao = Juntar(situacao, fimArea.Groups["situacao"].Value);
            area = area[..fimArea.Index].TrimEnd();
        }
        var fimObs = SituacaoNoFim().Match(obs);
        if (fimObs.Success && fimObs.Index == 0)
        {
            situacao = Juntar(situacao, fimObs.Groups["situacao"].Value);
            obs = "";
        }
        var mista = SituacaoComArea().Match(area);
        if (mista.Success)
        {
            situacao = Juntar(situacao, mista.Groups["situacao"].Value);
            area = mista.Groups["area"].Value;
        }
        else if (area.Length > 0 && (!area.Any(char.IsDigit) || area.StartsWith("APENSADO", StringComparison.OrdinalIgnoreCase)))
        {
            // O campo também contém anotações livres. Preservar qualquer texto, inclusive grafias antigas da planilha.
            if (SituacaoAtual(area, SituacaoNoFim().Match(area)))
                situacao = Juntar(situacao, area);
            else
                obs = Juntar(area, obs);
            area = "";
        }
        var semUnidades = MedidaComUnidade().Replace(area, m => m.Groups["medida"].Value);
        area = ListaDeMedidas().IsMatch(semUnidades)
            ? NumeroDeArea().Replace(semUnidades, m => FormatarMedida(m.Value))
            : MedidaComUnidade().Replace(area, m => FormatarMedida(m.Groups["medida"].Value));
        var endereco = alvara.Endereco.Trim();
        if (!endereco.Any(char.IsLetterOrDigit)) endereco = "";
        var local = EnderecoNoAssunto().Match(assunto);
        if (!local.Success) local = EnderecoEntreParenteses().Match(assunto);
        if (local.Success && !preservarAssunto)
        {
            var trecho = local.Groups["endereco"].Value.Trim();
            if (endereco.Length == 0 || endereco.Equals(trecho, StringComparison.OrdinalIgnoreCase))
            {
                endereco = endereco.Length == 0 ? trecho : endereco;
                assunto = assunto[..local.Index].TrimEnd();
            }
        }
        return new(assunto, area, situacao, obs, endereco);
    }

    private static string Juntar(string antes, string depois) =>
        antes.Length == 0 ? depois : depois.Length == 0 || antes.Equals(depois, StringComparison.OrdinalIgnoreCase) ? antes : antes + " · " + depois;
}
