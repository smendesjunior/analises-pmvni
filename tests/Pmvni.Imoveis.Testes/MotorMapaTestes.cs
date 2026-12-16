using System.Xml.Linq;
using NetTopologySuite.Geometries;
using Xunit;

namespace Pmvni.Imoveis.Testes;

public sealed class MotorMapaTestes : IDisposable
{
    readonly string pasta = BaseFicticia.Criar();

    [Fact]
    public void retirar_cotas_na_analise_nao_anula_a_aproximacao_solicitada()
    {
        var b = BaseQgis.Carregar(pasta);
        var padrao = MapaParaAnalise.OpcoesPadrao;
        var normal = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4, padrao);
        var comZoom = padrao with { Aproximacao = 1.25 };
        var perto = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4, comZoom);
        var sem = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4, comZoom with { Cotas = false });
        Assert.True(sem.Extensao.Width < normal.Extensao.Width);
        Assert.Equal(perto.Extensao, sem.Extensao);
        Assert.NotEqual(perto.Svg, sem.Svg);
        Assert.Throws<ArgumentException>(() => MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4[..11] + "002", comZoom));
    }
    public void Dispose() => Directory.Delete(pasta, true);

    static XElement Quadro(MapaGerado mapa) =>
        XDocument.Parse(mapa.Svg).Descendants().Single(e => (string?)e.Attribute("id") == "dados-do-lote");

    [Fact]
    public void desligar_cotas_inclui_o_rio_sem_apagar_o_dado_territorial()
    {
        var b = BaseQgis.Carregar(pasta);
        var m = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4, new OpcoesMapa { Cotas = false });
        Assert.NotEmpty(m.CursosDagua);
        Assert.DoesNotContain("id=\"cotas\"", m.Svg);
        Assert.Contains(m.Legenda, l => l.Tipo == "rio");
    }

    [Fact]
    public void observacoes_distintas_da_analise_nao_se_perdem_mesmo_com_tema_igual_ou_palavra_parcial()
    {
        BaseFicticia.IncluirFaixaDer(pasta);
        var b = BaseQgis.Carregar(pasta);
        var m = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4, new OpcoesMapa
        {
            ObservacoesExtras = [
                "a APP  indicada na base atinge o lote.",
                "APP na frente (prancha 2)", "APP na frente (prancha 2).",
                "Conferir parecer do DER (peça 3)", "Considerar a divisa esquerda"
            ]
        });
        Assert.Single(m.ObservacoesMapa, n => n.Contains("APP indicada", StringComparison.OrdinalIgnoreCase));
        Assert.Single(m.ObservacoesMapa, n => n == "APP na frente (prancha 2).");
        Assert.Contains("Conferir parecer do DER (peça 3).", m.ObservacoesMapa);
        Assert.Contains("Considerar a divisa esquerda.", m.ObservacoesMapa);
        Assert.Empty(VerificadorSvg.Sobreposicoes(m.Svg));
    }

    [Fact]
    public void notas_extensas_continuam_na_ficha_sem_extrapolar_o_mapa_ou_sumir()
    {
        var b = BaseQgis.Carregar(pasta);
        var obs = Enumerable.Range(1, 6).Select(i => $"Item {i} " + new string('A', 260) + $" (documento {i}).").ToArray();
        var m = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4, new OpcoesMapa { ObservacoesExtras = obs });
        var quadro = Quadro(m);
        var moldura = quadro.Elements().Single(x => x.Name.LocalName == "rect");
        Assert.True((double)moldura.Attribute("y")! + (double)moldura.Attribute("height")! < 1260);
        Assert.Contains("na ficha", quadro.Value);
        Assert.Equal(obs, m.ObservacoesMapa.TakeLast(obs.Length));
        var naFicha = m.Dados.Where(d => d.Rotulo.StartsWith("Observação do mapa", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(naFicha);
        Assert.All(naFicha, linha => Assert.Contains(linha.Valor, obs));
        Assert.Equal(obs.Length, naFicha.Count + quadro.Descendants().Count(x => x.Name.LocalName == "text" && x.Value.Contains("Item ")));
        Assert.Empty(VerificadorSvg.Sobreposicoes(m.Svg));
    }

    [Fact]
    public void a_legenda_distingue_a_faixa_visivel_do_eixo_fora_do_enquadramento()
    {
        var b = BaseQgis.Carregar(pasta);
        var lote = b.Vincular(BaseFicticia.Lote4).Lotes.Single();
        MapaGerado Amostra(double y)
        {
            var g = new GeometryFactory().ToGeometry(new Envelope(300112, 300116, 7750000 + y, 7750004 + y));
            return MapaLocalizacao.Gerar(b, g, [lote], new OpcoesMapa { Aproximacao = 3 });
        }
        var perto = Amostra(120);
        Assert.Equal(40, perto.Extensao.Width, 5);
        Assert.Contains(">5 m<", perto.Svg);
        var barra = XDocument.Parse(perto.Svg).Descendants()
            .Single(e => (string?)e.Attribute("fill") == "#3C3C43");
        Assert.Equal(5.0 / perto.Extensao.Width, 2.0 * (double)barra.Attribute("width")! / 1680, 5);
        Assert.Contains(perto.Legenda, l => l.Tipo == "app");
        Assert.DoesNotContain(perto.Legenda, l => l.Tipo == "rio");
        var fora = Amostra(95);
        Assert.DoesNotContain(fora.Legenda, l => l.Tipo is "app" or "rio");
        Assert.DoesNotContain("d=\"\"", fora.Svg);
        Assert.Contains(fora.Legenda, l => l.Tipo == "dnit");
        Assert.Empty(VerificadorSvg.Sobreposicoes(fora.Svg));
    }
}
