using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>2026-11-28 (auditoria LIB-06): a leitura do pacote recusa mais de 500 MB descomprimidos no total, mas a importação só conferia os
/// 50 MB por imagem. Um relatório com muitas imagens grandes "importava" e depois toda gravação falhava. A importação e a gravação conferem
/// agora o mesmo total, antes de escrever o .tmp.</summary>
public class LimiteTotalPacoteTestes
{
    private static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();

    private static readonly LimitesPacote Pequeno = new(Total: 1000);

    [Fact]
    public void importacao_acima_do_total_e_recusada_com_o_motivo()
    {
        var caminho = Ambiente.Corpus("longo.json");
        var dados = File.ReadAllBytes(caminho);

        var ex = Assert.Throws<ImportacaoRecusadaException>(() => Importador.Importar(dados, caminho, Modelo, Ambiente.Contexto(), false, Pequeno));
        Assert.Contains(ex.Erros, e => e.StartsWith("O pacote ficaria com", StringComparison.Ordinal) && e.Contains("descomprimidos", StringComparison.Ordinal));
        Assert.NotNull(ex.Sha256);

        // Com o limite de verdade o mesmo relatório entra.
        Assert.NotNull(Importador.Importar(dados, caminho, Modelo, Ambiente.Contexto()));
    }

    [Fact]
    public void gravacao_acima_do_total_falha_antes_do_tmp_e_nao_cria_o_pacote()
    {
        var caminho = Ambiente.Corpus("longo.json");
        var c = Importador.Importar(File.ReadAllBytes(caminho), caminho, Modelo, Ambiente.Contexto());
        using var pasta = Ambiente.PastaDeTeste("limite-total-pacote");
        var destino = Path.Combine(pasta, "grande.rpmvni");

        var ex = Assert.Throws<IOException>(() => Pacote.GravarComLimites(destino, c, null, Pequeno));
        Assert.StartsWith("O pacote ficaria com", ex.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(destino));
        Assert.Empty(Directory.GetFiles(pasta, "*.tmp"));

        Pacote.Gravar(destino, c, null);
        Assert.True(File.Exists(destino));
    }

    [Fact]
    public void motivo_do_total_so_aparece_acima_do_limite()
    {
        Assert.Null(Pacote.MotivoDoTotal(524_288_000));
        Assert.Contains("acima do limite de 500 MB", Pacote.MotivoDoTotal(524_288_001), StringComparison.Ordinal);
    }
}
