using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;
using Pmvni.Correio.Instantaneas;

namespace Pmvni.App.Correio.Instantaneas;

public sealed partial class PainelInstantaneas
{
    ContentDialog Dialogo(string titulo, string acao, FrameworkElement conteudo) => new()
    {
        Title = titulo,
        PrimaryButtonText = acao,
        CloseButtonText = "Cancelar",
        XamlRoot = janela.Content.XamlRoot,
        RequestedTheme = ActualTheme,
        Content = conteudo
    };

    async Task<bool> MostrarAsync(ContentDialog dialogo)
    {
        Vida.ThrowIfCancellationRequested();
        VisualDialogos.Preparar(dialogo, dialogo.Title switch
        {
            "Remover conexão" => Glifos.Avisos,
            "Histórico de conversas" => Glifos.Recentes,
            "Nova conexão de conversa" or "Editar conexão" => Glifos.Engrenagem,
            _ => Glifos.Comentario
        });
        using var encerrar = Vida.Register(() => DispatcherQueue.TryEnqueue(dialogo.Hide));
        var resultado = await dialogo.ShowAsync();
        Vida.ThrowIfCancellationRequested();
        return resultado == ContentDialogResult.Primary;
    }

    static TextBlock Dica(string texto) => new() { Text = texto, TextWrapping = TextWrapping.Wrap };

    static TextBlock Aviso()
    {
        var texto = Dica("");
        AutomationProperties.SetLiveSetting(texto, AutomationLiveSetting.Polite);
        return texto;
    }

    static ComboBox OpcoesDe(string rotulo, string[] itens, int indice) => new()
    {
        Header = rotulo, ItemsSource = itens, SelectedIndex = indice, HorizontalAlignment = HorizontalAlignment.Stretch
    };

    async Task<string?> PedirSenhaAsync(PerfilConversa perfil)
    {
        var senha = new PasswordBox { Header = perfil.Protocolo == ProtocoloConversa.Irc ? "Senha SASL (opcional)" : "Senha" };
        var servidor = perfil.Servidor;
        var dialogo = Dialogo("Conectar à conversa", "Conectar", new StackPanel
        {
            Spacing = 10,
            Children =
            {
                Dica(perfil + "\n" + servidor.Usuario + "\n" + servidor.Host + ":" + servidor.Porta + " · " +
                    (servidor.Tls == Tls.Direto ? "TLS direto" : "STARTTLS obrigatório")),
                senha, Dica("Confira o servidor. A senha será usada apenas nesta conexão.")
            }
        });
        try { return await MostrarAsync(dialogo) ? senha.Password : null; }
        finally { senha.Password = ""; }
    }

    void AdicionarPerfil(object sender, RoutedEventArgs e) => Executar(() => ConfigurarAsync(null));
    void EditarPerfil(object sender, RoutedEventArgs e) => Executar(() => ConfigurarAsync(Perfil));

