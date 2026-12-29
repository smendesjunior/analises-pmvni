namespace Pmvni.App;

/// <summary>O Windows precisa de um arquivo local para a foto da notificação.
/// Só recebe a miniatura feita pelo canvas do WhatsApp, nunca uma URL ou um caminho da página.</summary>
internal sealed class FotoAvisoWhatsApp(string pasta)
{
    const string Prefixo = "data:image/png;base64,";
    (uint Id, Uri? Foto) atual;

    internal static byte[]? Decodificar(string? dados)
    {
        if (dados is null || dados.Length > 32768 || !dados.StartsWith(Prefixo, StringComparison.Ordinal)) return null;
        // PNG de 64 x 64, 8 bits por canal, RGB ou RGBA. A prévia de texto independe da imagem.
        byte[] png;
        try { png = Convert.FromBase64String(dados[Prefixo.Length..]); }
        catch (FormatException) { return null; }
        if (png is not [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82,
                       0, 0, 0, 64, 0, 0, 0, 64, 8, 2 or 6, 0, 0, 0, .., 0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130]
            || png.AsSpan(33).IndexOf("IDAT"u8) < 0) return null;
        return png;
    }

    internal Uri? Preparar(string? dados)
    {
        if (Decodificar(dados) is not { } png) return null;
        try
        {
            Directory.CreateDirectory(pasta);
            var caminho = Path.Combine(pasta, Guid.NewGuid().ToString("N") + ".png");
            File.WriteAllBytes(caminho, png);
            return new Uri(caminho);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // O Editor mantém uma única notificação de WhatsApp no Windows, substituída pela mais recente.
    internal void Substituir(uint id, Uri? foto)
    {
        Descartar(atual.Foto);
        atual = (id, foto);
    }

    internal void Remover(uint id)
    {
        if (atual.Id == id) Substituir(0, null);
    }

    internal static void Descartar(Uri? foto)
    {
        if (foto is null) return;
        try { File.Delete(foto.LocalPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // Recuperação após encerramento abrupto. Poupa fotos recentes de outra janela.
    internal void LimparAntigas()
    {
        if (!Directory.Exists(pasta)) return;
        try
        {
            var limite = DateTime.UtcNow.AddHours(-1);
            foreach (var arquivo in Directory.EnumerateFiles(pasta, "*.png"))
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(arquivo), "N", out _) &&
                    File.GetLastWriteTimeUtc(arquivo) < limite)
                    Descartar(new Uri(arquivo));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
