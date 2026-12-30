using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Pmvni.App;

/// <summary>Duas escalas do mesmo indicador. A ampliação é somente de leitura.</summary>
internal sealed partial class AnelDoMonitor : Button
{
    readonly FaseDoAnel fase;
    readonly AnelDeProgresso normal, grande;
    readonly TextBlock percentual, detalhe, numero, situacao;
    readonly Flyout ampliar;
    internal Grid Ampliacao { get; }
    internal TextBlock Percentual => percentual;

    internal AnelDoMonitor(FaseDoAnel compartilhada)
    {
        fase = compartilhada;
        Style = (Style)Application.Current.Resources["PmvniBaseDiscreto"];
        Padding = BorderThickness = new Thickness(0);
        CornerRadius = new CornerRadius(64);
        VerticalAlignment = VerticalAlignment.Center;
        ToolTipService.SetToolTip(this, "Ampliar progresso da análise");
        normal = new AnelDeProgresso(124, fase);
        grande = new AnelDeProgresso(280, fase, true);
        Content = Montar(normal, out percentual, out detalhe);
        Ampliacao = Montar(grande, out numero, out situacao);
        ampliar = PartesDoMotor.CriarFlyout(Ampliacao, FlyoutPlacementMode.Bottom);
        Loaded += (_, _) => ampliar.XamlRoot = XamlRoot;
        Flyout = ampliar;
        ampliar.Opening += (_, _) => Alternar(true);
        ampliar.Closed += (_, _) => Alternar(false);
        Unloaded += (_, _) =>
        {
            if (ampliar.IsOpen) ampliar.Hide();
        };
    }

    void Alternar(bool aberto)
    {
        fase.Ampliado = aberto;
        normal.Atualizar();
        grande.Atualizar();
    }

    static Grid Montar(AnelDeProgresso desenho, out TextBlock valor, out TextBlock legenda)
    {
        var maior = desenho.Width > 160;
        var centro = new StackPanel { VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center, Spacing = maior ? 3 : 0, Width = desenho.Width * .55 };
        TextBlock Linha(double tamanho)
        {
            var t = new TextBlock
            {
                Style = (Style)Application.Current.Resources["PmvniTextoCorpo"],
                TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                FontSize = tamanho, FontWeight = FontWeights.SemiBold
            };
            AutomationProperties.SetAccessibilityView(t, AccessibilityView.Raw);
            centro.Children.Add(t);
            return t;
        }
        valor = Linha(maior ? 46 : 22);
        legenda = Linha(maior ? 18 : 11);
        var g = new Grid { Width = desenho.Width, Height = desenho.Height };
        g.Children.Add(desenho);
        g.Children.Add(centro);
        AutomationProperties.SetAccessibilityView(desenho, AccessibilityView.Raw);
        return g;
    }

    internal void Mostrar(double? valor, string rotulo, string estado, bool emCurso, bool pausa, bool aviso, string origem, string ajuda)
    {
        var texto = string.IsNullOrWhiteSpace(rotulo) ? "—" : rotulo;
        var curto = pausa ? "Pausada" : emCurso ? "Em curso" :
            estado.StartsWith("Análise ", StringComparison.Ordinal) ? estado.Substring(8) : estado;
        if (curto.Length > 0) curto = char.ToUpperInvariant(curto[0]) + curto[1..];
        if (!valor.HasValue) origem = "";
        var legenda = !string.IsNullOrEmpty(origem) ? origem : curto.Length <= 10 ? curto : "";
        percentual.FontSize = texto.Length <= 4 ? 23 : texto.Length <= 6 ? 17 : 14;
        numero.FontSize = texto.Length <= 4 ? 49 : texto.Length <= 6 ? 36 : 28;
        percentual.Text = numero.Text = texto;
        detalhe.Text = legenda;
        var descricao = curto.Length > 18 || valor == null ? estado : curto;
        situacao.Text = string.IsNullOrEmpty(origem) ? descricao : descricao + "\n" + origem;
        situacao.FontSize = situacao.Text.Length > 21 ? 15 : 19;
        var nome = "Progresso global da análise, " + texto + " " + origem + ", " + estado;
        AutomationProperties.SetName(this, nome);
        AutomationProperties.SetName(Ampliacao, nome);
        AutomationProperties.SetHelpText(this, ajuda + " Pressione Enter para ampliar.");
        normal.Mostrar(valor, emCurso, pausa, aviso);
        grande.Mostrar(valor, emCurso, pausa, aviso);
    }
}
