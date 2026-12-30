using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.CompilerServices;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // Somente na thread da janela. As propriedades são a entrada ativa de cada módulo.
    // Os campos opcionais permitem atualizar páginas já abertas sem criá-las ao sincronizar
    // tema, faixa, tarefas em segundo plano ou encerramento.
    PaginaNovoRelatorio? novoRelatorioCriado;
    PaginaDespachos? despachosCriados;
    PaginaNovoDespacho? novoDespachoCriado;
    PaginaProcessos? processosCriados;
    PaginaLegislacao? legislacaoCriada;
    PaginaAjustes? ajustesCriados;
    PaginaSites? sitesCriados;
    PaginaImoveis? imoveisCriados;
    PaginaAcompanhamento? acompanhamentoCriado;
    PaginaAlvaras? alvarasCriados;
    string? avisoGravacaoAjustes;

    PaginaNovoRelatorio PaginaDeNovoRelatorio => novoRelatorioCriado ?? CriarPagina(ref novoRelatorioCriado, p =>
    {
        IniciarNovoRelatorio();
        PrepararMonitor(p);
        Faixa.Integrar(p.TopoDaFaixa, Modulo.Relatorios);
        Faixa.Integrar(p.TopoMonitor, Modulo.Relatorios);
        ObservarCabecalho(p);
        ObservarCabecalho(p.MonitorNativo);
    });

    PaginaDespachos PaginaDeDespachos => despachosCriados ?? CriarPagina(ref despachosCriados, p =>
    {
        IniciarVazioDespachos();
        IniciarPaginaDespachos();
        Faixa.Integrar(p.TopoDaFaixa, Modulo.Despachos);
    });

    PaginaNovoDespacho PaginaDeNovoDespacho => novoDespachoCriado ?? CriarPagina(ref novoDespachoCriado, p =>
    {
        IniciarPaginaNovoDespacho();
        Faixa.Integrar(p.TopoConferencia, Modulo.Despachos);
        ObservarCabecalho(p);
        ObservarCabecalho(p.PainelConferencia);
        ObservarMemoriaWeb(p);
    }, linhas: 2);

    PaginaProcessos PaginaDeProcessos => processosCriados ?? CriarPagina(ref processosCriados, p =>
    {
        IniciarVazioProcessos();
        IniciarPaginaProcessos();
        Faixa.Integrar(p.TopoDaFaixa, Modulo.Processos);
    });

    PaginaLegislacao PaginaDeLegislacao => legislacaoCriada ?? CriarPagina(ref legislacaoCriada, p =>
    {
        IniciarPaginaLegislacao();
        Faixa.Integrar(p.TopoDaFaixa, Modulo.Legislacao);
        ObservarMemoriaWeb(p);
    }, linhas: 2);

    PaginaAjustes PaginaDeAjustes => ajustesCriados ?? CriarPagina(ref ajustesCriados, p =>
    {
        IniciarPesquisaNosAjustes();
        IniciarPaginaAjustes();
        IniciarLegislacaoNosAjustes();
        IniciarImoveisNosAjustes();
        IniciarAcompanhamentoNosAjustes();
        IniciarPastasNosAjustes();
        IniciarKitNosAjustes();
        IniciarAssinatura();
        p.InformarGravacao(avisoGravacaoAjustes);
        Faixa.Integrar(p.TopoDaFaixa, Modulo.Ajustes);
        ObservarCabecalho(p.Rolagem);
    });

    PaginaSites PaginaDeSites => sitesCriados ?? CriarPagina(ref sitesCriados, p =>
    {
        p.FundoCabecalho = FundoSite;
        p.EstadoMudou += AtualizarComandos;
        ObservarMemoriaWeb(p);
    }, linhas: 2);

    PaginaImoveis PaginaDeImoveis => imoveisCriados ?? CriarPagina(ref imoveisCriados, p =>
    {
        IniciarPaginaImoveis();
        Faixa.Integrar(p.TopoDaFaixa, Modulo.Imoveis);
        ObservarCabecalho(p.CabecalhoImoveis);
        ObservarMemoriaWeb(p);
    });

    PaginaAcompanhamento PaginaDeAcompanhamento => acompanhamentoCriado ?? CriarPagina(ref acompanhamentoCriado, p =>
    {
        IniciarPaginaAcompanhamento();
        Faixa.Integrar(p.TopoDaFaixa, Modulo.Acompanhamento);
        Faixa.IntegrarBuscaUI(p.TopoDaFaixa,p.BuscaEAvisos,p.BarraBusca);
    });

    PaginaAlvaras PaginaDeAlvaras => alvarasCriados ?? CriarPagina(ref alvarasCriados, p =>
    {
        IniciarPaginaAlvaras();
        Faixa.Integrar(p.TopoDaFaixa, Modulo.Alvaras);
    });

    T CriarPagina<T>(ref T? campo, Action<T> iniciar, int linhas = 1, [CallerMemberName] string nome = "")
        where T : FrameworkElement, new()
    {
        // Um evento dos controles pode consultar a própria página durante a montagem.
        var pagina = new T { Name = nome, Visibility = Visibility.Collapsed };
        campo = pagina;
        try
        {
            if (linhas != 1) Grid.SetRowSpan(pagina, linhas);
            AreaPaginas.Children.Add(pagina);
            iniciar(pagina);
            return pagina;
        }
        catch
        {
            AreaPaginas.Children.Remove(pagina);
            campo = null;
            throw;
        }
    }

    void InformarGravacaoDosAjustes(string? mensagem)
    {
        avisoGravacaoAjustes = mensagem;
        ajustesCriados?.InformarGravacao(mensagem);
    }
}
