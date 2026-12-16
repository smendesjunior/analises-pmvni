using System.Text;
using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>2026-12-06: Relatórios › Comparar projetos: o modelo do relatório comparativo (<see cref="ModeloComparativo"/>) e a orquestração
/// (<see cref="OrquestradorComparativo"/>) contra o agente falso, nos dois plugins.</summary>
[Collection("Ambiente")]
public sealed class ComparativoTestes
{
    static readonly TimeSpan Limite = TimeSpan.FromSeconds(90);

    static DadosDoComparativo Dados(string tipo = TiposDeComparacao.Disciplinas) => new("1/2099", "Fulano de Exemplo (Fictício)", tipo, null,
        new LadoComparado("Arquitetura", [new PecaComparada(@"C:\x\arquitetura.pdf", "arquitetura.pdf", new string('a', 64), 10)]),
        new LadoComparado("Bombeiros", [new PecaComparada(@"C:\x\bombeiros.pdf", "bombeiros.pdf", new string('b', 64), 12)]),
        "FULANO DE TAL EXEMPLO", "ARQUITETO E URBANISTA", new DateOnly(2026, 12, 6));

    static JsonObject Cenario() => JsonNode.Parse(File.ReadAllText(Ambiente.Cenario("comparativo")))!["comparativo"]!["comparacao"]!.AsObject();

    /// <summary>O relatório montado passa pela importação estrita (modo final: nenhuma recusa e nenhum campo vazio) e renderiza.</summary>
    static ConteudoPacote Importar(JsonObject dados, string pasta)
    {
        var arquivo = Path.Combine(pasta, "dados.json");
        File.WriteAllText(arquivo, dados.ToJsonString(), new UTF8Encoding(false));
        return Importador.Importar(File.ReadAllBytes(arquivo), arquivo, ModeloOficial.Carregar(), ContextoUsuario.Atual());
    }

    static string Html(JsonObject dados, string pasta)
    {
        var arquivo = Path.Combine(pasta, "dados-render.json");
        File.WriteAllText(arquivo, dados.ToJsonString(), new UTF8Encoding(false));
        var r = RelatorioRenderer.Renderizar(arquivo, new OpcoesRender(false, false), ModeloOficial.Carregar());
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        return r.Html;
    }

    [Fact]
    public void Modelo_DiferencasPrimeiroEResultadoDiferentes()
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-modelo");
        var dados = ModeloComparativo.Montar(Dados(), Cenario());
        Assert.Equal(ModeloComparativo.Diferentes, ModeloComparativo.ResultadoDe(dados));
        Assert.Equal("comparativo", dados["config"]!["tipo"]!.ToString());
        var itens = dados["itens"]!.AsArray().Select(i => i!.AsObject()).ToList();
        Assert.Equal(2, itens.Count);
        Assert.Equal("Cota: Largura da escada", itens[0]["titulo"]!.ToString());
        Assert.Equal("DIVERGENCIA_INTERNA", itens[0]["situacao"]!.ToString());
        Assert.Contains("1,20 m", itens[0]["base_legal"]!.ToString());
        Assert.Contains("1,10 m", itens[0]["referencia"]!.ToString());
        Assert.Equal("ATENDE", itens[1]["situacao"]!.ToString());
        Assert.Contains("P02", itens[1]["verificacao"]!.ToString());
        var capa = dados["capa"]!.AsObject();
        Assert.Equal(4, capa["quadros"]!.AsArray().Count);
        Assert.Equal("PROJETOS DIFERENTES", capa["quadros"]![3]!["destaque"]!.ToString());
        Assert.Equal("Cota: Largura da escada", capa["pontos_confirmar"]!.ToString());
        Assert.Equal(2, dados["comparativo"]!["pares"]!.AsArray().Count);
        Assert.Contains("DIFERENTES", dados["conclusao"]!.ToString());

