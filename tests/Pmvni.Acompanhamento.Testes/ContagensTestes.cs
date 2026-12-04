using Xunit;

namespace Pmvni.Acompanhamento.Testes;

/// <summary>O selo de pendentes do Acompanhamento no trilho: linhas há MAIS de 40 dias sem atualização.</summary>
public sealed class ContagensTestes
{
    [Fact]
    public void Sem_linhas_conta_zero() => Assert.Equal(0, Contagens.ComMaisDeDias(Array.Empty<int?>(), 40));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(40, 0)]   // 40 exatos não contam
    [InlineData(41, 1)]
    [InlineData(400, 1)]
    public void Conta_so_acima_do_limite(int dias, int esperado) => Assert.Equal(esperado, Contagens.ComMaisDeDias(new int?[] { dias }, 40));

    [Fact]
    public void Linha_sem_dias_nao_conta() => Assert.Equal(2, Contagens.ComMaisDeDias(new int?[] { null, 41, 40, null, 99, 0 }, 40));

    [Fact]
    public void Conta_as_linhas_de_todas_as_abas_da_amostra()
    {
        var arquivo = Path.Combine(AppContext.BaseDirectory, "Amostras", "acompanhamento-ficticio.xlsx");
        var hoje = new DateTime(2026, 12, 1);
        var abas = LeitorPlanilha.LerTodas(arquivo);
        Assert.NotEmpty(abas);
        var esperado = abas.SelectMany(a => a.Linhas).Count(l => l.Dias(hoje) > 40);
        Assert.Equal(esperado, Contagens.ComMaisDeDias(abas, hoje, 40));
        // A aba pedida sozinha dá a mesma contagem que a leitura normal do módulo.
        var primeira = LeitorPlanilha.Ler(arquivo);
        Assert.Equal(Contagens.ComMaisDeDias(primeira.Linhas, hoje, 40), Contagens.ComMaisDeDias(abas.First(a => a.Aba == primeira.Aba).Linhas, hoje, 40));
        // Um ano depois, todas as linhas com data de atualização passam do limite.
        Assert.True(Contagens.ComMaisDeDias(abas, hoje.AddYears(1), 40) >= esperado);
    }
}
