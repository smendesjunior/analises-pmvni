using System.Text.Json.Nodes;
using Pmvni.Agentes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public class ModelosInstaladosTestes
{
    [Fact]
    public void Troca_sem_padrao_e_sem_nivel_equivalente_nao_adivinha_o_esforco()
    {
        var perfil = new PerfilDoPlugin("gpt-7-sol", "ultra");
        Assert.Throws<InvalidDataException>(() => ModelosInstalados.Ajustar(perfil,
            [new("gpt-6.1-sol", "Sol", ["low", "medium"], null)]));
        Assert.Throws<InvalidDataException>(() => ModelosInstalados.Ajustar(perfil,
            [new("gpt-6.1-sol", "Sol", [], null)]));
        Assert.Equal(perfil, ModelosInstalados.Ajustar(perfil,
            [new(perfil.Modelo, "Sol", ["low", "ultra"], "low")]));
    }

    [Fact]
    public void Argumentos_do_coordenador_respeitam_o_nivel_do_modelo_efetivo()
    {
        using var t = Ambiente.PastaDeTeste("nivel-coordenador");
        File.WriteAllText(Path.Combine(t, "models_cache.json"), """
            {"models":[{"slug":"gpt-7-terra","supported_reasoning_levels":[{"effort":"low"}]}]}
            """);
        var args = OrquestradorAnalise.ArgumentosDoCoordenador(Provedor.ChatGpt, "", "",
            new Pecas(null, null) { CodexHome = t }, "resposta");
        Assert.Contains("model=\"gpt-7-terra\"", args);
        Assert.Contains("model_reasoning_effort=\"low\"", args);
    }

    [Fact]
    public void Perfis_consideram_os_niveis_da_rota_e_informam_alteracoes()
    {
        using var t = Ambiente.PastaDeTeste("niveis-rota");
        File.WriteAllText(Path.Combine(t, "models_cache.json"), """
            [ {"slug":"gpt-6.1-sol","supported_reasoning_levels":[{"effort":"low"},{"effort":"medium"}],"default_reasoning_level":"low"} ]
            """);
        var plano = Path.Combine(t, "grupos.json");
        File.WriteAllText(plano, """[{"modelo":"gpt-7-sol","esforco":"ultra"},{"modelo":"gpt-6.1-sol","esforco":"high"},{"modelo":"gpt-6.1-sol","esforco":"medium"}]""");
        var avisos = new List<string>();
        PerfisDoPlugin.AjustarAoCodexInstalado(t, ModelosInstalados.CatalogoDaRota(null, t, null), avisos.Add);
        var grupos = JsonNode.Parse(File.ReadAllText(plano))!.AsArray();
        Assert.All(grupos, g => Assert.Equal("gpt-6.1-sol", g!["modelo"]!.ToString()));
        Assert.Equal(new[] { "low", "low", "medium" }, grupos.Select(g => g!["esforco"]!.ToString()));
        Assert.Equal(2, avisos.Count);
    }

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
            PerfisDoPlugin.AjustarAoCodexInstalado(refs,
                [new("gpt-5.6-sol", "Sol", ["high"], null), new("gpt-5.6-terra", "Terra", ["medium"], null)]);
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
