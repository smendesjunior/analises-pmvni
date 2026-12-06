using Xunit;
using Xunit.Abstractions;

namespace Pmvni.Revisao.Testes.DespachosTestes;

/// <summary>SÃ³ roda com <c>PMVNI_TESTES_WORD=1</c> e com o Word instalado: converte um modelo de despacho do kit com o Word real.</summary>
public sealed class FatoComWordAttribute : FactAttribute
{
    public FatoComWordAttribute()
    {
        if (Environment.GetEnvironmentVariable("PMVNI_TESTES_WORD") != "1") Skip = "Defina PMVNI_TESTES_WORD=1 para converter com o Word real.";
        else if (!ConversorWord.Instalado) Skip = "Word nÃ£o encontrado neste computador.";
    }
}

public sealed class ConversorWordTestes(ITestOutputHelper saida)
{
    [FatoComWord]
    public void Word_converte_o_modelo_do_kit_em_PDF_com_Verdana()
    {
        var docx = Environment.GetEnvironmentVariable("PMVNI_TESTES_WORD_DOCX")!;
        var pasta = Path.Combine(Path.GetTempPath(), "pmvni-word-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(pasta);
        try
        {
            var r = new ConversorWord().Converter(docx, pasta, CancellationToken.None);
            saida.WriteLine(r.Motivo + " " + r.Detalhe);
            Assert.NotNull(r.Pdf);
            var fontes = Pmvni.Composicao.InfoPdf.Fontes(r.Pdf!);
            saida.WriteLine(string.Join(", ", fontes));
            Assert.Contains(fontes, f => f.StartsWith("Verdana", StringComparison.Ordinal));
                    }
        finally { Directory.Delete(pasta, true); }
    }

    [Fact]
    public void Preferido_cai_para_a_reserva_quando_o_principal_falha()
    {
        var principal = new ConversorFalso(_ => new ResultadoConversao(null, "CONVERSAO_FALHOU", "Word: x"));
        var reserva = new ConversorFalso(_ => new ResultadoConversao([1], null, null));
        var r = new ConversorPreferido(principal, reserva).Converter("a.docx", "t", CancellationToken.None);
        Assert.NotNull(r.Pdf);
    }
}


