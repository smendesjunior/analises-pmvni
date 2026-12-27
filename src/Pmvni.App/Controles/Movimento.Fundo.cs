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
            alvo.Loaded += AtivarFundo;
            alvo.Unloaded += DesativarFundo;
            if (alvo.IsLoaded) AtivarFundo(alvo, null);
        }
        else DesativarFundo(alvo, null);
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, Fundo> Fundos = new();

    static void AtivarFundo(object sender, RoutedEventArgs? args)
    {
        var alvo = (FrameworkElement)sender;
        if (Fundos.TryGetValue(alvo, out var ativo)) { ativo.Atualizar(); return; }
        Fundos.Add(alvo, new Fundo(alvo));
    }

    static void DesativarFundo(object sender, RoutedEventArgs? args)
    {
        if (Fundos.Remove((FrameworkElement)sender, out var fundo)) fundo.Desligar();
    }

    sealed class Fundo
    {
        readonly FrameworkElement alvo;
        readonly Microsoft.UI.Dispatching.DispatcherQueue fila;
        bool? ativo;

        public Fundo(FrameworkElement alvo)
        {
            this.alvo = alvo;
            fila = alvo.DispatcherQueue;
            alvo.ActualThemeChanged += AoTrocarTema;
            // O alto contraste pode mudar sem alternar entre Light e Dark.
            try { Preferencias.ColorValuesChanged += AoMudarPreferencia; }
            catch (System.Runtime.InteropServices.COMException) { }
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                Preferencias.AnimationsEnabledChanged += AoMudarPreferencia;
            Atualizar();
        }

        void AoTrocarTema(FrameworkElement sender, object args) => Atualizar();
        void AoMudarPreferencia(UISettings sender, object args) =>
            fila.TryEnqueue(() => { if (Fundos.TryGetValue(alvo, out var atual) && atual == this) Atualizar(); });

        public void Desligar()
        {
            alvo.ActualThemeChanged -= AoTrocarTema;
            try { Preferencias.ColorValuesChanged -= AoMudarPreferencia; }
            catch (System.Runtime.InteropServices.COMException) { }
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                Preferencias.AnimationsEnabledChanged -= AoMudarPreferencia;
            Aplicar(false);
        }

        public void Atualizar() => Aplicar(Permitido);

        void Aplicar(bool animar)
        {
            if (ativo == animar) return;
            ativo = animar;
            var fundo = animar ? new BrushTransition { Duration = TimeSpan.FromMilliseconds(Ritmo.Fundo) } : null;
            if (alvo is Border borda) borda.BackgroundTransition = fundo;
            else if (alvo is Grid grade)
            {
                grade.BackgroundTransition = fundo;
                if (grade.Shadow is ThemeShadow)
                    grade.TranslationTransition = animar ? new Vector3Transition { Duration = TimeSpan.FromMilliseconds(Ritmo.Elevacao) } : null;
            }
        }
    }
}
