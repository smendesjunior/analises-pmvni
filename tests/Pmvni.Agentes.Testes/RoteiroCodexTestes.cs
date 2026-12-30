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
    public void Nova_sessao_preserva_avanco_do_mesmo_grupo_sem_confirmar_o_grupo()
    {
        var roteiro = new RoteiroCodex(new());
        var monitor = new MonitorAnaliseChatGpt([
            new(new(5, "teste", "medium"), [new(5, "Teste", [1, 2])], false)], null, null) { Roteiro = roteiro };
        var inicio = Ler(Parcial.Replace("true", "false"))!;
        roteiro.Atualizar("grupo-05", Ler(Parcial)!);
        var anterior = roteiro.Percentual(monitor, true);
        roteiro.Atualizar("grupo-05", inicio);
        Assert.Equal(0, roteiro.Planos["grupo-05"].Fracao);
        Assert.Equal(inicio.Passos, roteiro.Planos["grupo-05"].Passos);
        Assert.Equal(anterior, roteiro.Percentual(monitor, true));
        Assert.Equal(0, monitor.VerificacoesConcluidas);
        Assert.Null(roteiro.Percentual(monitor with { Rodadas = [monitor.Rodadas[0] with { Ambigua = true }] }, true));
        roteiro.Atualizar("grupo-05", Ler(Parcial.Replace("false", "true"))!);
        Assert.True(roteiro.Percentual(monitor, true) > anterior);
        roteiro.Atualizar("capa", Ler(Parcial.Replace("false", "true"))!);
        var comCapa = roteiro.Percentual(monitor, true);
        roteiro.Atualizar("grafica", inicio);
        Assert.Equal(comCapa, roteiro.Percentual(monitor, true));
        var outra = new RoteiroCodex(new());
        outra.Atualizar("grupo-05", inicio);
        Assert.Equal(0, outra.FracaoGrupos(monitor));
    }

    [Fact]
    public void Um_lote_da_auditoria_nao_recebe_o_peso_de_toda_a_revisao()
    {
        var roteiro = new RoteiroCodex(new());
        var monitor = new MonitorAnaliseChatGpt([
            new(new(1, "teste", "medium"), [new(1, "Grupo", Enumerable.Range(1, 28).ToArray())], true)],
            null, null) { Roteiro = roteiro, Auditoria = new(3, 29, false) };
        roteiro.Atualizar(RoteiroCodex.Auditoria, Ler(Parcial.Replace("false", "true"))!);
        Assert.Equal(4d / 66, roteiro.FracaoRevisao(monitor), 6);
        roteiro.Atualizar(RoteiroCodex.Auditoria, Ler(Parcial)!);
        Assert.Equal(7d / 66, roteiro.FracaoRevisao(monitor with { Auditoria = new(6, 29, false) }), 6);
        Assert.InRange(roteiro.Percentual(monitor, true)!.Value, 90, 91);
        Assert.False(monitor.CoberturaConfirmada);
    }

    [Fact]
    public void Diario_preserva_a_fracao_ao_trocar_o_plano_sem_reutilizar_os_passos()
    {
        using var pasta = Ambiente.PastaDeTeste("roteiro");
        using (var diario = new DiarioAnaliseChatGpt(pasta.Caminho, "fictício", _ => { }))
        {
            diario.Linha(Parcial, false, "sessao", true, "grupo-05");
            diario.Linha(Parcial.Replace("true", "false"), false, "outra", true, "grupo-05");
        }
        var item = Assert.Single(DiarioAnaliseChatGpt.Listar(Path.Combine(pasta.Caminho, DiarioAnaliseChatGpt.Pasta)));
        var plano = item.Consumo.Roteiro!.Planos["grupo-05"];
        Assert.Equal(.30, plano.FracaoExibida, 6);
        Assert.Equal(0, plano.Fracao);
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
