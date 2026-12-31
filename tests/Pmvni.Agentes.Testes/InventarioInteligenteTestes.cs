using System.Buffers.Binary;
using System.Text.Json.Nodes;
using Pmvni.Revisao;
using Xunit;
using static Pmvni.Agentes.OrquestradorAnalise;

namespace Pmvni.Agentes.Testes;

public sealed class InventarioInteligenteTestes : IDisposable
{
    readonly PastaTeste raiz = Ambiente.PastaDeTeste("vistas-ia");
    readonly string pasta;
    readonly JsonArray pecas = [];
    readonly List<string> textos = [];
    readonly List<string[]> consultas = [];
    readonly List<string> pedidos = [];
    readonly List<(int Pagina,int Dpi)> preparadas = [];
    readonly CacheDeVistas cache;
    readonly Dictionary<string,string> vinculo = new();
    Func<string,JsonObject> leitura = _ => Documento();
    readonly JsonArray ocorrencias = new(new JsonObject { ["id"] = "OF-ROTA-ACESSIVEL" }, new JsonObject { ["id"] = "OF-ART" });
    string? sessaoForcada;
    int largura = 460, altura = 650, falharPagina;
    bool falharAmpliacao, falharLeitura;
    string Inventario => Path.Combine(pasta,"inventario-vistas-ia.json");

    public InventarioInteligenteTestes()
    {
        pasta = Directory.CreateDirectory(Path.Combine(raiz,"execucao")).FullName;
        cache = new CacheDeVistas(pasta, Preparar);
    }
    public void Dispose() => raiz.Dispose();

    static string Folha(int n, string texto = "") => $"--- página {n} ---\r\n{texto}\r\n";
    static JsonObject Documento() => new()
    {
        ["legibilidade"] = "legivel", ["papel"] = "Prova de titularidade", ["versao"] = "nao_se_aplica",
        ["prancha"] = "", ["leitura_documental"] = "A averbação registra a construção de 75 m².",
        ["evidencia"] = "Ato de averbação no terço inferior",
        ["tipo"] = "documento", ["identificacao"] = "Certidão", ["limitacao"] = "", ["vistas"] = new JsonArray()
    };
    static JsonObject Prancha(string tipo = "prancha") => new()
    {
        ["legibilidade"] = "legivel", ["papel"] = "Desenho de arquitetura",
        ["versao"] = tipo == "anterior" ? "anterior" : "proposta", ["prancha"] = "ARQ-02, rev. B",
        ["leitura_documental"] = "Planta do térreo e detalhe do sanitário.",
        ["evidencia"] = "Título da folha no carimbo e chamada de detalhe",
        ["tipo"] = tipo, ["identificacao"] = "Planta do térreo", ["limitacao"] = "",
        ["vistas"] = new JsonArray(new JsonObject
        {
            ["id"] = "v1", ["ids"] = new JsonArray("OF-ROTA-ACESSIVEL"),
            ["evidencia"] = "Identificação do sanitário ao lado do corredor",
            ["nome"] = "Banheiro do térreo", ["tipo"] = "detalhe", ["x"] = 120, ["y"] = 0,
            ["largura"] = 880, ["altura"] = 1000, ["grupos"] = new JsonArray(14, 5, 7, 10)
        })
    };

    string Incluir(string categoria, string corpo)
    {
        string caminho = Path.Combine(raiz,$"arquivo-{pecas.Count+1}.pdf");
        File.WriteAllText(caminho, $"%PDF simulado {pecas.Count}\n{corpo}");
        pecas.Add(new JsonObject
        {
            ["caminho"] = caminho, ["categoria"] = categoria, ["sha256"] = EstadoDisco.Ler(caminho).Sha256
        });
        textos.Add(corpo);
        File.WriteAllText(Path.Combine(pasta,"entrada-editor.json"),new JsonObject { ["pecas"] = pecas.DeepClone() }.ToJsonString());
        return caminho;
    }