    async Task ConfigurarAsync(PerfilConversa? perfil)
    {
        var nome = new TextBox { Header = "Nome da conexão", Text = perfil?.Nome ?? "", MaxLength = 120 };
        var protocolo = OpcoesDe("Protocolo", ["IRC", "XMPP"], perfil?.Protocolo == ProtocoloConversa.Xmpp ? 1 : 0);
        var host = new TextBox { Header = "Servidor", Text = perfil?.Servidor.Host ?? "", MaxLength = 253 };
        var login = new TextBox { Text = perfil?.Servidor.Usuario ?? "", MaxLength = 1024 };
        var tls = OpcoesDe("Segurança", ["TLS direto", "STARTTLS obrigatório"], perfil?.Servidor.Tls == Tls.StartTls ? 1 : 0);
        var porta = new NumberBox { Header = "Porta", Minimum = 1, Maximum = 65535, Value = perfil?.Servidor.Porta ?? 6697 };
        var erro = Aviso();
        var formulario = new StackPanel { Spacing = 8, Children = { nome, protocolo, host, login, tls, porta, erro } };
        var dialogo = Dialogo(perfil == null ? "Nova conexão de conversa" : "Editar conexão", "Salvar",
            new ScrollViewer
            {
                Content = formulario, MaxHeight = Math.Clamp(janela.Content.XamlRoot.Size.Height - 230, 120, 450),
                Style = VisualDialogos.Estilo("PmvniRolagemFlutuante"), Padding = MotorInterface.RecuoRolagemPainel
            });
        void Ajustar(bool alterou)
        {
            bool irc = protocolo.SelectedIndex == 0;
            login.Header = irc ? "Apelido" : "Endereço XMPP";
            login.PlaceholderText = irc ? "apelido" : "nome@domínio";
            tls.IsEnabled = !irc;
            if (alterou)
            {
                tls.SelectedIndex = irc ? 0 : 1;
                porta.Value = irc ? 6697 : 5222;
            }
        }
        protocolo.SelectionChanged += (_, _) => Ajustar(true);
        tls.SelectionChanged += (_, _) => porta.Value = protocolo.SelectedIndex == 0 ? 6697 :
            tls.SelectedIndex == 0 ? 5223 : 5222;
        Ajustar(false);
        ProvedorCorreio? novo = null;
        dialogo.PrimaryButtonClick += (_, args) =>
        {
            try
            {
                if (!double.IsInteger(porta.Value)) throw new ArgumentException("Informe uma porta inteira de 1 a 65535.");
                var servidor = new Servidor(host.Text.Trim(), (int)porta.Value, login.Text.Trim(),
                    tls.SelectedIndex == 0 ? Tls.Direto : Tls.StartTls);
                novo = new PerfilConversa(perfil?.Id ?? Guid.NewGuid().ToString("N"), nome.Text.Trim(),
                    perfil?.ContaId ?? contaId, protocolo.SelectedIndex == 0 ? ProtocoloConversa.Irc : ProtocoloConversa.Xmpp,
                    servidor).Salvar();
            }
            catch (ArgumentException ex)
            {
                args.Cancel = true;
                erro.Text = ex.Message;
                erro.StartBringIntoView();
            }
        };
        if (!await MostrarAsync(dialogo) || novo == null) return;
        await central.AlterarAsync(p => p with
        {
            Provedores = perfil == null ? [.. p.Provedores, novo]
                : p.Provedores.Select(a => a.Id == perfil.Id && a.Tipo == TipoProvedor.Conversa ? novo : a).ToArray()
        }, Vida);
        Carregar(novo.Id);
    }

    void RemoverPerfil(object sender, RoutedEventArgs e) => Executar(async () =>
    {
        if (Perfil is not { } perfil) return;
        if (!await MostrarAsync(Dialogo("Remover conexão", "Remover",
            Dica($"Remover {perfil.Nome} das conexões deste computador? O histórico anterior será preservado.")))) return;
        await central.AlterarAsync(p => p with
        {
            Provedores = p.Provedores.Where(a => a.Id != perfil.Id || a.Tipo != TipoProvedor.Conversa).ToArray()
        }, Vida);
        Carregar();
    });

    void NovaConversa(object sender, RoutedEventArgs e) => Executar(async () =>
    {
        if (Perfil is not { } perfil || !Online) return;
        bool irc = perfil.Protocolo == ProtocoloConversa.Irc;
        var sala = new CheckBox { Content = irc ? "Entrar em um canal" : "Entrar em uma sala" };
        var endereco = new TextBox { Header = irc ? "Apelido ou canal" : "Endereço XMPP",
            PlaceholderText = irc ? "apelido ou #canal" : "nome@domínio" };
        var erro = Aviso();
        var dialogo = Dialogo("Nova conversa", "Abrir", new StackPanel { Spacing = 8, Children = { endereco, sala, erro } });
        if (irc) endereco.TextChanged += (_, _) => sala.IsChecked = endereco.Text.TrimStart().FirstOrDefault() is '#' or '&';
        dialogo.PrimaryButtonClick += (_, args) =>
        {
            try { perfil.ValidarDestino(endereco.Text.Trim(), sala.IsChecked == true); }
            catch (ArgumentException ex)
            {
                args.Cancel = true;
                erro.Text = ex.Message;
                erro.StartBringIntoView();
            }
        };
        if (!await MostrarAsync(dialogo) || !Online) return;
        var alvo = Obter(endereco.Text.Trim(), sala.IsChecked == true);
        Selecionar(alvo);
        if (alvo.Sala && !alvo.Participando) await ParticiparAsync(alvo);
        Texto.Focus(FocusState.Programmatic);
    });
}
