using System.Text.Json.Nodes;
using NetTopologySuite.Geometries;
using Pmvni.App;
using Pmvni.Composicao;
using Pmvni.Imoveis;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Tarefa 8 (docs/esbocos-janela/10-mapa.png): a lógica sem tela da janela do mapa. As versões (a 1 é o mapa do relatório; cada
/// "Atualizar do QGIS" ou ajuste da IA cria outra, sem aplicar; o ✓ aplica num Lote), as escolhas guardadas com o mapa, o lote na base e a
/// IA, que só traduz o pedido em escolhas: resposta inválida ou vazia não muda nada (Review Focus 5).</summary>
public class MapaDaJanelaTestes
{
    private static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();

    private static SessaoRevisao Sessao()
    {
        var c = Importador.Importar(File.ReadAllBytes(Ambiente.Corpus("longo.json")), Ambiente.Corpus("longo.json"), Modelo, Ambiente.Contexto());
        return new SessaoRevisao(c.Projeto, c.Historico, Ambiente.Contexto());
    }

    const string Imagem = "assets/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.png";

    static MapaGerado Gerado(QuadroEdificacoes? quadro = null) => new()
    {
        Svg = "<svg/>", Modo = "VERIFIED_LOT", Extensao = new Envelope(0, 1, 0, 1), Ruas = [], Ficha = [],
        QuadroEdificacoes = quadro, IdentidadeBase = new string('b',64),
        Legenda = [new ItemLegenda("lote", "Lote do projeto"), new ItemLegenda("zona", "Zonas do PDM")],
        Dados =
        [
            new DadoLocalizacao("Identificação", "Inscrição", "01050280146001"),
            new DadoLocalizacao("Identificação", "Lote / quadra", "18-A / 07"),
            new DadoLocalizacao("Zona e condicionantes", "APP / rio", "Córrego · calha a 41,1 m", "NÃO ATINGE", "g", "Nome pela AGERH."),
        ],
        Camadas = ["Lotes", "Zoneamento_2025_10"],
    };

    [Fact]
    public void versoes_comecam_no_mapa_do_relatorio_e_o_lote_so_existe_com_versao_nova()
    {
        var v = new VersoesDoMapa();
        Assert.True(v.Original.Original);
        Assert.False(v.Pendente);
        Assert.Null(v.Rodape);
        Assert.Null(v.Lote("x"));
        var mapa = new JsonObject { ["imagem"] = Imagem };
        var dois = v.Adicionar("atualizado do QGIS", mapa, [1, 2]);
        Assert.Equal("Versão 2 · atualizado do QGIS", dois.Nome);
        Assert.Same(dois, v.Escolhida);
        Assert.Equal("Versão 2 do mapa ainda não validada", v.Rodape);
        mapa["imagem"] = "outra";   // a versão guarda uma cópia
        Assert.Equal(Imagem, dois.Mapa!["imagem"]!.GetValue<string>());
        Assert.Equal([Imagem], v.Imagens);
        var lote = Assert.IsType<Lote>(v.Lote("atualizado"));
        Assert.IsType<TrocarMapa>(Assert.Single(lote.Comandos));
        v.Escolher(1);
        Assert.False(v.Pendente);
        v.Escolher(2);
        v.Limpar();
        Assert.Single(v.Todas);
        Assert.False(v.Pendente);
    }

    [Fact]
    public void escolhas_padrao_e_ida_e_volta_das_gravadas()
    {
        var padrao = MapaDaJanela.Opcoes(null);
        Assert.Equal(MapaDaJanela.QuadroPadrao, padrao.Quadro);
        Assert.False(padrao.Quadro!.Value.HasFlag(CamposDoQuadro.Proprietario));
        Assert.True(padrao.Cotas);
        Assert.False(padrao.ComDonos);
        var escolhas = padrao with { Quadro = CamposDoQuadro.Inscricao | CamposDoQuadro.Proprietario, Aproximacao = 2, NomesDosVizinhos = true, Cotas = false };
        var gravadas = MapaDaJanela.Gravar(escolhas);
        Assert.Equal(["Inscricao", "Proprietario"], gravadas["quadro"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal(escolhas, MapaDaJanela.Opcoes(gravadas));
        // Uma escolha desconhecida gravada não derruba a janela: fica a padrão.
        Assert.Equal(MapaDaJanela.QuadroPadrao, MapaDaJanela.Opcoes(new JsonObject { ["quadro"] = new JsonArray("Cor") }).Quadro);
    }

    [Fact]
    public void desmarcar_tudo_invalida_a_previa_anterior_e_o_quadro_vazio_persiste()
    {
        var s = Sessao();
        var v = new VersoesDoMapa();
        var padrao = MapaDaJanela.Opcoes(null);
        var parcial = padrao with { Quadro = CamposDoQuadro.Endereco };
        var vazio = padrao with { Quadro = CamposDoQuadro.Nenhum };
        v.DefinirQuadro(CamposDoQuadro.Nenhum, null);
        Assert.NotEmpty(v.TextoPendente);
        Assert.NotNull(v.Rodape);
        v.DefinirQuadro(MapaDaJanela.QuadroPadrao, null);
        Assert.Empty(v.TextoPendente);
        Assert.Null(v.Rodape);
        v.Adicionar("parcial", MapaDaJanela.Valor(s.Projeto, Gerado(), Imagem, parcial), [1]);
        v.DefinirQuadro(CamposDoQuadro.Nenhum, null);
        Assert.Equal(CamposDoQuadro.Nenhum, v.QuadroPendente);
        Assert.Null(v.Lote("prévia antiga"));
        v.DefinirQuadro(CamposDoQuadro.Endereco, null);
        Assert.Null(v.QuadroPendente);
        Assert.NotNull(v.Lote("parcial"));
        v.DefinirQuadro(CamposDoQuadro.Nenhum, null);
        v.Adicionar("sem quadro", MapaDaJanela.Valor(s.Projeto, Gerado(), Imagem, vazio), [2]);
        Assert.Null(v.QuadroPendente);
        s.Aplicar(v.Lote("sem quadro")!);
        var reaberto = ProjetoJson.Ler(ProjetoJson.Escrever(s.Projeto));
        var opcoes = MapaDoRelatorio.Opcoes(reaberto);
        Assert.Empty(opcoes!["quadro"]!.AsArray());
        Assert.Equal(vazio, MapaDaJanela.Opcoes(opcoes));
        Assert.Equal(CamposDoQuadro.Nenhum, MapaDaJanela.ParaGerar(reaberto, vazio).Quadro);
        v.Limpar();
        v.DefinirQuadro(CamposDoQuadro.Nenhum, opcoes);
        Assert.Empty(v.TextoPendente);
        v.DefinirQuadro(MapaDaJanela.QuadroPadrao, opcoes);
        Assert.NotEmpty(v.TextoPendente);
        v.Escolher(1);
        Assert.Empty(v.TextoPendente);
    }

    [Theory]
    [InlineData("s/ nº", "Lote na base municipal")]
    [InlineData(" S/ Nº / 01 — Bairro", "Lote na base municipal")]
    [InlineData("18-A / 07", "Lote 18-A na base municipal")]
    public void titulo_da_janela_distingue_lote_e_quadra(string ficha, string esperado) =>
        Assert.Equal(esperado, MapaDaJanela.Titulo(ficha));

    [Fact]
    public void ajustes_compostos_conservam_o_quadro_marcado_e_aceitam_comandos_em_portugues()
    {
        var atual = MapaDaJanela.Opcoes(null) with { Quadro = CamposDoQuadro.Inscricao | CamposDoQuadro.Endereco };
        var ajuste = MapaDaJanela.ResolverPedido("Aproxime 25%, sem cotas e com os nomes dos confrontantes.", atual);
        Assert.Equal(1.25, ajuste?.Novas?.Aproximacao);
        Assert.False(ajuste!.Novas!.Cotas);
        Assert.True(ajuste.Novas.NomesDosVizinhos);
        Assert.Equal(atual.Quadro, ajuste.Novas.Quadro);
        var novo = MapaDaJanela.ResolverPedido("Zoom de 1,75x; retirar os nomes dos vizinhos e ocultar o endereço do quadro", ajuste.Novas);
        Assert.Equal(1.75, novo?.Novas?.Aproximacao);
        Assert.False(novo!.Novas!.Cotas);
        Assert.False(novo.Novas.NomesDosVizinhos);
        Assert.Equal(CamposDoQuadro.Inscricao, novo.Novas.Quadro);
        Assert.Null(MapaDaJanela.ResolverPedido("Tire as cotas e altere a cor da quadra", atual));
        Assert.Null(MapaDaJanela.ResolverPedido("Aproxime 40% e retire as cotas", atual with { Aproximacao = 3 })?.Novas);
    }

    [Fact]
    public void a_ia_nao_pode_ignorar_uma_parte_objetiva_do_pedido_ou_inverter_um_ajuste()
    {
        var atual = MapaDaJanela.Opcoes(null);
        const string pedido = "Aproxime o lote e remova as cotas";
        var parcial = MapaDaJanela.InterpretarResposta("""{"aproximacao":1.5}""", atual, pedido);
        Assert.Null(parcial!.Novas);
        Assert.Contains("cotas", parcial.Motivo);
        Assert.Null(MapaDaJanela.InterpretarResposta("""{"aproximacao":0.6,"cotas":false}""", atual, pedido)!.Novas);
        Assert.NotNull(MapaDaJanela.InterpretarResposta("""{"aproximacao":1.3,"cotas":false}""", atual, pedido)!.Novas);
        Assert.Null(MapaDaJanela.InterpretarResposta("""{"quadro":["Inscricao"]}""", atual, "Retire o endereço do quadro")!.Novas);
        Assert.Null(MapaDaJanela.InterpretarResposta("""{"cotas":false} {"aproximacao":1.5}""", atual));
    }

    [Fact]
    public void observacoes_da_analise_permanecem_ao_refazer_e_nao_duplicam_as_da_ficha()
    {
        var p = Sessao().Projeto;
        var loc = p.Documento["localizacao"]!.AsObject();
        loc["obs_mapa"] = JsonNode.Parse("""{"linhas":[{"texto":"Conferir faixa","fonte":"Prancha 02"}]}""");
        var atual = MapaDaJanela.Opcoes(null);
        Assert.Equal(["Conferir faixa (Prancha 02)."], MapaDaJanela.ParaGerar(p, atual).ObservacoesExtras);
        loc["dados"]!.AsArray().Add(new JsonObject { ["rotulo"] = "Observação do mapa 1", ["valor"] = "Nota anterior" });
        var valor = MapaDaJanela.Valor(p, Gerado(), Imagem, atual);
        Assert.DoesNotContain(valor["dados"]!.AsArray(), l => l?["valor"]?.ToString() == "Nota anterior");
    }

    [Fact]
    public void comandos_do_mapa_sao_relativos_e_precisam_atender_o_pedido_inteiro()
    {
        var atual = MapaDaJanela.Opcoes(null) with { Aproximacao = 1.6 };
        foreach (var sugestao in MapaDaJanela.Sugestoes) Assert.NotNull(MapaDaJanela.ResolverPedido(sugestao, atual));
        var novas = MapaDaJanela.ResolverPedido("Aproxime o lote em 25% e tire as cotas e mostre o proprietário", atual)!.Novas!;
        Assert.Equal(2, novas.Aproximacao);
        Assert.False(novas.Cotas);
        Assert.Equal(atual.Quadro | CamposDoQuadro.Proprietario, novas.Quadro);
        Assert.Null(MapaDaJanela.ResolverPedido("Aproxime o lote e pinte o rio", atual));
        Assert.Null(MapaDaJanela.ResolverPedido("Afaste para ver a rua e o rio sem remover as cotas", atual));
        Assert.Null(MapaDaJanela.ResolverPedido("Aproxime", atual with { Aproximacao = 3 })!.Novas);
        var mesmo = MapaDaJanela.InterpretarResposta("""{"cotas":true}""", atual);
        Assert.Contains("já usa", mesmo!.Motivo);
        var inaplicavel = MapaDaJanela.InterpretarResposta("""{"nao_atendido":"A cor do rio vem da base."}""", atual);
        Assert.Null(inaplicavel!.Novas);
        Assert.Contains("rio", inaplicavel.Motivo);
        Assert.Null(MapaDaJanela.InterpretarResposta("""{"nao_atendido":"cor","cotas":false}""", atual));
        Assert.Null(MapaDaJanela.InterpretarResposta("""{"cotas":true,"cotas":false}""", atual));
        Assert.Equal(CamposDoQuadro.AreaNaBase | CamposDoQuadro.Inscricao,
            MapaDaJanela.InterpretarResposta("""{"quadro":["Área na base","inscrição"]}""", atual)!.Novas!.Quadro);
    }

    [Fact]
    public void atualizar_consulta_apenas_ao_pdf_ignora_indice_antigo_e_exige_inscricao_unica()
    {
        var p = Sessao().Projeto;
        p.Documento["_conferencia_chatgpt"] = JsonNode.Parse("""
            {"consulta_qgis":{"modalidade":"RELATORIO_PDF","feicao":4,"feicao_cartografica":{"inscricao":"01.05.028.0144.001"}}}
            """);
        var consulta = p.Documento["_conferencia_chatgpt"]!["consulta_qgis"]!;
        p.Documento["localizacao"]!["dados"] = JsonNode.Parse("""
            [{"rotulo":"Inscricao do imovel","valor":"01.05.028.0146.001"},{"rotulo":"Matrícula","valor":"01050280144001"}]
            """);
        Assert.Null(MapaDaJanela.Feicao(p.Documento));
        Assert.Equal("01050280146001", Inscricoes.Normalizar(MapaDaJanela.Inscricao(p)));
        consulta["inscricao_imobiliaria"] = "01050280146001";
        Assert.NotNull(MapaDaJanela.Inscricao(p));
        consulta["inscricao_imobiliaria"] = "01050280144001";
        Assert.Null(MapaDaJanela.Inscricao(p));
        Assert.NotNull(MapaDaJanela.SemQgis(p, @"C:\base"));
    }

    [Fact]
    public void inscricao_do_imovel_pode_vir_da_ficha_ou_da_consulta_e_o_prompt_usa_a_versao_escolhida()
    {
        var p = Sessao().Projeto;
        var loc = p.Documento["localizacao"]!;
        loc["sem_mapa"] = new JsonObject();
        loc["dados"] = JsonNode.Parse("""[{"rotulo":"Inscrição do bloco 2","valor":"01.05.028.0146.002"}]""");
        Assert.Null(MapaDaJanela.Inscricao(p));
        loc["dados"]!.AsArray().Add(JsonNode.Parse("""{"rotulo":"Inscrição imobiliária","valor":"01.05.028.0146.001"}"""));
        Assert.Equal("01.05.028.0146.001", MapaDaJanela.Inscricao(p));
        Assert.Null(MapaDaJanela.SemQgis(p, @"C:\base"));
        p.Documento["_conferencia_chatgpt"] = JsonNode.Parse("""{"consulta_qgis":{"feicao":4,"feicao_cartografica":{"inscricao":"01.05.028.0144.001"}}}""");
        Assert.Equal("01.05.028.0144.001", MapaDaJanela.Inscricao(p));
        var v = new VersoesDoMapa();
        var mapa = JsonNode.Parse("""{"indicacao":{"modo":"LOTE","feicao":17,"inscricao":"01.05.028.0145.001"}}""")!.AsObject();
        var selecionada = v.Adicionar("lote marcado", mapa, []);
        var prompt = MapaDaJanela.Prompt("aproxime", MapaDaJanela.Opcoes(null), p, selecionada);
        Assert.Contains("\"feicao\":17", prompt);
        Assert.Contains("01.05.028.0145.001", prompt);
        Assert.Contains("lote marcado", prompt);
    }

    [Fact]
    public void ia_so_traduz_o_pedido_em_escolhas_do_mapa()
    {
        var atual = MapaDaJanela.Opcoes(null);
        var r = MapaDaJanela.LerResposta("Claro! ```json\n{\"aproximacao\": 1.8, \"nomes_vizinhos\": true}\n```", atual);
        Assert.NotNull(r);
        Assert.Equal(1.8, r!.Aproximacao);
        Assert.True(r.NomesDosVizinhos);
        Assert.Equal(atual.Quadro, r.Quadro);
        var quadro = MapaDaJanela.LerResposta("{\"quadro\": [\"Inscricao\", \"Zoneamento\"], \"cotas\": false}", atual)!;
        Assert.Equal(CamposDoQuadro.Inscricao | CamposDoQuadro.Zoneamento, quadro.Quadro);
        Assert.False(quadro.Cotas);
        Assert.Equal(atual, MapaDaJanela.LerResposta("{}", atual));   // sem mudança: as mesmas escolhas
        Assert.Contains("aproximacao", MapaDaJanela.Prompt("Aproxime o lote", atual));
    }

    [Theory]
    [InlineData("")]
    [InlineData("não entendi")]
    [InlineData("{\"aproximacao\": 9}")]
    [InlineData("{\"aproximacao\": \"perto\"}")]
    [InlineData("{\"cotas\": \"sim\"}")]
    [InlineData("{\"quadro\": [\"Cor\"]}")]
    [InlineData("{\"dados\": [{\"rotulo\": \"Inscrição\", \"valor\": \"1\"}]}")]
    [InlineData("{\"zoom\": 2}")]
    [InlineData("[1, 2]")]
    public void resposta_invalida_da_ia_nao_muda_nada(string saida) =>
        Assert.Null(MapaDaJanela.LerResposta(saida, MapaDaJanela.Opcoes(null)));

    [Fact]
    public void o_lote_na_base_vem_da_feicao_ou_da_inscricao()
    {
        var doc = new JsonObject { ["_conferencia_chatgpt"] = new JsonObject { ["consulta_qgis"] = new JsonObject { ["feicao"] = 812 } } };
        Assert.Equal(812, MapaDaJanela.Feicao(doc));
        Assert.Null(MapaDaJanela.Feicao(new JsonObject()));
        var versao = new string('A', 64);
        Assert.NotNull(MapaDaJanela.RecusaDaBase(doc, null, versao));
        doc["_conferencia_chatgpt"]!["consulta_qgis"]!["identidade_base"] = versao;
        Assert.Null(MapaDaJanela.RecusaDaBase(doc, null, versao));
        Assert.NotNull(MapaDaJanela.RecusaDaBase(doc, "01.05.028.0146.001", new string('B', 64)));
        var dados = new JsonArray
        {
            new JsonObject { ["rotulo"] = "Inscrição", ["valor"] = "01.05.028.0146.001" },
            new JsonObject { ["rotulo"] = "Área declarada", ["valor"] = "1.471,50 m² (matrícula)" },
        };
        Assert.Equal("01.05.028.0146.001", MapaDaJanela.Inscricao(dados));
        Assert.Equal((1471.5, "matrícula"), MapaDaJanela.AreaDeclarada(dados));
        Assert.Equal((null, ""), MapaDaJanela.AreaDeclarada(new JsonArray()));
        Assert.Null(MapaDaJanela.Inscricao(new JsonArray { new JsonObject { ["rotulo"] = "Inscrição", ["valor"] = "—" } }));
    }

    [Fact]
    public void sem_pasta_qgis_ou_sem_lote_os_botoes_ficam_desligados_com_o_motivo()
    {
        var p = Sessao().Projeto;
        Assert.Contains("Ajustes", MapaDaJanela.SemQgis(p, null));
        Assert.Contains("Ajustes", MapaDaJanela.SemQgis(p, " "));
        // O corpus não registra a feição nem tem inscrição na ficha.
        Assert.Contains("qual é o lote", MapaDaJanela.SemQgis(p, @"C:\base"));
        p.Documento["_conferencia_chatgpt"] = new JsonObject { ["consulta_qgis"] = new JsonObject { ["feicao"] = 3 } };
        Assert.Null(MapaDaJanela.SemQgis(p, @"C:\base"));
        p.Documento["localizacao"]!["origem_grafica"] = "relatorio_pdf";
        Assert.Null(MapaDaJanela.SemQgis(p, @"C:\base"));
    }

    [Fact]
    public void mapa_selecionado_substitui_proveniencia_sem_apagar_edicao_manual_nem_historico()
    {
        var s = Sessao();
        var loc = s.Projeto.Documento["localizacao"]!;
        loc["identidade_base_mapa"] = new string('a',64);
        loc["fonte"] = $"Memorial manual. Base municipal: Antiga, Extinta. {MapaLocalizacao.Crs}.";
        var valor = MapaDaJanela.Valor(s.Projeto, Gerado(), Imagem, MapaDaJanela.Opcoes(null));
        s.Aplicar(new TrocarMapa(MapaDoRelatorio.Linha, valor));
        var atual = JsonFiel.Ler(DadosEfetivos.Gerar(s.Projeto).Json)["localizacao"]!;
        Assert.Equal(new string('b',64), atual["identidade_base_mapa"]?.ToString());
        Assert.Equal($"Memorial manual. Base municipal: Lotes, Zoneamento_2025_10. {MapaLocalizacao.Crs}.", atual["fonte"]?.ToString());
        Assert.Equal(new string('a',64), loc["identidade_base_mapa"]?.ToString());
        Assert.Contains("Extinta", loc["fonte"]!.ToString());
    }

    [Fact]
    public void o_mapa_gerado_vira_a_troca_com_a_ficha_mesclada_e_a_fonte()
    {
        var s = Sessao();
        var escolhas = MapaDaJanela.Opcoes(null) with { Aproximacao = 1.5 };
        var valor = MapaDaJanela.Valor(s.Projeto, Gerado(), Imagem, escolhas);
        Assert.Equal(Imagem, valor["imagem"]!.GetValue<string>());
        Assert.Equal(2, valor["legenda"]!.AsArray().Count);
        var dados = valor["dados"]!.AsArray();
        Assert.Equal("Inscrição", dados[0]!["rotulo"]!.GetValue<string>());
        Assert.Equal("g", dados[2]!["alerta"]!.GetValue<string>());
        Assert.Null(dados[0]!["chip"]);
        Assert.Equal(3 + 16, dados.Count);
        Assert.EndsWith("Base municipal: Lotes, Zoneamento_2025_10. " + MapaLocalizacao.Crs + ".", valor["fonte"]!.GetValue<string>());
        Assert.Equal(1.5, valor["opcoes"]!["aproximacao"]!.GetValue<double>());
        s.Aplicar(new TrocarMapa(MapaDoRelatorio.Linha, valor));
        Assert.Equal(escolhas, MapaDaJanela.Opcoes(MapaDoRelatorio.Opcoes(s.Projeto)));
    }

    [Fact]
    public void validar_mapa_nao_desloca_valores_editados_ou_pendentes_para_outros_rotulos()
    {
        var s = Sessao();
        var p = s.Projeto;
        const string linha = MapaDoRelatorio.Linha;
        var area = MapaDoRelatorio.CampoDoValor(1);
        var endereco = MapaDoRelatorio.CampoDoValor(5);
        var dados = p.Documento["localizacao"]!["dados"]!;
        dados[1]!["rotulo"] = "Área do terreno";
        dados[5]!["rotulo"] = "Endereço da peça";
        s.Aplicar(new DefinirCampo(linha, area, "1.000,00 m²"));
        var antes = DadosEfetivos.Gerar(p).Json;
        var pendentes = new EdicoesPendentes();
        pendentes.Digitado(endereco, "Rua de exemplo", "");
        var versoes = new VersoesDoMapa();
        var novo = MapaDaJanela.Valor(p, Gerado(), Imagem, MapaDaJanela.Opcoes(null));
        versoes.Adicionar("Atualizar", novo, [1]);
        s.Aplicar(versoes.Lote("Atualizar", pendentes)!);
        s.Aplicar(new DefinirCampo(linha, endereco, "Rua de exemplo"));
        var ficha = JsonFiel.Ler(DadosEfetivos.Gerar(p).Json)["localizacao"]!["dados"]!.AsArray();
        Assert.Equal("Área do terreno", ficha[1]!["rotulo"]!.ToString());
        Assert.Equal("1.000,00 m²", ficha[1]!["valor"]!.ToString());
        Assert.Equal("Endereço da peça", ficha[5]!["rotulo"]!.ToString());
        Assert.Equal("Rua de exemplo", ficha[5]!["valor"]!.ToString());
        Assert.Equal("18-A / 07", Assert.Single(ficha, d => d!["rotulo"]!.ToString() == "Lote / quadra")!["valor"]!.ToString());
        Assert.Equal("Lote / quadra", versoes.Escolhida.Mapa!["dados"]![1]!["rotulo"]!.ToString());
        s.Desfazer();
        s.Desfazer();
        Assert.Equal(antes, DadosEfetivos.Gerar(p).Json);

        var fichaIncompleta = novo["dados"]!.AsArray();
        fichaIncompleta.Remove(Assert.Single(fichaIncompleta, d => d!["rotulo"]!.ToString() == "Área do terreno"));
        versoes.Adicionar("Sem área", novo, [2]);
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(versoes.Lote("Sem área", pendentes)!));
        Assert.Equal(antes, DadosEfetivos.Gerar(p).Json);
    }

    [Fact]
    public void atualizar_mapa_troca_edificacoes_sem_apagar_bci_e_desfazer_recupera_o_quadro_anterior()
    {
        var s = Sessao();
        var p = s.Projeto;
        p.Documento["localizacao"]!["edificacoes"] = JsonNode.Parse("""{"total":"anterior","bci":[{"valor":"2"}]}""");
        JsonNode? Edificacoes(Projeto projeto) => JsonFiel.Ler(DadosEfetivos.Gerar(projeto).Json)["localizacao"]!["edificacoes"];
        var quadro = new QuadroEdificacoes(
            [new LinhaEdificacao(1, "01050280146001", "Residencial", "90 m²", "60 m²", true)],
            "Atual", "90 m²", "60 m²");
        var atual = MapaDaJanela.Opcoes(null);
        var novo = MapaDaJanela.Valor(p, Gerado(quadro), Imagem, atual);
        s.Aplicar(new TrocarMapa(MapaDoRelatorio.Linha, novo));
        var efetivo = Edificacoes(p)!;
        Assert.Equal("Atual", efetivo["total"]!.ToString());
        Assert.Equal("60 m²", efetivo["linhas"]![0]!["projecao"]!.ToString());
        Assert.Equal("2", efetivo["bci"]![0]!["valor"]!.ToString());
        Assert.Null(p.Mapa!["edificacoes"]!["bci"]);

        var semBlocos = MapaDaJanela.Valor(p, Gerado(), Imagem, atual);
        s.Aplicar(new TrocarMapa(MapaDoRelatorio.Linha, semBlocos));
        var soBci = Edificacoes(ProjetoJson.Ler(ProjetoJson.Escrever(p)))!;
        Assert.Null(soBci["total"]);
        Assert.Equal("2", soBci["bci"]![0]!["valor"]!.ToString());
        s.Desfazer();
        Assert.Equal("Atual", Edificacoes(p)!["total"]!.ToString());
        s.Desfazer();
        Assert.Equal("anterior", Edificacoes(p)!["total"]!.ToString());

        // A revisão de uma versão anterior não registrava o resultado da consulta às edificações.
        semBlocos.Remove("edificacoes");
        s.Aplicar(new TrocarMapa(MapaDoRelatorio.Linha, semBlocos));
        Assert.Equal("anterior", Edificacoes(p)!["total"]!.ToString());
    }

    [Fact]
    public void resumo_conta_o_que_sai_no_relatorio()
    {
        var dados = new JsonArray
        {
            new JsonObject { ["rotulo"] = "Inscrição" }, new JsonObject { ["rotulo"] = "Lote / quadra" }, new JsonObject { ["rotulo"] = "Zona (2025)" },
        };
        Assert.Equal(("3 dados no relatório", "Inscrição · Lote / quadra · Zona (2025)"), MapaDaJanela.Resumo(dados, new HashSet<string>()));
        Assert.Equal(("2 dados no relatório de 3", "Inscrição · Zona (2025)"), MapaDaJanela.Resumo(dados, new HashSet<string> { "Lote / quadra" }));
        Assert.Equal("A confirmar", MapaDaJanela.NomeDaSituacao("A_CONFIRMAR"));
        Assert.Equal("aproxime o lote", MapaDaJanela.RotuloDoPedido("Aproxime   o lote"));
        Assert.True(MapaDaJanela.RotuloDoPedido("Aproxime o lote e mostre os nomes dos vizinhos da quadra").Length <= 40);
    }

    [Fact]
    public void clique_nos_textos_ou_na_imagem_do_mapa_abre_a_janela_da_localizacao()
    {
        var c = Importador.Importar(File.ReadAllBytes(Ambiente.Corpus("longo.json")), Ambiente.Corpus("longo.json"), Modelo, Ambiente.Contexto());
        using var pasta = Ambiente.PastaDeTeste("mapa-clique");
        c.ExtrairAssets(pasta);
        var r = RelatorioRenderer.Renderizar(DadosEfetivos.Gerar(c.Projeto).Json, Path.Combine(pasta, "dados.json"), new OpcoesRender(true, false, EditarTextos: true), Modelo);
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        var titulo = Assert.Single(r.Textos, t => t.Value.Original == "LOCALIZAÇÃO NA BASE MUNICIPAL").Key;
        var fonte = Assert.Single(r.Textos, t => t.Value.Original.StartsWith("Base municipal fict", StringComparison.Ordinal)).Key;
        Assert.True(GruposEspeciais.NaLocalizacao(r.Textos, titulo));
        Assert.True(GruposEspeciais.NaLocalizacao(r.Textos, fonte));
        Assert.Contains("<img data-texto-modelo=\"" + titulo + "\"", r.Html);   // a imagem leva a chave do primeiro texto do bloco
        var conclusao = Assert.Single(r.Textos, t => t.Value.Original == "CONCLUSÃO").Key;
        Assert.False(GruposEspeciais.NaLocalizacao(r.Textos, conclusao));
        Assert.False(GruposEspeciais.NaCapa(r.Textos, titulo));
    }

    // ---------- fix round 1 ----------

    [Fact]
    public void mapa_de_outro_lote_e_recusado_pela_inscricao()
    {
        Assert.Null(MapaDaJanela.RecusaDeInscricao("01.05.028.0146.001", "01050280146001"));   // a mesma, escrita de outro jeito
        Assert.Null(MapaDaJanela.RecusaDeInscricao(null, "01050280146001"));                   // a ficha não diz: segue a feição
        var recusa = MapaDaJanela.RecusaDeInscricao("01050280146001", "01050280999001");
        Assert.NotNull(recusa);
        Assert.Contains("01050280146001", recusa);
        Assert.Contains("01050280999001", recusa);
        Assert.Contains("Nada mudou no relatório", recusa);
        Assert.NotNull(MapaDaJanela.RecusaDeInscricao("01050280146001", ""));
    }

    [Fact]
    public void falha_qualquer_na_geracao_vira_aviso_e_o_cancelamento_nao()
    {
        Assert.Null(MapaDaJanela.AvisoDeFalha(new OperationCanceledException()));
        Assert.Null(MapaDaJanela.AvisoDeFalha(new TaskCanceledException()));
        foreach (var e in new Exception[] { new System.Xml.XmlException("xml ruim"), new FormatException("número"), new IndexOutOfRangeException(),
                     new System.Runtime.InteropServices.COMException("gdi"), new NetTopologySuite.Geometries.TopologyException("topologia") })
        {
            var aviso = MapaDaJanela.AvisoDeFalha(e);
            Assert.NotNull(aviso);
            Assert.EndsWith("Nada mudou no relatório.", aviso);
        }
        Assert.Contains("xml ruim", MapaDaJanela.AvisoDeFalha(new System.Xml.XmlException("xml ruim")));
    }
}
