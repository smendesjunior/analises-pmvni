using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Imprimir (2026-11-17): quando o comando fica habilitado em cada módulo e, quando não fica, o motivo da dica.</summary>
public class ComandosImpressaoTestes
{
    [Fact]
    public void avisos_de_pdf_distinguem_anexo_impressao_e_exportacao()
    {
        Assert.Equal("Exportar com avisos?", DestinoPdfRelatorio.Arquivo.Pergunta);
        Assert.Equal("Imprimir com avisos?", DestinoPdfRelatorio.Impressao.Pergunta);
        var anexo = DestinoPdfRelatorio.Anexo;
        Assert.Equal("Anexar com avisos?", anexo.Pergunta);
        Assert.Equal("Anexar", anexo.Acao);
        Assert.All(new[] { anexo.Recusa, anexo.Cancelamento, anexo.Bloqueio, anexo.Falha, anexo.Notificacao },
            texto => Assert.Contains("anex", texto, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(@"C:\p\PROJETO\planta.pdf", ModoImpressao.Visualizador)]
    [InlineData(@"C:\p\foto.JPG", ModoImpressao.Visualizador)]
    [InlineData(@"C:\p\foto.png", ModoImpressao.Visualizador)]
    [InlineData(@"C:\p\leia.txt", ModoImpressao.Visualizador)]
    [InlineData(@"C:\p\DESPACHO.docx", ModoImpressao.ProgramaDoWindows)]
    [InlineData(@"C:\p\quadro.xlsx", ModoImpressao.ProgramaDoWindows)]
    [InlineData(@"C:\p\scan.tif", ModoImpressao.ProgramaDoWindows)]
    [InlineData(@"C:\p\planta.dwg", ModoImpressao.Nenhum)]
    [InlineData(@"C:\p\anexos.zip", ModoImpressao.Nenhum)]
    [InlineData(@"C:\p\pagina.html", ModoImpressao.Nenhum)]
    [InlineData(@"C:\p\programa.exe", ModoImpressao.Nenhum)]
    [InlineData(@"C:\p\sem_extensao", ModoImpressao.Nenhum)]
    [InlineData("", ModoImpressao.Nenhum)]
    [InlineData(null, ModoImpressao.Nenhum)]
    public void modo_pela_extensao(string? caminho, ModoImpressao esperado) =>
        Assert.Equal(esperado, ComandosImpressao.ModoDoArquivo(caminho));

    [Theory]
    [InlineData(".doc", true)]
    [InlineData(".docx", true)]
    [InlineData(".xls", true)]
    [InlineData(".xlsx", true)]
    [InlineData(".rtf", false)]
    [InlineData(".odt", false)]
    [InlineData(".ods", false)]
    [InlineData(".ppt", false)]
    [InlineData(".pptx", false)]
    [InlineData(".odp", false)]
    [InlineData(".TIF", false)]
    [InlineData(".tiff", false)]
    public void formato_habilitado_para_imprimir_no_windows_preserva_a_regra_de_abertura(string extensao, bool abre)
    {
        using var pasta = Ambiente.PastaDeTeste("impressao-windows");
        var caminho = Path.Combine(pasta, "documento" + extensao);
        File.WriteAllText(caminho, "Fictício");
        Assert.Equal(ModoImpressao.ProgramaDoWindows, ComandosImpressao.ModoDoArquivo(caminho));
        Assert.Null(ComandosImpressao.MotivoProcessos(TipoLinhaDetalhe.Arquivo, caminho));
        Assert.True(AbrirExterno.PermitidoParaImpressaoWindows(caminho, out var motivo), motivo);
        Assert.Null(motivo);
        Assert.Equal(abre, AbrirExterno.Permitido(caminho, out _));
    }

    [Fact]
    public void impressao_no_windows_recusa_outros_formatos_pastas_fluxos_e_arquivos_ausentes()
    {
        using var pasta = Ambiente.PastaDeTeste("impressao-recusas");
        foreach (var nome in new[] { "texto.txt", "planta.pdf", "planta.dwg", "x.tif.lnk", "x.url", "x.exe", "x.cmd", "x.ps1", "x.docm" })
        {
            var caminho = Path.Combine(pasta, nome);
            File.WriteAllText(caminho, "Fictício");
            Assert.False(AbrirExterno.PermitidoParaImpressaoWindows(caminho, out var tipo));
            Assert.Contains("tipo de arquivo", tipo);
        }
        var diretorio = Directory.CreateDirectory(Path.Combine(pasta, "pasta.tif"));
        Assert.False(AbrirExterno.PermitidoParaImpressaoWindows(diretorio.FullName, out var motivo));
        Assert.Contains("Pastas", motivo);
        Assert.False(AbrirExterno.PermitidoParaImpressaoWindows(Path.Combine(pasta, "texto.txt:fluxo.odt"), out motivo));
        Assert.Contains("caracteres", motivo);
        Assert.False(AbrirExterno.PermitidoParaImpressaoWindows(Path.Combine(pasta, "ausente.tif"), out motivo));
        Assert.Contains("não foi encontrado", motivo);
        Assert.DoesNotContain("Abrir arquivo", ComandosImpressao.TipoSemImpressao);
    }

    [Fact]
    public void impressao_no_windows_recusa_link_simbolico_quando_o_sistema_deixa_criar()
    {
        using var pasta = Ambiente.PastaDeTeste("impressao-link");
        var arquivo = Path.Combine(pasta, "original.tif");
        var link = Path.Combine(pasta, "link.tif");
        File.WriteAllText(arquivo, "Fictício");
        try { File.CreateSymbolicLink(link, arquivo); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        Assert.False(AbrirExterno.PermitidoParaImpressaoWindows(link, out var motivo));
        Assert.Contains("Links", motivo);
    }

    [Fact]
    public void relatorio_imprime_quando_exporta()
    {
        Assert.Null(ComandosImpressao.MotivoRelatorio(pronto: true, temRelatorio: true, novoRelatorioAberto: false, podeExportar: true, null));
        Assert.Equal(ComandosImpressao.SemRelatorio, ComandosImpressao.MotivoRelatorio(true, false, false, false, null));
        Assert.Equal(ComandosImpressao.Ocupado, ComandosImpressao.MotivoRelatorio(false, false, false, false, null));
        Assert.Equal(ComandosImpressao.NovoRelatorioAberto, ComandosImpressao.MotivoRelatorio(true, true, true, true, null));
        // Bloqueada a exportação, bloqueada a impressão (o PDF é o mesmo), com o motivo dela.
        var desatualizada = ComandosImpressao.MotivoRelatorio(true, true, false, false, "o relatório mudou.");
        Assert.NotNull(desatualizada);
        Assert.Contains("o relatório mudou.", desatualizada);
        Assert.Contains("Conferência", ComandosImpressao.MotivoRelatorio(true, true, false, false, null));
    }

    [Fact]
    public void legislacao_e_sites()
    {
        Assert.Null(ComandosImpressao.MotivoLegislacao(true));
        Assert.Equal(ComandosImpressao.SemLei, ComandosImpressao.MotivoLegislacao(false));
        Assert.Null(ComandosImpressao.MotivoSite(true));
        Assert.Equal(ComandosImpressao.SemSite, ComandosImpressao.MotivoSite(false));
    }

    [Fact]
    public void processos_pelo_arquivo_escolhido()
    {
        Assert.Equal(ComandosImpressao.SemArquivo, ComandosImpressao.MotivoProcessos(null, null));
        Assert.Equal(ComandosImpressao.SemArquivo, ComandosImpressao.MotivoProcessos(TipoLinhaDetalhe.Titulo, @"C:\p"));
        Assert.Equal(ComandosImpressao.RelatorioNaLista, ComandosImpressao.MotivoProcessos(TipoLinhaDetalhe.Relatorio, @"C:\p\r.rpmvni"));
        Assert.Equal(ComandosImpressao.RelatorioNaLista, ComandosImpressao.MotivoProcessos(TipoLinhaDetalhe.Analise, @"C:\p\dados.json"));
        Assert.Null(ComandosImpressao.MotivoProcessos(TipoLinhaDetalhe.Arquivo, @"C:\p\planta.pdf"));
        Assert.Null(ComandosImpressao.MotivoProcessos(TipoLinhaDetalhe.ArquivoDeDespacho, @"C:\p\DESPACHO.docx"));
        Assert.Equal(ComandosImpressao.TipoSemImpressao, ComandosImpressao.MotivoProcessos(TipoLinhaDetalhe.Arquivo, @"C:\p\planta.dwg"));
    }

    [Fact]
    public void despachos_pelo_pdf()
    {
        Assert.Null(ComandosImpressao.MotivoDespachos(compondo: false, @"C:\p\DESPACHO.pdf"));
        Assert.Equal(ComandosImpressao.SemDespacho, ComandosImpressao.MotivoDespachos(false, null));
        Assert.Equal(ComandosImpressao.SemDespacho, ComandosImpressao.MotivoDespachos(false, " "));
        Assert.Equal(ComandosImpressao.DespachoEmEdicao, ComandosImpressao.MotivoDespachos(true, @"C:\p\DESPACHO.pdf"));
    }

    [Fact]
    public void todo_motivo_e_uma_frase()
    {
        foreach (var m in new[]
        {
            ComandosImpressao.SemRelatorio, ComandosImpressao.Ocupado, ComandosImpressao.NovoRelatorioAberto, ComandosImpressao.SemLei,
            ComandosImpressao.SemSite, ComandosImpressao.SemArquivo, ComandosImpressao.RelatorioNaLista, ComandosImpressao.TipoSemImpressao,
            ComandosImpressao.SemDespacho, ComandosImpressao.DespachoEmEdicao,
        })
        {
            Assert.True(char.IsUpper(m[0]), m);
            Assert.EndsWith(".", m);
        }
    }
}
