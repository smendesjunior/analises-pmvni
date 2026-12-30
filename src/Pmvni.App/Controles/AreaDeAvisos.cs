using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

/// <summary>Uma faixa por área da página. A navegação troca apenas a visibilidade do InfoBar nativo,
/// preservando o fechamento individual, as ações e a gravidade. O progresso tem linha própria.</summary>
public sealed partial class AreaDeAvisos : Grid
{
    public static bool FecharSozinho { get; set; } = true;
    public static TimeSpan TempoParaFechar { get; set; } = TimeSpan.FromSeconds(8);
    // Na primeira linha, alinhe o aviso às bordas da faixa. O conteúdo seguinte já possui recuo próprio.
    public Thickness RecuoAberto { get; set; } = new Thickness(0, 0, 0, 7);
    // Somente falhas com uma orientação explícita para o usuário entram na faixa.
    // As demais continuam reservadas ao registro técnico.
    InfoBar? erroVisivel;
    bool Exibivel(InfoBar i) => i.IsOpen && (i.Severity != InfoBarSeverity.Error || i == erroVisivel);

    internal void DefinirErroVisivel(InfoBar aviso, bool exibir)
    {
        if (!exibir && erroVisivel != aviso) return;
        erroVisivel = exibir ? aviso : null;
        if (aviso.IsOpen) Atualizar(aviso);
    }

    public IReadOnlyList<InfoBar> Abertas => Children.OfType<InfoBar>().Where(Exibivel).ToList();

    readonly NavegacaoAvisos<InfoBar> selecao = new(i => i.Severity switch
    {
        InfoBarSeverity.Error => 2,
        InfoBarSeverity.Warning => 1,
        _ => 0
    });
    readonly StackPanel navegacao = new()
    {
        Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed
    };
    readonly TextBlock contador = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly List<(DependencyObject Alvo, DependencyProperty Propriedade, long Chave)> registros = [];
    readonly List<UIElement> caminho = [];
    DispatcherQueueTimer? relogio;
    InfoBar? temporario;

