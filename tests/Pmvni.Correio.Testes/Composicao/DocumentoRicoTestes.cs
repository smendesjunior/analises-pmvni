using Pmvni.Correio.Composicao;

namespace Pmvni.Correio.Testes.Composicao;

public class DocumentoRicoTestes
{
    [Fact]
    public void RichEditConverteDuasLinhasDaMesmaTabelaSemFecharEntreElas()
    {
        var doc = new DocumentoRico();
        doc.Adicionar(new("Abertura\r\uFFF9\rA\aB\a\uFFFB\r\uFFF9\r"));
        doc.Adicionar(new("C\aD\a\uFFFB\r\rFim"));
        var resultado = doc.Concluir();
        Assert.Equal("Abertura\nA\tB\nC\tD\nFim", resultado.Texto);
        Assert.Contains("<tr><td>A</td><td>B</td></tr><tr><td>C</td><td>D</td></tr></table>", resultado.Html);
    }

    [Fact]
    public void ReabreHtmlSemExecutarScriptOuInjetarRtf()
    {
        var convertido = RtfDeEdicao.Ler("""<p><b>Oi</b> {\\objdata}</p><img src='cid:imagem@teste.invalid'><script>externo</script><a href='javascript:teste()'>Teste</a>""");
        Assert.Equal("imagem@teste.invalid", Assert.Single(convertido.Imagens).Cid);
        Assert.Contains(@"\b Oi", convertido.Rtf);
        Assert.Contains(@"\{\\\\objdata\}", convertido.Rtf);
        Assert.DoesNotContain("externo", convertido.Rtf);
        Assert.DoesNotContain("javascript", convertido.Rtf);
    }

    [Theory]
    [InlineData(0xFFFFFF)]
    [InlineData(0x000000)]
    [InlineData(0x1A3047)]
    public void CorDaFolhaNaoSeConfundeComCorEscolhidaAoReabrir(int folha)
    {
        var cor = $"#{folha:X6}";
        var texto = $"<p>Normal <span style='color:{cor};font-family:Consolas'>Cor escolhida</span></p>";
        var leitura = RtfDeEdicao.Ler(texto, tinta: folha);
        Assert.NotNull(leitura.Paleta);
        Assert.NotEqual(folha, leitura.Paleta.Automatica);
        var tinta = leitura.Paleta.Automatica;
        foreach (int canal in new[] { 0, 8, 16 })
            Assert.InRange(Math.Abs((tinta >> canal & 255) - (folha >> canal & 255)), 0, 7);
        Assert.Contains(@"\cf3 ", leitura.Rtf);
        Assert.Contains(@"\cf2", leitura.Rtf);
        Assert.Contains($@"\red{folha >> 16}\green{folha >> 8 & 255}\blue{folha & 255};", leitura.Rtf);
        var ativa = RtfDeEdicao.Ler("<p>Sem cor</p>", tinta: folha).Paleta!;
        Assert.Equal(folha, ativa.Automatica);
        var colada = RtfDeEdicao.Ler(texto, paleta: ativa);
        Assert.Same(ativa, colada.Paleta);
        int exibida = ativa.Exibir(folha);
        Assert.NotEqual(folha, exibida);
        Assert.Equal(folha, ativa.Original(exibida));
        Assert.Contains($@"\red{exibida >> 16}\green{exibida >> 8 & 255}\blue{exibida & 255};", colada.Rtf);
        int vizinha = ativa.Exibir(exibida);
        Assert.NotEqual(exibida, vizinha);
        Assert.Equal(exibida, ativa.Original(vizinha));
        Assert.Equal(exibida, ativa.Exibir(folha));
        Assert.Null(RtfDeEdicao.Ler(texto).Paleta);
    }

    [Fact]
    public void AlternativaSimplesMantemLinksImagensELista()
    {
        var doc = new DocumentoRico();
        doc.Adicionar(new("site\r", Link: "https://exemplo.invalid/a", Lista: TipoLista.Numeros));
        doc.Adicionar(new("imagem.png", Cid: "pixel@teste.invalid", Lista: TipoLista.Numeros));
        var corpo = doc.Concluir();
        Assert.Equal("1. site (https://exemplo.invalid/a)\n2. [imagem.png]", corpo.Texto);
        Assert.Contains("<ol>", corpo.Html);
        Assert.Contains("cid:pixel@teste.invalid", corpo.Html);
    }

    [Theory]
    [InlineData("file:///c:/segredo")]
    [InlineData("data:text/html,teste")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://impostor@verdadeiro.invalid")]
    [InlineData("mailto:user@teste.invalid?bcc=destino@outro.invalid")]
    public void RecusaLinksAtivosOuDisfarcados(string link) => Assert.Null(DocumentoRico.LinkPermitido(link));
}
