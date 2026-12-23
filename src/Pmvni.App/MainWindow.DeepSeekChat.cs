#if PMVNI_DEEPSEEK_DEV
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Pmvni.Agentes;
using Pmvni.Composicao.Web;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    CancellationTokenSource? operacaoDeepSeek;
    Task<CoreWebView2Environment>? ambienteDeepSeek;
    string RaizDeepSeek => Path.Combine(PastaDados.Raiz, "deepseek-chat");

    Task<CoreWebView2Environment> AmbienteDeepSeekAsync()
    {
        if (ambienteDeepSeek is { IsFaulted: true } or { IsCanceled: true }) ambienteDeepSeek = null;
        return ambienteDeepSeek ??= CoreWebView2Environment.CreateWithOptionsAsync(string.Empty,
            Path.Combine(RaizDeepSeek, "perfil-webview2"), null).AsTask();
    }

    void IniciarDeepSeekNosAjustes()
    {
        var p = PaginaDeAjustes;
        p.CartaoDeepSeekChat.Visibility = Visibility.Visible;
        var anterior = CofreDeepSeek.Ler(RaizDeepSeek);
        p.LoginAutomaticoDeepSeek.IsChecked = anterior is not null;
        p.EmailDeepSeek.Text = anterior?.Usuario ?? "";
        p.SenhaDeepSeek.PlaceholderText = anterior is null ? "" : "Senha armazenada";
        p.SalvarLoginDeepSeek.Click += (_, _) => SalvarLoginDeepSeek();
        p.LoginDeepSeekChat.Click += async (_, _) => await MostrarDeepSeekAsync(analisar: false);
        Closed += (_, _) => operacaoDeepSeek?.Cancel();
    }

    void SalvarLoginDeepSeek()
    {
        var p = PaginaDeAjustes;
        try
        {
            if (p.LoginAutomaticoDeepSeek.IsChecked == true)
            {
                CofreDeepSeek.Salvar(RaizDeepSeek, p.EmailDeepSeek.Text, p.SenhaDeepSeek.Password);
                p.SenhaDeepSeek.PlaceholderText = "Senha armazenada";
                p.SituacaoDeepSeekChat.Text = "Login automático ativado.";
            }
            else
            {
                CofreDeepSeek.Remover(RaizDeepSeek);
                p.SenhaDeepSeek.PlaceholderText = "";
                p.SituacaoDeepSeekChat.Text = "Login automático desativado. O chat mantém a sessão que já estiver ativa.";
            }
            p.SenhaDeepSeek.Password = "";
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        { p.SituacaoDeepSeekChat.Text = e.Message; }
    }

    void IniciarDeepSeekNoRelatorio()
    {
        NR.CartaoDeepSeekChat.Visibility = Visibility.Visible;
        NR.BotaoDeepSeekChat.Click += async (_, _) => await MostrarDeepSeekAsync(analisar: true);
        NR.CancelarDeepSeekChat.Click += (_, _) => operacaoDeepSeek?.Cancel();
    }

    async Task MostrarDeepSeekAsync(bool analisar)
    {
        if (operacaoDeepSeek is not null || fechada) return;
        DeepSeekChatDev.EntradaProcessoReal? entradaReal = null;
        if (analisar)
        {
            NR.AvisoMensagem.IsOpen = false;
            NR.AvisoResultado.IsOpen = false;
            if (processoNR is null || !Directory.Exists(processoNR.Pasta))
            {
                MostrarMensagem(InfoBarSeverity.Warning, "Selecione o processo", "Escolha o processo no campo acima e confira as peças antes de analisar com o DeepSeek.");
                return;
            }
            await LerPecasAsync();
            var anexos = anexosNR.Select(x => (x.Origem, x.Destino)).ToList();
            var pastaQgis = await ajustes.ResolverPastaQgisAsync();
            entradaReal = new DeepSeekChatDev.EntradaProcessoReal(processoNR, anexos, PedidoTexto, pastaQgis);
        }
        using var cancelar = new CancellationTokenSource();
        var ct = cancelar.Token;
        operacaoDeepSeek = cancelar;
        PaginaDeAjustes.LoginDeepSeekChat.IsEnabled = NR.BotaoDeepSeekChat.IsEnabled = false;

        var web = new WebView2();
        var estado = new TextBlock { Text = "Abrindo o DeepSeek Chat…", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        var painel = new Grid();
        painel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        painel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        painel.Children.Add(estado);
        Grid.SetRow(web, 1);
        painel.Children.Add(web);
        void Dimensionar() { painel.Width = Math.Clamp(Raiz.ActualWidth - 112, 240, 1120); painel.Height = Math.Clamp(Raiz.ActualHeight - 224, 220, 680); }
        Dimensionar();
        void AoRedimensionar(object sender, SizeChangedEventArgs e) => Dimensionar();
        Raiz.SizeChanged += AoRedimensionar;

        var dialogo = new ContentDialog
        {
            XamlRoot = Raiz.XamlRoot, RequestedTheme = Raiz.ActualTheme, Title = "DeepSeek Chat", Content = painel,
            CloseButtonText = analisar ? "Cancelar" : "Fechar",
        };
        dialogo.Resources["ContentDialogMaxWidth"] = 1200d;
        dialogo.Resources["ContentDialogMaxHeight"] = 840d;
        DeepSeekChatDev.Resultado? resultado = null;
        Task? trabalho = null;
        dialogo.Opened += (_, _) => trabalho = ExecutarAsync();
        dialogo.Closing += (_, _) => cancelar.Cancel();
        try
        {
            await dialogo.ShowAsync();
            if (trabalho is not null) await trabalho;
        }
        finally
        {
            cancelar.Cancel();
            Raiz.SizeChanged -= AoRedimensionar;
            web.Close();
            operacaoDeepSeek = null;
            if (!fechada) PaginaDeAjustes.LoginDeepSeekChat.IsEnabled = NR.BotaoDeepSeekChat.IsEnabled = true;
        }
        if (resultado is not null && !fechada)
            await AbrirRelatorioProntoAsync(resultado.Arquivo);

        async Task ExecutarAsync()
        {
            try
            {
                var ambiente = await AmbienteDeepSeekAsync().WaitAsync(ct);
                await web.EnsureCoreWebView2Async(ambiente).AsTask().WaitAsync(ct);
                var core = web.CoreWebView2;
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsWebMessageEnabled = false;
                core.Settings.IsPasswordAutosaveEnabled = false;
                core.Settings.IsGeneralAutofillEnabled = false;
                core.NavigationStarting += (_, e) => e.Cancel = !Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) || u.Scheme != "https";
                core.NewWindowRequested += (_, e) =>
                {
                    e.Handled = true;
                    if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && u.Scheme == "https") core.Navigate(u.AbsoluteUri);
                };
                var credencial = CofreDeepSeek.Ler(RaizDeepSeek);
                var chat = new DeepSeekWebView(core, credencial);
                core.Navigate(DeepSeekWebView.Endereco);
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    if (await chat.EstadoAsync(ct) is { } atual)
                    {
                        if (atual.Campo && !string.IsNullOrEmpty(atual.Modo) && !atual.Verificacao) break;
                        if (atual.Verificacao)
                        {
                            estado.Text = "Conclua a verificação solicitada pelo DeepSeek.";
                            if (analisar) NR.SituacaoDeepSeekChat.Text = estado.Text;
                        }
                        else if (atual.Login)
                        {
                            estado.Text = "Entre no DeepSeek Chat para continuar.";
                            if (await chat.TentarLoginAsync(ct))
                                estado.Text = "Aguardando o login automático…";
                            if (analisar) NR.SituacaoDeepSeekChat.Text = estado.Text;
                        }
                    }
                    await Task.Delay(600, ct);
                }
                chat.ConfirmarSessao();
                estado.Text = "DeepSeek Chat conectado.";
                PaginaDeAjustes.SituacaoDeepSeekChat.Text = "Sessão do DeepSeek ativa no Editor.";
                if (!analisar) return;

                var ferramentas = DeepSeekChatDev.GarantirFerramentas(Path.Combine(RaizDeepSeek, "ferramentas"));
                var agente = new DeepSeekChatDev(pecasAgentes.Node ?? "node.exe", ferramentas, Path.Combine(RaizDeepSeek, "perfil-webview2"), ajustes.PastaKitEfetiva)
                {
                    SolicitarNoWebView = (etapa, pedido, anexos, token) => SolicitarNaTelaAsync(chat, etapa, pedido, anexos, token),
                };
                var progresso = new Progress<string>(mensagem => { if (!ct.IsCancellationRequested) estado.Text = NR.SituacaoDeepSeekChat.Text = mensagem; });
                resultado = await Task.Run(() => agente.AnalisarProcessoAsync(RaizDeepSeek, entradaReal!, progresso, ct), ct);
                NR.SituacaoDeepSeekChat.Text = $"Relatório editável gerado · {resultado.Modo}.";
                dialogo.Hide();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            { if (analisar && !fechada) NR.SituacaoDeepSeekChat.Text = "Análise do DeepSeek cancelada."; }
            catch (Exception e)
            {
                estado.Text = e is IOException or InvalidOperationException or InvalidDataException or TimeoutException or System.Text.Json.JsonException
                    ? e.Message : "O DeepSeek Chat não pôde continuar neste WebView.";
                if (analisar) NR.SituacaoDeepSeekChat.Text = estado.Text;
                dialogo.CloseButtonText = "Fechar";
            }
        }
    }

    Task<DeepSeekChatDev.RespostaChat> SolicitarNaTelaAsync(DeepSeekWebView chat, string etapa, string pedido, DeepSeekChatDev.AnexoChat[] anexos, CancellationToken ct)
    {
        var fim = new TaskCompletionSource<DeepSeekChatDev.RespostaChat>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(async () =>
        {
            try { fim.TrySetResult(await chat.SolicitarAsync(etapa, pedido, anexos, ct)); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { fim.TrySetCanceled(ct); }
            catch (Exception e) { fim.TrySetException(e); }
        })) fim.TrySetException(new InvalidOperationException("O Editor foi fechado durante a análise."));
        return fim.Task;
    }
}
#endif
