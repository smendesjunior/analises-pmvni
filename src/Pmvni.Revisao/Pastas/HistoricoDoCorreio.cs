using System.Globalization;
using System.Text.Json;
using PdfSharp.Drawing;
using PdfSharp.Drawing.Layout;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace Pmvni.Revisao;

public static class HistoricoDoCorreio
{
    /// <summary>Reúne as impressões do Thunderbird em um PDF e reproduz a árvore de pastas nos marcadores.</summary>
    public static int Mesclar(string pasta, JsonElement pastas, Func<bool> cancelado)
    {
        var destino = Path.Combine(pasta, "history.pdf");
        var temporario = destino + ".tmp";
        VerificarCancelamento();
        AssinaturaPdf.PrepararFontes();
        var fonteTitulo = new XFont("Arial", 22, XFontStyleEx.Bold);
        var fonteLegenda = new XFont("Arial", 11);
        using var pdf = new PdfDocument { PageMode = PdfPageMode.UseOutlines };
        pdf.Info.Title = "Histórico de e-mails";
        var marcadores = new List<(PdfOutline Marcador, string Caminho)>();
        var mensagens = new HashSet<int>();

        foreach (var item in pastas.EnumerateArray())
        {
            VerificarCancelamento();
            var nome = item.GetProperty("name").GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(nome)) throw new InvalidDataException("O histórico tem uma pasta sem nome.");
            var pai = item.GetProperty("parent");
            var marcadoresDaPasta = pdf.Outlines;
            var caminho = nome;
            if (pai.ValueKind != JsonValueKind.Null)
            {
                if (!pai.TryGetInt32(out var indice) || indice < 0 || indice >= marcadores.Count)
                    throw new InvalidDataException("A árvore de pastas do e-mail está inválida.");
                var pastaPai = marcadores[indice];
                marcadoresDaPasta = pastaPai.Marcador.Outlines;
                caminho = pastaPai.Caminho + " › " + nome;
            }

            var itens = item.GetProperty("messages");
            var pagina = pdf.AddPage();
            pagina.Size = PdfSharp.PageSize.A4;
            using (var desenho = XGraphics.FromPdfPage(pagina))
            {
                const double margem = 54;
                var largura = pagina.Width.Point - 2 * margem;
                desenho.DrawString("Histórico de e-mails", fonteLegenda, XBrushes.DimGray, new XPoint(margem, 68));
                var texto = new XTextFormatter(desenho);
                texto.DrawString(nome, fonteTitulo, XBrushes.Black, new XRect(margem, 90, largura, 105));
                texto.DrawString(caminho, fonteLegenda, XBrushes.DimGray, new XRect(margem, 215, largura, 83));
                var quantidade = itens.GetArrayLength();
                var contagem = quantidade == 1 ? "1 mensagem nesta pasta" : $"{quantidade:N0} mensagens nesta pasta";
                desenho.DrawString(contagem, fonteLegenda, XBrushes.DimGray, new XPoint(margem, 320));
            }
            marcadores.Add((marcadoresDaPasta.Add(nome, pagina, opened: pai.ValueKind == JsonValueKind.Null), caminho));

            foreach (var mensagem in itens.EnumerateArray())
            {
                VerificarCancelamento();
                if (!mensagem.TryGetInt32(out var id) || id < 0 || !mensagens.Add(id))
                    throw new InvalidDataException("A lista de mensagens para exportação está inválida.");
                var entrada = Path.Combine(pasta, id.ToString(CultureInfo.InvariantCulture) + ".pdf");
                if (new FileInfo(entrada).LinkTarget is not null)
                    throw new InvalidDataException("O arquivo de uma mensagem é um atalho.");
                using var impresso = PdfReader.Open(entrada, PdfDocumentOpenMode.Import);
                if (impresso.PageCount == 0) throw new InvalidDataException("A impressão de uma mensagem não contém páginas.");
                foreach (var folha in impresso.Pages)
                {
                    VerificarCancelamento();
                    pdf.AddPage(folha);
                }
            }
        }

        if (mensagens.Count == 0) throw new InvalidDataException("Não há mensagens para exportar.");
        try
        {
            VerificarCancelamento();
            pdf.Save(temporario);
            VerificarCancelamento();
            File.Move(temporario, destino);
            return mensagens.Count;
        }
        finally
        {
            if (File.Exists(temporario)) File.Delete(temporario);
        }

        void VerificarCancelamento()
        {
            if (cancelado()) throw new OperationCanceledException("Exportação cancelada.");
        }
    }
}
