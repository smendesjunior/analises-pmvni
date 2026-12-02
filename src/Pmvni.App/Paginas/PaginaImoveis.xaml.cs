using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

/// <summary>Módulo Imóveis: só a casca; a janela preenche e reage (MainWindow.Imoveis.cs).</summary>
public sealed partial class PaginaImoveis : UserControl
{
    public PaginaImoveis()
    {
        InitializeComponent();
        // Abas com aspecto de botão (estilo AbaComoBotao): a aba ativa ganha o fundo de destaque suave, as outras o fundo de botão.
        AbasImoveis.SelectionChanged += (_, _) => PintarAbas();
        Loaded += (_, _) => PintarAbas();
        ActualThemeChanged += (_, _) => PintarAbas();
    }

    void PintarAbas()
    {
        foreach (var aba in AbasImoveis.Items)
        {
            bool ativa = ReferenceEquals(aba, AbasImoveis.SelectedItem);
            if (Pincel(ativa ? "ControlFillColorInputActiveBrush" : "ControlFillColorDefaultBrush") is { } fundo) aba.Background = fundo;
            if (Pincel(ativa ? "AccentFillColorDefaultBrush" : "ControlStrokeColorDefaultBrush") is { } contorno) aba.BorderBrush = contorno;
        }
    }

    static Brush? Pincel(string chave) =>
        Application.Current.Resources.TryGetValue(chave, out var p) ? p as Brush : null;
}
