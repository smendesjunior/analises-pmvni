using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Dispatching;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    void AtualizarResumoVidro()
    {
        if (ajustesCriados?.ResumoVidro is not { } resumo) return;
        var vidro = ajustes.Transparencia ? $"{ajustes.Vidro}% · {ajustes.Desfoque} px" : "Sem transparência";
        resumo.Text = $"{vidro} · " + (ajustes.Animacoes ? "Com animações" : "Sem animações");
    }

    void AlternarTemaRapido(object sender, RoutedEventArgs args) =>
        EscolherTema(Raiz.ActualTheme == ElementTheme.Dark ? "claro" : "escuro");

    void AtualizarIconeTema()
    {
        var escuro = Raiz.ActualTheme == ElementTheme.Dark;
        var acao = escuro ? "Usar tema claro" : "Usar tema escuro";
        AutomationProperties.SetName(BotaoTemaRapido, acao);
        ToolTipService.SetToolTip(BotaoTemaRapido, acao);
        var glifo = escuro ? Glifos.TemaClaro : Glifos.TemaEscuro;
        if (IconeTemaRapido.IsLoaded) Movimento.TrocarGlifo(IconeTemaRapido, glifo);
        else IconeTemaRapido.Glyph = glifo;
    }

    internal void AbrirAparencia(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement origem) CriarPainelAparencia().ShowAt(origem);
    }

    Flyout CriarPainelAparencia()
    {
        var painel = new StackPanel { Width = Math.Clamp(Raiz.ActualWidth - 96, 224, 342), Spacing = 9 };
        var rolagem = new ScrollViewer { Content = painel, MaxHeight = Math.Max(170, Raiz.ActualHeight - 125),
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var camada = new Grid { Children = { rolagem } };
        var janela = PartesDoMotor.CriarFlyout(camada, FlyoutPlacementMode.BottomEdgeAlignedRight);
        janela.XamlRoot = Raiz.XamlRoot;
        static Style Estilo(string k) => (Style)Application.Current.Resources[k];
        static TextBlock Texto(string nome, string estilo = "PmvniTextoCorpo") =>
            new() { Text = nome, Style = Estilo(estilo), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        static Grid Linha(FrameworkElement a, FrameworkElement b)
        {
            var g = new Grid { ColumnSpacing = 8, MinHeight = 36 };
            g.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            g.Children.Add(a);
            Grid.SetColumn(b, 1);
            g.Children.Add(b);
            return g;
        }
        var divisorias = new List<Grid>();
        ToggleSwitch Opcao(string nome, string glifo)
        {
            var entrada = new ToggleSwitch { OffContent = "", OnContent = "", MinWidth = 0,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(entrada, nome);
            var legenda = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
            legenda.Children.Add(new FontIcon { Glyph = glifo, Style = Estilo("PmvniIconeAcao") });
            legenda.Children.Add(Texto(nome));
            var linha = Linha(legenda, entrada);
            linha.BorderBrush = AparenciaDoMotor.Pincel(Raiz, "CardStrokeColorDefaultBrush");
            linha.BorderThickness = MotorInterface.BordaSuperior;
            divisorias.Add(linha);
            painel.Children.Add(linha);
            return entrada;
        }
        painel.Children.Add(Texto("Aparência e movimento", "PmvniTituloFlutuante"));
        var escuro = Opcao("Tema escuro", Glifos.Tema);
        var animar = Opcao("Animações", Glifos.Situacao);
        var vidro = Opcao("Transparência", Glifos.CamadasMapa);
        var regulagem = new StackPanel { Spacing = 2 };
        (Slider controle, TextBlock valor) Regua(string nome, int maximo)
        {
            var valor = Texto("", "PmvniTextoForte");
            regulagem.Children.Add(Linha(Texto(nome), valor));
            var entrada = new Slider { Minimum = 0, Maximum = maximo, StepFrequency = 1, TickPlacement = TickPlacement.None };
            AutomationProperties.SetName(entrada, nome);
            regulagem.Children.Add(entrada);
            return (entrada, valor);
        }
        var op = Regua("Transparência do vidro", Ajustes.VidroPadrao);
        var blur = Regua("Desfoque", Ajustes.DesfoqueMaximo);
        painel.Children.Add(new Border { Style = Estilo("PmvniSuperficieCartaoSobreVidro"), Padding = new Thickness(14, 6, 14, 8), Child = regulagem });
        var aviso = Texto("", "PmvniAjusteAjuda");
        painel.Children.Add(aviso);
        var reset = new Button { Content = "Restaurar padrão", Style = Estilo("PmvniBaseDiscreto") };
        var fim = new Button { Content = "Concluir", Style = Estilo("PmvniBaseDestaque") };
        IconeDeAcao.SetGlifo(reset, Glifos.Restaurar);
        AutomationProperties.SetAutomationId(reset, "RestaurarAparencia");
        painel.Children.Add(Linha(reset, fim));
        var gravar = DispatcherQueue.CreateTimer();
        gravar.IsRepeating = false;
        gravar.Interval = TimeSpan.FromMilliseconds(260);
        bool sincronizando = false, pendente = false;
        void MostrarValores()
        {
            op.valor.Text = $"{ajustes.Vidro}%";
            blur.valor.Text = $"{ajustes.Desfoque} px";
            op.controle.IsEnabled = blur.controle.IsEnabled = vidro.IsOn;
            aviso.Text = vidro.IsOn && !Movimento.TransparenciaPermitida ? "O Windows está reduzindo a transparência." :
                animar.IsOn && !Movimento.Permitido ? "O Windows está reduzindo o movimento." : "";
            aviso.Visibility = aviso.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            AtualizarResumoVidro();
        }
        void Sincronizar()
        {
            sincronizando = true;
            escuro.IsOn = Raiz.ActualTheme == ElementTheme.Dark;
            vidro.IsOn = ajustes.Transparencia;
            animar.IsOn = ajustes.Animacoes;
            op.controle.Value = ajustes.Vidro;
            blur.controle.Value = ajustes.Desfoque;
            MostrarValores();
            sincronizando = false;
        }
        void Atualizar()
        {
            if (sincronizando) return;
            ajustes.Transparencia = vidro.IsOn;
            ajustes.Animacoes = animar.IsOn;
            ajustes.Vidro = (int)Math.Round(op.controle.Value);
            ajustes.Desfoque = (int)Math.Round(blur.controle.Value);
            AparenciaDoMotor.Definir(ajustes);
            MostrarValores();
            pendente = true;
            gravar.Stop();
            gravar.Start();
        }
        void Salvar()
        {
            gravar.Stop();
            if (pendente) { pendente = false; SalvarAjustes(); }
        }
        Sincronizar();
        gravar.Tick += (_, _) => Salvar();
        escuro.Toggled += (_, _) => { if (!sincronizando) EscolherTema(escuro.IsOn ? "escuro" : "claro"); };
        animar.Toggled += (_, _) => Atualizar();
        vidro.Toggled += (_, _) => Atualizar();
        op.controle.ValueChanged += (_, _) => Atualizar();
        blur.controle.ValueChanged += (_, _) => Atualizar();
        reset.Click += (_, _) =>
        {
            ajustes.Transparencia = ajustes.Animacoes = true;
            ajustes.Vidro = Ajustes.VidroPadrao;
            ajustes.Desfoque = Ajustes.DesfoquePadrao;
            EscolherTema("sistema");
            Sincronizar();
            Atualizar();
        };
        void AtualizarDivisorias(FrameworkElement _, object __)
        {
            var borda = AparenciaDoMotor.Pincel(Raiz, "CardStrokeColorDefaultBrush");
            foreach (var d in divisorias) d.BorderBrush = borda;
            if (!sincronizando)
            {
                sincronizando = true;
                escuro.IsOn = Raiz.ActualTheme == ElementTheme.Dark;
                sincronizando = false;
            }
        }
        Raiz.ActualThemeChanged += AtualizarDivisorias;
        fim.Click += (_, _) => janela.Hide();
        janela.Closed += (_, _) => { Raiz.ActualThemeChanged -= AtualizarDivisorias; Salvar(); };
        return janela;
    }
}
