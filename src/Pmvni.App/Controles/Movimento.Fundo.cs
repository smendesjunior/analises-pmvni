using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace Pmvni.App;

public static partial class Movimento
{
    // Os modelos continuam responsáveis pelos estados e cores. O motor só
    // habilita a interpolação enquanto a superfície estiver montada.
    public static readonly DependencyProperty TransicaoFundoProperty = DependencyProperty.RegisterAttached(
        "TransicaoFundo", typeof(bool), typeof(Movimento), new PropertyMetadata(false, AoMudarFundo));
    public static bool GetTransicaoFundo(DependencyObject o) => (bool)o.GetValue(TransicaoFundoProperty);
    public static void SetTransicaoFundo(DependencyObject o, bool valor) => o.SetValue(TransicaoFundoProperty, valor);

    static void AoMudarFundo(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not FrameworkElement alvo) return;
        alvo.Loaded -= AtivarFundo;
        alvo.Unloaded -= DesativarFundo;
        if (e.NewValue is true)
        {
            // Registrar Loaded em um modelo já montado pode fazer IsLoaded voltar
            // a false até o próximo ciclo. A segunda ativação é idempotente.
            bool carregado = alvo.IsLoaded;
            alvo.Loaded += AtivarFundo;
            alvo.Unloaded += DesativarFundo;
            if (carregado) AtivarFundo(alvo, null);
        }
        else DesativarFundo(alvo, null);
    }

    // Um par de assinaturas do Windows por thread de interface. Na lista de pastas
    // virtualizada cada linha entrava e saía das duas notificações a cada rolagem.
    [ThreadStatic] static FundosAtivos? fundos;

    static void AtivarFundo(object sender, RoutedEventArgs? args)
    {
        var alvo = (FrameworkElement)sender;
        (fundos ??= new FundosAtivos(alvo.DispatcherQueue)).Incluir(alvo);
    }

    static void DesativarFundo(object sender, RoutedEventArgs? args)
    {
        if (fundos?.Retirar((FrameworkElement)sender) == true) fundos = null;
    }

    sealed class FundosAtivos
    {
        readonly HashSet<FrameworkElement> montados = [];
        readonly Microsoft.UI.Dispatching.DispatcherQueue fila;
        // Interpolar a partir de Transparent (branco sem alfa) cria um clarão no tema escuro.
        bool ativo = Permitido;

        public FundosAtivos(Microsoft.UI.Dispatching.DispatcherQueue fila)
        {
            this.fila = fila;
            // O alto contraste pode mudar sem alternar entre Light e Dark.
            try { Preferencias.ColorValuesChanged += AoMudarPreferencia; }
            catch (System.Runtime.InteropServices.COMException) { }
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                Preferencias.AnimationsEnabledChanged += AoMudarPreferencia;
            AparenciaDoMotor.MovimentoMudou += Atualizar;
        }

        public void Incluir(FrameworkElement alvo)
        {
            if (!montados.Add(alvo)) return;
            alvo.ActualThemeChanged += AoTrocarTema;
            Configurar(alvo, ativo);
        }

        void AoTrocarTema(FrameworkElement sender, object args) => Configurar(sender, Permitido);
        void AoMudarPreferencia(UISettings sender, object args) => fila.TryEnqueue(Atualizar);

        public bool Retirar(FrameworkElement alvo)
        {
            if (!montados.Remove(alvo)) return false;
            alvo.ActualThemeChanged -= AoTrocarTema;
            Configurar(alvo, false);
            if (montados.Count != 0) return false;
            try { Preferencias.ColorValuesChanged -= AoMudarPreferencia; }
            catch (System.Runtime.InteropServices.COMException) { }
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                Preferencias.AnimationsEnabledChanged -= AoMudarPreferencia;
            AparenciaDoMotor.MovimentoMudou -= Atualizar;
            return true;
        }

        void Atualizar() => Aplicar(Permitido);

        void Aplicar(bool animar)
        {
            if (ativo == animar) return;
            ativo = animar;
            if (!animar) InterromperEscalas();
            foreach (var alvo in montados) Configurar(alvo, animar);
        }

        void Configurar(FrameworkElement alvo, bool animar)
        {
            // Os itens usam o modelo nativo. Só interpolar o fundo se a raiz
            // der suporte a isso, sem animar a posição dos rótulos.
            if (alvo is Control && RaizDoModelo(alvo) is { } raiz) alvo = raiz;
            // No tema escuro, só evite BrushTransition quando o repouso é Transparent (#00FFFFFF),
            // que interpolaria pelo branco sem alfa. Superfícies opacas ou #00385C49 transicionam limpas.
            var fundoAtual = alvo is Border b ? b.Background : alvo is Grid g ? g.Background : null;
            bool brancoTransparente = fundoAtual is SolidColorBrush { Color: { A: 0, R: 255, G: 255, B: 255 } };
            var fundo = animar && (alvo.ActualTheme != ElementTheme.Dark || !brancoTransparente)
                ? new BrushTransition { Duration = TimeSpan.FromMilliseconds(Ritmo.Fundo) } : null;
            if (alvo is Border borda) borda.BackgroundTransition = fundo;
            else if (alvo is Grid grade) grade.BackgroundTransition = fundo;
        }
    }
}
