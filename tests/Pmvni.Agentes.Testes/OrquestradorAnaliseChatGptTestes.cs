using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Pmvni.Imoveis.Testes;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Agentes.Testes;

public partial class OrquestradorTestes
{
    [Fact]
    public async Task CancelarAlcancaOAgenteQueNaoLeAEntrada()
    {
        using var pasta = Ambiente.PastaDeTeste("entrada-bloqueada");
        var cronometro = System.Diagnostics.Stopwatch.StartNew();
        using var execucao = ExecucaoProcesso.Iniciar(Ambiente.AgenteFalso, ["teste-entrada-bloqueada"], pasta,
            new string('x', 2_000_000), _ => { }, _ => { }, _ => { });
        execucao.Cancelar();
        await execucao.Fim.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.True(cronometro.Elapsed < TimeSpan.FromSeconds(5), "O envio do pedido impediu o cancelamento.");
    }

    [Fact]
    public async Task LinhaTruncadaAvisaUmaVezEMantemAsLinhasSeguintes()
    {
        using var pasta = Ambiente.PastaDeTeste("linha-truncada");
        var linhas = new List<string>();
        var avisos = 0;
        using var execucao = ExecucaoProcesso.Iniciar(Ambiente.AgenteFalso, ["teste-linha-grande"], pasta,
            null, _ => { }, linhas.Add, _ => { }, limiteLinha: 64, aoInterromperLeitura: () => avisos++);
        Assert.Equal(0, await execucao.Fim.WaitAsync(Limite));
        Assert.Equal([new string('x', 64) + ExecucaoProcesso.MarcaLinhaTruncada, "próxima"], linhas);
        Assert.Equal(1, avisos);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    public async Task ComandoComJson_PreservaOObjetoEOAvisoEmCanaisDistintos(int codigo, bool muitosAvisos)
    {
        using var pasta = Ambiente.PastaDeTeste("canais-json");
        const string json = """{"loggedIn":true,"authMethod":"claude.ai"}""";
        const string aviso = "aviso do programa";
        var cenario = Ambiente.CenarioAjustado(pasta, "ok", o =>
        {
            o["eventos"] = new JsonArray(json);
            o["erro"] = new JsonArray(aviso);
            o["delivery"] = "ausente";
            o["codigo"] = codigo;
            if (muitosAvisos) o["inundacao_erro_mb"] = 1;
        });
        void Configurar(IDictionary<string, string?> env)
        {
            AmbienteFilho.Aplicar(env, Provedor.ChatGpt, ModoAcesso.Conta, null);
            env["AGENTE_FALSO_CENARIO"] = cenario;
        }

        var canais = await ExecucaoProcesso.RodarSeparadoAsync(Ambiente.AgenteFalso, ["exec"], pasta, Configurar, Limite, CancellationToken.None);
        Assert.Equal(codigo, canais.Codigo);
        Assert.Equal(json, canais.Saida);
        if (muitosAvisos)
        {
            Assert.StartsWith(aviso, canais.Erro);
            Assert.InRange(canais.Erro.Length, 250 * 1024, 256 * 1024);
            return;
        }
        Assert.Equal(aviso, canais.Erro);

        var conjunto = await ExecucaoProcesso.RodarAsync(Ambiente.AgenteFalso, ["exec"], pasta, Configurar, Limite, CancellationToken.None);
        Assert.Equal(codigo, conjunto.Codigo);
        Assert.Contains(json, conjunto.Saida);
        Assert.Contains(aviso, conjunto.Saida);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnaliseChatGpt_GeradorEncontraManifestoDaCopiaSemPerderPlanoDaRetomada(bool antiga)
    {
        using var c = new Cena("manifesto-codex", "ok", Provedor.ChatGpt);
        var pacote = Path.Combine(c.Pasta, "kit", "analise-chatgpt");
        var skill = Path.Combine(pacote, "skills", "analise-chatgpt");
        var pasta = Path.Combine(c.Pasta, "execucao");
        const string manifesto = """{"name":"analise-chatgpt","version":"1.1.22"}""";
        const string plano = """[{"id":1,"modelo":"terra","esforco":"low"}]""";
        const string anterior = """[{"id":1,"modelo":"sol","esforco":"medium"}]""";
        static void Gravar(string arquivo, string valor)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
            File.WriteAllText(arquivo, valor);
        }
        Gravar(Path.Combine(pacote, ".codex-plugin", "plugin.json"), manifesto);
        Gravar(Path.Combine(pacote, "plugin.json"), manifesto);
        Gravar(Path.Combine(skill, "SKILL.md"), "Teste");
        Gravar(Path.Combine(skill, "scripts", "gerar-rpmvni.mjs"), "// gerador");
        Gravar(Path.Combine(skill, "references", "grupos.json"), plano);
        var raiz = Path.Combine(pasta, PerfisDoPlugin.PastaDaCopia);
        if (antiga)
        {
            Gravar(Path.Combine(raiz, "SKILL.md"), "Cópia antiga");
            Gravar(Path.Combine(raiz, "references", "grupos.json"), anterior);
        }
        var copia = PerfisDoPlugin.PrepararExecucao(skill, pasta, c.Pasta, antiga);
        var raizDoGerador = Path.GetFullPath(Path.Combine(copia, "scripts", "..", "..", ".."));
        Assert.NotEqual(pacote, raizDoGerador);
        Assert.True(File.Exists(Path.Combine(copia, "scripts", "gerar-rpmvni.mjs")));
        Assert.Equal(manifesto, File.ReadAllText(Path.Combine(raizDoGerador, ".codex-plugin", "plugin.json")));
        Assert.Equal(manifesto, File.ReadAllText(Path.Combine(raizDoGerador, "plugin.json")));
        Assert.Equal(antiga ? anterior : plano, File.ReadAllText(Path.Combine(copia, "references", "grupos.json")));
        Assert.Equal(copia, PerfisDoPlugin.PrepararExecucao(skill, pasta, c.Pasta, true));
        if (antiga) Assert.Equal("Cópia antiga", File.ReadAllText(Path.Combine(raiz, "SKILL.md")));
        Assert.Throws<InvalidDataException>(() => PerfisDoPlugin.PrepararExecucao(skill, Path.Combine(pacote, "execucao"), c.Pasta, false));
    }

    [Fact]
    public void AnaliseChatGpt_PerfisSeparadosPorGrupoAuditoriaEExecucao()
    {
        using var c = new Cena("perfis-do-plugin", "ok", Provedor.ChatGpt);
        var skill = Path.Combine(c.Pasta, "skill");
        var refs = Directory.CreateDirectory(Path.Combine(skill, "references")).FullName;
        const string plano = """[{"id":1,"modelo":"terra","esforco":"low"},{"id":2,"modelo":"terra","esforco":"medium"}]""";
        const string auditoria = """{"modelo":"terra","esforco":"high"}""";
        File.WriteAllText(Path.Combine(refs, "grupos.json"), plano);
        File.WriteAllText(Path.Combine(refs, "perfil-auditoria.json"), auditoria);
        var padrao = new PerfilDoPlugin("terra", "low");
        var sol = new PerfilDoPlugin("sol", "medium");
        PerfisDoPlugin.Escolher(c.Pasta, "1", sol, padrao);
        PerfisDoPlugin.Escolher(c.Pasta, PerfisDoPlugin.Auditoria, sol, new("terra", "high"));
        var pasta = Path.Combine(c.Pasta, "execucao1");
        var copia = PerfisDoPlugin.PrepararExecucao(skill, pasta, c.Pasta, false);
        JsonNode Ler(string raiz, string arquivo) => JsonNode.Parse(File.ReadAllText(Path.Combine(raiz, "references", arquivo)))!;
        Assert.Equal(sol, PerfilDoPlugin.Ler(Ler(copia, "grupos.json")[0]!));
        Assert.Equal(new PerfilDoPlugin("terra","medium"), PerfilDoPlugin.Ler(Ler(copia, "grupos.json")[1]!));
        Assert.Equal(sol, PerfilDoPlugin.Ler(Ler(copia, "perfil-auditoria.json")));
        PerfisDoPlugin.Escolher(c.Pasta, "1", padrao, padrao);
        var retomada = PerfisDoPlugin.PrepararExecucao(skill, pasta, c.Pasta, true);
        Assert.Equal(sol, PerfilDoPlugin.Ler(Ler(retomada, "grupos.json")[0]!));
        var nova = PerfisDoPlugin.PrepararExecucao(skill, Path.Combine(c.Pasta, "execucao2"), c.Pasta, false);
        Assert.Equal(padrao, PerfilDoPlugin.Ler(Ler(nova, "grupos.json")[0]!));
        Assert.Equal(plano, File.ReadAllText(Path.Combine(refs, "grupos.json")));
        Assert.Equal(auditoria, File.ReadAllText(Path.Combine(refs, "perfil-auditoria.json")));
    }

    [Fact]
    public void AnaliseChatGpt_PdfSemConsultaDiretaPreservaAnexoEMostraAusenciaDoMapa()
    {
        using var c = new Cena("pdf-territorial", "ok", Provedor.ChatGpt);
        var exemplo = Ambiente.Corpus("curto.json");
        var pacote = Importador.Importar(File.ReadAllBytes(exemplo), exemplo, ModeloOficial.Carregar(), ContextoUsuario.Atual());
        var png = ModeloOficial.LerArquivo("exemplo_mapa.png");
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(png));
        var nome = $"mapa-pdf-{hash}.png";
        var shaPdf = new string('d', 64);
        var arquivo = "anexo-02.pdf";
        var mapa = new { arquivo_png = nome, sha256_png = hash, sha256_pdf = shaPdf, pagina = 1, recorte = new[] { 0d, .4, 1, .6 } };
        void Salvar(string nomeArquivo, object dados) => File.WriteAllText(Path.Combine(c.Pasta, nomeArquivo), JsonSerializer.Serialize(dados));
        Salvar("entrada-editor.json", new { pecas = new[] { new { relativo = arquivo, sha256 = shaPdf } } });
        var consulta = new { modalidade = "RELATORIO_PDF", situacao = "CONSULTADA", resultado = "CANDIDATO", fonte = "Anexo 02, p. 1",
            relatorio = new { arquivo, sha256 = shaPdf, paginas = new[] { 1 } }, mapa_pdf = mapa };
        Salvar("consulta-qgis.json", consulta);
        Salvar("conferencia.json", new { consulta_qgis = consulta });
        Salvar(nome + ".json", mapa);
        File.WriteAllBytes(Path.Combine(c.Pasta,nome), png);
        var imagem = $"assets/{hash}.png";
        pacote = pacote with { Assets = new Dictionary<string, byte[]> { [imagem] = png } };
        var doc = pacote.Projeto.Documento;
        doc["_conferencia_chatgpt"] = JsonSerializer.SerializeToNode(new { consulta_qgis = consulta });
        doc["localizacao"] = JsonSerializer.SerializeToNode(new { situacao = "A_CONFIRMAR", imagem, origem_grafica = "relatorio_pdf" });
        var lacunas = new List<string>();
        ConteudoPacote Conferir() => OrquestradorAnalise.CompletarMapaDaEntrega(pacote, c.Pasta, Path.Combine(c.Pasta, "base-ausente"), default, lacunas);
        var completo = Conferir();
        Assert.Contains("não foi identificado", Assert.Single(lacunas));
        var local = completo.Projeto.Documento["localizacao"]!;
        Assert.Equal(MapaAusente.ChaveDoAviso, local["imagem"]!.GetValue<string>());
        Assert.NotNull(local["sem_mapa"]);
        Assert.Equal(png, completo.Assets[imagem]);
        Assert.Equal(arquivo, doc["_conferencia_chatgpt"]!["consulta_qgis"]!["relatorio"]!["arquivo"]!.ToString());
    }

