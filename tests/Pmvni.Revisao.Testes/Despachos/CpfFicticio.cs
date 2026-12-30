using System.Globalization;

namespace Pmvni.Revisao.Testes.DespachosTestes;

internal static class CpfFicticio
{
    // Somente zeros. Exercita a remoção do documento com a pontuação usada nas pranchas.
    public static string Formatado => 0L.ToString(@"000\.000\.000\-00", CultureInfo.InvariantCulture);
}
