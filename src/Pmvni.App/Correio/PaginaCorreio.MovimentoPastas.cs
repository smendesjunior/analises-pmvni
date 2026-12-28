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

    void ApontarPasta(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Border borda && borda.DataContext != Pastas.SelectedItem)
            borda.Style = (Style)Application.Current.Resources["PmvniTrilhoFundoSobreStyle"];
    }

    void DeixarPasta(object sender, RoutedEventArgs e) =>
        ((Border)sender).Style = (Style)Application.Current.Resources["PmvniTrilhoFundoInativoStyle"];

    void ObservarSelecaoDasPastas()
    {
        Pastas.Loaded += AoCarregarPastas;
        Pastas.SelectionChanged += AoTrocarPasta;
        Pastas.SizeChanged += AoDimensionarPastas;
        Pastas.ContainerContentChanging += AoPrepararPasta;
        if (Pastas.IsLoaded) ObservarRolagemDasPastas();
    }

    void SoltarSelecaoDasPastas()
    {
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

    void AoTrocarPasta(object sender, SelectionChangedEventArgs e) => PosicionarDestaqueDaPasta(animar: true);
    void AoRolarPastas(object? sender, ScrollViewerViewChangedEventArgs e) => PosicionarDestaqueDaPasta();
    void AoDimensionarPastas(object sender, SizeChangedEventArgs e) => ReposicionarDepoisDoLayout();
    void AoPrepararPasta(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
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
        Movimento.Aba(linha, grupo.Recolhida ? -1 : 1);
        if (grupo.Recolhida) return;
        // Anime somente os filhos já visíveis, mesmo em contas com milhares de etiquetas.
        for (int i = Pastas.IndexFromContainer(linha) + 1; i > 0 && i < Pastas.Items.Count; i++)
        {
            if (Pastas.ContainerFromIndex(i) is not ListViewItem { Content: LinhaPastaEmail { Cabecalho: false } } filho ||
                filho.TransformToVisual(Pastas).TransformPoint(default).Y >= Pastas.ActualHeight) break;
            Movimento.Revelar(filho, -6, 0, Ritmo.Lateral, .5f);
        }
    }

    void PosicionarDestaqueDaPasta(bool animar = false)
    {
        var largura = CamadaDasPastas.ActualWidth;
        var altura = CamadaDasPastas.ActualHeight;
        if (largura <= 0 || altura <= 0 || Pastas.SelectedItem is not LinhaPastaEmail { Cabecalho: false, CriarEtiqueta: false } pasta ||
            Pastas.ContainerFromItem(pasta) is not ListViewItem { IsLoaded: true, ActualWidth: > 8, ActualHeight: > 4 } linha)
        {
            DestaqueDaPasta.Visibility = Visibility.Collapsed;
            return;
        }
        var posicao = linha.TransformToVisual(CamadaDasPastas).TransformPoint(default);
        var destino = new Vector3((float)posicao.X + 4, (float)posicao.Y + 1, 0);
        if (destino.Y >= altura || destino.Y + linha.ActualHeight <= 0)
        {
            DestaqueDaPasta.Visibility = Visibility.Collapsed;
            return;
        }
        var recorte = new Rect(0, 0, largura, altura);
        if (RecorteDasPastas.Rect != recorte) RecorteDasPastas.Rect = recorte;
        if (DestaqueDaPasta.Width != linha.ActualWidth - 8) DestaqueDaPasta.Width = linha.ActualWidth - 8;
        if (DestaqueDaPasta.Height != linha.ActualHeight - 2) DestaqueDaPasta.Height = linha.ActualHeight - 2;
        if (DestaqueDaPasta.Translation != destino)
        {
            bool deslizar = animar && Movimento.Permitido && DestaqueDaPasta.Visibility == Visibility.Visible;
            DestaqueDaPasta.TranslationTransition = deslizar ? transicaoDaPasta : null;
            DestaqueDaPasta.Translation = destino;
        }
        DestaqueDaPasta.Visibility = Visibility.Visible;
    }
}
