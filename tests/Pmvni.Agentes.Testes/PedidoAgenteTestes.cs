using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>O <c>pedido.md</c> das análises antigas (Editor 2.2, com a sessão controladora) continua legível.</summary>
public class PedidoAgenteTestes
{
    [Fact]
    public void autorizacao_de_dados_cita_o_servico_do_provedor()
    {
        Assert.Equal(PedidoAgente.TratamentoDoProcesso, PedidoAgente.TratamentoDosDados(Provedor.ChatGpt));
        var claude = PedidoAgente.TratamentoDosDados(Provedor.Claude);
        Assert.Contains("com Claude, o Claude Code", claude);
        Assert.Contains("analise-claude podem tratar na Anthropic", claude);
        Assert.DoesNotContain("ChatGPT", claude);
        Assert.DoesNotContain("Codex", claude);
        Assert.DoesNotContain("OpenAI", claude);
        Assert.Contains("A autorização vale somente para essa análise.", claude);
    }

    [Fact]
    public void pedido_do_editor_2_2_ainda_e_lido()
    {
        using var t = Ambiente.PastaDeTeste("pedido-antigo");
        var processo = Ambiente.NovoProcesso(t);
        using var r = RegistroExecucao.Criar(processo.Pasta, Provedor.ChatGpt, new DateTime(2026, 11, 15, 10, 0, 0));
        r.GravarPedido(string.Join("\n", PedidoAgente.PrimeiraLinha, "Pasta do processo: " + processo.Pasta, "Processo: 0001/2099",
            PedidoAgente.TratamentoDoProcesso, PedidoAgente.CabecalhoDiretrizes, "confira o muro"));
        Assert.Equal("confira o muro", r.PedidoOriginal());
        r.GravarPedido("já no formato novo");
        using var novo = RegistroExecucao.Criar(processo.Pasta, Provedor.ChatGpt, new DateTime(2026, 11, 15, 10, 0, 1));
        novo.GravarPedido("confira a calçada");
        Assert.Equal("confira a calçada", novo.PedidoOriginal());
    }
}
