using System.Xml.Linq;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class RaiosDoMotorTestes
{
    [Theory]
    [InlineData(24)]
    [InlineData(30)]
    [InlineData(36)]
    [InlineData(48)]
    public void filete_suaviza_o_recorte_fisico_inclusive_sobre_o_botao_fechar(int raio)
    {
        Assert.Equal(1, ContornoDaJanela.Cobertura(-.5));
        for (int linha = 0; linha < raio; linha++)
        {
            int inicio = ContornoDaJanela.RecuoDaLinha(linha, raio);
            double y = raio - linha - .5;
            for (int coluna = inicio - 1; coluna <= inicio + 1; coluna++)
            {
                double x = Math.Max(0, raio - coluna - .5);
                double distancia = Math.Sqrt(x * x + y * y) - raio;
                // Um canal preto no botão e branco no contorno expõe o serrilhado:
                // nenhuma descontinuidade pode surgir ao cruzar a região do Windows.
                double canal = coluna < inicio ? 1 : ContornoDaJanela.Cobertura(distancia);
                Assert.Equal(Math.Clamp(distancia + 1.5, 0, 1), canal, 8);
                if (coluna < inicio)
                    Assert.Equal(Math.Clamp(.5 - distancia, 0, 1), ContornoDaJanela.Cobertura(distancia), 8);
            }
        }
    }

    [Theory]
    [InlineData("FormularioComparativo", "PmvniRaioCartaoComparativo", 2)]
    [InlineData("PaginaAlvaras", "PmvniRaioBarraBusca", 1)]
    public void acoes_de_rodape_e_pesquisa_descontam_o_recuo_e_a_borda_do_painel(
        string pagina, string chave, int quantidade)
    {
        var app = Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement Recurso(string arquivo, string nome) => XDocument.Load(Path.Combine(app, arquivo))
            .Root!.Elements().Single(e => (string?)e.Attribute(x + "Key") == nome);
        var interno = (int)Recurso("Interface/FormasDoMotor.xaml", "PmvniRaioBotaoPadrao");
        var raios = Recurso("Interface/Motor.xaml", chave).Value.Split(',').Select(int.Parse).ToArray();
        var paineis = XDocument.Load(Path.Combine(app, "Paginas", pagina + ".xaml")).Descendants()
            .Where(e => (string?)e.Attribute("CornerRadius") == $"{{StaticResource {chave}}}").ToList();
        Assert.Equal(quantidade, paineis.Count);
        foreach (var painel in paineis)
        {
            int ResolverBorda(string? nomeEstilo)
            {
                if (nomeEstilo is null) return 0;
                var dicionarios = new[] { "Estilos.xaml", "Interface/Motor.xaml" }
                    .SelectMany(a => XDocument.Load(Path.Combine(app, a)).Root!.Elements())
                    .Where(e => e.Attribute(x + "Key") is not null)
                    .ToDictionary(e => e.Attribute(x + "Key")!.Value);
                var atual = dicionarios[nomeEstilo];
                while (true)
                {
                    var setter = atual.Elements().SingleOrDefault(e => (string?)e.Attribute("Property") == "BorderThickness");
                    if (setter is not null)
                    {
                        var valor = setter.Attribute("Value")!.Value;
                        if (valor.StartsWith("{StaticResource ", StringComparison.Ordinal))
                            valor = dicionarios[valor[16..^1]].Value;
                        return int.Parse(valor);
                    }
                    var origem = (string?)atual.Attribute("BasedOn");
                    if (origem is null || !origem.StartsWith("{StaticResource ", StringComparison.Ordinal)) return 0;
                    atual = dicionarios[origem[16..^1]];
                }
            }
            var borda = ResolverBorda(painel.Attribute("Style")?.Value.Split(' ')[1].TrimEnd('}'));
            var esperado = GeometriaDoMotor.RaioExterno(interno, (int)painel.Attribute("Padding")!, borda);
            Assert.Equal(esperado, raios[^1]);
            if (raios.Length == 4) Assert.Equal(esperado, raios[2]);
        }
    }

    [Theory]
    [InlineData(16, 4, 1, 21)]
    [InlineData(20, 0, 1, 21)]
    [InlineData(14, 3, 1, 18)]
    [InlineData(16, 8, 0, 24)]
    [InlineData(13.5, 2.5, 1, 17)]
    public void raio_e_recuo_descontam_a_borda_uma_vez(double interno, double recuo, double borda, double externo)
    {
        Assert.Equal(externo, GeometriaDoMotor.RaioExterno(interno, recuo, borda));
        Assert.Equal(interno, GeometriaDoMotor.RaioInterno(externo, recuo, borda));
        Assert.Equal(recuo, GeometriaDoMotor.Recuo(externo, interno, borda));
    }

    [Fact]
    public void raios_e_recuos_nao_ficam_negativos_quando_o_arco_externo_e_pequeno()
    {
        Assert.Equal(0, GeometriaDoMotor.RaioInterno(3, 4, 1));
        Assert.Equal(0, GeometriaDoMotor.Recuo(3, 4, 1));
    }

    [Theory]
    [InlineData(32, 16, 20)]
    [InlineData(32.8, 16.4, 20.4)]
    [InlineData(33, 16.5, 20.5)]
    [InlineData(34, 17, 21)]
    [InlineData(35, 17.5, 21.5)]
    [InlineData(36, 18, 22)]
    public void trilho_com_e_sem_rotulos_conserva_o_centro_ao_compactar(double altura, double item, double vidro)
    {
        foreach (var largura in new[] { 36, 212 })
        {
            var raio = MedidasDaPilula.Raio(largura, altura, 18);
            Assert.Equal(item, raio, 6);
            Assert.Equal(vidro, GeometriaDoMotor.RaioExterno(raio, 12 - 8, 0), 6);
        }
    }

    [Fact]
    public void botao_reduzido_usa_raio_da_menor_dimensao()
    {
        var pasta = Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App", "Interface");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement Recurso(string arquivo, string chave) => XDocument.Load(Path.Combine(pasta, arquivo))
            .Root!.Elements().Single(e => (string?)e.Attribute(x + "Key") == chave);
        var estilo = Recurso("Variantes.xaml", "PmvniVarComandoCartao");
        string Valor(string propriedade) => estilo.Elements().Single(e => (string?)e.Attribute("Property") == propriedade)
            .Attribute("Value")!.Value;
        var chave = Valor("CornerRadius").Split(' ')[1].TrimEnd('}');
        var raio = (double)Recurso("FormasDoMotor.xaml", chave);
        Assert.Equal(int.Parse(Valor("Height")) / 2d, raio);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2)]
    public void arco_do_botao_acompanha_a_circunferencia_sem_degrau_na_tangente(double escala)
    {
        var arco = GeometriaDoMotor.ArcoDoBotao;
        Assert.Equal((1d, 0d), arco[0]);
        Assert.Equal(0, arco[^1].X, 12);
        Assert.Equal(1, arco[^1].Y, 12);
        for (int i = 1; i < arco.Length; i++)
        {
            var (x, y) = arco[i];
            var (u, v) = arco[i - 1];
            Assert.True(x < u && y > v);
            Assert.Equal(1, x * x + y * y, 12);
            // A maior distância ao círculo ocorre no meio de cada segmento.
            var distancia = 1 - Math.Sqrt((x + u) * (x + u) + (y + v) * (y + v)) / 2;
            Assert.InRange(distancia * 16 * escala, 0, .01);
        }
    }

    [Fact]
    public void alinhamento_cores_e_mais_formatos_usam_o_diametro_inteiro_do_motor()
    {
        var pasta = Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App");
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement Recurso(string arquivo, string chave) => XDocument.Load(Path.Combine(pasta, "Interface", arquivo))
            .Root!.Elements().Single(e => (string?)e.Attribute(x + "Key") == chave);
        var altura = (double)Recurso("Motor.xaml", "PmvniAlturaControle");
        Assert.Equal(altura / 2, (double)Recurso("FormasDoMotor.xaml", "PmvniRaioBotaoPadrao"));
        foreach (var nome in new[] { "PmvniVarEfeitoDeTexto", "PmvniVarAcaoDiscreta" })
        {
            var estilo = Recurso("Variantes.xaml", nome);
            foreach (var medida in new[] { "Width", "Height" })
                Assert.Equal("{StaticResource PmvniAlturaControle}", estilo.Elements().Single(e =>
                    (string?)e.Attribute("Property") == medida).Attribute("Value")!.Value);
        }
        var painel = Path.Combine(pasta, "Correio", "Composicao", "PainelDeEscrita");
        var mais = XDocument.Load(painel + ".xaml").Descendants().Single(e => (string?)e.Attribute(x + "Name") == "MaisFormato");
        Assert.Null(mais.Attribute("Width"));
        foreach (var arquivo in new[] { ".Formatacao.cs", ".Cores.cs" })
            Assert.DoesNotMatch(@"\bWidth\s*=\s*30\b", File.ReadAllText(painel + arquivo));
    }
}
