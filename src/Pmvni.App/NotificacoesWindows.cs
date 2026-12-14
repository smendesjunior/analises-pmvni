using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace Pmvni.App;

internal static class NotificacoesWindows
{
    static AppNotificationManager? gerenciador;
    static Action<Modulo?>? ativarJanela;
    static bool falhaDeEnvioRegistrada;

    internal static void Registrar(Action<Modulo?> ativar)
    {
        var argumentos = Argumentos.Atual;
        if (Autoteste.Ativo || argumentos.Captura is not null || argumentos.AnexarLeis is not null)
            return;
        try
        {
            if (!AppNotificationManager.IsSupported()) return;
            var nativo = AppNotificationManager.Default;
            ativarJanela = ativar;
            nativo.NotificationInvoked += AoInvocar;
            try { nativo.Register(); }
            catch
            {
                nativo.NotificationInvoked -= AoInvocar;
                ativarJanela = null;
                throw;
            }
            gerenciador = nativo;
        }
        catch (Exception e) { RegistroErros.Gravar("registro das notificações do Windows", e); }
    }

    internal static uint? Mostrar(string titulo, string texto, Modulo? destino = null, bool silenciosa = false)
    {
        if (gerenciador is not { } nativo) return null;
        try
        {
            var aviso = new AppNotificationBuilder().AddText(titulo).AddText(texto);
            if (destino is { } modulo) aviso.AddArgument("modulo", modulo.ToString()).SetTag(modulo.ToString());
            if (silenciosa) aviso.MuteAudio();
            var notificacao = aviso.BuildNotification();
            nativo.Show(notificacao);
            return notificacao.Id;
        }
        catch (Exception e)
        {
            if (falhaDeEnvioRegistrada) return null;
            falhaDeEnvioRegistrada = true;
            RegistroErros.Gravar("envio de notificação do Windows", e);
            return null;
        }
    }

    internal static async Task RemoverAsync(uint id)
    {
        if (gerenciador is not { } nativo || id == 0) return;
        try { await nativo.RemoveByIdAsync(id); }
        catch (Exception e) { RegistroErros.Gravar("remoção de notificação do Windows", e); }
    }

    static void AoInvocar(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        var destino = args.Arguments.TryGetValue("modulo", out var m) && m == nameof(Modulo.WhatsApp);
        ativarJanela?.Invoke(destino ? Modulo.WhatsApp : null);
    }

    internal static void Encerrar()
    {
        if (gerenciador is not { } nativo) return;
        gerenciador = null;
        ativarJanela = null;
        try
        {
            nativo.NotificationInvoked -= AoInvocar;
            nativo.Unregister();
        }
        catch (Exception e) { RegistroErros.Gravar("encerramento das notificações do Windows", e); }
    }
}
