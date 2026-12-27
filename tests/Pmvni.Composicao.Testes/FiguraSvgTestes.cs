using System.Text;
using System.Text.Json.Nodes;
using Pmvni.Composicao.Figuras;
using Xunit;

namespace Pmvni.Composicao.Testes;

/// <summary>Figuras com marcações editáveis: medidas do kit, transformações de coordenadas, SVG composto e o render.</summary>
public class FiguraSvgTestes
{
    private static string Corpus(string nome) => Path.Combine(Path.GetDirectoryName(Referencias.Pasta)!, "corpus", nome);

    [Fact]
    public void medidas_seguem_as_formulas_do_annotate_v4()
    {
        // iw=800: size=max(18,20)=20; r=max(14,16)=16; gutter=round(32+36)=68; width=max(2,1)=2; head=max(12,13)=13
        var m = MedidasFigura.De(800, 600);
        Assert.Equal((20, 16, 68, 2, 5, 13), (m.Fonte, m.Raio, m.Margem, m.Traco, m.Halo, m.Ponta));
        Assert.Equal(800 + 2 * 68, m.LarguraTotal);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(.25, .75)]
    [InlineData(1, 1)]
    public void normalizado_e_pixel_vao_e_voltam(double x, double y)
    {
        var m = MedidasFigura.De(1234, 567);
        var p = m.ParaPixel(x, y);
        Assert.Equal(m.Margem + x * 1234, p.X, 6);
        var (nx, ny) = m.ParaNormalizado(p);
        Assert.Equal(x, nx, 9);
        Assert.Equal(y, ny, 9);
    }

    [Fact]
    public void seta_da_regiao_aponta_para_a_borda_voltada_ao_numero()
    {
        var m = MedidasFigura.De(800, 600);
        var f = GeometriaFigura.Forma(m, new MarcaDesenho(TiposMarcacao.Regiao, 1, null, [.5, .2, .7, .4], "esquerda", .3, null, null));
        Assert.Equal(m.Margem / 2.0, f.Numero!.Value.X, 6);
        Assert.Equal(m.Margem + .5 * 800, f.PontaSeta!.Value.X, 6); // borda esquerda da caixa
        Assert.Equal(.3 * 600, f.PontaSeta!.Value.Y, 6);
        var d = GeometriaFigura.Forma(m, new MarcaDesenho(TiposMarcacao.Regiao, 1, null, [.5, .2, .7, .4], "direita", .9, null, null));
        Assert.Equal(m.Margem + .7 * 800, d.PontaSeta!.Value.X, 6); // borda direita
        Assert.Equal(.4 * 600, d.PontaSeta!.Value.Y, 6);              // limitada à caixa
    }

    [Fact]
    public void numero_fica_dentro_da_altura_da_imagem()
    {
        var m = MedidasFigura.De(800, 600);
        Assert.Equal(m.Raio + 4, m.CentroNumero("esquerda", 0).Y, 6);
        Assert.Equal(600 - m.Raio - 4, m.CentroNumero("direita", 1).Y, 6);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(.5)]
    [InlineData(1)]
    public void numeros_na_mesma_altura_se_separam_por_margem_sem_mudar_os_alvos(double altura)
    {
        var m = MedidasFigura.De(800, 600);
        MarcaDesenho Seta(int n, string lado) => new(TiposMarcacao.Seta, n, [n * .2, .3], null, lado, altura, null, null);
        var marcas = new[] { Seta(1, "esquerda"), Seta(3, "direita"), Seta(2, "esquerda") };
        var formas = GeometriaFigura.Calcular(m, marcas);
        var primeiro = formas[0].Numero!.Value;
        var segundo = formas[2].Numero!.Value;
        Assert.True(segundo.Y - primeiro.Y >= 2 * (m.Raio + 2));
        Assert.InRange(primeiro.Y, m.Raio + 4, m.AlturaImagem - m.Raio - 4);
        Assert.InRange(segundo.Y, m.Raio + 4, m.AlturaImagem - m.Raio - 4);
        Assert.Equal(m.CentroNumero("direita", altura), formas[1].Numero!.Value);
        for (var i = 0; i < marcas.Length; i++)
        {
            Assert.Same(marcas[i], formas[i].Marca);
            Assert.Equal(m.ParaPixel(marcas[i].Alvo![0], .3), formas[i].PontaSeta!.Value);
        }
    }

