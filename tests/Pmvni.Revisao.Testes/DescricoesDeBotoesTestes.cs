using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class DescricoesDeBotoesTestes
{
    [Theory]
    [InlineData("Usar este")]
    [InlineData("Descartar análise")]
    [InlineData("Retomar")]
    [InlineData("Consultar")]
    [InlineData("Exibir")]
    [InlineData("Importar")]
    [InlineData("Excluídos (12)")]
    [InlineData("Ver todos os 16 registros")]
    [InlineData("Fonte 2 · pág. 13")]
    public void explica_a_acao_sem_repetir_o_rotulo(string nome)
    {
        var texto = DescricoesDeBotoes.Para(nome);
        Assert.False(string.IsNullOrWhiteSpace(texto));
        Assert.NotEqual(nome, texto);
    }

    [Fact]
    public void diferencia_acoes_e_aceita_reticencias_sem_inventar_descricao()
    {
        Assert.Equal(DescricoesDeBotoes.Para("Salvar como"), DescricoesDeBotoes.Para(" Salvar como… "));
        Assert.NotEqual(DescricoesDeBotoes.Para("Criar"), DescricoesDeBotoes.Para("Criar processo"));
        Assert.Null(DescricoesDeBotoes.Para("Comando desconhecido"));
    }
}
