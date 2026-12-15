using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class FotoAvisoWhatsAppTestes : IDisposable
{
    const string Prefixo = "data:image/png;base64,";
    const string Png = "iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAYAAACqaXHeAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAACKSURBVHhe7dAhAQBADIDA9Tcr9N32ngogziCZfXtmw2DTAAabBjDYNIDBpgEMNg1gsGkAg00DGGwawGDTAAabBjDYNIDBpgEMNg1gsGkAg00DGGwawGDTAAabBjDYNIDBpgEMNg1gsGkAg00DGGwawGDTAAabBjDYNIDBpgEMNg1gsGkAg00DGGw+8CKSpGT3AicAAAAASUVORK5CYII=";
    readonly string pasta = Path.Combine(Path.GetTempPath(), "pmvni-foto-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void usa_imagem_local_efemera_e_so_remove_o_aviso_correto()
    {
        var fotos = new FotoAvisoWhatsApp(pasta);
        var primeira = Assert.IsType<Uri>(fotos.Preparar(Prefixo + Png));
        Assert.True(primeira.IsFile);
        Assert.Equal(Convert.FromBase64String(Png), File.ReadAllBytes(primeira.LocalPath));
        fotos.Substituir(1, primeira);
        var segunda = Assert.IsType<Uri>(fotos.Preparar(Prefixo + Png));
        Assert.NotEqual(primeira, segunda);
        fotos.Substituir(2, segunda);
        fotos.Remover(1);
        Assert.False(File.Exists(primeira.LocalPath));
        Assert.True(File.Exists(segunda.LocalPath));
        fotos.Remover(2);
        Assert.False(File.Exists(segunda.LocalPath));
    }

    [Fact]
    public void rejeita_urls_lixo_tamanho_excessivo_e_dimensoes_incorretas()
    {
        var fotos = new FotoAvisoWhatsApp(pasta);
        var diferente = Convert.FromBase64String(Png);
        diferente[19] = 128;
        foreach (var dado in new[] { null, "", "file:///a.png", "https://example.invalid/avatar",
            Prefixo + "?", Prefixo + Png[..80], Prefixo + new string('a', 66000),
            Prefixo + Convert.ToBase64String(diferente) })
            Assert.Null(fotos.Preparar(dado));
        Assert.False(Directory.Exists(pasta));
    }

    [Fact]
    public void pasta_indisponivel_nao_interrompe_a_previa_e_limpeza_preserva_arquivos_alheios()
    {
        Directory.CreateDirectory(pasta);
        var outro = Path.Combine(pasta, "nao-remover.png");
        File.WriteAllText(outro, "teste");
        Assert.Null(new FotoAvisoWhatsApp(outro).Preparar(Prefixo + Png));
        var foto = new FotoAvisoWhatsApp(pasta).Preparar(Prefixo + Png)!;
        File.SetLastWriteTimeUtc(foto.LocalPath, DateTime.UtcNow.AddDays(-1));
        File.SetLastWriteTimeUtc(outro, DateTime.UtcNow.AddDays(-1));
        new FotoAvisoWhatsApp(pasta).LimparAntigas();
        Assert.False(File.Exists(foto.LocalPath));
        Assert.True(File.Exists(outro));
    }

    public void Dispose()
    {
        if (Directory.Exists(pasta)) Directory.Delete(pasta, true);
    }
}
