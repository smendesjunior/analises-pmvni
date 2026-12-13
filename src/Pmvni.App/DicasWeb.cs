using Microsoft.Web.WebView2.Core;

namespace Pmvni.App;

/// <summary>Somente nas páginas internas do Editor, antes da primeira navegação, inclusive no quadro do mapa 3D.</summary>
internal static class DicasWeb
{
    static readonly Lazy<string> Script = new(() =>
    {
        using var leitor = new StreamReader(typeof(DicasWeb).Assembly.GetManifestResourceStream("Pmvni.App.dicas.js")!);
        return leitor.ReadToEnd();
    });

    internal static async Task InstalarAsync(CoreWebView2 core) => await core.AddScriptToExecuteOnDocumentCreatedAsync(Script.Value);
}
