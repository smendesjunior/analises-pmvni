using System.Text.Json;
using Pmvni.Agentes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

[Collection("Ambiente")]
public sealed class PerguntasPdfModeloTestes
{
    static readonly IReadOnlyList<ModeloPrancha> Catalogo = ModeloPrancha.Opcoes(
        [new("gpt-a", "A", ["low", "high"], "high"), new("gpt-b", "B", ["medium"], "medium")],
        [new("claude-c", "C", ["low", "max", "ultra"], "low")], ["gemini-d-low", "gemini-d-high"]);

    [Fact]
    public void Cada_comando_seleciona_somente_as_opcoes_do_provedor_ou_modelo_correspondente()
    {
        var atual = ModeloPrancha.Ler("chatgpt:gpt-a#high");
        string[] Opcoes(string comando) => ModeloDaPerguntaPdf.Opcoes(comando, atual, Catalogo).Select(m => m.Chave).ToArray();
        Assert.Equal(["chatgpt:gpt-a", "chatgpt:gpt-a#low", "chatgpt:gpt-a#high", "chatgpt:gpt-b", "chatgpt:gpt-b#medium"], Opcoes("ChatGPT"));
        Assert.Equal(["claude:claude-c", "claude:claude-c#low", "claude:claude-c#max"], Opcoes("Claude"));
        Assert.Equal(["chatgpt:gpt-a", "chatgpt:gpt-a#low", "chatgpt:gpt-a#high"], Opcoes("Esforço"));
        Assert.Equal("ChatGPT · atual", ModeloDaPerguntaPdf.Rotulo("ChatGPT", atual));
        Assert.Equal("Claude", ModeloDaPerguntaPdf.Rotulo("Claude", atual));
        Assert.Equal("Esforço · Alto", ModeloDaPerguntaPdf.Rotulo("Esforço", atual));
        Assert.Equal("Esforço · Padrão do app", ModeloDaPerguntaPdf.Rotulo("Esforço", atual with { Esforco = "" }));
        var escolhido = ModeloPrancha.Ler(Opcoes("Claude")[^1]);
        Assert.Contains("max", escolhido.Argumentos);
        Assert.DoesNotContain("high", escolhido.Argumentos);
        Assert.Throws<ArgumentException>(() => Opcoes("Outro"));
    }

    [Fact]
    public void Esforco_preserva_escolha_fora_do_catalogo_e_respeita_os_ids_do_antigravity()
    {
        var salvo = ModeloPrancha.Ler("claude:nao-listado#high");
        Assert.Equal(salvo, Assert.Single(ModeloDaPerguntaPdf.Opcoes("Esforço", salvo, Catalogo)));
        var agy = ModeloPrancha.Ler("antigravity:gemini-d-high");
        var niveis = ModeloDaPerguntaPdf.Opcoes("Esforço", agy, Catalogo);
        Assert.Equal(["gemini-d-low", "gemini-d-high"], niveis.Select(m => m.IdCli).ToArray());
        Assert.DoesNotContain(agy, ModeloDaPerguntaPdf.Opcoes("ChatGPT", agy, Catalogo));
    }

    [Fact]
    public void Consumo_registra_o_resultado_final_sem_somar_os_passos_ou_inventar_cache()
    {
        var modelo = ModeloPrancha.Ler("claude:claude-c#low");
        Assert.Equal("ok", modelo.Resultado("""
            {"type":"assistant","message":{"usage":{"input_tokens":70}}}
            {"type":"result","result":"ok","usage":{"input_tokens":12,"output_tokens":3,"cache_read_input_tokens":5,"cache_creation_input_tokens":0}}
            """, out var tokens));
        Assert.Equal(new TokensPrancha(12, 3, 5, 0, null, false), tokens);
        Assert.Equal("ok", modelo.Resultado("""{"type":"result","result":"ok","usage":{"input_tokens":-1,"output_tokens":"0"}}""", out var invalido));
        Assert.Null(invalido);
        var agy = ModeloPrancha.Ler("antigravity:gemini-d-high");
        Assert.Equal("ok", agy.Resultado("""
            {"step_update":{"usage":{"input_tokens":100,"output_tokens":20}}}
            {"result":{"response":"ok","usage":{"input_tokens":40,"output_tokens":8,"thinking_tokens":5}}}
            """, out var outro));
        Assert.Equal(new TokensPrancha(40, 8, null, null, 5, false), outro);
    }

