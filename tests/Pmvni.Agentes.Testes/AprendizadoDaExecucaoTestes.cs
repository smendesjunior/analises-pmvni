using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>2026-12-21 (ciclo de aprendizado do analista): as lições chegam à cópia do plugin de cada execução, nos três provedores, e nunca
/// ao plugin de origem; e a execução local diz o grupo e a seção dos itens do relatório revisto. Dados fictícios.</summary>
[Collection("Ambiente")]
public sealed class AprendizadoDaExecucaoTestes
{
    static readonly DateTimeOffset Agora = new(2099, 3, 10, 15, 0, 0, TimeSpan.Zero);

    static VereditoDoRelatorio Veredito(char chave, int dia) => new()
    {
        Relatorio = new string(chave, 64),
        Em = Agora.AddDays(dia),
        Itens =
        [
            new ItemDoVeredito { Item = "it_1", Id = "OF-AFAST", IdOriginal = "OF-AFAST-G07", Grupo = 7, Secao = 10, Destino = ItemDoVeredito.Removido },
            new ItemDoVeredito { Item = "it_2", Id = "OF-TITULARIDADE", IdOriginal = "OF-TITULARIDADE", Grupo = 1, Secao = 1, Destino = ItemDoVeredito.Mantido },
        ],
    };

    /// <summary>Um pacote fictício do plugin do provedor, como o kit o entrega: a skill em <c>skills\&lt;plugin&gt;</c>, os perfis em
    /// <c>references</c> e, no Claude, os agentes e o manifesto que a cópia renomeia.</summary>
    static string Plugin(string raiz, Provedor provedor)
    {
        var nome = OrquestradorAnalise.NomeDoPlugin(provedor);
        var pacote = Path.Combine(raiz, "kit", nome);
        var skill = Path.Combine(pacote, "skills", nome);
        var refs = Directory.CreateDirectory(Path.Combine(skill, "references")).FullName;
        Directory.CreateDirectory(Path.Combine(skill, "scripts"));
        var modelo = provedor == Provedor.Claude ? "claude-opus-5-5" : "terra";
        File.WriteAllText(Path.Combine(pacote, "plugin.json"), $$"""{"name":"{{nome}}","version":"9.9.9"}""");
        File.WriteAllText(Path.Combine(skill, "SKILL.md"), "Skill fictícia.");
        File.WriteAllText(Path.Combine(skill, "scripts", "contexto-grupo.mjs"), "// fictício");
        File.WriteAllText(Path.Combine(refs, "grupos.json"),
            JsonSerializer.Serialize(Enumerable.Range(1, 2).Select(id => new { id, modelo, esforco = "medium" })));
        File.WriteAllText(Path.Combine(refs, "perfil-auditoria.json"), JsonSerializer.Serialize(new { modelo, esforco = "medium" }));
        if (provedor == Provedor.Claude)
        {
            var agentes = Directory.CreateDirectory(Path.Combine(pacote, "agents")).FullName;
            Directory.CreateDirectory(Path.Combine(pacote, ".claude-plugin"));
            File.WriteAllText(Path.Combine(pacote, ".claude-plugin", "plugin.json"), """{"name":"analise-claude","version":"9.9.9"}""");
            foreach (var agente in new[] { "grupo", "auditor" })
                File.WriteAllLines(Path.Combine(agentes, agente + ".md"), ["---", "name: " + agente, "model: " + modelo, "effort: medium", "---", "Agente fictício."]);
        }
        return skill;
    }

    static string Licoes(string skill) => Path.Combine(skill, "references", LicoesDoAnalista.NomeDoArquivo);

