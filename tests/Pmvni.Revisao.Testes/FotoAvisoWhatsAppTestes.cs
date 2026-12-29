using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class FotoAvisoWhatsAppTestes : IDisposable
{
    const string Prefixo = "data:image/png;base64,";
    const string Png = "iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAYAAACqaXHeAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAACKSURBVHhe7dAhAQBADIDA9Tcr9N32ngogziCZfXtmw2DTAAabBjDYNIDBpgEMNg1gsGkAg00DGGwawGDTAAabBjDYNIDBpgEMNg1gsGkAg00DGGwawGDTAAabBjDYNIDBpgEMNg1gsGkAg00DGGwawGDTAAabBjDYNIDBpgEMNg1gsGkAg00DGGw+8CKSpGT3AicAAAAASUVORK5CYII=";
    readonly string pasta = Path.Combine(Path.GetTempPath(), "pmvni-foto-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void foto_tardia_nunca_traz_outra_previa_e_respeita_privacidade()
    {
        var json = $$$"""{"tipo":"pmvni-whatsapp-foto","id":"foto-1","nome":"outro","mensagem":"ignorar","foto":"{{{Prefixo + Png}}}"}""";
        var complemento = Assert.IsType<ChegadaWhatsApp>(ChegadaWhatsApp.DaPagina(json, true));
        Assert.True(complemento.ApenasFoto);
        Assert.Equal("foto-1", complemento.Id);
        Assert.Empty(complemento.Nome);
        Assert.Empty(complemento.Texto);
        Assert.Equal(Convert.FromBase64String(Png), FotoAvisoWhatsApp.Decodificar(complemento.Foto));
        Assert.Null(ChegadaWhatsApp.DaPagina(json, false));
        Assert.Null(ChegadaWhatsApp.DaPagina(json.Replace(Png, "QUJD"), true));
        Assert.Null(ChegadaWhatsApp.DaPagina(json.Replace(Prefixo + Png, "https://example.invalid/avatar"), true));
    }

    [Fact]
    public void foto_so_completa_a_conversa_mais_recente_e_uma_unica_vez()
    {
        var avisos = new AvisosWhatsApp();
        var primeira = new ChegadaWhatsApp("a", "Ana", "Oi", null);
        var segunda = new ChegadaWhatsApp("b", "Bia", "Oi", null);
        avisos.Receber(primeira, false, 0);
        avisos.Receber(segunda, true, 1);
        var consulta = Assert.IsType<string>(avisos.PedirFoto());
        Assert.NotEqual(segunda.Id, consulta);
        Assert.False(avisos.AceitarFoto(primeira.Id, 2));
        Assert.False(avisos.AceitarFoto(segunda.Id, 3));
        Assert.True(avisos.AceitarFoto(consulta, 4));
        Assert.False(avisos.AceitarFoto(consulta, 5));
        avisos.Receber(segunda with { Id = "dom" }, false, 6);
        Assert.False(avisos.AceitarFoto("dom", 7));
    }

    [Fact]
    public void aceita_foto_da_linha_pareada_e_descarta_foto_antiga_ou_apos_navegacao()
    {
        var avisos = new AvisosWhatsApp();
        var contato = new ChegadaWhatsApp("nativo", "Ana", "Oi", null);
        avisos.Receber(contato, true, 0);
        var consulta = Assert.IsType<string>(avisos.PedirFoto());
        avisos.Receber(contato with { Id = "linha" }, false, 10);
        Assert.True(avisos.AceitarFoto("linha", 20));
        Assert.False(avisos.AceitarFoto(consulta, 21));
        avisos.Receber(contato with { Id = "outra" }, false, 30);
        Assert.False(avisos.AceitarFoto("outra", 5030));
        avisos.Receber(contato, false, 5100);
        avisos.Reiniciar();
        Assert.False(avisos.AceitarFoto(contato.Id, 5101));
    }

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
