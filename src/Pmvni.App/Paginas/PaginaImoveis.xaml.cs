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
        // O CornerRadius do Border não recorta o WebView2: o recorte é na composição, concêntrico com a moldura de 1 px (raio 8 - 1).
        CantosArredondados.Aplicar(NavegadorGoogleMaps, 7);
    }

    /// <summary>Janela estreita: os botões das vistas descem para a linha de baixo do cabeçalho e quebram (como no Acompanhamento).</summary>
    void AoDimensionarCabecalho(object sender, Microsoft.UI.Xaml.SizeChangedEventArgs e)
    {
        bool estreito = e.NewSize.Width < 990;
        Grid.SetRow(Acoes, estreito ? 1 : 0);
        Grid.SetColumn(Acoes, estreito ? 0 : 1);
        Grid.SetColumnSpan(Acoes, estreito ? 2 : 1);
        Cabecalho.RowSpacing = estreito ? 8 : 0;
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