    static IReadOnlyList<string> Retrato(string pasta) =>
        Directory.GetFiles(pasta, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(pasta, f) + "=" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))))
            .Order(StringComparer.Ordinal).ToList();

    [Theory]
    [InlineData(Provedor.ChatGpt)]
    [InlineData(Provedor.Claude)]
    [InlineData(Provedor.Antigravity)]
    public void licoes_vao_para_a_copia_do_plugin_da_execucao_e_nunca_para_o_plugin_de_origem(Provedor provedor)
    {
        using var t = Ambiente.PastaDeTeste("aprendizado-copia-" + Provedores.Sufixo(provedor));
        var raizDados = Directory.CreateDirectory(Path.Combine(t, "dados")).FullName;
        var skill = Plugin(t, provedor);
        var origem = Retrato(Path.Combine(t, "kit"));
        ArmazemDeVereditos.Gravar(raizDados, Veredito('a', 0));

        var copia = PerfisDoPlugin.PrepararExecucao(skill, Path.Combine(t, "execucao1"), raizDados, false, provedor);

        // O contrato: <cópia do plugin da execução>\skills\<analise-…>\references\licoes-do-analista.json
        Assert.Equal(Path.Combine(t, "execucao1", PerfisDoPlugin.PastaDaCopia, "skills", OrquestradorAnalise.NomeDoPlugin(provedor)), copia,
            StringComparer.OrdinalIgnoreCase);
        var bytes = File.ReadAllBytes(Licoes(copia));
        Assert.False(bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.GetPreamble()));
        var j = JsonNode.Parse(bytes)!;
        Assert.Equal("pmvni.licoes.v1", j["esquema"]!.GetValue<string>());
        Assert.Equal(1, j["relatorios"]!.GetValue<int>());
        Assert.Equal(["OF-AFAST", "OF-TITULARIDADE"], j["itens"]!.AsArray().Select(i => i!["id"]!.GetValue<string>()));
        Assert.Equal(1, j["itens"]![0]!["removidos"]!.GetValue<int>());
        Assert.DoesNotContain(Directory.GetFiles(Path.Combine(copia, "references")), f => f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(Directory.GetDirectories(Path.Combine(t, "execucao1"), ".plugin-*"));
        // O plugin de origem (o kit) fica como estava.
        Assert.Equal(origem, Retrato(Path.Combine(t, "kit")));
        Assert.False(File.Exists(Licoes(skill)));

        // A retomada usa a mesma cópia: as lições da execução não mudam no meio do caminho.
        ArmazemDeVereditos.Gravar(raizDados, Veredito('b', 1));
        Assert.Equal(copia, PerfisDoPlugin.PrepararExecucao(skill, Path.Combine(t, "execucao1"), raizDados, true, provedor));
        Assert.Equal(bytes, File.ReadAllBytes(Licoes(copia)));

        // A cópia própria da reauditoria (outro provedor) não é a cópia da execução: fica sem o arquivo.
        var reauditoria = PerfisDoPlugin.PrepararExecucao(skill, Path.Combine(t, "execucao1"), raizDados, false, provedor,
            nomeDaCopia: PerfisDoPlugin.PastaDaCopiaDaReauditoria(provedor));
        Assert.True(File.Exists(Path.Combine(reauditoria, "references", "grupos.json")));
        Assert.False(File.Exists(Licoes(reauditoria)));
        Assert.DoesNotContain(Directory.GetFiles(Path.Combine(t, "execucao1"), LicoesDoAnalista.NomeDoArquivo, SearchOption.AllDirectories),
            f => !f.StartsWith(Path.Combine(t, "execucao1", PerfisDoPlugin.PastaDaCopia) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

        // Uma execução nova recebe as lições de hoje.
        var nova = PerfisDoPlugin.PrepararExecucao(skill, Path.Combine(t, "execucao2"), raizDados, false, provedor);
        Assert.Equal(2, JsonNode.Parse(File.ReadAllBytes(Licoes(nova)))!["relatorios"]!.GetValue<int>());
        Assert.Equal(origem, Retrato(Path.Combine(t, "kit")));
    }

    [Theory]
    [InlineData(Provedor.ChatGpt)]
    [InlineData(Provedor.Claude)]
    [InlineData(Provedor.Antigravity)]
    public void sem_veredito_ou_com_as_licoes_desligadas_o_arquivo_nao_e_escrito(Provedor provedor)
    {
        using var t = Ambiente.PastaDeTeste("aprendizado-sem-licoes-" + Provedores.Sufixo(provedor));
        var raizDados = Directory.CreateDirectory(Path.Combine(t, "dados")).FullName;
        var skill = Plugin(t, provedor);

        var semVeredito = PerfisDoPlugin.PrepararExecucao(skill, Path.Combine(t, "execucao1"), raizDados, false, provedor);
        Assert.True(File.Exists(Path.Combine(semVeredito, "references", "grupos.json")));
        Assert.False(File.Exists(Licoes(semVeredito)));

        ArmazemDeVereditos.Gravar(raizDados, Veredito('a', 0));
        ArmazemDeVereditos.DefinirUsarLicoes(raizDados, false);
        var desligado = PerfisDoPlugin.PrepararExecucao(skill, Path.Combine(t, "execucao2"), raizDados, false, provedor);
        Assert.False(File.Exists(Licoes(desligado)));

        ArmazemDeVereditos.DefinirUsarLicoes(raizDados, true);
        var ligado = PerfisDoPlugin.PrepararExecucao(skill, Path.Combine(t, "execucao3"), raizDados, false, provedor);
        Assert.True(File.Exists(Licoes(ligado)));
    }

    [Fact]
    public void retomada_antiga_que_usa_o_plugin_instalado_nao_grava_licoes_nele()
    {
        using var t = Ambiente.PastaDeTeste("aprendizado-retomada-antiga");
        var raizDados = Directory.CreateDirectory(Path.Combine(t, "dados")).FullName;
        // Só a skill, sem o pacote em volta: a retomada antiga do ChatGPT sem cópia roda pelo plugin instalado.
        var skill = Directory.CreateDirectory(Path.Combine(t, "instalado", "skill")).FullName;
        Directory.CreateDirectory(Path.Combine(skill, "references"));
        File.WriteAllText(Path.Combine(skill, "SKILL.md"), "Skill fictícia.");
        File.WriteAllText(Path.Combine(skill, "references", "grupos.json"), """[{"id":1,"modelo":"terra","esforco":"low"}]""");
        ArmazemDeVereditos.Gravar(raizDados, Veredito('a', 0));

        Assert.Equal(skill, PerfisDoPlugin.PrepararExecucao(skill, Path.Combine(t, "execucao"), raizDados, true));

        Assert.False(File.Exists(Licoes(skill)));
    }

    [Fact]
    public void falha_ao_entregar_as_licoes_nao_impede_a_execucao()
    {
        using var t = Ambiente.PastaDeTeste("aprendizado-falha");
        var raizDados = Directory.CreateDirectory(Path.Combine(t, "dados")).FullName;
        ArmazemDeVereditos.Gravar(raizDados, Veredito('a', 0));
        // No lugar da pasta references há um arquivo: a gravação falha e a entrega só devolve false.
        var references = Path.Combine(t, "references");
        File.WriteAllText(references, "não é uma pasta");

        Assert.False(AprendizadoDaExecucao.EntregarLicoes(raizDados, references));
    }

    [Fact]
    public void execucao_local_diz_o_grupo_e_a_secao_e_sem_ela_o_contexto_fica_vazio()
    {
        using var t = Ambiente.PastaDeTeste("aprendizado-contexto");
        var processo = Ambiente.NovoProcesso(t);
        var pasta = Directory.CreateDirectory(Path.Combine(t, "dados", "analise-claude", "ABC", "exec")).FullName;
        File.WriteAllText(Path.Combine(pasta, "id-execucao.txt"), "\"id-123\"");
        File.WriteAllText(Path.Combine(pasta, "dados.json"), "{}");
        File.WriteAllText(Path.Combine(pasta, "conferencia.json"), new JsonObject
        {
            ["itens"] = new JsonArray(
                new JsonObject { ["id"] = "OF-AFAST-G07", ["grupo"] = 7, ["secao"] = 10 },
                new JsonObject { ["id"] = "GT-FAIXA-DOMINIO", ["grupo"] = "03", ["secao"] = "5" },
                new JsonObject { ["id"] = "G07-1", ["grupo"] = 7 },
                new JsonObject { ["id"] = "sem-grupo" },
                "estragado"),
        }.ToJsonString());
        var etapa = Directory.CreateDirectory(Path.Combine(processo.Pasta, "DESPACHO 01 - 2099-01-01")).FullName;
        var relatorio = Path.Combine(etapa, "publicado.rpmvni");
        var outro = Path.Combine(etapa, "de-outro-computador.rpmvni");
        ReauditoriaTestes.GravarPublicado(relatorio);
        ReauditoriaTestes.Recibo(pasta, relatorio);
        File.WriteAllText(outro, "x");
        using var registro = RegistroExecucao.Criar(processo.Pasta, Provedor.Claude, new DateTime(2099, 3, 1, 9, 0, 0));
        registro.Atualizar(o =>
        {
            o["plugin"] = "analise-claude";
            o["provedor"] = "claude";
            o["versao_do_plugin"] = "9.9.9";
            o["pasta_de_trabalho"] = pasta;
            o["pmvrel"] = relatorio;
        });

        var c = AprendizadoDaExecucao.Contexto(relatorio);

        Assert.Equal(("claude", "analise-claude", "9.9.9"), (c.Provedor, c.Plugin, c.VersaoDoPlugin));
        Assert.Equal(3, c.Locais.Count);
        Assert.Equal((7, 10), c.Locais["OF-AFAST-G07"]);
        Assert.Equal((3, 5), c.Locais["GT-FAIXA-DOMINIO"]);
        Assert.Equal((7, null), c.Locais["G07-1"]);

        // Relatório sem execução neste computador, caminho que não existe ou vazio: nada se sabe, e nada quebra.
        foreach (var semExecucao in new[] { outro, Path.Combine(t, "nao", "existe", "x.rpmvni"), "", null })
        {
            var vazio = AprendizadoDaExecucao.Contexto(semExecucao);
            Assert.Empty(vazio.Locais);
            Assert.Null(vazio.Provedor);
        }
        Assert.Empty(AprendizadoDaExecucao.Locais(Path.Combine(t, "sem-conferencia")));
        File.WriteAllText(Path.Combine(pasta, "conferencia.json"), "{ estragado");
        Assert.Empty(AprendizadoDaExecucao.Locais(pasta));
    }
}
