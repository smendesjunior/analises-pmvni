namespace Pmvni.App;

/// <summary>Distribui a largura oferecida ao cartão entre os anexos e os comandos.</summary>
internal readonly record struct DisposicaoAnexos(int Visiveis, double Passo)
{
    internal double Largura => Passo * Visiveis;

    internal static bool CabeRotulo(int total, double largura, double salvar) =>
        total * 180d + salvar <= largura;

    internal static bool PrecisaRolar(int total, double largura, double salvar) =>
        total > 1 && total * 174d > largura - salvar;

    internal static DisposicaoAnexos Calcular(int total, double largura, double escala, double salvar, double setas)
    {
        if (total == 0) return default;
        bool rolar = PrecisaRolar(total, largura, salvar);
        double espaco = Math.Max(0, largura - salvar - (rolar ? setas : 0));
        int visiveis = rolar ? Math.Clamp((int)(espaco / 170), 1, total - 1) : total;
        double limite = rolar ? 340 : total == 1 ? 296 : 224;
        // Cada célula é arredondada separadamente pelo WinUI. Preserve um
        // número inteiro de pixels por célula, mesmo nas escalas fracionárias.
        double pixels = Math.Min(limite, espaco / visiveis) * escala;
        return new(visiveis, Math.Max(1, Math.Floor(pixels + .0001) / escala));
    }
}
