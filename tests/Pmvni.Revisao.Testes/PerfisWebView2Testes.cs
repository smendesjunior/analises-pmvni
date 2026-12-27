using Pmvni.Composicao.Web;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class PerfisWebView2Testes
{
    [Fact]
    public void Instalacao_nova_usa_duas_pastas_com_perfis_distintos()
    {
        using var raiz = Ambiente.PastaDeTeste("perfis-web");
        Directory.CreateDirectory(Path.Combine(raiz, "WhatsApp", "Extensoes"));
        Directory.CreateDirectory(Path.Combine(raiz, "PortalLeis", "PDFs"));
        var p = new PerfisWebView2(raiz);
        Assert.NotEqual(p.Sites, p.Documentos);
        Assert.Equal(new PerfilWebView2(p.Sites, "WhatsApp"), p.WhatsApp);
        Assert.Equal(new PerfilWebView2(p.Documentos, "Gemini"), p.Gemini);
        Assert.Equal(new PerfilWebView2(p.Documentos, "PortalLeis"), p.Leis);
    }

    [Fact]
    public void Atualizacao_preserva_as_sessoes_e_os_documentos_usam_o_navegador_sem_extensoes()
    {
        using var raiz = Ambiente.PastaDeTeste("perfis-existentes");
        var google = Path.Combine(raiz, "gemini-web", "perfil-webview2");
        var leis = Path.Combine(raiz, "PortalLeis");
        var whats = Path.Combine(raiz, "WhatsApp");
        foreach (var pasta in new[] { google, leis, whats, Path.Combine(raiz, "Sites"), Path.Combine(raiz, "WebView2") })
            Directory.CreateDirectory(Path.Combine(pasta, "EBWebView"));
        var p = new PerfisWebView2(raiz);
        Assert.Equal(new PerfilWebView2(google), p.Gemini);
        Assert.Equal(google, p.Documentos);
        Assert.Equal(new PerfilWebView2(leis), p.Leis);
        Assert.Equal(new PerfilWebView2(whats), p.WhatsApp);
        Assert.NotEqual(p.Sites, p.WhatsApp.Pasta);
    }
}