    [Fact]
    public void svg_mostra_os_dois_numeros_de_setas_alinhadas()
    {
        var bytes = File.ReadAllBytes(Corpus(Path.Combine("img", "fig1.png")));
        var svg = System.Xml.Linq.XElement.Parse(SvgFigura.Compor(bytes, [
            new MarcaDesenho(TiposMarcacao.Seta, 1, [.2, .5], null, "esquerda", .5, null, null),
            new MarcaDesenho(TiposMarcacao.Seta, 2, [.4, .5], null, "esquerda", .5, null, null),
        ]));
        var rotulos = svg.Elements(svg.Name.Namespace + "text").ToArray();
        Assert.Equal(new[] { "1", "2" }, rotulos.Select(t => t.Value));
        var raio = (double)svg.Elements(svg.Name.Namespace + "circle").First().Attribute("r")!;
        Assert.True((double)rotulos[1].Attribute("y")! - (double)rotulos[0].Attribute("y")! >= 2 * raio);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    public void texto_na_borda_fica_inteiro_sobre_a_imagem_sem_mudar_a_posicao_gravada(double x, double y)
    {
        var m = MedidasFigura.De(800, 600);
        var marca = new MarcaDesenho(TiposMarcacao.Texto, null, null, null, "esquerda", .5, [x, y], "Janela");
        var centro = GeometriaFigura.Forma(m, marca).Texto!.Value;
        // 6 caracteres a 0,6 da fonte e o espaço interno da moldura.
        Assert.InRange(centro.X, m.Margem + 42, m.Margem + m.LarguraImagem - 42);
        Assert.InRange(centro.Y, 16, m.AlturaImagem - 16);
        Assert.Equal(new[] { x, y }, marca.Posicao);
    }

    [Fact]
    public void caixa_de_texto_comporta_rotulos_em_caixa_alta_e_letras_largas()
    {
        // Em Arial negrito de 20 px os rótulos ocupam aproximadamente 254 e 57 px, antes da borda.
        var m = MedidasFigura.De(800, 600);
        Assert.True(GeometriaFigura.TamanhoCaixaTexto(m, "AFASTAMENTO FRONTAL").Largura >= 256);
        Assert.True(GeometriaFigura.TamanhoCaixaTexto(m, "WWW").Largura >= 59);
        Assert.Equal(m.Fonte, GeometriaFigura.FonteTexto(m, "AFASTAMENTO FRONTAL"));
    }

    [Fact]
    public void svg_usa_o_mesmo_centro_e_a_mesma_fonte_do_editor_em_texto_extenso()
    {
        var bytes = File.ReadAllBytes(Corpus(Path.Combine("img", "fig1.png")));
        var (largura, altura) = TamanhoImagem.Ler(bytes)!.Value;
        var m = MedidasFigura.De(largura, altura);
        var marca = new MarcaDesenho(TiposMarcacao.Texto, null, null, null, "esquerda", .5, [1, 0],
            "Indicar a largura e a altura da porta entre a circulação principal e o acesso lateral da edificação.");
        var svg = System.Xml.Linq.XElement.Parse(SvgFigura.Compor(bytes, [marca]));
        var ns = svg.Name.Namespace;
        var texto = Assert.Single(svg.Elements(ns + "text"));
        var fundo = svg.Elements(ns + "rect").Last();
        var centro = GeometriaFigura.Forma(m, marca).Texto!.Value;
        var fonte = GeometriaFigura.FonteTexto(m, marca.Texto!);
        Assert.True(fonte < m.Fonte);
        Assert.Equal(fonte, (double)texto.Attribute("font-size")!, 2);
        Assert.Equal(centro.X, (double)texto.Attribute("x")!, 2);
        Assert.Equal(centro.Y, (double)texto.Attribute("y")!, 2);
        Assert.Equal(marca.Texto, texto.Value);
        Assert.True((double)fundo.Attribute("x")! >= m.Margem);
        Assert.True((double)fundo.Attribute("y")! >= 0);
        Assert.True((double)fundo.Attribute("x")! + (double)fundo.Attribute("width")! <= m.Margem + largura);
    }

    [Fact]
    public void tamanho_do_png_lido_do_cabecalho()
    {
        var bytes = File.ReadAllBytes(Corpus(Path.Combine("img", "fig1.png")));
        Assert.NotNull(TamanhoImagem.Ler(bytes));
    }

    [Fact]
    public void svg_tem_imagem_base_caixa_hachurada_seta_e_numero()
    {
        var bytes = File.ReadAllBytes(Corpus(Path.Combine("img", "fig1.png")));
        var svg = SvgFigura.Compor(bytes, [
            new MarcaDesenho(TiposMarcacao.Regiao, 1, null, [.2, .2, .4, .4], "esquerda", .3, null, null),
            new MarcaDesenho(TiposMarcacao.Seta, 2, [.8, .6], null, "direita", .6, null, null),
            new MarcaDesenho(TiposMarcacao.Texto, null, null, null, "esquerda", .5, [.5, .9], "ver <cota> & nível"),
        ]);
        Assert.StartsWith("<svg ", svg);
        Assert.Contains("data:image/png;base64," + Convert.ToBase64String(bytes), svg); // a imagem do projeto sem alteração
        Assert.Contains("fill=\"url(#h)\"", svg);   // hachura
        Assert.Contains(">1</text>", svg);
        Assert.Contains(">2</text>", svg);
        Assert.Contains("ver &lt;cota&gt; &amp; nível", svg);
        Assert.Equal(2, CountOf(svg, "<polygon")/2); // 2 setas × (halo + vermelho)
    }

    private static int CountOf(string s, string t) => (s.Length - s.Replace(t, "", StringComparison.Ordinal).Length) / t.Length;

    [Fact]
    public void render_sem_marcacoes_e_o_do_kit_e_com_marcacoes_vira_svg()
    {
        var modelo = ModeloOficial.Carregar();
        var caminho = Corpus("longo.json");
        var bytes = File.ReadAllBytes(caminho);
        var r1 = RelatorioRenderer.Renderizar(bytes, caminho, new OpcoesRender(false, true), modelo);
        Assert.True(r1.Ok);


        var d = JsonNode.Parse(bytes)!.AsObject();
        d["figuras"]![0]!["marcacoes"] = JsonNode.Parse("""[{"tipo":"regiao","numero":3,"caixa":[0.1,0.1,0.3,0.3],"lado":"esquerda","altura":0.2}]""");
        var editado = Encoding.UTF8.GetBytes(d.ToJsonString());
        var r2 = RelatorioRenderer.Renderizar(editado, caminho, new OpcoesRender(false, true), modelo);
        Assert.True(r2.Ok);
        Assert.Equal(CountOf(r1.Html, "data:image/svg+xml;base64,") + 1, CountOf(r2.Html, "data:image/svg+xml;base64,"));
    }
}
