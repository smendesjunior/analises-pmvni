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
