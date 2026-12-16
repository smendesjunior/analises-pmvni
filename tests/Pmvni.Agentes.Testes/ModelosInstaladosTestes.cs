using System.Text.Json.Nodes;
using Pmvni.Agentes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public class ModelosInstaladosTestes
{
    [Fact]
    public void Catalogo_local_parcial_preserva_modelos_validos_em_ordem()
    {
        using var t = Ambiente.PastaDeTeste("cache-modelos-parcial");
        var arquivo = Path.Combine(t, "models_cache.json");
        Assert.Empty(ModelosInstalados.Codex(t));
        const string lista = """[null,{"slug":"modelo-a"},{"slug":5},"incompleto",{"slug":"modelo-b"}]""";
        File.WriteAllText(arquivo, """{"models":""" + lista + "}");
        Assert.Equal(new[] { "modelo-a", "modelo-b" }, ModelosInstalados.DaRota(null, t, null));
        Assert.Equal(new[] { "modelo-a", "modelo-b" }, ModelosInstalados.Slugs(lista));
        File.WriteAllText(arquivo, "false");
        Assert.Empty(ModelosInstalados.Codex(t));
        File.WriteAllText(arquivo, "{");
        Assert.Empty(ModelosInstalados.Codex(t));
    }

    [Fact]
    public void MaisNovoDaFamiliaPeloNumeroDaVersao()
    {
        string[] slugs = ["gpt-5.6-sol", "gpt-5.6-terra", "gpt-5.10-terra", "gpt-5.5", "codex-auto-review"];
        Assert.Equal("gpt-5.10-terra", ModelosInstalados.MaisNovo(slugs, "terra"));
        Assert.Equal("gpt-5.6-sol", ModelosInstalados.MaisNovo(slugs, "sol"));
        Assert.Null(ModelosInstalados.MaisNovo(slugs, "luna"));
        Assert.Equal("terra", ModelosInstalados.FamiliaDe("gpt-6.1-terra"));
    }

    [Fact]
    public void PerfisDesconhecidosViramOInstaladoDaMesmaFamilia()
    {
        var refs = Directory.CreateTempSubdirectory("pmvni-modelos-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(refs, "grupos.json"),
                """[{"id":1,"modelo":"gpt-6.1-terra","esforco":"medium"},{"id":2,"modelo":"gpt-5.6-sol","esforco":"high"},{"id":3,"modelo":"gpt-9-astra","esforco":"low"}]""");
            File.WriteAllText(Path.Combine(refs, "perfil-auditoria.json"), """{"modelo":"gpt-6.2-sol","esforco":"high"}""");
            PerfisDoPlugin.AjustarAoCodexInstalado(refs, ["gpt-5.6-sol", "gpt-5.6-terra"]);
            var grupos = JsonNode.Parse(File.ReadAllText(Path.Combine(refs, "grupos.json")))!.AsArray();
            Assert.Equal("gpt-5.6-terra", grupos[0]!["modelo"]!.GetValue<string>());
            Assert.Equal("gpt-5.6-sol", grupos[1]!["modelo"]!.GetValue<string>());
            Assert.Equal("gpt-9-astra", grupos[2]!["modelo"]!.GetValue<string>()); // família ausente: fica
            Assert.Equal("gpt-5.6-sol", JsonNode.Parse(File.ReadAllText(Path.Combine(refs, "perfil-auditoria.json")))!["modelo"]!.GetValue<string>());
        }
        finally { Directory.Delete(refs, true); }
    }

    [Fact]
    public void SlugsDaRespostaDoCodexDebugModels()
    {
        // 2026-11-30: a lista vem de "codex debug models" pela rota da análise; pode haver texto antes do JSON.
        var lidos = ModelosInstalados.Slugs("aviso qualquer\n{\"models\":[{\"slug\":\"gpt-6.2-sol\"},{\"slug\":\"gpt-6.1-terra\"},{\"slug\":\"gpt-5.6-terra\"}]}");
        Assert.Equal(["gpt-6.2-sol", "gpt-6.1-terra", "gpt-5.6-terra"], lidos);
        Assert.Equal("gpt-6.1-terra", ModelosInstalados.MaisNovo(lidos, "terra"));
        Assert.Empty(ModelosInstalados.Slugs("sem json"));
    }

    [Theory]
    [InlineData("[WARN] aviso\r\n{\"models\":[{\"slug\":\"gpt-6.2-terra\"}]}")]
    [InlineData("[INFO] aguarde\n[WARN] aviso\n[\n{\"slug\":\"gpt-6.2-terra\"}\n]")]
    public void AvisosComColchetesNaoEscondemCatalogo(string saida)
    {
        Assert.Equal("gpt-6.2-terra", Assert.Single(ModelosInstalados.Slugs(saida)));
        Assert.Empty(ModelosInstalados.Slugs("[WARN] sem catálogo"));
    }
}
