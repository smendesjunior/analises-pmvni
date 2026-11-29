using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>Ambiente do processo filho (desenho §12.9): chaves herdadas saem sempre; só a do provedor entra, e só no modo chave.</summary>
public class AmbienteFilhoTestes
{
    static Dictionary<string, string?> Herdado() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["PATH"] = @"C:\bin", ["USERPROFILE"] = @"C:\Users\x", ["OPENAI_API_KEY"] = "herdada-1", ["CODEX_API_KEY"] = "herdada-2",
        ["ANTHROPIC_API_KEY"] = "herdada-3", ["ANTHROPIC_AUTH_TOKEN"] = "herdada-4", ["AGENTE_FALSO_CENARIO"] = "x.json",
        ["PMVNI_ANALISE_PRO_ROTA"] = "api",
    };

    [Fact]
    public void provedores_e_variaveis()
    {
        Assert.Equal("ChatGPT", Provedores.Nome(Provedor.ChatGpt));
        Assert.Equal("Claude", Provedores.Nome(Provedor.Claude));
        Assert.Equal("chatgpt", Provedores.Sufixo(Provedor.ChatGpt));
        Assert.Equal("claude", Provedores.Sufixo(Provedor.Claude));
        Assert.Equal("CODEX_API_KEY", Provedores.VariavelChave(Provedor.ChatGpt));
        Assert.Equal("ANTHROPIC_API_KEY", Provedores.VariavelChave(Provedor.Claude));
        // As chaves do Google continuam fora dos processos filhos mesmo sem a rota Gemini: uma chave no ambiente do Windows nunca é herdada.
        Assert.Equal(new[] { "OPENAI_API_KEY", "CODEX_API_KEY", "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "GEMINI_API_KEY", "GOOGLE_API_KEY" }, Provedores.VariaveisRemovidas);
    }

    [Theory]
    [InlineData(Provedor.ChatGpt)]
    [InlineData(Provedor.Claude)]
    public void conta_remove_as_chaves_herdadas(Provedor p)
    {
        var env = Herdado();
        AmbienteFilho.Aplicar(env, p, ModoAcesso.Conta, null);
        // A rota herdada nunca passa; no Claude, o editor declara "conta" (análise pro 1.6.4+).
        var esperadas = p == Provedor.Claude
            ? new[] { "AGENTE_FALSO_CENARIO", "PATH", "PMVNI_ANALISE_PRO_ROTA", "USERPROFILE" }
            : new[] { "AGENTE_FALSO_CENARIO", "PATH", "USERPROFILE" };
        Assert.Equal(esperadas, env.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
        if (p == Provedor.Claude) Assert.Equal("conta", env[AmbienteFilho.VariavelRota]);
        Assert.Equal(@"C:\bin", env["PATH"]);
        Assert.Equal(@"C:\Users\x", env["USERPROFILE"]);
    }

    [Fact]
    public void conta_ignora_uma_chave_que_chegue_por_engano()
    {
        var env = Herdado();
        AmbienteFilho.Aplicar(env, Provedor.ChatGpt, ModoAcesso.Conta, "chave-que-nao-deve-passar");
        Assert.DoesNotContain(env.Values, v => v == "chave-que-nao-deve-passar");
        Assert.False(env.ContainsKey("CODEX_API_KEY"));
    }

    [Fact]
    public void chave_so_na_variavel_do_provedor()
    {
        var env = Herdado();
        AmbienteFilho.Aplicar(env, Provedor.ChatGpt, ModoAcesso.Chave, "minha-chave");
        Assert.Equal("minha-chave", env["CODEX_API_KEY"]);
        Assert.False(env.ContainsKey("OPENAI_API_KEY"));
        Assert.False(env.ContainsKey("ANTHROPIC_API_KEY"));
        Assert.False(env.ContainsKey("ANTHROPIC_AUTH_TOKEN"));
        Assert.Equal(@"C:\bin", env["PATH"]);

        var env2 = Herdado();
        AmbienteFilho.Aplicar(env2, Provedor.Claude, ModoAcesso.Chave, "outra-chave");
        Assert.Equal("outra-chave", env2["ANTHROPIC_API_KEY"]);
        Assert.False(env2.ContainsKey("CODEX_API_KEY"));
        Assert.False(env2.ContainsKey("OPENAI_API_KEY"));
        Assert.False(env2.ContainsKey("ANTHROPIC_AUTH_TOKEN"));
        Assert.Equal("api", env2[AmbienteFilho.VariavelRota]);             // a rota API vai declarada junto com a chave
        Assert.False(env.ContainsKey(AmbienteFilho.VariavelRota));         // o ChatGPT não recebe a rota do análise pro
    }

    [Fact]
    public void nomes_em_outra_caixa_tambem_saem()
    {
        var env = new Dictionary<string, string?> { ["openai_api_key"] = "x", ["Codex_Api_Key"] = "y", ["PATH"] = "p" };
        AmbienteFilho.Aplicar(env, Provedor.ChatGpt, ModoAcesso.Conta, null);
        Assert.Equal(new[] { "PATH" }, env.Keys.ToArray());
    }

    [Fact]
    public void modo_chave_sem_chave_e_erro()
    {
        Assert.Throws<ArgumentException>(() => AmbienteFilho.Aplicar(Herdado(), Provedor.ChatGpt, ModoAcesso.Chave, null));
        Assert.Throws<ArgumentException>(() => AmbienteFilho.Aplicar(Herdado(), Provedor.ChatGpt, ModoAcesso.Chave, "  "));
    }

    [Fact]
    public void kit_da_sessao_vai_em_PMVNI_KIT_RAIZ()
    {
        // C5 (29/11/2026): o kit dos Ajustes vai em PMVNI_KIT_RAIZ; o legado PMVNI_KIT_ROOT nunca passa; sem pasta válida, a herdada sai.
        var pasta = Path.GetTempPath();
        var env = new Dictionary<string, string?> { ["PMVNI_KIT_ROOT"] = "legado", [AmbienteFilho.VariavelKit] = "herdado" };
        AmbienteFilho.AplicarKit(env, pasta);
        Assert.Equal(Path.GetFullPath(pasta), env[AmbienteFilho.VariavelKit]);
        Assert.False(env.ContainsKey("PMVNI_KIT_ROOT"));
        Assert.Equal("PMVNI_KIT_RAIZ", AmbienteFilho.VariavelKit);
        AmbienteFilho.AplicarKit(env, Path.Combine(pasta, "nao-existe-" + Guid.NewGuid().ToString("N")));
        Assert.False(env.ContainsKey(AmbienteFilho.VariavelKit));
    }

    [Fact]
    public void trava_do_kit_fica_aberta_ate_a_ultima_analise_terminar()
    {
        var arquivo = Path.Combine(Path.GetTempPath(), "pmvni-trava-kit-" + Guid.NewGuid().ToString("N") + ".lock");
        var primeira = TravaDoKit.Pegar(arquivo)!;
        var segunda = TravaDoKit.Pegar(arquivo)!;
        Assert.True(File.Exists(arquivo));
        // O instalador não consegue abrir em modo exclusivo enquanto ela existe (é assim que ele vê a análise em curso).
        Assert.ThrowsAny<IOException>(() => new FileStream(arquivo, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose());
        primeira.Dispose();
        Assert.True(File.Exists(arquivo));
        segunda.Dispose();
        segunda.Dispose();
        Assert.False(File.Exists(arquivo));
        Assert.False(TravaDoKit.Aberta(arquivo));
    }
}