        var pacote = Importar(dados, pasta);
        Assert.Equal(2, pacote.Projeto.Itens.Count);
        Assert.Equal("par", pacote.Projeto.Itens[0].Outros["par"] is null ? "" : "par");
        var html = Html(dados, pasta);
        foreach (var trecho in new[] { "RELATÓRIO<br>COMPARATIVO", "OBJETO DA COMPARAÇÃO", "PARES COMPARADOS", "DIFERENÇAS ENCONTRADAS", "NO PROJETO A",
                     "NO PROJETO B", "ARQUIVOS COMPARADOS", ">DIFERENTE</span>", ">IGUAL</span>", "PCI 01/02", "PRINCIPAIS DIFERENÇAS" })
            Assert.Contains(trecho, html);
        Assert.DoesNotContain("RELATÓRIO TÉCNICO<br>DE ANÁLISE", html);
        Assert.DoesNotContain("BASE LEGAL", html);
    }

    [Fact]
    public void Modelo_TudoIgualDaIguais()
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-iguais");
        var c = Cenario();
        c["diferencas"] = new JsonArray();
        c["pares"]![0]!["situacao"] = "IGUAL";
        c["resultado"] = "IGUAIS";
        var dados = ModeloComparativo.Montar(Dados(TiposDeComparacao.Revisoes), c);
        Assert.Equal(ModeloComparativo.Iguais, ModeloComparativo.ResultadoDe(dados));
        var item = Assert.Single(dados["itens"]!.AsArray());
        Assert.Equal("ATENDE", item!["situacao"]!.ToString());
        Assert.Equal("Nenhuma diferença encontrada", dados["capa"]!["pontos_confirmar"]!.ToString());
        Importar(dados, pasta);
        Assert.Contains("IGUAL 1 • DIFERENTE 0", Html(dados, pasta));
    }

    [Theory]
    [InlineData("id-repetido")]
    [InlineData("folha-ausente")]
    [InlineData("folha-booleana")]
    [InlineData("arquivo-booleano")]
    [InlineData("pagina-zero")]
    [InlineData("pagina-negativa")]
    [InlineData("sem-correspondente-invalido")]
    [InlineData("registro-ilegivel")]
    [InlineData("par-inexistente")]
    public void Modelo_NaoDeclaraIguaisComVinculoInvalido(string falha)
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-inconsistente");
        var c = Cenario();
        c["resultado"] = "IGUAIS";
        c["resumo"] = "Resumo incompatível com a conferência.";
        c["pares"]![0]!["situacao"] = "IGUAL";
        if (falha != "par-inexistente") c["diferencas"] = new JsonArray();
        switch (falha)
        {
            case "id-repetido": c["pares"]![1]!["id"] = "p01"; break;
            case "folha-ausente": c["pares"]![1]!["b"] = null; break;
            case "folha-booleana": c["pares"]![1]!["a"] = false; break;
            case "arquivo-booleano": c["pares"]![1]!["b"]!["arquivo"] = true; break;
            case "pagina-zero": c["pares"]![1]!["b"]!["pagina"] = 0; break;
            case "pagina-negativa": c["pares"]![1]!["a"]!["pagina"] = "-1"; break;
            case "sem-correspondente-invalido":
                c["pares"]![1]!["situacao"] = "SEM_CORRESPONDENTE";
                c["pares"]![1]!["a"] = false;
                break;
            case "registro-ilegivel": c["pares"]![1] = "inválido"; break;
            case "par-inexistente": c["diferencas"]![0]!["par"] = "P99"; break;
        }
        var dados = ModeloComparativo.Montar(Dados(), c);
        Assert.Equal(ModeloComparativo.Inconclusivo, ModeloComparativo.ResultadoDe(dados));
        Assert.DoesNotContain("Resumo incompatível", dados["conclusao"]!.ToString());
        Assert.Contains(dados["itens"]!.AsArray(), i => i!["situacao"]!.ToString() == "NAO_COMPROVADO");
        if (falha == "id-repetido") Assert.Contains("2 não verificados", dados["comparativo"]!["resumo_pares"]!.ToString());
        Importar(dados, pasta);
    }

    [Theory]
    [InlineData("[null]")]
    [InlineData("[false]")]
    [InlineData("[\"ilegível\"]")]
    [InlineData("[{}]")]
    [InlineData("[{\"par\":\"P01\",\"titulo\":\"  \"}]")]
    [InlineData("{}")]
    [InlineData("null")]
    public void Modelo_DiferencaIlegivelNaoConfirmaIgualdadeNemDivergencia(string lista)
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-diferenca-ilegivel");
        var c = Cenario();
        c["pares"]![0]!["situacao"] = "IGUAL";
        c["diferencas"] = JsonNode.Parse(lista);
        var dados = ModeloComparativo.Montar(Dados(), c);
        Assert.Equal(ModeloComparativo.Inconclusivo, ModeloComparativo.ResultadoDe(dados));
        Assert.Contains(dados["itens"]!.AsArray(), i => i!["situacao"]!.ToString() == "NAO_COMPROVADO" && i["conferir"] is not null);
        Importar(dados, pasta);
    }

    [Fact]
    public void Modelo_DiferencaSemFolhaNaoOcultaAFalhaDoPar()
    {
        var c = Cenario();
        c["pares"]![0]!["b"] = null;
        var dados = ModeloComparativo.Montar(Dados(), c);
        Assert.Equal(ModeloComparativo.Inconclusivo, ModeloComparativo.ResultadoDe(dados));
        Assert.Equal("NAO_COMPROVADO", dados["itens"]![0]!["situacao"]!.ToString());
        Assert.Contains(dados["itens"]!.AsArray(), i => i!["par"]?.ToString() == "P01" && i["verificacao"]!.ToString().Contains("folhas informadas"));
    }

    [Fact]
    public void Modelo_DiferencaIlegivelPreservaAsConfirmadas()
    {
        var c = Cenario();
        c["diferencas"]!.AsArray().Add(new JsonObject());
        var dados = ModeloComparativo.Montar(Dados(), c);
        Assert.Equal(ModeloComparativo.Diferentes, ModeloComparativo.ResultadoDe(dados));
        Assert.Equal("Cota: Largura da escada", dados["itens"]![0]!["titulo"]!.ToString());
        Assert.Equal("1 diferença • 1 ponto não verificado", dados["capa"]!["quadros"]![3]!["apoio"]!.ToString());
    }

    [Fact]
    public void Modelo_DiferencaNoParMarcadoIgualCorrigeResumoECapa()
    {
        var c = Cenario();
        c["pares"]![0]!["situacao"] = "IGUAL";
        var dados = ModeloComparativo.Montar(Dados(), c);
        Assert.Equal(ModeloComparativo.Diferentes, ModeloComparativo.ResultadoDe(dados));
        Assert.Equal("DIVERGENCIA_INTERNA", dados["comparativo"]!["pares"]![0]!["situacao"]!.ToString());
        Assert.Contains("1 igual • 1 diferente", dados["comparativo"]!["resumo_pares"]!.ToString());
        Assert.Contains(dados["fontes"]!.AsArray(), f => f!["texto"]!.ToString().Contains("marcou o par P01 como igual"));
    }

    [Fact]
    public void Modelo_SemEntregaDaIaSaiInconclusivoEImporta()
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-sem-ia");
        var dados = ModeloComparativo.Montar(Dados(), null, "a sessão da IA terminou sem entregar o resultado (código 1)");
        Assert.Equal(ModeloComparativo.Inconclusivo, ModeloComparativo.ResultadoDe(dados));
        var item = Assert.Single(dados["itens"]!.AsArray())!.AsObject();
        Assert.Equal("NAO_COMPROVADO", item["situacao"]!.ToString());
        Assert.Contains("código 1", item["conferir"]!.ToString());
        var pacote = Importar(dados, pasta);
        Assert.NotNull(ObsAConferir.Texto(pacote.Projeto.Itens[0]));
        Assert.Contains("NÃO VERIFICADO", Html(dados, pasta));
    }

    [Fact]
    public void Modelo_ConclusaoDaIaQueContradizOsParesViraObservacao()
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-contradiz");
        var c = Cenario();
        c["resultado"] = "IGUAIS";
        c["pares"]!.AsArray().Add(new JsonObject { ["id"] = "P03", ["a"] = new JsonObject { ["arquivo"] = "arquitetura.pdf", ["pagina"] = 3 }, ["b"] = null, ["situacao"] = "SEM_CORRESPONDENTE" });
        c["pares"]!.AsArray().Add(new JsonObject { ["id"] = "P04", ["a"] = "arquitetura.pdf p. 4", ["b"] = "bombeiros.pdf p. 3", ["situacao"] = "não verificado" });
        var dados = ModeloComparativo.Montar(Dados(), c);
        Assert.Equal(ModeloComparativo.Diferentes, ModeloComparativo.ResultadoDe(dados));
        var fontes = dados["fontes"]!.AsArray().Select(f => f!["rotulo"]!.ToString()).ToList();
        Assert.Contains("Observações do Editor", fontes);
        var titulos = dados["itens"]!.AsArray().Select(i => i!["titulo"]!.ToString() + "|" + i["situacao"]).ToList();
        Assert.Contains("Folha sem correspondente: P03|DIVERGENCIA_INTERNA", titulos);
        Assert.Contains("Par P04 não verificado|NAO_COMPROVADO", titulos);
        Importar(dados, pasta);
    }

    /// <summary>Uma skill de mentira do comparativo (os arquivos que a localização exige) num plugin com manifesto.</summary>
    static string PluginFalso(string pasta, Provedor p)
    {
        var nome = OrquestradorComparativo.NomeDoPlugin(p);
        var raiz = Path.Combine(pasta, "kit", "01 - PLUGINS", "plugins", nome);
        var skill = Path.Combine(raiz, "skills", nome);
        foreach (var a in OrquestradorComparativo.ArquivosDaSkill)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(skill, a))!);
            File.WriteAllText(Path.Combine(skill, a), "// falso");
        }
        var manifesto = Path.Combine(raiz, p == Provedor.Claude ? ".claude-plugin" : ".codex-plugin", "plugin.json");
        Directory.CreateDirectory(Path.GetDirectoryName(manifesto)!);
        File.WriteAllText(manifesto, $$"""{"name":"{{nome}}","version":"1.0.0"}""");
        return skill;
    }

    static (OrquestradorComparativo Orq, PedidoComparativo Pedido) Montar(string pasta, Provedor p, Action<JsonObject>? ajustar = null)
    {
        var cenario = JsonNode.Parse(File.ReadAllText(Ambiente.Cenario("comparativo")))!.AsObject();
        ajustar?.Invoke(cenario["comparativo"]!.AsObject());
        var arquivoCenario = Path.Combine(pasta, "cenario.json");
        File.WriteAllText(arquivoCenario, cenario.ToJsonString(), new UTF8Encoding(false));
        var skill = PluginFalso(pasta, p);
        var pecas = Ambiente.PecasFalsas(pasta) with { Node = Ambiente.AgenteFalso };
        pecas = p == Provedor.Claude ? pecas with { ComparativoClaude = skill, VersaoComparativoClaude = "1.0.0" }
            : pecas with { ComparativoChatGpt = skill, VersaoComparativoChatGpt = "1.0.0" };
        var projetos = Directory.CreateDirectory(Path.Combine(pasta, "projetos")).FullName;
        File.WriteAllText(Path.Combine(projetos, "arquitetura.pdf"), "%PDF-1.4 arquitetura fictícia");
        File.WriteAllText(Path.Combine(projetos, "bombeiros.pdf"), "%PDF-1.4 bombeiros fictício");
        var dados = Dados() with
        {
            A = OrquestradorComparativo.Lado("Arquitetura", [Path.Combine(projetos, "arquitetura.pdf")]),
            B = OrquestradorComparativo.Lado("Bombeiros", [Path.Combine(projetos, "bombeiros.pdf")]),
            Pedido = "Confira apenas as escadas.",
        };
        var orq = new OrquestradorComparativo
        {
            AmbienteExtra = new Dictionary<string, string> { ["AGENTE_FALSO_CENARIO"] = arquivoCenario },
            Tarefa = null,
        };
        return (orq, new PedidoComparativo(p, pecas, Path.Combine(pasta, "dados"), dados));
    }

    static JsonObject UltimaChamada(string pastaExecucao) =>
        JsonNode.Parse(File.ReadAllLines(Path.Combine(pastaExecucao, "chamadas-comparativo.jsonl")).Last())!.AsObject();

    [Theory]
    [InlineData(Provedor.ChatGpt)]
    [InlineData(Provedor.Claude)]
    public async Task Orquestracao_EntregaDaIaViraRelatorio(Provedor p)
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-orq-" + Provedores.Sufixo(p));
        var (orq, pedido) = Montar(pasta, p);
        AjustesDoComparativo.EscolherPerfil(pedido.RaizDados, p, p == Provedor.Claude ? new("claude-opus-5-5", "high") : new("gpt-6.1-sol", "high"));
        var linhas = new List<string>();
        var fim = await Ambiente.Com(orq.ExecutarAsync(pedido, new Progress<string>(l => { lock (linhas) linhas.Add(l); }), CancellationToken.None), Limite);
        Assert.True(fim.Situacao == "concluida", fim.Mensagem);
        Assert.Equal(ModeloComparativo.Diferentes, fim.Resultado);
        Assert.True(File.Exists(fim.Dados));
        var chamada = UltimaChamada(fim.Pasta);
        var args = chamada["args"]!.AsArray().Select(a => a!.ToString()).ToList();
        var skillCopia = Path.Combine(fim.Pasta, "plugin-da-execucao", "skills", OrquestradorComparativo.NomeDoPlugin(p));
        Assert.Contains(Path.Combine(skillCopia, "SKILL.md"), chamada["pedido"]!.ToString());
        Assert.Contains("Confira apenas as escadas.", chamada["pedido"]!.ToString());
        var perfil = JsonNode.Parse(File.ReadAllText(Path.Combine(skillCopia, "references", "perfil-comparativo.json")))!;
        if (p == Provedor.Claude)
        {
            Assert.Equal("claude-opus-5-5", args[args.IndexOf("--model") + 1]);
            Assert.Equal("high", args[args.IndexOf("--effort") + 1]);
            Assert.Contains(Path.Combine(fim.Pasta, "plugin-da-execucao"), args);
            var manifesto = JsonNode.Parse(File.ReadAllText(Path.Combine(fim.Pasta, "plugin-da-execucao", ".claude-plugin", "plugin.json")))!;
            Assert.Equal("comparativo-claude-exec", manifesto["name"]!.ToString());
        }
        else
        {
            Assert.Equal("exec", args[0]);
            Assert.Contains("model_context_window=500000", args);
            Assert.Contains("model=\"gpt-6.1-sol\"", args);
            Assert.Contains("model_reasoning_effort=\"high\"", args);
        }
        Assert.Equal("high", perfil["esforco"]!.ToString());
        var entrada = JsonNode.Parse(File.ReadAllText(Path.Combine(fim.Pasta, "entrada-comparativo.json")))!;
        Assert.Equal(64, entrada["projeto_a"]!["pecas"]![0]!["sha256"]!.ToString().Length);
        var execucao = JsonNode.Parse(File.ReadAllText(Path.Combine(fim.Pasta, "execucao.json")))!;
        Assert.Equal("concluida", execucao["situacao"]!.ToString());
        Assert.Equal(OrquestradorComparativo.NomeDoPlugin(p), execucao["plugin"]!.ToString());
        lock (linhas) Assert.Contains(linhas, l => l.StartsWith("Montando o relatório", StringComparison.Ordinal));
        var dados = JsonNode.Parse(File.ReadAllText(fim.Dados!))!.AsObject();
        Assert.Contains(dados["fontes"]!.AsArray(), f => f!["texto"]!.ToString().Contains(OrquestradorComparativo.NomeDoPlugin(p) + " 1.0.0", StringComparison.Ordinal));
        Importar(dados, pasta);
    }

    [Fact]
    public async Task Orquestracao_FalhaDaIaAindaGeraRelatorio()
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-orq-falha");
        var (orq, pedido) = Montar(pasta, Provedor.ChatGpt, c => c["falhar"] = true);
        var fim = await Ambiente.Com(orq.ExecutarAsync(pedido, new Progress<string>(), CancellationToken.None), Limite);
        Assert.Equal("sem_resultado", fim.Situacao);
        Assert.Equal(ModeloComparativo.Inconclusivo, fim.Resultado);
        Assert.Contains("código 1", fim.Mensagem);
        Importar(JsonNode.Parse(File.ReadAllText(fim.Dados!))!.AsObject(), pasta);
    }

    [Theory]
    [InlineData(Provedor.ChatGpt, "outra-execucao")]
    [InlineData(Provedor.Claude, null)]
    public async Task Orquestracao_EntregaSemVinculoGeraInconclusivoSemRepetirSessao(Provedor provedor, string? id)
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-origem");
        var (orq, pedido) = Montar(pasta, provedor, c =>
        {
            var entrega = c["comparacao"]!.AsObject();
            entrega["id_execucao"] = id;
            c["comparacao_texto"] = entrega.ToJsonString();
            c.Remove("comparacao");
        });
        var fim = await Ambiente.Com(orq.ExecutarAsync(pedido, new Progress<string>(), CancellationToken.None), Limite);
        Assert.Equal("sem_resultado", fim.Situacao);
        Assert.Equal(ModeloComparativo.Inconclusivo, fim.Resultado);
        Assert.Contains("não identifica esta execução", fim.Mensagem);
        Assert.Single(File.ReadAllLines(Path.Combine(fim.Pasta, "chamadas-comparativo.jsonl")));
        var dados = JsonNode.Parse(File.ReadAllText(fim.Dados!))!.AsObject();
        Assert.DoesNotContain("Largura da escada", dados.ToJsonString());
        Importar(dados, pasta);
    }

    [Fact]
    public async Task Orquestracao_EntregaIlegivelOuSemContaAindaGeraRelatorio()
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-orq-ilegivel");
        var (orq, pedido) = Montar(pasta, Provedor.Claude, c => { c.Remove("comparacao"); c["comparacao_texto"] = "{ não é json"; });
        var fim = await Ambiente.Com(orq.ExecutarAsync(pedido, new Progress<string>(), CancellationToken.None), Limite);
        Assert.Equal("sem_resultado", fim.Situacao);
        Assert.Contains("não pôde ser lido", fim.Mensagem);
        Importar(JsonNode.Parse(File.ReadAllText(fim.Dados!))!.AsObject(), pasta);

        using var outra = Ambiente.PastaDeTeste("cmp-orq-sem-conta");
        (orq, pedido) = Montar(outra, Provedor.ChatGpt, c => c["sem_conta"] = true);
        fim = await Ambiente.Com(orq.ExecutarAsync(pedido, new Progress<string>(), CancellationToken.None), Limite);
        Assert.Equal("sem_resultado", fim.Situacao);
        Assert.Contains("conta ChatGPT", fim.Mensagem);
        Assert.False(File.Exists(Path.Combine(fim.Pasta, "chamadas-comparativo.jsonl")));
        Importar(JsonNode.Parse(File.ReadAllText(fim.Dados!))!.AsObject(), outra);
    }

    [Fact]
    public async Task Orquestracao_SemPluginNaoChamaAIaEGeraRelatorio()
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-orq-sem-plugin");
        var (orq, pedido) = Montar(pasta, Provedor.ChatGpt);
        pedido = pedido with { Pecas = pedido.Pecas with { ComparativoChatGpt = null } };
        Assert.Contains("comparativo-chatgpt", OrquestradorComparativo.MotivoDoPlugin(Provedor.ChatGpt, pedido.Pecas));
        var fim = await Ambiente.Com(orq.ExecutarAsync(pedido, new Progress<string>(), CancellationToken.None), Limite);
        Assert.Equal("sem_resultado", fim.Situacao);
        Assert.True(File.Exists(fim.Dados));
    }

    [Fact]
    public async Task Orquestracao_CancelamentoPrevioNaoGeraRelatorioMesmoSemPlugin()
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-orq-cancelado");
        var (orq, pedido) = Montar(pasta, Provedor.ChatGpt);
        pedido = pedido with { Pecas = pedido.Pecas with { ComparativoChatGpt = null } };
        var fim = await Ambiente.Com(orq.ExecutarAsync(pedido, new Progress<string>(), new CancellationToken(true)), Limite);
        Assert.Equal("cancelada", fim.Situacao);
        Assert.Null(fim.Dados);
        Assert.False(File.Exists(Path.Combine(fim.Pasta, "dados.json")));
        Assert.False(File.Exists(Path.Combine(fim.Pasta, "chamadas-comparativo.jsonl")));
        var registro = JsonNode.Parse(File.ReadAllText(Path.Combine(fim.Pasta, "execucao.json")))!;
        Assert.Equal("cancelada", registro["situacao"]!.ToString());
    }

    [Fact]
    public async Task Orquestracao_CancelarEncerraASessao()
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-orq-cancelar");
        var (orq, pedido) = Montar(pasta, Provedor.Claude, c => c["dormir"] = true);
        using var cts = new CancellationTokenSource();
        var tarefa = orq.ExecutarAsync(pedido, new Progress<string>(), cts.Token);
        Assert.True(Ambiente.EsperarAte(() => Directory.Exists(Path.Combine(pedido.RaizDados, "comparativos"))
            && Directory.EnumerateFiles(Path.Combine(pedido.RaizDados, "comparativos"), "chamadas-comparativo.jsonl", SearchOption.AllDirectories).Any(), Limite));
        cts.Cancel();
        var fim = await Ambiente.Com(tarefa, Limite);
        Assert.Equal("cancelada", fim.Situacao);
        Assert.Null(fim.Dados);
    }

    [Fact]
    public void Ajustes_PluginEPerfilPorProvedor()
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-ajustes");
        Assert.Equal(Provedor.ChatGpt, AjustesDoComparativo.Plugin(pasta));
        Assert.Equal(AjustesDoComparativo.Padrao(Provedor.Claude), AjustesDoComparativo.Perfil(pasta, Provedor.Claude));
        AjustesDoComparativo.EscolherPlugin(pasta, Provedor.Claude);
        AjustesDoComparativo.EscolherPerfil(pasta, Provedor.Claude, new("claude-opus-5-5", "xhigh"));
        AjustesDoComparativo.EscolherPerfil(pasta, Provedor.ChatGpt, new("gpt-6.1-sol", "low"));
        Assert.Equal(Provedor.Claude, AjustesDoComparativo.Plugin(pasta));
        Assert.Equal(new PerfilComparativo("claude-opus-5-5", "xhigh"), AjustesDoComparativo.Perfil(pasta, Provedor.Claude));
        Assert.Equal(new PerfilComparativo("gpt-6.1-sol", "low"), AjustesDoComparativo.Perfil(pasta, Provedor.ChatGpt));
        AjustesDoComparativo.EscolherPerfil(pasta, Provedor.Claude, AjustesDoComparativo.Padrao(Provedor.Claude));
        Assert.Equal(AjustesDoComparativo.Padrao(Provedor.Claude), AjustesDoComparativo.Perfil(pasta, Provedor.Claude));
        // Perfil que a CLI recusaria: vale o padrão.
        File.WriteAllText(Path.Combine(pasta, "comparativo.local.json"), """{"claude":{"modelo":"gpt-x","esforco":"high"}}""");
        Assert.Equal(AjustesDoComparativo.Padrao(Provedor.Claude), AjustesDoComparativo.Perfil(pasta, Provedor.Claude));
    }

    [Fact]
    public void Localizacao_AchaOsPluginsDoComparativoNoKit()
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-localizar");
        var chatgpt = PluginFalso(pasta, Provedor.ChatGpt);
        var claude = PluginFalso(pasta, Provedor.Claude);
        var o = new OpcoesLocalizacao(Path.Combine(pasta, "local"), Path.Combine(pasta, "codex-home"), [], Path.Combine(pasta, "kit"), null,
            Path.Combine(pasta, ".claude"), null) { PastaKitAnalise = Path.Combine(pasta, "kit") };
        var pecas = Localizacao.Ler(o);
        Assert.Equal(chatgpt, pecas.ComparativoChatGpt);
        Assert.Equal("1.0.0", pecas.VersaoComparativoChatGpt);
        Assert.Equal(claude, pecas.ComparativoClaude);
        // A ausência de um arquivo obrigatório invalida o plugin nesta instalação isolada.
        File.Delete(Path.Combine(claude, "scripts", "conferir-comparacao.mjs"));
        Assert.Null(Localizacao.Ler(o).ComparativoClaude);
    }
}
