using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Agentes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public class DiarioConsumoPluginTestes
{
    [Fact]
    public void Claude_sem_resultado_preserva_somente_saldos_unicos_com_cobertura_parcial()
    {
        var consumo = new ConsumoDoPlugin("Teste", DateTimeOffset.UtcNow)
        {
            ProvedorPlugin = Provedor.Claude,
            SessoesTecnicas = JsonNode.Parse("""
                [{"id":"a","tokens":{"input_tokens":120,"output_tokens":5}},
                 {"id":"a","tokens":{"input_tokens":120,"output_tokens":5}}]
                """)!.AsArray()
        };
        Assert.Equal(120L, consumo.UsoDaSessao().Entrada);
        Assert.True(consumo.ContagemParcial);
    }

    static ConsumoDoPlugin Ler(string trabalho) =>
        Assert.Single(DiarioAnaliseChatGpt.Listar(Path.Combine(trabalho, DiarioAnaliseChatGpt.Pasta))).Consumo;

    [Fact]
    public void Consumo_exibe_horas_acumuladas_e_a_hora_de_cada_leitura()
    {
        var inicio = DateTimeOffset.Parse("2099-01-01T10:00:00Z");
        var consumo = new ConsumoDoPlugin("Teste", inicio)
        {
            Fim = inicio.AddHours(27).AddMinutes(12),
            Ultima = new(inicio.AddHours(3), "conta", "plano", [new(10080, 18, null)]),
            Ultima5hSessao = new(inicio.AddHours(2), 42, null)
        };
        Assert.Contains("Duração 27:12:00", consumo.Texto());
        Assert.Equal(42, consumo.UsoDaSessao().Usada5h);
        Assert.Equal(18, consumo.UsoDaSessao().UsadaSemana);
        Assert.Equal(inicio.AddHours(2), consumo.CotaMedida(300).Hora);
        Assert.Equal(inicio.AddHours(3), consumo.CotaMedida(10080).Hora);
        consumo.Ultima5hSessao = null;
        Assert.Null(consumo.CotaMedida(300).Hora);
    }

    [Fact]
    public void Ignora_provedor_desconhecido_sem_atribuir_seus_tokens_ao_Claude()
    {
        using var pasta = Ambiente.PastaDeTeste("provedor-desconhecido");
        var arquivo = Path.Combine(pasta, "teste" + DiarioAnaliseChatGpt.Sufixo);
        File.WriteAllText(arquivo, """{"Processo":"Teste","ProvedorPlugin":99,"Entrada":100,"Saida":30}""");
        Assert.Null(DiarioAnaliseChatGpt.LerConsumo(arquivo));
    }

    [Theory]
    [InlineData(-4L)]
    [InlineData(long.MaxValue)]
    [InlineData(TokensDaSessao.Maximo)]
    public void Contador_invalido_nao_interrompe_a_exibicao_das_demais_medidas(long entrada)
    {
        var consumo = new ConsumoDoPlugin("Teste", DateTimeOffset.UtcNow)
        {
            ProvedorPlugin = Provedor.Claude,
            SessoesTecnicas = JsonNode.Parse($$$"""
                [{"tokens":{"input_tokens":{{{entrada}}},"output_tokens":4}},
                 {"tokens":{"input_tokens":1,"output_tokens":6}}]
                """)!.AsArray()
        };
        Assert.Null(consumo.UsoDaSessao().Entrada);
        Assert.Equal(10L, consumo.UsoDaSessao().Saida);
        Assert.Contains("entrada —", consumo.Texto());
    }

    [Fact]
    public void Diario_incompleto_preserva_os_tokens_e_omite_variacao_sem_historico()
    {
        using var pasta = Ambiente.PastaDeTeste("consumo-incompleto");
        var hora = DateTimeOffset.UtcNow;
        var original = new ConsumoDoPlugin("Teste", hora)
        {
            Inicial = new(hora, "conta", "plano", [new(300, 12, 42)]),
            Ultima = new(hora.AddMinutes(1), "conta", "plano", [null!, new(300, 13, 42)]),
            JanelasInterrompidas = null!,
            Entrada = 50, Saida = 10
        };
        var arquivo = Path.Combine(pasta, "teste" + DiarioAnaliseChatGpt.Sufixo);
        File.WriteAllText(arquivo, JsonSerializer.Serialize(original));
        var lido = Assert.IsType<ConsumoDoPlugin>(DiarioAnaliseChatGpt.LerConsumo(arquivo));
        Assert.Null(lido.Variacao(300));
        Assert.Equal(13, lido.UsoDaSessao().Usada5h);
        Assert.Contains("sem amostras comparáveis", lido.Texto());
        lido.Ultima = new(hora, "conta", "plano", null!);
        Assert.Null(lido.CotaMedida(300).Hora);
        Assert.Equal(50L, lido.UsoDaSessao().Entrada);
        Assert.Contains("janela não informada", lido.Texto());
    }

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
        diario.Linha("""{"type":"system","subtype":"init","model":"claude-opus-4-8","session_id":"coordenador"}""", false);
        diario.Linha("""{"type":"result","usage":{"input_tokens":3,"output_tokens":4,"cache_read_input_tokens":7,"cache_creation_input_tokens":5}}""", false);
        var consumo = Ler(t);
        var inicial = consumo.UsoDaSessao();
        Assert.Equal("Claude", inicial.Executor);
        Assert.Equal("claude-opus-4-8", inicial.Modelo);
        Assert.Equal((3L, 4L, 7L, 5L), (inicial.Entrada, inicial.Saida, inicial.CacheLido, inicial.CacheGravado));

        consumo.SessoesTecnicas = JsonNode.Parse("""[{"id":"coordenador","agente":"coordenação","tokens":{"input_tokens":8,"output_tokens":9,"cache_read_input_tokens":17,"cache_creation_input_tokens":6}}]""")!.AsArray();
        consumo.Ultima5hSessao = new(DateTimeOffset.UtcNow, 42, null);
        var uso = consumo.UsoDaSessao();
        Assert.Equal((8L, 9L, 17L, 6L), (uso.Entrada, uso.Saida, uso.CacheLido, uso.CacheGravado));
        Assert.Contains(("Cache gravado", "6"), TextoConsumo.Metricas(uso));
        Assert.Null(uso.Usada5h);
        Assert.DoesNotContain("5 horas", consumo.Texto());
        Assert.DoesNotContain("Semana", consumo.Texto());
    }

    [Theory]
    [InlineData("ausente", 1800)]
    [InlineData("outro", 1800)]
    [InlineData("duplicado", 1800)]
    [InlineData("incompleto", 1800)]
    [InlineData("confirmado", 1980)]
    public void Claude_so_substitui_o_subtotal_quando_a_coordenacao_estiver_identificada(string caso, long esperado)
    {
        using var t = Ambiente.PastaDeTeste("claude-cobertura");
        using var diario = new DiarioAnaliseChatGpt(t, "ensaio", _ => { }, Provedor.Claude);
        diario.IniciarTentativa();
        diario.Linha("""{"type":"result","session_id":"a","usage":{"input_tokens":1000,"output_tokens":500,"cache_read_input_tokens":200,"cache_creation_input_tokens":100}}""", false);
        var sessoes = JsonNode.Parse("""[{"id":"b","agente":"agent-b","tokens":{"input_tokens":100,"output_tokens":50,"cache_read_input_tokens":20,"cache_creation_input_tokens":10}}]""")!.AsArray();
        if (caso != "ausente")
        {
            var coord = JsonNode.Parse("""{"id":"a","agente":"coordenação","tokens":{"input_tokens":1000,"output_tokens":500,"cache_read_input_tokens":200,"cache_creation_input_tokens":100}}""")!;
            if (caso == "outro") coord["id"] = "x";
            if (caso == "incompleto") coord["tokens"]!["input_tokens"] = null;
            sessoes.Add(coord);
            if (caso == "duplicado") sessoes.Add(coord.DeepClone());
        }
        diario.RegistrarLeituraDeSessoes(new JsonObject { ["sessoes"] = sessoes }, diario.IniciarLeituraDeSessoes());
        var consumo = Ler(t);
        var uso = consumo.UsoDaSessao();
        Assert.Equal(esperado, uso.Entrada + uso.Saida + uso.CacheLido + uso.CacheGravado);
        Assert.Equal(caso != "confirmado", consumo.ContagemParcial);
        Assert.Equal(consumo.ContagemParcial, consumo.Texto().Contains("Contagem parcial"));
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
