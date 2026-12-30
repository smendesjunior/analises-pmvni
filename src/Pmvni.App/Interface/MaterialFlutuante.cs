using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinRT;

namespace Pmvni.App;

/// <summary>Acrílico da janela, cotas de sombra e relevo dos campos sobre uma folha flutuante.</summary>
internal static class MaterialFlutuante
{
    static float Elevacao(string chave) => (float)(double)Application.Current.Resources[chave];
    internal static float ElevacaoFolha => Elevacao("PmvniElevacaoEscrita");
    internal static float ElevacaoAcao => Elevacao("PmvniElevacaoAcao");
    static float ElevacaoCampo => Elevacao("PmvniElevacaoCampo");
    internal static double OpacidadeFundo(bool acrilico, bool altoContraste) => acrilico && !altoContraste ? .01 : 1;
    internal static double MargemTitulo => GeometriaDoMotor.Recuo(
        ((CornerRadius)Application.Current.Resources["PmvniRaioExternoJanela"]).TopLeft,
        MotorInterface.RaioRotulo.TopLeft, 0);

    internal static void Relevo(FrameworkElement alvo, Control entrada)
    {
        // A transição muda só a profundidade. O texto e a área de clique ficam imóveis.
        bool sobre = false, foco = false;
        float repouso = ElevacaoCampo, apontado = Elevacao("PmvniElevacaoCampoSobre"), ativo = Elevacao("PmvniElevacaoCampoFoco");
        void Atualizar()
        {
            if (!alvo.IsLoaded || alvo.Shadow == null) return;
            alvo.TranslationTransition = Movimento.Permitido
                ? alvo.TranslationTransition ?? new Vector3Transition { Duration = TimeSpan.FromMilliseconds(Ritmo.Sobre) }
                : null;
            alvo.Translation = new(0, 0, foco ? ativo : sobre ? apontado : repouso);
        }
        entrada.PointerEntered += (_, _) => { sobre = true; Atualizar(); };
        entrada.PointerExited += (_, _) => { sobre = false; Atualizar(); };
        entrada.GotFocus += (_, _) => { foco = true; Atualizar(); };
        entrada.LostFocus += (_, _) => { foco = false; Atualizar(); };
    }

    internal static void Elevar(UIElement alvo, ThemeShadow? sombra, float? altura = null)
    {
        alvo.TranslationTransition = null;
        alvo.Shadow = sombra;
        alvo.Translation = sombra == null ? default : new(0, 0, altura ?? ElevacaoCampo);
    }

    // O retorno informa se a janela recebeu o acrílico e se o alto contraste está em uso.
    internal static void Acompanhar(Window janela, FrameworkElement painel, Action<bool, bool> aplicar)
    {
        var acesso = new Windows.UI.ViewManagement.AccessibilitySettings();
        var cores = new Windows.UI.ViewManagement.UISettings();
        var fila = painel.DispatcherQueue;
        DesktopAcrylicController? acrilico = null;
        var configuracao = new SystemBackdropConfiguration { IsInputActive = true };
        bool encerrada = false;

        void LiberarMaterial()
        {
            acrilico?.Dispose();
            acrilico = null;
        }

        // Um único desfoque da área de trabalho. Os campos usam pincéis do tema
        // sobre o mesmo material, sem criar outra superfície de desfoque por campo.
        void AtualizarMaterial(bool escuro)
        {
            try
            {
                if (!Movimento.TransparenciaPermitida || !DesktopAcrylicController.IsSupported())
                {
                    LiberarMaterial();
                    return;
                }
                configuracao.Theme = escuro ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light;
                if (acrilico == null)
                {
                    fila.EnsureSystemDispatcherQueue();
                    acrilico = new DesktopAcrylicController { Kind = DesktopAcrylicKind.Base };
                    if (!acrilico.AddSystemBackdropTarget(janela.As<ICompositionSupportsSystemBackdrop>()))
                    {
                        LiberarMaterial();
                        return;
                    }
                    acrilico.SetSystemBackdropConfiguration(configuracao);
                }
                // A camada de escrita já tem preenchimento próprio sobre o vidro.
                acrilico.TintColor = escuro ? Windows.UI.Color.FromArgb(255, 28, 28, 28) : Windows.UI.Color.FromArgb(255, 255, 255, 255);
                acrilico.TintOpacity = (float)AparenciaDoMotor.Tinta(escuro ? .102 : .034);
                acrilico.LuminosityOpacity = (float)AparenciaDoMotor.Tinta(escuro ? .247 : .136);
                acrilico.FallbackColor = escuro ? Windows.UI.Color.FromArgb(255, 37, 37, 37) : Windows.UI.Color.FromArgb(255, 245, 245, 245);
            }
            catch (Exception erro) when (erro is System.Runtime.InteropServices.COMException or InvalidCastException or NotSupportedException)
            {
                LiberarMaterial();
            }
        }

        void Atualizar()
        {
            if (encerrada) return;
            bool escuro = painel.ActualTheme == ElementTheme.Dark;
            AtualizarMaterial(escuro);
            aplicar(acrilico != null, acesso.HighContrast);
        }
        void Ativada(object _, WindowActivatedEventArgs evento) =>
            configuracao.IsInputActive = evento.WindowActivationState != WindowActivationState.Deactivated;
        void Tema(FrameworkElement _, object evento) => Atualizar();
        void Contraste(Windows.UI.ViewManagement.UISettings _, object evento) => fila.TryEnqueue(Atualizar);
        Atualizar();
        janela.Activated += Ativada;
        AparenciaDoMotor.Mudou += Atualizar;
        painel.ActualThemeChanged += Tema;
        try { cores.ColorValuesChanged += Contraste; cores.AdvancedEffectsEnabledChanged += Contraste; }
        catch (System.Runtime.InteropServices.COMException) { }
        janela.Closed += (_, _) =>
        {
            encerrada = true;
            AparenciaDoMotor.Mudou -= Atualizar;
            janela.Activated -= Ativada;
            LiberarMaterial();
            painel.ActualThemeChanged -= Tema;
            try { cores.ColorValuesChanged -= Contraste; cores.AdvancedEffectsEnabledChanged -= Contraste; }
            catch (System.Runtime.InteropServices.COMException) { }
        };
    }
}
