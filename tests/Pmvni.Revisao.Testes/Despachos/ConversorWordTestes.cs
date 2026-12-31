using Xunit;
using Xunit.Abstractions;

namespace Pmvni.Revisao.Testes.DespachosTestes;

/// <summary>Só roda com <c>PMVNI_TESTES_WORD=1</c> e com o Word instalado: converte um modelo de despacho do kit com o Word real.</summary>
public sealed class FatoComWordAttribute : FactAttribute
{
    public FatoComWordAttribute()
    {
        if (Environment.GetEnvironmentVariable("PMVNI_TESTES_WORD") != "1") Skip = "Defina PMVNI_TESTES_WORD=1 para converter com o Word real.";
        else if (!ConversorWord.Instalado) Skip = "Word não encontrado neste computador.";
    }
}

public sealed class ConversorWordTestes(ITestOutputHelper saida)
{
    [Theory]
    [InlineData(12, 12, "WINWORD", true)]
    [InlineData(12, 13, "WINWORD", false)] // o usuário abriu outra janela em paralelo
    [InlineData(11, 11, "WINWORD", false)] // já estava aberto
    [InlineData(0, 0, "WINWORD", false)]
    [InlineData(12, 12, "outro", false)]
    public void So_pode_encerrar_o_Word_novo_dono_da_janela_da_copia(int dono, int pid, string nome, bool esperado)
    {
        Assert.Equal(esperado, ConversorWord.DaConversao(dono, pid, nome, new HashSet<int> { 11 }));
    }

    [Fact]
    public void Cancelamento_previo_nao_inicia_nenhum_conversor()
    {
        var principal = ConversorFalso.Com([1]);
        var reserva = ConversorFalso.Com([2]);
        var ct = new CancellationToken(canceled: true);
        IConversorPdf[] conversores = [new ConversorPreferido(principal, reserva), new ConversorWord(), new ConversorLibreOffice(null)];
        foreach (var conversor in conversores)
            Assert.Throws<OperationCanceledException>(() => conversor.Converter("a.docx", "t", ct));
        Assert.Equal(0, principal.Chamadas);
        Assert.Equal(0, reserva.Chamadas);
    }

    [Fact]
    public void Cancelamento_durante_falha_do_Word_nao_inicia_reserva()
    {
        using var parar = new CancellationTokenSource();
        var principal = new ConversorFalso(_ =>
        {
            parar.Cancel();
            return new ResultadoConversao(null, "CONVERSAO_FALHOU", "Word encerrado");
        });
        var reserva = ConversorFalso.Com([2]);
        var preferido = new ConversorPreferido(principal, reserva);
        Assert.Throws<OperationCanceledException>(() => preferido.Converter("a.docx", "t", parar.Token));
        Assert.Equal(1, principal.Chamadas);
        Assert.Equal(0, reserva.Chamadas);
        Assert.Null(preferido.Usado);
    }

    [Fact]
    public void Cancelamento_descarta_resultado_tardio_da_reserva()
    {
        using var parar = new CancellationTokenSource();
        var reserva = new ConversorFalso(_ =>
        {
            parar.Cancel();
            return new ResultadoConversao([2], null, null);
        });
        var preferido = new ConversorPreferido(new ConversorAusente(), reserva);
        Assert.Throws<OperationCanceledException>(() => preferido.Converter("a.docx", "t", parar.Token));
        Assert.Null(preferido.Usado);
    }

    [FatoComWord]
    public void Word_preserva_a_pasta_anterior_se_o_documento_nao_estiver_disponivel()
    {
        using var pasta = Ambiente.PastaDeTeste("trabalho-word");
        var outra = Directory.CreateDirectory(Path.Combine(pasta, "conv-word")).FullName;
        var arquivo = Path.Combine(outra, "copia.docx");
        File.WriteAllText(arquivo, "manter");
        Assert.Throws<FileNotFoundException>(() => new ConversorWord().Converter(
            Path.Combine(pasta, "ausente.docx"), pasta, CancellationToken.None));
        Assert.Equal("manter", File.ReadAllText(arquivo));
        Assert.Single(Directory.GetDirectories(pasta));
    }