    Task<JsonObject> Preparar(string script, string[] args)
    {
        Assert.Equal("preparar-peca.mjs",script);
        Assert.Equal("pagina",args[1]);
        Assert.True(args.Length is 4 or 8);
        int n = pecas.Select((item,indice) => (item,indice))
            .Single(p => p.item!["sha256"]!.ToString().Equals(args[0], StringComparison.OrdinalIgnoreCase)).indice + 1;
        int pagina = int.Parse(args[2]), dpi = int.Parse(args[3]);
        preparadas.Add((pagina,dpi));
        if (pagina == falharPagina || dpi == 110 && falharAmpliacao) throw new IOException("Teste de falha do renderizador.");
        string dir = Directory.CreateDirectory(Path.Combine(raiz,"cache-pecas",preparadas.Count.ToString("x64"))).FullName;
        string png = Path.Combine(dir,"pagina.png");
        var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aVnUAAAAASUVORK5CYII=");
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16,4),args.Length == 8 ? int.Parse(args[6]) : largura*dpi/55);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20,4),args.Length == 8 ? int.Parse(args[7]) : altura*dpi/55);
        File.WriteAllBytes(png,bytes);
        File.WriteAllText(Path.Combine(dir,"sha256"), EstadoDisco.Ler(png).Sha256);
        vinculo[png] = $"p{n}_f{pagina}";
        return Task.FromResult(new JsonObject { ["arquivo"] = png });
    }

    Task<JsonObject> Perguntar(string pedido, JsonObject formato, IReadOnlyList<string> imagens)
    {
        var nomes = imagens.Select(a => vinculo[a]).ToArray();
        consultas.Add(nomes);
        pedidos.Add(pedido);
        Assert.InRange(nomes.Length,1,6);
        Assert.Equal(nomes,formato["required"]!.AsArray().Select(x => x!.ToString()));
        Assert.False(formato["additionalProperties"]!.GetValue<bool>());
        Assert.DoesNotContain(raiz.Caminho,pedido);
        Assert.Null(formato["properties"]!["id_sessao"]);
        var resposta = new JsonObject { ["id_sessao"] = sessaoForcada ?? Sessao(consultas.Count) };
        foreach (string chave in nomes)
        {
            Assert.Contains($"= {chave} ", pedido);
            var campos = formato["properties"]![chave]!["properties"]!;
            Assert.Null(campos["id_sessao"]);
            Assert.NotNull(campos["legibilidade"]!["enum"]);
            Assert.NotNull(campos["leitura_documental"]);
            var vista = campos["vistas"]!["items"]!["properties"]!;
            Assert.NotNull(vista["grupos"]);
            Assert.NotNull(vista["evidencia"]);
            Assert.Equal(ocorrencias.Select(o => o!["id"]!.ToString()),
                vista["ids"]!["items"]!["enum"]!.AsArray().Select(v => v!.ToString()));
            resposta[chave] = leitura(chave);
        }
        return Task.FromResult(resposta);
    }

    static string Sessao(int n) => $"13f24deb-f59f-4776-bdce-{n:000000000000}";

    Task<JsonObject> Executar(string modelo = "modelo-A", string id = "execucao-1", CancellationToken ct = default, bool retomar = false) =>
        InventariarVistasAsync(pasta,id,modelo,cache, (n,sha) =>
        {
            Assert.Equal(pecas[n-1]!["sha256"]!.ToString().ToLowerInvariant(),sha);
            if (falharLeitura) throw new IOException("Extração de texto indisponível.");
            return Task.FromResult(textos[n-1]);
        }, Perguntar,ct,ocorrencias,retomar);

    [Fact]
    public async Task RetomadaDaAnalise_LePdfERegistraLimiteDeCadaOutroFormato()
    {
        Incluir("projetos", Folha(1));
        foreach (var nome in new[] { "figura.png", "memorial.docx" })
        {
            var caminho = Path.Combine(raiz, nome);
            File.WriteAllText(caminho, "teste");
            pecas.Add(new JsonObject { ["caminho"] = caminho, ["categoria"] = "outros_documentos", ["sha256"] = EstadoDisco.Ler(caminho).Sha256 });
        }
        File.WriteAllText(Path.Combine(pasta, "entrada-editor.json"), new JsonObject { ["pecas"] = pecas.DeepClone() }.ToJsonString());
        var resultado = await Executar();
        Assert.Equal("parcial", resultado["estado"]!.ToString());
        Assert.Equal("ia", resultado["paginas"]![0]!["leitura"]!.ToString());
        Assert.Contains("figura.png", resultado["paginas"]![1]!["limitacao"]!.ToString());
        Assert.Contains("memorial.docx", resultado["paginas"]![2]!["limitacao"]!.ToString());
        Assert.Equal(["p1_f1"], consultas.SelectMany(i => i).Distinct());
    }

    [Fact]
    public async Task a_ia_examina_todas_as_paginas_inclusive_escaneadas_e_vincula_a_historica_sem_regra_de_categoria()
    {
        Incluir("outros_documentos",Folha(1,"PLANTA 1:100")+Folha(2)+Folha(3,"Anexo"));
        Incluir("projetos",Folha(1,"Certidão"));
        Incluir("art_rrt",Folha(1));
        string g1 = Path.Combine(pasta,"inventario-pecas.json");
        File.WriteAllText(g1,"G1 intacto");
        leitura = chave => chave switch
        {
            "p1_f2" => Prancha("anterior"), "p2_f1" => Prancha(), _ => Documento()
        };
        var resultado = await Executar();
        Assert.Equal("completo",resultado["estado"]!.ToString());
        Assert.Equal("modelo-A",resultado["modelo"]!.ToString());
        Assert.Equal("execucao-1",resultado["id_execucao"]!.ToString());
        Assert.Empty(resultado["limitacoes"]!.AsArray());
        Assert.Equal(new[] { "p2_f1" }, consultas[0]);
        Assert.Equal(5,consultas.SelectMany(x => x).Distinct().Count());
        Assert.Contains((2,110),preparadas);
        var paginas = resultado["paginas"]!.AsArray();
        Assert.Equal(5,paginas.Count);
        Assert.Equal("documento", paginas[0]!["tipo"]!.ToString());
        var antiga = paginas[1]!;
        Assert.Equal("anterior",antiga["tipo"]!.ToString());
        Assert.Equal(1,antiga["peca"]!.GetValue<int>());
        Assert.Equal(2,antiga["pagina"]!.GetValue<int>());
        Assert.Equal("outros_documentos", antiga["categoria"]!.ToString());
        Assert.Equal(460,antiga["width55"]!.GetValue<int>());
        Assert.Equal(650,antiga["height55"]!.GetValue<int>());
        Assert.Equal(pecas[0]!["sha256"]!.ToString().ToLowerInvariant(),antiga["sha256"]!.ToString());
        Assert.True(JsonNode.DeepEquals(Prancha()["vistas"], antiga["vistas"]));
        Assert.True(JsonNode.DeepEquals(resultado,JsonNode.Parse(File.ReadAllText(Inventario))));
        Assert.Equal("G1 intacto", File.ReadAllText(g1));
    }

    [Fact]
    public async Task documento_e_vista_da_pagina_digitalizada_tem_origem_na_mesma_chamada_sem_repetir_trabalho()
    {
        Incluir("outros_documentos",Folha(1,"ATO-TESTE-45")+Folha(2));
        leitura = chave => chave == "p1_f1" ? Documento() : Prancha("anterior");
        var resultado = await Executar();
        var folhas = resultado["paginas"]!.AsArray();
        Assert.Equal(2,Assert.Single(consultas).Length);
        Assert.Contains("ATO-TESTE-45",Assert.Single(pedidos));
        Assert.DoesNotContain("ATO-TESTE-45",File.ReadAllText(Inventario));
        Assert.All(folhas,f => Assert.Equal(Sessao(1),f!["id_sessao"]!.ToString()));
        Assert.Equal("legivel",folhas[1]!["legibilidade"]!.ToString());
        Assert.Equal("anterior",folhas[1]!["versao"]!.ToString());
        Assert.Equal("ARQ-02, rev. B",folhas[1]!["prancha"]!.ToString());
        Assert.Equal(Documento()["leitura_documental"]!.ToString(),folhas[0]!["leitura_documental"]!.ToString());
        Assert.Equal(Documento()["evidencia"]!.ToString(),folhas[0]!["evidencia"]!.ToString());
        Assert.Equal("v1",folhas[1]!["vistas"]![0]!["id"]!.ToString());
        Assert.False(File.Exists(Path.Combine(pasta,"inventario-pecas.json")));
        var retomada = await Executar(retomar:true);
        Assert.True(JsonNode.DeepEquals(resultado,retomada));
        Assert.Single(consultas);
    }

    [Fact]
    public async Task trecho_limitado_mostra_inicio_e_fim_sem_documento_pessoal_e_sem_texto_de_outra_pagina()
    {
        string texto = $"CABECALHO {DocumentoSintetico.Cpf} contato@exemplo.invalid " + new string('a',2000)
              + " FORA-DOS-TRECHOS " + new string('b',1800) + " 12.345.678/0001-20 RODAPE";
        Incluir("projetos",Folha(1,texto)+Folha(2,"TEXTO-DOIS"));
        await Executar();
        Assert.Contains("CABECALHO",pedidos[0]);
        Assert.Contains("RODAPE",pedidos[0]);
        Assert.Contains("TEXTO-DOIS",pedidos[1]);
        Assert.DoesNotContain("CABECALHO",pedidos[1]);
        foreach (var proibido in new[] { DocumentoSintetico.Cpf, "contato@exemplo.invalid", "12.345.678/0001-20", "FORA-DOS-TRECHOS", "TEXTO-DOIS" })
            Assert.DoesNotContain(proibido,pedidos[0]);
    }

    [Theory]
    [InlineData("legibilidade","")]
    [InlineData("legibilidade","parcial")]
    [InlineData("legibilidade","ilegivel")]
    [InlineData("legibilidade","desconhecida")]
    [InlineData("leitura_documental","")]
    [InlineData("leitura_documental","Documento {cpf-teste}")]
    [InlineData("leitura_documental","CPF11122233344")]
    [InlineData("leitura_documental","Contato (27) 98765-4321")]
    [InlineData("leitura_documental","RG 1.345.678-X")]
    [InlineData("evidencia","")]
    [InlineData("papel"," ")]
    [InlineData("versao","anterior")]
    [InlineData("versao","suposta")]
    public async Task leitura_inconsistente_exige_correcao_so_da_folha_com_o_problema(string campo,string valor)
    {
        valor=DocumentoSintetico.Preencher(valor);
        Incluir("outros_documentos",Folha(1,"A")+Folha(2,"B"));
        leitura = chave =>
        {
            if (chave == "p1_f1") return Documento();
            var r = Prancha();
            if (consultas.Count == 1) r[campo] = valor;
            return r;
        };
        var resultado = await Executar();
        Assert.Equal(2,consultas.Count);
        Assert.Equal("p1_f2",Assert.Single(consultas[1]));
        Assert.Equal("completo",resultado["estado"]!.ToString());
        Assert.Equal(Sessao(1),resultado["paginas"]![0]!["id_sessao"]!.ToString());
        Assert.Equal(Sessao(2),resultado["paginas"]![1]!["id_sessao"]!.ToString());
        Assert.DoesNotContain(DocumentoSintetico.Cpf,File.ReadAllText(Inventario));
        Assert.DoesNotContain(DocumentoSintetico.Cpf,pedidos[1]);
    }

    [Theory]
    [InlineData("id","\"\"")]
    [InlineData("ids","[\"OF-DESCONHECIDA\"]")]
    [InlineData("ids","[\"OF-ART\",\"OF-ART\"]")]
    [InlineData("evidencia","\"\"")]
    [InlineData("evidencia","\"dado@exemplo.invalid\"")]
    public async Task so_aceita_vistas_com_ids_e_prova_verificaveis(string campo, string valor)
    {
        Incluir("outros_documentos",Folha(1));
        leitura = _ =>
        {
            var r = Prancha();
            r["vistas"]![0]![campo] = JsonNode.Parse(valor);
            return r;
        };
        var resultado = await Executar();
        Assert.Equal(2,consultas.Count);
        var pendente = resultado["paginas"]![0]!;
        Assert.Equal("pendente",pendente["leitura"]!.ToString());
        Assert.Null(pendente["legibilidade"]);
        Assert.Null(pendente["id_sessao"]);
        Assert.Empty(pendente["vistas"]!.AsArray());
        Assert.DoesNotContain("dado@exemplo.invalid",File.ReadAllText(Inventario));
    }

    [Theory]
    [InlineData("")]
    [InlineData("nao-e-sessao")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task sem_sessao_valida_do_editor_a_ia_nao_pode_atestar_a_propria_origem(string sessao)
    {
        Incluir("outros_documentos",Folha(1));
        sessaoForcada = sessao;
        await Assert.ThrowsAsync<InvalidDataException>(() => Executar());
        var pagina = JsonNode.Parse(File.ReadAllText(Inventario))!["paginas"]![0]!;
        Assert.Null(pagina["id_sessao"]);
        Assert.Equal("pendente",pagina["leitura"]!.ToString());
        Assert.Single(consultas);
    }

    [Fact]
    public async Task legibilidade_e_limite_da_leitura_vem_da_ia_mesmo_se_houver_camada_textual()
    {
        Incluir("outros_documentos",Folha(1,"Texto aparente de outra camada"));
        leitura = _ =>
        {
            var folha = Documento();
            folha["tipo"] = "duvida";
            folha["legibilidade"] = "ilegivel";
            folha["identificacao"] = "Imagem sem título legível";
            folha["papel"] = "Indeterminado";
            folha["leitura_documental"] = "Não foi possível distinguir o texto reproduzido.";
            folha["evidencia"] = "Desfoque na região central";
            folha["limitacao"] = "O texto extraído não corresponde à imagem.";
            return folha;
        };
        var resultado = await Executar();
        var pagina = Assert.Single(resultado["paginas"]!.AsArray())!;
        Assert.Equal("ilegivel",pagina["legibilidade"]!.ToString());
        Assert.Equal("ia",pagina["leitura"]!.ToString());
        Assert.Equal("parcial",resultado["estado"]!.ToString());
        Assert.Equal(Sessao(1),pagina["id_sessao"]!.ToString());
        await Executar(retomar:true);
        Assert.Single(consultas);
    }

    [Fact]
    public async Task mudanca_do_catalogo_nao_reatesta_vista_omitida_pela_extracao_ou_a_associa_a_outro_id()
    {
        string completo = Folha(1,"Texto 1") + Folha(2,"Texto 2");
        Incluir("outros_documentos",completo);
        leitura = chave => chave == "p1_f1" ? Documento() : Prancha();
        await Executar();
        ocorrencias.RemoveAt(0);
        textos[0] = Folha(1,"Texto 1");
        var alterada = await Executar(retomar:true);
        Assert.Equal("pendente",alterada["paginas"]![1]!["leitura"]!.ToString());
        Assert.Null(alterada["paginas"]![1]!["id_sessao"]);
        Assert.Empty(alterada["paginas"]![1]!["vistas"]!.AsArray());
        Assert.Single(consultas);
        textos[0] = completo;
        leitura = _ =>
        {
            var folha = Prancha();
            folha["vistas"]![0]!["ids"] = new JsonArray();
            return folha;
        };
        var fim = await Executar(retomar:true);
        Assert.Equal("p1_f2", Assert.Single(consultas[1]));
        Assert.Equal("completo",fim["estado"]!.ToString());
        Assert.Equal(Sessao(1),fim["paginas"]![0]!["id_sessao"]!.ToString());
        Assert.Equal(Sessao(2),fim["paginas"]![1]!["id_sessao"]!.ToString());
        Assert.Empty(fim["paginas"]![1]!["vistas"]![0]!["ids"]!.AsArray());
    }

    [Fact]
    public async Task a_vista_da_ia_chega_ao_grupo_escolhido_com_origem_retangulo_e_recorte_em_pixels_conferidos()
    {
        Incluir("outros_documentos",Folha(1,"Ofício")+Folha(2));
        leitura = c => c == "p1_f2" ? Prancha("anterior") : Documento();
        var resultado = await Executar();
        Assert.Empty(VistasDoInventario(resultado,8,4));
        var alvo = Assert.Single(VistasDoInventario(resultado,10,4));
        Assert.Equal(1,alvo.Pagina.Peca);
        Assert.Equal(2,alvo.Pagina.Pagina);
        Assert.Equal("detalhe",alvo.Pagina.Tipo);
        Assert.Equal("Banheiro do térreo",alvo.Nome);
        Assert.Equal(new[] { 120,0,880,1000 }, alvo.Caixa);
        int direita = (int)Math.Ceiling(largura * alvo.Dpi / 55.0);
        int baseDaFolha = (int)Math.Ceiling(altura * alvo.Dpi / 55.0);
        Assert.InRange(alvo.Pixels[0], 1, (int)(direita*0.12));
        Assert.Equal(0,alvo.Pixels[1]);
        Assert.Equal(direita,alvo.Pixels[0] + alvo.Pixels[2]);
        Assert.Equal(baseDaFolha,alvo.Pixels[3]);
        var arquivos = new List<string>();
        var ordem = await AnexarVistasAsync([alvo],arquivos,cache,_ => Assert.Fail("O recorte era válido."),default);
        var png = Assert.Single(arquivos);
        var anexo = Assert.Single(ordem)!;
        Assert.Equal("p1_f2",vinculo[png]);
        Assert.Equal(2,anexo["pagina"]!.GetValue<int>());
        Assert.Equal(EstadoDisco.Ler(png).Sha256,anexo["hash_png"]!.ToString());
        Assert.Equal((alvo.Pixels[2], alvo.Pixels[3]), TamanhoDaVista(png,pasta));
    }

    [Theory]
    [InlineData("x", -1)]
    [InlineData("x", 121)]
    [InlineData("x", int.MaxValue)]
    [InlineData("y", 1)]
    [InlineData("largura", 0)]
    [InlineData("largura", int.MaxValue)]
    [InlineData("altura", int.MinValue)]
    [InlineData("altura", 1001)]
    public async Task retangulos_fora_da_folha_ou_com_estouro_nao_geram_recortes(string campo, int valor)
    {
        Incluir("outros_documentos", Folha(1,"A")+Folha(2,"B"));
        leitura = chave =>
        {
            if (chave == "p1_f1") return Documento();
            var r = Prancha();
            r["vistas"]![0]![campo] = valor;
            return r;
        };
        var resultado = await Executar();
        Assert.Equal(2, consultas.Count);
        Assert.Equal("p1_f2",Assert.Single(consultas[1]));
        Assert.Contains(campo is "x" or "largura" ? "extensão horizontal" : "extensão vertical",pedidos[1]);
        Assert.Equal("parcial",resultado["estado"]!.ToString());
        Assert.Single(resultado["limitacoes"]!.AsArray());
        Assert.Equal("duvida",resultado["paginas"]![1]!["tipo"]!.ToString());
        Assert.Empty(resultado["paginas"]![1]!["vistas"]!.AsArray());
        await Executar();
        Assert.Equal(2,consultas.Count);
    }

    [Theory]
    [InlineData("grupos", "[0]")]
    [InlineData("grupos", "[1,16]")]
    [InlineData("grupos", "[1,1]")]
    [InlineData("grupos", "[]")]
    [InlineData("x", "\"120\"")]
    [InlineData("altura", "22.8")]
    [InlineData("tipo", "\"aviso\"")]
    [InlineData("nome", "null")]
    public async Task uma_unica_correcao_da_ia_resolve_resposta_malformada_sem_completar_por_codigo(string campo,string invalido)
    {
        Incluir("projetos", Folha(1));
        leitura = _ =>
        {
            var r = Prancha();
            if (consultas.Count == 1) r["vistas"]![0]![campo] = JsonNode.Parse(invalido);
            return r;
        };
        var resultado = await Executar();
        Assert.Equal(2, consultas.Count);
        Assert.Equal("completo", resultado["estado"]!.ToString());
        Assert.True(JsonNode.DeepEquals(Prancha()["vistas"], resultado["paginas"]![0]!["vistas"]));
    }

    [Fact]
    public async Task reusa_so_a_mesma_execucao_modelo_e_entrada_verificada()
    {
        var caminho = Incluir("projetos",Folha(1,"A"));
        var resultado = await Executar();
        resultado["paginas"]![0]!["identificacao"] = "Alterada fora do disco";
        var cacheado = await Executar();
        Assert.Single(consultas);
        Assert.Single(preparadas);
        Assert.Equal("Certidão",cacheado["paginas"]![0]!["identificacao"]!.ToString());
        await Executar("modelo-B");
        Assert.Equal(2,consultas.Count);
        await Executar("modelo-B","execucao-2");
        Assert.Equal(3,consultas.Count);
        Incluir("outros_documentos",Folha(1,"B"));
        await Executar("modelo-B","execucao-2");
        Assert.Equal(5,consultas.Count);
        File.AppendAllText(caminho,"alterada");
        await Assert.ThrowsAsync<InvalidDataException>(() => Executar("modelo-B","execucao-2"));
        Assert.Equal(5,consultas.Count);
    }

    [Fact]
    public async Task cancelamento_e_erro_do_servico_nao_disparam_outras_consultas_e_a_retomada_preserva_o_lote_anterior()
    {
        Incluir("projetos",Folha(1,"Uma")+Folha(2,"Duas"));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Executar(ct:cts.Token));
        Assert.Empty(consultas);
        leitura = chave => chave == "p1_f2" ? throw new InvalidDataException("Cota atingida") : Prancha();
        await Assert.ThrowsAsync<InvalidDataException>(() => Executar());
        Assert.Equal(2,consultas.Count);
        var parcial = JsonNode.Parse(File.ReadAllText(Inventario))!;
        Assert.Equal("parcial",parcial["estado"]!.ToString());
        Assert.Equal(2,parcial["solicitacoes"]!.GetValue<int>());
        leitura = _ => Prancha();
        var fim = await Executar();
        Assert.Equal("completo",fim["estado"]!.ToString());
        Assert.Equal(3,consultas.Count);
        Assert.Equal(3,fim["solicitacoes"]!.GetValue<int>());
        Assert.Equal("p1_f2",Assert.Single(consultas[2]));
    }

    [Fact]
    public async Task duvida_explicita_nao_e_ausencia_nem_reconsulta_e_falha_de_imagem_so_repete_a_pagina_faltante()
    {
        Incluir("outros_documentos",Folha(1,"um")+Folha(2,"dois"));
        falharPagina = 1;
        leitura = _ => new JsonObject
        {
            ["legibilidade"] = "parcial", ["papel"] = "Projeto", ["versao"] = "indefinida",
            ["prancha"] = "", ["leitura_documental"] = "Título da prancha parcialmente apagado.",
            ["evidencia"] = "Dobra sobre o carimbo",
            ["tipo"] = "duvida", ["identificacao"] = "Prancha", ["limitacao"] = "Revisão ilegível.", ["vistas"] = new JsonArray()
        };
        var resultado = await Executar();
        Assert.Equal(2,resultado["limitacoes"]!.AsArray().Count);
        Assert.Equal("parcial",resultado["estado"]!.ToString());
        Assert.Equal(0,resultado["paginas"]![0]!["width55"]!.GetValue<int>());
        Assert.Equal("p1_f2",Assert.Single(Assert.Single(consultas)));
        falharPagina = 0;
        leitura = _ => Documento();
        var salvo = await Executar();
        Assert.Equal("p1_f1",Assert.Single(consultas[1]));
        Assert.Equal("parcial",salvo["estado"]!.ToString());
        Assert.Contains("Revisão ilegível", Assert.Single(salvo["limitacoes"]!.AsArray())!.ToString());
        await Executar();
        Assert.Equal(2,consultas.Count);
    }

    [Fact]
    public async Task pagina_omitida_com_duas_respostas_invalidas_nao_recupera_o_orcamento_na_retomada()
    {
        string completo = Folha(1,"A") + Folha(2,"B") + Folha(3,"C");
        Incluir("outros_documentos",completo);
        leitura = chave => chave == "p1_f2" ? new JsonObject() : Documento();
        var inicial = await Executar();
        Assert.Equal(2,inicial["paginas"]![1]!["respostas_invalidas"]!.GetValue<int>());
        textos[0] = Folha(1,"A") + Folha(3,"C");
        var parcial = await Executar();
        Assert.True(JsonNode.DeepEquals(inicial["paginas"],parcial["paginas"]));
        Assert.Equal(2,parcial["limitacoes"]!.AsArray().Count);
        textos[0] = completo;
        var final = await Executar();
        Assert.Equal("parcial",final["estado"]!.ToString());
        Assert.Single(final["limitacoes"]!.AsArray());
        Assert.Equal(2,consultas.Count);
        Assert.True(JsonNode.DeepEquals(inicial["paginas"],final["paginas"]));
    }

    [Theory]
    [InlineData("falha")]
    [InlineData("vazia")]
    [InlineData("descontinua")]
    [InlineData("truncada")]
    public async Task extracao_transitoria_de_tres_paginas_preserva_leituras_e_contadores_ate_a_recuperacao(string modo)
    {
        string completo = Folha(1,"A") + Folha(2,"B") + Folha(3,"C");
        Incluir("outros_documentos",completo);
        falharPagina = 1;
        leitura = chave => chave == "p1_f2" ? (consultas.Count == 1 ? new JsonObject() : Prancha("anterior")) : Documento();
        var inicial = await Executar();
        Assert.Equal("parcial",inicial["estado"]!.ToString());
        Assert.Equal(1,inicial["paginas"]![1]!["respostas_invalidas"]!.GetValue<int>());
        Assert.Equal("anterior",inicial["paginas"]![1]!["tipo"]!.ToString());
        Assert.Equal(2,consultas.Count);

        falharLeitura = modo == "falha";
        textos[0] = modo switch
        {
            "descontinua" => Folha(1,"A") + Folha(3,"C"),
            "truncada" => Folha(1,"A") + Folha(2,"B"),
            _ => ""
        };
        var parcial = await Executar();
        Assert.Equal("parcial",parcial["estado"]!.ToString());
        Assert.Equal(2,parcial["limitacoes"]!.AsArray().Count);
        Assert.Equal(1,Assert.Single(parcial["paginacao_incerta"]!.AsArray())!.GetValue<int>());
        Assert.Equal(3,parcial["paginas"]!.AsArray().Count);
        Assert.True(JsonNode.DeepEquals(inicial["paginas"],parcial["paginas"]));
        Assert.Equal(2,consultas.Count);

        falharLeitura = false;
        falharPagina = 0;
        textos[0] = completo;
        var recuperado = await Executar();
        Assert.Equal("completo",recuperado["estado"]!.ToString());
        Assert.Empty(recuperado["paginacao_incerta"]!.AsArray());
        Assert.Empty(recuperado["limitacoes"]!.AsArray());
        Assert.Equal(3,recuperado["solicitacoes"]!.GetValue<int>());
        Assert.Equal("p1_f1",Assert.Single(consultas[2]));
        Assert.True(JsonNode.DeepEquals(inicial["paginas"]![1],recuperado["paginas"]![1]));
        Assert.True(JsonNode.DeepEquals(inicial["paginas"]![2],recuperado["paginas"]![2]));
    }

    [Fact]
    public async Task documentos_pequenos_em_lotes_limitados_e_sem_repetir_imagens()
    {
        Incluir("outros_documentos",string.Concat(Enumerable.Range(1,13).Select(i => Folha(i,"Texto"))));
        var resultado = await Executar();
        Assert.Equal(new[] { 6, 6, 1 }, consultas.Select(lista => lista.Length));
        Assert.Equal(13,consultas.SelectMany(a => a).Distinct().Count());
        Assert.Equal(13,preparadas.Count);
        Assert.Equal("completo",resultado["estado"]!.ToString());
    }

    [Fact]
    public async Task a_imagem_original_e_enviada_se_apenas_a_ampliacao_facultativa_falhar()
    {
        Incluir("outros_documentos",Folha(1));
        falharAmpliacao = true;
        var resultado = await Executar();
        Assert.Equal(new[] { (1,55), (1,110) },preparadas);
        Assert.Equal("p1_f1",Assert.Single(Assert.Single(consultas)));
        Assert.Equal("completo",resultado["estado"]!.ToString());
    }

    [Fact]
    public async Task alteracao_do_pdf_durante_a_consulta_impede_a_gravacao_de_estado_completo()
    {
        string caminho = Incluir("projetos",Folha(1));
        leitura = _ =>
        {
            File.AppendAllText(caminho,"alterada");
            return Prancha();
        };
        await Assert.ThrowsAsync<InvalidDataException>(() => Executar());
        Assert.Equal("parcial",JsonNode.Parse(File.ReadAllText(Inventario))!["estado"]!.ToString());
        Assert.Single(consultas);
    }

    [Fact]
    public async Task id_incompativel_com_a_pasta_nao_permite_chamada_nem_gravacao()
    {
        Incluir("projetos",Folha(1));
        File.WriteAllText(Path.Combine(pasta,"id-execucao.txt"),"outra");
        await Assert.ThrowsAsync<InvalidDataException>(() => Executar());
        Assert.Empty(consultas);
        Assert.False(File.Exists(Inventario));
    }

    [Fact]
    public async Task interrupcao_entre_duas_respostas_invalidas_nao_autoriza_uma_terceira()
    {
        Incluir("projetos",Folha(1));
        leitura = _ => consultas.Count == 2 ? throw new InvalidDataException("Interrompido") : new JsonObject();
        await Assert.ThrowsAsync<InvalidDataException>(() => Executar());
        Assert.Equal(2,consultas.Count);
        var resultado = await Executar();
        Assert.Equal(3,consultas.Count);
        Assert.Equal("parcial",resultado["estado"]!.ToString());
        await Executar();
        Assert.Equal(3,consultas.Count);
    }

    [Fact]
    public async Task tamanho_de_referencia_e_a_55_dpi_mesmo_quando_a_imagem_precisa_ser_reduzida()
    {
        largura = 3100;
        altura = 2400;
        Incluir("outros_documentos",Folha(1,"A")+Folha(2,"B"));
        var resultado = await Executar();
        Assert.Equal(2,consultas.Count);
        Assert.Equal(4,preparadas.Count);
        Assert.Equal(55,preparadas[0].Dpi);
        Assert.InRange(preparadas[1].Dpi,1,50);
        Assert.Equal(largura,resultado["paginas"]![0]!["width55"]!.GetValue<int>());
        Assert.Equal(altura,resultado["paginas"]![0]!["height55"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("Nome do arquivo")]
    [InlineData("--- página 1 ---\n\n--- página 3 ---\n\n--- página 3 ---\n")]
    [InlineData("--- página 999999999999999999999999 ---\n")]
    public async Task paginacao_danificada_fica_visivel_sem_multiplicar_chamadas(string bruto)
    {
        Incluir("art_rrt",bruto);
        var resultado = await Executar();
        Assert.Equal("parcial",resultado["estado"]!.ToString());
        Assert.Single(resultado["limitacoes"]!.AsArray());
        Assert.Single(consultas);
        Assert.InRange(resultado["paginas"]!.AsArray().Count,1,2);
    }

    [Fact]
    public async Task limite_de_chamadas_por_execucao_e_lacuna_visivel_nao_se_perdem_na_retomada()
    {
        Incluir("projetos",string.Concat(Enumerable.Range(1,25).Select(i => Folha(i,"folha"))));
        var resultado = await Executar();
        Assert.Equal(24,consultas.Count);
        Assert.Equal(25,resultado["paginas"]!.AsArray().Count);
        Assert.Equal("parcial",resultado["estado"]!.ToString());
        Assert.Contains("Limite de solicitações", Assert.Single(resultado["limitacoes"]!.AsArray())!.ToString());
        Assert.True(resultado["retomada_necessaria"]!.GetValue<bool>());
        Assert.Equal(1,resultado["pendentes_limite"]!.GetValue<int>());
        Assert.Equal(24,resultado["solicitacoes_etapa"]!.GetValue<int>());
        Assert.Null(resultado["paginas"]![24]!["legibilidade"]);
        await Executar();
        Assert.Equal(24,consultas.Count);
        var fim = await Executar(retomar:true);
        Assert.Equal(25,consultas.Count);
        Assert.Equal(25,fim["solicitacoes"]!.GetValue<int>());
        Assert.Equal(1,fim["solicitacoes_etapa"]!.GetValue<int>());
        Assert.False(fim["retomada_necessaria"]!.GetValue<bool>());
        Assert.Equal(0,fim["pendentes_limite"]!.GetValue<int>());
        Assert.Equal("completo",fim["estado"]!.ToString());
        Assert.Equal("p1_f25",Assert.Single(consultas[24]));
        Assert.Equal(Sessao(25),fim["paginas"]![24]!["id_sessao"]!.ToString());
        Assert.True(JsonNode.DeepEquals(resultado["paginas"]![23],fim["paginas"]![23]));
        await Executar(retomar:true);
        Assert.Equal(25,consultas.Count);
    }

    [Fact]
    public async Task artefato_alterado_ou_arquivo_de_usuario_preservado_sem_o_usar_como_cache()
    {
        Incluir("outros_documentos",Folha(1,"A"));
        var salvo = await Executar();
        salvo["paginas"]![0]!["tipo"] = "anterior";
        foreach (var conteudo in new[] { salvo.ToJsonString(), "arquivo particular", "{}" })
        {
            File.WriteAllText(Inventario,conteudo);
            await Assert.ThrowsAsync<InvalidDataException>(() => Executar());
            Assert.Single(consultas);
            Assert.Equal(conteudo,File.ReadAllText(Inventario));
        }
    }
}
