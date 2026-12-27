using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Pmvni.App;

/// <summary>Módulo Imóveis: só a casca; a janela preenche e reage (MainWindow.Imoveis.cs).</summary>
public sealed partial class PaginaImoveis : UserControl
{
    public PaginaImoveis()
    {
        InitializeComponent();
        BarraBusca.Padding = GeometriaDoMotor.RecuoFaixa;
        BarraBusca.CornerRadius = GeometriaDoMotor.RaioBarra;
        // A moldura acompanha as ações de canto. Os textos preservam o recuo original da ficha.
        var raio = Math.Min(MotorInterface.Raio.TopRight, MotorInterface.Altura / 2);
        var recuo = GeometriaDoMotor.Recuo(PainelFichaVisor.CornerRadius.TopRight, raio, PainelFichaVisor.BorderThickness.Right);
        var texto = Math.Max(0, PainelFichaVisor.Padding.Top - recuo);
        PainelFichaVisor.Padding = new(recuo);
        CabecalhoFichaVisor.Margin = new(texto, texto, 0, 0);
        StatusFichaVisor.Margin = new(texto, StatusFichaVisor.Margin.Top, texto, 0);
        RolagemFichaVisor.Margin = new(texto, 0, texto, 0);
        // Os botões das vistas (02/12/2026) espelham o SelectorBar oculto AbasImoveis, que a janela lê e muda: o clique escolhe a vista e
        // a mudança feita pela janela (por exemplo, "Ver no mapa") marca o botão certo. Clicar na vista ativa a mantém marcada.
        Ligar(BotaoVistaPesquisa, AbaPesquisa);
        Ligar(BotaoVistaVisor, AbaVisor);
        Ligar(BotaoVistaGoogleMaps, AbaGoogleMaps);
        AbasImoveis.SelectionChanged += (_, _) => Marcar();
        // O WebView2 desenha por conta própria. Desconte a borda para manter os arcos concêntricos.
        CantosArredondados.Aplicar(NavegadorGoogleMaps, GeometriaDoMotor.RaioInterno(MotorInterface.RaioCartao.TopLeft, 0, MotorInterface.Borda.Left));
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
