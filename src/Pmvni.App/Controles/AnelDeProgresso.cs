using System.Diagnostics;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Pmvni.App;

/// <summary>A fase fica com a tarefa, inclusive durante a ampliação. O relógio do
/// desenho não interfere na medição, no percentual informado ou nos comandos.</summary>
internal sealed class FaseDoAnel
{
    internal double Onda,Velocidade=.74;internal float Mx,My,X,Y;
    internal double Exibido;
    internal double Alvo = -1;

}

/// <summary>Malha polar do monitor. Toda a tipografia e a automação ficam no XAML externo.</summary>
internal sealed partial class AnelDeProgresso : Grid
{
    readonly record struct Amostra(Vector2 Eixo, float S2, float C2, float S3, float C3, float S4, float C4);
    static Amostra[] Amostras(int n) => Enumerable.Range(0, n).Select(i =>
    {
        var a = i * MathF.Tau / n;
        return new Amostra(new(MathF.Cos(a), MathF.Sin(a)), MathF.Sin(2*a), MathF.Cos(2*a),
            MathF.Sin(3*a), MathF.Cos(3*a), MathF.Sin(4*a), MathF.Cos(4*a));
    }).ToArray();
    static readonly Amostra[] Normal = Amostras(128), Grande = Amostras(184);
    static readonly Vector2[] Marcas = Enumerable.Range(0, 80).Select(i => Polar(i / 80f)).ToArray();
    static readonly Windows.UI.ViewManagement.AccessibilitySettings Acesso = new();
    static Vector2 Polar(float volta) => new(MathF.Sin(MathF.Tau * volta), -MathF.Cos(MathF.Tau * volta));
    static Color Cor(uint rgb, byte a = 255) => Color.FromArgb(a, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    static CanvasGradientStop Tom(float p, Color cor) => new() { Position = p, Color = cor };

    readonly FaseDoAnel fase;
    readonly bool grande;
    readonly Amostra[] amostras;
    readonly Vector2[] pontos;
    CanvasControl? tela;
    XamlRoot? raiz;
    bool ativo, pausado, incerto, alerta, inscrito;
    bool naTela = true;
    long instante;
    double? valor;
    float escalaUI=1,inicioUI=1,destinoUI=1;
    double decorridoUI,duracaoUI;
    internal void AmpliarUI(bool ativo){
        inicioUI=escalaUI;
        destinoUI=ativo&&Vidro.MovimentoAtivo?(float)Math.Clamp(Vidro.N("ZoomAnel",1.09),1,1.10):1;
        decorridoUI=0;duracaoUI=Vidro.N("ZoomAnelMs",380)/1000;
        if(duracaoUI<=0||!Vidro.MovimentoAtivo)escalaUI=destinoUI;
        Atualizar();
    }
    bool Mover => Vidro.MovimentoAtivo && Movimento.Permitido && (escalaUI!=destinoUI || ativo || pausado || Math.Abs(fase.Exibido - fase.Alvo) > .008);
    bool Visivel => IsLoaded && raiz?.IsHostVisible == true && naTela && Trabalhando.VisivelDeFato(this);

    internal AnelDeProgresso(double lado, FaseDoAnel? compartilhada = null, bool ampliado = false)
    {
        Width = Height = lado;
        IsHitTestVisible = false;
        fase = compartilhada ?? new();
        grande = ampliado;
        amostras = grande ? Grande : Normal;
        pontos = new Vector2[amostras.Length];
        Loaded += Ligar;
        Unloaded += Desligar;
        ActualThemeChanged += (_, _) => Atualizar();
        EffectiveViewportChanged += (_, e) =>
        {
            var v = e.EffectiveViewport;
            var dentro = v.Width > 0 && v.Height > 0 && v.X < Width && v.Y < Height && v.Right > 0 && v.Bottom > 0;
            if (dentro == naTela) return;
            naTela = dentro;
            Atualizar();
        };
    }

    internal void Mostrar(double? percentual, bool executando = false, bool emPausa = false, bool aviso = false)
    {
        valor = percentual;
        ativo = executando;
        pausado = emPausa;
        alerta = aviso;
        incerto = ativo && valor == null;
        var alvo = Math.Clamp(valor ?? 0, 0, 100);
        if (fase.Alvo < 0 || pausado || !Movimento.Permitido || valor == null) fase.Exibido = alvo;
        fase.Alvo = alvo;
        Atualizar();
    }

    void Ligar(object sender, RoutedEventArgs args)
    {
        raiz = XamlRoot;
        raiz.Changed += MudouRaiz;
        AparenciaDoMotor.MovimentoMudou += Atualizar;
        tela = new CanvasControl();
        tela.Draw += Desenhar;
        Children.Add(tela);
        Atualizar();
    }

    void Desligar(object sender, RoutedEventArgs args)
    {
        Parar();
        if (raiz != null) raiz.Changed -= MudouRaiz;
        raiz = null;
        AparenciaDoMotor.MovimentoMudou -= Atualizar;
        if (tela == null) return;
        tela.Draw -= Desenhar;
        tela.RemoveFromVisualTree();
        tela = null;
    }

    void MudouRaiz(XamlRoot sender, XamlRootChangedEventArgs args) => Atualizar();
    void Parar()
    {
        if (!inscrito) return;
        CompositionTarget.Rendering -= Quadro;
        inscrito = false;
    }

    internal void Atualizar()
    {
        if (tela == null) return;
        if (!Vidro.MovimentoAtivo || !Movimento.Permitido) fase.Exibido = fase.Alvo;
        if(!Vidro.MovimentoAtivo)escalaUI=destinoUI=1;
        if (!Visivel) { Parar(); return; }
        tela.Invalidate();
        if (!Mover) { Parar(); return; }
        if (inscrito) return;
        inscrito = true;
        instante = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += Quadro;
    }

    void Quadro(object? sender, object args)
    {
        if (!Visivel || !Mover) { Parar(); return; }
        var agora = Stopwatch.GetTimestamp();
        var dt = Stopwatch.GetElapsedTime(instante, agora).TotalSeconds;
        if(dt<.012)return;
        instante = agora;
        dt = Math.Min(.055, dt);
        if(escalaUI!=destinoUI){
            decorridoUI+=dt;
            var t=Math.Min(1,decorridoUI/duracaoUI);
            escalaUI=t>=1?destinoUI:inicioUI+(destinoUI-inicioUI)*(float)(1-Math.Pow(1-t,4));
        }
        fase.Velocidade+=((pausado?.74:ativo?2.08:.36)-fase.Velocidade)*(1-Math.Exp(-dt/.26));
        fase.Onda+=dt*fase.Velocidade;
        float k=(float)(1-Math.Exp(-dt/.15));fase.X+=(fase.Mx-fase.X)*k;fase.Y+=(fase.My-fase.Y)*k;
        fase.Exibido += (fase.Alvo - fase.Exibido) * (1 - Math.Exp(-dt/.095));
        if (Math.Abs(fase.Alvo - fase.Exibido) < .008) fase.Exibido = fase.Alvo;
        tela?.Invalidate();
    }

    void Desenhar(CanvasControl origem, CanvasDrawEventArgs args)
    {
        var c = args.DrawingSession;
        var largura = (float)Math.Min(origem.ActualWidth, origem.ActualHeight);
        if (largura <= 0) return;
        c.Transform = Matrix3x2.CreateScale(largura * escalaUI / 640) * Matrix3x2.CreateTranslation(largura / 2, largura / 2);
        bool escuro = ActualTheme == ElementTheme.Dark, contraste = Acesso.HighContrast;
        var tinta = contraste ? ((SolidColorBrush)Application.Current.Resources["SystemColorWindowTextColorBrush"]).Color :
            alerta ? Cor(escuro ? 0xffc187u : 0x995100u) : Cor(escuro ? 0xcaffebu : 0x00724bu);
        var tempo = (float)fase.Onda;
        var p = incerto ? .31f : (float)Math.Clamp(fase.Exibido / 100, 0, 1);
        var inicio = incerto && Movimento.Permitido ? tempo * .39f : 0;
        var pequeno = largura < 70;
        if (!contraste && !pequeno && (valor.HasValue || incerto))
        {
            using var halo = new CanvasRadialGradientBrush(origem, new[] {
                Tom(0, Cor(0, 0)), Tom(.34f, Cor(0x00b072, 0)),
                Tom(.75f, Cor(alerta ? 0xffae31u : escuro ? 0x29efb2u : 0x00b072u, escuro ? (byte)43 : (byte)26)),
                Tom(1, Cor(0x3cffbf, 0)) }) { RadiusX = 309, RadiusY = 309 };
            c.FillCircle(Vector2.Zero, 309, halo);
            Malha(origem, c, tempo, escuro);
        }
        var trilho = tinta;
        trilho.A = contraste ? (byte)95 : (byte)53;
        var traco = pequeno ? 22 : largura <= 112 ? 11 : 7.3f;
        c.DrawCircle(Vector2.Zero, 269, trilho, traco * .72f);
        if (!pequeno && !contraste)
            for (int i = 0; i < Marcas.Length; i++)
            {
                var cor = tinta;
                cor.A = !incerto && i / 80f < p ? (byte)180 : (byte)64;
                c.DrawLine(278 * Marcas[i], (i % 5 == 0 ? 286 : 282) * Marcas[i], cor, i % 5 == 0 ? 2.4f : 1.65f);
            }
        if (p <= 0) return;
        using var pincel = new CanvasLinearGradientBrush(origem, tinta,
            alerta || contraste ? tinta : Cor(escuro ? 0x4bffccu : 0x007474u))
            { StartPoint = new(-225, -240), EndPoint = new(200, 250) };
        using var caminho = new CanvasPathBuilder(origem);
        caminho.BeginFigure(269 * Polar(inicio));
        caminho.AddArc(Vector2.Zero, 269, 269, (inicio - .25f) * MathF.Tau, p * MathF.Tau);
        caminho.EndFigure(CanvasFigureLoop.Open);
        using var linha = CanvasGeometry.CreatePath(caminho);
        if (!contraste && !pequeno)
        {
            var brilho = tinta;
            brilho.A = 16;
            c.DrawGeometry(linha, brilho, traco + 20);
            brilho.A = 36;
            c.DrawGeometry(linha, brilho, traco + 8);
        }
        c.DrawGeometry(linha, pincel, traco);
        c.FillCircle(269 * Polar(inicio), traco / 2, tinta);
        var fim = 269 * Polar(inicio + p);
        var ponto = Math.Max(10.4f, traco * 1.05f);
        if (!contraste)
        {
            var brilho = tinta;
            brilho.A = 36;
            c.FillCircle(fim, ponto + 10, brilho);
        }
        c.FillCircle(fim, ponto, tinta);
        if (ativo && !incerto && Movimento.Permitido && p > .04f)
        {
            var volta = tempo * .29f % 1;
            for (int j = 0; j < 12; j++)
                c.FillCircle(269 * Polar(Math.Max(0, volta * p - j * .0025f)), traco / 2,
                    Cor(0xffffff, (byte)((12 - j) * 12 * MathF.Sin(volta * MathF.PI))));
        }
    }

    void Malha(CanvasControl origem, CanvasDrawingSession c, float t, bool escuro)
    {
        using var cor = new CanvasLinearGradientBrush(origem, new[] {
            Tom(0, Cor(alerta ? 0xff9992u : escuro ? 0xaafaccu : 0x1c7352u)),
            Tom(.43f, Cor(alerta ? 0xffb178u : escuro ? 0x56d8ffu : 0x497577u)),
            Tom(.78f, Cor(alerta ? 0xf4828du : escuro ? 0x35ffa9u : 0x078d61u)),
            Tom(1, Cor(alerta ? 0xfcc58cu : escuro ? 0xa6ffcfu : 0x418267u)) })
            { StartPoint = new(-200, -172), EndPoint = new(208, 188) };
        var deslocamento = 4 * new Vector2(MathF.Cos(t * .68f), MathF.Sin(t * .73f));
        const int linhas = 32;
        for (int j = 0; j < linhas; j++)
        {
            var u = j / (linhas - 1f);
            var s = u * 2 - 1;
            var giro = .09f * MathF.Sin(t * .56f + u * 2);
            var a = 3 * giro + t * .86f + u * 3.15f;
            var b = 4 * giro - t * .66f - u * 3.1f;
            var d = 2 * giro + t * .83f + fase.X;
            var h = t + giro * 2;
            var ca = 21 * MathF.Cos(a);
            var sa = 21 * MathF.Sin(a);
            var cb = 12 * MathF.Cos(b);
            var sb = 12 * MathF.Sin(b);
            var cd = 9 * MathF.Cos(d) + s * 5 * MathF.Sin(h);
            var sd = -9 * MathF.Sin(d) + s * 5 * MathF.Cos(h);
            for (int i = 0; i < pontos.Length; i++)
            {
                ref readonly var v = ref amostras[i];
                var r = 211 + 10 * s + ca * v.S3 + sa * v.C3 + cb * v.S4 + sb * v.C4 + cd * v.C2 + sd * v.S2;
                pontos[i] = r * v.Eixo + deslocamento + new Vector2(5*s*fase.Y,6*s*fase.X);
            }
            using var faixa = CanvasGeometry.CreatePolygon(origem, pontos);
            cor.Opacity = (.12f + .32f * (.5f + .5f * MathF.Cos(MathF.Tau * u + t * .9f))) * (escuro ? .86f : 1.06f);
            c.DrawGeometry(faixa, cor, (j == 0 || j == linhas - 1 ? 2 : 1.22f)*(float)Math.Clamp(Vidro.N("Malha",1),.6,2));
        }
    }
}
