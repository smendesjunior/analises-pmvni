using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>2026-12-03: o log de eventos da análise tem teto por linha e por arquivo.</summary>
[Collection("Ambiente")]
public sealed class DiarioAnaliseChatGptTestes
{
    static List<EventoDoPlugin> Ler(string pasta) =>
        File.ReadAllLines(Directory.GetFiles(Path.Combine(pasta, DiarioAnaliseChatGpt.Pasta), "*.eventos.jsonl").Single())
            .Select(l => JsonSerializer.Deserialize<EventoDoPlugin>(l)!).ToList();

    [Fact]
    public void Diario_mascara_o_valor_completo_do_cabecalho_em_texto_json_e_diagnosticos()
    {
        using var t = Ambiente.PastaDeTeste("diario-mascara");
        using (var diario = new DiarioAnaliseChatGpt(t, "0001-2099", _ => { }))
        {
            diario.Linha("Authorization: Bearer VALOR_TESTE_1", true);
            diario.Linha("""{"type":"item.completed","item":{"command":"Authorization: Bearer VALOR_TESTE_2"},"Authorization":"Basic VALOR_TESTE_3"}""", false);
            diario.Registrar("diagnostico", "Authorization: Basic VALOR_TESTE_4", "api_key=VALOR_TESTE_5");
        }
        var log = Ler(t);
        Assert.Equal(3, log.Count);
        Assert.All(log, evento => Assert.DoesNotContain("VALOR_TESTE", evento.Titulo + evento.Detalhe));
        Assert.Equal("Authorization: Bearer ***", log[0].Detalhe);
        Assert.Equal("Basic ***", JsonNode.Parse(log[1].Detalhe)!["Authorization"]!.ToString());
        Assert.Equal("api_key=***", log[2].Detalhe);
    }

    [Fact]
    public void detalhe_longo_e_cortado_e_o_evento_em_json_continua_valido()
    {
        Assert.Equal("curto", DiarioAnaliseChatGpt.DetalheLimitado("curto"));
        var texto = DiarioAnaliseChatGpt.DetalheLimitado(new string('x', 100_000));
        Assert.StartsWith(new string('x', DiarioAnaliseChatGpt.LimiteDetalhe), texto);
        Assert.Contains("cortado", texto);
        Assert.True(texto.Length < DiarioAnaliseChatGpt.LimiteDetalhe + 80);

        var evento = JsonSerializer.Serialize(new { type = "item.completed", item = new { command = "node x.mjs", aggregated_output = new string('s', 500_000), exit_code = 0 } });
        var curto = JsonNode.Parse(DiarioAnaliseChatGpt.DetalheLimitado(evento))!;
        Assert.Equal("node x.mjs", curto["item"]!["command"]!.GetValue<string>());
        Assert.Equal(0, curto["item"]!["exit_code"]!.GetValue<int>());
        Assert.Contains("cortado", curto["item"]!["aggregated_output"]!.GetValue<string>());
        Assert.True(curto.ToJsonString().Length <= DiarioAnaliseChatGpt.LimiteDetalhe + 200);
    }

    [Fact]
    public async Task Diario_soma_turnos_e_recupera_telemetria_das_sessoes_tecnicas()
    {
        using var t = Ambiente.PastaDeTeste("diario-telemetria");
        var pasta = Path.Combine(t, DiarioAnaliseChatGpt.Pasta);
        var script = Path.Combine(t, "sessoes.mjs");
        var cenario = Path.Combine(t, "cenario.json");
        File.WriteAllText(script, "");
        var hora = DateTimeOffset.UtcNow;
        var primeira = new { hora, usada = 5, reinicia = 999 };
        var ultima = new { hora = hora.AddMinutes(1), usada = 9, reinicia = 999 };
        File.WriteAllText(cenario, JsonSerializer.Serialize(new
        {
            telemetria_sessoes = new { primeira, ultima, pico = ultima,
                sessoes = new[] { new { tokens = new { input_tokens = 60, cached_input_tokens = 20, output_tokens = 8 } } } }
        }));
        using var diario = new DiarioAnaliseChatGpt(t, "processo", _ => { });
        Assert.Contains("aguardando leitura", Assert.Single(DiarioAnaliseChatGpt.Listar(pasta)).Consumo.Texto());
        diario.Linha("mensagem simples", false);
        for (var i = 0; i < 2; i++)
            diario.Linha("""{"type":"turn.completed","usage":{"input_tokens":15,"cached_input_tokens":3,"output_tokens":2}}""", false);
        await diario.MedirSessoesAsync(Ambiente.AgenteFalso, script, t, env => env["AGENTE_FALSO_CENARIO"] = cenario, default);
        diario.Encerrar("concluida", null);
        var consumo = Assert.Single(DiarioAnaliseChatGpt.Listar(pasta)).Consumo;
        Assert.Equal(2, consumo.TurnosMedidos);
        Assert.Equal(6, consumo.Cache);
        Assert.Equal(9, consumo.UsoDaSessao().Usada5h);
        Assert.Equal(60, consumo.UsoDaSessao().Entrada);
        Assert.Equal(20, consumo.UsoDaSessao().CacheLido);
        Assert.Equal(8, consumo.UsoDaSessao().Saida);
        Assert.Contains("Maior leitura 9%", consumo.Texto());
        Assert.Contains("Semana · sem leitura registrada", consumo.Texto());
    }

    [Fact]
    public void linha_gigante_da_sessao_entra_no_log_dentro_do_limite()
    {
        using var t = Ambiente.PastaDeTeste("diario-limite-linha");
        using (var diario = new DiarioAnaliseChatGpt(t, "0001-2099", _ => { }))
        {
            diario.Linha(JsonSerializer.Serialize(new { type = "item.completed", item = new { command = "type matriz.json", aggregated_output = new string('m', 2_000_000) } }), false);
            diario.Linha(new string('e', 300_000), true);
        }
        var log = Ler(t);
        Assert.Equal(2, log.Count);
        Assert.All(log, l => Assert.True(l.Detalhe.Length <= DiarioAnaliseChatGpt.LimiteDetalhe + 200));
        Assert.Contains("type matriz.json", log[0].Detalhe);
    }

    [Fact]
    public void log_cheio_guarda_o_aviso_as_etapas_e_o_fim()
    {
        using var t = Ambiente.PastaDeTeste("diario-limite-arquivo");
        using (var diario = new DiarioAnaliseChatGpt(t, "0001-2099", _ => { }) { LimiteLogBytes = 4_000 })
        {
            for (var i = 0; i < 200; i++) diario.Registrar("stdout", "linha " + i, new string('d', 100));
            diario.Registrar("etapa", "Conferindo o relatório.", "salvar_relatorio");
            diario.Encerrar("concluida", null);
        }
        var log = Ler(t);
        Assert.Single(log, l => l.Titulo == "Log truncado");
        Assert.True(log.Count(l => l.Tipo == "stdout") < 40);
        Assert.Equal("etapa", log[^2].Tipo);
        Assert.Equal("fim", log[^1].Tipo);
        Assert.True(new FileInfo(Directory.GetFiles(Path.Combine(t, DiarioAnaliseChatGpt.Pasta), "*.eventos.jsonl").Single()).Length < 6_000);
    }
}
