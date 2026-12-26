using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio.Composicao;

namespace Pmvni.App.Correio.Composicao;

internal static class AutorizacaoOpenPgp
{
    internal static async Task<string?> PedirAsync(XamlRoot raiz, RevisaoOpenPgp pedido, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        static TextBlock Texto(string valor) => new() { Text = valor, TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Left, IsTextSelectionEnabled = true };
        var campos = new StackPanel { Spacing = 6, MaxWidth = 510 };
        void MostrarChave(string rotulo, ChaveOpenPgp chave)
        {
            var resumo = Texto(rotulo + " · " + chave.Endereco);
            resumo.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            var digitos = Texto(chave.Exibir);
            digitos.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas");
            digitos.FontSize = 12;
            campos.Children.Add(new StackPanel { Children = { resumo, digitos } });
        }
        MostrarChave(pedido.Abrir ? "Chave pessoal" : "De", pedido.Minha);
        if (!pedido.Abrir)
        {
            if (pedido.Cifrar && pedido.Destinatarios.Length > 0)
                foreach (var contato in pedido.Destinatarios) MostrarChave("Para", contato);
            else campos.Children.Add(Texto("Para · " + string.Join(", ", pedido.Enderecos)));
            campos.Children.Add(Texto(pedido.Cifrar
                ? "Corpo e anexos serão criptografados. O assunto e os endereços ficam visíveis."
                : "A mensagem será assinada e enviada sem criptografia."));
        }
        var senha = new PasswordBox { Header = "Senha da chave pessoal · uso único", PasswordRevealMode = PasswordRevealMode.Hidden };
        if (pedido.Abrir || pedido.Assinar) campos.Children.Add(senha);
        var confirmar = new CheckBox { Content = new TextBlock { TextWrapping = TextWrapping.Wrap,
            Text = pedido.Cifrar ? "Conferi os destinatários e as chaves." : "Conferi os destinatários e a assinatura." } };
        if (!pedido.Abrir) campos.Children.Add(confirmar);
        var dialogo = new ContentDialog
        {
            XamlRoot = raiz,
            RequestedTheme = (raiz.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
            Title = pedido.Abrir ? "Abrir com OpenPGP" : "Enviar com OpenPGP",
            Content = new ScrollViewer
            {
                Content = campos, Style = VisualDialogos.Estilo("PmvniRolagemFlutuante"),
                MaxHeight = Math.Clamp(raiz.Size.Height - 205, 125, 540), Padding = new Thickness(3, 3, 15, 3)
            },
            PrimaryButtonText = pedido.Abrir ? "Abrir" : pedido.Assinar ? "Assinar e enviar" : "Criptografar e enviar",
            IsPrimaryButtonEnabled = pedido.Abrir,
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Close
        };
        confirmar.Checked += (_, _) => dialogo.IsPrimaryButtonEnabled = true;
        confirmar.Unchecked += (_, _) => dialogo.IsPrimaryButtonEnabled = false;
        VisualDialogos.Preparar(dialogo, Glifos.Certificado);
        var fila = dialogo.DispatcherQueue;
        using var cancelar = ct.Register(() => fila.TryEnqueue(dialogo.Hide));
        try
        {
            if (await dialogo.ShowAsync() != ContentDialogResult.Primary || !pedido.Abrir && confirmar.IsChecked != true)
                return null;
            ct.ThrowIfCancellationRequested();
            return pedido.Assinar || pedido.Abrir ? senha.Password : "";
        }
        finally { senha.Password = ""; }
    }
}
