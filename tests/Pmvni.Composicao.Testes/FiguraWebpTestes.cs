using Pmvni.Composicao.Figuras;
using Xunit;

namespace Pmvni.Composicao.Testes;

public sealed class FiguraWebpTestes
{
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
        // WebP sem perda de um pixel transparente.
        const string original = "UklGRhoAAABXRUJQVlA4TA0AAAAvAAAAEAcQERGIiP4HAA==";
        var bytes = Convert.FromBase64String(original);
        Assert.Equal((1, 1), TamanhoImagem.Ler(bytes));
        var svg = SvgFigura.Compor(bytes, [new MarcaDesenho(TiposMarcacao.Seta, 1, [.5, .5], null, "direita", .5, null, null)]);
        Assert.Contains("data:image/webp;base64," + original, svg);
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
