using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    DispatcherTimer? fecharAvisoInternoWhatsApp;
    string? chaveInternaWhatsApp;

    static bool UsarBannerInterno(Modulo modulo, bool ativa, bool visivel) =>
        ativa && visivel && modulo != Modulo.WhatsApp;

    uint? EnviarAvisoWhatsApp(AvisoDoSistema mensagem, bool silenciosa = false, string? chave = null,
        string? evento = null, string? foto = null)
    {
        // Com outra página em primeiro plano, mostre um único aviso dentro do Editor.
        // Em segundo plano deixe o Windows decidir quando exibir o banner nativo.
        var local = !fechada && UsarBannerInterno(moduloAtual, janelaAtiva, JanelaDesenhada());
        var id = NotificacoesWindows.Enviar(mensagem, silenciosa, chave, evento, foto, somenteCentral: local);
        if (local && id != 0) MostrarAvisoInternoWhatsApp(mensagem, chave, foto);
        return id;
    }

    static ImageIconSource? IconeDoContatoWhatsApp(string? foto)
    {
        if (FotoAvisoWhatsApp.Decodificar(foto) is not { } png) return null;
        try
        {
            using var fluxo = new MemoryStream(png, writable: false);
            var imagem = new BitmapImage();
            imagem.SetSource(fluxo.AsRandomAccessStream());
            return new ImageIconSource { ImageSource = imagem };
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    void MostrarAvisoInternoWhatsApp(AvisoDoSistema mensagem, string? chave, string? foto = null)
    {
        if (fecharAvisoInternoWhatsApp == null)
        {
            fecharAvisoInternoWhatsApp = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            fecharAvisoInternoWhatsApp.Tick += (_, _) => FecharAvisoInternoWhatsApp();
        }
        fecharAvisoInternoWhatsApp.Stop();
        chaveInternaWhatsApp = chave;
        AvisoInternoWhatsApp.IconSource = IconeDoContatoWhatsApp(foto);
        AvisoInternoWhatsApp.Title = mensagem.Titulo;
        AvisoInternoWhatsApp.Message = mensagem.Mensagem;
        AvisoInternoWhatsApp.IsOpen = true;
        fecharAvisoInternoWhatsApp.Start();
    }

    void AbrirWhatsAppPeloAviso(object sender, RoutedEventArgs args) =>
        AbrirPorAviso(AssuntoAviso.WhatsApp, chaveInternaWhatsApp);

    void FecharAvisoInternoWhatsApp()
    {
        fecharAvisoInternoWhatsApp?.Stop();
        AvisoInternoWhatsApp.IsOpen = false;
    }

    void AoFecharAvisoInternoWhatsApp(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (sender.IsOpen) return;
        fecharAvisoInternoWhatsApp?.Stop();
        chaveInternaWhatsApp = null;
        sender.IconSource = null;
        sender.Title = sender.Message = "";
    }

    internal void AbrirPorAviso(AssuntoAviso assunto, string? chave) => Soltar(() => TentarAsync(async () =>
    {
        var destino = AvisoDoSistema.Destino(assunto);
        if (fechada || !Faixas.Disponiveis.Contains(destino.Modulo)) return;
        // A troca normal preserva a confirmação antes de sair de um despacho em edição.
        if (destino.Categoria is { } categoria) await IrParaCategoriaAsync(categoria);
        else await MudarModuloAsync(destino.Modulo);
        if (fechada || moduloAtual != destino.Modulo) return;
        if (assunto == AssuntoAviso.Correio) await AbrirAvisoCorreioAsync(chave);
        // Um clique atrasado não deve abrir outra conversa que acabou de chegar.
        if (assunto == AssuntoAviso.WhatsApp && chave == chaveDoAvisoWhatsApp)
            EncerrarAvisoWhatsApp(clicado: chave is not null);
    }));
}
