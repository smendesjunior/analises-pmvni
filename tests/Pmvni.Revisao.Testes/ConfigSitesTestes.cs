using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Caso Izabela (2026-11-17): o login dos sites vem só de Ajustes; o navegador não preenche um login antigo ("izabelat").</summary>
public class ConfigSitesTestes
{
    [Fact]
    public void erro_em_segundo_plano_fica_no_site_certo_ate_a_proxima_tentativa()
    {
        var alfresco = new NavegacaoSite();
        var essencial = new NavegacaoSite();
        alfresco.Iniciar(1);
        essencial.Iniciar(1);
        Assert.True(alfresco.Concluir(1, "Sem conexão"));
        Assert.True(essencial.Concluir(1, null));
        Assert.Equal("Sem conexão", alfresco.Erro);
        Assert.Null(essencial.Erro);
        alfresco.Iniciar(2);
        Assert.Null(alfresco.Erro);
        Assert.True(alfresco.Concluir(2, null));
        Assert.False(alfresco.Carregando);
    }

    [Fact]
    public void conclusao_antiga_nao_apaga_progresso_nem_erro_de_navegacao_mais_recente()
    {
        var site = new NavegacaoSite();
        site.Iniciar(10);
        site.Iniciar(11);
        Assert.False(site.Concluir(10, null));
        Assert.True(site.Carregando);
        Assert.True(site.Concluir(11, "Indisponível"));
        Assert.False(site.Concluir(10, null));
        Assert.Equal("Indisponível", site.Erro);
    }

    [Fact]
    public void navegador_nao_preenche_login_por_conta_propria()
    {
        Assert.False(ConfigSites.PreenchimentoDoNavegador);
        Assert.True(ConfigSites.ApagarPreenchimentoGuardado);
        var fonte = File.ReadAllText(Path.Combine(Raiz(), "src", "Pmvni.App", "Paginas", "PaginaSites.cs"));
        Assert.Contains("IsPasswordAutosaveEnabled = ConfigSites.PreenchimentoDoNavegador", fonte);
        Assert.Contains("IsGeneralAutofillEnabled = ConfigSites.PreenchimentoDoNavegador", fonte);
        Assert.Contains("CoreWebView2BrowsingDataKinds.PasswordAutosave | CoreWebView2BrowsingDataKinds.GeneralAutofill", fonte);
    }

    static string Raiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "src", "Pmvni.App"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("raiz do repositório");
    }
}
