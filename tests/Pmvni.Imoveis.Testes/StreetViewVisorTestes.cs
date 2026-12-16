using System.Globalization;
using System.Text.Json;
using Xunit;

namespace Pmvni.Imoveis.Testes;

public class StreetViewVisorTestes : IDisposable
{
    readonly string pasta = BaseFicticia.Criar();
    const string Prefixo = "https://www.google.com/maps/@?api=1&map_action=pano&viewpoint=";

    public void Dispose() => Directory.Delete(pasta, true);

    static StreetViewVisor Indice(double centroX, double cameraY)
    {
        var (lat, lon) = Utm.ParaGraus(300115, 7750000 + cameraY);
        var lote = new object[] { BaseFicticia.Lote4, centroX, -120, Array.Empty<int>(), new[] { lat, lon, 1d } };
        return StreetViewVisor.Ler(JsonSerializer.SerializeToUtf8Bytes(new
        {
            ox = 300000, oy = 7750000, lotBuildings = new[] { lote }
        }));
    }

    static (double X, double Y, double Rumo) Camera(VistaDaRua destino)
    {
        var s = Uri.UnescapeDataString(destino.Url.AbsoluteUri[Prefixo.Length..]).Replace("&heading=", ",");
        var p = s.Split(',').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        var ponto = Utm.DeGraus(p[0], p[1]);
        return (ponto.X, ponto.Y, p[2]);
    }

    [Fact]
    public void Mesmo_terreno_aponta_para_o_predio_escolhido_sem_enviar_dados_cadastrais()
    {
        var b = BaseQgis.Carregar(pasta);
        var indice = Indice(115, 90);
        var lote = indice.ParaSelecao(b, FichaVisor.Montar(b, 0)!)!;
        var edificio = indice.ParaSelecao(b, FichaVisor.MontarEdificacao(b, 0)!)!;
        Assert.True(lote.Referencia3d);
        Assert.True(edificio.Referencia3d);
        Assert.Equal(1, Camera(lote).Rumo);
        Assert.InRange(Camera(edificio).Rumo, 350, 357);
        Assert.Equal(lote.Url, StreetViewVisor.ValidarLink(lote.Url.AbsoluteUri));
        Assert.DoesNotContain(BaseFicticia.Lote4, lote.Url.AbsoluteUri);
        Assert.DoesNotContain("ACACIAS", lote.Url.AbsoluteUri);
    }

    [Theory]
    [InlineData(85, 90)]   // inscrição repetida no terreno vizinho
    [InlineData(115, 125)] // câmera dentro do lote
    [InlineData(115, 155)] // fundo do quarteirão
    public void Rejeita_referencias_deslocadas_e_projeta_na_testada(double x, double y)
    {
        var b = BaseQgis.Carregar(pasta);
        var destino = Indice(x, y).ParaSelecao(b, FichaVisor.MontarEdificacao(b, 0)!)!;
        Assert.False(destino.Referencia3d);
        Assert.Equal("RUA DAS ACACIAS", destino.Via);
        var p = Camera(destino);
        Assert.InRange(p.X, 300112.47, 300112.53);
        Assert.InRange(p.Y, 7750089.97, 7750090.03);
        Assert.True(p.Rumo < 2 || p.Rumo > 358);
    }

    [Fact]
    public void Esquina_privilegia_o_logradouro_do_cadastro_sobre_o_mais_proximo()
    {
        BaseFicticia.Gravar(Path.Combine(pasta, "shapes", "Logradouro.shp"), 3, ["id", "NomeLogra"],
            ([(300000d,7750090d),(300200d,7750090d)], ["1","RUA DAS ACÁCIAS"]),
            ([(300161d,7750000d),(300161d,7750200d)], ["2","RUA LATERAL"]));
        var b = BaseQgis.Carregar(pasta);
        var destino = new StreetViewVisor().ParaSelecao(b, FichaVisor.Montar(b, 2)!)!;
        Assert.Equal("RUA DAS ACÁCIAS", destino.Via);
        Assert.InRange(Camera(destino).Y, 7750089.97, 7750090.03);
    }