    [Fact]
    public void Consumo_codex_ignora_diagnosticos_cache_invalido_e_dados_ausentes()
    {
        Assert.Null(TokensPrancha.DoCodex("""{"type":"turn.completed","usage":null}"""));
        Assert.Null(TokensPrancha.DoCodex("""{"type":"item.completed","usage":{"input_tokens":9}}"""));
        Assert.Equal(new TokensPrancha(12, null, null, null, null, true), TokensPrancha.DoCodex("""
            evento ilegível turn.completed
            {"type":"turn.completed","usage":{"input_tokens":12,"output_tokens":-4,"cached_input_tokens":18}}
            """));
    }

    [Fact]
    public void Historico_distingue_os_dois_modelos_o_tempo_total_e_o_consumo_indisponivel()
    {
        var uso = new UsoConsultaPdf(TimeSpan.FromSeconds(2.25), 1,
            new("ChatGPT", TimeSpan.FromSeconds(1), new(100, 19, 10, null, null, true)),
            new("Claude", TimeSpan.FromMilliseconds(20), null, Falhou: true));
        var opcoes = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var copia = JsonSerializer.Deserialize<UsoConsultaPdf>(JsonSerializer.Serialize(uso, opcoes), opcoes);
        Assert.Equal(uso, copia);
        Assert.Contains("1 imagem por modelo", uso.Resumo());
        Assert.Contains("entrada 100 · saída 19 · cache incluído na entrada 10", uso.Principal.Detalhe());
        Assert.Contains("Claude · < 0,1 s · sem resposta", uso.Segunda!.Detalhe());
        Assert.Contains("indisponível", uso.Segunda.Detalhe());
        Assert.DoesNotContain("entrada", uso.Segunda.Detalhe());
    }

    [Fact]
    public async Task Consulta_visual_do_codex_falso_separa_eventos_do_texto_e_respeita_o_esforco()
    {
        using var pasta = Ambiente.PastaDeTeste("pdf-uso");
        var temporario = Environment.GetEnvironmentVariable("TMP");
        var anterior = Environment.GetEnvironmentVariable("AGENTE_FALSO_CENARIO");
        try
        {
            var saida = Path.GetRelativePath(Path.Combine(Ambiente.PastaTestes, "Pmvni.Revisao.Testes", "bin"), AppContext.BaseDirectory);
            var exe = Path.Combine(Ambiente.PastaTestes, "AgenteFalso", "bin", saida, "AgenteFalso.exe");
            Assert.True(File.Exists(exe), exe);
            var cenario = Path.Combine(pasta, "cenario.json");
            Environment.SetEnvironmentVariable("TMP", pasta.Caminho);
            Environment.SetEnvironmentVariable("AGENTE_FALSO_CENARIO", cenario);
            string[] eventos = ["""{"type":"turn.completed","usage":{"input_tokens":75,"cached_input_tokens":13,"output_tokens":6}}"""];
            File.WriteAllText(cenario, JsonSerializer.Serialize(new { eventos, ultima_mensagem = "Resposta final", delivery = "ausente" }));
            var modelo = ModeloPrancha.Ler("chatgpt:gpt-a#high");
            var (texto, tokens) = await modelo.ConsultarAsync(new(exe, null), "Leia.", ["QUJD"], [], CancellationToken.None);
            Assert.Equal("Resposta final", texto);
            Assert.Equal(new TokensPrancha(75, 6, 13, null, null, true), tokens);
            var arquivo = Assert.Single(Directory.GetFiles(pasta, "recebido.json", SearchOption.AllDirectories));
            using var registro = JsonDocument.Parse(File.ReadAllText(arquivo));
            var args = registro.RootElement.GetProperty("argv").EnumerateArray().Select(a => a.GetString()).ToList();
            Assert.Contains("--json", args);
            Assert.Contains("--ephemeral", args);
            Assert.Contains("gpt-a", args);
            Assert.Contains("model_reasoning_effort=\"high\"", args);
            Assert.Empty(Directory.GetFiles(pasta, "*.png", SearchOption.AllDirectories));
            File.WriteAllText(cenario, JsonSerializer.Serialize(new { eventos, delivery = "ausente" }));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                modelo.ConsultarAsync(new(exe, null), "Leia.", ["QUJD"], [], CancellationToken.None));
        }
        finally
        {
            Environment.SetEnvironmentVariable("TMP", temporario);
            Environment.SetEnvironmentVariable("AGENTE_FALSO_CENARIO", anterior);
        }
    }
}
