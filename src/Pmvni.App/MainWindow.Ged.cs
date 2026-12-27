using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Pmvni.Acompanhamento;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Documentos do GED (Essencial) na consulta de alvarás. 2026-12-03 (usuário: "se puder ser tudo silencioso melhor"): o Essencial roda
/// num navegador invisível dentro da janela principal, como o GPI do boletim cadastral (opacidade 0, atrás das páginas, sem receber cliques),
/// com o mesmo perfil, cookies e login guardado do módulo Essencial. Nada aparece até o usuário escolher um documento: o visualizador do
/// GED abre na janela auxiliar dos sites (<see cref="JanelaPopupSite"/>). Para a lista sair rápido, o navegador é criado e levado à tela
/// de protocolos já ao entrar na consulta de alvarás (<see cref="PrepararGedEmSegundoPlano"/>).</summary>
public sealed partial class MainWindow
{
    CancellationTokenSource? consultaGedAtiva;
    WebView2? gedOculto;
    Task<CoreWebView2>? criandoGedOculto;
    Task? preparandoGed;
    CancellationTokenSource? preparoGed;
    DispatcherTimer? ociosoGed;

    /// <summary>2026-12-03 (usuário: "Sim, fechar"): sem consulta por 10 minutos, o navegador invisível do GED é fechado para devolver a
    /// memória (cerca de 100 a 200 MB); a próxima consulta o abre de novo. A lista já consultada continua guardada.</summary>
    static readonly TimeSpan TempoOciosoGed = TimeSpan.FromMinutes(10);

    void MarcarUsoDoGed()
    {
        // Janela fechada (uma consulta ou preparo que terminou depois do Closed): o relógio não volta a correr sobre a árvore desmontada.
        if (fechada || gedOculto is null) { ociosoGed?.Stop(); return; }
        if (ociosoGed is null)
        {
            ociosoGed = new DispatcherTimer { Interval = TempoOciosoGed };
            ociosoGed.Tick += (_, _) =>
            {
                if (fechada) { ociosoGed?.Stop(); return; }
                // Consulta em curso ou documento do GED ainda aberto numa janela auxiliar: tenta de novo no próximo intervalo.
                if (consultaGedAtiva is not null || preparandoGed is { IsCompleted: false } || JanelaPopupSite.Abertas > 0) return;
                ociosoGed.Stop();
                FecharGedOculto();
            };
        }
        ociosoGed.Stop();
        ociosoGed.Start();
    }

    void FecharGedOculto()
    {
        preparoGed?.Cancel();
        ociosoGed?.Stop();
        if (gedOculto is { } web) { (web.Parent as Panel)?.Children.Remove(web); try { web.Close(); } catch (Exception) { } }
        gedOculto = null;
        criandoGedOculto = null;
        preparandoGed = null;
    }

    Task<CoreWebView2> GedOcultoAsync()
    {
        if (fechada) throw new OperationCanceledException();
        if (criandoGedOculto is { IsFaulted: false, IsCanceled: false } t) return t;
        return criandoGedOculto = CriarGedOcultoAsync();
    }

