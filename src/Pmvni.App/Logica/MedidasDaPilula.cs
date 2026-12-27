namespace Pmvni.App;

/// <summary>Um só raio para os dois eixos. As medidas já vêm do layout em DIP,
/// inclusive as frações produzidas pela escala do monitor.</summary>
internal static class MedidasDaPilula
{
    internal static double Raio(double largura, double altura, double? limite = null)
    {
        if (!(largura > 0 && altura > 0)) return 0;
        var raio = Math.Min(largura, altura) / 2;
        return limite is double r ? Math.Min(raio, r) : raio;
    }
}
