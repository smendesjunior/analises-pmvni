using System.Text.Json;
using Pmvni.Agentes;
using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>2026-12-11: a terceira rota da análise, o plugin analise-antigravity rodado pelo Antigravity CLI (agy, conta Google).</summary>
public class AntigravityTestes
{
    static string Arquivo(string caminho, string conteudo = "x")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        File.WriteAllText(caminho, conteudo);
        return caminho;
    }

    static void Plugin(string raiz, string versao)
    {
        Arquivo(Path.Combine(raiz, "plugin.json"), $"{{\"name\":\"analise-antigravity\",\"version\":\"{versao}\"}}");
        var skill = Path.Combine(raiz, "skills", "analise-antigravity");
        foreach (var a in new[] { "SKILL.md", "references/grupos.json", "scripts/delegar.mjs", "scripts/gerar-rpmvni.mjs" })
            Arquivo(Path.Combine(skill, a));
    }

    [Fact]
    public void o_modelo_do_agy_leva_o_esforco_como_sufixo()
    {
        Assert.Equal("gemini-4-carbon-medium", OrquestradorAnalise.ModeloAgy("gemini-4-carbon", "medium"));
        Assert.Equal("gemini-4-hydrogen-xhigh", OrquestradorAnalise.ModeloAgy("gemini-4-hydrogen", "max"));
        Assert.Equal("gemini-4-neon-low", OrquestradorAnalise.ModeloAgy("gemini-4-neon", "minimal"));
        // Id que já traz o nível não ganha outro.
        Assert.Equal("gemini-4-carbon-high", OrquestradorAnalise.ModeloAgy("gemini-4-carbon-high", "low"));
    }

    [Fact]
    public void o_pedido_vai_ao_agy_como_uma_linha_stream_json()
    {
        var entrada = OrquestradorAnalise.EntradaDoCoordenador(Provedor.Antigravity, "Analise o processo \"0001/2099\".\nSeção 2");
        Assert.EndsWith("\n", entrada, StringComparison.Ordinal);
        Assert.Single(entrada.TrimEnd('\n').Split('\n'));
        using var j = JsonDocument.Parse(entrada);
        Assert.Equal("user", j.RootElement.GetProperty("event").GetString());
        Assert.Equal("Analise o processo \"0001/2099\".\nSeção 2", j.RootElement.GetProperty("message").GetProperty("content").GetString());
        // Codex e Claude Code recebem o texto puro.
        Assert.Equal("oi", OrquestradorAnalise.EntradaDoCoordenador(Provedor.Claude, "oi"));
        Assert.Equal("oi", OrquestradorAnalise.EntradaDoCoordenador(Provedor.ChatGpt, "oi"));
    }

    [Fact]
    public void o_diario_le_a_sessao_o_contexto_e_a_recusa_de_cota_do_agy()
    {
        // Linhas no formato que o agy 1.5.29 grava com --output-format stream-json (conferidas numa sessão real em 2026-12-11).
        using var t = Ambiente.PastaDeTeste("diario-agy");
        using var diario = new DiarioAnaliseChatGpt(t, "0001-2099", _ => { }, Provedor.Antigravity);
        diario.IniciarTentativa();
        diario.Linha("""{"event":"init","conversation_id":"08c9e8fa-ff52-4335-8981-c814b29e55d1","init":{"model":"gemini-4-carbon-medium","cwd":"C:\\x"}}""", false);
        diario.Linha("""{"event":"step_update","step_update":{"conversation_id":"08c9e8fa-ff52-4335-8981-c814b29e55d1","step_index":5,"state":"ACTIVE","step_type":"agent_response","text_delta":"ok"}}""", false);
        diario.Linha("""{"event":"step_update","step_update":{"conversation_id":"08c9e8fa-ff52-4335-8981-c814b29e55d1","step_index":5,"state":"DONE","step_type":"agent_response","usage":{"input_tokens":2928,"output_tokens":97,"thinking_tokens":24,"cache_read_tokens":7840,"total_tokens":3025}}}""", false);
        diario.Linha("""{"event":"result","result":{"conversation_id":"08c9e8fa-ff52-4335-8981-c814b29e55d1","status":"SUCCESS","response":"ok","usage":{"input_tokens":14866,"output_tokens":860,"cache_read_tokens":15225,"total_tokens":15726}}}""", false);
        Assert.Equal("08c9e8fa-ff52-4335-8981-c814b29e55d1", diario.SessaoDaTentativa);
        Assert.True(OrquestradorAnalise.SessaoValida(diario.SessaoDaTentativa));
        Assert.True(diario.ContextoDaTentativa > 0);
        Assert.False(diario.CotaConfirmada);
        diario.Linha("""{"event":"result","result":{"conversation_id":"08c9e8fa-ff52-4335-8981-c814b29e55d1","status":"ERROR","error":"RESOURCE_EXHAUSTED: quota exhausted"}}""", false);
        Assert.True(diario.CotaConfirmada);
    }

    [Fact]
    public void provedor_antigravity_tem_nome_sufixo_e_plugin_proprios()
    {
        Assert.Equal("Antigravity", Provedores.Nome(Provedor.Antigravity));
        Assert.Equal("antigravity", Provedores.Sufixo(Provedor.Antigravity));
        Assert.Equal(Provedor.Antigravity, Provedores.DoSufixo("antigravity"));
        Assert.Equal([Provedor.ChatGpt, Provedor.Claude, Provedor.Antigravity], Provedores.DaAnalise);
        Assert.DoesNotContain(Provedor.Antigravity, Provedores.Ativos);
        Assert.Equal("analise-antigravity", OrquestradorAnalise.NomeDoPlugin(Provedor.Antigravity));
    }

    [Fact]
    public void localizacao_acha_o_plugin_no_kit_e_recusa_o_incompleto()
    {
        using var t = Ambiente.PastaDeTeste("loc-agy");
        var o = new OpcoesLocalizacao(LocalAppData: Path.Combine(t, "local"), CodexHome: Path.Combine(t, "codex-home"),
            Path: [Path.Combine(t, "bin")], PastaKit: Path.Combine(t, "kit"), CodexEscolhido: null)
        { PastaKitAnalise = Path.Combine(t, "kit"), PastaGemini = Path.Combine(t, "gemini") };

        var sem = Localizacao.Ler(o);
        Assert.Null(sem.AnaliseAntigravity);
        Assert.Null(sem.Antigravity);
        Assert.NotNull(OrquestradorAnalise.MotivoDoPlugin(Provedor.Antigravity, sem));

        // Instalado nos plugins do Antigravity, sem o delegar.mjs: não serve.
        var instalado = Path.Combine(t, "gemini", "config", "plugins", "analise-antigravity");
        Plugin(instalado, "1.0.0");
        File.Delete(Path.Combine(instalado, "skills", "analise-antigravity", "scripts", "delegar.mjs"));
        Assert.Null(Localizacao.Ler(o).AnaliseAntigravity);

        // O do kit, completo, vale; o agy do instalador oficial também é achado.
        Plugin(Path.Combine(t, "kit", "01 - PLUGINS", "plugins", "analise-antigravity"), "1.0.0");
        var agy = Arquivo(Path.Combine(t, "local", "agy", "bin", "agy.exe"));
        var p = Localizacao.Ler(o);
        Assert.Equal(Path.Combine(t, "kit", "01 - PLUGINS", "plugins", "analise-antigravity", "skills", "analise-antigravity"), p.AnaliseAntigravity);
        Assert.Equal("1.0.0", p.VersaoAnaliseAntigravity);
        Assert.Equal(p.AnaliseAntigravity, p.SkillDoPlugin(Provedor.Antigravity));
        Assert.Equal(agy, p.Executavel(Provedor.Antigravity));
    }
}
