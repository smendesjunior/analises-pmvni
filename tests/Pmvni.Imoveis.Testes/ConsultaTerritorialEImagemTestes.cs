using System.Buffers.Binary;
using System.Text.Json;
using Xunit;

namespace Pmvni.Imoveis.Testes;

public sealed class ConsultaTerritorialEImagemTestes : IDisposable
{
    readonly string pasta = BaseFicticia.Criar();
    public void Dispose() => Directory.Delete(pasta, true);

    [Fact]
    public void Consulta_pondera_bci_endereco_e_geometria_e_nao_divulga_pessoa()
    {
        var entrada = Path.Combine(pasta, "entrada.json");
        var saida = Path.Combine(pasta, "resultado.json");
        File.WriteAllText(entrada, JsonSerializer.Serialize(new
        {
            pessoas = new[] { new { nome = "FULANO DE TAL EXEMPLO" } },
            bcis = new[] { new { inscricao = BaseFicticia.Lote4, inscricaoReduzida = "4.321", areaTerreno = 1200,
                endereco = new { logradouro = "DAS ACÁCIAS", numero = "120", bairro = "CENTRO" } } }
        }));
        using var erros = new StringWriter();
        string[] args = [ConsultaParaAnalise.Comando, pasta, entrada, saida];
        Assert.Equal(0, ConsultaParaAnalise.Executar(args, erros));
        var texto = File.ReadAllText(saida);
        using var resultado = JsonDocument.Parse(texto);
        var primeiro = resultado.RootElement.GetProperty("candidatos")[0];
        Assert.Equal(BaseFicticia.Lote4, primeiro.GetProperty("inscricao").GetString());
        var chaves = primeiro.GetProperty("chaves");
        foreach (var chave in new[] { "inscricao", "bci", "nome", "endereco", "bairro", "geometria" })
            Assert.True(chaves.GetProperty(chave).GetBoolean(), chave);
        Assert.Equal(10, primeiro.GetProperty("distanciaDaVia").GetDouble());
        Assert.DoesNotContain("FULANO", texto);
        Assert.Equal(1, ConsultaParaAnalise.Executar(args, erros));
        Assert.Equal(texto, File.ReadAllText(saida));
        Assert.Equal(2, ConsultaParaAnalise.Executar([], erros));
    }

    [Fact]
    public void Rasteriza_vista_na_dimensao_do_svg_e_preserva_png_quando_entrada_e_invalida()
    {
        if (!OperatingSystem.IsWindows()) return;
        var svg = Path.Combine(pasta, "vista.svg");
        var png = Path.Combine(pasta, "vista.png");
        File.WriteAllText(svg, """<svg xmlns="http://www.w3.org/2000/svg" width="42" height="17"><rect width="42" height="17" fill="red"/></svg>""");
        MapaParaAnalise.RasterizarVista(svg, png);
        var bytes = File.ReadAllBytes(png);
        Assert.Equal(42, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4)));
        Assert.Equal(17, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4)));
        Assert.Throws<InvalidDataException>(() => MapaParaAnalise.RasterizarVista(svg, svg));
        File.WriteAllText(svg, """<svg xmlns="http://www.w3.org/2000/svg" width="8193" height="17"/>""");
        Assert.Throws<InvalidDataException>(() => MapaParaAnalise.RasterizarVista(svg, png));
        Assert.Equal(bytes, File.ReadAllBytes(png));
    }

    [Fact]
    public void Relatorio_da_via_distingue_placa_cicloviaria_e_ponto_de_onibus()
    {
        var html = RelatorioHtml.GerarVia("Rua das Acácias", "mapa", [
            new("Sinalização viária", "4", new() { ["Placa"] = "Circulação de bicicletas", ["Código cadastrado"] = "R-34" }),
            new("Ponto de ônibus", "5", new() { ["Abrigo?"] = "Coberto" })], null);
        Assert.Contains("Placa cicloviária R-34", html);
        Assert.Contains("Circulação de bicicletas", html);
        Assert.Contains("Ponto de ônibus · ID 5", html);
        Assert.Contains("Abrigo: Coberto", html);
        var semTrecho = RelatorioHtml.GerarVia("Travessa", "mapa", [], null);
        Assert.Contains("Sem correspondência espacial para o trecho.", semTrecho);
        using var erros = new StringWriter();
        Assert.Equal(2, MapaParaAnalise.Executar([], erros));
        Assert.Contains(MapaParaAnalise.Comando, erros.ToString());
    }
}
