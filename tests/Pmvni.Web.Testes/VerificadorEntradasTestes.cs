using Pmvni.Verificador;
using Xunit;

namespace Pmvni.Web.Testes;

public sealed class VerificadorEntradasTestes
{
    [Theory]
    [InlineData("texto", "dados.json", "./DADOS.JSON")]
    [InlineData("despacho", "correcao", "./dados.json", "dados.json", "--data", "2026-01-02")]
    [InlineData("html", "dados.json", "relatorio.rpmvni", "--via-pacote")]
    [InlineData("html", "relatorio.rpmvni", "relatorio.html", "--via-pacote")]
    [InlineData("pdf", "dados.json", " ")]
    [InlineData("pdf", "relatorio.recibo-editor.json", "relatorio.pdf")]
    [InlineData("autoteste-pdf", "")]
    [InlineData("despacho", "correcao", "dados.json", "saida.docx", "--data", "2026-01-02", "--area", "--kit")]
    [InlineData("despacho", "correcao", "dados.json", "saida.docx", "--data", "2026-01-02", "--kit", "  ")]
    public void Recusa_caminhos_conflitantes_e_opcoes_sem_valor(params string[] args)
    {
        Assert.NotNull(Argumentos.Ler(args).Erro);
    }
}