    [Fact]
    public void AnaliseChatGpt_MapaNativoSemBaseUsaOAvisoENuncaRecusa()
    {
        using var c = new Cena("mapa-nativo", "ok", Provedor.ChatGpt);
        var exemplo = Ambiente.Corpus("curto.json");
        var pacote = Importador.Importar(File.ReadAllBytes(exemplo), exemplo, ModeloOficial.Carregar(), ContextoUsuario.Atual());
        var consulta = new { situacao = "CONSULTADA", resultado = "CANDIDATO", feicao = 12 };
        File.WriteAllText(Path.Combine(c.Pasta, "conferencia.json"), JsonSerializer.Serialize(new { consulta_qgis = consulta }));
        var doc = pacote.Projeto.Documento;
        doc["localizacao"] = JsonSerializer.SerializeToNode(new { situacao = "A_CONFIRMAR", texto = "Lote candidato.", fonte = "Consulta.", origem_grafica = "mapa_nativo" });
        var aviso = Path.Combine(c.Pasta, "aviso-mapa-indisponivel.png");
        File.WriteAllBytes(aviso, ModeloOficial.LerArquivo("exemplo_mapa.png"));
        var lacunas = new List<string>();
        var avisoSha = "assets/" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(aviso))) + ".png";
        var baseFicticia = Directory.CreateDirectory(Path.Combine(c.Pasta, "base-qgis")).FullName;
        var semDemora = TimeSpan.FromMilliseconds(300);
        // Cada falha da geração: a entrega segue com o aviso de mapa indisponível e o motivo curto (vira o "conferir" do item).
        foreach (var (pastaQgis, geracao, motivo) in new (string?, OrquestradorAnalise.GeracaoDoMapa?, string)[]
        {
            (null, null, "pasta da base QGIS não configurada"),
            (Path.Combine(c.Pasta, "base-ausente"), null, "pasta da base QGIS fora do alcance"),
            (baseFicticia, null, "não gerado automaticamente"),   // base vazia: a feição 12 não existe nela
            (baseFicticia, new((_, _, _, _, _) => throw new InvalidOperationException("Falha simulada ao rasterizar o SVG."), semDemora), "falha ao gerar o desenho"),
            (baseFicticia, new((_, _, _, _, t) => { Task.Delay(TimeSpan.FromSeconds(30), t).Wait(t); throw new InvalidOperationException(); }, semDemora), "tempo esgotado"),
        })
        {
            doc["localizacao"] = JsonSerializer.SerializeToNode(new { situacao = "A_CONFIRMAR", texto = "Lote candidato.", fonte = "Consulta.", origem_grafica = "mapa_nativo",
                dados = new[] { new { rotulo = "Inscrição", valor = "01.02.003.0004.001" } } });
            lacunas.Clear();
            var completo = OrquestradorAnalise.CompletarMapaDaEntrega(pacote, c.Pasta, pastaQgis, default, lacunas, aviso, geracao);
            var loc = completo.Projeto.Documento["localizacao"]!;
            var lacuna = Assert.Single(lacunas);
            Assert.StartsWith("mapa de localização não gerado automaticamente (", lacuna);
            Assert.Contains(motivo, lacuna);
            Assert.Equal(avisoSha, loc["imagem"]!.GetValue<string>());
            Assert.True(completo.Assets.ContainsKey(avisoSha));
            Assert.Null(loc["sem_mapa"]);            // a feição é conhecida: o mapa pode ser refeito depois pela janela do mapa
            Assert.Null(loc["origem_grafica"]);
            Assert.Equal("Lote candidato.", loc["texto"]!.GetValue<string>());   // a ficha e as observações da IA ficam
            Assert.Single(loc["dados"]!.AsArray());
        }

        // Sem feição identificada: o aviso e a lacuna registrada na seção.
        File.WriteAllText(Path.Combine(c.Pasta, "conferencia.json"), JsonSerializer.Serialize(new { consulta_qgis = new { situacao = "CONSULTADA", resultado = "CANDIDATO" } }));
        doc["localizacao"] = JsonSerializer.SerializeToNode(new { situacao = "A_CONFIRMAR", texto = "Lote candidato.", fonte = "Consulta.", origem_grafica = "mapa_nativo" });
        lacunas.Clear();
        var semFeicao = OrquestradorAnalise.CompletarMapaDaEntrega(pacote, c.Pasta, null, default, lacunas, aviso);
        Assert.NotNull(semFeicao.Projeto.Documento["localizacao"]!["sem_mapa"]);
        Assert.Contains("feição", Assert.Single(lacunas));
    }

    [Fact]
    public void AnaliseChatGpt_SemOPngDoPluginUsaOAvisoEmbutidoENuncaSemMapaSemImagem()
    {
        // 29/11/2026: sem o PNG do plugin, "sem_mapa" sem imagem era recusado pela conferência do modelo (o relatório não abria).
        using var c = new Cena("mapa-sem-aviso", "ok", Provedor.ChatGpt);
        var exemplo = Ambiente.Corpus("curto.json");
        var pacote = Importador.Importar(File.ReadAllBytes(exemplo), exemplo, ModeloOficial.Carregar(), ContextoUsuario.Atual());
        File.WriteAllText(Path.Combine(c.Pasta, "conferencia.json"), JsonSerializer.Serialize(new { consulta_qgis = new { situacao = "CONSULTADA", resultado = "CANDIDATO" } }));
        pacote.Projeto.Documento["localizacao"] = JsonSerializer.SerializeToNode(new { situacao = "A_CONFIRMAR", texto = "Lote candidato.", fonte = "Consulta.",
            origem_grafica = "mapa_nativo", dados = new[] { new { rotulo = "Inscrição", valor = "01" }, new { rotulo = "Lote", valor = "5" }, new { rotulo = "Zona", valor = "ZR" } } });
        var lacunas = new List<string>();
        var completo = OrquestradorAnalise.CompletarMapaDaEntrega(pacote, c.Pasta, null, default, lacunas, Path.Combine(c.Pasta, "nao-existe.png"));
        var loc = completo.Projeto.Documento["localizacao"]!;
        Assert.Equal(MapaAusente.ChaveDoAviso, loc["imagem"]!.GetValue<string>());
        Assert.Equal(MapaAusente.AvisoPng, completo.Assets[MapaAusente.ChaveDoAviso]);
        Assert.NotNull(loc["sem_mapa"]);
        Assert.Contains("feição", Assert.Single(lacunas));
        OrquestradorAnalise.ConferirLeituraDoRelatorio(completo, c.Pasta);   // renderiza no modelo rev18
    }

    [Theory]
    [InlineData("turn.failed", "usage_limit_reached", true)]
    [InlineData("error", "insufficient_quota", true)]
    [InlineData("error", "rate_limit_exceeded", false)]
    [InlineData("error", "timeout", false)]
    [InlineData("item.completed", "usage_limit_reached", false)]
    public void AnaliseChatGpt_CotaPrecisaDeRecusaDoServico(string tipo, string codigo, bool esperado)
    {
        var evento = new JsonObject { ["type"] = tipo, ["error"] = new JsonObject { ["code"] = codigo } };
        Assert.Equal(esperado, DiarioAnaliseChatGpt.RecusaCota(evento));
    }

    [Fact]
    public void AnaliseChatGpt_PlanoSoECompativelQuandoIgual()
    {
        // 2026-11-29: saiu a migração dos perfis "Sol"; o plano salvo só vale se for o mesmo do plugin.
        const string antigo = """[{"id":4,"secoes":[5,23],"modelo":"gpt-6.2-sol","esforco":"low"}]""";
        Assert.True(OrquestradorAnalise.PlanoCompativel(antigo, antigo));
        Assert.False(OrquestradorAnalise.PlanoCompativel(antigo, antigo.Replace("gpt-6.2-sol", "gpt-6.1-terra").Replace("low", "medium")));
        Assert.False(OrquestradorAnalise.PlanoCompativel(antigo, antigo.Replace("23", "24")));
        Assert.False(OrquestradorAnalise.PlanoCompativel("{", antigo));
    }

    [Fact]
    public void AnaliseChatGpt_ConfereDuasVistasDoTerraComFontesPerfilEPng()
    {
        using var c = new Cena("vistas-terra", "ok", Provedor.ChatGpt);
        var exemplo = Ambiente.Corpus("curto.json");
        var pacote = Importador.Importar(File.ReadAllBytes(exemplo), exemplo, ModeloOficial.Carregar(), ContextoUsuario.Atual());
        var bytes = ModeloOficial.LerArquivo("exemplo_mapa.png");
        var png = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        var imagem = $"assets/{png}.png";
        pacote = pacote with { Assets = new Dictionary<string, byte[]> { [imagem] = bytes } };
        File.WriteAllBytes(Path.Combine(c.Pasta, "vista.png"), bytes);
        File.WriteAllText(Path.Combine(c.Pasta, "geometria.svg"), "<svg/>");
        File.WriteAllText(Path.Combine(c.Pasta, "prancha.txt"), "Cota do projeto");
        object Fonte(string arquivo) => new { arquivo, sha256 = EstadoDisco.Ler(Path.Combine(c.Pasta, arquivo)).Sha256.ToLowerInvariant() };
        var painel = JsonSerializer.SerializeToNode(new { origem = "terra_vetorial", situacao = "conferida",
            arquivo_png = "vista.png", sha256_png = png, geometria = Fonte("geometria.svg"), fontes = new[] { Fonte("prancha.txt") },
            conferencia_visual = new { comparacao_fontes = "Orientação e cota conferidas", legibilidade = "Cota legível", largura_mm = 83 } })!;
        var grafica = JsonSerializer.SerializeToNode(new { modelo = "gpt-6.1-terra", esforco = "medium",
            perfil_efetivo = new { modelo = "gpt-6.1-terra", esforco = "medium", sessao = Guid.NewGuid(), fonte = "turn_context" } })!;
        var conferencia = new JsonObject { ["grafica"] = grafica };
        var doc = pacote.Projeto.Documento;
        doc["diagrama"] = new JsonObject();
        foreach (var nome in new[] { "mapa", "planta", "volumetria" })
        {
            var vista = new JsonObject { ["imagem"] = imagem };
            if (nome == "mapa") doc["localizacao"] = vista;
            else doc["diagrama"]![nome] = vista;
            grafica[nome] = painel.DeepClone();
        }
        var perfil = new PerfilDoPlugin("gpt-6.1-terra", "medium");
        IReadOnlyList<string> Conferir(PerfilDoPlugin? esperado = null) => OrquestradorAnalise.ConferirVistasGraficas(pacote, conferencia, c.Pasta, esperado ?? perfil, claude: false);
        Assert.Empty(Conferir());
        // O perfil vem de references/perfil-grafica.json do plugin: outro perfil esperado não confere; sem o arquivo, também não.
        Assert.Equal(2, Conferir(new PerfilDoPlugin("gpt-6.1-terra", "high")).Count);
        Assert.Equal(2, OrquestradorAnalise.ConferirVistasGraficas(pacote, conferencia, c.Pasta, null, claude: false).Count);
        grafica["perfil_efetivo"]!["esforco"] = "low";
        Assert.Equal(2, Conferir().Count);
        grafica["perfil_efetivo"]!["esforco"] = "medium";
        grafica["planta"]!["fontes"] = new JsonArray();
        Assert.Contains("a vista de implantação", Assert.Single(Conferir()));
        grafica["planta"] = painel.DeepClone();
        // C3: vista sem imagem não se confere (o Editor desenha o esquema nativo); não há mais exigência de recortes/implantacao.png.
        doc["diagrama"]!["planta"]!.AsObject().Remove("imagem");
        grafica["planta"]!["fontes"] = new JsonArray();
        Assert.Empty(Conferir());
        File.AppendAllText(Path.Combine(c.Pasta, "vista.png"), "alterado");
        Assert.Contains("volumetria", Assert.Single(Conferir()));
    }

    [Fact]
    public void AnaliseChatGpt_PerfilGraficoVemDoPlugin()
    {
        using var c = new Cena("perfil-grafica", "ok", Provedor.ChatGpt);
        var refs = Directory.CreateDirectory(Path.Combine(c.Pasta, "references")).FullName;
        Assert.Null(OrquestradorAnalise.LerPerfilGrafico(c.Pasta));
        File.WriteAllText(Path.Combine(refs, "perfil-grafica.json"), """{"modelo":"gpt-6.1-terra","esforco":"medium"}""");
        Assert.Equal(new PerfilDoPlugin("gpt-6.1-terra", "medium"), OrquestradorAnalise.LerPerfilGrafico(c.Pasta));
        File.WriteAllText(Path.Combine(refs, "perfil-grafica.json"), "{");
        Assert.Null(OrquestradorAnalise.LerPerfilGrafico(c.Pasta));
    }

    [Fact]
    public void AnaliseChatGpt_ReconheceAMesmaAreaSerializadaSemIgnorarDivergencias()
    {
        var conferencia = JsonNode.Parse("""{"feicao":6130,"geometria":{"feicao_area_m2":2660.6266925285272}}""")!;
        var pacote = JsonNode.Parse("""{"feicao":6130,"geometria":{"feicao_area_m2":2660.626692528527}}""")!;
        Assert.True(OrquestradorAnalise.ConsultasQgisEquivalentes(pacote, conferencia));
        pacote["feicao"] = 6131;
        Assert.False(OrquestradorAnalise.ConsultasQgisEquivalentes(pacote, conferencia));
        pacote["feicao"] = 6130;
        pacote["geometria"]!["feicao_area_m2"] = 2660.626692528528;
        Assert.False(OrquestradorAnalise.ConsultasQgisEquivalentes(pacote, conferencia));
    }

    [Theory]
    [InlineData(300, 0)]
    [InlineData(10080, 0)]
    [InlineData(300, 10080)]
    [InlineData(10080, 300)]
    [InlineData(0, 300)]
    public void AnaliseChatGpt_MedeCadaJanelaDaContaPelaDuracao(int primaria, int secundaria)
    {
        var inicio = DateTimeOffset.UtcNow;
        AmostraDaConta Amostra(int leitura)
        {
            JsonObject? Janela(int minutos) => minutos == 0 ? null : new JsonObject
            {
                ["windowDurationMins"] = minutos, ["usedPercent"] = (double)(minutos == 300 ? 10 + leitura * 7 : 50 + leitura),
                ["resetsAt"] = 1800000000L + minutos
            };
            var resposta = new JsonObject
            {
                ["accountId"] = "conta-de-teste",
                ["rateLimits"] = new JsonObject { ["primary"] = Janela(primaria), ["secondary"] = Janela(secundaria) }
            };
            return AmostraDaConta.Ler(resposta) with { Hora = inicio.AddMinutes(leitura) };
        }
        var consumo = new ConsumoDoPlugin("teste", inicio) { Inicial = Amostra(0), Ultima = Amostra(1), CotaFinal = true };
        var uso = consumo.UsoDaSessao();
        Assert.Equal(primaria == 300 || secundaria == 300 ? 7d : (double?)null, uso.Cota5h);
        Assert.Equal(primaria == 10080 || secundaria == 10080 ? 51d : (double?)null, uso.UsadaSemana);
        Assert.Null(uso.Total);
        Assert.Null(uso.Entrada);
        Assert.Null(uso.Duracao);
        var texto = consumo.Texto();
        Assert.Contains(primaria == 300 || secundaria == 300
            ? "5 horas · 10% → 17% · variação da conta 7 p.p."
            : "5 horas · janela não informada pela conta", texto);
        Assert.Contains(primaria == 10080 || secundaria == 10080
            ? "Semana · 50% → 51% · variação da conta 1 p.p."
            : "Semana · janela não informada pela conta", texto);
    }

    [Fact]
    public void AnaliseChatGpt_AnexoDeTrabalhoNaoArquivaDocumentoNoProcesso()
    {
        using var c = new Cena("entrada-local", "ok", Provedor.ChatGpt);
        var pe = c.Pedido(Provedor.ChatGpt);
        var local = Directory.CreateDirectory(Path.Combine(pe.Registro.Pasta, "pecas-anexadas")).FullName;
        var arquivo = Path.Combine(c.Pasta, "anexo.pdf");
        File.WriteAllText(arquivo, "%PDF-1.4 exemplo");
        var anexos = Arquivamento.Arquivar(local, Arquivamento.Planejar(local, [(arquivo, DestinoAnexo.Bci)]), CancellationToken.None);
        var anexo = Assert.Single(anexos);
        var caminho = Path.Combine(local, anexo.Relativo);
        var entrada = JsonNode.Parse(OrquestradorAnalise.EntradaChatGpt(pe with { Anexos = anexos }, [caminho], "fontes.json", CancellationToken.None))!;
        Assert.Equal(caminho, (string?)entrada["pecas"]![0]!["caminho"]);
        Assert.False(File.Exists(Path.Combine(c.Processo.Pasta, anexo.Relativo)));
        Assert.True(File.Exists(arquivo));
    }

    [Fact]
    public void AnaliseChatGpt_RecusaAnexoAlteradoMesmoComMesmoTamanho()
    {
        using var c = new Cena("entrada-modificada", "ok", Provedor.ChatGpt);
        var pe = c.Pedido(Provedor.ChatGpt);
        var local = Directory.CreateDirectory(Path.Combine(pe.Registro.Pasta, "pecas-anexadas")).FullName;
        var origem = Path.Combine(c.Pasta, "planta.pdf");
        File.WriteAllText(origem, "AAAA");
        var anexos = Arquivamento.Arquivar(local, Arquivamento.Planejar(local, [(origem, DestinoAnexo.ProjetoInicial)]), CancellationToken.None);
        var caminho = Path.Combine(local, Assert.Single(anexos).Relativo);
        File.WriteAllText(caminho, "BBBB");
        var erro = Assert.Throws<IOException>(() => OrquestradorAnalise.EntradaChatGpt(
            pe with { Anexos = anexos }, [caminho], "fontes.json", CancellationToken.None));
        Assert.Contains(Path.GetFileName(caminho), erro.Message);
        Assert.Equal("AAAA", File.ReadAllText(origem));
    }

    [Fact]
    public void AnaliseChatGpt_AnexoLocalAusenteNaoViraArquivoHomonimoDoProcesso()
    {
        using var c = new Cena("entrada-local-ausente", "ok", Provedor.ChatGpt);
        var pe = c.Pedido(Provedor.ChatGpt);
        var local = Directory.CreateDirectory(Path.Combine(pe.Registro.Pasta, "pecas-anexadas")).FullName;
        var origem = Path.Combine(c.Pasta, "cadastro-ficticio.pdf");
        File.WriteAllText(origem, "anexo da execução");
        var anexos = Arquivamento.Arquivar(local, Arquivamento.Planejar(local, [(origem, DestinoAnexo.Bci)]), CancellationToken.None);
        pe.Registro.GravarAnexos(anexos);
        var destino = Assert.Single(anexos).Relativo;
        var homonimo = Path.Combine(c.Processo.Pasta, destino);
        Directory.CreateDirectory(Path.GetDirectoryName(homonimo)!);
        File.Copy(origem, homonimo);
        Directory.Move(local, local + "-movida");
        using var registro = RegistroExecucao.Abrir(pe.Registro.Pasta, c.Processo.Pasta);
        var retomada = pe with { Registro = registro, Anexos = registro.LerAnexosCategorizados(), Retomar = true };
        Assert.Throws<IOException>(() => OrquestradorAnalise.EntradaChatGpt(retomada, [homonimo], "fontes.json", CancellationToken.None));
    }

    [Fact]
    public void AnaliseChatGpt_ReleAnexoLocalSemCategoriaERecusaRegistroAdulterado()
    {
        using var c = new Cena("entrada-sem-categoria", "ok", Provedor.ChatGpt);
        var pe = c.Pedido(Provedor.ChatGpt);
        var local = Directory.CreateDirectory(Path.Combine(pe.Registro.Pasta, "pecas-anexadas")).FullName;
        var origem = Path.Combine(c.Pasta, "termo.pdf");
        File.WriteAllText(origem, "conteúdo fictício");
        var anexos = Arquivamento.Arquivar(local, Arquivamento.Planejar(local, [(origem, DestinoAnexo.Documento)]), CancellationToken.None);
        pe.Registro.GravarAnexos(anexos);
        var retomado = Assert.Single(pe.Registro.LerAnexosCategorizados());
        Assert.Equal(anexos[0].Sha256, retomado.Sha256);
        File.WriteAllText(Path.Combine(pe.Registro.Pasta, "anexos.json"), "[]");
        Assert.Throws<InvalidDataException>(() => pe.Registro.LerAnexosCategorizados());
    }

    [Fact]
    public void PedidoDoAnalista_PrevaleceERepassaAosAgentes()
    {
        Assert.Equal("", OrquestradorAnalise.BlocoDoPedidoDoAnalista(null));
        Assert.Equal("", OrquestradorAnalise.BlocoDoPedidoDoAnalista("  \n "));
        var bloco = OrquestradorAnalise.BlocoDoPedidoDoAnalista("  Comparação entre arquitetura e projeto de incêndio.  ");
        Assert.Contains("\"Comparação entre arquitetura e projeto de incêndio.\"", bloco);
        Assert.Contains("prevalece sobre o roteiro padrão do plugin", bloco);
        Assert.Contains("Repasse este pedido", bloco);
        Assert.True(bloco.TrimStart('\r', '\n').Length < bloco.Length, "o bloco começa em linha nova");
    }

    [Fact]
    public void AnaliseChatGpt_EntradaUsaProcessoPedidoEAnexosArquivados()
    {
        using var c = new Cena("analise-chatgpt-entrada", "ok", Provedor.ChatGpt);
        var bci = Path.Combine(c.Pasta, "cadastro-ficticio.pdf");
        var art = Path.Combine(c.Pasta, "responsabilidade-ficticia.pdf");
        File.WriteAllText(bci, "%PDF-1.4 cadastro fictício");
        File.WriteAllText(art, "%PDF-1.4 ART fictícia");
        var plano = Arquivamento.Planejar(c.Processo.Pasta, [(bci, DestinoAnexo.Bci), (art, DestinoAnexo.ArtRrt)]);
        var anexos = Arquivamento.Arquivar(c.Processo.Pasta, plano, CancellationToken.None);
        const string pedido = "Confira a reapresentação.\nDê atenção à iluminação.";
        var pe = c.Pedido(Provedor.ChatGpt, texto: pedido, anexos: anexos);
        var planta = Path.Combine(c.Processo.Pasta, "PROJETO", "INICIAL", "planta-ficticia.pdf");
        var despacho = Path.Combine(c.Processo.Pasta, "DESPACHO 01 - 2099-01-01", "Despacho_01.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(despacho)!);
        File.WriteAllText(despacho, "%PDF-1.4 despacho fictício");
        var caminhos = anexos.Select(a => Path.Combine(c.Processo.Pasta, a.Relativo)).Append(planta).ToArray();

        var json = JsonNode.Parse(OrquestradorAnalise.EntradaChatGpt(pe, caminhos, "fontes-kit.json", CancellationToken.None))!;
        Assert.Equal(1, json["processo"]!["numero"]!.GetValue<int>());
        Assert.Equal(2099, json["processo"]!["ano"]!.GetValue<int>());
        Assert.Equal(c.Processo.Protocolo, json["processo"]!["identificacao"]!.GetValue<string>());
        Assert.Equal(c.Processo.Pasta, json["processo"]!["pasta"]!.GetValue<string>());
        Assert.Equal(pedido, json["pedido_para_ia"]!.GetValue<string>());
        Assert.Equal(despacho, json["ultimo_emitido"]!.GetValue<string>());
        var pecas = json["pecas"]!.AsArray();
        var porCategoria = pecas.ToDictionary(p => (string)p!["categoria"]!);
        Assert.True((bool)porCategoria["bci"]!["anexado_nesta_analise"]!);
        Assert.True((bool)porCategoria["art_rrt"]!["anexado_nesta_analise"]!);
        Assert.False((bool)porCategoria["projetos"]!["anexado_nesta_analise"]!);
        Assert.Equal(caminhos.OrderBy(f => f, StringComparer.OrdinalIgnoreCase), pecas.Select(p => (string)p!["caminho"]!));
        Assert.All(pecas, p => Assert.Equal(64, ((string)p!["sha256"]!).Length));
    }

    [Theory]
    [InlineData(0, false, "reaberta", true)]
    [InlineData(0, true, "reaberta", true)]
    [InlineData(0, true, "concluida", false)]
    [InlineData(1, true, "concluida", true)]
    public void Retomada_NormaAlteradaSemMudarAnexosInvalidaRecibosAteNovaAuditoria(
        int codigo, bool refeitos, string auditoria, bool pendente)
    {
        using var c = new Cena("retomar-norma", "ok", Provedor.ChatGpt);
        var pasta = Directory.CreateDirectory(Path.Combine(c.Pasta, "sessao")).FullName;
        // Estado persistido por matriz.mjs após detectar um PDF normativo diferente do registrado.
        var grupos = (refeitos ? new[] { 1, 5, 15 } : new[] { 1 }).Select(id => new { id, auditoria = "conferida" });
        var matriz = new { grupos, auditoria_reaberta = new { grupos = new[] { 5, 15 }, evidencias = new[] { "norma" } } };
        File.WriteAllText(Path.Combine(pasta, "matriz-evidencias.json"), JsonSerializer.Serialize(matriz));
        File.WriteAllText(Path.Combine(pasta, "auditoria-final.json"), JsonSerializer.Serialize(new { situacao = auditoria }));
        var recibos = new[] { c.DoRegistro("pacote-plugin.sha256"), c.DoRegistro("entrega-codex.sha256") };
        foreach (var recibo in recibos) File.WriteAllText(recibo, "assinatura anterior");

        Assert.Equal(pendente, OrquestradorAnalise.InvalidarEntregaSeMatrizPendente(pasta, c.Registro.Pasta, codigo));
        Assert.All(recibos, recibo => Assert.Equal(!pendente, File.Exists(recibo)));
    }

    [Fact]
    public void Retomada_NaoConfundeAuditoriaConcluidaComProvasConfirmadasPelaMatriz()
    {
        using var c = new Cena("retomada-provas", "ok", Provedor.ChatGpt);
        var pasta = Directory.CreateDirectory(Path.Combine(c.Pasta, "sessao")).FullName;
        var matriz = JsonNode.Parse("""
            {"id_execucao":"atual","auditoria_reaberta":{"grupos":[5,15]},
             "grupos":[{"id":5,"id_execucao":"atual","auditoria":"conferida"},
                       {"id":15,"id_execucao":"atual","auditoria":"conferida"},
                       {"id":4,"id_execucao":"antiga","auditoria":"conferida"},
                       {"id":"texto externo","id_execucao":"atual","auditoria":"conferida"}]}
            """)!.AsObject();
        File.WriteAllText(Path.Combine(pasta, "auditoria-final.json"), """{"situacao":"concluida","itens":[]}""");
        var caminho = Path.Combine(pasta, "matriz-evidencias.json");
        File.WriteAllText(caminho, matriz.ToJsonString());
        Assert.True(OrquestradorAnalise.InvalidarEntregaSeMatrizPendente(pasta, c.Registro.Pasta, 0));
        var resumo = OrquestradorAnalise.ResumoDaRetomada(matriz, "atual");
        Assert.Contains("conferidos: 5, 15.", resumo);
        Assert.DoesNotContain("texto externo", resumo);
        Assert.Empty(OrquestradorAnalise.ResumoDaRetomada(matriz, "outra"));
        matriz.Remove("auditoria_reaberta");
        File.WriteAllText(caminho, matriz.ToJsonString());
        Assert.False(OrquestradorAnalise.InvalidarEntregaSeMatrizPendente(pasta, c.Registro.Pasta, 0));
    }

    [Fact]
    public void Conferencia_ExigeOsQuinzeGruposDistintosDaMesmaExecucaoEmQualquerOrdem()
    {
        var grupos = Enumerable.Range(1, 15).Reverse().Select(id => new { id, id_execucao = "atual" });
        var conferencia = JsonSerializer.SerializeToNode(new { grupos, auditoria = new { id_execucao = "atual" } })!.AsObject();
        bool Completa() => OrquestradorAnalise.ConferenciaCobreTodosOsGrupos(conferencia, "atual");
        Assert.True(Completa());

        var primeiro = conferencia["grupos"]![0]!.AsObject();
        primeiro["id"] = 14; // Mantém 15 registros, mas falta o grupo 15.
        Assert.False(Completa());
        primeiro["id"] = 16;
        Assert.False(Completa());
        primeiro.Remove("id");
        Assert.False(Completa());
        primeiro["id"] = 15;
        primeiro["id_execucao"] = "outra";
        Assert.False(Completa());
        primeiro["id_execucao"] = "atual";
        Assert.True(Completa());
        conferencia["auditoria"]!["id_execucao"] = "outra";
        Assert.False(Completa());
    }

    [Fact]
    public void AnaliseChatGpt_PublicaPacoteEditavelNaEtapaSemSobrescrever()
    {
        using var c = new Cena("analise-chatgpt-pacote", "ok", Provedor.ChatGpt);
        var hoje = new DateOnly(2099, 2, 3);
        var anterior = Directory.CreateDirectory(Path.Combine(c.Processo.Pasta, "DESPACHO 01 - 2099-02-02")).FullName;
        var aberto = Directory.CreateDirectory(Path.Combine(c.Processo.Pasta, "RELATÓRIO 01 - 2099-02-03")).FullName;
        var recebido = Path.Combine(c.Pasta, "resultado.rpmvni");
        var modelo = ModeloOficial.Carregar();
        var exemplo = Ambiente.Corpus("curto.json");
        var dados = JsonFiel.Ler(File.ReadAllBytes(exemplo));
        dados["capa"]!["processo"] = "0001/2099";
        Pacote.Gravar(recebido, Importador.Importar(JsonFiel.Escrever(dados), exemplo, modelo, ContextoUsuario.Atual()), null);

        var outroProcesso = c.Processo with { Numero = 2 };
        Assert.Throws<InvalidDataException>(() => OrquestradorAnalise.PublicarPacoteChatGpt(outroProcesso, recebido, hoje));
        Assert.Empty(Directory.EnumerateFiles(aberto));

        var primeiro = OrquestradorAnalise.PublicarPacoteChatGpt(c.Processo, recebido, hoje);
        Assert.Equal(Path.Combine(aberto, "RELATORIO_0001_2099.RPMVNI"), primeiro);
        var primeiroEstado = EstadoDisco.Ler(primeiro);
        Assert.Equal(primeiro, OrquestradorAnalise.PublicarPacoteChatGpt(c.Processo, recebido, hoje.AddDays(1)));
        var outraEntrega = Path.Combine(c.Pasta, "outro-resultado.rpmvni");
        dados["conclusao"] = "Conclusão diferente no segundo relatório.";
        Pacote.Gravar(outraEntrega, Importador.Importar(JsonFiel.Escrever(dados), exemplo, modelo, ContextoUsuario.Atual()), null);
        var segundo = OrquestradorAnalise.PublicarPacoteChatGpt(c.Processo, outraEntrega, hoje);
        Assert.Equal(Path.Combine(aberto, "RELATORIO_0001_2099_2.RPMVNI"), segundo);
        Assert.True(EstadoDisco.Ler(primeiro).MesmoConteudo(primeiroEstado));

        var reaberto = Pacote.Ler(segundo);
        Assert.False(reaberto.SomenteLeitura);
        Assert.NotEmpty(reaberto.Conteudo.Projeto.Itens);
        File.WriteAllText(Path.Combine(aberto, "Despacho_0001.pdf"), "%PDF-1.4 fictício");
        Assert.Equal(segundo, OrquestradorAnalise.PublicarPacoteChatGpt(c.Processo, outraEntrega, hoje));
        var terceiraEntrega = Path.Combine(c.Pasta, "terceiro-resultado.rpmvni");
        File.Copy(outraEntrega, terceiraEntrega);
        var terceiro = OrquestradorAnalise.PublicarPacoteChatGpt(c.Processo, terceiraEntrega, hoje.AddDays(1));
        Assert.Equal("RELATÓRIO 02 - 2099-02-04", Path.GetFileName(Path.GetDirectoryName(terceiro)));
        Assert.Empty(Directory.EnumerateFiles(anterior));
    }

    static string RelatorioFicticio(Cena c)
    {
        var recebido = Path.Combine(c.Pasta, "fixture.rpmvni");
        var modelo = ModeloOficial.Carregar();
        var exemplo = Ambiente.Corpus("curto.json");
        var dados = JsonFiel.Ler(File.ReadAllBytes(exemplo));
        dados["capa"]!["processo"] = "0001/2099";
        var lacuna = new JsonObject { ["motivo"] = "Base indisponível na execução fictícia.", ["evidencia"] = "Consulta fictícia." };
        dados["localizacao"] = new JsonObject
        {
            ["situacao"] = "A_CONFIRMAR", ["texto"] = "A consulta fictícia registrou indisponibilidade.",
            ["fonte"] = "Consulta fictícia.", ["imagem"] = "img/mapa.png", ["sem_mapa"] = lacuna.DeepClone(),
            ["dados"] = new JsonArray(new[] { "Inscrição", "Lote", "Ruas" }.Select(rotulo =>
                new JsonObject { ["rotulo"] = rotulo, ["valor"] = "Indisponível" }).ToArray())
        };
        dados["diagrama"] = new JsonObject { ["nota"] = "Vistas sem base documental.", ["sem_calculo"] = lacuna };
        Pacote.Gravar(recebido, Importador.Importar(JsonFiel.Escrever(dados), exemplo, modelo, ContextoUsuario.Atual()), null);
        return recebido;
    }

    [Fact]
    public async Task SalvarModeloAguardaLeitorTemporarioSemPerderEscolhas()
    {
        using var tmp = Ambiente.PastaDeTeste("perfis-leitor");
        var padrao = new PerfilDoPlugin("claude-opus-5-5", "medium");
        var outro = new PerfilDoPlugin("claude-sonnet-5-5", "low");
        PerfisDoPlugin.Escolher(tmp, "1", outro, padrao, Provedor.Claude);
        using var leitor = File.OpenRead(Directory.GetFiles(tmp, "*.json").Single());
        var salvar = Task.Run(() => PerfisDoPlugin.Escolher(tmp, "2", outro, padrao, Provedor.Claude));
        await Task.Delay(60);
        leitor.Dispose();
        await salvar;
        var perfis = PerfisDoPlugin.Ler(tmp, Provedor.Claude);
        Assert.Equal(outro, perfis["1"]);
        Assert.Equal(outro, perfis["2"]);
    }

    [Fact]
    public async Task AnaliseChatGpt_SeletorClaudeIniciaAgentesPropriosERetomaComMesmosPerfis()
    {
        using var c = new Cena("plugin-claude", "ok", Provedor.Claude);
        var pacote = Path.Combine(c.Pasta, "kit", "analise-claude");
        var skill = Path.Combine(pacote, "skills", "analise-claude");
        var refs = Directory.CreateDirectory(Path.Combine(skill, "references")).FullName;
        var agentes = Directory.CreateDirectory(Path.Combine(pacote, "agents")).FullName;
        var manifesto = Directory.CreateDirectory(Path.Combine(pacote, ".claude-plugin")).FullName;
        File.WriteAllText(Path.Combine(manifesto, "plugin.json"), """{"name":"analise-claude","version":"1.0.5"}""");
        File.WriteAllText(Path.Combine(skill, "SKILL.md"), "Faça a auditoria com o subagente `analise-claude:auditor`.");
        var padrao = new PerfilDoPlugin("claude-opus-5-5", "medium");
        foreach (var nome in new[] { "grupo", "auditor" })
            File.WriteAllLines(Path.Combine(agentes, nome + ".md"), ["---", "name: " + nome, "model: " + padrao.Modelo, "effort: medium", "---", "Leia as peças fictícias."]);
        var grupos = Enumerable.Range(1, 15).Select(id => new { id, modelo = padrao.Modelo, esforco = padrao.Esforco });
        File.WriteAllText(Path.Combine(refs, "grupos.json"), JsonSerializer.Serialize(grupos));
        foreach (var nome in new[] { "perfil-auditoria.json", "perfil-grafica.json" })
            File.WriteAllText(Path.Combine(refs, nome), JsonSerializer.Serialize(new { modelo = padrao.Modelo, esforco = padrao.Esforco }));
        var escolhido = new PerfilDoPlugin("claude-sonnet-5-5", "low");
        var auditor = new PerfilDoPlugin("claude-fable-5-2", "high");
        PerfisDoPlugin.Escolher(c.RaizDados, "1", escolhido, padrao, Provedor.Claude);
        PerfisDoPlugin.Escolher(c.RaizDados, PerfisDoPlugin.Auditoria, auditor, padrao, Provedor.Claude);
        Assert.Empty(PerfisDoPlugin.Ler(c.RaizDados));
        var cenario = Path.Combine(c.Pasta, "claude-falso.json");
        File.WriteAllText(cenario, JsonSerializer.Serialize(new { analise_claude = RelatorioFicticio(c) }));
        var pedido = c.Pedido(Provedor.Claude) with
        {
            Pecas = c.Pecas with { Codex = null, AnaliseClaude = skill, VersaoAnaliseClaude = OrquestradorAnalise.VersaoMinimaAnaliseClaude, Node = c.Pecas.Claude }
        };
        var orq = new OrquestradorAnalise { AmbienteExtra = new Dictionary<string, string> { ["AGENTE_FALSO_CENARIO"] = cenario } };
        using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var fim = await orq.ExecutarAsync(pedido, c.Progresso, ct.Token);
        Assert.True(fim.Situacao == "aguardando_abertura", fim.Mensagem);
        Assert.True(File.Exists(fim.Documento));
        Assert.Equal(Provedor.Claude, OrquestradorAnalise.ProvedorDoRegistro(c.Registro.Pasta));
        var pasta = OrquestradorAnalise.PastaAnaliseChatGpt(c.RaizDados, c.Processo.Pasta, c.Registro.Pasta);
        var copia = Path.Combine(pasta, "plugin-da-execucao");
        Assert.Equal(15, Directory.GetFiles(Path.Combine(copia, "agents"), "grupo-*.md").Length);
        Assert.Contains("model: " + escolhido.Modelo, File.ReadAllLines(Path.Combine(copia, "agents", "grupo-01.md")));
        Assert.Contains("effort: low", File.ReadAllLines(Path.Combine(copia, "agents", "grupo-01.md")));
        Assert.Contains("model: " + padrao.Modelo, File.ReadAllLines(Path.Combine(copia, "agents", "grupo-02.md")));
        Assert.Contains("model: " + auditor.Modelo, File.ReadAllLines(Path.Combine(copia, "agents", "auditor.md")));
        Assert.Contains("effort: high", File.ReadAllLines(Path.Combine(copia, "agents", "auditor.md")));
        var plano = JsonNode.Parse(File.ReadAllText(Path.Combine(pasta, "grupos.json")))!;
        Assert.Equal("analise-claude-exec:grupo-01", plano[0]!["subagente"]!.GetValue<string>());
        // A cópia não pode ter o mesmo nome do analise-claude instalado para o usuário; o kit fica intacto.
        Assert.Equal("analise-claude-exec", JsonNode.Parse(File.ReadAllText(Path.Combine(copia, ".claude-plugin", "plugin.json")))!["name"]!.GetValue<string>());
        Assert.Equal("analise-claude", JsonNode.Parse(File.ReadAllText(Path.Combine(manifesto, "plugin.json")))!["name"]!.GetValue<string>());
        Assert.Contains("analise-claude-exec:auditor", File.ReadAllText(Path.Combine(copia, "skills", "analise-claude", "SKILL.md")));
        PerfisDoPlugin.Escolher(c.RaizDados, "1", padrao, padrao, Provedor.Claude);
        Assert.Equal(fim.Documento, (await orq.ExecutarAsync(pedido with { Retomar = true }, c.Progresso, ct.Token)).Documento);
        Assert.Contains("model: " + escolhido.Modelo, File.ReadAllLines(Path.Combine(copia, "agents", "grupo-01.md")));
    }

    [Fact]
    public async Task Reauditoria_RodaSoAAuditoriaNaPastaDaExecucaoComOPerfilEscolhido()
    {
        // 2026-11-29: Reauditar. Depois de uma análise Claude, a reauditoria de um item reaproveita a pasta e a cópia do plugin, grava o perfil
        // escolhido só nessa cópia (não nos Ajustes), manda o pedido curto "só auditoria" e publica pelo mesmo caminho.
        using var c = new Cena("reauditoria-claude", "ok", Provedor.Claude);
        var pacote = Path.Combine(c.Pasta, "kit", "analise-claude");
        var skill = Path.Combine(pacote, "skills", "analise-claude");
        var refs = Directory.CreateDirectory(Path.Combine(skill, "references")).FullName;
        var agentes = Directory.CreateDirectory(Path.Combine(pacote, "agents")).FullName;
        Directory.CreateDirectory(Path.Combine(pacote, ".claude-plugin"));
        File.WriteAllText(Path.Combine(pacote, ".claude-plugin", "plugin.json"), """{"name":"analise-claude","version":"1.0.5"}""");
        File.WriteAllText(Path.Combine(skill, "SKILL.md"), "Siga as referências.");
        foreach (var nome in new[] { "grupo", "auditor" })
            File.WriteAllLines(Path.Combine(agentes, nome + ".md"), ["---", "name: " + nome, "model: claude-opus-5-5", "effort: medium", "---", "Fictício."]);
        File.WriteAllText(Path.Combine(refs, "grupos.json"), JsonSerializer.Serialize(Enumerable.Range(1, 15).Select(id => new { id, modelo = "claude-opus-5-5", esforco = "medium" })));
        foreach (var nome in new[] { "perfil-auditoria.json", "perfil-grafica.json" })
            File.WriteAllText(Path.Combine(refs, nome), """{"modelo":"claude-opus-5-5","esforco":"medium"}""");
        var cenario = Path.Combine(c.Pasta, "claude-falso.json");
        File.WriteAllText(cenario, JsonSerializer.Serialize(new { analise_claude = RelatorioFicticio(c) }));
        var pedido = c.Pedido(Provedor.Claude) with
        {
            Pecas = c.Pecas with { Codex = null, AnaliseClaude = skill, VersaoAnaliseClaude = OrquestradorAnalise.VersaoMinimaAnaliseClaude, Node = c.Pecas.Claude }
        };
        var orq = new OrquestradorAnalise { AmbienteExtra = new Dictionary<string, string> { ["AGENTE_FALSO_CENARIO"] = cenario }, CaminhoTravaDoKit = c.TravaDoKit };
        using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var fim = await orq.ExecutarAsync(pedido, c.Progresso, ct.Token);
        Assert.True(fim.Situacao == "aguardando_abertura", fim.Mensagem);
        var pasta = OrquestradorAnalise.PastaAnaliseChatGpt(c.RaizDados, c.Processo.Pasta, c.Registro.Pasta);
        File.WriteAllText(Path.Combine(pasta, "dados.json"), "{}");   // o agente falso não grava os dados dos itens
        var achada = Assert.IsType<ExecucaoDoRelatorio>(ExecucaoDoRelatorio.Localizar(fim.Documento!));
        Assert.Equal(Path.GetFullPath(pasta), achada.Pasta);

        var perfil = new PerfilReauditoria(Provedor.Claude, "claude-sonnet-5-5", "high");
        var tentativa = new PedidoReauditoria(achada.Pasta, perfil, ["it_07"], fim.Documento) { OriginalSha256 = achada.OriginalSha256 };
        var reauditoria = pedido with { Retomar = true, Reauditoria = tentativa };
        var refeita = await orq.ExecutarAsync(reauditoria, c.Progresso, ct.Token);
        // 2026-11-30: o resultado não vira um arquivo novo na etapa: o pacote fica na pasta da execução para o Editor aplicar.
        Assert.True(refeita.Situacao == OrquestradorAnalise.AguardandoAplicacao, refeita.Mensagem);
        Assert.NotEqual(Path.Combine(pasta, "relatorio.rpmvni"), refeita.Documento);
        Assert.Equal(EstadoDisco.Ler(fim.Documento!).Sha256, EstadoDisco.Ler(Path.Combine(pasta, "relatorio.rpmvni")).Sha256);
        Assert.True(File.Exists(refeita.Documento));
        Assert.Throws<InvalidDataException>(() => tentativa.ConferirResultado(achada.Registro, fim.Documento!));
        var bytesValidados = File.ReadAllBytes(refeita.Documento!);
        File.WriteAllBytes(refeita.Documento!, [.. bytesValidados, 0]);
        Assert.Throws<InvalidDataException>(() => tentativa.ConferirResultado(achada.Registro, refeita.Documento!));
        File.WriteAllBytes(refeita.Documento!, bytesValidados);
        Assert.NotNull(tentativa.ConferirResultado(achada.Registro, refeita.Documento!));
        Assert.Throws<InvalidDataException>(() => tentativa.ConferirResultado(achada.Registro, refeita.Documento!));

        var chamadas = File.ReadAllLines(Path.Combine(pasta, "chamadas-claude.jsonl")).Select(l => JsonNode.Parse(l)!).ToList();
        var ultimo = chamadas[^1]["pedido"]!.GetValue<string>();
        Assert.StartsWith("Reauditoria da execu", ultimo);
        Assert.Contains("it_07", ultimo);
        Assert.Contains("um comando por lote", ultimo);
        Assert.Contains("Não gere o pacote", ultimo);
        Assert.Single(File.ReadAllLines(Path.Combine(pasta, "montagens-locais.txt")));
        Assert.Equal(2, chamadas.Count); // Uma análise e uma reauditoria. A montagem não usa IA.
        var copia = Path.Combine(pasta, "plugin-da-execucao");
        Assert.Contains("model: claude-sonnet-5-5", File.ReadAllLines(Path.Combine(copia, "agents", "auditor.md")));
        Assert.Contains("effort: high", File.ReadAllLines(Path.Combine(copia, "agents", "auditor.md")));
        Assert.Contains("claude-sonnet-5-5", File.ReadAllText(Path.Combine(copia, "skills", "analise-claude", "references", "perfil-auditoria.json")));
        Assert.Empty(PerfisDoPlugin.Ler(c.RaizDados, Provedor.Claude));   // os Ajustes não mudam
        var registro = JsonNode.Parse(File.ReadAllText(Path.Combine(c.Registro.Pasta, "execucao.json")))!;
        var entrada = registro["reauditorias"]!.AsArray().Single()!;
        Assert.Equal("claude-sonnet-5-5", entrada["modelo"]!.GetValue<string>());
        Assert.Equal(fim.Documento, entrada["relatorio_original"]!.GetValue<string>());
        Assert.Equal("analise-claude", registro["plugin"]!.GetValue<string>());
        Assert.Equal(fim.Documento, registro["document"]!.GetValue<string>());   // o relatório da análise continua o mesmo
        Assert.False(File.Exists(c.TravaDoKit));

        // 2026-12-03: a reauditoria que para antes de se registrar ganha a própria entrada; a anterior fica como estava.
        JsonArray Entradas() => JsonNode.Parse(File.ReadAllText(Path.Combine(c.Registro.Pasta, "execucao.json")))!["reauditorias"]!.AsArray();
        var antes = Entradas().Select(x => x!.ToJsonString()).ToArray();
        Assert.Single(antes);
        File.Delete(Path.Combine(pasta, "dados.json"));
        var repetida = await orq.ExecutarAsync(reauditoria, c.Progresso, ct.Token);
        Assert.Equal("falhou", repetida.Situacao);
        Assert.Single(Entradas());
        var outra = new PedidoReauditoria(achada.Pasta, perfil, ["it_07"], fim.Documento) { OriginalSha256 = achada.OriginalSha256 };
        var semDados = await orq.ExecutarAsync(reauditoria with { Reauditoria = outra }, c.Progresso, ct.Token);
        Assert.Equal("falhou", semDados.Situacao);
        var depois = Entradas();
        Assert.Equal(2, depois.Count);
        Assert.Equal(antes, depois.Take(1).Select(x => x!.ToJsonString()).ToArray());
        Assert.Equal("falhou", depois[1]!["situacao"]!.GetValue<string>());
        Assert.Equal(semDados.Mensagem, depois[1]!["mensagem"]!.GetValue<string>());
        Assert.Equal("claude-sonnet-5-5", depois[1]!["modelo"]!.GetValue<string>());
        Assert.Equal("analise-claude", JsonNode.Parse(File.ReadAllText(Path.Combine(c.Registro.Pasta, "execucao.json")))!["plugin"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnaliseClaude_SessaoComErroAguardaRetomadaExplicita(bool contextoGrande)
    {
        using var c = new Cena("claude-retomada", "ok", Provedor.Claude);
        var pacote = Path.Combine(c.Pasta, "kit", "analise-claude");
        var skill = Path.Combine(pacote, "skills", "analise-claude");
        var refs = Directory.CreateDirectory(Path.Combine(skill, "references")).FullName;
        var agentes = Directory.CreateDirectory(Path.Combine(pacote, "agents")).FullName;
        Directory.CreateDirectory(Path.Combine(pacote, ".claude-plugin"));
        File.WriteAllText(Path.Combine(pacote, ".claude-plugin", "plugin.json"), """{"name":"analise-claude","version":"1.0.5"}""");
        File.WriteAllText(Path.Combine(skill, "SKILL.md"), "Siga as referências.");
        foreach (var nome in new[] { "grupo", "auditor" })
            File.WriteAllLines(Path.Combine(agentes, nome + ".md"), ["---", "name: " + nome, "model: claude-opus-5-5", "effort: medium", "---", "Fictício."]);
        File.WriteAllText(Path.Combine(refs, "grupos.json"), JsonSerializer.Serialize(Enumerable.Range(1, 15).Select(id => new { id, modelo = "claude-opus-5-5", esforco = "medium" })));
        foreach (var nome in new[] { "perfil-auditoria.json", "perfil-grafica.json" })
            File.WriteAllText(Path.Combine(refs, nome), """{"modelo":"claude-opus-5-5","esforco":"medium"}""");
        var falhar = Path.Combine(c.Pasta, "falhar-uma-vez.txt");
        File.WriteAllText(falhar, "sim");
        var cenario = Path.Combine(c.Pasta, "claude-falso.json");
        File.WriteAllText(cenario, JsonSerializer.Serialize(new { analise_claude = RelatorioFicticio(c), claude_falhar = falhar, claude_contexto = contextoGrande ? 200_000L : 5_000L }));
        var kit = Directory.CreateDirectory(Path.Combine(c.Pasta, "kit-dos-ajustes")).FullName;
        var pedido = c.Pedido(Provedor.Claude) with
        {
            Pecas = c.Pecas with { Codex = null, AnaliseClaude = skill, VersaoAnaliseClaude = OrquestradorAnalise.VersaoMinimaAnaliseClaude, Node = c.Pecas.Claude },
            PastaKitSessao = kit,
            Texto = "Priorize a drenagem da via.",
        };
        var orq = new OrquestradorAnalise { AmbienteExtra = new Dictionary<string, string> { ["AGENTE_FALSO_CENARIO"] = cenario }, CaminhoTravaDoKit = c.TravaDoKit };
        using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var fim = await orq.ExecutarAsync(pedido, c.Progresso, ct.Token);
        var pasta = OrquestradorAnalise.PastaAnaliseChatGpt(c.RaizDados, c.Processo.Pasta, c.Registro.Pasta);
        string Diario() => string.Join("\n", Directory.GetFiles(Path.Combine(pasta, DiarioAnaliseChatGpt.Pasta), "*.eventos.jsonl")
            .SelectMany(File.ReadAllLines).Select(l => l.Length > 400 ? l[..400] : l));
        Assert.Equal("interrompida", fim.Situacao);
        Assert.Single(File.ReadAllLines(Path.Combine(pasta, "chamadas-claude.jsonl")));
        var pedidoRevisto = pedido with { Retomar = true, Texto = "Reavalie também os acessos do lote." };
        var referencia = Path.Combine(pasta, "data-analise.json");
        var dataDaAnalise = File.ReadAllText(referencia);
        var campos = JsonNode.Parse(dataDaAnalise)!;
        Assert.Equal(File.ReadAllText(Path.Combine(pasta, "id-execucao.txt")), campos["id_execucao"]!.ToString());
        Assert.True(DateOnly.TryParseExact(campos["data_inicio"]!.ToString(), "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _));
        fim = await orq.ExecutarAsync(pedidoRevisto, c.Progresso, ct.Token);
        Assert.Equal(dataDaAnalise, File.ReadAllText(referencia));
        Assert.True(fim.Situacao == "aguardando_abertura", fim.Mensagem + "\n" + Diario());
        Assert.NotNull(fim.AvisoCobertura);
        var gravado = Pmvni.Revisao.Pacote.Ler(fim.Documento!, completarMapa: false).Conteudo.Manifesto;
        Assert.Contains(gravado.Avisos, a => a.Itens.Count == 0 && a.Mensagem == fim.AvisoCobertura);
        var chamadas = File.ReadAllLines(Path.Combine(pasta, "chamadas-claude.jsonl")).Select(l => JsonNode.Parse(l)!).ToList();
        Assert.Equal(2, chamadas.Count);
        Assert.Contains(pedido.Texto!, chamadas[0]["pedido"]!.ToString());
        Assert.Contains(pedidoRevisto.Texto!, chamadas[1]["pedido"]!.ToString());
        Assert.Contains("entrada-anterior.json", chamadas[1]["pedido"]!.ToString());
        Assert.Equal(pedidoRevisto.Texto, JsonNode.Parse(File.ReadAllText(Path.Combine(pasta, "entrada-editor.json")))!["pedido_para_ia"]!.ToString());
        string[] Args(JsonNode n) => n["args"]!.AsArray().Select(a => a!.GetValue<string>()).ToArray();
        // C7: o coordenador no Sonnet; B2: a segunda tentativa retoma a sessão da primeira com o pedido curto; C5: o kit dos Ajustes.
        var primeira = Args(chamadas[0]);
        Assert.Equal(OrquestradorAnalise.ModeloCoordenadorClaude, primeira[Array.IndexOf(primeira, "--model") + 1]);
        Assert.DoesNotContain("--resume", primeira);
        Assert.Contains("--setting-sources", primeira);   // sem o CLAUDE.md e as configurações do usuário
        var segunda = Args(chamadas[1]);
        if (contextoGrande)
        {
            // Contexto grande: a segunda tentativa abre sessão nova (sem recarregar o contexto), com o pedido completo de retomada.
            Assert.DoesNotContain("--resume", segunda);
            Assert.Contains(OrquestradorAnalise.LinhaRetomada[..20], chamadas[1]["pedido"]!.GetValue<string>());
        }
        else
        {
            Assert.Equal(File.ReadAllText(Path.Combine(pasta, OrquestradorAnalise.ArquivoSessaoCoordenador)).Trim(), segunda[Array.IndexOf(segunda, "--resume") + 1]);
            Assert.StartsWith("Continue a execu", chamadas[1]["pedido"]!.GetValue<string>());
        }
        Assert.All(chamadas, ch => Assert.Equal(kit, ch["kit"]!.GetValue<string>()));
        // C4: a trava do kit sai no fim.
        Assert.False(File.Exists(c.TravaDoKit));

        // Retomada sem a cópia do plugin desta execução: ela é recriada a partir do plugin instalado (antes, a análise parava).
        Directory.Delete(Path.Combine(pasta, "plugin-da-execucao"), true);
        var retomada = await orq.ExecutarAsync(pedidoRevisto, c.Progresso, ct.Token);
        Assert.Equal(fim.Documento, retomada.Documento);
        Assert.True(Directory.Exists(Path.Combine(pasta, "plugin-da-execucao", "agents")));
    }

    [Fact]
    public void AnaliseClaude_SessaoDoStreamJsonEDoCodex()
    {
        Assert.Equal("abc12345-0000", DiarioAnaliseChatGpt.SessaoDoEvento(JsonNode.Parse("""{"type":"system","subtype":"init","session_id":"abc12345-0000"}""") as JsonObject));
        Assert.Equal("thread-0001", DiarioAnaliseChatGpt.SessaoDoEvento(JsonNode.Parse("""{"type":"thread.started","thread_id":"thread-0001"}""") as JsonObject));
        Assert.Null(DiarioAnaliseChatGpt.SessaoDoEvento(JsonNode.Parse("""{"type":"turn.completed"}""") as JsonObject));
        Assert.True(OrquestradorAnalise.SessaoValida(Guid.NewGuid().ToString()));
        Assert.False(OrquestradorAnalise.SessaoValida("a b\"c"));
        Assert.False(OrquestradorAnalise.SessaoValida("curto"));
        Assert.Equal(1300, DiarioAnaliseChatGpt.ContextoDoEvento(JsonNode.Parse("""{"type":"assistant","message":{"usage":{"input_tokens":100,"cache_read_input_tokens":1000,"cache_creation_input_tokens":200}}}""") as JsonObject));
        Assert.Equal(120, DiarioAnaliseChatGpt.ContextoDoEvento(JsonNode.Parse("""{"type":"turn.completed","usage":{"input_tokens":120,"output_tokens":12}}""") as JsonObject));
        Assert.Equal(0, DiarioAnaliseChatGpt.ContextoDoEvento(JsonNode.Parse("""{"type":"system"}""") as JsonObject));
    }

    [Fact]
    public void AnaliseChatGpt_CapaSoRecusaQuandoEClaramenteOutroProcesso()
    {
        using var c = new Cena("capa-obs", "ok", Provedor.ChatGpt);
        var modelo = ModeloOficial.Carregar();
        var exemplo = Ambiente.Corpus("curto.json");
        string Gravar(string capa)
        {
            var dados = JsonFiel.Ler(File.ReadAllBytes(exemplo));
            dados["capa"]!["processo"] = capa;
            var arquivo = Path.Combine(c.Pasta, Guid.NewGuid().ToString("N") + ".rpmvni");
            Pacote.Gravar(arquivo, Importador.Importar(JsonFiel.Escrever(dados), exemplo, modelo, ContextoUsuario.Atual()), null);
            return arquivo;
        }
        Assert.Null(OrquestradorAnalise.ValidarPacoteChatGpt(c.Processo, Gravar("0001/2099")).Obs);
        Assert.Contains("não pôde ser confirmada", OrquestradorAnalise.ValidarPacoteChatGpt(c.Processo, Gravar("processo sem número")).Obs);
        var divergente = Gravar("0002/2099");
        Assert.Throws<InvalidDataException>(() => OrquestradorAnalise.ValidarPacoteChatGpt(c.Processo, divergente));
        var aviso = OrquestradorAnalise.ValidarPacoteChatGpt(c.Processo, divergente, paraRevisao: true).Obs;
        Assert.Contains("0002/2099", aviso);
        Assert.Contains("1/2099", aviso);
        Assert.Equal(divergente, OrquestradorAnalise.PublicarPacoteChatGpt(c.Processo, divergente, DateOnly.FromDateTime(DateTime.Today), entregaDaExecucao: true));
    }

    [Fact]
    public void AnaliseChatGpt_ObsDoEditorVaiParaOItemDoGrupo()
    {
        var exemplo = Ambiente.Corpus("curto.json");
        var dados = JsonFiel.Ler(File.ReadAllBytes(exemplo));
        var itens = dados["itens"]!.AsArray();
        for (var i = 0; i < itens.Count; i++) itens[i]!["id"] = "CI-" + (i + 1).ToString("00");
        var p = Importador.Importar(JsonFiel.Escrever(dados), exemplo, ModeloOficial.Carregar(), ContextoUsuario.Atual()).Projeto;
        var conferencia = JsonNode.Parse("""{"grupos":[{"id":15,"secoes":[{"numero":28,"report_item_ids":["CI-02"]}]}]}""");
        Assert.Equal("CI-02", OrquestradorAnalise.ItemDoGrupo(p, 15, conferencia)!.Outros["id"]!.GetValue<string>());
        Assert.Same(p.Incluidos[^1], OrquestradorAnalise.ItemDoGrupo(p, 15));
        var titulo = DadosEfetivos.TextoEfetivo(p, p.Incluidos[0], "titulo")!;
        Assert.Same(p.Incluidos[0], OrquestradorAnalise.ItemPorAssunto(p, titulo.ToUpperInvariant()));
        Assert.Null(OrquestradorAnalise.ItemPorAssunto(p, "assunto-que-nao-existe"));
    }

    [Fact]
    public void AnaliseClaude_CopiaGravadaAntesDoNomeProprioContinuaComOsSubagentesAntigos()
    {
        // Execuções gravadas antes de 2026-11-28 têm a cópia com o nome analise-claude; a retomada mantém esse prefixo.
        var raiz = Path.Combine(Path.GetTempPath(), "pmvni-copia-" + Guid.NewGuid().ToString("N"));
        try
        {
            var skill = Directory.CreateDirectory(Path.Combine(raiz, "skills", "analise-claude")).FullName;
            Directory.CreateDirectory(Path.Combine(raiz, ".claude-plugin"));
            Assert.Equal("analise-claude", PerfisDoPlugin.NomeDaCopiaClaude(skill));
            File.WriteAllText(Path.Combine(raiz, ".claude-plugin", "plugin.json"), """{"name":"analise-claude","version":"1.0.2"}""");
            Assert.Equal("analise-claude", PerfisDoPlugin.NomeDaCopiaClaude(skill));
            File.WriteAllText(Path.Combine(raiz, ".claude-plugin", "plugin.json"), """{"name":"analise-claude-exec","version":"1.0.2"}""");
            Assert.Equal(PerfisDoPlugin.NomeCopiaClaude, PerfisDoPlugin.NomeDaCopiaClaude(skill));
        }
        finally { Directory.Delete(raiz, true); }
    }

    sealed class AoIniciarGrupos(Action acao) : IProgress<ProgressoAnalise>
    {
        public void Report(ProgressoAnalise valor)
        {
            if (valor.Situacao?.Etapa == "analisar_grupos") acao();
        }
    }

    [Theory]
    [InlineData("alterada", "A entrada mudou durante a análise.")]
    [InlineData("removida", "A entrada mudou durante a análise.")]
    [InlineData("bloqueada", "Não foi possível conferir a entrada ao final da análise.")]
    [InlineData("inalterada", null)]
    public async Task AnaliseChatGpt_ConfereEntradaSemInterromperEntrega(string estado, string? esperado)
    {
        using var c = new Cena("conferencia-entrada", "ok", Provedor.ChatGpt);
        var skill = Path.Combine(c.Pasta, "analise-chatgpt");
        var refs = Directory.CreateDirectory(Path.Combine(skill, "references")).FullName;
        File.WriteAllText(Path.Combine(refs, "grupos.json"), "[]");
        var rodadas = Path.Combine(c.Pasta, "rodadas.txt");
        var cenario = Path.Combine(c.Pasta, "cenario-plugin.json");
        File.WriteAllText(cenario, JsonSerializer.Serialize(new
        {
            analise_chatgpt = new { pacote = RelatorioFicticio(c), rodadas, pausa = "", montagem_invalida = "" }
        }));
        var pedido = c.Pedido(Provedor.ChatGpt) with
        {
            RotaCodex = "openai",
            Pecas = c.Pecas with { AnaliseChatGpt = skill, VersaoAnaliseChatGpt = OrquestradorAnalise.VersaoMinimaAnaliseChatGpt, Node = c.Pecas.Codex }
        };
        var orq = new OrquestradorAnalise
        {
            AmbienteExtra = new Dictionary<string, string> { ["AGENTE_FALSO_CENARIO"] = cenario },
            CaminhoTravaDoKit = c.TravaDoKit
        };
        // A intervenção ocorre após a gravação da entrada, sem depender do tempo de resposta do agente.
        var peca = Path.Combine(c.Processo.Pasta, "PROJETO", "INICIAL", "planta-ficticia.pdf");
        var hashInicial = EstadoDisco.Ler(peca).Sha256;
        FileStream? trava = null;
        var progresso = new AoIniciarGrupos(() =>
        {
            if (estado == "alterada") File.WriteAllText(peca, "nova versão");
            if (estado == "removida") File.Delete(peca);
            if (estado == "bloqueada") trava = File.Open(peca, FileMode.Open, FileAccess.Read, FileShare.None);
        });
        using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        FimAnalise fim;
        try { fim = await orq.ExecutarAsync(pedido, progresso, ct.Token); }
        finally { trava?.Dispose(); }

        Assert.True(fim.Situacao == "aguardando_abertura", fim.Mensagem);
        Assert.Single(File.ReadAllLines(rodadas));
        var pasta = OrquestradorAnalise.PastaAnaliseChatGpt(c.RaizDados, c.Processo.Pasta, c.Registro.Pasta);
        Assert.Contains(hashInicial, File.ReadAllText(Path.Combine(pasta, "entrada-editor.json")));
        var avisos = Pacote.Ler(fim.Documento!).Conteudo.Manifesto.Avisos.Where(a => a.Itens.Count == 0);
        if (esperado is null)
        {
            Assert.DoesNotContain(avisos, a => a.Mensagem.Contains("entrada", StringComparison.OrdinalIgnoreCase));
            return;
        }
        var aviso = Assert.Single(avisos, a => a.Mensagem.StartsWith(esperado, StringComparison.Ordinal));
        var diario = Assert.Single(DiarioAnaliseChatGpt.Listar(Path.Combine(pasta, DiarioAnaliseChatGpt.Pasta)));
        var eventos = File.ReadLines(DiarioAnaliseChatGpt.LogDe(diario.Arquivo)).Select(l => JsonSerializer.Deserialize<EventoDoPlugin>(l)!);
        Assert.Single(eventos, e => e.Tipo == "aviso" && e.Titulo == aviso.Mensagem);
    }

    [Fact]
    public async Task HostDoCodexRemovidoComSaidaZeroPreservaGruposESoPublicaAposRetomada()
    {
        using var c = new Cena("host-removido", "ok", Provedor.ChatGpt);
        var skill = Path.Combine(c.Pasta, "analise-chatgpt");
        var refs = Directory.CreateDirectory(Path.Combine(skill, "references")).FullName;
        File.WriteAllText(Path.Combine(refs, "grupos.json"), "[]");
        var rodadas = Path.Combine(c.Pasta, "rodadas.txt");
        var falha = Path.Combine(c.Pasta, "sem-host");
        var cenario = Path.Combine(c.Pasta, "cenario-plugin.json");
        File.WriteAllText(falha, "");
        File.WriteAllText(cenario, JsonSerializer.Serialize(new
        {
            analise_chatgpt = new { pacote = RelatorioFicticio(c), rodadas, pausa = "", montagem_invalida = "", host_ausente = falha }
        }));
        var pedido = c.Pedido(Provedor.ChatGpt) with
        {
            RotaCodex = "openai",
            Pecas = c.Pecas with { AnaliseChatGpt = skill, VersaoAnaliseChatGpt = OrquestradorAnalise.VersaoMinimaAnaliseChatGpt, Node = c.Pecas.Codex }
        };
        var orq = new OrquestradorAnalise
        {
            AmbienteExtra = new Dictionary<string, string> { ["AGENTE_FALSO_CENARIO"] = cenario },
            CaminhoTravaDoKit = c.TravaDoKit
        };
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var fim = await orq.ExecutarAsync(pedido, c.Progresso, prazo.Token);
        Assert.Equal("interrompida", fim.Situacao);
        Assert.Contains("Retomar análise", fim.Mensagem);
        Assert.Null(fim.Documento);
        Assert.Empty(Directory.EnumerateFiles(c.Processo.Pasta, "*.rpmvni", SearchOption.AllDirectories));
        var pasta = OrquestradorAnalise.PastaAnaliseChatGpt(c.RaizDados, c.Processo.Pasta, c.Registro.Pasta);
        var id = File.ReadAllText(Path.Combine(pasta, "id-execucao.txt"));
        Assert.True(File.Exists(Path.Combine(pasta, "entrega-plugin.rpmvni")));
        Assert.Equal(2, JsonNode.Parse(File.ReadAllText(Path.Combine(pasta, "conferencia.json")))!["grupos"]!.AsArray().Count);
        File.Delete(falha);
        var entrega = await orq.ExecutarAsync(pedido with { Retomar = true }, c.Progresso, prazo.Token);
        Assert.True(entrega.Situacao == "aguardando_abertura", entrega.Mensagem);
        Assert.Equal(2, File.ReadAllLines(rodadas).Length);
        Assert.Equal(id, File.ReadAllText(Path.Combine(pasta, "id-execucao.txt")));
        Assert.False(File.Exists(Path.Combine(c.Registro.Pasta, "codex-host-ausente.txt")));
    }

    [Theory]
    [InlineData("openai")]
    [InlineData("codex-lb")]
    public async Task AnaliseChatGpt_SessaoUnicaCancelaRetomaEImportaSomentePacoteValido(string rota)
    {
        using var c = new Cena("analise-chatgpt-rodadas", "ok", Provedor.ChatGpt);
        var skill = Directory.CreateDirectory(Path.Combine(c.Pasta, "analise-chatgpt")).FullName;
        Directory.CreateDirectory(Path.Combine(skill, "scripts"));
        Directory.CreateDirectory(Path.Combine(skill, "references"));
        var grupos = Enumerable.Range(1, 15).Select(i => new
        {
            id = i,
            nome = "Grupo fictício " + i,
            secoes = i <= 13 ? new[] { i * 2 - 1, i * 2 } : [i + 13],
            modelo = i is 14 or 15 ? "gpt-6.2-sol" : "gpt-6.1-terra",
            esforco = i <= 2 ? "low" : "medium"
        }).ToArray();
        File.WriteAllText(Path.Combine(skill, "references", "grupos.json"), JsonSerializer.Serialize(grupos));
        var fontesMonitor = Path.Combine(skill, "references");
        // A rota openai simula a matriz atual, a outra mantém o teste de uma cópia antiga.
        if (rota == "openai") File.WriteAllText(Path.Combine(skill, "scripts", "matriz.mjs"), "");
        var grupo = grupos[6];
        var matriz = new { grupos = new[] { new { grupo.id, grupo.modelo, grupo.esforco, auditoria = "conferida",
            secoes = grupo.secoes.Select(numero => new { numero, estado = "ANALISADO", evidencia = "Prancha fictícia 1" }) } } };
        File.WriteAllText(Path.Combine(fontesMonitor, "matriz-evidencias.json"), JsonSerializer.Serialize(matriz));
        var monitor = OrquestradorAnalise.LerMonitorChatGpt(fontesMonitor);
        Assert.Equal(1, monitor.GruposConcluidos);
        Assert.Equal(2, monitor.VerificacoesConcluidas);
        Assert.True(monitor.Rodadas.Single(r => r.Perfil.Numero == grupo.id).Confirmada);
        var parcial = new { id = grupos[0].id, secoes = new[] { new { numero = 1, estado = "ANALISADO", evidencia = "Página fictícia 4" } } };
        File.WriteAllText(Path.Combine(fontesMonitor, "grupo-01.json"), JsonSerializer.Serialize(parcial));
        File.WriteAllText(Path.Combine(fontesMonitor, "grupo-02.json"), "{");
        File.WriteAllText(Path.Combine(fontesMonitor, "consulta-qgis.json"), "{");
        monitor = OrquestradorAnalise.LerMonitorChatGpt(fontesMonitor);
        Assert.Equal(3, monitor.VerificacoesInformadas);
        Assert.Equal(1, monitor.GruposConcluidos);
        Assert.Equal(50d, monitor.Rodadas[0].Percentual);
        File.WriteAllText(Path.Combine(fontesMonitor, "id-execucao.txt"), Guid.NewGuid().ToString());
        Assert.Equal(0, OrquestradorAnalise.LerMonitorChatGpt(fontesMonitor).VerificacoesInformadas);
        var recebido = RelatorioFicticio(c);
        var bloqueio = Path.Combine(c.Pasta, "pausar.txt");
        var invalida = Path.Combine(c.Pasta, "invalidar.txt");
        var recusaCota = Path.Combine(c.Pasta, "cota.txt");
        var rodadas = Path.Combine(c.Pasta, "rodadas.txt");
        File.WriteAllText(bloqueio, "pausar");
        var arquivoCenario = Path.Combine(c.Pasta, "cenario-plugin.json");
        File.WriteAllText(arquivoCenario, JsonSerializer.Serialize(new
        {
            analise_chatgpt = new { pacote = recebido, rota, pausa = bloqueio, recusa_cota = recusaCota, montagem_invalida = invalida, rodadas, grupos }
        }));
        var pedido = c.Pedido(Provedor.ChatGpt) with
        {
            RotaCodex = rota,
            Texto = "Confira as peças da reapresentação.",
            Pecas = c.Pecas with { AnaliseChatGpt = skill, VersaoAnaliseChatGpt = OrquestradorAnalise.VersaoMinimaAnaliseChatGpt, Node = c.Pecas.Codex }
        };
        var orq = new OrquestradorAnalise
        {
            AmbienteExtra = new Dictionary<string, string> { ["AGENTE_FALSO_CENARIO"] = arquivoCenario },
            CaminhoTravaDoKit = c.TravaDoKit
        };
        using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var analise = orq.ExecutarAsync(pedido, c.Progresso, ct.Token);
        try
        {
            while (!File.Exists(rodadas))
                await Task.Delay(40, ct.Token);
        }
        finally { await ct.CancelAsync(); }
        var cancelada = await analise;
        Assert.True(cancelada.Situacao == "cancelada", cancelada.Mensagem);
        var trabalho = OrquestradorAnalise.PastaAnaliseChatGpt(pedido.RaizDados, pedido.Processo.Pasta, pedido.Registro.Pasta);
        string PromptRecebido() => File.ReadAllText(Path.Combine(trabalho, "pedido-recebido-codex.txt"));
        Assert.Contains(pedido.Texto!, PromptRecebido());
        File.Delete(bloqueio);
        File.WriteAllText(invalida, "recusar");
        Assert.Equal(rota, pedido.Registro.AcessoDaExecucao().RotaCodex);
        var retomar = pedido with { Retomar = true, Texto = "Reavalie também a drenagem.", RotaCodex = rota == "openai" ? "codex-lb" : "openai" };
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var parcialSalvo = Path.Combine(trabalho, "grupo-07.json");
        var id = File.ReadAllText(Path.Combine(trabalho, "id-execucao.txt"));
        var evidencia = JsonSerializer.Serialize(new { id = 7, id_execucao = id, secoes = parcial.secoes });
        File.WriteAllText(parcialSalvo, evidencia);
        var conferenciaParcial = Path.Combine(trabalho, "conferencia.json");
        const string preservada = """{"auditoria":{"situacao":"reaberta"},"itens":[{"id":"manter","auditado":true}]}""";
        if (rota == "openai")
        {
            var estado = new { id_execucao = id, grupos = new[] { new { id = 2, id_execucao = id, auditoria = "conferida" } },
                auditoria_reaberta = new { grupos = new[] { 5, 15 } } };
            File.WriteAllText(Path.Combine(trabalho, "matriz-evidencias.json"), JsonSerializer.Serialize(estado));
            File.WriteAllText(conferenciaParcial, preservada);
        }
        File.WriteAllText(Path.Combine(trabalho, "dados.json"), """{"entrada":"antiga"}""");
        File.WriteAllText(Path.Combine(trabalho, "vigiar-gerador.txt"), "");
        // Uma queda antes de produzir novos dados não autoriza reaproveitar o pacote antigo.
        var entregaAntiga = Path.Combine(trabalho, "entrega-plugin.rpmvni");
        File.Copy(recebido, entregaAntiga);
        File.WriteAllText(recusaCota, "recusa estruturada do serviço simulado");
        var semCota = await orq.ExecutarAsync(retomar, c.Progresso, prazo.Token);
        Assert.Equal("cota_esgotada", semCota.Situacao);
        Assert.Contains(retomar.Texto!, PromptRecebido());
        Assert.Contains("entrada-anterior.json", PromptRecebido());
        Assert.Null(semCota.Documento);
        Assert.True(File.Exists(entregaAntiga + ".entrada-anterior"));
        if (rota == "openai")
        {
            Assert.Equal(preservada, File.ReadAllText(conferenciaParcial));
            Assert.Single(File.ReadAllLines(Path.Combine(trabalho, "verificacoes-matriz.txt")));
            Assert.Contains("já executou matriz.mjs --verificar-retomada", PromptRecebido());
            Assert.Contains("conferidos: 2.", PromptRecebido());
            Assert.Contains("grupos 5, 15", PromptRecebido());
        }
        else Assert.DoesNotContain("já executou matriz.mjs", PromptRecebido());
        Assert.Equal(evidencia, File.ReadAllText(parcialSalvo));
        Assert.Equal(id, File.ReadAllText(Path.Combine(trabalho, "id-execucao.txt")));
        File.Delete(recusaCota);
        var interrompida = await orq.ExecutarAsync(retomar, c.Progresso, prazo.Token);
        Assert.Equal("interrompida", interrompida.Situacao);
        Assert.False(File.Exists(Path.Combine(trabalho, "chamadas-gerador.txt")));
        Assert.Contains("entrada-anterior.json", PromptRecebido());
        File.Delete(Path.Combine(trabalho, "matriz-evidencias.json"));
        Assert.Empty(Directory.EnumerateFiles(pedido.Processo.Pasta, "*.rpmvni", SearchOption.AllDirectories));
        File.Delete(invalida);
        var entrega = await orq.ExecutarAsync(retomar, c.Progresso, prazo.Token);
        Assert.True(entrega.Situacao == "aguardando_abertura", entrega.Mensagem);
        Assert.False(File.Exists(Path.Combine(trabalho, "dados-entrada-anterior.sha256")));
        var tentativas = DiarioAnaliseChatGpt.Listar(Path.Combine(trabalho, DiarioAnaliseChatGpt.Pasta));
        Assert.Equal(4, tentativas.Count);
        var atual = tentativas[0];
        Assert.True(atual.Consumo.Entrada >= 120L);
        Assert.True(atual.Consumo.Cache >= 85L);
        Assert.True(atual.Consumo.Saida >= 12L);
        Assert.True(atual.Consumo.CotaFinal);
        Assert.Contains("janela não informada", atual.Consumo.Texto());
        Assert.Equal(10080, Assert.Single(atual.Consumo.Ultima!.Janelas).Minutos);
        var log = File.ReadAllLines(DiarioAnaliseChatGpt.LogDe(atual.Arquivo)).Select(l => JsonSerializer.Deserialize<EventoDoPlugin>(l)!).ToList();
        Assert.Contains(log, l => l.Detalhe.Contains("resultado integral fictício"));
        Assert.Contains(log, l => l.Tipo == "stderr" && l.Detalhe == "diagnóstico fictício");
        Assert.Contains(log, l => l.Tipo == "arquivo" && l.Titulo.Contains("entrada-editor"));
        Assert.Equal("entrega", log.Last().Tipo);
        Assert.Null(atual.Consumo.Fim);
        Assert.True(DiarioAnaliseChatGpt.ConfirmarAbertura(trabalho, entrega.Entrega, entrega.Documento!, EstadoDisco.Ler(entrega.Documento!).Sha256));
        var aberto = DiarioAnaliseChatGpt.LerConsumo(atual.Arquivo)!;
        Assert.Equal("concluida", aberto.Estado);
        Assert.NotNull(aberto.Fim);
        Assert.Equal("fim", JsonSerializer.Deserialize<EventoDoPlugin>(File.ReadAllLines(DiarioAnaliseChatGpt.LogDe(atual.Arquivo)).Last())!.Tipo);
        Assert.False(Pacote.Ler(entrega.Documento!).SomenteLeitura);
        Assert.Equal(entrega.Documento, (await orq.ExecutarAsync(retomar, c.Progresso, CancellationToken.None)).Documento);
        var antesDaRetomadaLocal = File.ReadAllLines(rodadas);
        Assert.InRange(antesDaRetomadaLocal.Length, 3, 5); // Inclui a correção automática da montagem inválida.
        File.Move(Path.Combine(trabalho, "relatorio.rpmvni"), Path.Combine(trabalho, "entrega-plugin.rpmvni"), overwrite: true);
        Assert.Equal(entrega.Documento, (await orq.ExecutarAsync(retomar, c.Progresso, CancellationToken.None)).Documento);
        Assert.Equal(antesDaRetomadaLocal, File.ReadAllLines(rodadas));
    }

    [Theory]
    [InlineData("CONSULTADA", 12, true)]
    [InlineData("CONSULTADA", 34, false)]
    [InlineData("INDISPONIVEL", 12, false)]
    public void AnaliseChatGpt_SoAceitaMapaDeUmaFeicaoDaConsulta(string situacao, int numero, bool esperado)
    {
        var consulta = JsonNode.Parse("""{"candidatos":[{"feicao":12}]}""")!.AsObject();
        consulta["situacao"] = situacao;
        var territorial = new JsonObject { ["resultado"] = "CANDIDATO", ["feicao"] = numero };
        Assert.Equal(esperado, OrquestradorAnalise.FeicaoDaConsultaConfere(consulta, territorial));
    }

    sealed class CancelarAoAguardarConta(CancellationTokenSource cancelar) : IProgress<ProgressoAnalise>
    {
        public bool Aguardou { get; private set; }

        public void Report(ProgressoAnalise valor)
        {
            if (valor.Situacao?.Codigo != "AGUARDANDO_CONTA") return;
            Aguardou = true;
            cancelar.Cancel();
        }
    }

    [Fact]
    public async Task AnaliseChatGpt_RecusaPluginAusenteEContaIndisponivel()
    {
        using var c = new Cena("analise-chatgpt-sem-conta", "ok", Provedor.ChatGpt, dados =>
        {
            dados["analise_chatgpt"] = new JsonObject();
            dados["login"] = "nao";
        });
        var pedido = c.Pedido(Provedor.ChatGpt);
        var semPlugin = await c.Orq().ExecutarAsync(pedido, c.Progresso, CancellationToken.None);
        Assert.Contains("plugin analise-chatgpt", semPlugin.Mensagem);
        var skill = Directory.CreateDirectory(Path.Combine(c.Pasta, "kit", "skills", "analise-chatgpt")).FullName;
        File.WriteAllText(Path.Combine(skill, "SKILL.md"), "Teste de conta indisponível");
        var pronto = pedido with { Pecas = c.Pecas with { AnaliseChatGpt = skill, VersaoAnaliseChatGpt = OrquestradorAnalise.VersaoMinimaAnaliseChatGpt, Node = c.Pecas.Codex } };
        // O agente falso pode levar mais de dois segundos para abrir sob carga. Cancele ao entrar na espera.
        using var cancelar = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var progresso = new CancelarAoAguardarConta(cancelar);
        var fim = await c.Orq().ExecutarAsync(pronto, progresso, cancelar.Token);
        Assert.True(progresso.Aguardou);
        Assert.Equal("cancelada", fim.Situacao);
        var pasta = OrquestradorAnalise.PastaAnaliseChatGpt(pronto.RaizDados, pronto.Processo.Pasta, pronto.Registro.Pasta);
        Assert.Contains(Directory.GetFiles(Path.Combine(pasta, DiarioAnaliseChatGpt.Pasta), "*.eventos.jsonl"),
            log => File.ReadAllText(log).Contains("Aguardando a conta ChatGPT"));

    }
}
