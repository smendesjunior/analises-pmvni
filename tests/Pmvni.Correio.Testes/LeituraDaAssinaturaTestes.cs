namespace Pmvni.Correio.Testes;

public class LeituraDaAssinaturaTestes
{
    const string Assinatura = "Atenciosamente,\nAna\nEquipe de projetos";
    const string Html = """
        <div id="pmvni-institutional-signature">Atenciosamente,<br>
        <img src="cid:cartao@teste" alt="Ana · Equipe de projetos"></div>
        """;
    static readonly AnexoRemoto png = new("1.2", "cartao.png", "image/png", 4000, "cartao@teste");

    [Theory]
    [InlineData("Em qua., 9 de dez. de 2026 às 15:35, Equipe\n<envio@teste.invalid> escreveu:")]
    [InlineData("Em 9 de dezembro de 2026, Equipe <envio@teste.invalid>\nescreveu:")]
    [InlineData("On Wed, Dec 9, 2026 at 3:35 PM, Team\n<sender@teste.invalid> wrote:")]
    public void CabecalhoQuebradoFazParteDaCitacao(string cabecalho)
    {
        var texto = "Recebido.\n" + Assinatura + "\n\n" + cabecalho + "\n> Conteúdo antigo";
        var partes = PartesDoTexto.Separar(texto.ReplaceLineEndings("\r\n"));
        Assert.Equal("Recebido.", partes.Principal);
        Assert.Equal(Assinatura, partes.Assinatura.TrimEnd());
        Assert.Equal(cabecalho + "\n> Conteúdo antigo", partes.Citacao);
    }

    [Theory]
    [InlineData("Em 2026 o prazo mudou.\n\nO responsável escreveu:\nConfirmado.")]
    [InlineData("Em uma conversa,\na equipe escreveu:\nConfirmado.")]
    public void NaoOcultaTextoDoAutor(string texto) => Assert.Equal(texto, PartesDoTexto.Separar(texto).Principal);

    [Fact]
    public void SomenteCartaoDaAssinaturaAtualSubstituiADescricao()
    {
        Assert.Same(png, PartesDoTexto.Separar(Assinatura).ImagemDaAssinatura(Html, [png]));
        var partes = PartesDoTexto.Separar(Assinatura);
        Assert.Null(partes.ImagemDaAssinatura("<blockquote>" + Html + "</blockquote>", [png]));
        Assert.Null(partes.ImagemDaAssinatura("<div class='gmail_quote'>" + Html + "</div>", [png]));
        Assert.Null(partes.ImagemDaAssinatura(Html.Replace("Ana", "Outra pessoa"), [png]));
        Assert.Null(partes.ImagemDaAssinatura(Html.Replace("cid:", "https://"), [png]));
        Assert.Null(partes.ImagemDaAssinatura(Html, [png, png with { Parte = "2.3" }]));
        Assert.Null(partes.ImagemDaAssinatura(Html, [png with { Cid = "outro" }]));
        Assert.Null(partes.ImagemDaAssinatura(Html, [png with { Tipo = "image/svg+xml" }]));
        Assert.Null(PartesDoTexto.Separar("Ok.\n> " + Assinatura).ImagemDaAssinatura(Html, [png]));
    }
}
