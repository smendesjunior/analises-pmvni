using System.Text.Json;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Pmvni.Imoveis.Testes;

public class BuscaESelecaoVisorTestes : IDisposable
{
    readonly string pasta = BaseFicticia.Criar();

    public void Dispose() => Directory.Delete(pasta, true);

    [Fact]
    public void numero_completo_preserva_documento_inscricao_e_trecho_de_outro_campo_na_ordem_da_base()
    {
        var arquivo = Path.Combine(pasta, "BASE_CADASTRAL_AUXILIAR", "Base_Cadastral_Auxiliar.sqlite");
        using (var banco = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = arquivo, Pooling = false }.ToString()))
        {
            banco.Open();
            using var comando = banco.CreateCommand();
            comando.CommandText = """
                UPDATE cadastro_imobiliario SET n_documento = $formatada WHERE linha_fonte = 1;
                UPDATE cadastro_imobiliario SET matricula = '9' || $numero || '1' WHERE linha_fonte = 3;
                UPDATE cadastro_imobiliario SET inscricao_municipal_anterior = $numero WHERE linha_fonte = 4;
                """;
            comando.Parameters.AddWithValue("$formatada", Inscricoes.Formatar(BaseFicticia.Lote3));
            comando.Parameters.AddWithValue("$numero", BaseFicticia.Lote3);
            comando.ExecuteNonQuery();
        }
        var b = BaseQgis.Carregar(pasta);
        var semMascara = b.BuscarLotesNoCadastro(BaseFicticia.Lote3);
        Assert.Equal(new[] { 0, 1, 2, 4 }, semMascara.Select(r => r.Posicao));
        Assert.DoesNotContain(BaseFicticia.Lote3, semMascara[0].Rotulo);
        Assert.Equal(new[] { 0, 1 }, b.BuscarLotesNoCadastro(Inscricoes.Formatar(BaseFicticia.Lote3)).Select(r => r.Posicao));
    }

    [Fact]
    public void busca_respeita_zeros_unidades_inscricao_anterior_parciais_e_cancelamento()
    {
        var b = BaseQgis.Carregar(pasta);
        Assert.Equal(4, Assert.Single(b.BuscarLotesNoCadastro(BaseFicticia.Renumerada)).Posicao);
        Assert.Equal(4, Assert.Single(b.BuscarLotesNoCadastro(BaseFicticia.Lote6)).Posicao);
        Assert.Empty(b.BuscarLotesNoCadastro(BaseFicticia.Lote4[..^1] + "8"));
        Assert.Equal(new[] { 0, 1, 2, 4 }, b.BuscarLotesNoCadastro(BaseFicticia.Lote4[..7]).Select(r => r.Posicao));
        Assert.Throws<OperationCanceledException>(() => b.BuscarLotesNoCadastro(BaseFicticia.Lote4, new CancellationToken(true)));
    }

    [Fact]
    public void destaque_e_ficha_so_associam_edificacoes_inteiramente_contidas_em_um_lote()
    {
        BaseFicticia.IncluirBlocosDaMesmaInscricao(pasta);
        var b = BaseQgis.Carregar(pasta);
        using var json = JsonDocument.Parse(DadosVisor.Gerar(b));
        var edificios = json.RootElement.GetProperty("camadas").EnumerateArray()
            .Single(c => c.GetProperty("id").GetString() == "edificacoes").GetProperty("f");
        Assert.Equal(0, edificios[0].GetProperty("loteConfirmado").GetInt32());
        // O bloco intermediário tem o centro no lote vizinho e cruza a divisa.
        Assert.False(edificios[1].TryGetProperty("loteConfirmado", out _));
        Assert.Null(FichaVisor.MontarEdificacao(b, 1)!.LoteSelecionado);
        Assert.Equal(1, edificios[2].GetProperty("loteConfirmado").GetInt32());
        Assert.Same(b[Camada.Lotes]!.Feicoes[1], FichaVisor.MontarEdificacao(b, 2)!.LoteSelecionado);
    }
}
