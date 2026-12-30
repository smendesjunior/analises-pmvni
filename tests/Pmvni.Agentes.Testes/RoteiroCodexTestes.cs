using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class RoteiroCodexTestes
{
    const string Parcial = """
        {"type":"item.updated","item":{"type":"todo_list","items":[
          {"text":"[01] Preparar","completed":true},{"text":"[02] Conferir","completed":false},
          {"text":"[02] Inventariar","completed":false}]}}
        """;

    static PlanoCodex? Ler(string texto) => PlanoCodex.Ler(JsonNode.Parse(texto)!.AsObject());

    [Fact]
    public void Le_o_plano_do_cli_e_reserva_a_entrega_ao_editor()
    {
        var plano = Ler(Parcial)!;
        Assert.Equal(["completed", "in_progress", "pending"], plano.Passos.Select(p => p.Estado).ToArray());
        var roteiro = new RoteiroCodex(new());
        var monitor = MonitorAnaliseChatGpt.Aguardando with { Roteiro = roteiro };
        Assert.True(roteiro.Atualizar(RoteiroCodex.Coordenador, plano));
        Assert.False(roteiro.Atualizar(RoteiroCodex.Coordenador, Ler(Parcial)!));
        Assert.Equal("Conferir", roteiro.Ativo);
        Assert.Equal(29.4, monitor.PercentualDoFluxo(true, false, Provedor.ChatGpt)!.Value, 6);
        Assert.Null(monitor.PercentualDoFluxo(true, false, Provedor.Claude));
        Assert.True(roteiro.Atualizar(RoteiroCodex.Coordenador, Ler(Parcial.Replace("false", "true"))!));
        Assert.Equal(98, monitor.PercentualDoFluxo(true, false, Provedor.ChatGpt));
        Assert.Equal(100, monitor.PercentualDoFluxo(true, true, Provedor.ChatGpt));
    }

    [Fact]
    public void Reconhece_chamada_e_atualizacao_sem_codigos_e_rejeita_planos_invalidos()
    {
        var plano = Ler("""{"method":"turn/plan/updated","params":{"plan":[{"step":"Ler","status":"completed"},{"step":"Revisar","status":"inProgress"}]}}""")!;
        Assert.Equal(.5, plano.Fracao);
        var args = new JsonObject { ["plan"] = JsonNode.Parse("""[{"step":"Concluir","status":"pending"}]""") };
        var chamada = new JsonObject { ["type"] = "function_call", ["name"] = "update_plan", ["arguments"] = args.ToJsonString() };
        Assert.Equal("Concluir", PlanoCodex.Ler(chamada)!.Passos.Single().Texto);
        chamada["arguments"] = "{";
        Assert.Null(PlanoCodex.Ler(chamada));
        Assert.Null(Ler("""{"type":"function_call","name":"update_plan","arguments":{"plan":[{"step":"a","status":"in_progress"},{"step":"b","status":"in_progress"}]}}"""));
        Assert.Null(Ler("""{"type":"item.completed","item":{"type":"agent_message","items":[]}}"""));
    }

    [Fact]
    public void Fila_em_paralelo_limita_cada_grupo_as_suas_verificacoes()
    {
        var roteiro = new RoteiroCodex(new());
        var monitor = new MonitorAnaliseChatGpt([
            new(new(1, "teste", "medium"), [new(1, "Primeiro", [1])], false),
            new(new(2, "teste", "medium"), [new(2, "Segundo", [2, 3])], false)], null, null) { Roteiro = roteiro };
        roteiro.Atualizar("grupo-01", Ler(Parcial.Replace("false", "true"))!);
        roteiro.Atualizar("grupo-02", Ler(Parcial)!);
        Assert.Equal((1 + 2 * .30) / 3, roteiro.FracaoGrupos(monitor), 6);
        Assert.Equal(10 + 70 * (1 + 2 * .30) / 3, monitor.PercentualDoFluxo(true, false, Provedor.ChatGpt)!.Value, 6);
        Assert.Null(roteiro.Percentual(monitor with { Rodadas = [monitor.Rodadas[0] with { Reaberta = true }] }, true));
    }

    [Fact]
    public void Diario_recupera_o_ultimo_plano_valido_sem_expor_o_texto_reservado()
    {
        using var pasta = Ambiente.PastaDeTeste("roteiro");
        using (var diario = new DiarioAnaliseChatGpt(pasta.Caminho, "fictício", _ => { }))
        {
            diario.Linha(Parcial, false, "sessao", true, "grupo-01");
            diario.Linha(Parcial, false, "sessao", true, "grupo-01");
            diario.Linha("""{"type":"item.updated","item":{"type":"todo_list","items":[null]}}""", false, "sessao", true, "grupo-01");
        }
        var item = Assert.Single(DiarioAnaliseChatGpt.Listar(Path.Combine(pasta.Caminho, DiarioAnaliseChatGpt.Pasta)));
        var roteiro = item.Consumo.Roteiro!;
        Assert.Equal("Passo 2", roteiro.Ativo);
        Assert.Equal(.30, roteiro.Planos["grupo-01"].Fracao, 6);
        Assert.DoesNotContain("Inventariar", File.ReadAllText(item.Arquivo));
        var log = File.ReadAllLines(DiarioAnaliseChatGpt.LogDe(item.Arquivo));
        Assert.Single(log, linha => linha.Contains("\"roteiro\""));
        Assert.DoesNotContain(log, linha => linha.Contains("Inventariar"));
    }
}
