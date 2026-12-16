using System.Xml.Linq;
using Pmvni.Composicao.Figuras;
using Xunit;

namespace Pmvni.Composicao.Testes;

public sealed class FiguraWebpTestes
{
    // WebP sem perda de um pixel transparente.
    const string Original = "UklGRhoAAABXRUJQVlA4TA0AAAAvAAAAEAcQERGIiP4HAA==";

    [Theory]
    [InlineData("89504E470D0A1A0A", "image/png")]
    [InlineData("FFD8FF", "image/jpeg")]
    [InlineData("474946383961", "image/gif")]
    [InlineData("524946461A00000057454250", "image/webp")]
    [InlineData("00000000", null)]
    public void identifica_o_tipo_pela_assinatura(string assinatura, string? mime) =>
        Assert.Equal(mime, CaminhoImagem.MimePelaAssinatura(Convert.FromHexString(assinatura)));

    [Fact]
    public void mapa_e_figura_sem_marcacoes_usam_o_tipo_real_dos_bytes()
    {
        var pasta = Directory.CreateTempSubdirectory("pmvni-webp-");
        try
        {
            var bytes = Convert.FromBase64String(Original);
            File.WriteAllBytes(Path.Combine(pasta.FullName, "exemplo_mapa.png"), bytes);
            File.WriteAllBytes(Path.Combine(pasta.FullName, "exemplo_figura.png"), bytes);
            var resultado = RelatorioRenderer.Renderizar(ModeloOficial.LerArquivo("dados_modelo.json"),
                Path.Combine(pasta.FullName, "dados.json"), new(false, true, ImagensSoNaPasta: true), ModeloOficial.Carregar());
            Assert.True(resultado.Ok, string.Join(", ", resultado.Erros));
            Assert.Equal(2, resultado.Html.Split("data:image/webp;base64," + Original).Length - 1);
        }
        finally { pasta.Delete(recursive: true); }
    }

    [Fact]
    public void texto_com_controles_nao_invalida_o_svg_e_preserva_unicode()
    {
        var marca = new MarcaDesenho(TiposMarcacao.Texto, null, null, null, "esquerda", .5, [.5, .5],
            "Nível\u000Bexterno & <cota>\uFFFF\U0001F4CF");
        var svg = XElement.Parse(SvgFigura.Compor(Convert.FromBase64String(Original), [marca]));
        Assert.Equal("Nível externo & <cota> \U0001F4CF", Assert.Single(svg.Elements(svg.Name.Namespace + "text")).Value);
    }

    [Theory]
    [InlineData("524946461600000057454250565038200A0000001000009D012A20035802")] // VP8
    [InlineData("5249464612000000574542505650384C050000002F1FC3951000")]         // VP8L, com alfa
    [InlineData("524946461600000057454250565038580A000000100000001F0300570200")] // VP8X
    public void le_dimensoes_por_cabecalho_sem_decodificar_a_imagem(string cabecalho)
    {
        var bytes = Convert.FromHexString(cabecalho);
        Assert.Equal((800, 600), TamanhoImagem.Ler(bytes));
        for (var tamanho = 0; tamanho < bytes.Length; tamanho++)
            Assert.Null(TamanhoImagem.Ler(bytes.AsSpan(0, tamanho)));
    }

    [Fact]
    public void preserva_o_webp_original_no_svg_com_marcacao()
    {
        var bytes = Convert.FromBase64String(Original);
        Assert.Equal((1, 1), TamanhoImagem.Ler(bytes));
        var svg = SvgFigura.Compor(bytes, [new MarcaDesenho(TiposMarcacao.Seta, 1, [.5, .5], null, "direita", .5, null, null)]);
        Assert.Contains("data:image/webp;base64," + Original, svg);
        Assert.Contains(">1</text>", svg);
    }

    [Theory]
    [InlineData("524946461600000057454250565038200A00000010000000000020035802")] // falta o código do quadro VP8
    [InlineData("5249464612000000574542505650384C05000000001FC3951000")]         // assinatura VP8L inválida
    [InlineData("524946461600000057454250565038580A00000010000000FFFFFF570200")] // largura fora do limite
    [InlineData("524946461600000057454250565038580A00000010000000FFFF00FFFF00")] // área excede 32 bits
    [InlineData("5249464616000000574542505650385803000000100000001F0300570200")] // cabeçalho maior que o bloco
    [InlineData("52494646160000005745425056503858FFFFFFFF100000001F0300570200")] // bloco maior que a imagem
    public void recusa_cabecalhos_invalidos(string cabecalho) =>
        Assert.Null(TamanhoImagem.Ler(Convert.FromHexString(cabecalho)));
}
