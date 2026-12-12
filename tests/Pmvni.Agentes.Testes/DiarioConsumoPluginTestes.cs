using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Agentes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public class DiarioConsumoPluginTestes
{
    static ConsumoDoPlugin Ler(string trabalho) =>
        Assert.Single(DiarioAnaliseChatGpt.Listar(Path.Combine(trabalho, DiarioAnaliseChatGpt.Pasta))).Consumo;

    [Fact]
    public void Antigravity_soma_coordenador_e_delegados_uma_vez_por_tentativa()
    {
        using var t = Ambiente.PastaDeTeste("consumo-agy");
        using var diario = new DiarioAnaliseChatGpt(t, "0001-2099", _ => { }, Provedor.Antigravity);
        diario.IniciarTentativa();
        diario.Linha("""{"event":"init","init":{"model":"gemini-4-carbon-medium"}}""", false);
        var inicial = Ler(t);
        Assert.Equal(Provedor.Antigravity, inicial.ProvedorPlugin);
        Assert.False(inicial.UsaClaude);
        Assert.Equal("gemini-4-carbon-medium", inicial.ModeloCoordenador);
        Assert.Null(inicial.Entrada);
        const string passo = """{"event":"step_update","step_update":{"step_index":5,"state":"DONE","usage":{"input_tokens":10,"output_tokens":2,"thinking_tokens":1,"cache_read_tokens":20}}}""";
        diario.Linha(passo, false);
        diario.Linha(passo, false);
        var parcial = Ler(t);
        Assert.Equal((10L, 3L, 20L), (parcial.Entrada, parcial.Saida, parcial.Cache));

        const string fim = """{"event":"result","result":{"usage":{"input_tokens":15,"output_tokens":4,"cache_read_tokens":21}}}""";
        diario.Linha(fim, false);
        diario.Linha(fim, false);
        var primeira = Ler(t);
        Assert.Equal((15L, 5L, 21L), (primeira.Entrada, primeira.Saida, primeira.Cache));

        diario.IniciarTentativa();
        diario.Linha(passo, false);
        diario.Encerrar("concluida", null);
        var consumo = Ler(t);
        consumo.SessoesTecnicas = JsonNode.Parse("""[{"modelo":"gemini-4-neon-low","tokens":{"input_tokens":7,"output_tokens":4,"cache_read_input_tokens":2}}]""")!.AsArray();
        var uso = consumo.UsoDaSessao();
        Assert.Equal("Sessão Antigravity", uso.Etapa);
        Assert.Equal("Antigravity", uso.Executor);
        Assert.Equal("gemini-4-carbon-medium", uso.Modelo);
        Assert.False(uso.EntradaIncluiCache);
        Assert.Equal((32L, 12L, 43L), (uso.Entrada, uso.Saida, uso.CacheLido));
        Assert.Null(uso.CacheGravado);
        Assert.Contains("gemini-4-neon-low", consumo.Texto());
        Assert.DoesNotContain("Claude", consumo.Texto());
        Assert.DoesNotContain("Codex", consumo.Texto());
        Assert.DoesNotContain("Semana", consumo.Texto());
    }

    [Fact]
    public void Claude_usa_result_ate_receber_as_sessoes_que_ja_incluem_o_coordenador()
    {
        using var t = Ambiente.PastaDeTeste("consumo-claude");
        using var diario = new DiarioAnaliseChatGpt(t, "0001-2099", _ => { }, Provedor.Claude);
        diario.IniciarTentativa();
        diario.Linha("""{"type":"system","subtype":"init","model":"claude-opus-4-8"}""", false);
        diario.Linha("""{"type":"result","usage":{"input_tokens":3,"output_tokens":4,"cache_read_input_tokens":7,"cache_creation_input_tokens":5}}""", false);
        var consumo = Ler(t);
        var inicial = consumo.UsoDaSessao();
        Assert.Equal("Claude", inicial.Executor);
        Assert.Equal("claude-opus-4-8", inicial.Modelo);
        Assert.Equal((3L, 4L, 7L, 5L), (inicial.Entrada, inicial.Saida, inicial.CacheLido, inicial.CacheGravado));

        consumo.SessoesTecnicas = JsonNode.Parse("""[{"tokens":{"input_tokens":8,"output_tokens":9,"cache_read_input_tokens":17,"cache_creation_input_tokens":6}}]""")!.AsArray();
        consumo.Ultima5hSessao = new(DateTimeOffset.UtcNow, 42, null);
        var uso = consumo.UsoDaSessao();
        Assert.Equal((8L, 9L, 17L, 6L), (uso.Entrada, uso.Saida, uso.CacheLido, uso.CacheGravado));
        Assert.Contains(("Cache gravado", "6"), TextoConsumo.Metricas(uso));
        Assert.Null(uso.Usada5h);
        Assert.DoesNotContain("5 horas", consumo.Texto());
        Assert.DoesNotContain("Semana", consumo.Texto());
    }

    [Theory]
    [InlineData("analise-antigravity", true, Provedor.Antigravity, "Antigravity")]
    [InlineData("analise-claude", true, Provedor.Claude, "Claude")]
    [InlineData("analise-chatgpt", false, Provedor.ChatGpt, "Codex")]
    public void Le_diarios_anteriores_sem_regravar_o_arquivo(string plugin, bool usaClaude, Provedor provedor, string nome)
    {
        using var t = Ambiente.PastaDeTeste("consumo-legado");
        var pasta = Directory.CreateDirectory(Path.Combine(t, plugin, "tentativa", DiarioAnaliseChatGpt.Pasta)).FullName;
        var arquivo = Path.Combine(pasta, "teste" + DiarioAnaliseChatGpt.Sufixo);
        var legado = JsonSerializer.Serialize(new { Processo = "0001-2099", Inicio = DateTimeOffset.UtcNow, UsaClaude = usaClaude });
        File.WriteAllText(arquivo, legado);
        var consumo = Assert.Single(DiarioAnaliseChatGpt.Listar(pasta)).Consumo;
        Assert.Equal(provedor, consumo.ProvedorEfetivo);
        Assert.Equal(nome, consumo.UsoDaSessao().Executor);
        Assert.Equal(provedor == Provedor.ChatGpt, consumo.TemCotaCodex);
        Assert.Equal(legado, File.ReadAllText(arquivo));
    }
}
