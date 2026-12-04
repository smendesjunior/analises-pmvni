namespace Pmvni.Acompanhamento;

/// <summary>Contagens sobre as linhas da planilha de acompanhamento (o selo de pendentes do módulo no trilho).</summary>
public static class Contagens
{
    /// <summary>Quantos valores passam de <paramref name="limite"/> dias (mais de; o limite exato não conta, nem a linha sem dias).</summary>
    public static int ComMaisDeDias(IEnumerable<int?> dias, int limite) => dias.Count(d => d is { } n && n > limite);

    /// <summary>Quantas linhas estão há mais de <paramref name="limite"/> dias sem atualização em <paramref name="hoje"/>
    /// (<see cref="LinhaProcesso.Dias"/>).</summary>
    public static int ComMaisDeDias(IEnumerable<LinhaProcesso> linhas, DateTime hoje, int limite) =>
        ComMaisDeDias(linhas.Select(l => l.Dias(hoje)), limite);

    /// <summary>A soma de todas as abas lidas.</summary>
    public static int ComMaisDeDias(IEnumerable<PlanilhaLida> abas, DateTime hoje, int limite) =>
        abas.Sum(a => ComMaisDeDias(a.Linhas, hoje, limite));
}
