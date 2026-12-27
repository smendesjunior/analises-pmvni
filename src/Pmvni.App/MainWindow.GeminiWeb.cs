using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Pmvni.Agentes;
using Pmvni.Composicao.Web;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    CancellationTokenSource? operacaoGeminiWeb;
    Task<CoreWebView2Environment>? ambienteGeminiWeb;
    string RaizGeminiWeb => Path.Combine(PastaDados.Raiz, "gemini-web");

    Task<CoreWebView2Environment> AmbienteGeminiWebAsync()
    {
        if (ambienteGeminiWeb is { IsFaulted: true } or { IsCanceled: true }) ambienteGeminiWeb = null;
        return ambienteGeminiWeb ??= CoreWebView2Environment.CreateWithOptionsAsync(string.Empty,
            Path.Combine(RaizGeminiWeb, "perfil-webview2"), null).AsTask();
    }

    static void ConfigurarWebViewGemini(CoreWebView2 core)
    {
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
    }

    void IniciarGeminiWebNosAjustes()
    {
        var p = PaginaDeAjustes;
        var anterior = CofreGemini.Ler(RaizGeminiWeb);
        p.LoginAutomaticoGemini.IsChecked = anterior is not null;
        p.EmailGemini.Text = anterior?.Usuario ?? "";
        p.SenhaGemini.PlaceholderText = anterior is null ? "" : "Senha armazenada";
        p.SituacaoGeminiWeb.Text = anterior is not null
            ? "Login automático ativado. O Editor usará sua conta Google no modo Tarefas (Neon)."
            : "Entre uma vez em Abrir Gemini Web ou ative o login automático acima.";
        p.SalvarLoginGemini.Click += (_, _) => SalvarLoginGemini();
        p.LoginGeminiWeb.Click += async (_, _) => await TentarAsync(() => MostrarGeminiWebAsync(analisar: false));
        Closed += (_, _) => operacaoGeminiWeb?.Cancel();
    }

    void SalvarLoginGemini()
    {
        var p = PaginaDeAjustes;
        try
        {
            if (p.LoginAutomaticoGemini.IsChecked == true)
            {
                CofreGemini.Salvar(RaizGeminiWeb, p.EmailGemini.Text, p.SenhaGemini.Password);
                p.SenhaGemini.PlaceholderText = "Senha armazenada";
                p.SituacaoGeminiWeb.Text = "Login automático da conta Google ativado.";
            }
            else
            {
                CofreGemini.Remover(RaizGeminiWeb);
                p.SenhaGemini.PlaceholderText = "";
                p.SituacaoGeminiWeb.Text = "Login automático desativado. O Gemini Web mantém a sessão que já estiver ativa.";
            }
            p.SenhaGemini.Password = "";
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        { p.SituacaoGeminiWeb.Text = e.Message; }
    }

    void IniciarGeminiWebNoRelatorio()
    {
        var anterior = CofreGemini.Ler(RaizGeminiWeb);
        if (anterior is not null)
            NR.SituacaoGeminiWeb.Text = $"Conta configurada ({anterior.Usuario}) · pronto para analisar.";
        NR.BotaoGeminiWeb.Click += async (_, _) => await TentarAsync(() => MostrarGeminiWebAsync(analisar: true));
        NR.CancelarGeminiWeb.Click += (_, _) => operacaoGeminiWeb?.Cancel();
    }

    async Task MostrarGeminiWebAsync(bool analisar)
    {
        if (operacaoGeminiWeb is not null || fechada) return;
        if (analisar && (FormularioOcupado || ProcessoEmExecucao)) return;
        // Reserve a sessão antes de ler as peças e o QGIS. A espera também pode ser cancelada.
        using var cancelar = new CancellationTokenSource();
        operacaoGeminiWeb = cancelar;
        try
        {
            PaginaDeAjustes.LoginGeminiWeb.IsEnabled = false;
            NR.CancelarGeminiWeb.Visibility = analisar ? Visibility.Visible : Visibility.Collapsed;
            NR.DiagnosticoGeminiWeb.IsEnabled = false;
            AtualizarBotoesNR();
            await AbrirSessaoGeminiWebAsync(analisar, cancelar);
        }
        catch (OperationCanceledException) when (cancelar.IsCancellationRequested)
        {
            if (analisar && !fechada) NR.SituacaoGeminiWeb.Text = "Análise do Gemini Web cancelada.";
        }
        finally
        {
            operacaoGeminiWeb = null;
            if (!fechada)
            {
                PaginaDeAjustes.LoginGeminiWeb.IsEnabled = true;
                NR.CancelarGeminiWeb.Visibility = Visibility.Collapsed;
                NR.DiagnosticoGeminiWeb.IsEnabled = true;
                AtualizarBotoesNR();
            }
        }
    }

    async Task AbrirSessaoGeminiWebAsync(bool analisar, CancellationTokenSource cancelar)
    {
        var ct = cancelar.Token;
        GeminiWebAnalise.EntradaProcesso? entradaReal = null;
        string? node = null;
        if (analisar)
        {
            NR.AvisoMensagem.IsOpen = false;
            NR.AvisoResultado.IsOpen = false;
            if (processoNR is not { } processo || !Directory.Exists(processo.Pasta))
            {
                MostrarMensagem(InfoBarSeverity.Warning, "Selecione o processo", "Escolha o processo no campo acima e confira as peças antes de analisar com o Gemini Web.");
                return;
            }
            var rascunho = anexosNR;
            var enviados = rascunho.ToArray();
            var anexos = enviados.Select(x => (x.Origem, x.Destino)).ToArray();
            var entrada = new GeminiWebAnalise.EntradaProcesso(processo, anexos, PedidoTexto, null, AoArquivarAnexos: () =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (fechada) return;
                    foreach (var a in enviados) rascunho.Remove(a);
                    if (!ReferenceEquals(rascunho, anexosNR)) return;
                    recusasNR.Clear();
                    NR.TextoRecusas.Text = "";
                    NR.DetalhesAnexos.Visibility = Visibility.Collapsed;
                    RenderizarAnexos();
                });
            }, PreservarDiagnostico: NR.DiagnosticoGeminiWeb.IsChecked == true);
            node = (await LerPecasAsync().WaitAsync(ct)).Node;
            ct.ThrowIfCancellationRequested();
            if (fechada) return;
            if (node is null || !File.Exists(node))
            {
                MostrarMensagem(InfoBarSeverity.Warning, "Node.js não encontrado", "Instale o Node.js neste computador para montar o relatório editável do Gemini Web.");
                return;
            }
            entradaReal = await FluxoNovoRelatorio.PrepararGeminiAsync(entrada, ajustes.ResolverPastaQgisAsync, () => processoNR, ct);
            if (fechada || ct.IsCancellationRequested) return;
            if (entradaReal is null || !ReferenceEquals(rascunho, anexosNR) || ProcessoEmExecucao)
            {
                MostrarMensagem(InfoBarSeverity.Warning, "Processo indisponível", "Confira a seleção e os anexos antes de iniciar a análise novamente.");
                return;
            }
            NR.DiagnosticoGeminiWeb.IsChecked = false;
        }

        var web = new WebView2();
        var estado = new TextBlock { Text = "Abrindo o Gemini Web…", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        var painel = new Grid();
        painel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        painel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        painel.Children.Add(estado);
        Grid.SetRow(web, 1);
        painel.Children.Add(web);
        void Dimensionar() { painel.Width = Math.Clamp(Raiz.ActualWidth - 112, 260, 1180); painel.Height = Math.Clamp(Raiz.ActualHeight - 200, 260, 720); }
        Dimensionar();
        void AoRedimensionar(object sender, SizeChangedEventArgs e) => Dimensionar();
        Raiz.SizeChanged += AoRedimensionar;

        var dialogo = new ContentDialog
        {
            XamlRoot = Raiz.XamlRoot,
            RequestedTheme = Raiz.ActualTheme,
            Title = "Gemini Web · Modo Tarefas (Neon)",
            Content = painel,
            CloseButtonText = analisar ? "Cancelar" : "Fechar",
        };
        dialogo.Resources["ContentDialogMaxWidth"] = 1240d;
        dialogo.Resources["ContentDialogMaxHeight"] = 860d;
        GeminiWebAnalise.Resultado? resultado = null;
        Task? trabalho = null;
        dialogo.Opened += (_, _) => trabalho = ExecutarAsync();
        dialogo.Closing += (_, _) => cancelar.Cancel();
        try
        {
            await filaDialogos.MostrarAsync(dialogo, Glifos.Ia);
            if (trabalho is not null) await trabalho;
        }
        finally
        {
            cancelar.Cancel();
            Raiz.SizeChanged -= AoRedimensionar;
            web.Close();
        }
        if (resultado is not null && !fechada)
        {
            await AbrirRelatorioProntoAsync(resultado.Arquivo);
            if ((!resultado.ContraAnaliseConcluida || resultado.HistoricoConferido == false) && !fechada)
                await filaDialogos.InformarAsync("Contra-análise não concluída",
                    (!resultado.ContraAnaliseConcluida ? "A revisão técnica não foi concluída. " : "") +
                    (resultado.HistoricoConferido == false ? "O confronto final com os despachos anteriores não foi concluído. " : "") +
                    "Foi mantida a última resposta válida. Confira o relatório antes de emitir o despacho. Registro em " + resultado.Registro);
        }

        async Task ExecutarAsync()
        {
            try
            {
                var ambiente = await AmbienteGeminiWebAsync().WaitAsync(ct);
                await web.EnsureCoreWebView2Async(ambiente).AsTask().WaitAsync(ct);
                var core = web.CoreWebView2;
                ConfigurarWebViewGemini(core);
                core.NavigationStarting += (_, e) => e.Cancel = !Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) || u.Scheme != "https";
                core.NewWindowRequested += (_, e) =>
                {
                    e.Handled = true;
                    if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && u.Scheme == "https") core.Navigate(u.AbsoluteUri);
                };
                var credencial = CofreGemini.Ler(RaizGeminiWeb);
                using var temporarios = new TemporariosGemini(RaizGeminiWeb, entradaReal?.PreservarDiagnostico == true);
                var gemini = new GeminiWebView(core, credencial, temporarios.Pasta);
                core.Navigate(GeminiWebView.Endereco);
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    if (await gemini.EstadoAsync(ct) is { } atual)
                    {
                        if (atual.NoGemini && atual.Campo && !atual.Verificacao) break;
                        if (atual.Verificacao)
                        {
                            estado.Text = "Conclua a verificação solicitada pela conta Google na janela abaixo.";
                            if (analisar) NR.SituacaoGeminiWeb.Text = estado.Text;
                        }
                        else if (atual.Login)
                        {
                            var msgAuto = await gemini.TentarLoginAutomaticoAsync(atual, ct);
                            estado.Text = msgAuto ?? "Entre na sua conta Google no Gemini Web para continuar.";
                            if (analisar) NR.SituacaoGeminiWeb.Text = estado.Text;
                        }
                    }
                    await Task.Delay(700, ct);
                }
                gemini.ConfirmarSessao();
                estado.Text = "Gemini Web conectado.";
                PaginaDeAjustes.SituacaoGeminiWeb.Text = "Sessão do Gemini Web ativa no Editor.";
                if (!analisar)
                {
                    temporarios.EntregaCompleta = true;
                    return;
                }

                var progresso = new Progress<string>(mensagem => { if (!ct.IsCancellationRequested) estado.Text = NR.SituacaoGeminiWeb.Text = mensagem; });
                var ferramentas = GeminiWebAnalise.GarantirFerramentas(Path.Combine(RaizGeminiWeb, "ferramentas"));
                var agente = new GeminiWebAnalise(node!, ferramentas, Path.Combine(RaizGeminiWeb, "perfil-webview2"), ajustes.PastaKitEfetiva)
                {
                    SolicitarNoWebView = (etapa, pedido, anexos, novaConversa, exigirJson, token) =>
                        SolicitarGeminiNaTelaAsync(gemini, etapa, pedido, anexos, novaConversa, exigirJson, progresso, token),
                };
                resultado = await Task.Run(() => agente.AnalisarProcessoAsync(temporarios, entradaReal!, progresso, ct), ct);
                pedidosNR.Enviado(entradaReal!.Processo.Pasta, entradaReal.PedidoTexto);
                NR.SituacaoGeminiWeb.Text = $"Relatório editável gerado · {resultado.Modelo} ({resultado.Modo}).";
                dialogo.Hide();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            { if (analisar && !fechada) NR.SituacaoGeminiWeb.Text = "Análise do Gemini Web cancelada."; }
            catch (Exception e)
            {
                estado.Text = e is IOException or InvalidOperationException or InvalidDataException or TimeoutException or System.Text.Json.JsonException
                    ? e.Message : "O Gemini Web não pôde continuar neste WebView.";
                if (analisar) NR.SituacaoGeminiWeb.Text = estado.Text;
                dialogo.CloseButtonText = "Fechar";
            }
        }
    }

    Task<GeminiWebAnalise.RespostaGemini> SolicitarGeminiNaTelaAsync(
        GeminiWebView gemini,
        string etapa,
        string pedido,
        GeminiWebAnalise.AnexoGemini[] anexos,
        bool novaConversa,
        bool exigirJson,
        IProgress<string>? progresso,
        CancellationToken ct)
    {
        var fim = new TaskCompletionSource<GeminiWebAnalise.RespostaGemini>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(async () =>
        {
            try { fim.TrySetResult(await gemini.SolicitarAsync(etapa, pedido, anexos, novaConversa, exigirJson, progresso, ct)); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { fim.TrySetCanceled(ct); }
            catch (Exception e) { fim.TrySetException(e); }
        })) fim.TrySetException(new InvalidOperationException("O Editor foi fechado durante a análise."));
        return fim.Task;
    }
}
