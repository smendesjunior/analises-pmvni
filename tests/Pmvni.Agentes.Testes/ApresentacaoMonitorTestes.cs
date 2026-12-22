using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class ApresentacaoMonitorTestes
{
    const string Execucao = "ensaio-forma";
    static string Hash(string s) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    static void Gravar(string pasta, string nome, object obj) =>
        File.WriteAllText(Path.Combine(pasta, nome), JsonSerializer.Serialize(obj));
    static JsonObject Ler(string pasta, string nome) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(pasta, nome)))!.AsObject();
    static MonitorAnaliseChatGpt Monitor(string pasta) => OrquestradorAnalise.LerMonitorChatGpt(pasta, []);
    static JsonObject Preparar(string pasta, bool legado = false)
    {
        string[] ids = ["I1", "I2", "I3"];
        File.WriteAllText(Path.Combine(pasta, "id-execucao.txt"), Execucao);
        Gravar(pasta, "dados.json", new { itens = ids.Select(id => new { id, situacao = "ATENDE",
            verificacao = id == "I1" ? "O  quadro indica a altura" : "Outra linha" }) });
        string atual = Hash(File.ReadAllText(Path.Combine(pasta, "dados.json")));
        string anterior = Hash("versao do ensaio");
        Gravar(pasta, "matriz-evidencias.json", new { id_execucao = Execucao, grupos = Array.Empty<object>() });
        var provas = ids.Select(id => new { id, auditado = true, evidencia = "Fonte " + id }).ToArray();
        Gravar(pasta, "conferencia.json", new { id_execucao = Execucao, itens = provas });
        Gravar(pasta, "auditoria-final.json", new { id_execucao = Execucao, situacao = "pendente", itens = provas });
        var baseItens = ids.ToDictionary(id => id, Hash);
        var evidencias = ids.ToDictionary(id => id, id => Hash("Fonte " + id));
        var inicio = JsonSerializer.SerializeToNode(new { id_execucao = Execucao, dados_sha256 = anterior,
            blocos = new { }, itens = baseItens, itens_forma = baseItens, provas = evidencias })!.AsObject();
        if (legado) { inicio.Remove("itens_forma"); inicio.Remove("provas"); }
        Gravar(pasta, "marcos.json", new { marcos = inicio });
        var brutos = ids.ToDictionary(id => id, id => id == "I1" ? Hash("O  quadro") : Hash(id));
        var marcos = new { id_execucao = Execucao, dados_sha256 = atual, blocos = new { },
            itens = brutos, itens_forma = baseItens, provas = evidencias };
        return JsonSerializer.SerializeToNode(new { id_execucao = Execucao, marcos,
            versao = new { dados_sha256 = atual, comparada = true, alterados = Array.Empty<string>(),
                somente_forma = new[] { "I1" }, provas_alteradas = Array.Empty<string>() } })!.AsObject();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Espaco_entre_palavras_preserva_provas_sem_fechar(bool legado)
    {
        using var pasta = Ambiente.PastaDeTeste("forma");
        var resultado = Preparar(pasta, legado);
        OrquestradorAnalise.RegistrarReferenciasDoMonitor(pasta, Execucao, resultado);
        var m = Monitor(pasta);
        Assert.Equal(3, m.Auditoria.Feitos);
        Assert.False(m.CoberturaConfirmada);
        Assert.False(m.Revisao.Integral);
        var a = Ler(pasta, "auditoria-final.json");
        a["itens"]![0]!["evidencia"] = "Outra fonte";
        Gravar(pasta, "auditoria-final.json", a);
        Assert.Equal(2, Monitor(pasta).Auditoria.Feitos);
    }

    [Theory]
    [InlineData("outro")]
    [InlineData("duplicado")]
    [InlineData("referencia")]
    [InlineData("prova")]
    [InlineData("tipo")]
    [InlineData("conflito")]
    public void Formato_nao_autoriza_remocao_inconsistente_de_pendencias(string falha)
    {
        using var pasta = Ambiente.PastaDeTeste("forma-erro");
        var r = Preparar(pasta);
        var v = r["versao"]!;
        switch(falha)
        {
            case "outro": v["somente_forma"]![0] = "I4"; break;
            case "duplicado": v["somente_forma"]!.AsArray().Add("I1"); break;
            case "referencia": r["marcos"]!["itens_forma"]!["I1"] = Hash("Outra medida"); break;
            case "prova": r["marcos"]!["provas"]!["I1"] = Hash("Outra fonte"); break;
            case "tipo": v["somente_forma"] = "I1"; break;
            case "conflito": v["provas_alteradas"]!.AsArray().Add("I1"); break;
        }
        OrquestradorAnalise.RegistrarReferenciasDoMonitor(pasta, Execucao, r);
        Assert.True(Monitor(pasta).Auditoria.Feitos < 3);
    }

    [Fact]
    public void Contagem_da_versao_anterior_exige_recibo_atual_e_sempre_aguarda_fechamento()
    {
        using var pasta = Ambiente.PastaDeTeste("forma-retomada");
        var r = Preparar(pasta);
        var a = Ler(pasta, "auditoria-final.json");
        a["situacao"] = "concluida";
        a["revisao_integral"] = new JsonObject { ["id_execucao"] = Execucao, ["situacao"] = "concluida",
            ["dados_sha256"] = Hash("versao do ensaio") };
        Gravar(pasta, "auditoria-final.json", a);
        Assert.Equal(0, Monitor(pasta).Auditoria.Feitos);
        OrquestradorAnalise.RegistrarReferenciasDoMonitor(pasta, Execucao, r);
        var m = Monitor(pasta);
        Assert.Equal(3, m.Auditoria.Feitos);
        Assert.True(m.Revisao.VersaoDivergente);
        Assert.False(m.Revisao.Integral);
        Assert.False(m.Auditoria.Concluida);
        Assert.False(m.CoberturaConfirmada);
        Assert.Null(m.Resultados);
        a["revisao_integral"]!["dados_sha256"] = Hash("versao ainda mais antiga");
        Gravar(pasta, "auditoria-final.json", a);
        Assert.Equal(0, Monitor(pasta).Auditoria.Feitos);
        a["revisao_integral"]!["dados_sha256"] = Hash("versao do ensaio");
        Gravar(pasta, "auditoria-final.json", a);
        File.AppendAllText(Path.Combine(pasta,"dados.json"), "\n");
        Assert.Equal(0, Monitor(pasta).Auditoria.Feitos);
    }

    [Fact]
    public void Comprovante_de_apresentacao_nao_pode_ser_reutilizado_com_outra_redacao()
    {
        using var pasta = Ambiente.PastaDeTeste("forma-sem-reuso");
        var r = Preparar(pasta);
        OrquestradorAnalise.RegistrarReferenciasDoMonitor(pasta, Execucao, r);
        Assert.Equal(3, Monitor(pasta).Auditoria.Feitos);
        var nome = Path.Combine("monitor-editor","referencias-do-lote.json");
        var registro = Ler(pasta, nome);
        registro["itens"]!["I1"] = Hash("Outra redação");
        Gravar(pasta, nome, registro);
        Assert.Equal(2, Monitor(pasta).Auditoria.Feitos);
    }

    [Fact]
    public void Alteracao_simultanea_da_prova_exige_lote_dos_bytes_atuais()
    {
        using var pasta = Ambiente.PastaDeTeste("forma-lote");
        var r = Preparar(pasta);
        r["versao"]!["somente_forma"] = new JsonArray();
        r["versao"]!["alterados"] = new JsonArray("I1");
        r["versao"]!["provas_alteradas"] = new JsonArray("I1");
        r["marcos"]!["provas"]!["I1"] = Hash("Ajuste na prova");
        OrquestradorAnalise.RegistrarReferenciasDoMonitor(pasta, Execucao, r);
        Assert.Equal(2, Monitor(pasta).Auditoria.Feitos);
        var atual = r["marcos"]!["dados_sha256"]!.ToString();
        var itens = new[] { new[] { "I1", r["marcos"]!["itens"]!["I1"]!.ToString() } };
        var assinatura = Hash(JsonSerializer.Serialize(new object[] { Execucao, atual, itens }));
        var a = Ler(pasta, "auditoria-final.json");
        a["lotes"] = JsonSerializer.SerializeToNode(new[] {new {ids = new[] {"I1"},
            dados_sha256 = Hash("Anterior"), referencia_sha256 = assinatura}});
        Gravar(pasta, "auditoria-final.json", a);
        Assert.Equal(2, Monitor(pasta).Auditoria.Feitos);
        a["lotes"]![0]!["dados_sha256"] = atual;
        Gravar(pasta, "auditoria-final.json", a);
        Assert.Equal(3, Monitor(pasta).Auditoria.Feitos);
        Assert.False(Monitor(pasta).CoberturaConfirmada);
    }
}