    [FatoComWord]
    public void Word_reserva_o_selo_abaixo_da_data_ou_do_cabecalho_da_folha_seguinte()
    {
        var modelo = PreenchimentoDocxTestes.Modelo(TipoDespacho.Correcao);
        foreach (var exigencias in new[] { 1, 6 })
        {
            using var pasta = Ambiente.PastaDeTeste("word-assinatura");
            var docx = PreenchimentoDocx.Preencher(modelo, PreenchimentoDocxTestes.Final(TipoDespacho.Correcao, exigencias));
            var caminho = Path.Combine(pasta, "despacho.docx");
            File.WriteAllBytes(caminho, docx);
            var r = new ConversorWord().Converter(caminho, pasta, CancellationToken.None);
            Assert.True(r.Pdf != null, r.Detalhe);
            var local = AssinaturaPdf.Localizar(r.Pdf);
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(r.Pdf);
            var pagina = pdf.GetPage(local.Pagina + 1);
            var topo = local.YPt + local.AlturaPt;
            var distancia = pagina.Height - topo - LayoutDespacho.Ler(docx).FimDoCabecalhoPt;
            saida.WriteLine($"{exigencias} exigências, selo na folha {pagina.Number}, folga do cabeçalho {distancia:F1} pt");
            Assert.Equal(exigencias == 1 ? 1 : 2, pagina.Number);
            Assert.Equal(pdf.NumberOfPages, pagina.Number);
            Assert.Contains(pdf.GetPage(1).GetWords(), p => p.Text == "Imigrante/ES,");
            Assert.Contains(pagina.GetWords(), p => p.Text == "MATRÍCULA");
            Assert.True(distancia >= LayoutDespacho.FolgaCabecalhoPt);
            Assert.Equal(local.LarguraPt * AssinaturaPdf.AlturaPorLargura, local.AlturaPt, 3);
            Assert.DoesNotContain(pagina.GetWords(), p => p.BoundingBox.Right > local.XPt &&
                p.BoundingBox.Left < local.XPt + local.LarguraPt && p.BoundingBox.Top > local.YPt && p.BoundingBox.Bottom < topo + 2);
        }
    }

