using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    // As transições pertencem aos painéis que permanecem montados. Reciclar uma
    // linha, baixar um corpo ou carregar outro lote nunca reinicia o movimento.
    readonly List<(DependencyObject Alvo, DependencyProperty Propriedade, long Token)> efeitos = [];
    int abaAnterior;

    void AtivarMovimento(object sender, RoutedEventArgs args)
    {
        if (vida.IsCancellationRequested || efeitos.Count > 0) return;
        void Observar(DependencyObject alvo, DependencyProperty propriedade, Action acao)
        {
            var token = alvo.RegisterPropertyChangedCallback(propriedade, (_, _) => acao());
            efeitos.Add((alvo, propriedade, token));
        }
        void AoMostrar(FrameworkElement painel, Action animar) =>
            Observar(painel, VisibilityProperty, () => { if (painel.Visibility == Visibility.Visible) animar(); });

        AoMostrar(Lateral, () => Movimento.Lateral(Lateral, esquerda: true));
        AoMostrar(PainelLista, () => Movimento.Lateral(PainelLista, esquerda: true));
        AoMostrar(Leitura, () => Movimento.Lateral(Leitura));
        AoMostrar(CabConversa, ApresentarCabecalho);
        AoMostrar(Auxiliar, () => Movimento.Painel(Auxiliar));
        AoMostrar(Novas, () => Movimento.Painel(Novas));
        Observar(PastaAtual, TextBlock.TextProperty, PrepararPasta);
        Pastas.ItemClick += AoEscolherPasta;
        Observar(Assunto, TextBlock.TextProperty, () =>
        {
            Historico.ContainerContentChanging -= AoMostrarHistorico;
            if (Assunto.Text.Length == 0 || !Movimento.Permitido) return;
            ApresentarCabecalho();
            // O IMAP pode demorar mais que a própria transição. Inicie quando
            // houver um cartão para mostrar, uma única vez por conversa.
            Historico.ContainerContentChanging += AoMostrarHistorico;
        });
        AoMostrar(Nenhuma, () => { AtualizarInicioEmail(); EstiloEmailMovimento.Revelar(Nenhuma, 0, 11, 250, .52f); });
        AoMostrar(Paineis, AtualizarInicioEmail);
        Observar(Progresso, VisibilityProperty, AtualizarInicioEmail);
        Observar(ListaVazia, TextBlock.TextProperty, AtualizarInicioEmail);
        Observar(Lista, ListViewBase.SelectionModeProperty, AtualizarInicioEmail);
        Lista.SelectionChanged += AoSelecionarNoInicio;
        AtualizarInicioEmail();
        abaAnterior = Abas.SelectedIndex;
        Abas.SelectionChanged += AnimarAba;
        RodapeResposta.SizeChanged += AnimarResposta;
        Movimento.Faixa(Navegacao);
        Movimento.Lateral(Lateral, esquerda: true);
        Movimento.Painel(PainelLista);
        Movimento.Lateral(Leitura);
    }

    void DesativarMovimento(object sender, RoutedEventArgs args) => SoltarMovimento();

    void SoltarMovimento()
    {
        if (efeitos.Count == 0) return;
        Lista.SelectionChanged -= AoSelecionarNoInicio;
        Pastas.ItemClick -= AoEscolherPasta;
        Lista.ContainerContentChanging -= AoMostrarLista;
        Historico.ContainerContentChanging -= AoMostrarHistorico;
        Abas.SelectionChanged -= AnimarAba;
        RodapeResposta.SizeChanged -= AnimarResposta;
        foreach (var (alvo, propriedade, token) in efeitos)
            alvo.UnregisterPropertyChangedCallback(propriedade, token);
        efeitos.Clear();
    }

    void ApresentarCabecalho() => EstiloEmailMovimento.Revelar(CabConversa, 8, 0, 240, .66f);

    void AoEscolherPasta(object sender, ItemClickEventArgs args)
    {
        // Uma segunda conta pode ter uma pasta com o mesmo título.
        if (args.ClickedItem is LinhaPastaEmail { Cabecalho: false } && Lista.Items.Count == 0)
            PrepararPasta();
    }

    void PrepararPasta()
    {
        Lista.ContainerContentChanging -= AoMostrarLista;
        if (!Movimento.Permitido) return;
        EstiloEmailMovimento.Revelar(PastaAtual, -7, 0, 230, .58f);
        if (Lista.Items.Count == 0) Lista.ContainerContentChanging += AoMostrarLista;
    }

    void AoMostrarLista(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Item is not LinhaMensagemEmail) return;
        Lista.ContainerContentChanging -= AoMostrarLista;
        EstiloEmailMovimento.Revelar(Lista, 0, 13, 265, .45f);
    }

    void AoMostrarHistorico(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Item is not CartaoVisual) return;
        Historico.ContainerContentChanging -= AoMostrarHistorico;
        EstiloEmailMovimento.Revelar(Historico, 16, 0, 285, .38f);
    }

    void AoSelecionarNoInicio(object sender, SelectionChangedEventArgs args)
    {
        if (Lista.SelectionMode == ListViewSelectionMode.Multiple) AtualizarInicioEmail();
    }

    void AtualizarInicioEmail()
    {
        if (Nenhuma.Visibility != Visibility.Visible || Paineis.Visibility != Visibility.Visible) return;
        bool multiplas = Lista.SelectionMode == ListViewSelectionMode.Multiple;
        AtalhosInicio.Visibility = multiplas ? Visibility.Collapsed : Visibility.Visible;
        EncerrarSelecao.Visibility = multiplas ? Visibility.Visible : Visibility.Collapsed;
        Movimento.TrocarGlifo(IconeInicio, multiplas ? Glifos.SelecionarTudo : Glifos.Despacho);
        if (multiplas)
        {
            TituloInicio.Text = Lista.SelectedItems.Count switch
            {
                0 => "Selecione mensagens",
                1 => "1 mensagem selecionada",
                var n => $"{n} mensagens selecionadas"
            };
            return;
        }
        TituloInicio.Text = ListaVazia.Text.Length > 0 ? "Encontre uma mensagem" : "Selecione uma conversa";
        PesquisarInicio.IsEnabled = AvancadaInicio.IsEnabled = VistasInicio.IsEnabled = Habilitado(ComandosApp.CorreioPesquisar);
    }

    void AtalhoInicio(object sender, RoutedEventArgs args)
    {
        var comando = ReferenceEquals(sender, PesquisarInicio) ? ComandosApp.CorreioPesquisar :
            ReferenceEquals(sender, AvancadaInicio) ? "correio.pesquisaAvancada" : "correio.vistas";
        Fazer(() => ExecutarAsync(comando));
    }

    void AnimarAba(object sender, SelectionChangedEventArgs args)
    {
        int atual = Abas.SelectedIndex;
        if (atual < 0 || atual == abaAnterior) return;
        int sentido = atual - abaAnterior;
        abaAnterior = atual;
        Movimento.Aba(Auxiliar.Visibility == Visibility.Visible ? Auxiliar : Leitura, sentido);
    }

    void AnimarResposta(object sender, SizeChangedEventArgs args)
    {
        // A barra passa de botão para editor. Não acompanhe cada linha digitada.
        if (args.NewSize.Height > 0 && (args.PreviousSize.Height == 0 ||
            (args.NewSize.Height > 64) != (args.PreviousSize.Height > 64)))
            EstiloEmailMovimento.Revelar(RodapeResposta, 0, args.NewSize.Height > 64 ? 18 : 8, 260, .52f);
    }
}
