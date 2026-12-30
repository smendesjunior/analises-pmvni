using Microsoft.UI.Xaml;

namespace Pmvni.App;

public partial class App : Application
{
    MainWindow? janela;

    public App()
    {
        InitializeComponent();
        // Todo erro não tratado vai para <dados>\logs (sem conteúdo do relatório), com ou sem autoteste.
        UnhandledException += (_, e) =>
        {
            RegistroErros.Gravar("Application.UnhandledException", e.Exception,
                DiagnosticoNativo.Capturar(e.Exception, ContextoDaInterface));
            // Trocar a janela de monitor (escala 150 % ⇄ 100 %) pode fazer o WinUI desistir de um layout que não assentou
            // (LayoutCycleException, 0x802B0014; registros de 2026-11-16): o quadro seguinte se refaz; o editor não fecha por isso.
            if (e.Exception is Microsoft.UI.Xaml.LayoutCycleException && !Autoteste.Ativo) { e.Handled = true; return; }
            if (Autoteste.Ativo) { Autoteste.GravarErro(e.Exception?.ToString() ?? e.Message); e.Handled = true; Exit(); }
            // Auditoria 2026-11-16: fora do autoteste e do roteiro, um erro solto na interface não fecha o editor (o trabalho aberto
            // se perderia): fica registrado e o usuário é avisado. Falta de memória e pilha estourada seguem fatais.
            else if (e.Exception is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                e.Handled = true;
                janela?.AvisarErroInesperado(e.Exception);
            }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => RegistroErros.Gravar("AppDomain.UnhandledException", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => RegistroErros.Gravar("TaskScheduler.UnobservedTaskException", e.Exception);
        // Falha de disco ou de permissão mostrada num aviso: o usuário lê o texto em português; o tipo e o código vão para o registro.
        Pmvni.Revisao.MensagensDeErro.Registrar = e => RegistroErros.Gravar("aviso ao usuário", e);
    }

    ContextoNativo ContextoDaInterface()
    {
        if (janela?.Content is not FrameworkElement { XamlRoot: { } raiz } pagina) return default;
        var faixa = pagina.FindName("Faixa") as FaixaDeOpcoes;
        var definicao = faixa?.Definicao;
        var aba = faixa?.AbaAtual;
        int? indice = null;
        if (definicao is not null && aba is not null)
            for (var i = 0; i < definicao.Abas.Count; i++)
                if (definicao.Abas[i].Nome == aba) { indice = i + 1; break; }
        var foco = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(raiz);
        var popup = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(raiz).FirstOrDefault();
        return new(definicao?.Modulo, indice, foco?.GetType(), popup?.Child?.GetType(), janela.ContextoDaEdicao());
    }

    // A validação oficial precisa de layout, foco XAML e WebView2 funcionando.
    // A janela fica fora dos monitores sem ativar o aplicativo de teste.
    internal static void MostrarJanela(Window janela)
    {
        var capturaIsolada = Argumentos.Atual.Captura is not null &&
            Environment.GetEnvironmentVariable("PMVNI_CAPTURA_APENAS") is "janela-relatorio" or "editar-processo" or "acompanhamento"
                or "aprovacao" or "leis" or "janela-despacho" or "progresso" or "janela-mapa" or "anexos" or "galeria" or "aprendizado" or "faixas" or "cabecalho" or "movimento" or "aparencia";
        if (!Autoteste.Ativo && !capturaIsolada)
        {
            janela.Activate();
            return;
        }

        var monitores = Microsoft.UI.Windowing.DisplayArea.FindAll();
        int direita = 0;
        for (int i = 0; i < monitores.Count; i++)
        {
            var limites = monitores[i].OuterBounds;
            direita = Math.Max(direita, limites.X + limites.Width);
        }
        janela.AppWindow.IsShownInSwitchers = false;
        janela.AppWindow.Move(new Windows.Graphics.PointInt32(direita + 128, 0));
        janela.AppWindow.Show(false);
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var fila = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        // Uma ativação COM pode iniciar um segundo processo. Só construa a janela
        // e os serviços locais se a instância principal não receber a ativação.
        if (await NotificacoesWindows.RegistrarAsync((assunto, chave) => fila.TryEnqueue(() =>
        {
            if (janela is not { } aberta) return;
            if (aberta.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter
                { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized } apresentador)
                apresentador.Restore();
            aberta.Activate();
            if (assunto is { } aviso) aberta.AbrirPorAviso(aviso, chave);
        })))
        {
            Exit();
            return;
        }
        var principal = janela = new MainWindow();
        principal.Closed += (_, _) => janela = null;
        MostrarJanela(principal);
        if (!Autoteste.Ativo && Argumentos.Atual is { Captura: null, AnexarLeis: null } &&
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Pmvni.Composicao.Web.PastaDados.VariavelAmbiente)))
            _ = Task.Run(() => LimpezaDeTemporarios.ExecutarPeriodicamenteAsync(agora =>
                Pmvni.Agentes.TemporariosGemini.LimparExpirados(
                    System.IO.Path.Combine(Pmvni.Composicao.Web.PastaDados.Raiz, "gemini-web"), agora)));

    }
}
