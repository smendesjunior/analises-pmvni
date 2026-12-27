namespace Pmvni.Composicao.Web;

/// <summary>A pasta reúne os processos do navegador. Cada perfil guarda os seus próprios cookies,
/// permissões e extensões. Nome nulo seleciona o perfil padrão da pasta original.</summary>
public sealed record PerfilWebView2(string Pasta, string? Nome = null);

public sealed class PerfisWebView2
{
    public string Documentos { get; }
    public PerfilWebView2 Gemini { get; }
    public PerfilWebView2 Leis { get; }
    public string Sites { get; }
    public PerfilWebView2 WhatsApp { get; }

    internal PerfisWebView2(string raiz)
    {
        static bool Existente(string pasta) => Directory.Exists(Path.Combine(pasta, "EBWebView"));
        // O Gemini já conectado continua no perfil padrão do navegador que o criou.
        // Os documentos são InPrivate e podem usar a mesma pasta com outro nome de perfil.
        var google = Path.Combine(raiz, "gemini-web", "perfil-webview2");
        Gemini = Existente(google) ? new(google) : new(Path.Combine(raiz, "WebView2"), "Gemini");
        Documentos = Gemini.Pasta;
        var portal = Path.Combine(raiz, "PortalLeis");
        Leis = Existente(portal) ? new(portal) : new(Documentos, "PortalLeis");

        // Somente estes dois ambientes habilitam extensões. Não mova o perfil de um
        // WhatsApp já vinculado, nem use o perfil padrão dos portais para a conversa.
        Sites = Path.Combine(raiz, "Sites");
        var mensagens = Path.Combine(raiz, "WhatsApp");
        WhatsApp = Existente(mensagens) ? new(mensagens) : new(Sites, "WhatsApp");
    }
}
