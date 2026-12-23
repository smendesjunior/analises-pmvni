#if PMVNI_DEEPSEEK_DEV
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Text;
using Pmvni.Agentes;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Agentes.Testes;

[Collection("Ambiente")]
public sealed class DeepSeekChatDevTestes
{
    static readonly int[][] Plano = Enumerable.Range(1, 28).Chunk(6).ToArray();

    [Fact]
    public void Aceita_as_28_secoes_com_recalculo_e_auditoria_completos()
    {
        var resposta = Resposta();
        resposta["lotes"]![2]!["secoes"]![0]!["evidencia"] = "P01 p. 1: sala 18 m², J1 1,50x1,20 m, B1 4 m². Abertura útil ausente.";
        var validada = DeepSeekChatDev.Validar(resposta, Plano);
        Assert.Equal(Enumerable.Range(1, 28), validada.Verificacoes.Select(v => v.Secao));
        Assert.Equal("cotas", validada.Controles[0].Id);
        Assert.Equal("conclusoes_pendencias", validada.Controles[^1].Id);
    }

    [Fact]
    public void Aceita_indices_da_auditoria_em_razao_decimal()
    {
        var resposta = Resposta();
        resposta["auditoria"]!["ocupacao"] = 0.25m;
        resposta["auditoria"]!["permeabilidade"] = 0.2m;
        var validada = DeepSeekChatDev.Validar(resposta, Plano);
        Assert.Equal(28, validada.Verificacoes.Length);
        Assert.Equal(8, validada.Controles.Length);
    }

