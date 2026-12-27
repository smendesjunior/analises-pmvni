using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Agentes;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class GeminiWebAnaliseTestes
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Arquivamento_confere_o_lote_antes_de_limpar_o_formulario(bool vazio)
    {
        using var raiz = Ambiente.PastaDeTeste("gemini-anexos");
        var (processo, _) = CriacaoProcesso.Criar(raiz, "0001", 2026, "Fictício");
        var primeiro = Path.Combine(raiz, "projeto.pdf");
        var segundo = Path.Combine(raiz, "memorial.pdf");
        File.WriteAllText(primeiro, "Desenho fictício");
        if (vazio) File.WriteAllText(segundo, "");
        var avisos = 0;
        var entrada = new GeminiWebAnalise.EntradaProcesso(processo,
            [(primeiro, DestinoAnexo.ProjetoInicial), (segundo, DestinoAnexo.Documento)], null, null, () => avisos++);
        var erro = Assert.Throws<InvalidDataException>(() => GeminiWebAnalise.ArquivarAnexos(entrada, CancellationToken.None));
        Assert.Contains("memorial.pdf", erro.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, avisos);
        Assert.Empty(Directory.EnumerateFiles(processo.Pasta, "*", SearchOption.AllDirectories));

        File.WriteAllText(segundo, "Memorial fictício");
        GeminiWebAnalise.ArquivarAnexos(entrada, CancellationToken.None);
        Assert.Equal(1, avisos);
        Assert.Equal("Memorial fictício", File.ReadAllText(Path.Combine(processo.Pasta, "DOCUMENTOS", "MEMORIAL.PDF")));
        Assert.Equal("Desenho fictício", File.ReadAllText(Path.Combine(processo.Pasta, "PROJETO", "INICIAL", "PROJETO.PDF")));
    }

    static string? KitReal()
    {
        var ponteiro = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "pmvni-kit.json");
        if (File.Exists(ponteiro))
        {
            var raiz = JsonNode.Parse(File.ReadAllText(ponteiro))?["kit_root"]?.ToString();
            if (!string.IsNullOrWhiteSpace(raiz) && Directory.Exists(raiz)) return raiz;
        }
        var env = Environment.GetEnvironmentVariable("PMVNI_KIT_RAIZ");
        return !string.IsNullOrWhiteSpace(env) && Directory.Exists(env) ? env : null;
    }

    static string? NodeReal()
    {
        foreach (var pasta in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var cand = Path.Combine(pasta, "node.exe");
            if (File.Exists(cand)) return cand;
        }
        return null;
    }

    static JsonObject EntregaValidaCompleta(string baseLegalExtra = "PDM Lei 1.382/2020, Anexo VI (ZCC-2); LC 70/1990")
    {
        var secoes = new JsonArray();
        for (int n = 1; n <= 28; n++)
        {
            secoes.Add(new JsonObject
            {
                ["secao"] = n,
                ["titulo"] = $"Verificação técnica da seção {n}",
                ["estado"] = "ANALISADO",
                ["situacao"] = n == 9 ? "NAO_ATENDE" : (n == 15 ? "NAO_COMPROVADO" : "ATENDE"),
                ["referencia"] = "Projeto-R02.pdf, p. 1",
                ["verificacao"] = $"Análise técnica real da seção {n} com confronto de medidas e parâmetros legais.",
                ["providencia"] = n == 9 ? "Adequar o índice ao limite do PDM." : (n == 15 ? "Apresentar quadro completo." : "Sem providência pendente."),
                ["base_legal"] = baseLegalExtra,
            });
        }

        string[] controlesIds = ["cotas", "areas_indices", "esquadrias_ambientes", "qgis_identidade", "topografia_condicionantes", "operacao_fisica", "compatibilizacao", "conclusoes_pendencias"];
        var controles = new JsonArray(controlesIds.Select(id => (JsonNode)new JsonObject
        {
            ["id"] = id,
            ["estado"] = "ANALISADO",
            ["evidencia"] = $"Conferência técnica independente executada para {id}.",
        }).ToArray());

        return new JsonObject
        {
            ["secoes"] = secoes,
            ["auditoria"] = new JsonObject
            {
                ["capa"] = new JsonObject
                {
                    ["autoria"] = "Eng. Teste CREA-ES 12345/D",
                    ["caracterizacao"] = "Obra nova · Residência unifamiliar · 2 pavimentos",
                    ["pontos_confirmar"] = "Confirmar seção 9 (NÃO ATENDE) e seção 15 (NÃO COMPROVADO).",
                    ["resumoParametros"] = "TO 42%, CA 0,85, TP 25% conforme PDM.",
                },
                ["indices"] = new JsonObject
                {
                    ["zona"] = "ZCC-2",
                    ["declaracoes"] = new JsonArray
                    {
                        new JsonObject { ["rotulo"] = "Terreno", ["valor"] = "360,00 m²", ["fonte"] = "Projeto-R02.pdf, p. 1" },
                    },
                    ["linhas"] = new JsonArray
                    {
                        new JsonObject { ["icone"] = "plot", ["nome"] = "Área do terreno", ["calculo"] = "360,00 m²", ["projeto"] = "360,00 m²", ["limite"] = "Mín. 250 m²", ["situacao"] = "CONTA_CONFERE", ["texto"] = "Confere com o lote." },
                        new JsonObject { ["icone"] = "to", ["nome"] = "Taxa de ocupação", ["calculo"] = "151,2 / 360 = 42% <= 80%", ["projeto"] = "42%", ["limite"] = "Máx. 80%", ["situacao"] = "ATENDE", ["texto"] = "Atende ao PDM (42% <= 80%)." },
                    },
                },
                ["iluminacao"] = new JsonObject
                {
                    ["fonte"] = "Quadro de esquadrias",
                    ["ambientes"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["nome"] = "Sala comercial",
                            ["pavimento"] = "Térreo",
                            ["piso"] = "36,00 m²",
                            ["fracao"] = "1/6 (LC 70/1990, art. 133, II)",
                            ["minimo"] = "6,00 m²",
                            ["vaos"] = "J1 3,00 × 2,20 m (6,60 m²)",
                            ["total"] = "6,60 m²",
                            ["situacao"] = "CONTA_CONFERE",
                            ["observacao"] = "Atende ao vão mínimo de iluminação.",
                        },
                        new JsonObject
                        {
                            ["ambiente"] = "Depósito",
                            ["pavimento"] = "2º Pavto",
                            ["area_m2"] = 122.50,
                            ["minimo_m2"] = 20.42,
                            ["total_m2"] = 10.00,
                            ["fracao"] = "1/6",
                            ["situacao"] = "NAO_ATENDE",
                            ["observacao"] = "Vão abaixo do mínimo legal.",
                        },
                    },
                },
                ["historico_reanalise"] = new JsonObject
                {
                    ["arquivo"] = "Despacho 01",
                    ["pendencias"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["despacho"] = "Despacho 01 (item 1)",
                            ["exigencia"] = "Adequar o pé-direito do térreo.",
                            ["situacao_atual"] = "NAO_ATENDIDA — permanece 3,04 m.",
                        },
                    },
                },
                ["conclusao"] = "O projeto atende ao zoneamento, mas possui pendências (NAO_ATENDE; 42% <= 80%).\n- Adequar o índice ao limite do PDM.\n- Apresentar quadro completo.",
                ["controles"] = controles,
            },
        };
    }

    [Fact]
    public void ExtrairFerramentasEmbutidasGeraRelatorioMjs()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "pmvni-gemini-tools-" + Guid.NewGuid().ToString("N"));
        try
        {
            var pasta = GeminiWebAnalise.GarantirFerramentas(tmp);
            var script = Path.Combine(pasta, "relatorio.mjs");
            Assert.True(File.Exists(script));
            Assert.True(File.Exists(Path.Combine(pasta, "redacao.mjs")));
            var conteudo = File.ReadAllText(script);
            Assert.Contains("verificado-gemini.json", conteudo);
            Assert.Contains("Gemini Web", conteudo);
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        }
    }

    [Fact]
    public void ValidarEntregaCompletaAceita28SecoesEOitoControles()
    {
        var entrega = GeminiWebAnalise.ValidarEntregaCompleta(EntregaValidaCompleta());
        Assert.Equal(28, entrega.Verificacoes.Length);
        Assert.Equal(8, entrega.Controles.Length);
        Assert.Equal("NAO_ATENDE", entrega.Verificacoes.Single(v => v.Secao == 9).Situacao);
        Assert.Equal("NAO_COMPROVADO", entrega.Verificacoes.Single(v => v.Secao == 15).Situacao);
    }

    [Fact]
    public void ValidarEntregaCompletaRejeitaSecaoAusenteOuSituacaoInvalida()
    {
        var semSecao = EntregaValidaCompleta();
        semSecao["secoes"]!.AsArray().RemoveAt(27);
        Assert.Throws<InvalidDataException>(() => GeminiWebAnalise.ValidarEntregaCompleta(semSecao));

        var sitInvalida = EntregaValidaCompleta();
        sitInvalida["secoes"]!.AsArray()[0]!["situacao"] = "INVENTADA";
        Assert.Throws<InvalidDataException>(() => GeminiWebAnalise.ValidarEntregaCompleta(sitInvalida));
    }

    [Theory]
    [InlineData("ZCC-1")]
    [InlineData("ZCC-2")]
    [InlineData("ZCC2")]
    [InlineData("ZCN-1")]
    [InlineData("ZCN-2")]
    [InlineData("ZRC-1")]
    [InlineData("ZRC1")]
    [InlineData("ZRC-2")]
    [InlineData("ZRN-1")]
    [InlineData("ZRN-2")]
    [InlineData("ZRE")]
    [InlineData("ZDI")]
    [InlineData("ZIE")]
    [InlineData("ZEIS")]
    [InlineData("ZRUR")]
    public async Task RecorteNormativoCobreTodasAsZonasDoPdmNoKitReal(string zona)
    {
        var kit = KitReal();
        if (kit is null) return;

        var catalogo = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(kit, "00 - INDICE DO KIT", "catalogo_legislacao.json")))!.AsObject();
        var recorte = await GeminiWebRecorteNormativo.RecortarParaLoteAsync(
            kit,
            [4, 6, 7, 8],
            ["pdm", "codigo-obras"],
            catalogo,
            [],
            [],
            new GeminiWebRecorteNormativo.ContextoTerritorial([zona], "Sede", []),
            orcamentoTotalCaracteres: 32_000);

        var pdm = Assert.Single(recorte.Leis, l => l.Id == "pdm");
        Assert.NotEmpty(pdm.Trechos);
        var regex = GeminiWebRecorteNormativo.CriarRegexZona(zona)!;
        var textoPdm = string.Join("\n", pdm.Trechos.Select(t => t.Texto));
        Assert.Matches(regex, textoPdm);

        if (zona is "ZRC-1" or "ZRC1")
            Assert.Contains(recorte.Leis, l => l.Id.Contains("1743", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task BaseNormativaCompletaIncluiPdmIntegralCodigoDeObrasEAlteracoes()
    {
        var kit = KitReal();
        if (kit is null) return;

        var catalogo = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(kit, "00 - INDICE DO KIT", "catalogo_legislacao.json")))!.AsObject();
        var referencia = Path.Combine(kit, "01 - PLUGINS", "plugins", "analise-antigravity", "skills", "analise-antigravity", "references");
        var ocorrencias = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(referencia, "ocorrencias-frequentes.json")))!.AsObject();

        var baseCompleta = await GeminiWebRecorteNormativo.MontarBaseNormativaCompletaAsync(
            kit,
            catalogo,
            ocorrencias["ocorrencias"]!.AsArray().OfType<JsonObject>().ToArray(),
            ocorrencias["gatilhos"]!.AsArray().OfType<JsonObject>().ToArray(),
            new GeminiWebRecorteNormativo.ContextoTerritorial(["ZCC-2"], "Sede", []));

        Assert.Contains(baseCompleta.LegislacaoIntegral, l => l.Id == "pdm" && l.TextoCompleto.Length > 100_000);
        Assert.Contains(baseCompleta.LegislacaoIntegral, l => l.Id == "codigo-obras" && l.TextoCompleto.Length > 50_000);
        Assert.Contains(baseCompleta.LegislacaoIntegral, l => l.Id == "nbr-9050");
        Assert.Contains(baseCompleta.LegislacaoIntegral, l => l.Id.Contains("1743", StringComparison.OrdinalIgnoreCase));
        Assert.NotEmpty(baseCompleta.RecorteDaZona.Leis);
    }

    [Fact]
    public void EnderecoQgisRespeitaLinhasECompletaNumeroDaOutraPeca()
    {
        var enderecos = JsonSerializer.SerializeToNode(GeminiWebAnalise.ExtrairEnderecos(
            "Frente | Rua Hipotética\n30 m\nEsquema sem escala\nRua Hipotética, nº 25\nAv. Central\nEscada de 16 espelhos"))!.AsArray();
        Assert.Equal(2, enderecos.Count);
        Assert.Equal("Rua Hipotética", enderecos[0]!["logradouro"]!.ToString());
        Assert.Equal("25", enderecos[0]!["numero"]!.ToString());
        Assert.Equal("Av. Central", enderecos[1]!["logradouro"]!.ToString());
    }

    [Fact]
    public void HistoricoPreservaOrigemEExigeEvidenciaMesmoQuandoAtendida()
    {
        var auditoria = EntregaValidaCompleta()["auditoria"]!.AsObject();
        var itens = auditoria["historico_reanalise"]!["pendencias"]!.AsArray();
        itens.Clear();
        Assert.Throws<InvalidDataException>(() => GeminiWebAnalise.ValidarHistorico(auditoria));
        var linha = new JsonObject
        {
            ["origem"] = "Despacho 01, item 1", ["situacao"] = "ATENDIDA",
            ["pendencia"] = "Cotar a vaga", ["confronto"] = "V1 cotada na revisão 02.",
        };
        itens.Add(linha);
        Assert.Throws<InvalidDataException>(() => GeminiWebAnalise.ValidarHistorico(auditoria));
        linha["evidencia"] = "A01, revisão 02, 2,50 x 5,00 m";
        GeminiWebAnalise.ValidarHistorico(auditoria);
        var anterior = auditoria.DeepClone().AsObject();
        itens.Add(linha.DeepClone());
        Assert.Throws<InvalidDataException>(() => GeminiWebAnalise.ValidarHistorico(auditoria));
        itens.RemoveAt(1);
        linha["origem"] = "Despacho 02";
        Assert.Throws<InvalidDataException>(() => GeminiWebAnalise.ValidarHistorico(auditoria, anterior));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task FluxoCompletoGeminiWebEnviaTodosOsArquivosEGeraRpmvniEditavelNaPastaDoProcesso(bool reanalise, bool omitirItem)
    {
        var kit = KitReal();
        var node = NodeReal();
        if (kit is null || node is null) return;

        var tmp = Path.Combine(Path.GetTempPath(), "pmvni-gemini-e2e-" + Guid.NewGuid().ToString("N"));
        var permitidosAntes = TravaDeProgramas.Permitidos;
        try
        {
            TravaDeProgramas.Permitidos = permitidosAntes is null ? [node] : [.. permitidosAntes, node];
            var pastaProcesso = Directory.CreateDirectory(Path.Combine(tmp, "2026 - 99999 - TESTE GEMINI")).FullName;
            var pastaProjeto = Directory.CreateDirectory(Path.Combine(pastaProcesso, "PROJETO")).FullName;
            var pastaDocs = Directory.CreateDirectory(Path.Combine(pastaProcesso, "DOCUMENTOS")).FullName;
            await File.WriteAllTextAsync(Path.Combine(pastaProjeto, "Projeto-R02.txt"), "PROJETO ARQUITETONICO RESIDENCIA 2 PAVIMENTOS AREA TERRENO 360M2");
            await File.WriteAllBytesAsync(Path.Combine(pastaProjeto, "Prancha-P01.png"), [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
            await File.WriteAllBytesAsync(Path.Combine(pastaDocs, "ART-12345.jpg"), [0xFF, 0xD8, 0xFF, 0xE0]);

            if (reanalise)
            {
                var etapa = Directory.CreateDirectory(Path.Combine(pastaProcesso, "DESPACHO 01 - 2026-01-01"));
                await File.WriteAllTextAsync(Path.Combine(etapa.FullName, "DESPACHO CORRECAO.doc"), "Cotar a vaga e a janela.");
            }
            var processo = new Processo(pastaProcesso, "2026 - 99999 - TESTE GEMINI", 99999, 2026, "TESTE GEMINI");
            var ferramentas = GeminiWebAnalise.GarantirFerramentas(Path.Combine(tmp, "ferramentas"));
            var anexosRecebidos = new List<string>();
            var chamadas = new List<(string Etapa, int QtdAnexos, bool NovaConversa, bool ExigirJson)>();

            var agente = new GeminiWebAnalise(node, ferramentas, Path.Combine(tmp, "perfil"), kit)
            {
                SolicitarNoWebView = (etapa, pedido, anexos, novaConversa, exigirJson, ct) =>
                {
                    chamadas.Add((etapa, anexos.Length, novaConversa, exigirJson));
                    anexosRecebidos.AddRange(anexos.Select(a => a.Nome));
                    Assert.True(exigirJson);
                    var dados = EntregaValidaCompleta();
                    var historico = dados["auditoria"]!["historico_reanalise"]!["pendencias"]!.AsArray();
                    if (reanalise)
                    {
                        historico.Clear();
                        historico.Add(new JsonObject
                        {
                            ["origem"] = "Despacho 01, item 1", ["situacao"] = "ATENDIDA",
                            ["pendencia"] = "Cotar a vaga", ["confronto"] = "V1 cotada.", ["evidencia"] = "R02, A01"
                        });
                        if (chamadas.Count != 3 || !omitirItem)
                            historico.Add(new JsonObject
                            {
                                ["origem"] = "Despacho 01, item 2", ["situacao"] = chamadas.Count == 3 ? "ATENDIDA_PARCIAL" : "PENDENTE",
                                ["pendencia"] = "Detalhar J1", ["confronto"] = "Falta a altura.", ["evidencia"] = "R02, A02"
                            });
                    }
                    else historico[0]!["situacao_atual"] = "Não cumprida — permanece 3,04 m.";
                    return Task.FromResult(new GeminiWebAnalise.RespostaGemini("Neon", "Tarefas", dados));
                },
            };

            var entrada = new GeminiWebAnalise.EntradaProcesso(processo, [], "Conferir recuos e índices", null,
                PreservarDiagnostico: !omitirItem);
            var resultado = await agente.AnalisarProcessoAsync(Path.Combine(tmp, "dados"), entrada);

            // Turno 1: análise completa (nova conversa + ZIP); Turno 2: contra-análise e revisão na mesma conversa (sem reenviar anexos).
            Assert.Equal(reanalise ? 3 : 2, chamadas.Count);
            if (reanalise)
            {
                Assert.Equal(("Contraprova do histórico", 0, false, true), chamadas[2]);
                Assert.Equal(!omitirItem, resultado.HistoricoConferido);
                Assert.Equal(omitirItem, File.Exists(Path.Combine(resultado.Registro, "aviso-historico.txt")));
            }
            else Assert.Null(resultado.HistoricoConferido);
            Assert.True(chamadas[0].NovaConversa);
            Assert.False(chamadas[1].NovaConversa);
            Assert.Equal(0, chamadas[1].QtdAnexos);
            Assert.Contains("Pacote-Analise-PMVNI.zip", anexosRecebidos);
            Assert.Contains(anexosRecebidos, n => n.EndsWith("Prancha-P01.png", StringComparison.OrdinalIgnoreCase));

            var zipPath = Path.Combine(resultado.Registro, "Pacote-Analise-PMVNI.zip");
            Assert.True(File.Exists(zipPath));
            using (var zip = System.IO.Compression.ZipFile.OpenRead(zipPath))
            {
                var nomesZip = zip.Entries.Select(e => e.FullName).ToArray();
                Assert.Contains("01-kit/01-Roteiro-e-QGIS-PMVNI.json", nomesZip);
                Assert.Contains("01-kit/ocorrencias-frequentes.json", nomesZip);
                Assert.Contains("02-legislacao/recorte-zona-qgis.json", nomesZip);
                Assert.DoesNotContain("02-legislacao/02-Legislacao-PMVNI.json", nomesZip);
                Assert.Contains(nomesZip, n => n.StartsWith("02-legislacao/normas/", StringComparison.OrdinalIgnoreCase));
                Assert.Contains("03-qgis/resumo-qgis.json", nomesZip);
                Assert.Contains("04-processo/03-Dossie-Processo.txt", nomesZip);
                Assert.Contains(nomesZip, n => n.EndsWith("Prancha-P01.png", StringComparison.OrdinalIgnoreCase));
                Assert.Contains(nomesZip, n => n.EndsWith("ART-12345.jpg", StringComparison.OrdinalIgnoreCase));
            }

            Assert.True(File.Exists(resultado.Arquivo));
            Assert.StartsWith(pastaProcesso, resultado.Arquivo, StringComparison.OrdinalIgnoreCase);

            var pacote = Pacote.Ler(resultado.Arquivo, completarMapa: true);
            Assert.False(pacote.SomenteLeitura);
            var itens = pacote.Conteudo.Projeto.Itens;
            // Seções 1..25 no corpo público (26..28 ficam em conferências internas), ordenadas com ATENDE primeiro.
            Assert.Equal(25, itens.Count);
            Assert.Equal("ATENDE", itens[0].Situacao.Original?.ToString());
            Assert.Equal("NAO_COMPROVADO", itens[^1].Situacao.Original?.ToString());
            Assert.Contains(itens, i => i.Situacao.Original?.ToString() == "NAO_ATENDE");
            Assert.Contains(itens, i => i.Situacao.Original?.ToString() == "NAO_COMPROVADO");
            Assert.All(itens, i => Assert.False(string.IsNullOrWhiteSpace(i.Campos["base_legal"].Original?.ToString())));

            // Sem falsos avisos de auditoria/perfil/capa/localização/iluminação na montagem do pacote (apenas o aviso legítimo de mapa ausente sem Itens).
            var avisoUnico = Assert.Single(pacote.Conteudo.Manifesto.Avisos);
            Assert.StartsWith("Mapa de localização indisponível.", avisoUnico.Mensagem, StringComparison.Ordinal);
            Assert.Empty(avisoUnico.Itens);
            Assert.All(itens.Where(i => i.Situacao.Original?.ToString() == "ATENDE"),
                i => Assert.False(i.Outros.TryGetPropertyValue("conferir", out var conf) && !string.IsNullOrWhiteSpace(conf?.ToString())));

            // Conferência final de publicação e renderização do Editor (rascunho: false) deve passar com ZERO erros bloqueantes!
            var errosFinais = OrquestradorAnalise.ConferirLeituraDoRelatorio(pacote.Conteudo, tmp);
            Assert.Empty(errosFinais);

            // Confere preservação de iluminação, histórico de reanálise, normalização de índices e limpeza de códigos internos no texto público.
            using (var rpm = System.IO.Compression.ZipFile.OpenRead(resultado.Arquivo))
            {
                using var sr = new StreamReader(rpm.GetEntry("original/recebido.json")!.Open());
                var dadosGerados = JsonNode.Parse(await sr.ReadToEndAsync())!.AsObject();
                var itensPublicos = dadosGerados["itens"]!.AsArray().OfType<JsonObject>().ToArray();
                Assert.All(itensPublicos.Where(i => i["situacao"]?.ToString() == "ATENDE"),
                    i => Assert.Equal("Nenhuma correção necessária.", i["providencia"]!.ToString()));
                var itemPendente = itensPublicos.Single(i => i["id"]?.ToString() == "GM-15");
                Assert.NotEqual(itemPendente["verificacao"]!.ToString(), itemPendente["conferir"]!.ToString());
                Assert.Equal(2, dadosGerados["iluminacao"]!["ambientes"]!.AsArray().Count);
                Assert.All(dadosGerados["capa"]!["quadros"]!.AsArray().OfType<JsonObject>(),
                    q => Assert.Contains(q["cor"]?.ToString(), new[] { "g", "y" }));
                Assert.True(dadosGerados["localizacao"]!["dados"]!.AsArray().Count >= 3);
                var hist = dadosGerados["historico_reanalise"]!["pendencias"]!.AsArray();
                Assert.Equal(reanalise ? 2 : 1, hist.Count);
                Assert.Equal(reanalise ? "Atendida" : "Não atendida", hist[0]!["situacao"]!.ToString());
                if (reanalise)
                {
                    Assert.Equal("REANÁLISE", dadosGerados["capa"]!["rotulo_data"]!.ToString());
                    Assert.Equal(omitirItem ? "Pendente" : "Atendida parcialmente", hist[1]!["situacao"]!.ToString());
                }
                Assert.DoesNotContain(dadosGerados["fontes"]!.AsArray(), f => f?["rotulo"]?.ToString().Contains("IA", StringComparison.OrdinalIgnoreCase) == true);
                var linhaTo = dadosGerados["indices"]!["linhas"]!.AsArray().OfType<JsonObject>().Single(l => l["icone"]?.ToString() == "to");
                Assert.Equal("CONTA_CONFERE", linhaTo["situacao"]?.ToString());
                Assert.DoesNotContain("<=", linhaTo["texto"]?.ToString() ?? "", StringComparison.Ordinal);
                var conclusaoGerada = dadosGerados["conclusao"]?.ToString() ?? "";
                Assert.DoesNotContain("NAO_ATENDE", conclusaoGerada, StringComparison.Ordinal);
                Assert.DoesNotContain("<=", conclusaoGerada, StringComparison.Ordinal);
            }
        }
        finally
        {
            TravaDeProgramas.Permitidos = permitidosAntes;
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FluxoComMaisDeSeisPecasEnviaEmLotesDeAteDezNaMesmaConversa(bool simularFalhas)
    {
        var kit = KitReal();
        var node = NodeReal();
        if (kit is null || node is null) return;

        var tmp = Path.Combine(Path.GetTempPath(), "pmvni-gemini-lotes-" + Guid.NewGuid().ToString("N"));
        var permitidosAntes = TravaDeProgramas.Permitidos;
        try
        {
            TravaDeProgramas.Permitidos = permitidosAntes is null ? [node] : [.. permitidosAntes, node];
            var pastaProcesso = Directory.CreateDirectory(Path.Combine(tmp, "2026 - 77777 - LOTES")).FullName;
            var pastaProjeto = Directory.CreateDirectory(Path.Combine(pastaProcesso, "PROJETO")).FullName;
            var pastaDocs = Directory.CreateDirectory(Path.Combine(pastaProcesso, "DOCUMENTOS")).FullName;
            // Cria 5 pranchas da MESMA revisão atual + 4 documentos visuais distintos = 9 binários (3 base + 7 principais + 2 excedentes visuais no lote prévio)
            // + 2 revisões antigas que devem ser descartadas dos anexos binários.
            await File.WriteAllBytesAsync(Path.Combine(pastaProjeto, "REVISAO 01 - antiga.png"), [0x89, 0x50, 0x4E, 0x47, 0x99]);
            for (int i = 1; i <= 5; i++)
                await File.WriteAllBytesAsync(Path.Combine(pastaProjeto, $"REVISAO 05 - Prancha-{i}.png"), [0x89, 0x50, 0x4E, 0x47, (byte)i]);
            for (int i = 1; i <= 4; i++)
                await File.WriteAllBytesAsync(Path.Combine(pastaDocs, $"Documento-{i}.jpg"), [0xFF, 0xD8, 0xFF, (byte)(0xE0 + i)]);

            if (simularFalhas)
                for (int i = 1; i <= 2; i++)
                {
                    using var arquivo = File.OpenWrite(Path.Combine(pastaDocs, $"Documento-{i}.jpg"));
                    arquivo.SetLength(19 * 1024 * 1024);
                }
            var processo = new Processo(pastaProcesso, "2026 - 77777 - LOTES", 77777, 2026, "LOTES");
            var ferramentas = GeminiWebAnalise.GarantirFerramentas(Path.Combine(tmp, "ferramentas"));
            var chamadas = new List<(string Etapa, int QtdAnexos, bool NovaConversa, bool ExigirJson, string[] Nomes)>();

            var agente = new GeminiWebAnalise(node, ferramentas, Path.Combine(tmp, "perfil"), kit)
            {
                SolicitarNoWebView = (etapa, pedido, anexos, novaConversa, exigirJson, ct) =>
                {
                    // Simula o Gemini Web recusando .zip para testar o fallback automático para envio estruturado em lotes!
                    if (anexos.Any(a => a.Nome.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
                    {
                        Assert.False(simularFalhas, "Não enviar ZIP que omite peças por tamanho.");
                        throw new GeminiWebAnalise.AnexoZipRejeitadoException("Tipo .zip não suportado.");
                    }
                    chamadas.Add((etapa, anexos.Length, novaConversa, exigirJson, anexos.Select(a => a.Nome).ToArray()));
                    if (simularFalhas && etapa == "Análise completa")
                        throw new GeminiWebAnalise.FormatoRespostaGeminiException("JSON incompleto no navegador");
                    if (simularFalhas && etapa == "Contra-análise e revisão")
                        throw new TimeoutException("Contra-análise expirou");
                    var dados = exigirJson ? EntregaValidaCompleta() : new JsonObject();
                    return Task.FromResult(new GeminiWebAnalise.RespostaGemini("Neon", "Tarefas", dados));
                },
            };

            var resultado = await agente.AnalisarProcessoAsync(Path.Combine(tmp, "dados"), new GeminiWebAnalise.EntradaProcesso(processo, [], null, null));

            Assert.Equal(!simularFalhas, resultado.ContraAnaliseConcluida);
            Assert.Equal(simularFalhas, Directory.Exists(resultado.Registro));
            Assert.Equal(9, chamadas.SelectMany(c => c.Nomes).Where(n => n.EndsWith(".jpg") || n.EndsWith(".png")).Distinct().Count());
            if (simularFalhas)
            {
                Assert.Equal(4, chamadas.Count);
                Assert.Equal("Correção do JSON", chamadas[2].Etapa);
                Assert.False(chamadas[2].NovaConversa);
                Assert.Empty(chamadas[2].Nomes);
                Assert.True(File.Exists(Path.Combine(resultado.Registro, "aviso-contra-analise.txt")));
                Assert.True(File.Exists(Path.Combine(resultado.Registro, "resposta-gemini-tentativa-1-invalida.json")));
            }
            else Assert.Equal(3, chamadas.Count);
            // Lote prévio: abre a conversa, envia os 2 excedentes visuais (revisão 01 antiga foi descartada!).
            Assert.True(chamadas[0].NovaConversa);
            Assert.False(chamadas[0].ExigirJson);
            Assert.Equal(2, chamadas[0].QtdAnexos);
            Assert.DoesNotContain(chamadas.SelectMany(c => c.Nomes), n => n.Contains("REVISAO_01", StringComparison.OrdinalIgnoreCase));
            // Turno principal: reutiliza a MESMA conversa, envia 3 base + 7 prioritários (= 10) e exige JSON/Tarefas.
            Assert.False(chamadas[1].NovaConversa);
            Assert.True(chamadas[1].ExigirJson);
            Assert.Equal(10, chamadas[1].QtdAnexos);
            Assert.Contains("01-Roteiro-e-QGIS-PMVNI.json", chamadas[1].Nomes);
            Assert.Contains("02-Legislacao-PMVNI.json", chamadas[1].Nomes);
            Assert.Contains("03-Dossie-Processo.txt", chamadas[1].Nomes);
            // Turno de contra-análise: mesma conversa, sem reenviar anexos.
            Assert.False(chamadas[^1].NovaConversa);
            Assert.True(chamadas[^1].ExigirJson);
            Assert.Equal(0, chamadas[^1].QtdAnexos);
            Assert.True(File.Exists(resultado.Arquivo));
        }
        finally
        {
            TravaDeProgramas.Permitidos = permitidosAntes;
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        }
    }

    [Fact]
    public async Task FluxoRejeitaQuandoModeloOuModoNaoEhNeonHighETarefas()
    {
        var kit = KitReal();
        var node = NodeReal();
        if (kit is null || node is null) return;

        var tmp = Path.Combine(Path.GetTempPath(), "pmvni-gemini-guard-" + Guid.NewGuid().ToString("N"));
        try
        {
            var pastaProcesso = Directory.CreateDirectory(Path.Combine(tmp, "2026 - 88888 - GUARDA")).FullName;
            await File.WriteAllTextAsync(Path.Combine(pastaProcesso, "memorial.txt"), "Memorial descritivo");
            var processo = new Processo(pastaProcesso, "2026 - 88888 - GUARDA", 88888, 2026, "GUARDA");
            var ferramentas = GeminiWebAnalise.GarantirFerramentas(Path.Combine(tmp, "ferramentas"));

            var agente = new GeminiWebAnalise(node, ferramentas, Path.Combine(tmp, "perfil"), kit)
            {
                SolicitarNoWebView = (_, _, _, _, _, _) =>
                    Task.FromResult(new GeminiWebAnalise.RespostaGemini("Flash", "Normal", EntregaValidaCompleta())),
            };

            await Assert.ThrowsAsync<InvalidDataException>(() =>
                agente.AnalisarProcessoAsync(Path.Combine(tmp, "dados"), new GeminiWebAnalise.EntradaProcesso(processo, [], null, null)));
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        }
    }

    [Fact]
    public async Task FluxoSanitizaColchetesContradicaoDaCapaEVaosSemTotalSemErrosDeConferencia()
    {
        var kit = KitReal();
        var node = NodeReal();
        if (kit is null || node is null) return;

        var tmp = Path.Combine(Path.GetTempPath(), "pmvni-gemini-sanit-" + Guid.NewGuid().ToString("N"));
        var permitidosAntes = TravaDeProgramas.Permitidos;
        try
        {
            TravaDeProgramas.Permitidos = permitidosAntes is null ? [node] : [.. permitidosAntes, node];
            var pastaProcesso = Directory.CreateDirectory(Path.Combine(tmp, "2026 - 55555 - SANITIZACAO")).FullName;
            var pastaProjeto = Directory.CreateDirectory(Path.Combine(pastaProcesso, "PROJETO")).FullName;
            await File.WriteAllTextAsync(Path.Combine(pastaProjeto, "Memorial.txt"), "Memorial descritivo completo");

            var processo = new Processo(pastaProcesso, "2026 - 55555 - SANITIZACAO", 55555, 2026, "SANITIZACAO");
            var ferramentas = GeminiWebAnalise.GarantirFerramentas(Path.Combine(tmp, "ferramentas"));

            var respostaComArmadilhas = EntregaValidaCompleta();
            respostaComArmadilhas["auditoria"]!["capa"]!["pontos_confirmar"] = "Sem pendências.";
            respostaComArmadilhas["auditoria"]!["indices"]!["zona"] = "Zona não identificada";
            respostaComArmadilhas["auditoria"]!["conclusao"] = "Apresentar [certidão atualizada] e corrigir item pendente.";
            var amb0 = respostaComArmadilhas["auditoria"]!["iluminacao"]!["ambientes"]![0]!.AsObject();
            amb0.Remove("total"); // Força vão sem área para validar fallback de sem_area + tipo preenchido.

            bool arquivouNotificado = false;
            var origemAnexo = Path.Combine(tmp, "novo-anexo.txt");
            await File.WriteAllTextAsync(origemAnexo, "Documento complementar");

            var agente = new GeminiWebAnalise(node, ferramentas, Path.Combine(tmp, "perfil"), kit)
            {
                SolicitarNoWebView = (_, _, _, _, _, _) =>
                    Task.FromResult(new GeminiWebAnalise.RespostaGemini("Neon", "Tarefas", respostaComArmadilhas)),
            };

            var entrada = new GeminiWebAnalise.EntradaProcesso(
                processo,
                [(origemAnexo, DestinoAnexo.Documento)],
                null,
                null,
                AoArquivarAnexos: () => arquivouNotificado = true);

            var resultado = await agente.AnalisarProcessoAsync(Path.Combine(tmp, "dados"), entrada);
            Assert.True(arquivouNotificado);

            var pacote = Pacote.Ler(resultado.Arquivo, completarMapa: true);
            var errosFinais = OrquestradorAnalise.ConferirLeituraDoRelatorio(pacote.Conteudo, tmp);
            Assert.Empty(errosFinais);
        }
        finally
        {
            TravaDeProgramas.Permitidos = permitidosAntes;
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        }
    }
}
