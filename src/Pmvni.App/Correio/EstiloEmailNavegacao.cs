using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    ScrollViewer? rolagemAbas;

    internal string RotuloPasta(Pmvni.Correio.Chave chave) =>
        NomePasta(PastasDe(chave.ContaId).FirstOrDefault(p => p.Nome == chave.Pasta), chave.Pasta);

    void DisporAbas(object sender, SizeChangedEventArgs e) => LimitarTitulos();

    void MudouAbas(TabView sender, Windows.Foundation.Collections.IVectorChangedEventArgs e) => LimitarTitulos();

    void LimitarTitulos()
    {
        if (Abas == null || Abas.ActualWidth <= 0) return;
        // Em janelas curtas, preserve o botão Fechar na aba ativa e só o ícone nas vizinhas.
        var modo = Abas.TabItems.Count > 2 && Navegacao.ActualWidth < 540
            ? TabViewWidthMode.Compact : TabViewWidthMode.SizeToContent;
        if (Abas.TabWidthMode != modo) Abas.TabWidthMode = modo;
        // Reserve as duas setas da faixa, o ícone e o botão Fechar, mesmo com um assunto longo.
        double limite = Math.Clamp(Abas.ActualWidth - 202, 54, 510);
        int busca = 0;
        foreach (var item in Abas.TabItems.OfType<TabViewItem>())
        {
            if (item.Header is not TextBlock texto || item.Tag is not AbaEmail a) continue;
            if (texto.MaxWidth != limite) texto.MaxWidth = limite;
            if (a.Tipo != TipoAbaEmail.Pesquisa) continue;
            busca++;
            var titulo = (string)texto.Tag;
            if (texto.Text != titulo) texto.Text = titulo;
            // Consultas extensas continuam editáveis por inteiro na lista e disponíveis
            // na dica e no leitor de tela. Use um nome curto distinto na faixa.
            texto.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            if (texto.DesiredSize.Width >= limite - 1)
                texto.Text = limite < 90 ? $"#{busca}" : $"Pesquisa {busca}";
        }
    }

    // Quando o usuário rola as abas, a Entrada pode sair da área visível. O acesso
    // alternativo desaparece assim que a aba permanente volta a ficar acessível.
    void AcompanharEntrada(object sender, RoutedEventArgs e)
    {
        PararAcompanhamento();
        for (var pai = VisualTreeHelper.GetParent(Entrada); pai != null && pai != Abas; pai = VisualTreeHelper.GetParent(pai))
        {
            if (pai is not ScrollViewer rolagem) continue;
            rolagemAbas = rolagem;
            rolagem.ViewChanged += RolouAbas;
            rolagem.SizeChanged += MudouLarguraAbas;
            break;
        }
        MostrarAcessoEntrada();
    }

    void DesligarEntrada(object sender, RoutedEventArgs e)
    {
        PararAcompanhamento();
        if (Abas.IsLoaded) AcessoEntrada.Visibility = Visibility.Visible;
    }

    void PararAcompanhamento()
    {
        if (rolagemAbas == null) return;
        rolagemAbas.ViewChanged -= RolouAbas;
        rolagemAbas.SizeChanged -= MudouLarguraAbas;
        rolagemAbas = null;
    }

    void RolouAbas(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (!e.IsIntermediate) MostrarAcessoEntrada();
    }

    void MudouLarguraAbas(object sender, SizeChangedEventArgs e) => MostrarAcessoEntrada();

    void MostrarAcessoEntrada()
    {
        if (rolagemAbas == null || !Entrada.IsLoaded) return;
        var esquerda = Entrada.TransformToVisual(rolagemAbas).TransformPoint(new(0, 0)).X;
        AcessoEntrada.Visibility = esquerda < -1 ? Visibility.Visible : Visibility.Collapsed;
    }
}
