using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>O menu da prancha na janela da figura (docs/esbocos-janela/5-figura.png): as pranchas sugeridas pelos PDFs do processo
/// ("ARQ 01-03.pdf" → "ARQ 01/03") mais as das outras figuras, sem repetição e em ordem.</summary>
public class PranchasDaFiguraTestes
{
    [Fact]
    public void junta_os_pdfs_do_processo_e_as_pranchas_das_figuras_sem_repetir()
    {
        using var pasta = Ambiente.PastaDeTeste("pranchas-da-figura");
        var projeto = Directory.CreateDirectory(Path.Combine(pasta, "PROJETO", "INICIAL")).FullName;
        Directory.CreateDirectory(Path.Combine(pasta, "DOCUMENTOS"));
        foreach (var nome in new[] { "ARQ 02-03.pdf", "ARQ 01-03.pdf", "ARQ 03-03.pdf" })
            File.WriteAllBytes(Path.Combine(projeto, nome), [0x25, 0x50, 0x44, 0x46]);
        var pmvrel = Path.Combine(pasta, "Relatorio_0001_2026.rpmvni");

        var opcoes = PranchasDaFigura.Opcoes(pmvrel, ["ARQ 01/03", " ARQ 04/04 ", null, "", "  "]);

        Assert.Equal(new[] { "ARQ 01/03", "ARQ 02/03", "ARQ 03/03", "ARQ 04/04" }, opcoes);
    }

    [Fact]
    public void sem_arquivo_salvo_ficam_so_as_pranchas_das_figuras()
    {
        Assert.Equal(new[] { "ARQ 01/02", "EST 01/01" }, PranchasDaFigura.Opcoes(null, ["EST 01/01", "ARQ 01/02", "EST 01/01"]));
        Assert.Empty(PranchasDaFigura.Opcoes(null, []));
    }

    [Fact]
    public void numeros_seguem_a_ordem_natural()
    {
        Assert.Equal(new[] { "ARQ 2", "ARQ 10" }, PranchasDaFigura.Opcoes(null, ["ARQ 10", "ARQ 2"]));
    }
}