    public AreaDeAvisos()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        SetColumn(navegacao, 1);
        contador.Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"];
        AutomationProperties.SetLiveSetting(contador, AutomationLiveSetting.Polite);
        navegacao.Children.Add(Seta(-1, Glifos.Voltar, "Aviso anterior"));
        navegacao.Children.Add(contador);
        navegacao.Children.Add(Seta(1, Glifos.Avancar, "Próximo aviso"));
        Loaded += (_, _) => Ligar();
        Unloaded += (_, _) => Desligar();
    }

    Button Seta(int sentido, string glifo, string nome)
    {
        var botao = new Button
        {
            Style = (Style)Application.Current.Resources["PmvniJanelaBotaoIcone"],
            Content = new FontIcon { Glyph = glifo, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }
        };
        AutomationProperties.SetName(botao, nome);
        Dicas.Aplicar(botao, nome, "Mostra o " + nome.ToLowerInvariant() + " sem fechar o atual.");
        botao.Click += (_, _) => Mover(sentido);
        return botao;
    }

    void Mover(int sentido)
    {
        selecao.Mover(sentido);
        Exibir();
    }

    void Observar(DependencyObject alvo, DependencyProperty propriedade, DependencyPropertyChangedCallback callback) =>
        registros.Add((alvo, propriedade, alvo.RegisterPropertyChangedCallback(propriedade, callback)));

    void Desligar()
    {
        PararRelogio();
        foreach (var (alvo, propriedade, chave) in registros) alvo.UnregisterPropertyChangedCallback(propriedade, chave);
        registros.Clear();
        caminho.Clear();
    }

    void Ligar()
    {
        Desligar();
        if (!Children.Contains(navegacao)) Children.Add(navegacao);
        int linha = 0;
        foreach (var filho in Children.OfType<FrameworkElement>())
        {
            if (filho == navegacao) continue;
            if (filho is not InfoBar info)
            {
                if (++linha == RowDefinitions.Count) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                SetRow(filho, linha);
                SetColumnSpan(filho, 2);
                continue;
            }
            Observar(info, InfoBar.IsOpenProperty, (_, _) => Atualizar(info));
            Observar(info, InfoBar.SeverityProperty, (_, _) => Atualizar(info));
            foreach (var propriedade in new[] { InfoBar.TitleProperty, InfoBar.MessageProperty, InfoBar.IsClosableProperty,
                         InfoBar.ActionButtonProperty, InfoBar.ContentProperty, TagProperty })
                Observar(info, propriedade, (_, _) => { if (info == selecao.Atual) Exibir(renovar: true); });
        }
        // As páginas do Editor permanecem carregadas quando se troca de módulo.
        for (DependencyObject? pai = this; pai != null; pai = VisualTreeHelper.GetParent(pai))
            if (pai is UIElement elemento)
            {
                caminho.Add(elemento);
                Observar(elemento, VisibilityProperty, (_, _) => AjustarRelogio());
            }
        Atualizar();
    }

    void Atualizar(InfoBar? mudou = null)
    {
        if (erroVisivel is { } anterior && (!anterior.IsOpen || anterior.Severity != InfoBarSeverity.Error))
            erroVisivel = null;
        selecao.Atualizar(Abertas, mudou != null && Exibivel(mudou) ? mudou : null);
        Exibir(renovar: mudou != null && mudou == selecao.Atual);
    }

    void Exibir(bool renovar = false)
    {
        var atual = selecao.Atual;
        Padding = atual is null ? new Thickness(0) : RecuoAberto;
        foreach (var info in Children.OfType<InfoBar>())
            info.Visibility = info == atual ? Visibility.Visible : Visibility.Collapsed;
        navegacao.Visibility = selecao.TemVarios ? Visibility.Visible : Visibility.Collapsed;
        contador.Text = selecao.Contador;
        AutomationProperties.SetName(contador, selecao.TemVarios ? $"Aviso {contador.Text}. {atual?.Title}" : "");
        AjustarRelogio(renovar);
    }

    void PararRelogio()
    {
        relogio?.Stop();
        relogio = null;
        temporario = null;
    }

    void AjustarRelogio(bool renovar = false)
    {
        var atual = selecao.Atual;
        if (!FecharSozinho || atual is not { IsOpen: true, IsClosable: true, ActionButton: null, Content: null }
            || atual.Tag as string == "fixo" || atual.Severity is not (InfoBarSeverity.Informational or InfoBarSeverity.Success)
            || caminho.Any(c => c.Visibility != Visibility.Visible))
        {
            PararRelogio();
            return;
        }
        if (!renovar && temporario == atual) return;
        PararRelogio();
        temporario = atual;
        var t = relogio = DispatcherQueue.CreateTimer();
        t.Interval = TempoParaFechar;
        t.IsRepeating = false;
        t.Tick += (_, _) =>
        {
            // Um tick já enfileirado pode chegar depois de navegar ou trocar de página.
            if (t != relogio || atual != selecao.Atual) return;
            PararRelogio();
            if (FecharSozinho) atual.IsOpen = false;
        };
        t.Start();
    }

    internal static async Task ConferirAsync()
    {
        var area = new AreaDeAvisos();
        var aviso = new InfoBar { Title = "Relatório incompleto", Severity = InfoBarSeverity.Warning, IsOpen = true };
        var erro = new InfoBar { Title = "dado-privado-do-autoteste", Severity = InfoBarSeverity.Error };
        var consulta = new InfoBar { Title = "Consulta à IA cancelada", IsClosable = true, IsOpen = true };
        var progresso = new ProgressBar();
        area.Children.Add(aviso);
        area.Children.Add(consulta);
        area.Children.Add(erro);
        area.Children.Add(progresso);
        var pagina = new Grid { Children = { area } };
        var janela = new Window { Title = "Autoteste de avisos", Content = pagina };
        try
        {
            App.MostrarJanela(janela);
            for (int i = 0; i < 60 && (!area.IsLoaded || area.ActualWidth == 0); i++) await Task.Delay(25);
            area.UpdateLayout();
            erro.AbrirAviso();
            var registro = File.ReadLines(RegistroErros.ArquivoAvisos).Last();
            if (!erro.IsOpen || erro.Visibility != Visibility.Collapsed || area.Abertas.Contains(erro) ||
                !registro.Contains(nameof(ConferirAsync)) || registro.Contains(erro.Title))
                throw new InvalidOperationException("Uma falha deve gerar apenas um registro técnico e ficar fora da navegação.");
            if (!area.IsLoaded || area.contador.Text != "1 de 2" || aviso.Visibility != Visibility.Visible ||
                consulta.Visibility != Visibility.Collapsed || area.relogio != null || GetRow(progresso) != 1 ||
                area.ColumnDefinitions[1].ActualWidth <= 0)
                throw new InvalidOperationException("Os dois avisos precisam compartilhar uma única faixa com navegação.");
            if (area.Padding.Left != 0 || area.Padding.Right != 0 || area.Padding.Top != 0 || area.Padding.Bottom != 7)
                throw new InvalidOperationException("O aviso principal deve acompanhar a largura e o recuo da página.");
            area.Mover(1);
            if (area.contador.Text != "2 de 2" || consulta.Visibility != Visibility.Visible ||
                aviso.Visibility != Visibility.Collapsed || !aviso.IsOpen || (FecharSozinho && area.temporario != consulta))
                throw new InvalidOperationException("Não foi possível consultar o segundo aviso.");
            pagina.Visibility = Visibility.Collapsed;
            if (area.relogio != null) throw new InvalidOperationException("O aviso de uma página oculta pode expirar.");
            pagina.Visibility = Visibility.Visible;
            area.Mover(-1);
            if (area.selecao.Atual != aviso || !consulta.IsOpen) throw new InvalidOperationException("Falha ao voltar ao primeiro aviso.");
            area.Mover(1);
            consulta.IsOpen = false;
            area.UpdateLayout();
            if (area.selecao.Atual != aviso || area.ColumnDefinitions[1].ActualWidth > 0 || area.navegacao.Visibility != Visibility.Collapsed)
                throw new InvalidOperationException("Fechar um aviso afetou o outro ou reservou espaço para as setas.");
            aviso.IsOpen = false;
            var acao = new Button { Content = "Abrir" };
            consulta.ActionButton = acao;
            consulta.IsOpen = true;
            if (area.relogio != null || consulta.ActionButton != acao || area.selecao.Atual != consulta)
                throw new InvalidOperationException("O aviso reaberto perdeu a ação ou ganhou um prazo de fechamento.");
            consulta.Severity = InfoBarSeverity.Error;
            consulta.AbrirAviso();
            if (area.Abertas.Count != 0 || consulta.Visibility != Visibility.Collapsed || area.Padding.Top != 0 ||
                area.navegacao.Visibility == Visibility.Visible || area.relogio != null)
                throw new InvalidOperationException("Um erro ocupou uma faixa vazia.");
            consulta.AbrirAviso(exibirErro: true);
            if (area.selecao.Atual != consulta || consulta.Visibility != Visibility.Visible || area.relogio != null)
                throw new InvalidOperationException("A falha orientada deve aparecer no topo até ser fechada.");
            consulta.IsOpen = false;
            consulta.AbrirAviso();
            if (area.Abertas.Count != 0 || consulta.Visibility != Visibility.Collapsed)
                throw new InvalidOperationException("O aviso seguinte herdou a exibição de uma falha anterior.");
            consulta.Severity = InfoBarSeverity.Success;
            consulta.AbrirAviso();
            if (area.selecao.Atual != consulta || consulta.Visibility != Visibility.Visible)
                throw new InvalidOperationException("O sucesso seguinte ficou oculto.");
        }
        finally { janela.Close(); }
    }
}
