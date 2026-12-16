using System.Net;
using System.Text;
using System.Xml.Linq;
using Xunit;

namespace Pmvni.Imoveis.Testes;

public sealed class CotasRelatorioTestes : IDisposable
{
    readonly string pasta = BaseFicticia.Criar();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void alternar_cotas_preserva_o_contorno_e_a_escala_do_lote(bool territorial)
    {
        // Lote de 30 × 40 m, sem rio ou rodovia próximos que forcem a ampliação do recorte.
        var b = BaseQgis.Carregar(pasta);
        var registro = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote6));
        var ficha = FichaVisor.Montar(b, Assert.Single(FichaVisor.IndicesDosLotes(b, registro)))!;
        var analise = b.Analisar(registro);
        string Contorno(bool cotas)
        {
            var html = territorial
                ? RelatorioHtml.GerarLoteSemBci(b, ficha, [], cotas)
                : RelatorioHtml.Gerar(b, analise, null, DateTimeOffset.UnixEpoch, cotas);
            var dados = WebUtility.HtmlDecode(html).Split("data:image/svg+xml;base64,")[1].Split('"')[0];
            var svg = XElement.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(dados)));
            Assert.Equal(cotas, svg.Descendants().Any(e => (string?)e.Attribute("id") == "cotas"));
            var lote = Assert.Single(svg.Elements(), e => e.Name.LocalName == "path" && (string?)e.Attribute("stroke") == "#E22D28");
            return lote.Attribute("d")!.Value;
        }

        Assert.Equal(Contorno(true), Contorno(false));
    }

    public void Dispose() => Directory.Delete(pasta, true);
}
