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

    [Fact]
    public void numero_longo_no_nome_do_pdf_nao_impede_abrir_o_menu()
    {
        var n = new string('9', 40);
        Assert.Equal(new[] { "ARQ 2", "ARQ " + n, "ARQ 1" + n },
            PranchasDaFigura.Opcoes(null, ["ARQ 1" + n, "ARQ " + n, "ARQ 2"]));
    }

    [Fact]
    public void etiqueta_digitada_em_minusculas_nao_duplica_sugestao()
    {
        Assert.Equal(new[] { "ARQ 02/03" },
            PranchasDaFigura.Opcoes(null, ["ARQ 02/03", " arq 02/03 "]));
    }

    [Fact]
    public void lista_de_arquivos_distingue_versoes_com_o_mesmo_nome()
    {
        using var pasta = Ambiente.PastaDeTeste("versoes-da-prancha");
        Directory.CreateDirectory(Path.Combine(pasta, "DOCUMENTOS"));
        var versoes = new[] { "REVISÃO 02", "INICIAL" };
        foreach (var versao in versoes)
        {
            var dir = Directory.CreateDirectory(Path.Combine(pasta, "PROJETO", versao)).FullName;
            File.WriteAllBytes(Path.Combine(dir, "ARQ.pdf"), []);
        }
        var relatorio = Path.Combine(pasta, "RELATORIOS", "relatorio.rpmvni");
        var arquivos = PranchasDaFigura.Arquivos(relatorio);

        Assert.Equal(versoes.Select(v => Path.Combine("PROJETO", v, "ARQ.pdf")), arquivos.Select(f => f.Rotulo));
        Assert.All(arquivos, f => Assert.Equal(Path.Combine(pasta, f.Rotulo), f.Caminho));
        Assert.Empty(PranchasDaFigura.Arquivos(null));
    }

    [Fact]
    public async Task hash_pode_ser_recalculado_apos_falha_e_reaproveitado_entre_paginas()
    {
        using var pasta = Ambiente.PastaDeTeste("hash-da-prancha");
        var caminho = Path.Combine(pasta, "ARQ.pdf");
        await using var hash = new HashPrancha(caminho);
        await Assert.ThrowsAsync<FileNotFoundException>(() => hash.ObterAsync());
        File.WriteAllText(caminho, "abc");

        var leitura = hash.ObterAsync();
        Assert.Same(leitura, hash.ObterAsync());
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", await leitura);
        Assert.Same(leitura, hash.ObterAsync());
    }

    [Fact]
    public async Task fechar_prancha_libera_o_arquivo_mesmo_com_a_leitura_pendente()
    {
        using var pasta = Ambiente.PastaDeTeste("hash-prancha-fechada");
        var caminho = Path.Combine(pasta, "ARQ.pdf");
        File.WriteAllBytes(caminho, new byte[1 << 20]);
        var hash = new HashPrancha(caminho);
        var leitura = hash.ObterAsync();
        await hash.DisposeAsync();
        Assert.True(leitura.IsCanceled || leitura.IsCompletedSuccessfully);
        using var substituto = File.Open(caminho, FileMode.Create, FileAccess.Write, FileShare.None);
    }

    [Fact]
    public void zoom_centraliza_o_recorte_e_respeita_as_bordas_da_pagina()
    {
        var meio = VistaPrancha.Enquadrar(3000, 2000, 800, 600, .1f, 8, 1000, 400, 400, 200);
        Assert.Equal(1.92f, meio.Zoom, 4);
        Assert.Equal(1904, meio.Horizontal, 3);
        Assert.Equal(660, meio.Vertical, 3);
        var canto = VistaPrancha.Enquadrar(3000, 2000, 800, 600, .1f, 8, 2970, 0, 30, 30);
        Assert.Equal((8f, 23200d, 0d), canto);
        var inteira = VistaPrancha.Enquadrar(3000, 2000, 800, 600, .1f, 8, 0, 0, 3000, 2000);
        Assert.Equal((.256f, 0d, 0d), inteira);
    }
}
