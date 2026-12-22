using Pmvni.Agentes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>2026-11-29: a janela "Reauditar": os modelos oferecidos (Terra e Sol mais novos em destaque; no Claude só os claude-*) e o
/// perfil já marcado ao abrir.</summary>
public sealed class FluxoReauditoriaTestes
{
    [Fact]
    public void VariasLinhasIncompativeisFicamVisiveisNaListaSemSobrecarregarOResumo()
    {
        var avisos = Enumerable.Range(1, 29).Select(i => $"AMBIENTE {i:D2}. Houve mudança nos detalhes.").ToArray();
        var m = new ResultadoDaIa.Mescla(null, 0, [], avisos.Length) { LinhasIncompativeis = avisos };
        var resumo = FluxoReauditoria.Aplicado(EtapaRefeita.Auditoria, m);
        Assert.Contains("29 linhas", resumo);
        Assert.DoesNotContain("ficaram de fora", resumo);
        Assert.DoesNotContain("AMBIENTE 01", resumo);
        var lista = FluxoReauditoria.DetalhesDaMescla(m)!;
        foreach (var aviso in avisos) Assert.Contains(aviso, lista);
        Assert.Null(FluxoReauditoria.DetalhesDaMescla(m with { LinhasIncompativeis = [] }));
    }

    [Fact]
    public void DistingueItensLinhasEPreservacaoHumanaSemOmitirIncompatibilidade()
    {
        var m = new ResultadoDaIa.Mescla(null, 3, ["item 02 (referência)"], 2)
        {
            LinhasAlteradas = 1,
            LinhasIncompativeis = ["AMBIENTE 13, vão 2. Confira a nova medida."],
        };
        var texto = FluxoReauditoria.Aplicado(EtapaRefeita.Auditoria, m);
        Assert.Contains("2 itens e 1 linha", texto);
        Assert.Contains("item 02 (referência)", texto);
        Assert.Contains("AMBIENTE 13, vão 2", texto);
        Assert.Contains("Um item ou linha ficou de fora", texto);
        Assert.DoesNotContain("2 itens ou linhas ficaram de fora", texto);
        var apenasAviso = FluxoReauditoria.Aplicado(EtapaRefeita.Auditoria, m with
        { Alterados = 0, LinhasAlteradas = 0, Preservados = [], SemCorrespondencia = 1 });
        Assert.DoesNotContain("como você editou", apenasAviso);
        Assert.DoesNotContain("Desfazer", apenasAviso);
        Assert.Contains("AMBIENTE 13, vão 2", apenasAviso);
    }

    static readonly string[] Niveis = ["low", "medium", "high"];

    [Fact]
    public void chatgpt_destaca_o_terra_e_o_sol_mais_novos_primeiro()
    {
        var catalogo = new List<ModeloIa>
        {
            new("gpt-5.6-terra", "GPT-5.6 Terra", Niveis, "low"),
            new("gpt-6.1-terra", "GPT-6.1 Terra", Niveis, "low"),
            new("gpt-6-sol", "GPT-6 Sol", Niveis, "medium"),
            new("gpt-6.2-sol", "GPT-6.2 Sol", Niveis, "medium"),
            new("gpt-6-luna", "GPT-6 Luna", Niveis, "medium"),
        };
        var modelos = FluxoReauditoria.Modelos(Provedor.ChatGpt, catalogo);
        Assert.Equal(["gpt-6.1-terra", "gpt-6.2-sol", "gpt-5.6-terra", "gpt-6-sol", "gpt-6-luna"], modelos.Select(m => m.Id));
        Assert.EndsWith(FluxoReauditoria.SufixoMaisNovo, modelos[0].Nome);
        Assert.EndsWith(FluxoReauditoria.SufixoMaisNovo, modelos[1].Nome);
        Assert.DoesNotContain(FluxoReauditoria.SufixoMaisNovo, modelos[2].Nome);
    }

    [Fact]
    public void claude_so_oferece_modelos_claude()
    {
        var catalogo = new List<ModeloIa> { new("claude-opus-5-5", "Opus 5.5", Niveis, null), new("gpt-6-sol", "x", Niveis, null), new("sonnet", "Sonnet", [], null) };
        Assert.Equal(["claude-opus-5-5"], FluxoReauditoria.Modelos(Provedor.Claude, catalogo).Select(m => m.Id));
    }

    [Fact]
    public void padrao_e_o_perfil_do_plugin_ajustado_ao_instalado()
    {
        var modelos = new List<ModeloIa> { new("gpt-6.2-sol", "Sol", Niveis, "medium"), new("gpt-5.6-terra", "Terra", Niveis, "low") };
        Assert.Equal(("gpt-5.6-terra", "high"), FluxoReauditoria.Padrao(modelos, "gpt-6.1-terra", "high"));
        Assert.Equal(("gpt-6.2-sol", "medium"), FluxoReauditoria.Padrao(modelos, "gpt-6.2-sol", "ultra"));
        Assert.Equal(("gpt-6.2-sol", "medium"), FluxoReauditoria.Padrao(modelos, null, null));
        Assert.Null(FluxoReauditoria.Padrao([], null, null));
        var semNiveis = new List<ModeloIa> { new("claude-x", "X", [], null) };
        Assert.Equal(("claude-x", "medium"), FluxoReauditoria.Padrao(semNiveis, "claude-x", null));
    }

    [Fact]
    public void textos_dizem_o_alcance()
    {
        Assert.Contains("todos os itens", FluxoReauditoria.Explicacao(0));
        Assert.Contains("o item 07", FluxoReauditoria.Explicacao(1, "07"));
        Assert.Contains("fica como está", FluxoReauditoria.Explicacao(1));
        Assert.Equal(FluxoReauditoria.TituloItem, FluxoReauditoria.TituloDa(EtapaRefeita.Auditoria, 1));
        Assert.Contains("o que você já editou fica como está", FluxoReauditoria.Nota(EtapaRefeita.Auditoria));
        Assert.Contains("Ficaram como você editou: item 02 (verificacao)", FluxoReauditoria.Aplicado(EtapaRefeita.Auditoria, 1, ["item 02 (verificacao)"], 0));
        Assert.Contains("Um item ou linha ficou de fora", FluxoReauditoria.Aplicado(EtapaRefeita.Auditoria, 0, [], 1));
        Assert.Contains("3 itens ou linhas ficaram de fora", FluxoReauditoria.Aplicado(EtapaRefeita.Auditoria, 0, [], 3));
    }
}
