using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class QualidadeRecorteTestes
{
    [Theory]
    [InlineData(QualidadeRecorte.Compacta, 200, 1000, 500)]
    [InlineData(QualidadeRecorte.Impressao, 440, 2200, 1100)]
    [InlineData(QualidadeRecorte.Detalhes, 720, 3600, 1800)]
    public void resolucao_independe_do_zoom_e_do_sentido_do_arrasto(QualidadeRecorte qualidade, double dpi, int w, int h)
    {
        var r = RecortePdf.ParaRelatorio(300, 150, 100, 50, 400, 200, 960, 480, qualidade);
        Assert.Equal(new RecortePdf(240, 120, 480, 240, (uint)w, (uint)h) { Dpi = dpi }, r);
        Assert.Equal(r, RecortePdf.ParaRelatorio(200, 100, 600, 300, 800, 400, 960, 480, qualidade));
    }

    [Theory]
    [InlineData(QualidadeRecorte.Compacta, 3400, 8_000_000)]
    [InlineData(QualidadeRecorte.Impressao, 4800, 12_000_000)]
    [InlineData(QualidadeRecorte.Detalhes, 6000, 20_000_000)]
    public void prancha_grande_limita_pixels_sem_recortar_ou_esticar(QualidadeRecorte qualidade, int lado, int maximo)
    {
        foreach (var altura in new[] { 20000d, 1000d, 15000d })
        {
            var r = RecortePdf.ParaRelatorio(-1, -1, 500, 400, 200, 100, 20000, altura, qualidade);
            Assert.Equal(20000, r.Largura);
            Assert.Equal(altura, r.Altura);
            Assert.InRange(r.PixelsLargura, 1u, (uint)lado);
            Assert.InRange(r.PixelsLargura * r.PixelsAltura, 1u, (uint)maximo);
            Assert.InRange(Math.Abs(r.PixelsAltura - r.PixelsLargura * altura / 20000), 0, 1);
        }
    }

    [Fact]
    public void detalhe_muito_pequeno_limita_o_dpi_e_recusa_dimensao_nula()
    {
        var r = RecortePdf.ParaRelatorio(0, 0, 5, 5, 500, 500, 960, 960, QualidadeRecorte.Detalhes);
        Assert.Equal(2400, r.Dpi);
        Assert.Equal(240u, r.PixelsLargura);
        Assert.Throws<ArgumentException>(() => RecortePdf.ParaRelatorio(0, 0, 0, 5, 500, 500, 960, 960, QualidadeRecorte.Impressao));
    }

    [Theory]
    [InlineData(QualidadeRecorte.Compacta, 3999, 8_000_000)]
    [InlineData(QualidadeRecorte.Impressao, 3955, 12_000_000)]
    [InlineData(QualidadeRecorte.Detalhes, 3983, 20_000_000)]
    public void teto_de_pixels_vale_tambem_apos_arredondar_os_dois_eixos(QualidadeRecorte qualidade, int altura, int maximo)
    {
        var r = RecortePdf.ParaRelatorio(0, 0, 100, 100, 100, 100, 4000, altura, qualidade);
        Assert.Equal(4000, r.Largura);
        Assert.Equal(altura, r.Altura);
        Assert.InRange(r.PixelsLargura * r.PixelsAltura, 1u, (uint)maximo);
        Assert.Equal((uint)Math.Round(4000 * r.Dpi / 96), r.PixelsLargura);
        Assert.Equal((uint)Math.Round(altura * r.Dpi / 96), r.PixelsAltura);
    }
}
