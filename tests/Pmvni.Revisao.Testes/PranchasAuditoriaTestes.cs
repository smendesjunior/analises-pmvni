using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class PranchasAuditoriaTestes
{
    [Fact]
    public void recorte_e_fontes_nao_atravessam_juncao_e_nao_perdem_arquivos_apos_300()
    {
        using var pasta = Ambiente.PastaDeTeste("pranchas-fontes");
        var a = Directory.CreateDirectory(Path.Combine(pasta, "A")).FullName;
        var b = Directory.CreateDirectory(Path.Combine(pasta, "B")).FullName;
        var fora = Path.Combine(b, "Externo.pdf");
        File.WriteAllBytes(fora, []);
        var link = Path.Combine(a, "Projetos");
        Assert.True(ArquivamentoTestes.CriarJuncao(link, b));
        try
        {
            for (var i = 305; i > 0; i--) File.WriteAllBytes(Path.Combine(a, $"ARQ {i:000}.pdf"), []);
            var lista = ArquivosDaPrancha.Listar(a);
            Assert.Equal(305, lista.Caminhos.Count);
            Assert.Equal("ARQ 001.pdf", Path.GetFileName(lista.Caminhos[0]));
            Assert.Equal("ARQ 305.pdf", Path.GetFileName(lista.Caminhos[^1]));
            Assert.Equal(1, lista.Omitidos);
            Assert.NotEmpty(lista.Aviso);
            Assert.Equal(lista.Caminhos, RecortePrancha.PdfsDoProcesso(Path.Combine(a, "Relatorio.rpmvni")));
            Assert.True(ArquivosDaPrancha.ArquivoDaPasta(a, lista.Caminhos[0]));
            Assert.False(ArquivosDaPrancha.ArquivoDaPasta(b, lista.Caminhos[0]));
            Assert.False(ArquivosDaPrancha.ArquivoDaPasta(a, Path.Combine(link, "Externo.pdf")));
            Assert.False(ArquivosDaPrancha.ArquivoDaPasta(a, "anexo.pdf"));
        }
        finally { Directory.Delete(link); }
    }

    [Fact]
    public void marcador_somente_na_nuvem_sem_destino_nao_e_juncao()
    {
        Assert.False(ArquivosDaPrancha.Vinculo(FileAttributes.ReparsePoint | FileAttributes.Offline, null));
        Assert.True(ArquivosDaPrancha.Vinculo(FileAttributes.ReparsePoint, "outro"));
    }

    [Fact]
    public void orcamento_reserva_previas_em_disco_e_cancela_antes_da_leitura()
    {
        using var reserva = new ReservaDePranchas(limiteMemoria: 3, limiteTotal: 6);
        Assert.True(reserva.Guardar("a", false, [1, 2]).EmMemoria);
        var pdf = reserva.Guardar("b", false, [3, 4]);
        Assert.False(pdf.EmMemoria);
        Assert.Equal(new byte[] { 3, 4 }, pdf.Ler());
        Assert.Equal(new byte[] { 3, 4 }, pdf.Ler());
        reserva.Guardar("a", true, [5, 6]);
        Assert.Throws<InvalidDataException>(() => reserva.Guardar("b", true, [7]));
        var nova = reserva.Guardar("a", true, [8]);
        Assert.Equal(new byte[] { 8 }, nova.Ler());
        Assert.Throws<OperationCanceledException>(() => ReservaDePranchas.LerEntrada("ausente", new CancellationToken(true)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void interrupcao_apos_primeira_troca_restaura_versao_anterior_ou_remove_copia_nova(bool substituir)
    {
        using var pasta = Ambiente.PastaDeTeste("pranchas-diario");
        var a = Preparar(pasta, "A", substituir);
        var b = Preparar(pasta, "B", true);
        new DiarioPranchas(pasta).Registrar([a, b]);
        Publicar(pasta, a);
        Assert.True(DiarioPranchas.HaPendencias(pasta));
        DiarioPranchas.Recuperar(pasta);
        DiarioPranchas.Recuperar(pasta);
        Assert.False(DiarioPranchas.HaPendencias(pasta));
        Assert.Equal(substituir ? 2 : 1, Directory.GetFiles(pasta).Length);
        Assert.All(Directory.GetFiles(pasta), caminho => Assert.Equal("antigo", File.ReadAllText(caminho)));
    }

    [Fact]
    public void apos_confirmar_nao_desfaz_a_publicacao()
    {
        using var pasta = Ambiente.PastaDeTeste("pranchas-diario-ok");
        var a = Preparar(pasta, "A", true);
        var diario = new DiarioPranchas(pasta);
        diario.Registrar([a]);
        Publicar(pasta, a);
        diario.Confirmar();
        DiarioPranchas.Recuperar(pasta);
        Assert.Equal("novo", File.ReadAllText(Assert.Single(Directory.GetFiles(pasta))));
    }

    [Fact]
    public void nao_apaga_pdf_de_terceiros_nem_backup_quando_houve_conflito()
    {
        using var pasta = Ambiente.PastaDeTeste("pranchas-diario-conflito");
        var a = Preparar(pasta, "A", true);
        new DiarioPranchas(pasta).Registrar([a]);
        Publicar(pasta, a);
        var destino = Path.Combine(pasta, a.Destino);
        File.WriteAllText(destino, "alterado");
        Assert.Throws<IOException>(() => DiarioPranchas.Recuperar(pasta));
        Assert.Equal("alterado", File.ReadAllText(destino));
        Assert.Equal("antigo", File.ReadAllText(Assert.Single(Directory.GetFiles(pasta, "*.BAK"))));
        Assert.True(DiarioPranchas.HaPendencias(pasta));
    }

    static DiarioPranchas.Item Preparar(string pasta, string nome, bool substituir)
    {
        var destino = Path.Combine(pasta, nome + " - APROVADO.PDF");
        var id = Guid.NewGuid().ToString("N");
        var temp = Path.Combine(pasta, ".PMVNI-" + id + ".TMP");
        if (substituir) File.WriteAllText(destino, "antigo");
        File.WriteAllText(temp, "novo");
        return new(Path.GetFileName(destino), id, substituir ? EstadoDisco.Ler(destino).Sha256 : null, EstadoDisco.Ler(temp).Sha256);
    }

    static void Publicar(string pasta, DiarioPranchas.Item item)
    {
        var destino = Path.Combine(pasta, item.Destino);
        var temp = Path.Combine(pasta, ".PMVNI-" + item.Id);
        if (item.Anterior == null) File.Move(temp + ".TMP", destino);
        else File.Replace(temp + ".TMP", destino, temp + ".BAK");
    }
}
