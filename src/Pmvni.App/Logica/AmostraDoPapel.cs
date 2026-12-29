namespace Pmvni.App;

/// <summary>Separa a tinta do papel branco na miniatura usada pelo acrílico.</summary>
internal static class AmostraDoPapel
{
    // BGRA pré-multiplicado. Subtrair a parcela branca dos canais e do alfa
    // preserva exatamente a cor sobre branco. Sobre o Mica, tanto o papel
    // vazio quanto a margem transparente deixam passar o mesmo fundo.
    internal static void RetirarBranco(Span<byte> pixels)
    {
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var branco = Math.Min(pixels[i], Math.Min(pixels[i + 1], pixels[i + 2]));
            pixels[i] -= branco;
            pixels[i + 1] -= branco;
            pixels[i + 2] -= branco;
            pixels[i + 3] -= branco;
        }
    }
}
