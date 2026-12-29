using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;
using Windows.Foundation;
using Windows.System;

namespace Pmvni.App;

/// <summary>Uma única linha, com rolagem própria. A lista pode preparar células
/// vizinhas, mas só a interseção visível com o histórico solicita miniaturas.</summary>
public sealed partial class EstiloEmailAnexos : UserControl
{
    PaginaCorreio? pagina;
    readonly CancellationToken vida;
    readonly IReadOnlyDictionary<string, string> ordinais;
    internal Resumo Mensagem { get; }
    ScrollViewer? rolagem;
    XamlRoot? raiz;
    double escala = 1;
    double passo = 180;
    double larguraComRotulo = 164;

    internal EstiloEmailAnexos(PaginaCorreio pagina, Resumo mensagem, CancellationToken vida)
    {
        this.pagina = pagina;
        Mensagem = mensagem;
        this.vida = vida;
        ordinais = Ordinais(mensagem);
        InitializeComponent();
        var quantidade = mensagem.Anexos.Length;
        AutomationProperties.SetName(Arquivos, quantidade == 1 ? "Um anexo" : $"{quantidade} anexos");
        AutomationProperties.SetHelpText(Arquivos, "Use as setas esquerda e direita ou Shift com a roda do mouse.");
        var acao = quantidade == 1 ? "Salvar no processo" : "Escolher anexos para o processo";
        AutomationProperties.SetName(Salvar, acao);
        ToolTipService.SetToolTip(Salvar, acao);
        Salvar.Click += Escolher;
        EstiloEmailMovimento.Realcar(Salvar);
        EstiloEmailMovimento.Realcar(Anterior);
        EstiloEmailMovimento.Realcar(Proximo);
        Anterior.Click += Mover;
        Proximo.Click += Mover;
        Arquivos.ContainerContentChanging += Preparar;
        Arquivos.PreviewKeyDown += Teclado;
        Arquivos.Loaded += Carregar;
        Arquivos.Unloaded += Descarregar;
    }

    void Mover(object sender, RoutedEventArgs e) => Avancar(ReferenceEquals(sender, Anterior) ? -1 : 1);
    void Escolher(object sender, RoutedEventArgs e)
    {
        if (pagina is { } atual) atual.Agir(() => atual.EscolherAnexosAsync(Mensagem));
    }

