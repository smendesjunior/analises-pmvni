using PdfSharp.Drawing;
using PdfSharp.Pdf;
using System.Globalization;

namespace Pmvni.Revisao;

public static partial class HistoricoDoCorreio
{
    /// <summary>Imprime somente cabeçalhos e conteúdo da mensagem. Uma mesma fonte é compartilhada
    /// por todas as páginas. O chamador pode descartar cada corpo logo depois de desenhá-lo.</summary>
    public sealed class Impressao : IDisposable
    {
        readonly PdfDocument pdf = new();
        readonly XFont cabecalho, texto, titulo;
        readonly Dictionary<string, PdfOutline> marcadores = new();
        readonly CancellationToken ct;
        int mensagens;

        public Impressao(string nome, CancellationToken ct)
        {
            this.ct = ct;
            AssinaturaPdf.PrepararFontes();
            cabecalho = new XFont("Arial", 10, XFontStyleEx.Bold);
            texto = new XFont("Arial", 11);
            titulo = new XFont("Arial", 16, XFontStyleEx.Bold);
            pdf.Info.Title = nome;
            pdf.Options.CompressContentStreams = true;
        }

        public void Pasta(string id, string? pai, string nome, string caminho)
        {
            ct.ThrowIfCancellationRequested();
            pdf.PageMode = PdfPageMode.UseOutlines;
            var pagina = pdf.AddPage();
            pagina.Size = PdfSharp.PageSize.A4;
            using var g = XGraphics.FromPdfPage(pagina);
            g.DrawString("Histórico de e-mails", cabecalho, XBrushes.DimGray, 48, 64);
            var formatador = new PdfSharp.Drawing.Layout.XTextFormatter(g);
            formatador.DrawString(nome, titulo, XBrushes.Black, new XRect(48, 90, 490, 146));
            formatador.DrawString(caminho, texto, XBrushes.DimGray, new XRect(48, 270, 490, 450));
            var grupo = pai == null ? pdf.Outlines : marcadores[pai].Outlines;
            marcadores.Add(id, grupo.Add(nome, pagina, pai == null));
        }

        public void Mensagem(string assunto, string remetente, string para, string cc, DateTimeOffset data,
            string corpo, string anexos)
        {
            ct.ThrowIfCancellationRequested();
            mensagens++;
            XGraphics? g = null;
            double y = 0;
            try
            {
                NovaPagina();
                Escrever(string.IsNullOrWhiteSpace(assunto) ? "(Sem assunto)" : assunto, titulo, 23);
                y += 6;
                Escrever($"De  {remetente}", cabecalho, 15);
                Escrever($"Para  {para}", cabecalho, 15);
                if (cc.Length > 0) Escrever($"Cc  {cc}", cabecalho, 15);
                Escrever($"Data  {data:dd/MM/yyyy HH:mm:ss zzz}", cabecalho, 15);
                if (anexos.Length > 0) Escrever("Anexos  " + anexos, cabecalho, 15);
                y += 13;
                Escrever(corpo, texto, 16);
            }
            finally { g?.Dispose(); }

            void NovaPagina()
            {
                ct.ThrowIfCancellationRequested();
                g?.Dispose();
                var folha = pdf.AddPage();
                folha.Size = PdfSharp.PageSize.A4;
                g = XGraphics.FromPdfPage(folha);
                g.DrawString($"E-mail    ·    {pdf.PageCount}", cabecalho, XBrushes.DimGray, 48, 809);
                y = 48;
            }

            void Escrever(string valor, XFont fonte, int altura)
            {
                using var linhas = new StringReader(valor);
                while (linhas.ReadLine() is string linha)
                {
                    var trecho = linha.Replace("\t", "    ").Replace("\0", "");
                    int inicio = 0;
                    do
                    {
                        ct.ThrowIfCancellationRequested();
                        if (y + altura > 780) NovaPagina();
                        int n = Math.Min(trecho.Length - inicio, 220);
                        if (n > 0 && g!.MeasureString(trecho.Substring(inicio, n), fonte).Width > 495)
                        {
                            int fim = n;
                            n = 1;
                            while (fim > n + 1)
                            {
                                int meio = (fim + n) / 2;
                                if (g.MeasureString(trecho.Substring(inicio, meio), fonte).Width <= 495) n = meio;
                                else fim = meio;
                            }
                            int espaco = trecho.LastIndexOf(' ', inicio + n - 1, n);
                            if (espaco > inicio) n = espaco - inicio + 1;
                        }
                        if (n > 1 && char.IsHighSurrogate(trecho[inicio + n - 1])) n--;
                        if (n > 0) g!.DrawString(trecho.Substring(inicio, n), fonte, XBrushes.Black, 48, y + altura);
                        inicio += n;
                        y += altura;
                    } while (inicio < trecho.Length);
                }
            }
        }

        public int Publicar(string destino)
        {
            if (mensagens == 0) throw new InvalidDataException("Não há mensagens para exportar.");
            ct.ThrowIfCancellationRequested();
            var temporario = destino + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var arquivo = new FileStream(temporario, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    pdf.Save(arquivo, false);
                    arquivo.Flush(true);
                }
                ct.ThrowIfCancellationRequested();
                File.Move(temporario, destino);
                return mensagens;
            }
            finally { File.Delete(temporario); }
        }

        public void Dispose() => pdf.Dispose();
    }
}
