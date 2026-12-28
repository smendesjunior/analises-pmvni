namespace Pmvni.App;

/// <summary>Arcos concêntricos em DIP. O recuo começa na face interna da borda.
/// Se a distância já inclui a borda, informar zero na espessura.</summary>
internal static partial class GeometriaDoMotor
{
    internal static double RaioExterno(double raioInterno, double recuo, double borda) =>
        raioInterno + recuo + borda;

    internal static double RaioInterno(double raioExterno, double recuo, double borda) =>
        Math.Max(0, raioExterno - recuo - borda);

    internal static double Recuo(double raioExterno, double raioInterno, double borda) =>
        Math.Max(0, raioExterno - raioInterno - borda);

    // Pontos do quadrante unitário. Com 32 segmentos, a flecha de um arco de
    // raio 16 DIP permanece abaixo de 0,01 pixel mesmo na escala de 200%.
    const int Segmentos = 32;
    static readonly (double X, double Y)[] quadrante = Enumerable.Range(0, Segmentos + 1)
        .Select(i => (Math.Cos(i * Math.PI / (2 * Segmentos)), Math.Sin(i * Math.PI / (2 * Segmentos)))).ToArray();
    internal static ReadOnlySpan<(double X, double Y)> ArcoDoBotao => quadrante;
}

/// <summary>O recorte da janela e o filete que o cobre usam o mesmo arco em pixels físicos.</summary>
internal static class ContornoDaJanela
{
    // O centro do primeiro pixel inteiro fica pelo menos meio pixel dentro do arco.
    internal static int RecuoDaLinha(int linha, int raio) =>
        (int)Math.Ceiling(raio - .5 - Math.Sqrt(linha * (2d * raio - 1 - linha)));

    // A região do Windows é binária. Exatamente onde ela troca de lado, o filete
    // deve ser opaco até sobre o vermelho do botão Fechar. A cobertura cai de
    // forma contínua para o interior da janela e para a sombra, em um pixel de cada lado.
    internal static double Cobertura(double distancia) =>
        Math.Max(0, 1 - Math.Abs(distancia + .5));
}
