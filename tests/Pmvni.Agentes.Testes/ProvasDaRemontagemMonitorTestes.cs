using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class ProvasDaRemontagemMonitorTestes
{
    const string Execucao = "ensaio";
    static string Hash(byte[] conteudo) => Convert.ToHexStringLower(SHA256.HashData(conteudo));
    static void Gravar(string pasta, string arquivo, object conteudo) =>
        File.WriteAllText(Path.Combine(pasta, arquivo), JsonSerializer.Serialize(conteudo));
    static JsonObject Ler(string pasta, string arquivo) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(pasta, arquivo)))!.AsObject();
    static MonitorAnaliseChatGpt Monitor(string pasta) => OrquestradorAnalise.LerMonitorChatGpt(pasta, []);

    static JsonObject Preparar(string pasta, bool envelopada = true)
    {
        File.WriteAllText(Path.Combine(pasta, "id-execucao.txt"), Execucao);
        var ids = Enumerable.Range(1, 33).Select(i => $"I-{i}").ToArray();
        Gravar(pasta, "dados.json", new { itens = ids.Select(id => new { id, situacao = "ATENDE" }) });
        var hash = Hash(File.ReadAllBytes(Path.Combine(pasta, "dados.json")));
        var selo = new { id_execucao = Execucao, dados_sha256 = hash, situacao = "concluida" };
        Gravar(pasta, "matriz-evidencias.json", new { id_execucao = Execucao,
            grupos = new[] { new { id = 1, achados = new[] { new { id = ids[0], fato = "Fonte de teste" } } } } });
        Gravar(pasta, "conferencia.json", new { id_execucao = Execucao, revisao_integral = selo,
            auditoria = new { id_execucao = Execucao, situacao = "concluida" },
            grupos = Enumerable.Range(1, 15).Select(id => new { id, id_execucao = Execucao }),
            itens = ids.Select(id => new { id, grupo = 1, secao = 1, recorte = "Folha de teste" }) });
        Gravar(pasta, "prioridades.json", new Dictionary<string, int> { [ids[18]] = 1 });
        object Marcos(bool anterior) => new
        {
            id_execucao = Execucao, dados_sha256 = hash, blocos = new { },
            itens = ids.ToDictionary(id => id, id => Hash(Encoding.UTF8.GetBytes(
                anterior && ids.Take(16).Contains(id) ? "anterior" + id : id)))
        };
        var marcos = Marcos(false);
        var resultado = JsonSerializer.SerializeToNode(new { id_execucao = Execucao, marcos,
            versao = new { dados_sha256 = hash, comparada = true, alterados = ids.Take(16) } })!.AsObject();
        Gravar(pasta, "marcos.json", envelopada ? new { marcos = Marcos(true) } : Marcos(true));
        static object Prova(int numero) => new { numero, evidencia = "Registro de teste", estado = "ANALISADO" };
        Gravar(pasta, "auditoria-final.json", new
        {
            id_execucao = Execucao, situacao = "concluida", revisao_integral = selo,
            itens = ids.Select((id, i) => new { id, auditado = i >= 3, evidencia = "Registro de teste" }),
            section_audit = Enumerable.Range(1, 28).Select(Prova), controles_28 = Enumerable.Range(1, 8).Select(Prova),
            lotes = new[] { Lote(resultado, ids[..15]), Lote(resultado, [ids[15]]) }
        });
        var auditoria = Ler(pasta, "auditoria-final.json");
        auditoria["lotes"]![1]!["dados_sha256"] = new string('a', 64);
        Gravar(pasta, "auditoria-final.json", auditoria);
        OrquestradorAnalise.GravarConferenciaEditor(pasta, Execucao, false, "", "Revisão em curso");
        OrquestradorAnalise.RegistrarReferenciasDoMonitor(pasta, Execucao, resultado);
        return resultado;
    }

    static JsonObject Lote(JsonObject resultado, string[] ids)
    {
        var referencias = resultado["marcos"]!;
        var hash = referencias["dados_sha256"]!.GetValue<string>();
        var array = new object[] { Execucao, hash, ids.Select(id => new[] { id, referencias["itens"]![id]!.GetValue<string>() }) };
        var assinatura = Hash(JsonSerializer.SerializeToUtf8Bytes(array, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        return JsonSerializer.SerializeToNode(new { ids, dados_sha256 = hash, referencia_sha256 = assinatura })!.AsObject();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Remontagem_preserva_itens_inalterados_e_exige_lote_atual_para_os_dezesseis_alterados(bool envelopada)
    {
        using var pasta = Ambiente.PastaDeTeste("marcos-de-ensaio");
        var resultado = Preparar(pasta, envelopada);
        var m = Monitor(pasta);
        Assert.Equal((29, 33, 28, 8), (m.Auditoria.Feitos, m.Auditoria.Total, m.Revisao.Secoes, m.Revisao.Controles));
        Assert.False(m.CoberturaConfirmada);
        var a = Ler(pasta, "auditoria-final.json");
        foreach (var i in a["itens"]!.AsArray()) i!["auditado"] = true;
        Gravar(pasta, "auditoria-final.json", a);
        OrquestradorAnalise.GravarConferenciaEditor(pasta, Execucao, true, resultado["marcos"]!["dados_sha256"]!.ToString(), "");
        Assert.Equal(32, Monitor(pasta).Auditoria.Feitos);
        Assert.False(Monitor(pasta).CoberturaConfirmada);
        a["lotes"]!.AsArray().Add(Lote(resultado, ["I-16"]));
        Gravar(pasta, "auditoria-final.json", a);
        m = Monitor(pasta);
        Assert.Equal(33, m.Auditoria.Feitos);
        Assert.True(m.CoberturaConfirmada);
    }

    [Theory]
    [InlineData("vinculo")]
    [InlineData("achado")]
    [InlineData("prioridade")]
    [InlineData("execucao")]
    [InlineData("referencia")]
    [InlineData("duplicado")]
    public void Mudanca_no_vinculo_ou_no_lote_nao_reaproveita_a_referencia_anterior(string caso)
    {
        using var pasta = Ambiente.PastaDeTeste("vinculo-do-lote");
        Preparar(pasta);
        string nome = caso switch
        {
            "vinculo" => "conferencia.json", "achado" => "matriz-evidencias.json", "prioridade" => "prioridades.json",
            "execucao" => "marcos.json", _ => "auditoria-final.json"
        };
        var o = Ler(pasta, nome);
        switch (caso)
        {
            case "vinculo": o["itens"]![18]!["secao"] = 2; break;
            case "achado": o["grupos"]![0]!["achados"]![0]!["fato"] = "Mudou"; break;
            case "prioridade": o["I-19"] = 2; break;
            case "execucao": o["marcos"]!["id_execucao"] = "outra"; break;
            case "referencia": o["lotes"]![0]!["referencia_sha256"] = new string('b', 64); break;
            case "duplicado": o["lotes"]![0]!["ids"]![2] = "I-1"; break;
        }
        Gravar(pasta, nome, o);
        var m = Monitor(pasta);
        Assert.InRange(m.Auditoria.Feitos, 0, 28);
        Assert.Equal(33, m.Auditoria.Total);
        Assert.False(m.CoberturaConfirmada);
    }
}
