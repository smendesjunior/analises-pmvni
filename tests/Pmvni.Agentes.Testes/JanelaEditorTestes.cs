using Xunit;

namespace Pmvni.Agentes.Testes;

public class JanelaEditorTestes
{
    [Theory]
    [InlineData("openai", null)]
    [InlineData("openai", "sessao")]
    [InlineData("codex-lb", null)]
    [InlineData("codex-lb", "sessao")]
    public void JanelaDaAnaliseEAuditoria(string rota, string? sessao)
    {
        foreach (var perfil in new PerfilDoPlugin?[] { null, new("gpt-6.3-astra", "high"), new("gpt-6.2-sol", "medium") })
        {
            var args = OrquestradorAnalise.ArgumentosDoCoordenador(Provedor.ChatGpt, "", rota,
                new Pecas(null, null), "saida", sessao, perfil);
            var i = Array.IndexOf(args, "model_context_window=500000");
            Assert.True(i > 0 && args[i - 1] == "-c");
            Assert.Single(args, a => a.StartsWith("model_context_window="));
            Assert.DoesNotContain(args, a => a.StartsWith("model_auto_compact_token_limit="));
            Assert.Equal(sessao != null, args.Contains("resume"));
        }
    }

    [Theory]
    [InlineData(Provedor.Claude)]
    [InlineData(Provedor.Antigravity)]
    public void OutrosProvedoresNaoRecebemOpcaoDoCodex(Provedor provedor)
    {
        var args = OrquestradorAnalise.ArgumentosDoCoordenador(provedor, Path.GetFullPath("plugins/skill"),
            "openai", new Pecas(null, null), "saida");
        Assert.DoesNotContain(args, a => a.Contains("model_context_window"));
    }
}