    [Fact]
    public async Task Uma_janela_de_login_em_uso_impede_uma_segunda_analise_do_mesmo_perfil()
    {
        using var pasta = Ambiente.PastaDeTeste(nameof(Uma_janela_de_login_em_uso_impede_uma_segunda_analise_do_mesmo_perfil));
        var perfil = Path.Combine(pasta.Caminho, "perfil");
        using var trava = new FileStream(perfil + ".editor.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var agente = new DeepSeekChatDev("node.exe", pasta.Caminho, perfil, Ambiente.RaizKit);

        var erro = await Assert.ThrowsAsync<InvalidOperationException>(() => agente.AnalisarFicticioAsync(pasta.Caminho));
        Assert.Contains("perfil DeepSeek já está em uso", erro.Message);
        Assert.False(Directory.Exists(Path.Combine(pasta.Caminho, "execucoes")));
    }

    [Fact]
    public async Task Percorre_15_grupos_com_transporte_simulado_qgis_real_e_entrega_editavel()
    {
        using var pasta = Ambiente.PastaDeTeste(nameof(Percorre_15_grupos_com_transporte_simulado_qgis_real_e_entrega_editavel));
        var ferramentas = DeepSeekChatDev.GarantirFerramentas(Path.Combine(pasta.Caminho, "ferramentas"));
        Assert.True(File.Exists(Path.Combine(ferramentas, "prancha.mjs")));
        Assert.True(File.Exists(Path.Combine(ferramentas, "relatorio.mjs")));
        var node = Environment.GetEnvironmentVariable("PMVNI_DEEPSEEK_NODE") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe");
        int[] secoesAceitas = [];
        int tentativasPrimeiroLote = 0;
        int tentativasTerceiroLote = 0;
        int tentativasAuditoria = 0;
        var agente = new DeepSeekChatDev(node, ferramentas, Path.Combine(pasta.Caminho, "perfil"), Ambiente.RaizKit)
        {
            SolicitarNoWebView = (etapa, _, anexos, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                Assert.Equal("Prancha-ficticia-P01.pdf", anexos[0].Nome);
                Assert.Equal("application/pdf", anexos[0].Tipo);
                Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(anexos[0].Bytes));
                Assert.StartsWith("Matriz-evidencias-", anexos[^1].Nome);
                var matriz = JsonNode.Parse(anexos[^1].Bytes)!["registros"]!.AsArray();
                Assert.Equal(secoesAceitas, matriz.Select(s => s!["secao"]!.GetValue<int>()));
                const string modo = "Pensamento Profundo";
                if (etapa.StartsWith("Auditoria", StringComparison.Ordinal))
                {
                    Assert.Equal(3, anexos.Length);
                    Assert.Equal("Base-json-auditoria.json", anexos[1].Nome);
                    Assert.Equal("application/json", anexos[1].Tipo);
                    var baseAud = JsonNode.Parse(anexos[1].Bytes)!;
                    Assert.NotEmpty(baseAud["indice"]!["catalogoResumo"]!.AsArray());
                    Assert.Equal(8, baseAud["escopo"]!["controlesAuditoria"]!.AsArray().Count);
                    Assert.Equal(28, matriz.Count);
                    var aud = Resposta()["auditoria"]!.AsObject();
                    if (++tentativasAuditoria == 1)
                    {
                        aud["ocupacao"] = 26;
                        return Task.FromResult(new DeepSeekChatDev.RespostaChat(modo, aud));
                    }
                    Assert.Contains("correção", etapa);
                    aud["ocupacao"] = 0.25m;
                    aud["permeabilidade"] = 0.2m;
                    return Task.FromResult(new DeepSeekChatDev.RespostaChat(modo, aud));
                }
                Assert.Equal(4, anexos.Length);
                Assert.StartsWith("Base-json-lote-", anexos[2].Nome);
                Assert.Equal("application/json", anexos[2].Tipo);
                Assert.True(anexos[2].Bytes.Length <= 65_536, $"Base-json do lote excedeu 64 KB: {anexos[2].Bytes.Length} bytes.");
                var textoBaseJson = Encoding.UTF8.GetString(anexos[2].Bytes);
                Assert.DoesNotContain(@"\u00e7", textoBaseJson, StringComparison.OrdinalIgnoreCase);
                var baseJson = JsonNode.Parse(anexos[2].Bytes)!;
                Assert.NotEmpty(baseJson["leis"]!.AsArray());
                Assert.Contains(baseJson["leis"]!.AsArray(), l => l?["trechos"]?.AsArray().Count > 0);
                Assert.NotEmpty(baseJson["indice"]!["catalogoDoLote"]!.AsArray());
                Assert.Equal(1200, baseJson["parametros"]!["declarados"]!["terreno"]!.GetValue<int>());
                var roteiro = Encoding.UTF8.GetString(anexos[1].Bytes);
                var secoes = Regex.Matches(roteiro, @"(?m)^SEÇÃO (\d+)")
                    .Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).Order().ToArray();
                var contexto = JsonNode.Parse(roteiro.Split("\nCONTEXTO DO LOTE\n", 2)[1])!;
                Assert.Equal(3, contexto["grupos"]!.AsArray().Count);
                Assert.NotEmpty(contexto["catalogo"]!.AsArray());
                Assert.Equal(1200, contexto["parametros"]!["declarados"]!["terreno"]!.GetValue<int>());
                Assert.Contains("01020030004001", contexto["qgis"]!.ToString());
                var feedback = Resposta([secoes])["lotes"]![0]!.AsObject();
                if (etapa.StartsWith("Lote 1/5", StringComparison.Ordinal))
                {
                    Assert.Contains(contexto["ocorrencias"]!.AsArray(), o => o?["id"]?.ToString() == "OF-ART");
                    Assert.DoesNotContain("redacao_exigencia", roteiro, StringComparison.OrdinalIgnoreCase);
                    if (++tentativasPrimeiroLote == 1)
                    {
                        feedback["secoes"]![0]!["referencia"] = "Ausência de peça";
                        return Task.FromResult(new DeepSeekChatDev.RespostaChat(modo, feedback));
                    }
                    Assert.Contains("correção", etapa);
                }
                if (etapa.StartsWith("Lote 3/5", StringComparison.Ordinal))
                {
                    if (++tentativasTerceiroLote == 1)
                        throw new DeepSeekChatDev.FormatoRespostaChatException("Resposta de teste sem objeto JSON completo.");
                    Assert.Contains("correção", etapa);
                }
                secoesAceitas = [.. secoesAceitas, .. secoes];
                return Task.FromResult(new DeepSeekChatDev.RespostaChat(modo, feedback));
            },
        };
        var progs = Path.GetDirectoryName(node);
        var anteriores = TravaDeProgramas.Permitidos;
        if (progs is not null && Directory.Exists(progs)) TravaDeProgramas.Permitidos = [progs];
        DeepSeekChatDev.Resultado resultado;
        try { resultado = await agente.AnalisarFicticioAsync(pasta.Caminho); }
        finally { TravaDeProgramas.Permitidos = anteriores; }
        Assert.Contains("DESPACHO 01 - ", resultado.Arquivo, StringComparison.Ordinal);
        var pacote = Pacote.Ler(resultado.Arquivo, completarMapa: false);
        Assert.False(pacote.SomenteLeitura);
        Assert.Equal(28, pacote.Conteudo.Projeto.Itens.Count);
        var mapa = pacote.Conteudo.Projeto.Documento["localizacao"]!["imagem"]!.ToString();
        Assert.Contains(mapa, pacote.Conteudo.Assets.Keys);
        var local = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(resultado.Registro, "qgis-local.json")))!;
        Assert.Equal("CONSULTADA", local["situacao"]!.ToString());
        Assert.Equal("01020030004001", local["candidatos"]![0]!["inscricao"]!.ToString());
        var conferencia = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(resultado.Registro, "conferencia.json")))!;
        Assert.Equal(15, conferencia["grupos"]!.AsArray().Count);
        Assert.StartsWith("cotas · ", conferencia["consolidacao"]![0]!["evidencia"]!.ToString());
        Assert.StartsWith("conclusoes_pendencias · ", conferencia["consolidacao"]![7]!["evidencia"]!.ToString());
        const string conclusaoRevisada = "Conclusão revista no ensaio do Editor.";
        pacote.Conteudo.Projeto.Documento["conclusao"] = conclusaoRevisada;
        var copiaEditada = Path.Combine(Path.GetDirectoryName(resultado.Arquivo)!, "Ensaio editado.rpmvni");
        Pacote.Gravar(copiaEditada, pacote.Conteudo, esperado: null);
        var reaberto = Pacote.Ler(copiaEditada, completarMapa: false);
        Assert.Equal(conclusaoRevisada, reaberto.Conteudo.Projeto.Documento["conclusao"]!.ToString());
        Assert.Contains(mapa, reaberto.Conteudo.Assets.Keys);
    }

    [Fact]
    public async Task Recorte_normativo_filtra_pdm_por_zona_com_lei_de_alteracao_e_respeita_orcamento()
    {
        var catalogo = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(Ambiente.RaizKit, "00 - INDICE DO KIT", "catalogo_legislacao.json")))!.AsObject();
        var territorio = new DeepSeekChatRecorteNormativo.ContextoTerritorial(["ZRC-1"], "Sede", []);

        var recorte = await DeepSeekChatRecorteNormativo.RecortarParaLoteAsync(
            Ambiente.RaizKit,
            [4, 5, 6],
            ["pdm", "codigo-obras", "nbr-6492"],
            catalogo,
            [],
            [],
            territorio);

        Assert.Equal(["ZRC-1"], recorte.ZonasFiltradas);
        var pdm = Assert.Single(recorte.Leis, l => l.Id == "pdm");
        Assert.Contains("ZRC-1", pdm.MotivoSelecao);
        Assert.NotEmpty(pdm.Trechos);
        var pag72 = Assert.Single(pdm.Trechos, t => t.Pagina == 72);
        Assert.Contains("ZRC-1", pag72.Texto);
        Assert.Contains("17,00M", pag72.Texto);
        // A pág. 73 contém as notas *1..*5 do Anexo VI e precisa vir pareada com a pág. 72.
        var pag73 = Assert.Single(pdm.Trechos, t => t.Pagina == 73);
        Assert.Contains("*1", pag73.Texto);

        // Lei 1.743/2025 altera a ZRC-1 no kit e deve ser incluída automaticamente com o PDM.
        var l1743 = Assert.Single(recorte.Leis, l => l.Id == "lei-1743-2025");
        Assert.NotEmpty(l1743.Trechos);
        Assert.Contains(l1743.Trechos, t => Regex.IsMatch(t.Texto, @"\bZRC\s*-?\s*1\b", RegexOptions.IgnoreCase));

        var codigoObras = Assert.Single(recorte.Leis, l => l.Id == "codigo-obras");
        Assert.NotEmpty(codigoObras.Trechos);
        Assert.True(recorte.TotalCaracteres <= DeepSeekChatRecorteNormativo.OrcamentoPadraoLeis + 4_000,
            $"Recorte excedeu o orçamento previsto: {recorte.TotalCaracteres} caracteres.");
    }

    [Fact]
    public async Task Recorte_normativo_extrai_codigo_de_obras_e_normas_por_lote_sem_estourar_teto()
    {
        var catalogo = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(Ambiente.RaizKit, "00 - INDICE DO KIT", "catalogo_legislacao.json")))!.AsObject();
        var territorio = new DeepSeekChatRecorteNormativo.ContextoTerritorial(["ZRN-2"], null, []);

        var lote3 = await DeepSeekChatRecorteNormativo.RecortarParaLoteAsync(
            Ambiente.RaizKit, [7, 8, 9], ["pdm", "codigo-obras", "nbr-9050", "nt-10-1", "codigo-civil"],
            catalogo, [], [], territorio);
        var co = Assert.Single(lote3.Leis, l => l.Id == "codigo-obras");
        Assert.NotEmpty(co.Trechos);
        Assert.Contains(co.Trechos, t => t.Texto.Contains("ilumina", StringComparison.OrdinalIgnoreCase)
            || t.Texto.Contains("ventila", StringComparison.OrdinalIgnoreCase)
            || t.Texto.Contains("escada", StringComparison.OrdinalIgnoreCase)
            || t.Texto.Contains("afastamento", StringComparison.OrdinalIgnoreCase));

        var pdm = Assert.Single(lote3.Leis, l => l.Id == "pdm");
        var pag73 = Assert.Single(pdm.Trechos, t => t.Pagina == 73);
        Assert.Matches(@"\bZRN\s*-?\s*2\b", pag73.Texto);
        Assert.Contains("*1", pag73.Texto);
        // ZRN-2 tem a linha partida entre o rodapé da pág. 72 e o topo da pág. 73: ambas devem vir juntas.
        var pag72 = Assert.Single(pdm.Trechos, t => t.Pagina == 72);
        Assert.Contains("15,00M", pag72.Texto);
        Assert.True(lote3.TotalCaracteres <= DeepSeekChatRecorteNormativo.OrcamentoPadraoLeis + 4_000);
    }

    [Theory]
    [InlineData("ZCC-1")]
    [InlineData("ZCC-2")]
    [InlineData("ZCN-1")]
    [InlineData("ZCN-2")]
    [InlineData("ZRC-1")]
    [InlineData("ZRC-2")]
    [InlineData("ZRN-1")]
    [InlineData("ZRN-2")]
    [InlineData("ZRE")]
    [InlineData("ZDI")]
    [InlineData("ZIE")]
    [InlineData("ZEIS")]
    [InlineData("ZRUR")]
    public async Task Recorte_normativo_cobre_todas_as_zonas_urbanas_do_pdm_no_anexo_vi(string zona)
    {
        var catalogo = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(Ambiente.RaizKit, "00 - INDICE DO KIT", "catalogo_legislacao.json")))!.AsObject();
        var territorio = new DeepSeekChatRecorteNormativo.ContextoTerritorial([zona], null, []);
        // Lote 1 tem 11 normas (pior caso de disputa de orçamento de caracteres).
        string[] normasLote1 = ["pdm", "codigo-obras", "codigo-civil", "codigo-florestal", "lei-1271-2017", "lei-1276-2017", "lei-1301-2018", "nbr-16537", "nbr-9050", "nt-01-1", "parcelamento-solo"];

        var recorte = await DeepSeekChatRecorteNormativo.RecortarParaLoteAsync(
            Ambiente.RaizKit, [1, 2, 3], normasLote1, catalogo, [], [], territorio);

        var pdm = Assert.Single(recorte.Leis, l => l.Id == "pdm");
        var regexZona = DeepSeekChatRecorteNormativo.CriarRegexZona(zona)!;
        Assert.Contains(pdm.Trechos, t => t.Pagina is 72 or 73 && regexZona.IsMatch(t.Texto));
        Assert.Contains(pdm.Trechos, t => t.Pagina == 73 && t.Texto.Contains("*1", StringComparison.Ordinal));
        Assert.True(recorte.TotalCaracteres <= DeepSeekChatRecorteNormativo.OrcamentoPadraoLeis + 4_000,
            $"Zona {zona} excedeu o orçamento: {recorte.TotalCaracteres} caracteres.");
    }

    [Fact]
    public async Task Analisa_processo_real_com_pecas_qgis_vereditos_normativos_e_grava_na_pasta_do_processo()
    {
        using var pasta = Ambiente.PastaDeTeste("DeepSeekProcessoReal");
        var ferramentas = DeepSeekChatDev.GarantirFerramentas(Path.Combine(pasta.Caminho, "ferramentas"));
        Assert.True(File.Exists(Path.Combine(ferramentas, "relatorio-real.mjs")));
        var node = Environment.GetEnvironmentVariable("PMVNI_DEEPSEEK_NODE") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe");

        // Monta uma pasta de processo real com prancha PDF (criada via prancha.mjs) e memorial TXT.
        var pastaProcesso = Directory.CreateDirectory(Path.Combine(pasta.Caminho, "2026", "0123 - 2026 - MARIA SILVA")).FullName;
        var pastaProjeto = Directory.CreateDirectory(Path.Combine(pastaProcesso, "PROJETO")).FullName;
        var pdfReal = Path.Combine(pastaProjeto, "Projeto-Arquitetonico-P01.pdf");
        var progs = Path.GetDirectoryName(node);
        var anteriores = TravaDeProgramas.Permitidos;
        if (progs is not null && Directory.Exists(progs)) TravaDeProgramas.Permitidos = [progs];
        try
        {
            using (var p = ExecucaoProcesso.Iniciar(node, [Path.Combine(ferramentas, "prancha.mjs"), pdfReal], ferramentas, null, _ => { }, _ => { }, _ => { }, TarefaDoEditor.Padrao))
            {
                Assert.Equal(0, await p.Fim);
            }
            await File.WriteAllTextAsync(Path.Combine(pastaProcesso, "Memorial-Descritivo.txt"),
                "Memorial descritivo do processo 0123/2026. Requerente: Maria Silva. Inscrição 01020030004001. Residência unifamiliar, terreno 1.200 m², projeção 300 m², computável 450 m², permeável 240 m².");

            var processo = new Processo(pastaProcesso, "0123 - 2026 - MARIA SILVA", 123, 2026, "MARIA SILVA");
            var baseQgis = Pmvni.Imoveis.Testes.BaseFicticia.Criar();

            var agente = new DeepSeekChatDev(node, ferramentas, Path.Combine(pasta.Caminho, "perfil"), Ambiente.RaizKit)
            {
                SolicitarNoWebView = (etapa, pedido, anexos, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    const string modo = "Pensamento Profundo";
                    if (etapa.StartsWith("Auditoria", StringComparison.Ordinal))
                    {
                        Assert.Equal(3, anexos.Length);
                        Assert.Equal("Dossie-processo-auditoria.txt", anexos[0].Nome);
                        Assert.Equal("Base-json-auditoria.json", anexos[1].Nome);
                        Assert.Equal("Matriz-evidencias-auditoria.txt", anexos[2].Nome);
                        var controles = new[] { "cotas", "areas_indices", "esquadrias_ambientes", "qgis_identidade", "topografia_condicionantes", "operacao_fisica", "compatibilizacao", "conclusoes_pendencias" };
                        var aud = new JsonObject
                        {
                            ["capa"] = new JsonObject
                            {
                                ["autoria"] = "Eng. Teste · CREA-ES 00000/D",
                                ["caracterizacao"] = "Obra nova · Residência unifamiliar · 2 pavimentos",
                                ["pontos_confirmar"] = "Conferir abertura útil das esquadrias e destino pluvial.",
                                ["resumoParametros"] = "TO 25%, CA 0,375 e TP 20% conferidos no projeto.",
                            },
                            ["indices"] = new JsonObject
                            {
                                ["zona"] = "ZRC-1",
                                ["declaracoes"] = new JsonArray(new JsonObject { ["rotulo"] = "Terreno", ["valor"] = "1.200 m²", ["fonte"] = "Projeto-Arquitetonico-P01.pdf, p. 1" }),
                                ["linhas"] = new JsonArray(
                                    new JsonObject { ["icone"] = "plot", ["nome"] = "Área do terreno", ["calculo"] = "30 × 40 = 1.200 m²", ["projeto"] = "1.200 m²", ["limite"] = "≥ 300 m²", ["situacao"] = "CONTA_CONFERE", ["texto"] = "Atende ao lote mínimo." },
                                    new JsonObject { ["icone"] = "to", ["nome"] = "Taxa de ocupação", ["calculo"] = "300 ÷ 1.200 = 25%", ["projeto"] = "25%", ["limite"] = "≤ 75%", ["situacao"] = "CONTA_CONFERE", ["texto"] = "Atende ao PDM." },
                                    new JsonObject { ["icone"] = "ca", ["nome"] = "Coeficiente de aproveitamento", ["calculo"] = "450 ÷ 1.200 = 0,375", ["projeto"] = "0,375", ["limite"] = "≤ 3,50", ["situacao"] = "CONTA_CONFERE", ["texto"] = "Atende ao PDM." },
                                    new JsonObject { ["icone"] = "tp", ["nome"] = "Taxa de permeabilidade", ["calculo"] = "240 ÷ 1.200 = 20%", ["projeto"] = "20%", ["limite"] = "≥ 10%", ["situacao"] = "CONTA_CONFERE", ["texto"] = "Atende ao PDM." },
                                    new JsonObject { ["icone"] = "pav", ["nome"] = "Pavimentos e altura", ["calculo"] = "2 pav., corte 6,20 m", ["projeto"] = "2 pavimentos", ["limite"] = "5 pav. / 17,00 m", ["situacao"] = "PENDENTE", ["texto"] = "Falta altura ao terreno." },
                                    new JsonObject { ["icone"] = "afa", ["nome"] = "Afastamentos", ["calculo"] = "Frente 5 m, fundos 15 m", ["projeto"] = "5 / 15 / 6 / 9 m", ["limite"] = "≥ 3,00 m frente", ["situacao"] = "CONTA_CONFERE", ["texto"] = "Atende aos afastamentos mínimos." }
                                ),
                            },
                            ["iluminacao"] = new JsonObject
                            {
                                ["fonte"] = "Projeto-Arquitetonico-P01.pdf, p. 1",
                                ["ambientes"] = new JsonArray(),
                                ["sem_calculo"] = new JsonObject { ["motivo"] = "Abertura útil de J1 sem medida.", ["evidencia"] = "Projeto-Arquitetonico-P01.pdf, p. 1" },
                            },
                            ["historico_reanalise"] = new JsonObject
                            {
                                ["arquivo"] = "Análise inicial",
                                ["pendencias"] = new JsonArray(),
                                ["sem_pendencias"] = "Sem despacho anterior na pasta.",
                            },
                            ["conclusao"] = "Processo 0123/2026 com índices em conformidade e pendências documentais e de esquadrias.",
                            ["controles"] = new JsonArray(controles.Select(id => new JsonObject
                                { ["id"] = id, ["estado"] = "ANALISADO", ["evidencia"] = $"Controle {id} verificado no processo 0123/2026." }).ToArray()),
                        };
                        return Task.FromResult(new DeepSeekChatDev.RespostaChat(modo, aud));
                    }

                    Assert.Equal(4, anexos.Length);
                    Assert.StartsWith("Dossie-processo-lote-", anexos[0].Nome);
                    var dossie = Encoding.UTF8.GetString(anexos[0].Bytes);
                    Assert.Contains("0123/2026", dossie);
                    Assert.Contains("Projeto-Arquitetonico-P01.pdf", dossie);
                    Assert.Contains("01020030004001", dossie);
                    Assert.True(anexos[2].Bytes.Length <= 65_536);

                    var roteiro = Encoding.UTF8.GetString(anexos[1].Bytes);
                    var secoes = Regex.Matches(roteiro, @"(?m)^SEÇÃO (\d+)")
                        .Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).Order().ToArray();
                    var itens = new JsonArray(secoes.Select(n => new JsonObject
                    {
                        ["secao"] = n,
                        ["titulo"] = $"Verificação técnica da seção {n}",
                        ["estado"] = "ANALISADO",
                        ["situacao"] = n == 9 ? "ATENDE" : (n == 13 ? "NAO_ATENDE" : "NAO_COMPROVADO"),
                        ["referencia"] = n == 1
                            ? "Dossie-processo-lote-1.txt; DESPACHO 03 - 2026-11-30/DESPACHO_CORRECAO_0123_2026_MARIA_SILVA.PDF, p. 1; DESPACHO 01 - 2026-08-20/0123 - 2026 - MARIA SILVA.pdf, p. 1; Projeto-Arquitetonico-P01.pdf, p. 1"
                            : "Projeto-Arquitetonico-P01.pdf, p. 1",
                        ["verificacao"] = $"Análise detalhada da seção {n} confrontada com o PDM e o Código de Obras para o processo 0123/2026.",
                        ["providencia"] = n == 9 ? "Sem providência pendente." : "Apresentar comprovação complementar conforme norma.",
                        ["base_legal"] = n == 9 ? "PDM Lei nº 1.382/2020, Anexo VI." : "Código de Obras LC nº 70/1990.",
                    }).ToArray());
                    return Task.FromResult(new DeepSeekChatDev.RespostaChat(modo, new JsonObject { ["secoes"] = itens }));
                },
            };

            var entrada = new DeepSeekChatDev.EntradaProcessoReal(processo, [], "Conferir iluminação e afastamentos.", baseQgis);
            var resultado = await agente.AnalisarProcessoAsync(pasta.Caminho, entrada);

            // O .rpmvni final deve ser salvo diretamente dentro da pasta do processo real!
            Assert.StartsWith(pastaProcesso, resultado.Arquivo, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(resultado.Arquivo));

            var pacote = Pacote.Ler(resultado.Arquivo, completarMapa: false);
            Assert.False(pacote.SomenteLeitura);
            Assert.Equal(28, pacote.Conteudo.Projeto.Itens.Count);
            Assert.Contains(pacote.Conteudo.Projeto.Itens, i => i.Situacao.Original?.ToString() == "ATENDE"
                && (i.Campos["base_legal"].Original?.ToString() ?? "").Contains("1.382/2020"));
            Assert.Contains(pacote.Conteudo.Projeto.Itens, i => i.Situacao.Original?.ToString() == "NAO_ATENDE");
            var mapa = pacote.Conteudo.Projeto.Documento["localizacao"]!["imagem"]!.ToString();
            Assert.Contains(mapa, pacote.Conteudo.Assets.Keys);
        }
        finally { TravaDeProgramas.Permitidos = anteriores; }
    }

    [Theory]
    [InlineData("ausente")]
    [InlineData("duplicada")]
    [InlineData("outro-lote")]
    [InlineData("sem-fonte")]
    [InlineData("indice-incorreto")]
    [InlineData("indice-decimal-incorreto")]
    [InlineData("controle-ausente")]
    [InlineData("sem-pensamento-profundo")]
    [InlineData("secao-textual")]
    [InlineData("minimo-sem-fonte")]
    [InlineData("dimensao-de-vaga-sem-fonte")]
    public void Recusa_respostas_incompletas_ou_incoerentes(string erro)
    {
        var resposta = Resposta();
        var lote = resposta["lotes"]![0]!["secoes"]!.AsArray();
        switch (erro)
        {
            case "ausente": lote.RemoveAt(0); break;
            case "duplicada": lote[0]!["secao"] = 2; break;
            case "outro-lote": lote[0]!["secao"] = 7; resposta["lotes"]![1]!["secoes"]![0]!["secao"] = 1; break;
            case "sem-fonte": lote[0]!["referencia"] = "Ausência de peça"; break;
            case "indice-incorreto": resposta["auditoria"]!["ocupacao"] = 26; break;
            case "indice-decimal-incorreto": resposta["auditoria"]!["ocupacao"] = 0.26m; break;
            case "controle-ausente": resposta["auditoria"]!["controles"]!.AsArray().RemoveAt(0); break;
            case "sem-pensamento-profundo": resposta["modo"] = "Normal"; break;
            case "secao-textual": lote[0]!["secao"] = "1"; break;
            case "minimo-sem-fonte": resposta["lotes"]![2]!["secoes"]![0]!["evidencia"] = "J1 1,50 × 1,20 m. Mínimo de 3,60 m²."; break;
            case "dimensao-de-vaga-sem-fonte": resposta["lotes"]![2]!["secoes"]![5]!["evidencia"] = "Vaga sem comprovar 2,40 × 4,50 m."; break;
        }
        Assert.Throws<InvalidDataException>(() => DeepSeekChatDev.Validar(resposta, Plano));
    }

    static JsonObject Resposta(int[][]? plano = null)
    {
        var lotes = (plano ?? Plano).Select(secoes => new JsonObject { ["secoes"] = new JsonArray(secoes.Select(secao => new JsonObject
            { ["secao"] = secao, ["estado"] = "ANALISADO", ["referencia"] = "P01 p. 1", ["evidencia"] = "Evidência fictícia da página." }).ToArray()) }).ToArray();
        var controles = new[] { "cotas", "areas_indices", "esquadrias_ambientes", "qgis_identidade", "topografia_condicionantes", "operacao_fisica", "compatibilizacao", "conclusoes_pendencias" };
        return new() { ["modo"] = "Pensamento Profundo", ["lotes"] = new JsonArray(lotes), ["auditoria"] = new JsonObject
        {
            ["ocupacao"] = 25, ["aproveitamento"] = 0.375m, ["permeabilidade"] = 20,
            ["controles"] = new JsonArray(controles.Reverse().Select(id => new JsonObject
                { ["id"] = id, ["estado"] = "ANALISADO", ["evidencia"] = "Controle fictício." }).ToArray()),
        } };
    }
}
#endif
