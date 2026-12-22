using System.Buffers.Binary;
using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class ProvasDoPainelTestes
{
    const string Css = """
        @page { size: A4; margin: 28mm 14mm 15mm 14mm; }
        * { box-sizing: border-box; }
        html, body { margin: 0; padding: 0; background: #fff; }
        /* Uma anotação sobre .dgrid { gap: 8px } não é uma regra. */
        .dgrid { display: grid; grid-template-columns: 1fr 1fr; gap: 12px; }
        .panel { border: 1px solid var(--line); border-radius: 11px; padding: 10px 11px 9px; break-inside: avoid; }
        svg.dg { width: 100%; height: auto; max-height: 54mm; display: block; font-family: Verdana, sans-serif; }
        """;

    static string Modelo(string raiz, string css = Css)
    {
        string pasta = Path.Combine(raiz, "02 - MODELOS DE DOCUMENTOS", "RELATORIO", "MODELO HTML (USADO PELOS PLUGINS)");
        Directory.CreateDirectory(pasta);
        var arquivo = Path.Combine(pasta, "relatorio.css");
        File.WriteAllText(arquivo, css);
        return arquivo;
    }

    static string[] CriarVistas(string pasta, int altura = 400)
    {
        string Svg(int h, string cor) =>
            $"""<svg xmlns="http://www.w3.org/2000/svg" width="1200" height="{h}" viewBox="0 0 1200 {h}"><rect width="1200" height="{h}" fill="{cor}"/><text x="10" y="20" font-family="Arial" font-size="16">Teste de área</text></svg>""";
        return VistasDoGrupo.Rasterizar(pasta, new JsonObject
        {
            ["planta_svg"] = Svg(800,"#123456"), ["volumetria_svg"] = Svg(altura,"#ABCDEF"), ["nota"] = ""
        }, default);
    }

    static (int Largura, int Altura) Medidas(string arquivo)
    {
        var dados = File.ReadAllBytes(arquivo);
        Assert.Equal(0x89504e470d0a1a0aUL, BinaryPrimitives.ReadUInt64BigEndian(dados));
        return (BinaryPrimitives.ReadInt32BigEndian(dados.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(dados.AsSpan(20)));
    }

    [Fact]
    public void ReduzAoEspacoUtilDoModeloMantendoEscalaEOriginaisSemAtestarLeitura()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = Ambiente.PastaDeTeste("painel");
        using var kit = Ambiente.PastaDeTeste("kit-painel");
        Modelo(kit);
        var pngs = CriarVistas(pasta);
        Assert.Equal(2,pngs.Length);
        var anteriores = Directory.GetFiles(pasta).ToDictionary(x => x, File.ReadAllBytes);
        var (arquivos,pedido) = VistasDoGrupo.ProvasDoPainel(kit,pasta,pngs,default);
        Assert.Equal(new[] { Path.Combine(pasta,"planta-teste-impressao.png"),Path.Combine(pasta,"volumetria-teste-impressao.png") },arquivos);
        Assert.Equal((306,204),Medidas(arquivos[0]));
        Assert.Equal((314,105),Medidas(arquivos[1]));
        foreach (var (arquivo,bytes) in anteriores) Assert.Equal(bytes,File.ReadAllBytes(arquivo));
        foreach (var palavra in new[] { "89,4125", "83,0625", "54 mm", "96 dpi", "HTML", "PDF", "Editor", "largura_mm", "legibilidade" })
            Assert.Contains(palavra,pedido);
        Assert.DoesNotContain("aprovada",pedido);
        Assert.DoesNotContain((string)pasta,pedido);
        Assert.Equal(6,Directory.GetFiles(pasta).Length);
        Assert.False(File.Exists(Path.Combine(pasta,"grafica.json")));
    }

    [Fact]
    public void VistaVerticalRespeitaTetoDeAlturaEDensidadeSemEsticar()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = Ambiente.PastaDeTeste("painel-vertical");
        using var kit = Ambiente.PastaDeTeste("kit-vertical");
        Modelo(kit);
        var pngs = CriarVistas(pasta,2400);
        var provas = VistasDoGrupo.ProvasDoPainel(kit,pasta,[pngs[1]],default);
        var arquivo = Assert.Single(provas.Arquivos);
        Assert.Equal((102,204),Medidas(arquivo));
        var png = File.ReadAllBytes(arquivo);
        var inicio = png.AsSpan().IndexOf("pHYs"u8);
        Assert.True(inicio > 0);
        Assert.Equal(1,png[inicio+12]);  // unidade do PNG em metros
        foreach (var deslocamento in new[] { 4,8 })
        {
            int densidade = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(inicio+deslocamento));
            Assert.InRange(densidade * 0.0254,95.9,96.1);
        }
    }

    [Theory]
    [InlineData("A4","A3")]
    [InlineData("28mm 14mm 15mm 14mm","28mm 14mm 15mm 13mm")]
    [InlineData("1fr 1fr","1fr 2fr")]
    [InlineData("gap: 12px","gap: 8px")]
    [InlineData("border: 1px","border: 2px")]
    [InlineData("10px 11px 9px","10px 11px 9px 12px")]
    [InlineData("10px 11px 9px","inválido 11px 9px")]
    [InlineData("54mm","44mm")]
    [InlineData("54mm","44mm /* max-height: 54mm */")]
    [InlineData("max-height: 54mm","max-height: 54mm; max-height: 50mm")]
    [InlineData("display: grid","display: block")]
    [InlineData("width: 100%","width: 80%")]
    [InlineData("border-box","content-box")]
    [InlineData("border-radius: 11px","padding-left: 14px")]
    [InlineData("padding: 0","padding: 4mm")]
    public void NaoInformaLarguraDeModeloDivergenteOuComentado(string atual,string outro)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = Ambiente.PastaDeTeste("painel-css");
        using var kit = Ambiente.PastaDeTeste("kit-css");
        Modelo(kit,Css.Replace(atual,outro));
        var pngs = CriarVistas(pasta);
        var (arquivos,pedido) = VistasDoGrupo.ProvasDoPainel(kit,pasta,pngs,default);
        Assert.Empty(arquivos);
        Assert.DoesNotContain("89,4125",pedido);
        Assert.DoesNotContain("83,0625",pedido);
        Assert.Equal(4,Directory.GetFiles(pasta).Length);
    }

    [Fact]
    public void NaoPresumeLayoutAusenteCondicionalOuSobrescrito()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = Ambiente.PastaDeTeste("painel-css-2");
        using var kit = Ambiente.PastaDeTeste("kit-css-2");
        var pngs = CriarVistas(pasta);
        foreach (var raiz in new string?[] { null, "", "relativa", kit })
            Assert.Empty(VistasDoGrupo.ProvasDoPainel(raiz,pasta,pngs,default).Arquivos);
        foreach (string css in new[] { "", Css + ".panel{padding:0}", Css + "body .dgrid{gap:1px}",
                 Css + "@media print {svg.dg {max-height: 40mm}}", Css + "@page { margin: 0; }",
                 "/*"+ Css.Replace("/*","").Replace("*/","") + "*/", new string(' ',600000)+Css })
        {
            Modelo(kit,css);
            Assert.Empty(VistasDoGrupo.ProvasDoPainel(kit,pasta,pngs,default).Arquivos);
        }
        Modelo(kit,Css.Replace("10px 11px 9px", "10px  11px\n9px 11px"));
        Assert.Equal(2,VistasDoGrupo.ProvasDoPainel(kit,pasta,pngs,default).Arquivos.Length);
    }

    [Fact]
    public void RecusaPngTrocadoComMesmoTamanhoEGeometriaAlteradaSemReutilizarPrevia()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = Ambiente.PastaDeTeste("painel-trocado");
        using var kit = Ambiente.PastaDeTeste("kit-trocado");
        Modelo(kit);
        var pngs = CriarVistas(pasta,800);
        var antes = VistasDoGrupo.ProvasDoPainel(kit,pasta,pngs,default);
        Assert.Equal(2,antes.Arquivos.Length);
        File.Copy(pngs[1],pngs[0],true);
        var soUma = VistasDoGrupo.ProvasDoPainel(kit,pasta,pngs,default);
        Assert.Equal(antes.Arquivos[1],Assert.Single(soUma.Arquivos));
        Assert.DoesNotContain("planta-teste-impressao",soUma.Orientacao);
        var svg = Path.ChangeExtension(pngs[1],".svg");
        File.WriteAllText(svg,File.ReadAllText(svg).Replace("</svg>","<script>erro</script></svg>"));
        Assert.Empty(VistasDoGrupo.ProvasDoPainel(kit,pasta,pngs,default).Arquivos);
        Assert.Equal(6,Directory.GetFiles(pasta).Length);
    }

    [Fact]
    public void ReferenciasSaoAbsolutasNaPastaSemDuplicacaoOuImagemAusente()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = Ambiente.PastaDeTeste("painel-origem");
        using var outra = Ambiente.PastaDeTeste("painel-externa");
        using var kit = Ambiente.PastaDeTeste("kit-origem");
        Modelo(kit);
        var pngs = CriarVistas(pasta);
        var fora = CriarVistas(outra);
        var validos = VistasDoGrupo.ProvasDoPainel(kit,pasta,[pngs[1],pngs[1],fora[0],Path.GetFileName(pngs[0])],default);
        Assert.EndsWith("volumetria-teste-impressao.png",Assert.Single(validos.Arquivos));
        Assert.Equal(4,Directory.GetFiles(outra).Length);
        File.Delete(pngs[0]);
        File.Delete(Path.ChangeExtension(pngs[1],".svg"));
        Assert.Empty(VistasDoGrupo.ProvasDoPainel(kit,pasta,pngs,default).Arquivos);
        Assert.Empty(VistasDoGrupo.ProvasDoPainel(kit,"relativa",pngs,default).Arquivos);
    }

    [Fact]
    public void DestinoRedirecionadoNaoAlteraTerceiros()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pasta = Ambiente.PastaDeTeste("painel-link");
        using var kit = Ambiente.PastaDeTeste("kit-link");
        Modelo(kit);
        var pngs = CriarVistas(pasta);
        var alvo = Path.Combine(kit,"seguro.txt");
        File.WriteAllText(alvo,"Original");
        var link = Path.Combine(pasta,"planta-teste-impressao.png");
        try { File.CreateSymbolicLink(link,alvo); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        try
        {
            var prova = VistasDoGrupo.ProvasDoPainel(kit,pasta,pngs,default);
            Assert.EndsWith("volumetria-teste-impressao.png",Assert.Single(prova.Arquivos));
            Assert.Equal("Original",File.ReadAllText(alvo));
            Assert.NotNull(new FileInfo(link).LinkTarget);
        }
        finally { File.Delete(link); }
    }

    [Fact]
    public void CancelamentoNaoViraFalhaDeLayout() =>
        Assert.Throws<OperationCanceledException>(() => VistasDoGrupo.ProvasDoPainel(null,"",[],new CancellationToken(true)));
}