    [FatoComWord]
    public void Word_converte_o_modelo_do_kit_em_PDF_com_Verdana()
    {
        var origem = Environment.GetEnvironmentVariable("PMVNI_TESTES_WORD_DOCX");
        if (string.IsNullOrWhiteSpace(origem))
            origem = RegistroModelos.Ler(Ambiente.ExigirKit()).Modelos.Single(m => m.Tipo == TipoDespacho.Correcao).Caminho;
        var pasta = Path.Combine(Path.GetTempPath(), "pmvni-word-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(pasta);
        try
        {
            var docx = Path.Combine(pasta, "modelo.docx");
            File.Copy(origem, docx);
            var r = new ConversorWord().Converter(docx, pasta, CancellationToken.None);
            saida.WriteLine(r.Motivo + " " + r.Detalhe);
            Assert.NotNull(r.Pdf);
            var fontes = Pmvni.Composicao.InfoPdf.Fontes(r.Pdf!);
            saida.WriteLine(string.Join(", ", fontes));
            Assert.Contains(fontes, f => f.StartsWith("Verdana", StringComparison.Ordinal));
                    }
        finally { Directory.Delete(pasta, true); }
    }

    [FatoComWord]
    public void Word_converte_todos_os_cinco_modelos_do_kit_em_PDF_com_Verdana_sem_alterar_originais()
    {
        var pastaDespacho = Path.Combine(Ambiente.ExigirKit(), "02 - MODELOS DE DOCUMENTOS", "DESPACHO");
        var modelos = Directory.GetFiles(pastaDespacho, "*.docx")
            .Where(f => !Path.GetFileName(f).StartsWith("~$", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(5, modelos.Length);
        var pasta = Path.Combine(Path.GetTempPath(), "pmvni-word5-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(pasta);
        try
        {
            var conversor = new ConversorWord();
            for (int i = 0; i < modelos.Length; i++)
            {
                var caminho = modelos[i];
                var nome = Path.GetFileName(caminho);
                var shaAntes = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(caminho));
                var sub = Directory.CreateDirectory(Path.Combine(pasta, $"m{i + 1}")).FullName;
                var copia = Path.Combine(sub, nome);
                File.Copy(caminho, copia);
                var r = conversor.Converter(copia, sub, CancellationToken.None);
                Assert.True(r.Pdf is { Length: > 1000 }, $"{nome}: {r.Motivo} {r.Detalhe}");
                Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(r.Pdf!, 0, 5));
                var info = Pmvni.Composicao.InfoPdf.Ler(r.Pdf!);
                Assert.True(info.Paginas >= 1, $"PDF sem páginas para {nome}");
                var fontes = Pmvni.Composicao.InfoPdf.Fontes(r.Pdf!);
                Assert.Contains(fontes, f => f.StartsWith("Verdana", StringComparison.Ordinal));
                var shaDepois = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(caminho));
                Assert.Equal(shaAntes, shaDepois);
                saida.WriteLine($"{i + 1}/5 | {nome} | SHA256={Convert.ToHexString(shaDepois)} | {r.Pdf!.Length} bytes | {info.Paginas} p. | {string.Join(", ", fontes)}");
            }
        }
        finally { Directory.Delete(pasta, true); }
    }

    [Fact]
    public void Preferido_cai_para_a_reserva_quando_o_principal_falha()
    {
        var principal = new ConversorFalso(_ => new ResultadoConversao(null, "CONVERSAO_FALHOU", "Word: x"));
        var reserva = new ConversorFalso(_ => new ResultadoConversao([1], null, null));
        var preferido = new ConversorPreferido(principal, reserva);
        var r = preferido.Converter("a.docx", "t", CancellationToken.None);
        Assert.NotNull(r.Pdf);
        Assert.Same(reserva, preferido.Usado);
    }

    [Fact]
    public void Preferido_cai_para_a_reserva_quando_o_principal_lanca_excecao()
    {
        var principal = new ConversorFalso(_ => throw new InvalidOperationException("COM quebrado"));
        var reserva = new ConversorFalso(_ => new ResultadoConversao([1], null, null));
        var preferido = new ConversorPreferido(principal, reserva);
        Assert.NotNull(preferido.Converter("a.docx", "t", CancellationToken.None).Pdf);
        Assert.Same(reserva, preferido.Usado);
    }

    [Fact]
    public void Preferido_confere_o_nome_da_fonte_antes_de_escolher_o_PDF()
    {
        var falso = PdfFicticio.Criar(1, "BAAAAA+VerdanaFalsa");
        var verdadeiro = PdfFicticio.Criar(1, "CAAAAA+Verdana-BoldItalic");
        var principal = new ConversorFalso(_ => new ResultadoConversao(falso, null, null));
        var reserva = new ConversorFalso(_ => new ResultadoConversao(verdadeiro, null, null));
        var preferido = new ConversorPreferido(principal, reserva);
        Assert.Equal(verdadeiro, preferido.Converter("a.docx", "t", CancellationToken.None).Pdf);
        Assert.Same(reserva, preferido.Usado);
        var invertido = new ConversorPreferido(reserva, principal);
        Assert.Equal(verdadeiro, invertido.Converter("a.docx", "t", CancellationToken.None).Pdf);
        Assert.Same(reserva, invertido.Usado);
    }

    [Fact]
    public void Preferido_tenta_a_reserva_quando_o_PDF_do_principal_nao_vale()
    {
        // O "PDF" do Word não abre (ou sairia sem Verdana): o LibreOffice tenta e o PDF dele é o que segue.
        var principal = new ConversorFalso(_ => new ResultadoConversao([1, 2, 3], null, null));
        var reserva = new ConversorFalso(_ => new ResultadoConversao([9], null, null));
        var preferido = new ConversorPreferido(principal, reserva);
        Assert.Equal(new byte[] { 9 }, preferido.Converter("a.docx", "t", CancellationToken.None).Pdf);
        Assert.Same(reserva, preferido.Usado);
    }

    [Fact]
    public void Preferido_fica_com_o_PDF_do_principal_se_a_reserva_tambem_falha()
    {
        var principal = new ConversorFalso(_ => new ResultadoConversao([1, 2, 3], null, null));
        var reserva = new ConversorFalso(_ => new ResultadoConversao(null, "CONVERSAO_FALHOU", "x"));
        var preferido = new ConversorPreferido(principal, reserva);
        Assert.Equal(new byte[] { 1, 2, 3 }, preferido.Converter("a.docx", "t", CancellationToken.None).Pdf);
        Assert.Same(principal, preferido.Usado);
    }

    [Fact]
    public void Preferido_sem_reserva_diz_que_o_LibreOffice_falta()
    {
        var principal = new ConversorFalso(_ => new ResultadoConversao(null, "CONVERSAO_FALHOU", "Word: x"));
        var reserva = new ConversorLibreOffice(null);
        var r = new ConversorPreferido(principal, reserva).Converter("a.docx", "t", CancellationToken.None);
        Assert.Null(r.Pdf);
        Assert.Contains("LibreOffice não instalado", r.Detalhe);
    }

    [Fact]
    public void Preferido_conta_as_duas_falhas()
    {
        var principal = new ConversorFalso(_ => new ResultadoConversao(null, "TEMPO_ESGOTADO", "tempo esgotado no Word"));
        var reserva = new ConversorFalso(_ => new ResultadoConversao(null, "CONVERSAO_FALHOU", "soffice saiu com 1"));
        var r = new ConversorPreferido(principal, reserva).Converter("a.docx", "t", CancellationToken.None);
        Assert.Null(r.Pdf);
        Assert.Contains("tempo esgotado no Word", r.Detalhe);
        Assert.Contains("LibreOffice: soffice saiu com 1", r.Detalhe);
    }
}