    [Fact]
    public void Testada_obliqua_na_marginal_descarta_a_rodovia_e_a_referencia_da_rua_dos_fundos()
    {
        // Configuração da Prefeitura e Câmara, reduzida e transladada para a base fictícia.
        var shapes = Path.Combine(pasta, "shapes");
        BaseFicticia.Gravar(Path.Combine(shapes, "Lotes.shp"), 5, ["InscImob"],
            ([(300101d,7750100d),(300091d,7750130d),(300140d,7750138d),
              (300160d,7750110d),(300145d,7750102d),(300101d,7750100d)], [BaseFicticia.Lote4]));
        BaseFicticia.Gravar(Path.Combine(shapes, "Logradouro.shp"), 3, ["id", "NomeLogra"],
            ([(300173d,7750101d),(300150d,7750155d)], ["1","RUA DAS ACACIAS"]),
            ([(300196d,7750120d),(300161d,7750170d)], ["2","BR 262"]),
            ([(300093d,7750091d),(300079d,7750129d)], ["3","RUA DOS FUNDOS"]));
        var b = BaseQgis.Carregar(pasta);
        var (lat, lon) = Utm.ParaGraus(300089, 7750110);
        var antigo = new object[] { BaseFicticia.Lote4, 115, -120, Array.Empty<int>(), new[] { lat, lon, 77d } };
        var indice = StreetViewVisor.Ler(JsonSerializer.SerializeToUtf8Bytes(new
        {
            ox = 300000, oy = 7750000, lotBuildings = new[] { antigo }
        }));
        foreach (var ficha in new[] { FichaVisor.Montar(b, 0), FichaVisor.MontarEdificacao(b, 0) })
        {
            var destino = indice.ParaSelecao(b, ficha!)!;
            Assert.False(destino.Referencia3d);
            Assert.Equal("RUA DAS ACACIAS", destino.Via);
            Assert.InRange(Camera(destino).X, 300159, 300165);
            Assert.InRange(Camera(destino).Rumo, 245, 265);
        }
    }

    [Fact]
    public void Nao_lanca_panorama_sem_eixo_proximo_ou_com_lote_vizinho_bloqueando_a_rua()
    {
        var b = BaseQgis.Carregar(pasta);
        var indice = new StreetViewVisor();
        Assert.Null(indice.ParaSelecao(b, FichaVisor.Montar(b, 4)!));
        Assert.Null(indice.ParaSelecao(b, FichaVisor.Montar(b, 3)!));
    }

    [Theory]
    [InlineData(115, 1, false)]  // câmera dentro do lote 4, apontada para o lote 12
    [InlineData(190, 180, true)] // câmera livre ao norte do lote 12
    public void Sem_eixo_proximo_descarta_camera_do_3d_dentro_de_outro_lote(int y, int rumo, bool aceita)
    {
        var b = BaseQgis.Carregar(pasta);
        var (lat, lon) = Utm.ParaGraus(300115, 7750000 + y);
        var referencia = new object[] { BaseFicticia.Lote12, 115, -160, Array.Empty<int>(), new[] { lat, lon, rumo } };
        var indice = StreetViewVisor.Ler(JsonSerializer.SerializeToUtf8Bytes(new
        {
            ox = 300000, oy = 7750000, lotBuildings = new[] { referencia }
        }));

        var destino = indice.ParaSelecao(b, FichaVisor.Montar(b, 3)!);
        if (aceita) Assert.True(Assert.IsType<VistaDaRua>(destino).Referencia3d);
        else Assert.Null(destino);
    }

    [Theory]
    [InlineData("https://www.google.com.evil.test/maps/@?api=1&map_action=pano&viewpoint=-20,-41")]
    [InlineData("https://www.google.com:8443/maps/@?api=1&map_action=pano&viewpoint=-20,-41")]
    [InlineData("file:///C:/dados")]
    [InlineData(Prefixo + "-20,-41&url=https://example.org")]
    [InlineData(Prefixo + "NaN,-41")]
    [InlineData(Prefixo + "-91,-41")]
    [InlineData(Prefixo + "-20,-41&heading=1000")]
    [InlineData(Prefixo + "-20,-41&heading=23&heading=12")]
    [InlineData(Prefixo + "-20,-41#dados")]
    public void Handoff_aceita_somente_o_formato_publico_de_panorama(string link) =>
        Assert.Null(StreetViewVisor.ValidarLink(link));

    [Theory]
    [InlineData("-20.3415017,-41.1305709&heading=123")]
    [InlineData("-20.3415017%2C-41.1305709&heading=360")]
    [InlineData("-20.34,-41.13")]
    public void Preserva_links_do_3d_e_lugares(string parametros)
    {
        var destino = StreetViewVisor.ValidarLink(Prefixo + parametros);
        Assert.NotNull(destino);
        Assert.StartsWith(Prefixo, destino.AbsoluteUri);
        Assert.Equal(parametros.Contains("heading="), destino.Query.Contains("heading="));
    }
}
