using System.Text;
using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>2026-12-06: Relatórios › Comparar projetos: o modelo do relatório comparativo (<see cref="ModeloComparativo"/>) e a orquestração
/// (<see cref="OrquestradorComparativo"/>) contra o agente falso, nos três plugins (ChatGPT, Claude e, desde 2026-12-21, Antigravity).</summary>
[Collection("Ambiente")]
public sealed class ComparativoTestes
{
    static readonly TimeSpan Limite = TimeSpan.FromSeconds(90);

    [Theory]
    [InlineData("comparativo-chatgpt", "1.0.4")]
    [InlineData("comparativo-claude", "1.0.4")]
    [InlineData("comparativo-antigravity", "1.0.1")]
    public void A_entrega_exige_validacao_dos_arquivos_atuais(string plugin, string versao)
    {
        using var pasta = Ambiente.PastaDeTeste("recibo-comparativo");
        var registro = new JsonObject { ["plugin"] = plugin, ["versao_do_plugin"] = versao };
        var arquivos = new JsonObject();
        const string corpo = """{"versao":1,"id_execucao":"teste","resultado":"INCONCLUSIVO"}""";
        string[] nomes = ["entrada-comparativo.json","inventario.json","pares.json","comparacao.rascunho.json","comparacao.json"];
        foreach (var nome in nomes)
        {
            var arq = Path.Combine(pasta, nome);
            File.WriteAllText(arq, corpo);
            arquivos[nome] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(arq)));
        }
        JsonNode? Ler() => OrquestradorComparativo.LerEntrega(pasta, "teste", registro.DeepClone().AsObject());
        Assert.Null(Ler());
        var antes = new JsonObject { ["plugin"] = plugin, ["versao_do_plugin"] = "1.0.0" };
        Assert.NotNull(OrquestradorComparativo.LerEntrega(pasta, "teste", antes));
        var comprovante = new JsonObject { ["versao"] = 1, ["id_execucao"] = "teste", ["arquivos"] = arquivos };
        var caminho = Path.Combine(pasta, "comparacao.validada.json");
        File.WriteAllText(caminho, comprovante.ToJsonString());
        Assert.NotNull(Ler());
        foreach (var nome in nomes)
        {
            var arq = Path.Combine(pasta, nome);
            File.AppendAllText(arq, " ");
            Assert.Null(Ler());
            File.WriteAllText(arq, corpo);
        }
        comprovante["id_execucao"] = "anterior";
        File.WriteAllText(caminho, comprovante.ToJsonString());
        Assert.Null(Ler());
        File.WriteAllText(caminho, "{");
        Assert.Null(Ler());
    }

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
    public void Modelo_EntregaRetomaAposColisaoECancelamentoDaAbertura()
    {
        using var raiz = Ambiente.PastaDeTeste("cmp-entrega");
        var pasta = Directory.CreateDirectory(Path.Combine(raiz, "comparativos", "execucao")).FullName;
        var dados = Path.Combine(pasta, "dados.json");
        File.WriteAllText(dados, "{}");
        var destino = Path.Combine(raiz, "ocupado.rpmvni");
        var fim = new FimComparativo("concluida", dados, ModeloComparativo.Iguais, null, pasta);
        EntregaDoComparativo.Preparar(fim, destino, null);
        File.WriteAllText(destino, "outra versão");
        var pendente = EntregaDoComparativo.Pendente(raiz)!;
        Assert.True(pendente.DestinoOcupado);
        Assert.False(pendente.PodeAbrir());
        pendente = pendente.MudarDestino(Path.Combine(raiz, "novo.rpmvni"));
        Assert.False(pendente.DestinoOcupado);
        pendente.ConferirDados();
        File.WriteAllText(pendente.Destino, "pacote");
        pendente.Publicado();
        var reabertura = EntregaDoComparativo.Pendente(raiz)!;
        Assert.True(reabertura.PodeAbrir());
        Assert.Equal("outra versão", File.ReadAllText(destino));
        File.AppendAllText(dados, " ");
        Assert.Throws<IOException>(reabertura.ConferirDados);
        File.AppendAllText(reabertura.Destino, " modificado");
        Assert.False(reabertura.PodeAbrir());
        reabertura.Concluir();
        Assert.Null(EntregaDoComparativo.Pendente(raiz));
    }

    [Fact]
    public void Modelo_RevisaoAlteraResultadoCapaParesEConclusaoSemMudarOriginal()
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-revisado");
        var original = ModeloComparativo.Montar(Dados(), Cenario());
        var c = Importar(original, pasta);
        var s = new SessaoRevisao(c.Projeto, c.Historico, ContextoUsuario.Atual());
        JsonObject Efetivo() => JsonNode.Parse(DadosEfetivos.Gerar(s.Projeto).Json)!.AsObject();
        var id = s.Projeto.Itens[0].Id;
        s.Aplicar(new DefinirSituacao(id, "ATENDE"));
        s.Aplicar(new DefinirJustificativa(id, "Conferido na revisão."));
        var revisto = Efetivo();
        Assert.Equal(ModeloComparativo.Iguais, ModeloComparativo.ResultadoDe(revisto));
        Assert.Equal("PROJETOS IGUAIS", revisto["capa"]!["quadros"]![3]!["destaque"]!.ToString());
        Assert.All(revisto["comparativo"]!["pares"]!.AsArray(), p => Assert.Equal("ATENDE", p!["situacao"]!.ToString()));
        Assert.Contains("IGUAIS", revisto["conclusao"]!.ToString());
        Assert.DoesNotContain("PROJETOS DIFERENTES", Html(revisto, pasta));
        s.Aplicar(new Excluir(id));
        Assert.Equal(ModeloComparativo.Inconclusivo, ModeloComparativo.ResultadoDe(Efetivo()));
        using var gerador = System.Security.Cryptography.RandomNumberGenerator.Create();
        s.Aplicar(new CriarItem(IdItem.Novo(DateTimeOffset.UtcNow, gerador), null, "NAO_ATENDE"));
        Assert.Equal(ModeloComparativo.Diferentes, ModeloComparativo.ResultadoDe(Efetivo()));
        Assert.Equal(ModeloComparativo.Diferentes, ModeloComparativo.ResultadoDe(original));
    }

    [Theory]
    [InlineData("folha desconhecida")]
    [InlineData("outra-arquitetura.pdf p. 1")]
    [InlineData("arquitetura.pdf p. 0")]
    public void Modelo_FolhaLegadaIndeterminadaNaoComprovaIgualdade(string folha)
    {
        var c = Cenario();
        c["diferencas"] = new JsonArray();
        c["pares"]![0]!["situacao"] = "IGUAL";
        c["pares"]![0]!["a"] = folha;
        Assert.Equal(ModeloComparativo.Inconclusivo, ModeloComparativo.ResultadoDe(ModeloComparativo.Montar(Dados(), c)));
    }

    [Fact]
    public void Modelo_DiferencaSemParNemDescricaoPedeConferencia()
    {
        var c = Cenario();
        c["diferencas"] = new JsonArray(new JsonObject { ["titulo"] = "Diferença sem prova" });
        c["pares"]![0]!["situacao"] = "IGUAL";
        var dados = ModeloComparativo.Montar(Dados(), c);
        Assert.Equal(ModeloComparativo.Inconclusivo, ModeloComparativo.ResultadoDe(dados));
        Assert.DoesNotContain(dados["itens"]!.AsArray(), i => i!["situacao"]!.ToString() == "DIVERGENCIA_INTERNA");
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
    [InlineData("folha-numerica")]
    [InlineData("arquivo-booleano")]
    [InlineData("arquivo-numerico")]
    [InlineData("arquivo-estranho")]
    [InlineData("lado-trocado")]
    [InlineData("pagina-ausente")]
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
            case "folha-numerica": c["pares"]![1]!["a"] = 42; break;
            case "arquivo-booleano": c["pares"]![1]!["b"]!["arquivo"] = true; break;
            case "arquivo-numerico": c["pares"]![1]!["b"]!["arquivo"] = 42; break;
            case "arquivo-estranho": c["pares"]![1]!["a"]!["arquivo"] = "outra.pdf"; break;
            case "lado-trocado": c["pares"]![1]!["b"]!["arquivo"] = "arquitetura.pdf"; break;
            case "pagina-ausente": c["pares"]![1]!["b"]!["pagina"] = null; break;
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
    public void Modelo_PecaOmitidaImpedeConclusaoDeIgualdade()
    {
        var d = Dados();
        var extra = new PecaComparada(@"C:\x\extra.pdf", "extra.pdf", new string('c', 64), 25);
        var c = Cenario();
        c["diferencas"] = new JsonArray();
        c["pares"]![0]!["situacao"] = "IGUAL";
        var dados = ModeloComparativo.Montar(d with { B = d.B with { Pecas = [.. d.B.Pecas, extra] } }, c);
        Assert.Equal(ModeloComparativo.Inconclusivo, ModeloComparativo.ResultadoDe(dados));
        Assert.Contains(dados["itens"]!.AsArray(), i => i!["situacao"]!.ToString() == "NAO_COMPROVADO"
            && i["verificacao"]!.ToString().Contains("B: extra.pdf", StringComparison.Ordinal));
    }

    [Fact]
    public void Modelo_AceitaFolhaTextualAntigaEConcordaComParUnico()
    {
        var c = Cenario();
        c["diferencas"] = new JsonArray();
        c["pares"]!.AsArray().RemoveAt(0);
        c["pares"]![0]!["a"] = "arquitetura.pdf p. 2";
        var dados = ModeloComparativo.Montar(Dados(), c);
        Assert.Equal(ModeloComparativo.Iguais, ModeloComparativo.ResultadoDe(dados));
        Assert.Contains("no par comparado", dados["conclusao"]!.ToString());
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

    /// <summary>Uma skill de mentira do comparativo (os arquivos que a localização exige) num plugin com manifesto. O manifesto fica onde
    /// cada programa lê: <c>.codex-plugin</c>, <c>.claude-plugin</c> ou, no Antigravity, a raiz do plugin.</summary>
    static string PluginFalso(string pasta, Provedor p, string versao = "1.0.0", string? raiz = null)
    {
        var nome = OrquestradorComparativo.NomeDoPlugin(p);
        raiz ??= Path.Combine(pasta, "kit", "01 - PLUGINS", "plugins", nome);
        var skill = Path.Combine(raiz, "skills", nome);
        foreach (var a in OrquestradorComparativo.ArquivosDaSkill)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(skill, a))!);
            File.WriteAllText(Path.Combine(skill, a), "// falso");
        }
        var manifesto = p switch
        {
            Provedor.ChatGpt => Path.Combine(raiz, ".codex-plugin", "plugin.json"),
            Provedor.Claude => Path.Combine(raiz, ".claude-plugin", "plugin.json"),
            Provedor.Antigravity => Path.Combine(raiz, "plugin.json"),
            _ => throw new ArgumentOutOfRangeException(nameof(p)),
        };
        Directory.CreateDirectory(Path.GetDirectoryName(manifesto)!);
        File.WriteAllText(manifesto, $$"""{"name":"{{nome}}","version":"{{versao}}"}""");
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
        pecas = p switch
        {
            Provedor.ChatGpt => pecas with { ComparativoChatGpt = skill, VersaoComparativoChatGpt = "1.0.0" },
            Provedor.Claude => pecas with { ComparativoClaude = skill, VersaoComparativoClaude = "1.0.0" },
            // O agente falso também faz o papel do agy (usage e a sessão em stream-json).
            Provedor.Antigravity => pecas with { Antigravity = Ambiente.AgenteFalso, ComparativoAntigravity = skill, VersaoComparativoAntigravity = "1.0.0" },
            _ => throw new ArgumentOutOfRangeException(nameof(p)),
        };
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
    [InlineData(Provedor.Antigravity)]
    public async Task Orquestracao_EntregaDaIaViraRelatorio(Provedor p)
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-orq-" + Provedores.Sufixo(p));
        var (orq, pedido) = Montar(pasta, p);
        AjustesDoComparativo.EscolherPerfil(pedido.RaizDados, p, p switch
        {
            Provedor.ChatGpt => new("gpt-6.1-sol", "high"),
            Provedor.Claude => new("claude-opus-5-5", "high"),
            Provedor.Antigravity => new("gemini-4-neon", "high"),
            _ => throw new ArgumentOutOfRangeException(nameof(p)),
        });
        // Chaves do Google herdadas do ambiente nunca chegam ao agy: o comparativo usa só a conta dele.
        if (p == Provedor.Antigravity)
            orq = new OrquestradorComparativo
            {
                AmbienteExtra = new Dictionary<string, string>(orq.AmbienteExtra!) { ["GEMINI_API_KEY"] = "chave-ficticia", ["GOOGLE_API_KEY"] = "chave-ficticia", ["GOOGLE_CLOUD_PROJECT"] = "projeto-ficticio" },
                Tarefa = null,
            };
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
        var execucao = JsonNode.Parse(File.ReadAllText(Path.Combine(fim.Pasta, "execucao.json")))!;
        var sessao = File.ReadAllText(Path.Combine(fim.Pasta, "sessao.jsonl"));
        switch (p)
        {
            case Provedor.Claude:
                Assert.Equal("claude-opus-5-5", args[args.IndexOf("--model") + 1]);
                Assert.Equal("high", args[args.IndexOf("--effort") + 1]);
                Assert.Contains(Path.Combine(fim.Pasta, "plugin-da-execucao"), args);
                var manifesto = JsonNode.Parse(File.ReadAllText(Path.Combine(fim.Pasta, "plugin-da-execucao", ".claude-plugin", "plugin.json")))!;
                Assert.Equal("comparativo-claude-exec", manifesto["name"]!.ToString());
                Assert.Equal(File.ReadAllText(Path.Combine(fim.Pasta, "pedido.txt")), chamada["entrada"]!.ToString());
                break;
            case Provedor.ChatGpt:
                Assert.Equal("exec", args[0]);
                Assert.Contains("model_context_window=500000", args);
                Assert.Contains("model=\"gpt-6.1-sol\"", args);
                Assert.Contains("model_reasoning_effort=\"high\"", args);
                Assert.Equal(File.ReadAllText(Path.Combine(fim.Pasta, "pedido.txt")), chamada["entrada"]!.ToString());
                break;
            case Provedor.Antigravity:
                // O agy como na análise: o nível no nome do modelo, stream-json nos dois sentidos, sem perguntas e o pedido pela entrada padrão.
                Assert.Equal(["--model", "gemini-4-neon-high", "--output-format", "stream-json", "--input-format", "stream-json",
                    "--dangerously-skip-permissions", "--disable-slash-commands", "-p="], args);
                var mensagem = JsonNode.Parse(chamada["entrada"]!.ToString())!;
                Assert.Equal("user", mensagem["event"]!.ToString());
                Assert.Equal(File.ReadAllText(Path.Combine(fim.Pasta, "pedido.txt")), mensagem["message"]!["content"]!.ToString());
                Assert.EndsWith("\n", chamada["entrada"]!.ToString());
                Assert.Contains("Use a skill do plugin comparativo-antigravity", chamada["pedido"]!.ToString());
                Assert.Equal(Ambiente.AgenteFalso, chamada["agy"]!.ToString());
                Assert.Empty(chamada["chaves"]!.AsArray());
                // O plugin do agy traz o manifesto na raiz; a cópia mantém o nome (não entra como plugin, o pedido manda ler o SKILL.md dela).
                Assert.Equal("comparativo-antigravity",
                    JsonNode.Parse(File.ReadAllText(Path.Combine(fim.Pasta, "plugin-da-execucao", "plugin.json")))!["name"]!.ToString());
                // Do stream-json: a conversa e o modelo efetivo no registro; os trechos de texto em andamento ficam fora do sessao.jsonl.
                Assert.True(Guid.TryParse(execucao["sessao"]!.ToString(), out _));
                Assert.Equal("gemini-4-neon-high", execucao["modelo_efetivo"]!.ToString());
                Assert.Equal("gemini-4-neon", execucao["modelo"]!.ToString());
                Assert.DoesNotContain("trecho em andamento", sessao);
                Assert.Contains("\"status\":\"SUCCESS\"", sessao);
                Assert.Contains("\"state\":\"DONE\"", sessao);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(p));
        }
        Assert.Equal("high", perfil["esforco"]!.ToString());
        var entrada = JsonNode.Parse(File.ReadAllText(Path.Combine(fim.Pasta, "entrada-comparativo.json")))!;
        Assert.Equal(64, entrada["projeto_a"]!["pecas"]![0]!["sha256"]!.ToString().Length);
        // A autorização de dados nomeia o plugin do comparativo e o serviço que de fato trata as peças.
        Assert.Contains("plugin " + OrquestradorComparativo.NomeDoPlugin(p) + " podem tratar " + p switch
        {
            Provedor.ChatGpt => "na OpenAI", Provedor.Claude => "na Anthropic", Provedor.Antigravity => "no Google",
            _ => throw new ArgumentOutOfRangeException(nameof(p)),
        }, entrada["tratamento_dos_dados"]!.ToString());
        Assert.Equal("concluida", execucao["situacao"]!.ToString());
        Assert.Equal(OrquestradorComparativo.NomeDoPlugin(p), execucao["plugin"]!.ToString());
        Assert.Equal(Provedores.Sufixo(p), execucao["provedor"]!.ToString());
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
    [InlineData(Provedor.Antigravity, "outra-execucao")]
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
    public async Task Antigravity_SemContaGoogleNaoChamaAIaEGeraRelatorio()
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-agy-sem-conta");
        var (orq, pedido) = Montar(pasta, Provedor.Antigravity, c => c["sem_conta"] = true);
        var linhas = new List<string>();
        var fim = await Ambiente.Com(orq.ExecutarAsync(pedido, new Progress<string>(l => { lock (linhas) linhas.Add(l); }), CancellationToken.None), Limite);
        Assert.Equal("sem_resultado", fim.Situacao);
        Assert.Equal(ModeloComparativo.Inconclusivo, fim.Resultado);
        Assert.Contains("conta Google não está conectada no Antigravity (agy)", fim.Mensagem);
        Assert.False(File.Exists(Path.Combine(fim.Pasta, "chamadas-comparativo.jsonl")));
        Importar(JsonNode.Parse(File.ReadAllText(fim.Dados!))!.AsObject(), pasta);
    }

    [Fact]
    public async Task Antigravity_SemOAgyInstaladoNaoChamaAIaEGeraRelatorio()
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-agy-ausente");
        var (orq, pedido) = Montar(pasta, Provedor.Antigravity);
        // O Codex e o Claude Code instalados não servem ao comparativo do Antigravity.
        pedido = pedido with { Pecas = pedido.Pecas with { Antigravity = null } };
        Assert.Equal("Instale o Antigravity CLI (agy) e entre com a conta Google pelo navegador.", OrquestradorComparativo.MotivoDoPlugin(Provedor.Antigravity, pedido.Pecas));
        var fim = await Ambiente.Com(orq.ExecutarAsync(pedido, new Progress<string>(), CancellationToken.None), Limite);
        Assert.Equal("sem_resultado", fim.Situacao);
        Assert.Contains("Antigravity CLI (agy)", fim.Mensagem);
        Assert.False(File.Exists(Path.Combine(fim.Pasta, "chamadas-comparativo.jsonl")));
        Importar(JsonNode.Parse(File.ReadAllText(fim.Dados!))!.AsObject(), pasta);
    }

    /// <summary>A recusa de cota do agy vem no <c>result</c> do stream-json ou só no canal de erros; nos dois casos o motivo é a cota.</summary>
    [Theory]
    [InlineData("cota")]
    [InlineData("cota_no_erro")]
    public async Task Antigravity_CotaEsgotadaViraMotivoDoRelatorio(string cenario)
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-agy-" + cenario.Replace('_', '-'));
        var (orq, pedido) = Montar(pasta, Provedor.Antigravity, c => c[cenario] = true);
        var fim = await Ambiente.Com(orq.ExecutarAsync(pedido, new Progress<string>(), CancellationToken.None), Limite);
        Assert.Equal("sem_resultado", fim.Situacao);
        Assert.Contains("a cota da conta Google no Antigravity (agy) se esgotou", fim.Mensagem, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("código", fim.Mensagem);
        var execucao = JsonNode.Parse(File.ReadAllText(Path.Combine(fim.Pasta, "execucao.json")))!;
        Assert.True(execucao["cota_esgotada"]!.GetValue<bool>());
        Assert.Single(File.ReadAllLines(Path.Combine(fim.Pasta, "chamadas-comparativo.jsonl")));
        var dados = JsonNode.Parse(File.ReadAllText(fim.Dados!))!.AsObject();
        Assert.Contains("cota da conta Google", dados.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Importar(dados, pasta);
    }

    [Fact]
    public async Task Antigravity_ErroDoServicoViraMotivoDoRelatorio()
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-agy-erro");
        var (orq, pedido) = Montar(pasta, Provedor.Antigravity, c => c["erro"] = "model  not found:\n gemini-4-inexistente-medium.");
        var fim = await Ambiente.Com(orq.ExecutarAsync(pedido, new Progress<string>(), CancellationToken.None), Limite);
        Assert.Equal("sem_resultado", fim.Situacao);
        Assert.Equal("O Antigravity encerrou a sessão com erro antes de entregar o resultado: model not found: gemini-4-inexistente-medium.", fim.Mensagem);
        var execucao = JsonNode.Parse(File.ReadAllText(Path.Combine(fim.Pasta, "execucao.json")))!;
        Assert.Null(execucao["cota_esgotada"]);
        Assert.Equal("model not found: gemini-4-inexistente-medium", execucao["erro_do_servico"]!.ToString());
        Importar(JsonNode.Parse(File.ReadAllText(fim.Dados!))!.AsObject(), pasta);
    }

    /// <summary>A leitura da saída: só o agy tem os trechos em andamento e o erro do result; a recusa de cota vale para os três.</summary>
    [Fact]
    public void LeituraDaSessao_PorProvedor()
    {
        var agy = new OrquestradorComparativo.LeituraDaSessao(Provedor.Antigravity);
        Assert.True(agy.Saida("""{"event":"init","conversation_id":"08c9e8fa-ff52-4335-8981-c814b29e55d1","init":{"model":"gemini-4-carbon-medium","cwd":"C:\\x"}}"""));
        Assert.False(agy.Saida("""{"event":"step_update","step_update":{"conversation_id":"08c9e8fa-ff52-4335-8981-c814b29e55d1","step_index":5,"state":"ACTIVE","step_type":"agent_response","text_delta":"ok"}}"""));
        Assert.True(agy.Saida("""{"event":"step_update","step_update":{"conversation_id":"08c9e8fa-ff52-4335-8981-c814b29e55d1","step_index":6,"state":"ACTIVE","tool_name":"run_command"}}"""));
        Assert.True(agy.Saida("texto fora do JSON"));
        Assert.Equal("08c9e8fa-ff52-4335-8981-c814b29e55d1", agy.Sessao);
        Assert.Equal("gemini-4-carbon-medium", agy.ModeloEfetivo);
        Assert.False(agy.Cota);
        agy.Erro("aviso qualquer sobre quota de disco");
        Assert.False(agy.Cota);
        Assert.True(agy.Saida("""{"event":"result","result":{"conversation_id":"08c9e8fa-ff52-4335-8981-c814b29e55d1","status":"ERROR","error":"RESOURCE_EXHAUSTED: quota exhausted"}}"""));
        Assert.True(agy.Cota);
        Assert.Equal("RESOURCE_EXHAUSTED: quota exhausted", agy.ErroDoServico);

        var codex = new OrquestradorComparativo.LeituraDaSessao(Provedor.ChatGpt);
        codex.Erro("Error: RESOURCE_EXHAUSTED: quota exceeded");
        Assert.False(codex.Cota);
        Assert.True(codex.Saida("""{"type":"turn.failed","error":{"code":"usage_limit_reached","message":"limite"}}"""));
        Assert.True(codex.Cota);
        Assert.Null(codex.ErroDoServico);

        var claude = new OrquestradorComparativo.LeituraDaSessao(Provedor.Claude);
        Assert.True(claude.Saida("""{"type":"rate_limit_event","rate_limit_info":{"status":"rejected"}}"""));
        Assert.True(claude.Cota);
    }

    /// <summary>Os três provedores são tratados um a um: nenhum cai no plugin, no programa ou no perfil de outro.</summary>
    [Fact]
    public void OsTresProvedoresTemPluginProgramaEPerfilProprios()
    {
        Assert.Equal(["comparativo-chatgpt", "comparativo-claude", "comparativo-antigravity"],
            new[] { Provedor.ChatGpt, Provedor.Claude, Provedor.Antigravity }.Select(OrquestradorComparativo.NomeDoPlugin));
        Assert.Equal(new PerfilComparativo("gpt-6.1-terra", "medium"), AjustesDoComparativo.Padrao(Provedor.ChatGpt));
        Assert.Equal(new PerfilComparativo("claude-sonnet-5-5", "medium"), AjustesDoComparativo.Padrao(Provedor.Claude));
        Assert.Equal(new PerfilComparativo("gemini-4-carbon", "medium"), AjustesDoComparativo.Padrao(Provedor.Antigravity));
        foreach (var p in Provedores.DaAnalise) Assert.True(OrquestradorComparativo.PerfilValido(p, AjustesDoComparativo.Padrao(p)));
        // Sem nenhum programa instalado, cada provedor pede o seu.
        var nada = new Pecas(null, null);
        Assert.Contains("Codex", OrquestradorComparativo.MotivoDoPlugin(Provedor.ChatGpt, nada));
        Assert.Contains("Claude Code", OrquestradorComparativo.MotivoDoPlugin(Provedor.Claude, nada));
        Assert.Contains("Antigravity CLI (agy)", OrquestradorComparativo.MotivoDoPlugin(Provedor.Antigravity, nada));
        // Com o Codex e o Claude Code instalados, o comparativo do Antigravity continua pedindo o agy; com o agy, pede o plugin dele.
        var semAgy = new Pecas("codex.exe", "claude.exe") { Node = "node.exe", ComparativoChatGpt = "x", ComparativoClaude = "x" };
        Assert.Contains("Antigravity CLI (agy)", OrquestradorComparativo.MotivoDoPlugin(Provedor.Antigravity, semAgy));
        Assert.Contains("comparativo-antigravity", OrquestradorComparativo.MotivoDoPlugin(Provedor.Antigravity, semAgy with { Antigravity = "agy.exe" }));
        Assert.Null(OrquestradorComparativo.MotivoDoPlugin(Provedor.Antigravity, semAgy with { Antigravity = "agy.exe", ComparativoAntigravity = "x" }));
        Assert.Null(OrquestradorComparativo.MotivoDoPlugin(Provedor.ChatGpt, semAgy));
        Assert.Null(OrquestradorComparativo.MotivoDoPlugin(Provedor.Claude, semAgy));
    }

    [Theory]
    [InlineData("gemini-4-carbon", "medium", true)]
    [InlineData("gemini-4-neon", "xhigh", true)]
    [InlineData("gemini-4-carbon-medium", "medium", false)] // o nível não vai no modelo: o Editor o acrescenta na linha de comando
    [InlineData("gemini-4-carbon", "max", false)]
    [InlineData("claude-sonnet-5-5", "medium", false)]
    [InlineData("gpt-6.1-terra", "medium", false)]
    [InlineData("gemini-4 carbon", "medium", false)]
    public void Antigravity_PerfilValido(string modelo, string esforco, bool valido) =>
        Assert.Equal(valido, OrquestradorComparativo.PerfilValido(Provedor.Antigravity, new(modelo, esforco)));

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

    [Theory]
    [InlineData(Provedor.Claude)]
    [InlineData(Provedor.Antigravity)]
    public async Task Orquestracao_CancelarEncerraASessao(Provedor p)
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-orq-cancelar-" + Provedores.Sufixo(p));
        var (orq, pedido) = Montar(pasta, p, c => c["dormir"] = true);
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

    [Theory]
    [InlineData("{\"claude\":{\"modelo\":\"claude-sonnet-5-5\"")]
    [InlineData("[]")]
    [InlineData("{\"plugin\":\"chatgpt\",\"plugin\":\"claude\"}")]
    [InlineData("{\"claude\":{\"modelo\":\"claude-x\",\"modelo\":\"claude-y\",\"esforco\":\"low\"}}")]
    public void Ajustes_PerfilInvalidoAbreComPadraoSemSobrescreverOOriginal(string conteudo)
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-ajustes-invalido");
        var arquivo = Path.Combine(pasta, "comparativo.local.json");
        File.WriteAllText(arquivo, conteudo);
        Assert.Equal(Provedor.ChatGpt, AjustesDoComparativo.Plugin(pasta));
        Assert.Equal(AjustesDoComparativo.Padrao(Provedor.Claude), AjustesDoComparativo.Perfil(pasta, Provedor.Claude));
        Assert.Throws<IOException>(() => AjustesDoComparativo.EscolherPlugin(pasta, Provedor.Antigravity));
        Assert.Throws<IOException>(() => AjustesDoComparativo.EscolherPerfil(pasta, Provedor.Claude,
            new PerfilComparativo("claude-opus-5-5", "xhigh")));
        Assert.Equal(conteudo, File.ReadAllText(arquivo));
        Assert.Empty(Directory.GetFiles(pasta, "*.tmp"));
    }

    [Fact]
    public void Ajustes_AntigravityTemPluginEPerfilProprios()
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-ajustes-agy");
        Assert.Equal(new PerfilComparativo("gemini-4-carbon", "medium"), AjustesDoComparativo.Perfil(pasta, Provedor.Antigravity));
        AjustesDoComparativo.EscolherPlugin(pasta, Provedor.Antigravity);
        AjustesDoComparativo.EscolherPerfil(pasta, Provedor.Antigravity, new("gemini-4-hydrogen", "xhigh"));
        AjustesDoComparativo.EscolherPerfil(pasta, Provedor.Claude, new("claude-opus-5-5", "max"));
        Assert.Equal(Provedor.Antigravity, AjustesDoComparativo.Plugin(pasta));
        Assert.Equal(new PerfilComparativo("gemini-4-hydrogen", "xhigh"), AjustesDoComparativo.Perfil(pasta, Provedor.Antigravity));
        // O perfil de um provedor não vaza para o outro.
        Assert.Equal(new PerfilComparativo("claude-opus-5-5", "max"), AjustesDoComparativo.Perfil(pasta, Provedor.Claude));
        Assert.Equal(AjustesDoComparativo.Padrao(Provedor.ChatGpt), AjustesDoComparativo.Perfil(pasta, Provedor.ChatGpt));
        var gravado = JsonNode.Parse(File.ReadAllText(Path.Combine(pasta, "comparativo.local.json")))!;
        Assert.Equal("antigravity", gravado["plugin"]!.ToString());
        Assert.Equal("gemini-4-hydrogen", gravado["antigravity"]!["modelo"]!.ToString());
        // De volta ao padrão, a escolha sai do arquivo.
        AjustesDoComparativo.EscolherPerfil(pasta, Provedor.Antigravity, AjustesDoComparativo.Padrao(Provedor.Antigravity));
        Assert.Null(JsonNode.Parse(File.ReadAllText(Path.Combine(pasta, "comparativo.local.json")))!["antigravity"]);
        // Perfil que o agy recusaria (modelo do Claude, ou nível que o Gemini não tem): vale o padrão.
        File.WriteAllText(Path.Combine(pasta, "comparativo.local.json"), """{"plugin":"antigravity","antigravity":{"modelo":"claude-opus-5-5","esforco":"high"}}""");
        Assert.Equal(Provedor.Antigravity, AjustesDoComparativo.Plugin(pasta));
        Assert.Equal(AjustesDoComparativo.Padrao(Provedor.Antigravity), AjustesDoComparativo.Perfil(pasta, Provedor.Antigravity));
        File.WriteAllText(Path.Combine(pasta, "comparativo.local.json"), """{"antigravity":{"modelo":"gemini-4-neon","esforco":"max"}}""");
        Assert.Equal(AjustesDoComparativo.Padrao(Provedor.Antigravity), AjustesDoComparativo.Perfil(pasta, Provedor.Antigravity));
        // Provedor desconhecido no arquivo: o ChatGPT, como sem escolha.
        File.WriteAllText(Path.Combine(pasta, "comparativo.local.json"), """{"plugin":"gemini"}""");
        Assert.Equal(Provedor.ChatGpt, AjustesDoComparativo.Plugin(pasta));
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
        // Sem o plugin do Antigravity no kit, o do Codex e o do Claude não servem a ele.
        Assert.Null(pecas.ComparativoAntigravity);
        Assert.Null(pecas.VersaoComparativoAntigravity);
        // A ausência de um arquivo obrigatório invalida o plugin nesta instalação isolada.
        File.Delete(Path.Combine(claude, "scripts", "conferir-comparacao.mjs"));
        Assert.Null(Localizacao.Ler(o).ComparativoClaude);
    }

    /// <summary>2026-12-21: o comparativo-antigravity é lido do kit (o manifesto é o plugin.json da raiz, como o agy lê) ou dos plugins do
    /// Antigravity (<c>~\.gemini\config\plugins</c>); vale a maior versão.</summary>
    [Fact]
    public void Localizacao_AchaOComparativoDoAntigravityNoKitENosPluginsDoAgy()
    {
        using var pasta = Ambiente.PastaDeTeste("cmp-localizar-agy");
        var noKit = PluginFalso(pasta, Provedor.Antigravity, "1.0.0");
        var gemini = Path.Combine(pasta, ".gemini");
        var o = new OpcoesLocalizacao(Path.Combine(pasta, "local"), Path.Combine(pasta, "codex-home"), [], Path.Combine(pasta, "kit"), null,
            Path.Combine(pasta, ".claude"), null) { PastaKitAnalise = Path.Combine(pasta, "kit"), PastaGemini = gemini };
        var pecas = Localizacao.Ler(o);
        Assert.Equal(noKit, pecas.ComparativoAntigravity);
        Assert.Equal("1.0.0", pecas.VersaoComparativoAntigravity);
        Assert.Equal(noKit, pecas.SkillDoComparativo(Provedor.Antigravity));
        Assert.Null(pecas.ComparativoChatGpt);
        Assert.Null(pecas.ComparativoClaude);
        // Sem o agy instalado, o plugin é achado, mas o comparativo pede o programa.
        Assert.Null(pecas.Antigravity);
        Assert.Contains("Antigravity CLI (agy)", OrquestradorComparativo.MotivoDoPlugin(Provedor.Antigravity, pecas));

        // Instalado nos plugins do Antigravity com versão maior: vale ele.
        var instalado = PluginFalso(pasta, Provedor.Antigravity, "1.0.1", Path.Combine(gemini, "config", "plugins", "comparativo-antigravity"));
        pecas = Localizacao.Ler(o);
        Assert.Equal(instalado, pecas.ComparativoAntigravity);
        Assert.Equal("1.0.1", pecas.VersaoComparativoAntigravity);
        // Sem a pasta .gemini informada (testes antigos e instalações sem o agy), só o kit é procurado.
        Assert.Equal(noKit, Localizacao.Ler(o with { PastaGemini = null }).ComparativoAntigravity);

        // O manifesto no lugar dos outros programas não vale para o agy; nem a falta de um arquivo obrigatório.
        File.Delete(Path.Combine(gemini, "config", "plugins", "comparativo-antigravity", "plugin.json"));
        File.Move(Path.Combine(pasta, "kit", "01 - PLUGINS", "plugins", "comparativo-antigravity", "plugin.json"),
            Path.Combine(Directory.CreateDirectory(Path.Combine(pasta, "kit", "01 - PLUGINS", "plugins", "comparativo-antigravity", ".claude-plugin")).FullName, "plugin.json"));
        Assert.Null(Localizacao.Ler(o).ComparativoAntigravity);
    }
}
