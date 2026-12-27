using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Pmvni.App;

/// <summary>Módulo Imóveis: só a casca; a janela preenche e reage (MainWindow.Imoveis.cs).</summary>
public sealed partial class PaginaImoveis : UserControl
{
    public PaginaImoveis()
    {
        InitializeComponent();
        // Os botões das vistas (02/12/2026) espelham o SelectorBar oculto AbasImoveis, que a janela lê e muda: o clique escolhe a vista e
        // a mudança feita pela janela (por exemplo, "Ver no mapa") marca o botão certo. Clicar na vista ativa a mantém marcada.
        Ligar(BotaoVistaPesquisa, AbaPesquisa);
        Ligar(BotaoVistaVisor, AbaVisor);
        Ligar(BotaoVistaGoogleMaps, AbaGoogleMaps);
        AbasImoveis.SelectionChanged += (_, _) => Marcar();
        // O WebView2 desenha por conta própria. Desconte a borda para manter os arcos concêntricos.
        CantosArredondados.Aplicar(NavegadorGoogleMaps, Math.Max(0, MotorInterface.RaioCartao.TopLeft - MotorInterface.Borda.Left));
    }

    void Ligar(ToggleButton botao, SelectorBarItem aba) =>
        botao.Click += (_, _) =>
        {
            if (!ReferenceEquals(AbasImoveis.SelectedItem, aba)) AbasImoveis.SelectedItem = aba;
            Marcar();
        };

    void Marcar()
    {
        BotaoVistaPesquisa.IsChecked = ReferenceEquals(AbasImoveis.SelectedItem, AbaPesquisa);
        BotaoVistaVisor.IsChecked = ReferenceEquals(AbasImoveis.SelectedItem, AbaVisor);
        BotaoVistaGoogleMaps.IsChecked = ReferenceEquals(AbasImoveis.SelectedItem, AbaGoogleMaps);
    }
}