    async Task<CoreWebView2> CriarGedOcultoAsync()
    {
        if (gedOculto is { } velho) { (velho.Parent as Panel)?.Children.Remove(velho); try { velho.Close(); } catch (Exception) { } }
        var web = new WebView2
        {
            Width = 1400, Height = 900, Opacity = 0, IsHitTestVisible = false, IsTabStop = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(web, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        gedOculto = web;
        var pai = (Panel)PaginaDeImoveis.Parent;   // o mesmo lugar do GPI invisível do boletim
        pai.Children.Insert(0, web);
        try
        {
            var ambiente = await PaginaSites.Ambiente();
            if (fechada || !ReferenceEquals(gedOculto, web)) throw new OperationCanceledException();
            await web.EnsureCoreWebView2Async(ambiente);
            if (fechada || !ReferenceEquals(gedOculto, web)) throw new OperationCanceledException();
            var core = web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = ConfigSites.PreenchimentoDoNavegador;
            core.Settings.IsGeneralAutofillEnabled = ConfigSites.PreenchimentoDoNavegador;
            core.IsMuted = true;
            // O olhinho do GED abre o visualizador numa janela nova: ela aparece como as janelas auxiliares do módulo Essencial.
            core.NewWindowRequested += (s, e) => JanelaPopupSite.Atender(s, e, Modulos.Rotulo(Modulo.Essencial), PaginaDeSites.ActualTheme, null);
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.ProcessFailed += (_, e) =>
            {
                if (e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited
                    or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)) return;
                RegistroErros.Gravar("sites.ged.processo", new InvalidOperationException("Processo do WebView2 falhou: " + e.ProcessFailedKind + "."));
                if (ReferenceEquals(gedOculto, web)) { criandoGedOculto = null; preparandoGed = null; }
            };
            await PaginaDeSites.PrepararPerfilAsync(core);
            if (fechada || !ReferenceEquals(gedOculto, web)) throw new OperationCanceledException();
            if (!Autoteste.Ativo) core.Navigate(Modulos.Endereco(Modulo.Essencial));
            return core;
        }
        catch
        {
            pai.Children.Remove(web);
            try { web.Close(); } catch (Exception) { }
            if (ReferenceEquals(gedOculto, web)) gedOculto = null;
            throw;
        }
    }

    /// <summary>Ao entrar na consulta de alvarás: abre o Essencial invisível e deixa a tela de protocolos pronta (sem pesquisar nada).
    /// Falhas aqui não aparecem; o clique no botão tenta de novo e mostra o motivo.</summary>
    void PrepararGedEmSegundoPlano()
    {
        // O roteiro e o autoteste não abrem o Essencial de verdade (mesma trava do GPI invisível).
        if (fechada || Autoteste.Ativo || Argumentos.Atual is not { Captura: null, AnexarLeis: null }
            || TravaDeProgramas.Permitidos is not null || preparandoGed is { IsCompleted: false } || consultaGedAtiva is not null) return;
        var preparo = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        preparoGed = preparo;
        preparandoGed = PrepararAsync();

        async Task PrepararAsync()
        {
            try
            {
                var core = await GedOcultoAsync().WaitAsync(preparo.Token);
                if (consultaGedAtiva is not null) return;   // o usuário já clicou: a consulta conduz a página
                await ConsultaGed.PrepararAsync(core, t => EntrarNoGedAsync(core, t), preparo.Token);
            }
            catch (Exception e) when (e is OperationCanceledException or SessaoGedNecessariaException or TimeoutException)
            {
                // Um preparo antigo não fecha o navegador de outra conta ou de uma consulta que já assumiu a página.
                if (consultaGedAtiva is null && ReferenceEquals(preparoGed, preparo)) FecharGedOculto();
            }
            catch (System.Runtime.InteropServices.COMException) when (preparo.IsCancellationRequested) { }
            catch (Exception e) when (e is not OutOfMemoryException) { RegistroErros.Gravar("sites.ged.preparar", e); }
            finally
            {
                if (ReferenceEquals(preparoGed, preparo)) preparoGed = null;
                preparo.Dispose();
                MarcarUsoDoGed();
            }
        }
    }

    /// <summary>O login guardado do Essencial (Ajustes), o mesmo que o módulo Essencial usa para entrar sozinho.</summary>
    Task<bool> EntrarNoGedAsync(CoreWebView2 core, CancellationToken ct) => PaginaDeSites.EntrarSozinhoAsync(Modulo.Essencial, core, ct);

    /// <summary>Login guardado ou saída do Essencial: o navegador invisível é refeito com os cookies novos na próxima consulta.</summary>
    void LimparConsultaGed()
    {
        consultaGedAtiva?.Cancel();
        FecharGedOculto();
        titulosGedAlvaras.Clear();
        FiltrarAlvaras();
    }

    Task<IReadOnlyList<string>> ListarDocumentosGedAsync(LinhaAlvara linha) =>
        ExecutarNoGedAsync(linha, (core, numero, ano, ct) => ConsultaGed.ListarAsync(core, numero, ano, t => EntrarNoGedAsync(core, t), ct));

    async Task AbrirDocumentoGedAsync(LinhaAlvara linha, int indice)
    {
        await ExecutarNoGedAsync(linha, async (core, numero, ano, ct) =>
        {
            var titulo = linha.Ged is { } titulos && indice < titulos.Count ? titulos[indice] : "";
            await ConsultaGed.AbrirAsync(core, numero, ano, indice, titulo, t => EntrarNoGedAsync(core, t), ct, linha.Ged);
            return true;
        });
    }

    async Task<T> ExecutarNoGedAsync<T>(LinhaAlvara linha, Func<CoreWebView2, string, int, CancellationToken, Task<T>> acao)
    {
        if (IndiceAlfresco.IdentificarProtocolo(linha.Alvara) is not { } protocolo || protocolo.Ano < ConsultaGed.AnoInicial)
            throw new InvalidOperationException("O GED precisa de um protocolo válido, com número e ano a partir de " + ConsultaGed.AnoInicial + ".");
        if (consultaGedAtiva is not null)
            throw new InvalidOperationException("Aguarde a consulta ao GED em andamento e tente novamente.");

        using var tempo = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var prazo = CancellationTokenSource.CreateLinkedTokenSource(tempo.Token);
        consultaGedAtiva = prazo;
        try
        {
            // A preparação em segundo plano larga a página antes de a consulta conduzi-la (as duas não navegam ao mesmo tempo).
            if (preparandoGed is { IsCompleted: false } preparando)
            {
                try { preparoGed?.Cancel(); } catch (ObjectDisposedException) { }
                await preparando.WaitAsync(prazo.Token);
            }
            prazo.Token.ThrowIfCancellationRequested();
            var core = await GedOcultoAsync().WaitAsync(prazo.Token);
            var resultado = await acao(core, protocolo.Numero.ToString(System.Globalization.CultureInfo.InvariantCulture), protocolo.Ano, prazo.Token);
            prazo.Token.ThrowIfCancellationRequested();
            return resultado;
        }
        catch (Exception e) when (e is SessaoGedNecessariaException or TimeoutException)
        {
            // A página invisível ficou na tela de login: é refeita na próxima consulta, já com os cookies de quem entrou pelo Essencial.
            FecharGedOculto();
            throw;
        }
        catch (OperationCanceledException) when (!fechada && tempo.IsCancellationRequested)
        {
            FecharGedOculto();
            throw new TimeoutException("O GED demorou a responder. Confira a conexão e tente novamente.");
        }
        finally
        {
            consultaGedAtiva = null;
            MarcarUsoDoGed();
        }
    }
}
