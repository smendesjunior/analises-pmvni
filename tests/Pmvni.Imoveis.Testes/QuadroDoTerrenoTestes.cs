using Xunit;
using System.Xml.Linq;

namespace Pmvni.Imoveis.Testes;

/// <summary>O quadro do terreno (canto superior esquerdo do mapa, <c>MapaSvg.QuadroDoLote</c>) e os ajustes que a janela do mapa pede
/// (28/11/2026, docs/esbocos-janela/10-mapa.png): as escolhas só filtram as linhas do quadro; a aproximação e os nomes dos vizinhos mudam o
/// desenho; a ficha de dados (a tabela da seção) não muda com nenhuma delas.</summary>
public class QuadroDoTerrenoTestes : IDisposable
{
    readonly string pasta = BaseFicticia.Criar();
    readonly BaseQgis b;

    public QuadroDoTerrenoTestes() => b = BaseQgis.Carregar(pasta);

    public void Dispose()
    {
        try { Directory.Delete(pasta, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    static string[] Rotulos(IReadOnlyList<(string Rotulo, string Valor)> q) => q.Select(l => l.Rotulo).ToArray();

    [Fact]
    public void sem_escolha_o_quadro_fica_como_antes()
    {
        var q = MapaLocalizacao.LinhasDoQuadro(null, comDonos: true, "01", "FULANO", "Rua A, 1", 470.57, 470, 471, "ZRE", "Cobertura integral");
        Assert.Equal(["Inscrição", "Proprietário", "Endereço", "Área na base", "Área declarada", "Zoneamento"], Rotulos(q));
        var semDonos = MapaLocalizacao.LinhasDoQuadro(null, comDonos: false, "01", "", "Rua A, 1", null, 470, null, "", "Mais de uma zona (ZRE, ZCN2)");
        Assert.Equal(["Inscrição", "Endereço", "Área calculada", "Zoneamento"], Rotulos(semDonos));
        Assert.Equal("470,00 m²", semDonos[2].Valor);
        Assert.Equal("Mais de uma zona (ZRE, ZCN2)", semDonos[3].Valor);
    }

    [Fact]
    public void as_escolhas_so_filtram_as_linhas_do_quadro()
    {
        var escolha = CamposDoQuadro.Inscricao | CamposDoQuadro.Endereco | CamposDoQuadro.Zoneamento;
        var q = MapaLocalizacao.LinhasDoQuadro(escolha, comDonos: true, "01", "FULANO", "Rua A, 1", 470.57, 470, 471, "ZRE", "");
        Assert.Equal(["Inscrição", "Endereço", "Zoneamento"], Rotulos(q));
        // Campos escolhidos continuam identificáveis quando a fonte não tem o valor.
        var vazio = MapaLocalizacao.LinhasDoQuadro(CamposDoQuadro.Todos, comDonos: false, "01", "", "Rua A, 1", 470.57, 470, null, "ZRE", "");
        Assert.Equal(["Inscrição", "Proprietário", "Endereço", "Área na base", "Área declarada", "Zoneamento"], Rotulos(vazio));
        Assert.Empty(MapaLocalizacao.LinhasDoQuadro(CamposDoQuadro.Nenhum, true, "01", "F", "R", 1, 1, 1, "Z", ""));
        Assert.Equal(6, MapaLocalizacao.NomesDoQuadro.Count);
        Assert.Equal("Área declarada", MapaLocalizacao.NomesDoQuadro.Single(n => n.Campo == CamposDoQuadro.AreaDeclarada).Nome);
    }

    static string[] TextosDoQuadro(MapaGerado m) =>
        XDocument.Parse(m.Svg).Descendants().Single(e => (string?)e.Attribute("id") == "dados-do-lote")
            .Descendants().Where(e => e.Name.LocalName == "text").Select(e => e.Value).ToArray();

    [Fact]
    public void o_mapa_desenha_so_as_linhas_escolhidas_e_a_ficha_nao_muda()
    {
        var antes = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4, new OpcoesMapa { ComDonos = false, AreaDeclarada = 1500 });
        var depois = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4, new OpcoesMapa
        {
            ComDonos = false, AreaDeclarada = 1500, Quadro = CamposDoQuadro.Inscricao | CamposDoQuadro.Proprietario | CamposDoQuadro.Zoneamento,
        });
        Assert.Contains("Área declarada", TextosDoQuadro(antes));
        Assert.DoesNotContain("Proprietário", TextosDoQuadro(antes));
        var textos = TextosDoQuadro(depois);
        Assert.Contains("Proprietário", textos);
        Assert.Contains("FULANO DE TAL EXEMPLO", textos);   // escolhido: o nome do cadastro entra só no quadro
        Assert.DoesNotContain("Área declarada", textos);
        Assert.DoesNotContain("Endereço", textos);
        // A ficha da seção é a mesma: o quadro é só o que aparece no canto do mapa.
        Assert.Equal(antes.Dados, depois.Dados);
        Assert.Equal(antes.Legenda, depois.Legenda);
    }

    [Fact]
    public void desmarcar_tudo_remove_o_quadro_e_preserva_as_observacoes_na_ficha()
    {
        var opcoes = MapaParaAnalise.OpcoesPadrao with
        {
            Quadro = CamposDoQuadro.Nenhum,
            ObservacoesExtras = ["Verificar a divisa."],
        };
        var feicao = b[Camada.Lotes]!.Feicoes.Single(f => f.Atributo("InscImob") == BaseFicticia.Lote4).Indice;
        var mapa = MapaParaAnalise.Gerar(pasta, feicao, true, exigirCompleto: false, opcoes: opcoes);
        Assert.DoesNotContain("dados-do-lote", mapa.Svg);
        Assert.DoesNotContain("Verificar a divisa.", mapa.Svg);
        Assert.Contains(">LOTE ", mapa.Svg);
        Assert.Contains("Verificar a divisa.", mapa.ObservacoesMapa);
        Assert.Equal(mapa.ObservacoesMapa, mapa.Dados.Where(d => d.Rotulo.StartsWith("Observação do mapa ")).Select(d => d.Valor));
        var parcial = MapaParaAnalise.PorInscricao(pasta, BaseFicticia.Lote4, true,
            opcoes with { Quadro = CamposDoQuadro.Inscricao }, exigirCompleto: false);
        if (OperatingSystem.IsWindowsVersionAtLeast(6, 1))
            Assert.NotEqual(MapaParaAnalise.ImagemPng(parcial), MapaParaAnalise.ImagemPng(mapa));
        Assert.Contains("Inscrição", TextosDoQuadro(parcial));
        Assert.DoesNotContain("Endereço", TextosDoQuadro(parcial));
    }

    [Fact]
    public void o_lote_da_inscricao_anterior_mostra_o_cadastro_atual_vinculado()
    {
        var analise = b.Analisar(b.Cadastro.PorInscricao(BaseFicticia.Renumerada).Single());
        Assert.Equal(VinculoMapa.InscricaoAnterior, analise.Vinculo);
        var mapa = Assert.IsType<MapaGerado>(MapaLocalizacao.DaAnalise(b, analise,
            new OpcoesMapa { Quadro = CamposDoQuadro.Todos, AreaDeclarada = 300.12 }));
        var quadro = TextosDoQuadro(mapa);
        Assert.Equal("CANDIDATE_POINT", mapa.Modo);
        Assert.Contains("PESSOA RENUMERADA", quadro);
        Assert.Contains("PREFEITO FULANO DE TAL", string.Join(" ", quadro));
        Assert.Contains("300,12 m²", quadro);
    }

    [Fact]
    public void aproximar_estreita_o_recorte_e_os_vizinhos_ganham_nome_sem_mudar_a_ficha()
    {
        var normal = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4, new OpcoesMapa { ComDonos = false, Cotas = true });
        var perto = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4, new OpcoesMapa { ComDonos = false, Cotas = true, Aproximacao = 2 });
        Assert.True(perto.Extensao.Width < normal.Extensao.Width);
        Assert.Equal(4.0 / 3.0, perto.Extensao.Width / perto.Extensao.Height, 6);
        Assert.True(perto.Extensao.Contains(new NetTopologySuite.Geometries.Coordinate(300_115, 7_750_120))); // o lote continua no recorte
        var longe = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4, new OpcoesMapa { ComDonos = false, Cotas = true, Aproximacao = 0.5 });
        Assert.True(longe.Extensao.Width > normal.Extensao.Width);

        var semNomes = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4, new OpcoesMapa { ComDonos = false, Cotas = false });
        var nomes = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4, new OpcoesMapa { ComDonos = false, Cotas = false, NomesDosVizinhos = true });
        Assert.DoesNotContain(">Sicrano Teste<", semNomes.Svg);
        Assert.Contains(">Sicrano Teste<", nomes.Svg);
        Assert.Equal(semNomes.Dados, nomes.Dados);   // os confrontantes não entram na ficha: só o desenho muda
        Assert.Empty(nomes.Confrontantes);
    }

    [Fact]
    public void aproximacao_fora_da_faixa_e_limitada()
    {
        Assert.Equal(OpcoesMapa.AproximacaoMinima, new OpcoesMapa { Aproximacao = 0.01 }.AproximacaoEfetiva);
        Assert.Equal(OpcoesMapa.AproximacaoMaxima, new OpcoesMapa { Aproximacao = 99 }.AproximacaoEfetiva);
        Assert.Equal(1, new OpcoesMapa { Aproximacao = double.NaN }.AproximacaoEfetiva);
    }

    [Fact]
    public void a_janela_gera_pela_feicao_ou_pela_inscricao_com_as_opcoes()
    {
        var feicao = b[Camada.Lotes]!.Feicoes.Single(f => f.Atributo("InscImob") == BaseFicticia.Lote4).Indice;
        var opcoes = new OpcoesMapa { ComDonos = false, Cotas = true, Quadro = CamposDoQuadro.Inscricao };
        var pela = MapaParaAnalise.Gerar(pasta, feicao, confirmado: true, exigirCompleto: false, opcoes: opcoes);
        Assert.Equal(["Inscrição", BaseFicticia.Lote4], TextosDoQuadro(pela).Where(t => t is "Inscrição" or BaseFicticia.Lote4 or "Endereço").ToArray());
        Assert.Equal("VERIFIED_LOT", pela.Modo);
        var candidato = MapaParaAnalise.PorInscricao(pasta, BaseFicticia.Lote4, confirmado: false, opcoes);
        Assert.Equal("CANDIDATE_POINT", candidato.Modo);
        Assert.Equal(pela.Dados.Count, candidato.Dados.Count);
        // A rota de sempre (importação) segue igual: sem opções, o quadro padrão.
        Assert.Contains("Endereço", TextosDoQuadro(MapaParaAnalise.Gerar(pasta, feicao, true, exigirCompleto: false)));
    }
}
