using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Caso Izabela (2026-11-17): o login dos sites vem só de Ajustes; o navegador não preenche um login antigo ("izabelat").</summary>
public class ConfigSitesTestes
{
    [Theory]
    [InlineData("https://exemplo.invalid/processo?id=1#aba")]
    [InlineData("http://intranet.invalid:8080/documento")]
    public void abertura_externa_preserva_o_endereco_da_pagina(string endereco) =>
        Assert.Equal(endereco, ConfigSites.DestinoExterno(endereco)?.AbsoluteUri);

    [Theory]
    [InlineData(null)]
    [InlineData("about:blank")]
    [InlineData("blob:https://exemplo.invalid/doc")]
    [InlineData("data:text/plain,documento")]
    [InlineData("chrome-extension://exemplo/opcoes.html")]
    [InlineData("file:///anexo.pdf")]
    [InlineData("/relativo")]
    public void abertura_externa_recusa_enderecos_internos_ou_invalidos(string? endereco) =>
        Assert.Null(ConfigSites.DestinoExterno(endereco));

    [Fact]
    public void apenas_o_evento_nativo_do_essencial_sem_pilha_e_candidato_a_conferencia()
    {
        var erro = new System.Runtime.InteropServices.COMException("Evento", unchecked((int)0x8000FFFF));
        Assert.True(NavegacaoSite.NotificacaoNativa(erro));
        Assert.False(NavegacaoSite.NotificacaoNativa(new System.Runtime.InteropServices.COMException("Classe", unchecked((int)0x80040154))));
        Assert.False(NavegacaoSite.NotificacaoNativa(new InvalidOperationException()));
        Assert.False(NavegacaoSite.NotificacaoNativa(null));
        try { throw erro; }
        catch (System.Runtime.InteropServices.COMException comPilha) { Assert.False(NavegacaoSite.NotificacaoNativa(comPilha)); }
    }

    [Fact]
    public void apenas_uma_navegacao_concluida_com_sucesso_permite_dispensar_o_aviso()
    {
        var site = new NavegacaoSite();
        Assert.Null(site.DocumentoPronto);
        site.Iniciar(1);
        site.Concluir(1, null);
        Assert.Equal(1UL, site.DocumentoPronto);
        site.Iniciar(2);
        Assert.Null(site.DocumentoPronto);
        site.Concluir(2, null, carregou: false);
        Assert.Null(site.DocumentoPronto);
        site.Iniciar(3);
        site.Concluir(3, "Sem conexão");
        Assert.Null(site.DocumentoPronto);
        site.Iniciar(4);
        site.Concluir(4, null);
        Assert.False(site.Concluir(3, "Atrasada"));
        Assert.Equal(4UL, site.DocumentoPronto);
        site.InvalidarDocumento();
        Assert.Null(site.DocumentoPronto);
    }

    [Fact]
    public void encerramento_do_processo_interrompe_a_carga_e_descarta_conclusao_tardia()
    {
        var site = new NavegacaoSite();
        site.Iniciar(1);
        site.InvalidarDocumento(processoEncerrado: true);
        Assert.False(site.Carregando);
        Assert.False(site.Concluir(1, null));
        Assert.Null(site.DocumentoPronto);
        site.Iniciar(2);
        site.InvalidarDocumento();
        Assert.True(site.Carregando);
        Assert.True(site.Concluir(2, null));
        Assert.Equal(2UL, site.DocumentoPronto);
    }

    [Fact]
    public void recarga_do_whatsapp_ignora_sucesso_antigo_depois_de_falhar()
    {
        var pagina = new NavegacaoSite();
        pagina.Iniciar(1);
        pagina.Iniciar(2);
        Assert.True(pagina.Concluir(2, null, carregou: false));
        Assert.False(pagina.Concluir(1, null));
        Assert.Null(pagina.DocumentoPronto);
        pagina.Iniciar(3);
        Assert.True(pagina.Concluir(3, null));
        Assert.Equal(3UL, pagina.DocumentoPronto);
    }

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
