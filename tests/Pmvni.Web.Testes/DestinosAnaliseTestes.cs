using Pmvni.Composicao.Web;
using System.Runtime.InteropServices;
using Xunit;

namespace Pmvni.Web.Testes;

public sealed class DestinosAnaliseTestes
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLink(string nome, string origem, IntPtr seguranca);

    [Theory]
    [InlineData("dados.json", "DADOS.JSON")]
    [InlineData("relatorio.rpmvni", "relatorio.rpmvni")]
    [InlineData("relatorio.recibo-editor.json", "relatorio.pdf")]
    [InlineData("dados.json", "relatorio.txt")]
    [InlineData("entrada.txt", "relatorio.pdf")]
    [InlineData("dados.json", "dados.json:relatorio.pdf")]
    public void EntradaPreservadaSeOsDestinosForemInvalidos(string entrada, string saida)
    {
        var raiz = Directory.CreateTempSubdirectory("pmvni-destino-");
        try
        {
            var origem = Path.Combine(raiz.FullName, entrada);
            File.WriteAllText(origem, "original");
            Assert.Throws<ArgumentException>(() => DestinosAnalise.Conferir(origem, Path.Combine(raiz.FullName, saida)));
            Assert.Equal("original", File.ReadAllText(origem));
            Assert.Single(raiz.GetFiles());
        }
        finally { raiz.Delete(true); }
    }

    [Theory]
    [InlineData("dados.json", false)]
    [InlineData("dados.rpmvni", true)]
    public void LinkFisicoNaoPodeSubstituirAEntrada(string entrada, bool recibo)
    {
        var raiz = Directory.CreateTempSubdirectory("pmvni-destino-");
        try
        {
            var origem = Path.Combine(raiz.FullName, entrada);
            var pdf = Path.Combine(raiz.FullName, "relatorio.pdf");
            File.WriteAllText(origem, "original");
            DestinosAnalise.Conferir(origem, pdf);
            Assert.True(CreateHardLink(recibo ? Exportador.CaminhoReciboDe(pdf) : pdf, origem, IntPtr.Zero));
            Assert.Throws<ArgumentException>(() => DestinosAnalise.Conferir(origem, pdf));
            Assert.Equal("original", File.ReadAllText(origem));
        }
        finally { raiz.Delete(true); }
    }
}
