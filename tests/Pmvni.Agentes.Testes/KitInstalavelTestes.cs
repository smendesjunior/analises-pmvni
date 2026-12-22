using Xunit;

namespace Pmvni.Agentes.Testes;

public class KitInstalavelTestes
{
    [Fact]
    public void kit_instalavel_fornece_somente_o_plugin_chatgpt_com_gerador_proprio()
    {
        var plugins = Path.Combine(Ambiente.RaizKit, "01 - PLUGINS", "plugins");
        // 2026-11-28: o kit publica os dois plugins da análise (analise-chatgpt e analise-claude); 2026-12-06: e os dois do comparativo de
        // projetos (comparativo-chatgpt e comparativo-claude); 2026-12-11: e o analise-antigravity; 2026-12-21: e o comparativo-antigravity.
        // Nenhum outro.
        Assert.Equal(["analise-antigravity", "analise-chatgpt", "analise-claude", "comparativo-antigravity", "comparativo-chatgpt", "comparativo-claude"],
            Directory.GetDirectories(plugins).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        var plugin = Path.Combine(plugins, "analise-chatgpt");
        foreach (var manifesto in new[] { "plugin.json", Path.Combine(".codex-plugin", "plugin.json") })
        {
            var dados = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(plugin, manifesto)))!;
            Assert.True(Version.TryParse(dados["version"]?.ToString(), out _));
        }
        var skill = Path.Combine(plugin, "skills", "analise-chatgpt");
        Assert.True(File.Exists(Path.Combine(skill, "scripts", "gerar-rpmvni.mjs")));
        Assert.Empty(Directory.GetFiles(plugin, "*.py", SearchOption.AllDirectories));
        Assert.False(Directory.Exists(Path.Combine(skill, "scripts", "rotas")));
    }

    [Fact]
    public void plugin_define_os_quinze_grupos_e_cobre_as_vinte_e_oito_secoes()
    {
        var arquivo = Path.Combine(Ambiente.RaizKit, "01 - PLUGINS", "plugins", "analise-chatgpt", "skills", "analise-chatgpt", "references", "grupos.json");
        var grupos = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(arquivo))!.AsArray();
        Assert.Equal(Enumerable.Range(1, 15), grupos.Select(g => (int)g!["id"]!));
        Assert.Equal(Enumerable.Range(1, 28), grupos.SelectMany(g => g!["secoes"]!.AsArray()).Select(s => (int)s!).Distinct().Order());
    }
}
