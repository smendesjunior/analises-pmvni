using Pmvni.Composicao.Web;
using Xunit;

namespace Pmvni.Web.Testes;

public sealed class ReservaSessaoWebTestes
{
    [Fact]
    public void Outra_instancia_nao_apaga_sessao_ociosa_com_marcador_aberto()
    {
        var raiz = Directory.CreateTempSubdirectory("pmvni-web-teste-");
        try
        {
            var pasta = raiz.CreateSubdirectory("sessao").FullName;
            var documento = Path.Combine(pasta, "documento.html");
            File.WriteAllText(documento, "fictício");
            using (DocumentoWeb.ReservarPasta(pasta))
            {
                Directory.SetLastWriteTimeUtc(pasta, DateTime.UtcNow.AddDays(-2));
                DocumentoWeb.LimparOrfas(raiz.FullName);
                Assert.Equal("fictício", File.ReadAllText(documento));
            }
            Directory.SetLastWriteTimeUtc(pasta, DateTime.UtcNow.AddDays(-2));
            DocumentoWeb.LimparOrfas(raiz.FullName);
            Assert.False(Directory.Exists(pasta));
        }
        finally { raiz.Delete(true); }
    }
}
