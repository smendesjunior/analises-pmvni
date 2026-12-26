using Pmvni.Correio.Composicao;

namespace Pmvni.Correio.Testes.Composicao;

public class FormatacaoMensagemTestes
{
    [Theory]
    [InlineData("Cambria")]
    [InlineData("Times New Roman")]
    [InlineData("Segoe UI")]
    public void FormatoCompletoPercorreMensagemRascunhoHtmlERtf(string fonte)
    {
        var rico = new DocumentoRico();
        rico.Adicionar(new("Relatório técnico", Negrito: true, Tamanho: 16, Cor: "#103C28", Familia: fonte,
            Realce: "#FFDF73", Recuo: 36, Alinhamento: AlinhamentoTexto.Justificado));
        rico.Adicionar(new("2", Sobrescrito: true));
        rico.Adicionar(new("n", Subscrito: true));
        using var edicao = new MensagemEmEdicao(LaboratorioComposicao.Conta)
            { Para = "equipe@teste.invalid", Corpo = rico.Concluir() };
        using var mime = edicao.Montar(false);
        string html = HtmlSeguro.Limpar(mime.HtmlBody!);
        Assert.Contains("font-family:" + fonte, html);
        Assert.Contains("font-size:16pt", html);
        Assert.Contains("background-color:#FFDF73", html);
        Assert.Contains("color:#103C28", html);
        Assert.Contains("margin-left:36pt", html);
        Assert.Contains("text-align:justify", html);
        Assert.Contains("<sup>2</sup>", html);
        Assert.Contains("<sub>n</sub>", html);
        Assert.Contains("Relatório técnico2n", mime.TextBody);
        using var rascunho = edicao.Montar(true);
        string rtf = RtfDeEdicao.Ler(rascunho.HtmlBody!).Rtf;
        Assert.Contains(@"\li720", rtf);
        Assert.Contains(@"\qj", rtf);
        Assert.Contains(@"\highlight", rtf);
        Assert.Contains(@"\fs32", rtf);
        Assert.Contains(@"\super", rtf);
        Assert.Contains(@"\sub", rtf);
        Assert.Contains(fonte + ";", rtf);
    }

    [Theory]
    [InlineData("font-family:Arial, url(https://externo.invalid/x)")]
    [InlineData("font-family:Arial\\0020")]
    [InlineData("font-family:Arial/**/")]
    [InlineData("font-family:expression(alert(1))")]
    [InlineData("margin-left:145pt")]
    [InlineData("margin-left:-3pt")]
    [InlineData("margin-left:var(--foo)")]
    [InlineData("background-color:url(https://externo.invalid)")]
    public void FamiliaERecuoSoAdmitemValoresLocaisLimitados(string css)
    {
        Assert.Equal("<span>texto</span>", HtmlSeguro.Limpar($"<span style='{css}'>texto</span>"));
        Assert.DoesNotContain("externo.invalid", RtfDeEdicao.Ler($"<span style='{css}'>texto</span>").Rtf);
    }
}
