using System.Text.RegularExpressions;

namespace Pmvni.Acompanhamento;

/// <summary>Separa as anotações de situação que algumas abas gravam no assunto ou no campo de metragem.</summary>
public sealed partial record ExibicaoAlvara(string Assunto, string Area, string Situacao, string Observacao)
{
    [GeneratedRegex(@"(?:^|[\s;:–—-]+)(?<situacao>alvar[áa] n[ãa]o concedido|anulad[oa]|indeferid[oa]|cancelad[oa])[.!]?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SituacaoNoFim();

    [GeneratedRegex(@"^(?<situacao>cancelad[oa]|indeferid[oa]|anulad[oa])\s*[-–—:]\s*(?<area>\d.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SituacaoComArea();

    [GeneratedRegex(@"^(?<numero>[\d.,]+)\s*m[²2]$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MetragemSimples();

    public static ExibicaoAlvara De(Alvara alvara)
    {
        var assunto = alvara.Tipo;
        var area = alvara.Area;
        var situacao = "";
        var obs = alvara.Obs;
        var fim = SituacaoNoFim().Match(assunto);
        if (fim.Success)
        {
            situacao = fim.Groups["situacao"].Value;
            assunto = assunto[..fim.Index].TrimEnd();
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
            if (area.StartsWith("INDE", StringComparison.OrdinalIgnoreCase) || SituacaoNoFim().IsMatch(area))
                situacao = Juntar(situacao, area);
            else
                obs = Juntar(area, obs);
            area = "";
        }
        var metros = MetragemSimples().Match(area);
        if (metros.Success) area = metros.Groups["numero"].Value;
        return new(assunto, area, situacao, obs);
    }

    private static string Juntar(string antes, string depois) =>
        antes.Length == 0 ? depois : depois.Length == 0 || antes.Equals(depois, StringComparison.OrdinalIgnoreCase) ? antes : antes + " · " + depois;
}
