using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace Pmvni.App;

// O driver gráfico pode travar ao descarregar as DLLs após uma renderização nativa.
// Registra o uso em qualquer janela. Só o Program, já fora do laço da interface, trata a saída.
internal static partial class RenderizadorPdfNativo
{
    static volatile bool utilizado;
    internal static bool Utilizado => utilizado;

    public static IAsyncAction RenderizarNoEditorAsync(this PdfPage pagina, IRandomAccessStream destino, PdfPageRenderOptions opcoes)
    {
        utilizado = true;
        return pagina.RenderToStreamAsync(destino, opcoes);
    }
}
