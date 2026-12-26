using System.Net;

namespace Pmvni.Correio.Testes;

public class LeituraFormatadaTestes
{
    [Fact]
    public void SoUsaImagensDaMensagemComEnderecoLocalSemPonteNemCarregamentoDeTerceiros()
    {
        var html = """
            <form><input><img src="https://oculta.invalid/"></form><script>texto()</script>
            <h1 onclick="nada()">Comunicado</h1>
            <img src="cid:unica%40teste.invalid"><img src="cid:inexistente">
            <img src="https://teste.invalid/indicador" srcset="https://outra.invalid/" onerror="x()">
            <img src="file:///C:/teste.txt"><img src="//rede.invalid">
            <a href="javascript:nada()">Teste<img src="cid:pdf"></a>
            """;
        var imagem = new AnexoRemoto("1.2", "imagem.jpg", "image/jpeg", 4321, "unica@teste.invalid");
        var pdf = new AnexoRemoto("1.3", "arquivo.pdf", "application/pdf", 549, "pdf");
        var pagina = LeituraFormatada.Preparar(html, [imagem, pdf], false);
        Assert.Equal(imagem, Assert.Single(pagina.Fontes).Incorporada);
        Assert.True(pagina.Bloqueadas >= 2);
        Assert.Contains("imagem/0", pagina.Html);
        Assert.Contains("Comunicado", pagina.Html);
        foreach (var proibido in new[] { "https://", "srcset", "javascript:", "<form", "script", "onclick", "onerror", "file://", "cid:" })
            Assert.DoesNotContain(proibido, pagina.Html, StringComparison.OrdinalIgnoreCase);
        var autorizada = LeituraFormatada.Preparar(html, [imagem, pdf], true);
        Assert.Equal(2, autorizada.Fontes.Count);
        Assert.Equal("teste.invalid", autorizada.Fontes[^1].Remota?.Host);
        Assert.DoesNotContain("https://", autorizada.Html);
    }

    [Theory]
    [InlineData("http://teste.invalid/imagem")]
    [InlineData("https://localhost/imagem")]
    [InlineData("https://127.0.0.1/imagem")]
    [InlineData("https://privada.local/imagem")]
    [InlineData("https://usuario@dominio.invalid/img")]
    [InlineData("https://dominio.invalid:444/img")]
    [InlineData("file:///C:/imagem")]
    public async Task AutorizacaoNaoIncluiRecursosLocaisOuSemTls(string endereco)
    {
        using var destino = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(() => LeituraFormatada.BaixarImagemAsync(new(endereco), destino, default));
        Assert.Equal(0, destino.Length);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("::ffff:192.168.5.1")]
    [InlineData("172.31.0.1")]
    [InlineData("100.97.4.10")]
    [InlineData("fe80::1")]
    [InlineData("fc00::3")]
    [InlineData("169.254.169.254")]
    [InlineData("10.4.2.7")]
    public void DestinosNaoPublicosContinuamBloqueadosAposResolucao(string endereco)
    {
        Assert.False(LeituraFormatada.Publico(IPAddress.Parse(endereco)));
    }

    [Fact]
    public void RestringeQuantidadeETamanhoDeclarado()
    {
        var html = "<img src='cid:anexo'>" + string.Concat(Enumerable.Repeat("<img src='https://a.invalid/1'>", 100));
        var leitura = LeituraFormatada.Preparar(html, [new("1", "foto.png", "image/png", 10 * 1024 * 1024, "anexo")], true);
        Assert.Equal(24, leitura.Fontes.Count);
        Assert.Equal(77, leitura.Bloqueadas);
        Assert.All(leitura.Fontes, f => Assert.Null(f.Incorporada));
    }
}
