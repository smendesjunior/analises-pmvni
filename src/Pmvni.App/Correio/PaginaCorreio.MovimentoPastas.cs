using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    // Como no trilho de módulos, o destaque circula atrás das linhas. Os alvos
    // de teclado, clique, arrastar e soltar continuam nas posições originais.
    readonly Vector3Transition transicaoDaPasta = new() { Duration = IconeDeModulo.DuracaoDaTransicao };
    ScrollViewer? rolagemDasPastas;
    LinhaPastaEmail? grupoEmAbertura;
    Border? pastaSobPonteiro;
    Border? pastaPressionada;
    uint ponteiroDaPasta;

    void AjustarArcosDaPasta(object sender, SizeChangedEventArgs e)
    {
        // O raio fixo do trilho é maior que metade da altura de uma pasta compacta.
        // O WinUI limita os dois eixos separadamente e deixa as pontas elípticas.
        var fundo = (Border)sender;
        var raio = MedidasDaPilula.Raio(e.NewSize.Width, e.NewSize.Height);
        if (fundo.CornerRadius.TopLeft != raio) fundo.CornerRadius = new(raio);
        // A contagem de uma vista pode fazer o nome quebrar em duas linhas
        // e deslocar a seleção mesmo que a própria linha selecionada não mude.
        if (fundo.Name == "FundoDaPasta" && (fundo.DataContext == Pastas.SelectedItem ||
            fundo.DataContext is LinhaPastaEmail { Vista: not null } && e.PreviousSize.Height != e.NewSize.Height))
            ReposicionarDepoisDoLayout();
    }

    void AtualizarFundoDaPasta(Border fundo)
    {
        var estilo = fundo == pastaPressionada ? "PmvniTrilhoFundoPressionadoStyle"
            : fundo != pastaSobPonteiro ? "PmvniTrilhoFundoInativoStyle"
            : fundo.DataContext == Pastas.SelectedItem ? "PmvniTrilhoFundoSelecionadoSobreStyle"
            : "PmvniTrilhoFundoSobreStyle";
        var proximo = (Style)Application.Current.Resources[estilo];
        if (fundo.Style != proximo) fundo.Style = proximo;
        // Só a pílula se move. A grade continua recebendo cliques e arrastes.
        if (Movimento.Permitido)
            Movimento.AplicarEscalaBotao(fundo, fundo == pastaPressionada, fundo == pastaSobPonteiro);
        else
            Movimento.RestaurarEscala(fundo);
    }

    void PressionarPasta(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Grid { Children: [Border fundo] } grade ||
            !e.GetCurrentPoint(grade).Properties.IsLeftButtonPressed) return;
        AplicarPressaoDaPasta(fundo, e.Pointer.PointerId);
    }

    internal void AplicarPressaoDaPasta(Border fundo, uint ponteiro)
    {
        SoltarPasta();
        ponteiroDaPasta = ponteiro;
        pastaPressionada = fundo;
        AtualizarFundoDaPasta(fundo);
    }

    void AoSoltarPasta(object sender, PointerRoutedEventArgs e)
    {
        if (ponteiroDaPasta == e.Pointer.PointerId) SoltarPasta();
    }

    internal void SoltarPasta()
    {
        if (pastaPressionada is not { } fundo) return;
        pastaPressionada = null;
        AtualizarFundoDaPasta(fundo);
    }

    void ApontarPasta(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse ||
            sender is not Grid { Children: [Border fundo] }) return;
        if (pastaSobPonteiro == fundo) return;
        var anterior = pastaSobPonteiro;
        pastaSobPonteiro = fundo;
        if (anterior != null) AtualizarFundoDaPasta(anterior);
        AtualizarFundoDaPasta(fundo);
    }

    void DeixarPasta(object sender, PointerRoutedEventArgs e)
    {
        AoSoltarPasta(sender, e);
        if (e.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse ||
            sender is not Grid { Children: [Border fundo] }) return;
        if (pastaSobPonteiro != fundo) return;
        pastaSobPonteiro = null;
        AtualizarFundoDaPasta(fundo);
    }

    void DescarregarPasta(object sender, RoutedEventArgs e)
    {
        if (sender is Grid grade) RestaurarPasta(grade);
    }

    void RestaurarPasta(Grid grade)
    {
        if (grade.Children is not [Border fundo]) return;
        if (pastaPressionada == fundo) pastaPressionada = null;
        if (pastaSobPonteiro == fundo) pastaSobPonteiro = null;
        Movimento.RestaurarEscala(fundo);
        AtualizarFundoDaPasta(fundo);
    }

    void ObservarSelecaoDasPastas()
    {
        // O ListView pode capturar o ponteiro e consumir a soltura antes da linha.
        // Observe também o evento tratado, sem interferir na seleção ou na rolagem.
        Pastas.AddHandler(PointerReleasedEvent, new PointerEventHandler(AoSoltarPasta), true);
        Pastas.AddHandler(PointerCanceledEvent, new PointerEventHandler(AoSoltarPasta), true);
        Pastas.AddHandler(PointerCaptureLostEvent, new PointerEventHandler(AoSoltarPasta), true);
        Pastas.Loaded += AoCarregarPastas;
        Pastas.SelectionChanged += AoTrocarPasta;
        Pastas.SizeChanged += AoDimensionarPastas;
        Pastas.ContainerContentChanging += AoPrepararPasta;
        if (Pastas.IsLoaded) ObservarRolagemDasPastas();
    }

    void SoltarSelecaoDasPastas()
    {
        Pastas.RemoveHandler(PointerReleasedEvent, new PointerEventHandler(AoSoltarPasta));
        Pastas.RemoveHandler(PointerCanceledEvent, new PointerEventHandler(AoSoltarPasta));
        Pastas.RemoveHandler(PointerCaptureLostEvent, new PointerEventHandler(AoSoltarPasta));
        SoltarPasta();
        Pastas.Loaded -= AoCarregarPastas;
        Pastas.SelectionChanged -= AoTrocarPasta;
        Pastas.SizeChanged -= AoDimensionarPastas;
        Pastas.ContainerContentChanging -= AoPrepararPasta;
        Pastas.LayoutUpdated -= DepoisDeDisporPastas;
        if (rolagemDasPastas != null) rolagemDasPastas.ViewChanged -= AoRolarPastas;
        rolagemDasPastas = null;
        grupoEmAbertura = null;
    }

    void AoCarregarPastas(object sender, RoutedEventArgs e) => ObservarRolagemDasPastas();

    void ObservarRolagemDasPastas()
    {
        if (rolagemDasPastas != null) rolagemDasPastas.ViewChanged -= AoRolarPastas;
        rolagemDasPastas = Rolagem(Pastas);
        if (rolagemDasPastas != null) rolagemDasPastas.ViewChanged += AoRolarPastas;
        ReposicionarDepoisDoLayout();
    }

    void AoTrocarPasta(object sender, SelectionChangedEventArgs e)
    {
        if (pastaSobPonteiro != null) AtualizarFundoDaPasta(pastaSobPonteiro);
        PosicionarDestaqueDaPasta(animar: true);
    }
    void AoRolarPastas(object? sender, ScrollViewerViewChangedEventArgs e) => PosicionarDestaqueDaPasta();
    void AoDimensionarPastas(object sender, SizeChangedEventArgs e) => ReposicionarDepoisDoLayout();
    void AoPrepararPasta(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue && args.ItemContainer.ContentTemplateRoot is Grid grade)
            RestaurarPasta(grade);
        if (args.Item == Pastas.SelectedItem) ReposicionarDepoisDoLayout();
    }

    void ApresentarPastas()
    {
        Movimento.Lateral(Lateral, esquerda: true);
        ReposicionarDepoisDoLayout();
    }

    void ApresentarGrupoDePastas(LinhaPastaEmail cabecalho)
    {
        grupoEmAbertura = Movimento.Permitido ? cabecalho : null;
        ReposicionarDepoisDoLayout();
    }

    void ReposicionarDepoisDoLayout()
    {
        Pastas.LayoutUpdated -= DepoisDeDisporPastas;
        Pastas.LayoutUpdated += DepoisDeDisporPastas;
    }

    void DepoisDeDisporPastas(object? sender, object e)
    {
        Pastas.LayoutUpdated -= DepoisDeDisporPastas;
        PosicionarDestaqueDaPasta();
        var grupo = grupoEmAbertura;
        grupoEmAbertura = null;
        if (grupo == null || !Movimento.Permitido || Pastas.ContainerFromItem(grupo) is not ListViewItem linha) return;
        if (grupo.Recolhida) return;
        // Anime somente os filhos já visíveis, mesmo em contas com milhares de etiquetas.
        for (int i = Pastas.IndexFromContainer(linha) + 1; i > 0 && i < Pastas.Items.Count; i++)
        {
            if (Pastas.ContainerFromIndex(i) is not ListViewItem { Content: LinhaPastaEmail { Cabecalho: false } } filho ||
                filho.TransformToVisual(Pastas).TransformPoint(default).Y >= Pastas.ActualHeight) break;
            Movimento.Revelar(filho);
        }
    }

    void PosicionarDestaqueDaPasta(bool animar = false)
    {
        var largura = CamadaDasPastas.ActualWidth;
        var altura = CamadaDasPastas.ActualHeight;
        if (largura <= 0 || altura <= 0 || Pastas.SelectedItem is not LinhaPastaEmail { Cabecalho: false, CriarEtiqueta: false } pasta ||
            Pastas.ContainerFromItem(pasta) is not ListViewItem { IsLoaded: true,
                ContentTemplateRoot: Grid { Children: [Border { ActualWidth: > 0, ActualHeight: > 0 } fundo] } grade })
        {
            DestaqueDaPasta.Visibility = Visibility.Collapsed;
            return;
        }
        // A seleção acompanha a grade fixa mesmo durante o salto da pílula.
        var posicao = grade.TransformToVisual(CamadaDasPastas).TransformPoint(default);
        var destino = new Vector3((float)(posicao.X + fundo.Margin.Left), (float)(posicao.Y + grade.BorderThickness.Top + fundo.Margin.Top), 0);
        if (destino.Y >= altura || destino.Y + fundo.ActualHeight <= 0)
        {
            DestaqueDaPasta.Visibility = Visibility.Collapsed;
            return;
        }
        var recorte = new Rect(0, 0, largura, altura);
        if (RecorteDasPastas.Rect != recorte) RecorteDasPastas.Rect = recorte;
        if (DestaqueDaPasta.Width != fundo.ActualWidth) DestaqueDaPasta.Width = fundo.ActualWidth;
        if (DestaqueDaPasta.Height != fundo.ActualHeight) DestaqueDaPasta.Height = fundo.ActualHeight;
        if (DestaqueDaPasta.Translation != destino)
        {
            bool deslizar = animar && Movimento.Permitido && DestaqueDaPasta.Visibility == Visibility.Visible;
            DestaqueDaPasta.TranslationTransition = deslizar ? transicaoDaPasta : null;
            DestaqueDaPasta.Translation = destino;
        }
        DestaqueDaPasta.Visibility = Visibility.Visible;
    }
}
