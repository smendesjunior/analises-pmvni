using System.Security.Cryptography;

namespace Pmvni.Correio.Testes;

public class ProtecaoTestes
{
    [Fact]
    public void HtmlMalformadoNaoFazRequisicoesNemExecutaEventos()
    {
        var html = """
            <base href='https://externo.invalid/'><p onload=x>Olá <b>mundo</b>
            <script>roubar()</script><svg onload=x><title>x</title></svg>
            <form><input name=senha></form><iframe srcdoc="teste"></iframe>
            <img src=https://externo.invalid/pixel.png onerror=roubar()>
            <img src=cid:logo><a href='jav&#x61;script:alert()'>clique</a>
            <span style='color:#00a;position:fixed;background:url(https://externo.invalid/)'>A</span>
            <a href="https://exemplo.invalid/">exemplo</a><table><tr><td colspan=2>Fim
            """;
        var limpo = HtmlSeguro.Limpar(html);
        foreach (var item in new[] { "script", "roubar", "externo.invalid", "svg", "iframe", "form", "onload", "position", "url(", "senha" })
            Assert.DoesNotContain(item, limpo);
        Assert.Contains("<b>mundo</b>", limpo);
        Assert.Contains("cid:logo", limpo);
        Assert.Contains("color:#00a", limpo);
        Assert.Contains("https://externo.invalid/pixel.png", HtmlSeguro.Limpar(html, true));
        Assert.Contains("Fim", HtmlSeguro.Texto(html));
        Assert.DoesNotContain("roubar", HtmlSeguro.Texto(html));
    }

    [Fact]
    public void CitacoesEAssinaturasSaoSomenteVisuais()
    {
        var p = PartesDoTexto.Separar("Mensagem\r\nAtenciosamente,\r\nEquipe\r\nEm segunda-feira escreveu:\r\n> antes");
        Assert.Equal("Mensagem", p.Principal);
        Assert.Contains("Equipe", p.Assinatura);
        Assert.Contains("> antes", p.Citacao);
    }

    [Theory]
    [InlineData(4096)]
    [InlineData(65536)]
    [InlineData(262144)]
    [InlineData(524288)]
    public async Task RecuperacaoPreservaUltimoTrechoNosLimitesDeLeituraEGravacao(int limite)
    {
        using var temp = new Temporarios();
        var cofre = new CofreCorreio(temp.Pasta);
        foreach (var total in new[] { limite - 1, limite, limite + 1, 2 })
        {
            // Duas aspas completam o tamanho exato do JSON em UTF-8. A última gravação
            // substitui um documento maior pela menor cadeia válida no mesmo destino.
            var texto = new string('a', total - 2);
            await cofre.GravarAsync("rascunho", texto);
            var reaberto = new CofreCorreio(temp.Pasta);
            Assert.Equal(texto, await reaberto.LerAsync<string>("rascunho"));
            Assert.Single(Directory.EnumerateFiles(temp.Pasta));
        }
    }

    [Fact]
    public async Task RecuperacaoMultiblocoProtegidaAtomicaEVinculadaAChave()
    {
        using var temp = new Temporarios();
        var cofre = new CofreCorreio(temp.Pasta);
        var texto = new string('S', 912345);
        await cofre.GravarAsync("a", texto);
        Assert.Equal(texto, await cofre.LerAsync<string>("a"));
        var arquivo = Assert.Single(Directory.GetFiles(temp.Pasta));
        Assert.DoesNotContain(new string('S', 40), await File.ReadAllTextAsync(arquivo));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cofre.GravarAsync("a", "novo", new CancellationToken(true)));
        Assert.Equal(texto, await cofre.LerAsync<string>("a"));
        await cofre.GravarAsync("b", "outra");
        File.Copy(arquivo, Directory.GetFiles(temp.Pasta).Single(p => p != arquivo), true);
        await Assert.ThrowsAnyAsync<CryptographicException>(() => cofre.LerAsync<string>("b"));
        using (var f = File.OpenWrite(arquivo)) f.SetLength(20);
        await Assert.ThrowsAnyAsync<IOException>(() => cofre.LerAsync<string>("a"));
        cofre.Apagar("b");
        Assert.False(cofre.Existe("b"));
    }
}

internal sealed class Temporarios : IDisposable
{
    public string Pasta { get; } = Directory.CreateTempSubdirectory("pmvni-mail-teste-").FullName;
    public void Dispose() => Directory.Delete(Pasta, true);
}
