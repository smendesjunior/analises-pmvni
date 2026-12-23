#if PMVNI_DEEPSEEK_DEV
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;
using Pmvni.Composicao.Web;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    CancellationTokenSource? operacaoDeepSeek;
    string RaizDeepSeek => Path.Combine(PastaDados.Raiz, "deepseek-chat-dev");

    DeepSeekChatDev CriarDeepSeek()
    {
        var componentes = Path.Combine(AppContext.BaseDirectory, "DeepSeekChat");
        if (!File.Exists(Path.Combine(componentes, "chat.mjs")) ||
            !File.Exists(Path.Combine(componentes, "node_modules", "playwright", "package.json")))
            throw new InvalidOperationException("Extraia o pacote do Editor por inteiro. A pasta DeepSeekChat precisa ficar junto ao executável.");
        return new(pecasAgentes.Node ?? "node.exe", componentes, Path.Combine(RaizDeepSeek, "perfil"), ajustes.PastaKitEfetiva);
    }

    void IniciarDeepSeekNosAjustes()
    {
        var p = PaginaDeAjustes;
        p.CartaoDeepSeekChat.Visibility = Visibility.Visible;
        p.LoginDeepSeekChat.Click += async (_, _) => await ExecutarDeepSeekAsync(login: true);
        Closed += (_, _) => operacaoDeepSeek?.Cancel();
    }

    void IniciarDeepSeekNoRelatorio()
    {
        NR.CartaoDeepSeekChat.Visibility = Visibility.Visible;
        NR.BotaoDeepSeekChat.Click += async (_, _) => await ExecutarDeepSeekAsync(login: false);
        NR.CancelarDeepSeekChat.Click += (_, _) => operacaoDeepSeek?.Cancel();
    }

    async Task ExecutarDeepSeekAsync(bool login)
    {
        if (operacaoDeepSeek is not null || fechada) return;
        using var cancelar = new CancellationTokenSource();
        operacaoDeepSeek = cancelar;
        PaginaDeAjustes.LoginDeepSeekChat.IsEnabled = NR.BotaoDeepSeekChat.IsEnabled = false;
        NR.CancelarDeepSeekChat.Visibility = login ? Visibility.Collapsed : Visibility.Visible;
        var texto = login ? PaginaDeAjustes.SituacaoDeepSeekChat : NR.SituacaoDeepSeekChat;
        var progresso = new Progress<string>(mensagem =>
        {
            if (!fechada && ReferenceEquals(operacaoDeepSeek, cancelar)) texto.Text = mensagem;
        });
        try
        {
            var agente = CriarDeepSeek();
            texto.Text = login ? "Conclua o login e feche a janela do Edge." : "Preparando o processo fictício e a consulta ao QGIS…";
            if (login)
            {
                await agente.EntrarAsync(progresso, cancelar.Token);
                if (!fechada) texto.Text = "Janela do DeepSeek fechada. Volte a Novo relatório para testar a sessão.";
                return;
            }
            var resultado = await Task.Run(() => agente.AnalisarFicticioAsync(RaizDeepSeek, progresso, cancelar.Token), cancelar.Token);
            if (!fechada)
            {
                texto.Text = $"Relatório editável gerado · {resultado.Modo}.";
                await AbrirRelatorioProntoAsync(resultado.Arquivo);
            }
        }
        catch (OperationCanceledException) when (cancelar.IsCancellationRequested)
        {
            if (!fechada) texto.Text = "Operação do DeepSeek cancelada.";
        }
        catch (Exception erro) when (erro is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {
            if (!fechada) texto.Text = erro.Message;
        }
        finally
        {
            operacaoDeepSeek = null;
            if (!fechada)
            {
                PaginaDeAjustes.LoginDeepSeekChat.IsEnabled = NR.BotaoDeepSeekChat.IsEnabled = true;
                NR.CancelarDeepSeekChat.Visibility = Visibility.Collapsed;
            }
        }
    }
}
#endif
