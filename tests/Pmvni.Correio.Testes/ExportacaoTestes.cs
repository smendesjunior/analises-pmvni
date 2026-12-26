using MimeKit;

namespace Pmvni.Correio.Testes;

public sealed class ExportacaoTestes
{
    [Fact]
    public async Task A4EmOrdemCronologicaSemIncluirAnexosNemSobrescrever()
    {
        using var temp = new Temporarios();
        var remoto = new ServidorEmMemoria();
        foreach (int dia in new[] { 8, 1, 3 })
        {
            using var m = new MimeMessage { Subject = "Assunto " + dia, Date = new(2026, 12, dia, 10, 12, 0, TimeSpan.Zero),
                Body = new TextPart("plain") { Text = "Corpo " + dia + "\n" + new string('X', 6200) + "\nFim" } };
            await remoto.AnexarAsync("INBOX", m, false, default);
        }
        var destino = Path.Combine(temp.Pasta, "resultado.pdf");
        var cofre = new CofreCorreio(temp.Pasta);
        Assert.Equal(3, await Exportacao.ExportarAsync([remoto], cofre, destino, null, default));
        using (var pdf = UglyToad.PdfPig.PdfDocument.Open(destino))
        {
            Assert.True(pdf.NumberOfPages > 7);
            var texto = string.Concat(pdf.GetPages().Select(p => p.Text));
            Assert.Contains("Corpo 1", texto);
            Assert.True(texto.IndexOf("Corpo 1") < texto.IndexOf("Corpo 3"));
            Assert.True(texto.IndexOf("Corpo 3") < texto.IndexOf("Corpo 8"));
            Assert.Equal(3, texto.Split("Fim").Length - 1);
        }
        var original = await File.ReadAllBytesAsync(destino);
        await Assert.ThrowsAsync<IOException>(() => Exportacao.ExportarAsync([remoto], cofre, destino, null, default));
        Assert.Equal(original, await File.ReadAllBytesAsync(destino));
    }

    [Fact]
    public async Task CancelarDuranteImpressaoNaoPublicaParcial()
    {
        using var temp = new Temporarios();
        using var ct = new CancellationTokenSource();
        using var m = new MimeMessage { Subject = "Entrega", Body = new TextPart("plain") { Text = "Exemplo" } };
        var remoto = new ServidorEmMemoria();
        await remoto.AnexarAsync("INBOX", m, false, default);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Exportacao.ExportarAsync([remoto],
            new(temp.Pasta), Path.Combine(temp.Pasta, "parcial.pdf"), new Cancelador(ct), ct.Token));
        Assert.Empty(Directory.GetFiles(temp.Pasta));
    }
    sealed class Cancelador(CancellationTokenSource cts) : IProgress<ProgressoHistorico>
    {
        public void Report(ProgressoHistorico value) { if (value.Impressas > 0) cts.Cancel(); }
    }

    [Fact]
    public void SomenteUidNovoAvisaSemRepetirDepoisDeReconectar()
    {
        var monitor = new ControleChegadas();
        Assert.Null(monitor.Registrar(new(1, 42, 700)));
        Assert.Null(monitor.Registrar(new(0, 42, 700)));
        Assert.Null(monitor.Registrar(new(null, 0, null, false)));
        Assert.Equal(700u, monitor.Registrar(new(2, 42, 702)));
        Assert.Null(monitor.Registrar(new(2, 42, 702)));
        Assert.Null(monitor.Registrar(new(9, 43, 801)));
        Assert.Equal(801u, monitor.Registrar(new(9, 43, 802)));
    }
}