    // O nome é apenas para apresentação. A parte MIME continua identificando
    // o conteúdo exato, inclusive quando nome e quantidade de bytes coincidem.
    internal static IReadOnlyDictionary<string, string> Ordinais(Resumo mensagem)
    {
        var resultado = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var grupo in mensagem.Anexos.GroupBy(a => a.Nome, StringComparer.OrdinalIgnoreCase))
        {
            int total = grupo.Count();
            if (total < 2) continue;
            int i = 0;
            foreach (var item in grupo) resultado[item.Parte] = $"{++i} de {total}";
        }
        return resultado;
    }

    void Carregar(object sender, RoutedEventArgs e)
    {
        if (pagina == null || vida.IsCancellationRequested) return;
        if (raiz != null || rolagem != null) Desconectar();
        raiz = XamlRoot;
        if (raiz != null) raiz.Changed += MudouEscala;
        if (raiz != null && raiz.RasterizationScale != escala) InvalidateMeasure();
        Arquivos.ItemsSource = Mensagem.Anexos;
        Arquivos.ApplyTemplate();
        rolagem = EncontrarRolagem(Arquivos);
        if (rolagem != null)
        {
            rolagem.ViewChanged += Rolou;
            rolagem.SizeChanged += MudouLargura;
        }
        AtualizarSetas();
    }

    static ScrollViewer? EncontrarRolagem(DependencyObject elemento)
    {
        if (elemento is ScrollViewer rolagem) return rolagem;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(elemento); i++)
            if (EncontrarRolagem(VisualTreeHelper.GetChild(elemento, i)) is { } filho) return filho;
        return null;
    }

    void Descarregar(object sender, RoutedEventArgs e) => Desconectar();

    internal void Liberar()
    {
        if (pagina == null) return;
        pagina = null;
        Salvar.Click -= Escolher;
        Anterior.Click -= Mover;
        Proximo.Click -= Mover;
        Arquivos.PreviewKeyDown -= Teclado;
        Arquivos.Loaded -= Carregar;
        Arquivos.Unloaded -= Descarregar;
        Desconectar();
        Arquivos.ContainerContentChanging -= Preparar;
    }

    // O painel também pode sair temporariamente da árvore e voltar a carregar.
    void Desconectar()
    {
        if (raiz != null) raiz.Changed -= MudouEscala;
        raiz = null;
        if (rolagem != null)
        {
            rolagem.ViewChanged -= Rolou;
            rolagem.SizeChanged -= MudouLargura;
        }
        rolagem = null;
        foreach (var item in Realizados())
            if (item.ContentTemplateRoot is Border { Tag: Celula celula } suporte)
            {
                celula.Liberar();
                suporte.Tag = suporte.Child = null;
            }
        Arquivos.ItemsSource = null;
    }

    IEnumerable<ListViewItem> Realizados() =>
        Arquivos.ItemsPanelRoot?.Children.OfType<ListViewItem>() ?? [];

    // O balão se ajusta ao conteúdo. Quando a prévia longa é substituída pelo
    // texto sem citação, a faixa pode ser o seu filho mais largo. Calcule-a
    // pela oferta do pai, antes da organização, nunca a partir da largura
    // que a própria faixa acabou de impor ao balão em SizeChanged.
    protected override Size MeasureOverride(Size disponivel)
    {
        if (pagina != null && disponivel.Width > 0 && Mensagem.Anexos.Length != 0)
            Dimensionar(disponivel.Width);
        return base.MeasureOverride(disponivel);
    }

    void Dimensionar(double largura)
    {
        int total = Mensagem.Anexos.Length;
        escala = XamlRoot?.RasterizationScale ?? 1;
        var livre = new Size(double.PositiveInfinity, double.PositiveInfinity);
        // O mínimo para oferecer a legenda não reserva espaço vazio. Desconte
        // só a largura real do botão, inclusive se o texto estiver ampliado.
        bool amplo = DisposicaoAnexos.CabeRotulo(total, largura, larguraComRotulo);
        var rotulo = amplo ? Visibility.Visible : Visibility.Collapsed;
        if (SalvarTexto.Visibility != rotulo) SalvarTexto.Visibility = rotulo;
        Salvar.Measure(livre);
        if (amplo)
        {
            larguraComRotulo = Math.Max(164, Salvar.DesiredSize.Width);
            if (!DisposicaoAnexos.CabeRotulo(total, largura, larguraComRotulo))
            {
                SalvarTexto.Visibility = Visibility.Collapsed;
                Salvar.Measure(livre);
            }
        }

        double salvar = Salvar.DesiredSize.Width;
        bool rolar = DisposicaoAnexos.PrecisaRolar(total, largura, salvar);
        var visibilidade = rolar ? Visibility.Visible : Visibility.Collapsed;
        if (Anterior.Visibility != visibilidade) Anterior.Visibility = Proximo.Visibility = visibilidade;
        double setas = 0;
        if (rolar)
        {
            Anterior.Measure(livre);
            Proximo.Measure(livre);
            setas = Anterior.DesiredSize.Width + Proximo.DesiredSize.Width;
        }
        var faixa = DisposicaoAnexos.Calcular(total, largura, escala, salvar, setas);
        if (Math.Abs(Arquivos.Width - faixa.Largura) > .001) Arquivos.Width = faixa.Largura;
        if (passo == faixa.Passo) return;
        passo = faixa.Passo;
        foreach (var item in Realizados()) item.Width = passo;
    }

    void MudouEscala(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (sender.RasterizationScale == escala) return;
        larguraComRotulo = 164;
        InvalidateMeasure();
    }

    void MudouLargura(object sender, SizeChangedEventArgs args) => AtualizarSetas();
    void Rolou(object? sender, ScrollViewerViewChangedEventArgs e) => AtualizarSetas();

    void AtualizarSetas()
    {
        double x = rolagem?.HorizontalOffset ?? 0;
        double fim = rolagem is { ExtentWidth: > 0 } ? rolagem.ScrollableWidth : passo * Mensagem.Anexos.Length - Arquivos.Width;
        Anterior.IsEnabled = x > 1;
        Proximo.IsEnabled = x + 1 < fim;
    }

    void Avancar(int sentido)
    {
        if (rolagem == null) return;
        var inicio = rolagem.HorizontalOffset / passo;
        var indice = sentido > 0 ? Math.Floor(inicio + .01) + 1 : Math.Ceiling(inicio - .01) - 1;
        rolagem.ChangeView(Math.Clamp(indice * passo, 0, rolagem.ScrollableWidth), null, null, !Movimento.Permitido);
    }

    void Roda(object sender, PointerRoutedEventArgs e)
    {
        // A roda vertical comum continua pertencendo ao histórico da conversa.
        if (e.Handled || !e.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift) || rolagem is not { ScrollableWidth: > 0 }) return;
        int delta = e.GetCurrentPoint(Arquivos).Properties.MouseWheelDelta;
        if (delta == 0) return;
        Avancar(-Math.Sign(delta));
        e.Handled = true;
    }

    void Teclado(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.Left or VirtualKey.Right or VirtualKey.Home or VirtualKey.End) ||
            e.OriginalSource is not DependencyObject origem) return;
        while (origem != null && origem is not ListViewItem && origem != Arquivos)
            origem = VisualTreeHelper.GetParent(origem);
        if (origem is not ListViewItem item) return;
        e.Handled = true;
        MoverFoco(item, e.Key);
    }

    internal void MoverFoco(ListViewItem item, VirtualKey tecla)
    {
        int i = Arquivos.IndexFromContainer(item);
        int fim = Mensagem.Anexos.Length - 1;
        int destino = tecla switch
        {
            VirtualKey.Home => 0, VirtualKey.End => fim,
            VirtualKey.Left => Math.Max(0, i - 1), _ => Math.Min(fim, i + 1)
        };
        if (i < 0 || i == destino) return;
        bool menu = item.ContentTemplateRoot is Border { Tag: Celula atual } && atual.Menu.FocusState != FocusState.Unfocused;
        Arquivos.ScrollIntoView(Mensagem.Anexos[destino]);
        Arquivos.UpdateLayout();
        if (!Tentar()) DispatcherQueue.TryEnqueue(() => { if (IsLoaded && !vida.IsCancellationRequested) Tentar(); });

        bool Tentar() => Arquivos.ContainerFromIndex(destino) is ListViewItem { ContentTemplateRoot: Border { Tag: Celula alvo } } &&
            (menu ? alvo.Menu : alvo.Abrir).Focus(FocusState.Keyboard);
    }

    void Preparar(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        if (e.ItemContainer.ContentTemplateRoot is not Border suporte) return;
        if (suporte.Tag is Celula anterior) anterior.Liberar();
        suporte.Tag = suporte.Child = null;
        if (pagina == null || e.InRecycleQueue || e.Item is not AnexoRemoto anexo) return;
        e.ItemContainer.Width = passo;
        var abrir = new Button();
        var tamanho = anexo.Bytes is not { } n ? "" : n >= 1048576 ?
            $"≈ {n / 1048576d:N1} MB" : $"≈ {Math.Max(1, n / 1024)} KB";
        var descricao = anexo.Nome;
        if (ordinais.TryGetValue(anexo.Parte, out var ordem))
        {
            tamanho = tamanho.Length == 0 ? ordem : $"{ordem} · {tamanho}";
            descricao += " · " + ordem;
        }
        if (anexo.Bytes is not null && pagina.Repetido(Mensagem, anexo)) tamanho += " · mesmo nome e tamanho";
        var imagem = CoresEmail.Anexo(abrir, anexo.Nome, tamanho);
        var acao = PaginaCorreio.AcaoAnexo(anexo);
        if (acao != "Abrir")
        {
            var dica = acao + " " + anexo.Nome + (tamanho.Length == 0 ? "" : " · " + tamanho);
            AutomationProperties.SetName(abrir, dica);
            ToolTipService.SetToolTip(abrir, dica);
        }
        AutomationProperties.SetAutomationId(imagem, "EmailMiniatura");
        AutomationProperties.SetName(imagem, "Miniatura de " + descricao);
        var menu = new Button { Content = new FontIcon { Glyph = Glifos.MaisOpcoes } };
        EstiloEmailMovimento.Realcar(menu);
        AutomationProperties.SetName(menu, "Ações do anexo " + descricao);
        ToolTipService.SetToolTip(menu, "Ações do anexo " + descricao);
        var grupo = CoresEmail.GrupoAnexo(abrir, menu);
        suporte.Tag = new Celula(this, grupo, anexo, imagem, abrir, menu);
        suporte.Child = grupo;
    }

    sealed class Celula
    {
        readonly EstiloEmailAnexos faixa;
        readonly Grid grupo;
        readonly AnexoRemoto arquivo;
        readonly Image imagem;
        CancellationTokenSource? pedida;
        bool emTela;
        internal Button Abrir { get; }
        internal Button Menu { get; }

        internal Celula(EstiloEmailAnexos faixa, Grid grupo, AnexoRemoto arquivo, Image imagem, Button abrir, Button menu)
        {
            this.faixa = faixa;
            this.grupo = grupo;
            this.arquivo = arquivo;
            this.imagem = imagem;
            Abrir = abrir;
            Menu = menu;
            abrir.Click += AbrirArquivo;
            grupo.RightTapped += OpcoesPonteiro;
            menu.Click += Opcoes;
            grupo.PointerWheelChanged += faixa.Roda;
            grupo.EffectiveViewportChanged += Verificar;
            grupo.Unloaded += Retirar;
        }

        void AbrirArquivo(object sender, RoutedEventArgs e)
        {
            if (faixa.pagina is { } p) p.Agir(() => p.AbrirAnexoAsync(faixa.Mensagem, arquivo));
        }

        void OpcoesPonteiro(object sender, RightTappedRoutedEventArgs e) =>
            faixa.pagina?.MenuAnexo(grupo, faixa.Mensagem, arquivo, e);

        void Opcoes(object sender, RoutedEventArgs e) =>
            faixa.pagina?.MenuAnexo(Menu, faixa.Mensagem, arquivo);

        void Retirar(object sender, RoutedEventArgs e) => Cancelar();

        internal void Liberar()
        {
            Abrir.Click -= AbrirArquivo;
            grupo.RightTapped -= OpcoesPonteiro;
            Menu.Click -= Opcoes;
            grupo.PointerWheelChanged -= faixa.Roda;
            grupo.EffectiveViewportChanged -= Verificar;
            grupo.Unloaded -= Retirar;
            Cancelar();
        }

        void Cancelar()
        {
            emTela = false;
            pedida?.Cancel();
            pedida = null;
            CoresEmail.Miniatura(imagem, null);
        }

        async void Verificar(FrameworkElement sender, EffectiveViewportChangedEventArgs e)
        {
            if (faixa.pagina is not { } p) return;
            var v = e.EffectiveViewport;
            bool visivel = !faixa.vida.IsCancellationRequested && v.Width > 0 && v.Height > 0 &&
                v.Right > 0 && v.Bottom > 0 && v.Left < sender.ActualWidth && v.Top < sender.ActualHeight;
            if (emTela == visivel) return;
            if (!visivel) { Cancelar(); return; }
            emTela = true;
            using var fonte = CancellationTokenSource.CreateLinkedTokenSource(faixa.vida);
            pedida = fonte;
            try
            {
                var previa = await p.MiniaturaAsync(faixa.Mensagem, arquivo, fonte.Token);
                if (previa == null || fonte.IsCancellationRequested || fonte != pedida) return;
                CoresEmail.Miniatura(imagem, previa);
                Movimento.Revelar(imagem, 0, 5, Ritmo.Lateral, .3f);
            }
            catch (OperationCanceledException) when (fonte.IsCancellationRequested) { }
            catch (Exception) { /* O arquivo continua acessível pelo ícone de tipo. */ }
            finally { if (pedida == fonte) pedida = null; }
        }
    }
}
