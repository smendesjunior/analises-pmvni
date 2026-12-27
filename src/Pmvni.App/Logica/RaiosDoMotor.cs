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
}
