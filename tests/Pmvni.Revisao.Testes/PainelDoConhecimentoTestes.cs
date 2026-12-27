using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class PainelDoConhecimentoTestes
{
    [Fact]
    public void Painel_com_uma_ocorrencia_usa_o_singular()
    {
        var agora = DateTimeOffset.UtcNow;
        var h = new RevisaoHistorica(new string('a', 64), agora, true, 1, 1,
            0, 1, 0, 1, 1, 1, 1, 0, [new("NAO_COMPROVADO", "ATENDE", 1)], [], [], 0, 1);
        var acervo = new AcervoDeRevisoes([h], 1, 1, 0, 0, agora);
        var p = new PainelDoConhecimento(acervo, HistoricoDasRevisoes.Resumir(acervo, []), [], false);
        Assert.Contains("1 item original", p.Destinos);
        Assert.Contains("1 acrescentado", p.Destinos);
        Assert.Contains("1 item mantido", p.Mudancas);
        Assert.Contains("1 manual", p.Historico);
        Assert.Contains("1 vinculada", p.Historico);
        Assert.Contains("1 reescrita", p.Historico);
        Assert.DoesNotContain("1 ocultadas", p.Historico);
    }

    [Fact]
    public void Historicos_geram_indicadores_sem_criar_vereditos_ou_licoes_para_a_ia()
    {
        using var pasta = Ambiente.PastaDeTeste("indicadores");
        var raiz = pasta.Caminho;
        var agora = DateTimeOffset.UtcNow;
        Assert.False(PainelDoConhecimento.Ler(raiz, []).TemDados);
        var h = new RevisaoHistorica(new string('b', 64), agora, true, 1, 1,
            1, 2, 5, 1, 2, 1, 2, 1, [new("NAO_COMPROVADO", "ATENDE", 2)], ["OF-COTAS"], ["OF-COTAS"], 0, 1);
        HistoricoDasRevisoes.Gravar(raiz, new([h, h with { Relatorio = new string('c', 64) }], 2, 3, 1, 0, agora));
        var p = PainelDoConhecimento.Ler(raiz, []);
        Assert.True(p.TemDados);
        Assert.True(p.PodeExportar);
        Assert.Equal(16, p.Revisoes.Gerados);
        Assert.Equal(4, p.Revisoes.Reclassificados);
        Assert.Equal(2, p.Revisoes.ProvidenciasReescritasHistoricas);
        Assert.Equal(2, p.Revisoes.ProvidenciasOcultadasHistoricas);
        Assert.Equal("OF-COTAS", Assert.Single(p.Revisoes.Reincidencias).Id);
        Assert.Contains("4 de 6", p.Mudancas);
        Assert.Contains("2 rascunhos", p.Historico);
        Assert.Contains("pela revisão mais recente", p.Markdown());
        Assert.DoesNotContain(h.Relatorio, p.Markdown());
        Assert.False(LicoesDoAnalista.Entregar(raiz, Path.Combine(raiz, "refs"), agora));
        ArmazemDeVereditos.Apagar(raiz);
        Assert.False(PainelDoConhecimento.Ler(raiz, []).TemDados);
    }

    [Fact]
    public void Proposta_sem_revisoes_fica_acessivel_sem_expor_o_texto_na_exportacao()
    {
        using var pasta = Ambiente.PastaDeTeste("orientacoes");
        var raiz = pasta.Caminho;
        var o = CentralDeConhecimento.Propor(raiz, "OF-COTAS", "leitura", "Conferir cotas na mesma vista.", DateTimeOffset.UtcNow);
        var painel = PainelDoConhecimento.Ler(raiz, []);
        Assert.True(painel.TemDados);
        Assert.False(painel.PodeExportar);
        Assert.Single(painel.Orientacoes);
        Assert.Contains("1 pendente", painel.Estado);
        Assert.DoesNotContain(o.Texto, painel.Markdown());
        File.WriteAllText(Path.Combine(raiz, ArmazemDeVereditos.NomeDaPasta, "orientacoes.json"), "{");
        painel = PainelDoConhecimento.Ler(raiz, []);
        Assert.True(painel.TemDados);
        Assert.True(painel.FalhaNasOrientacoes);
        Assert.Empty(painel.Orientacoes);
        ArmazemDeVereditos.Apagar(raiz);
        Assert.False(PainelDoConhecimento.Ler(raiz, []).TemDados);
    }
}
