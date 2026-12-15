using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace Pmvni.App;

internal static class NotificacoesWindows
{
    static AppNotificationManager? gerenciador;
    static Action<AssuntoAviso?, string?>? ativarJanela;
    static bool falhaDeEnvioRegistrada;
    static readonly AvisosRecentes recentes = new();
    static readonly FotoAvisoWhatsApp fotos = new(Path.Combine(Pmvni.Composicao.Web.PastaDados.Raiz, "fotos-avisos"));

    internal static void Registrar(Action<AssuntoAviso?, string?> ativar)
    {
        var argumentos = Argumentos.Atual;
        if (Autoteste.Ativo || argumentos.Captura is not null || argumentos.AnexarLeis is not null)
            return;
        try
        {
            fotos.LimparAntigas();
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

    internal static void Mostrar(AssuntoAviso assunto, string titulo, string texto, string? protocolo = null) =>
        Enviar(AvisoDoSistema.Criar(assunto, titulo, texto, protocolo));

    // null: sem entrega. Zero: repetição suprimida. Positivo: ID a remover no Windows.
    internal static uint? Enviar(AvisoDoSistema mensagem, bool silenciosa = false, string? chave = null,
        string? evento = null, string? foto = null)
    {
        if (gerenciador is not { } nativo) return null;
        Uri? retrato = null;
        try
        {
            if (!recentes.Aceitar(mensagem, Environment.TickCount64, evento)) return 0;
            if (mensagem.Assunto == AssuntoAviso.WhatsApp) retrato = fotos.Preparar(foto);
            AppNotification notificacao;
            try
            {
                notificacao = Montar(mensagem, silenciosa, chave, retrato);
                nativo.Show(notificacao);
            }
            catch (Exception e) when (retrato is not null && e is not OutOfMemoryException)
            {
                // Se o Windows recusar a miniatura, entregue os dados de texto na mesma notificação.
                FotoAvisoWhatsApp.Descartar(retrato);
                retrato = null;
                notificacao = Montar(mensagem, silenciosa, chave, null);
                nativo.Show(notificacao);
            }
            if (mensagem.Assunto == AssuntoAviso.WhatsApp) fotos.Substituir(notificacao.Id, retrato);
            return notificacao.Id;
        }
        catch (Exception e)
        {
            FotoAvisoWhatsApp.Descartar(retrato);
            if (falhaDeEnvioRegistrada) return null;
            falhaDeEnvioRegistrada = true;
            RegistroErros.Gravar("envio de notificação do Windows", e);
            return null;
        }
    }

    internal static AppNotification Montar(AvisoDoSistema mensagem, bool silenciosa, string? chave, Uri? foto)
    {
        var assunto = mensagem.Assunto.ToString();
        var destino = AvisoDoSistema.Destino(mensagem.Assunto);
        var botao = new AppNotificationButton(destino.Acao).AddArgument("assunto", assunto);
        var aviso = new AppNotificationBuilder()
            .AddText(mensagem.Titulo).AddText(mensagem.Mensagem)
            .AddArgument("assunto", assunto);
        if (chave is not null)
        {
            aviso.AddArgument("chave", chave);
            botao.AddArgument("chave", chave);
        }
        aviso.AddButton(botao);
        // Atualizações e a conversa mais recente substituem o aviso anterior.
        if (mensagem.Assunto is AssuntoAviso.WhatsApp or AssuntoAviso.Atualizacao)
            aviso.SetTag(assunto);
        if (silenciosa) aviso.MuteAudio();
        if (mensagem.Assunto == AssuntoAviso.WhatsApp && foto is { IsFile: true, IsUnc: false })
            aviso.SetAppLogoOverride(foto, AppNotificationImageCrop.Circle);
        return aviso.BuildNotification();
    }

    internal static async Task RemoverAsync(uint id)
    {
        if (gerenciador is not { } nativo || id == 0) return;
        try { await nativo.RemoveByIdAsync(id); }
        catch (Exception e) { RegistroErros.Gravar("remoção de notificação do Windows", e); }
        finally { fotos.Remover(id); }
    }

    static void AoInvocar(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        var argumentos = args.Arguments;
        var assunto = argumentos.TryGetValue("assunto", out var valor) ? AvisoDoSistema.Identificar(valor) :
            argumentos.TryGetValue("modulo", out var anterior) && anterior == nameof(Modulo.WhatsApp) ? AssuntoAviso.WhatsApp : (AssuntoAviso?)null;
        ativarJanela?.Invoke(assunto, argumentos.TryGetValue("chave", out var chave) ? chave : null);
    }

    internal static void Encerrar()
    {
        fotos.Substituir(0, null);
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
