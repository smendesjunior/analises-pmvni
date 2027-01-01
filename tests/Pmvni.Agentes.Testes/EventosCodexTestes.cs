using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>Eventos <c>--json</c> do Codex viram linhas legíveis (desenho §12.4); o que não é conhecido não aparece.</summary>
public class EventosCodexTestes
{
    static string Item(string json) => "{\"type\":\"item.completed\",\"item\":" + json + "}";

    public static IEnumerable<object?[]> Eventos()
    {
        yield return new object?[] { "{\"type\":\"thread.started\",\"thread_id\":\"abc\"}", null };
        yield return new object?[] { "{\"type\":\"turn.started\"}", null };
        yield return new object?[] { "{\"type\":\"turn.completed\",\"usage\":{\"input_tokens\":1}}", null };
        yield return new object?[] { Item("{\"id\":\"i1\",\"type\":\"agent_message\",\"text\":\"Lendo o processo\"}"), "Mensagem: Lendo o processo" };
        yield return new object?[] { Item("{\"type\":\"command_execution\",\"command\":\"python conferir.py\",\"status\":\"completed\"}"), "Ação: executando a etapa conferir" };
        yield return new object?[] { Item("{\"type\":\"file_change\",\"changes\":[{\"path\":\"a\",\"kind\":\"add\"},{\"path\":\"b\",\"kind\":\"update\"}]}"), "Sem confirmação · alteração de arquivos" };
        yield return new object?[] { Item("{\"type\":\"file_change\",\"changes\":[]}"), "Sem confirmação · alteração de arquivos" };
        yield return new object?[] { Item("{\"type\":\"mcp_tool_call\",\"server\":\"kit\",\"tool\":\"buscar\"}"), "Sem confirmação · MCP · buscar" };
        yield return new object?[] { Item("{\"type\":\"reasoning\",\"text\":\"pensando\"}"), null };
        yield return new object?[] { "{\"type\":\"item.started\",\"item\":{\"type\":\"command_execution\",\"command\":\"x\"}}", null };
        yield return new object?[] { "{\"type\":\"error\",\"message\":\"sem rede\"}", "Erro: sem rede" };
        yield return new object?[] { "{\"type\":\"turn.failed\",\"error\":{\"message\":\"cota esgotada\"}}", "Erro: cota esgotada" };
        yield return new object?[] { "texto solto", "texto solto" };
        yield return new object?[] { "{ json quebrado", "{ json quebrado" };
        yield return new object?[] { "42", "42" };                     // JSON que não é objeto: aparece como veio
        yield return new object?[] { "", null };
        yield return new object?[] { "   ", null };
        yield return new object?[] { "{\"sem_tipo\":true}", null };    // objeto desconhecido
        yield return new object?[] { Item("{\"type\":\"agent_message\"}"), null };    // sem texto: tolerante, nada a mostrar
        yield return new object?[] { Item("{\"type\":\"mcp_tool_call\",\"tool\":\"so_ferramenta\"}"), "Sem confirmação · MCP · so_ferramenta" };
    }

    [Theory]
    [InlineData("""{"type":"mcp_tool_call","status":"completed","result":null}""", "Sem confirmação")]
    [InlineData("""{"type":"mcp_tool_call","status":"completed","result":{}}""", "Sem confirmação")]
    [InlineData("""{"type":"mcp_tool_call","status":"completed","result":{"content":[{}]}}""", "Sem confirmação")]
    [InlineData("""{"type":"mcp_tool_call","status":"failed","result":{"content":[1]}}""", "Falha")]
    [InlineData("""{"type":"mcp_tool_call","status":"completed","result":{"isError":true,"content":[1]}}""", "Falha")]
    [InlineData("""{"type":"mcp_tool_call","status":"completed","error":"x","result":{"content":[1]}}""", "Falha")]
    [InlineData("""{"type":"mcp_tool_call","status":"completed","result":{"content":[{"text":"ok"}]}}""", "Ação concluída")]
    [InlineData("""{"type":"file_change","status":"declined","changes":[]}""", "Recusa")]
    [InlineData("""{"type":"file_change","status":"completed","changes":[]}""", "Sem confirmação")]
    [InlineData("""{"type":"file_change","status":"failed","changes":[{}]}""", "Falha")]
    [InlineData("""{"type":"file_change","status":"completed","changes":[{"kind":"update","path":"A"}]}""", "Ação concluída")]
    public void Situacao_da_ferramenta_exige_confirmacao(string item, string inicio)
    {
        Assert.StartsWith(inicio, EventosCodex.Linha(Item(item)));
        Assert.StartsWith("Tentativa", EventosCodex.Linha(Item(item).Replace("item.completed", "item.started")));
    }

    [Theory]
    [MemberData(nameof(Eventos))]
    public void eventos_do_codex_viram_linhas(string jsonl, string? esperado) => Assert.Equal(esperado, EventosCodex.Linha(jsonl));

    [Fact]
    public void linha_de_5000_caracteres_vira_2000()
    {
        var solta = EventosCodex.Linha(new string('x', 5000));
        Assert.Equal(2000, solta!.Length);
        var mensagem = EventosCodex.Linha(Item("{\"type\":\"agent_message\",\"text\":\"" + new string('y', 5000) + "\"}"));
        Assert.Equal(2000, mensagem!.Length);
        Assert.StartsWith("Mensagem: yyy", mensagem);
    }

    [Fact]
    public void texto_com_quebra_de_linha_fica_numa_linha_so()
    {
        var m = EventosCodex.Linha(Item("{\"type\":\"agent_message\",\"text\":\"a\\nb\\r\\nc\"}"));
        Assert.Equal("Mensagem: a b c", m);
    }
}
