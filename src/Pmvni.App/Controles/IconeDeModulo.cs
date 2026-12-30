using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

/// <summary>Glifo vetorial do módulo, compartilhado pelo trilho e pelo cabeçalho.</summary>
public sealed class IconeDeModulo : UserControl
{
    public static readonly DependencyProperty ModuloProperty = DependencyProperty.Register(
        nameof(Modulo), typeof(Modulo), typeof(IconeDeModulo),
        new PropertyMetadata((Modulo)(-1), (o, e) => ((IconeDeModulo)o).Desenhar((Modulo)e.NewValue)));

    public Modulo Modulo
    {
        get => (Modulo)GetValue(ModuloProperty);
        set => SetValue(ModuloProperty, value);
    }

    readonly Microsoft.UI.Xaml.Shapes.Path desenho = new()
    {
        StrokeThickness = 0.96,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round,
    };

    readonly Microsoft.UI.Xaml.Shapes.Path solido = new();
    double traco=1.32;
    internal double EspessuraTrilho { set {traco=value;Nativo();} }
    readonly Canvas plano=new();
    string? bruto;
    internal double TamanhoUI {get;private set;}
    internal void AjustarVetorUI(double tamanho){
        var dpi=XamlRoot?.RasterizationScale??1;
        var lado=Math.Round(tamanho*dpi);
        if(lado<=0 || double.IsNaN(Width))return;
        var escala=lado/(24*dpi);
        var origem=Math.Round((Width*dpi-lado)/2)/dpi;
        TamanhoUI=lado/dpi;
        void Aplicar(Geometry? g){
            if(g==null)return;
            if(g.Transform is not MatrixTransform mt)g.Transform=mt=new MatrixTransform();
            mt.Matrix=new Microsoft.UI.Xaml.Media.Matrix(escala,0,0,escala,origem,origem);
        }
        desenho.StrokeThickness=Math.Max(1,Math.Round(lado*traco/24*4)/4)/dpi;
        Aplicar(desenho.Data);Aplicar(solido.Data);
    }
    void Nativo(){
        var escala=XamlRoot?.RasterizationScale??1;
        var lado=Math.Round((double.IsNaN(Width)?21:Width)*escala);
        if(lado<1)return;
        plano.Width=plano.Height=lado/escala;
        double peso=Math.Max(1,Math.Round(lado*traco/24*4)/4);
        desenho.StrokeThickness=peso/escala;
        if(bruto!=null){
            string caminho=bruto;
            if(!bruto.Contains('A')&&!bruto.Contains('F')){
                // Um contorno de um pixel passa pelo centro do pixel. Para dois, pela aresta.
                var deslocamento=((int)Math.Round(peso)%2)*.5;
                caminho=System.Text.RegularExpressions.Regex.Replace(bruto,@"\d+(\.\d+)?",m=>{
                    var x=double.Parse(m.Value,System.Globalization.CultureInfo.InvariantCulture)*lado/24;
                    var alvo=Math.Round(x-deslocamento)+deslocamento;
                    return ((x+(alvo-x)*(lado<=27?.8:.45))*24/lado).ToString("0.#####",System.Globalization.CultureInfo.InvariantCulture);
                });
            }
            desenho.Data=(Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry),caminho);
            desenho.Data.Transform=new ScaleTransform{ScaleX=lado/(24*escala),ScaleY=lado/(24*escala)};
        }
        if(solido.Data!=null)solido.Data.Transform=new ScaleTransform{ScaleX=lado/(24*escala),ScaleY=lado/(24*escala)};
    }
    bool preenchido;

    // WhatsApp (Simple Icons v16, icons/whatsapp.svg). Curvas em coordenadas absolutas na grade dos módulos.
    // O recorte interno dá ao balão o mesmo traço de 0,96 na grade de 24. Na seleção, só o telefone fica vazado.
    const string BalaoWhatsApp = "M18.77 5.19C16.99 3.4 14.57 2.39 12.04 2.4C6.8 2.4 2.53 6.67 2.53 11.91C2.53 13.59 2.96 15.23 3.8 16.67L2.45 21.6L7.49 20.28C8.88 21.04 10.45 21.43 12.04 21.44C17.28 21.44 21.55 17.17 21.55 11.92C21.56 9.4 20.56 6.97 18.77 5.19Z";
    const string InteriorWhatsApp = "M12.04 20.46C10.51 20.46 9 20.05 7.69 19.27L7.44 19.12L4.03 20.02L4.95 16.7L4.8 16.46C3.95 15.09 3.5 13.52 3.5 11.91C3.5 7.2 7.34 3.37 12.05 3.37C14.32 3.37 16.47 4.26 18.09 5.87C19.69 7.48 20.59 9.65 20.59 11.92C20.58 16.62 16.75 20.46 12.04 20.46Z";
    const string TelefoneWhatsApp = "M16.38 13.91C16.14 13.79 14.97 13.21 14.75 13.13C14.54 13.05 14.38 13.01 14.22 13.25C14.06 13.49 13.6 14.02 13.47 14.18C13.33 14.34 13.19 14.36 12.95 14.24C12.71 14.12 11.95 13.87 11.04 13.06C10.33 12.43 9.85 11.65 9.72 11.42C9.58 11.18 9.7 11.05 9.82 10.93C9.93 10.82 10.06 10.65 10.18 10.52C10.3 10.38 10.34 10.28 10.42 10.12C10.49 9.96 10.46 9.82 10.4 9.7C10.34 9.58 9.86 8.41 9.66 7.94C9.47 7.47 9.27 7.54 9.13 7.53C8.99 7.52 8.83 7.52 8.67 7.52C8.51 7.52 8.26 7.58 8.04 7.82C7.82 8.06 7.21 8.63 7.21 9.8C7.21 10.97 8.06 12.1 8.18 12.26C8.3 12.42 9.85 14.82 12.24 15.85C12.8 16.09 13.25 16.24 13.59 16.35C14.16 16.53 14.68 16.51 15.09 16.44C15.55 16.38 16.5 15.87 16.69 15.31C16.89 14.76 16.89 14.28 16.83 14.18C16.77 14.08 16.62 14.02 16.38 13.91Z";

    const string FormatoGemini = "M12 2C12.8 7.5 16.5 11.2 22 12C16.5 12.8 12.8 16.5 12 22C11.2 16.5 7.5 12.8 2 12C7.5 11.2 11.2 7.5 12 2Z";

    const string FormatoAlfresco = "M3 9V8Q3 3 8 3H9Q10 3 10 4V5Q10 10 5 10H4Q3 10 3 9Z M14 9V8Q14 3 19 3H20Q21 3 21 4V5Q21 10 16 10H15Q14 10 14 9Z M3 20V19Q3 14 8 14H9Q10 14 10 15V16Q10 21 5 21H4Q3 21 3 20Z M14 20V19Q14 14 19 14H20Q21 14 21 15V16Q21 21 16 21H15Q14 21 14 20Z";

    const string FormatoAjustes = "M10 3H14L14.5 5.4L16 6.3L18.3 5.5L20.4 9L18.7 10.8V13.2L20.4 15L18.3 18.5L16 17.7L14.5 18.6L14 21H10L9.5 18.6L8 17.7L5.7 18.5L3.6 15L5.3 13.2V10.8L3.6 9L5.7 5.5L8 6.3L9.5 5.4Z M15 12A3 3 0 1 1 9 12A3 3 0 1 1 15 12Z";

    internal static readonly TimeSpan DuracaoDaTransicao = TimeSpan.FromMilliseconds(190);
    internal bool Desenhado => desenho.Data is not null && ActualWidth > 0 && ActualHeight > 0;

    public IconeDeModulo()
    {
        Width = Height = 26;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        Style = (Style)Application.Current.Resources["PmvniGlifoModuloStyle"];
        solido.SetBinding(Microsoft.UI.Xaml.Shapes.Shape.FillProperty,
            new Binding { Source = this, Path = new PropertyPath(nameof(Foreground)) });
        plano.Children.Add(desenho);plano.Children.Add(solido);Content=plano;Loaded+=(_,_)=>Nativo();SizeChanged+=(_,_)=>Nativo();
    }

    internal bool MostrarPreenchido(bool sim, bool animar)
    {
        if (preenchido == sim) return false;
        preenchido = sim;
        if (sim && solido.Data is null)
        {
            ElementCompositionPreview.GetElementVisual(solido).Opacity = 0;
            solido.Data = GeometriaPreenchida(Modulo);Nativo();
        }
        AlterarOpacidade(desenho, sim ? 0 : 1, animar);
        AlterarOpacidade(solido, sim ? 1 : 0, animar);
        return true;
    }

    static void AlterarOpacidade(UIElement elemento, float destino, bool animar)
    {
        var visual = ElementCompositionPreview.GetElementVisual(elemento);
        if (!animar)
        {
            visual.StopAnimation(nameof(visual.Opacity));
            visual.StopAnimation(nameof(visual.Scale));
            visual.Opacity = destino;
            visual.Scale = System.Numerics.Vector3.One;
            return;
        }
        var c = visual.Compositor;
        var transicao = c.CreateScalarKeyFrameAnimation();
        transicao.InsertExpressionKeyFrame(0f, "this.StartingValue");
        transicao.InsertKeyFrame(1f, destino, Movimento.CurvaPadrao(c));
        transicao.Duration = DuracaoDaTransicao;
        visual.StartAnimation(nameof(visual.Opacity), transicao);
        if (destino >= 1f)
        {
            visual.CenterPoint = new System.Numerics.Vector3(12f, 12f, 0f);
            var mola = c.CreateSpringVector3Animation();
            mola.InitialValue = new System.Numerics.Vector3(.88f, .88f, 1f);
            mola.FinalValue = System.Numerics.Vector3.One;
            mola.DampingRatio = Ritmo.AmortecimentoBotao;
            mola.Period = TimeSpan.FromMilliseconds(Ritmo.PeriodoBotao);
            visual.StartAnimation(nameof(visual.Scale), mola);
        }
    }

    // As formas mantêm os motivos dos ícones dos módulos, desenhados em uma grade de 24 DIP.
    void Desenhar(Modulo modulo)
    {
        var caminho = modulo switch
        {
            Modulo.Correio => "M3 10L6 7M18 7L21 10M6 12V5Q6 3 8 3H16Q18 3 18 5V12M9 6.5H15M9 9.5H15 M3 10L12 15.5L21 10V19Q21 21 19 21H5Q3 21 3 19Z",
            Modulo.Relatorios => "M6 2.5H14L19.5 8V19.5Q19.5 21.5 17.5 21.5H6Q4 21.5 4 19.5V4.5Q4 2.5 6 2.5Z M14 2.5V7Q14 8 15 8H19.5M7 12H16.5M7 15H16.5M7 18H13",
            Modulo.Despachos => "M18 7V5Q18 3 16 3H6Q4 3 4 5V19Q4 21 6 21H15Q18 21 18 18V16M7 7H14M7 10.5H13M7 14H10 M12.5 15.5L19.5 8.5Q20.2 7.8 21 8.6L22 9.6Q22.8 10.4 22 11.2L15 18L11.5 19Z M18 10L20.5 12.5",
            Modulo.Processos => "M3 20Q2 20 2 18V6Q2 4 4 4H8L11 7H18Q20 7 20 9V10M6 12Q6.4 10 8 10H20.5Q22.3 10 21.8 12L19.8 18.5Q19.4 20 17.8 20H3L6 12Z",
            Modulo.Legislacao => "M3 3H7.5V21H3Z M7.5 3H12V21H7.5M3 7H12M3 17H12 M13 5L17.2 3.6L22.4 19.8L18.2 21.2Z M14.3 9L18.5 7.6M17 17.5L21.2 16.1",
            Modulo.Acompanhamento => "M2.5 21H21.5M4 21V13.5H8V21M10 21V9H14V21M16 21V4H20V21",
            Modulo.Alvaras => "M10 21H5Q3 21 3 19V5Q3 3 5 3H15Q17 3 17 5V10M6 7H14M6 10H13M6 13H9 M22 17A5 5 0 1 1 12 17A5 5 0 1 1 22 17Z M14.8 17L16.4 18.6L19.3 15.6",
            Modulo.Pdf => "M5 2H14L19 7V22H5Z M14 2V7H19 M8 12H16 M8 16H14",
            Modulo.Cad => "M3 21V3L21 21Z M7 17V12L12 17Z M3 8H5M3 11H5M3 14H5M3 17H5",
            Modulo.WhatsApp => "F0 " + BalaoWhatsApp + InteriorWhatsApp + TelefoneWhatsApp,
            Modulo.Gemini => FormatoGemini,
            Modulo.Imoveis => "M20 10C20 15 12 22 12 22S4 15 4 10A8 8 0 1 1 20 10Z M7.5 10.5L12 6.5L16.5 10.5M9 9.2V14H15V9.2",
            Modulo.Essencial => "M8 7V5Q8 3.5 9.5 3.5H14.5Q16 3.5 16 5V7M3 7H21Q22 7 22 9V18Q22 20 20 20H4Q2 20 2 18V9Q2 7 3 7Z M2 10.5Q12 15 22 10.5M10 13H14V15.5H10Z",
            Modulo.Gpi => "M2.5 8L12 2.5L21.5 8V9.5H2.5Z M5.5 9.5V18M9.8 9.5V18M14.2 9.5V18M18.5 9.5V18M4 18H20V21H4Z",
            Modulo.Alfresco => FormatoAlfresco,
            Modulo.Ajustes => FormatoAjustes,
            _ => throw new ArgumentOutOfRangeException(nameof(modulo)),
        };
        // O símbolo do WhatsApp já contém o contorno do balão e a silhueta do telefone.
        var marca = modulo == Modulo.WhatsApp;
        desenho.ClearValue(marca ? Microsoft.UI.Xaml.Shapes.Shape.StrokeProperty : Microsoft.UI.Xaml.Shapes.Shape.FillProperty);
        desenho.SetBinding(marca ? Microsoft.UI.Xaml.Shapes.Shape.FillProperty : Microsoft.UI.Xaml.Shapes.Shape.StrokeProperty,
            new Binding { Source = this, Path = new PropertyPath(nameof(Foreground)) });
        bruto=caminho;Nativo();
        if (solido.Data is not null) {solido.Data=GeometriaPreenchida(modulo);Nativo();}
    }

    // As áreas vazadas preservam os detalhes em todos os temas, inclusive em alto contraste.
    static Geometry GeometriaPreenchida(Modulo modulo)
    {
        var caminho = modulo switch
        {
            Modulo.Correio => "M3 10.5L12 16L21 10.5V19Q21 21 19 21H5Q3 21 3 19Z M6.5 4.8Q6.5 3 8.3 3H15.7Q17.5 3 17.5 4.8V11.2L12 14.6L6.5 11.2Z M9 6H15V7.3H9Z M9 9H15V10.3H9Z",
            Modulo.Relatorios => "M6 2.5H13.5V7.2Q13.5 8.5 15 8.5H19.5V19.5Q19.5 21.5 17.5 21.5H6Q4 21.5 4 19.5V4.5Q4 2.5 6 2.5Z M15 3.2L18.8 7H15.8Q15 7 15 6.2Z M7.5 11.3H16.5V12.7H7.5Z M7.5 14.3H16.5V15.7H7.5Z M7.5 17.3H13.5V18.7H7.5Z",
            Modulo.Despachos => "M6 3H16Q18 3 18 5V8.1L11.1 15L9.6 20.2L14.5 18.7L18 15.2V18.7Q18 21 15.7 21H6Q4 21 4 19V5Q4 3 6 3Z M7 6.3H14.5V7.7H7Z M7 9.8H13V11.2H7Z M7 13.3H10V14.7H7Z M11.2 18.9L12.2 15.7L18.4 9.5L20.9 12L14.7 18.2Z M19.4 8.5L20 7.9Q20.6 7.3 21.2 7.9L22.5 9.2Q23.1 9.8 22.5 10.4L21.9 11Z",
            Modulo.Processos => "M2 6Q2 4 4 4H8L11 7H18Q19.8 7 20 8.6H8Q6.1 8.6 5.4 10.8L3 17.7Q2 17.6 2 16.2Z M4.1 20L7 11.6Q7.5 10 9 10H20.8Q22.6 10 22 11.7L19.5 18.4Q18.9 20 17.3 20Z",
            Modulo.Legislacao => "M3.2 3H7V21H3.2Z M8.3 3H12.1V21H8.3Z M13.2 5.1L17 3.8L22.2 19.9L18.4 21.2Z M4 6.5H6.2V7.8H4Z M9.1 6.5H11.3V7.8H9.1Z M4 16.8H6.2V18.1H4Z M9.1 16.8H11.3V18.1H9.1Z M14.9 8.2L17.1 7.5L17.5 8.7L15.3 9.4Z M17.7 16.9L19.9 16.2L20.3 17.4L18.1 18.1Z",
            Modulo.Acompanhamento => "M2.5 20.5H4V13.5H8V20.5H10V9H14V20.5H16V4H20V20.5H21.5V22H2.5Z",
            Modulo.Alvaras => "M5 3H15Q17 3 17 5V10.4Q11 10.4 10.5 16Q10.2 19 11.9 21H5Q3 21 3 19V5Q3 3 5 3Z M6 6.3H14V7.7H6Z M6 9.3H13V10.7H6Z M6 12.3H9.5V13.7H6Z M22 17A5 5 0 1 1 12 17A5 5 0 1 1 22 17Z M14 17.2L15 16.2L16.4 17.6L19.1 14.8L20.1 15.8L16.4 19.6Z",
            Modulo.Pdf => "M5 2H14L19 7V22H5Z M13.5 3.5V7.5H17.5Z M8 11.3H16V12.7H8Z M8 15.3H14V16.7H8Z",
            Modulo.Cad => "M3 21V3L21 21Z M7 17V12L12 17Z M3 11H5V12H3Z M3 14H5V15H3Z M3 17H5V18H3Z",
            Modulo.WhatsApp => BalaoWhatsApp + TelefoneWhatsApp,
            Modulo.Gemini => FormatoGemini,
            Modulo.Imoveis => "M20 10C20 15 12 22 12 22S4 15 4 10A8 8 0 1 1 20 10Z M12 5.9L17.6 11.1H15.9V14.8H12.8V11.9H11.2V14.8H8.1V11.1H6.4Z",
            Modulo.Essencial => "M7.3 6.4V5.3Q7.3 3.4 9.3 3.4H14.7Q16.7 3.4 16.7 5.3V6.4H15.2V5.4Q15.2 4.9 14.6 4.9H9.4Q8.8 4.9 8.8 5.4V6.4Z M4 7.6H20Q22 7.6 22 9.5V18Q22 20 20 20H4Q2 20 2 18V9.5Q2 7.6 4 7.6Z M3.5 11Q6 12.1 9.1 12.3V13.7Q6 13.5 3.5 12.4Z M14.9 12.3Q18 12.1 20.5 11V12.4Q18 13.5 14.9 13.7Z M10.3 12.3H13.7V15.1H10.3Z",
            Modulo.Gpi => "M2.5 8L12 2.5L21.5 8V9.5H2.5Z M4.6 10.9H6.6V18H8.9V10.9H10.9V18H13.1V10.9H15.1V18H17.4V10.9H19.4V18H21V21H3V18H4.6Z",
            Modulo.Alfresco => FormatoAlfresco,
            Modulo.Ajustes => FormatoAjustes,
            _ => throw new ArgumentOutOfRangeException(nameof(modulo)),
        };
        return (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), "F0 " + caminho);
    }

}
