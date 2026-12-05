using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>Onde estão o Codex, o Claude Code e os plugins de análise do kit (desenho §12.4–§12.5), sobre pastas montadas no teste.</summary>
public class LocalizacaoTestes
{
    static string Arquivo(string caminho, string conteudo = "x", DateTime? escritaUtc = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        File.WriteAllText(caminho, conteudo);
        if (escritaUtc is { } d) File.SetLastWriteTimeUtc(caminho, d);
        return caminho;
    }

    static OpcoesLocalizacao Opcoes(string t, string[]? path = null, string? codex = null) => new(
        LocalAppData: Path.Combine(t, "local"), CodexHome: Path.Combine(t, "codex-home"),
        Path: path ?? new[] { Path.Combine(t, "bin") }, PastaKit: Path.Combine(t, "kit"), CodexEscolhido: codex)
    {
        PastaKitAnalise = Path.Combine(t, "kit"),
    };

    [Fact]
    public void codex_mais_novo_da_pasta_do_app()
    {
        using var t = Ambiente.PastaDeTeste("loc-codex");
        var a = Arquivo(Path.Combine(t, "local", "OpenAI", "Codex", "bin", "a", "codex.exe"), escritaUtc: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var b = Arquivo(Path.Combine(t, "local", "OpenAI", "Codex", "bin", "b", "codex.exe"), escritaUtc: new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc));
        var doPath = Arquivo(Path.Combine(t, "bin", "codex.exe"));
        Assert.Equal(b, Localizacao.Ler(Opcoes(t)).Codex);                 // o mais novo, antes do PATH

        File.SetLastWriteTimeUtc(a, new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(a, Localizacao.Ler(Opcoes(t)).Codex);                 // pela data, não pelo nome

        Directory.Delete(Path.Combine(t, "local"), true);
        Assert.Equal(doPath, Localizacao.Ler(Opcoes(t)).Codex);            // sem o app: PATH\codex.exe

        File.Delete(doPath);
        Arquivo(Path.Combine(t, "bin", "codex.cmd"));                      // shim do npm não é executado
        Arquivo(Path.Combine(t, "bin", "codex.ps1"));
        Assert.Null(Localizacao.Ler(Opcoes(t)).Codex);

        var escolhido = Arquivo(Path.Combine(t, "escolhido", "meu-codex.exe"));
        Arquivo(Path.Combine(t, "bin", "codex.exe"));
        Assert.Equal(escolhido, Localizacao.Ler(Opcoes(t, codex: escolhido)).Codex);              // escolhido vale mais que tudo
        Assert.Null(Localizacao.Ler(Opcoes(t, codex: Path.Combine(t, "nao-existe.exe"))).Codex);  // escolhido inexistente: nada (não cai no padrão)
    }

    [Fact]
    public void codex_do_pacote_do_app_quando_bin_esta_vazia()
    {
        using var t = Ambiente.PastaDeTeste("loc-codex-pacote");
        Directory.CreateDirectory(Path.Combine(t, "local", "OpenAI", "Codex", "bin"));          // runtime 26.1205: bin existe, vazia
        var velho = Arquivo(Path.Combine(t, "pacotes", "OpenAI.Codex_1", "app", "resources", "codex.exe"), escritaUtc: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var novo = Arquivo(Path.Combine(t, "pacotes", "OpenAI.Codex_2", "app", "resources", "codex.exe"), escritaUtc: new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc));
        var doPath = Arquivo(Path.Combine(t, "bin", "codex.exe"));
        var pacotes = new[] { Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(velho)!)!)!,
                              Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(novo)!)!)!, Path.Combine(t, "pacotes", "sem-cli") };
        Assert.Equal(novo, Localizacao.Ler(Opcoes(t) with { PastasAppCodex = pacotes }).Codex);   // o do app, antes do PATH

        var emBin = Arquivo(Path.Combine(t, "local", "OpenAI", "Codex", "bin", "x", "codex.exe"));
        Assert.Equal(emBin, Localizacao.Ler(Opcoes(t) with { PastasAppCodex = pacotes }).Codex);  // a cópia em bin continua valendo antes

        File.Delete(emBin);
        Assert.Equal(doPath, Localizacao.Ler(Opcoes(t)).Codex);                                   // sem pacote informado: PATH
    }

    [Fact]
    public void claude_do_path()
    {
        using var t = Ambiente.PastaDeTeste("loc-claude");
        Assert.Null(Localizacao.Ler(Opcoes(t)).Claude);
        var c = Arquivo(Path.Combine(t, "bin", "claude.exe"));
        Assert.Equal(c, Localizacao.Ler(Opcoes(t)).Claude);
    }

    /// <summary>Um kit (instalado no Codex e na pasta do kit) que só tem o antigo plugin "analise", com os controladores das rotas: o Editor não acha
    /// nenhum plugin de análise, nada é executado e as duas rotas pedem para atualizar o kit PMVNI, sem exceção.</summary>
    [Fact]
    public void kit_so_com_o_plugin_antigo_pede_atualizacao_sem_excecao()
    {
        using var t = Ambiente.PastaDeTeste("loc-kit-antigo");
        var antigo = Path.Combine(Ambiente.Corpus("kit-antigo"), "01 - PLUGINS", "plugins", "analise");
        foreach (var destino in new[] { Path.Combine(t, "codex-home", "plugins", "cache", "pmvni-kit", "analise", "4.6.0"), Path.Combine(t, "kit", "01 - PLUGINS", "plugins", "analise") })
            foreach (var arquivo in Directory.GetFiles(antigo, "*", SearchOption.AllDirectories))
                Arquivo(Path.Combine(destino, Path.GetRelativePath(antigo, arquivo)), File.ReadAllText(arquivo));
        Arquivo(Path.Combine(t, "codex-home", "config.toml"), "[plugins.\"analise@pmvni-kit\"]\nenabled = true\n");
        Arquivo(Path.Combine(t, "bin", "codex.exe"));
        Arquivo(Path.Combine(t, "bin", "claude.exe"));
        Arquivo(Path.Combine(t, "bin", "node.exe"));

        Pecas p;
        using (new VariavelDeAmbiente("OneDriveConsumer", Path.Combine(t, "onedrive")))   // o kit do OneDrive deste computador fica de fora
            p = Localizacao.Ler(Opcoes(t));
        Assert.NotNull(p.Codex);
        Assert.NotNull(p.Claude);
        Assert.NotNull(p.Node);
        // Nada do kit antigo vira plugin atual (a cópia da rede, se alcançável, pode trazer os plugins novos: só os desta pasta são conferidos).
        foreach (var pv in Provedores.Ativos)
            Assert.False(p.SkillDoPlugin(pv)?.StartsWith(t.Caminho, StringComparison.OrdinalIgnoreCase) == true);
        var soOKitAntigo = new Pecas(p.Codex, p.Claude) { CodexHome = p.CodexHome, Node = p.Node };
        foreach (var pv in Provedores.Ativos)
        {
            var motivo = OrquestradorAnalise.MotivoDoPlugin(pv, soOKitAntigo);
            Assert.NotNull(motivo);
            Assert.Contains("kit PMVNI", motivo, StringComparison.Ordinal);
            Assert.Contains("Atualize", motivo, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void codex_home_do_ambiente_e_respeitado()
    {
        using var t = Ambiente.PastaDeTeste("loc-home");
        using (new VariavelDeAmbiente("CODEX_HOME", Path.Combine(t, "outro-home")))
            Assert.Equal(Path.Combine(t, "outro-home"), OpcoesLocalizacao.DoAmbiente(Path.Combine(t, "kit"), null).CodexHome);
        using (new VariavelDeAmbiente("CODEX_HOME", null))
            Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex"),
                OpcoesLocalizacao.DoAmbiente(Path.Combine(t, "kit"), "c.exe").CodexHome);
        var o = OpcoesLocalizacao.DoAmbiente("kit", "c.exe");
        Assert.Equal(("c.exe", "kit"), (o.CodexEscolhido, o.PastaKit));
        Assert.NotEmpty(o.Path);
    }
}
