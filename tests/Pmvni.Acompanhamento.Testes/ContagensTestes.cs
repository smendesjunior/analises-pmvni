using Xunit;

namespace Pmvni.Acompanhamento.Testes;

/// <summary>O selo de pendentes do Acompanhamento no trilho: linhas há MAIS de 40 dias sem atualização.</summary>
public sealed class ContagensTestes
{
    static PlanilhaLida PlanilhaDeStatus(string[] opcoes, params string[] status) => new()
    {
        Caminho = "", Aba = "Teste", LinhaCabecalho = 1,
        Colunas = [new Coluna { Indice = 0, Chave = ChaveColuna.Status, Titulo = "Status",
            Tipo = opcoes.Length == 0 ? TipoColuna.Texto : TipoColuna.Lista, Opcoes = opcoes }],
        Linhas = status.Select((s, i) => new LinhaProcesso
        {
            Linha = i + 2, Celulas = new Dictionary<int, Celula> { [0] = new(s, null, null) }
        }).ToArray()
    };

    [Fact]
    public void Resumo_e_filtro_agrupam_variantes_com_a_mesma_chave()
    {
        var p = PlanilhaDeStatus([], "EM ANÁLISE", "em  analise", "Em\u00a0Análise", " ", "Finalizado");
        Assert.Equal(["EM ANÁLISE", "Finalizado"], p.OpcoesDeFiltro(ChaveColuna.Status));
        Assert.Equal([("EM ANÁLISE", 3), ("Finalizado", 1)], p.Contagem(ChaveColuna.Status));
        Assert.Equal(["João", "Ana"], Planilha.OpcoesUnicas(["João", " Joao ", "", "Ana"]));
    }

    [Fact]
    public void Status_antigo_continua_filtravel_sem_virar_opcao_de_edicao()
    {
        var p = PlanilhaDeStatus(["EM ANÁLISE", "FINALIZADO"], "Em analise", "Suspenso");
        Assert.Equal(["EM ANÁLISE", "FINALIZADO"], p.Opcoes(ChaveColuna.Status));
        Assert.Equal(["EM ANÁLISE", "FINALIZADO", "Suspenso"], p.OpcoesDeFiltro(ChaveColuna.Status));
        Assert.Equal([("EM ANÁLISE", 1), ("FINALIZADO", 0), ("Suspenso", 1)], p.Contagem(ChaveColuna.Status));
    }

    [Fact]
    public void Ordena_processos_por_ano_e_numero_nos_dois_sentidos_sem_estouro()
    {
        const string longo = "9999999999999999999999/2026";
        string[] processos = ["10/2026", longo, "1000002/2025", "2/2026"];
        static IComparable Chave(string processo) => Planilha.OrdemProcesso(processo);
        Assert.Equal(["1000002/2025", "2/2026", "10/2026", longo], processos.OrderBy(Chave));
        Assert.Equal([longo, "10/2026", "2/2026", "1000002/2025"], processos.OrderByDescending(Chave));
        Assert.Equal((2026, 10L), Planilha.OrdemProcesso("0010/2026-A"));
        Assert.Equal((int.MaxValue, long.MaxValue), Planilha.OrdemProcesso("Sem número"));
    }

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
