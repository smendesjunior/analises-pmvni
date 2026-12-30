using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Pmvni.App;

/// <summary>Indicador único. Escala local com o mesmo eixo do desenho animado.</summary>
internal sealed partial class AnelDoMonitor : Grid
{
    readonly AnelDeProgresso normal;
    readonly TextBlock percentual, detalhe;
    readonly Grid moldura;
    internal TextBlock Percentual => percentual;
    internal TextBlock Legenda => detalhe;
    internal void FocoAnelUI(bool ativo){
        normal.AmpliarUI(ativo);
    }
    internal AnelDoMonitor(FaseDoAnel fase)
    {
        VerticalAlignment = VerticalAlignment.Center;
        Background=new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        AutomationProperties.SetAccessibilityView(this,AccessibilityView.Content);
        normal = new AnelDeProgresso(210, fase);
        moldura = Montar(normal, out percentual, out detalhe);
        PointerEntered+=(_,_)=>FocoAnelUI(true);
        PointerExited+=(_,_)=>FocoAnelUI(false);
        PointerCanceled+=(_,_)=>FocoAnelUI(false);
        PointerMoved+=(_,e)=>{var q=e.GetCurrentPoint(this).Position;fase.Mx=(float)(q.X/Math.Max(1,ActualWidth)*2-1);fase.My=(float)(q.Y/Math.Max(1,ActualHeight)*2-1);};
        PointerExited+=(_,_)=>{fase.Mx=fase.My=0;};
        Children.Add(moldura);
        // Reservar espaço para os tempos e a trilha em telas compactas e em alto DPI.
        XamlRoot? janela = null;
        void Dimensionar(XamlRoot raiz, XamlRootChangedEventArgs? _)
        {
            var area = raiz.Size;
            var max=Math.Clamp(Vidro.N("Anel",200),112,240);
            var tamanho=Math.Clamp(Math.Min((area.Width-670)*.48,(area.Height-370)*.405),112,max);
            moldura.Width=moldura.Height=normal.Width=normal.Height=Math.Round(tamanho*raiz.RasterizationScale)/raiz.RasterizationScale;
            percentual.MaxWidth=tamanho*.78;detalhe.MaxWidth=tamanho*.84;
            AjustarUI();
        }
        Loaded += (_, _) =>
        {
            janela = XamlRoot;
            if (janela is null) return;
            janela.Changed += Dimensionar;
            Dimensionar(janela, null);
        };
        Unloaded += (_, _) =>
        {
            if (janela != null) janela.Changed -= Dimensionar;
            janela = null;
        };
    }

    void AjustarUI(){
        var k=Math.Clamp(normal.Width/200,.62,1.06);
        Vidro.Tipo(percentual,(percentual.Text.Length<=4?Vidro.N("FontePorcentagem",37):27)*k,620,true,corDoEstilo: true);
        Vidro.Tipo(detalhe,Math.Max(10,Vidro.N("FonteStatus",12)*k),550,corDoEstilo: true);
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
                Style = (Style)Application.Current.Resources["PmvniTextoAnel"],
                TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                FontSize = tamanho, FontWeight = FontWeights.SemiBold
            };
            AutomationProperties.SetAccessibilityView(t, AccessibilityView.Raw);
            centro.Children.Add(t);
            return t;
        }
        valor = Linha(maior ? 46 : 22);
        legenda = Linha(maior ? 18 : 15);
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
        var legenda = pausa ? "Pausada" : !string.IsNullOrEmpty(origem) ? origem : curto.Length <= 10 ? curto : "";
        percentual.FontSize = texto.Length <= 4 ? 37 : texto.Length <= 6 ? 28 : 21;
        percentual.Text = texto;
        detalhe.Text = legenda;AjustarUI();
        var nome = "Progresso global da análise, " + texto + " " + origem + ", " + estado;
        AutomationProperties.SetName(this, nome);
        AutomationProperties.SetHelpText(this, ajuda);
        normal.Mostrar(valor, emCurso, pausa, aviso);
    }
}
