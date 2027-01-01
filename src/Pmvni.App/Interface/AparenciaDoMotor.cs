using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace Pmvni.App;

// Um perfil por processo. As janelas auxiliares nunca leem ou gravam o arquivo de ajustes.
internal static class AparenciaDoMotor
{
    internal static bool Animacoes { get; private set; } = true;
    internal static bool Transparencia { get; private set; } = true;
    internal static int Vidro { get; private set; } = Ajustes.VidroPadrao;
    internal static int Raio { get; private set; } = Ajustes.DesfoquePadrao;
    internal static event Action? Mudou;
    internal static event Action? MovimentoMudou;
    static bool? ultimaPermissao;
    static readonly UISettings sistema = new();
    static FrameworkElement? origem;
    static bool agendado;
    static readonly AccessibilitySettings acessibilidade = new();

    // A janela pode estar em tema diferente do processo. Nos elementos criados
    // em C# usar a paleta da própria janela, assim como faz ThemeResource.
    internal static Brush Pincel(FrameworkElement elemento, string chave)
    {
        // No popup o pedido explícito pode chegar antes de ActualTheme.
        var tema = elemento.RequestedTheme == ElementTheme.Default ? elemento.ActualTheme : elemento.RequestedTheme;
        var nome = acessibilidade.HighContrast ? "HighContrast" : tema == ElementTheme.Dark ? "Dark" : "Light";
        foreach (var d in Application.Current.Resources.MergedDictionaries)
            if (d.ThemeDictionaries.TryGetValue(nome, out var td) && td is ResourceDictionary paleta &&
                paleta.TryGetValue(chave, out var valor) && valor is Brush tinta) return tinta;
        return (Brush)Application.Current.Resources[chave];
    }

    // A cada troca do controle de transparência, partir da paleta original.
    static readonly Dictionary<(string Tema, string Recurso), byte[]> intensidades = [];

    // Zero e o interruptor desligado usam a mesma reserva sólida. A permissão
    // do Windows é independente da posição do controle.
    internal static bool VidroAtivo => Vidro > 0 && Movimento.TransparenciaPermitida;

    // A escala atua somente na tinta. Mesmo no máximo o vidro conserva a difusão.
    internal static double Tinta(double minima) =>
        VidroAtivo ? 1 - (1 - minima) * Vidro / 100d : 1;

    // Interpola uma superfície translúcida (Vidro=100%) até sua reserva sólida (Vidro=0%)
    // sem nunca clarear superfícies escuras com tinta branca semitransparente.
    internal static Windows.UI.Color CalibrarSuperficie(uint vidroHex, uint solidoHex)
    {
        static Windows.UI.Color De(uint v) => Windows.UI.Color.FromArgb(
            (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        var s = De(solidoHex);
        if (!VidroAtivo) return s;
        var g = De(vidroHex);
        if (Vidro >= 100) return g;
        double t = Vidro / 100d;
        static byte Misturar(byte de, byte para, double k) => (byte)Math.Clamp(Math.Round(de + (para - de) * k), 0, 255);
        return Windows.UI.Color.FromArgb(
            Misturar(s.A, g.A, t), Misturar(s.R, g.R, t), Misturar(s.G, g.G, t), Misturar(s.B, g.B, t));
    }

    internal static double MinimaCartao(bool escuro) => escuro ? .60 : .64;

    internal static void Definir(Ajustes a)
    {
        Animacoes = a.Animacoes;
        Transparencia = a.Transparencia;
        Vidro = Math.Clamp(a.Vidro, 0, 100);
        Raio = Math.Clamp(a.Desfoque, 0, Ajustes.DesfoqueMaximo);
        if (origem == null) Aplicar();
        else Solicitar();
    }

    static void Solicitar()
    {
        if (agendado || origem == null) return;
        agendado = origem.DispatcherQueue.TryEnqueue(Aplicar);
    }

    static void Aplicar()
    {
        agendado = false;
        foreach (var d in Application.Current.Resources.MergedDictionaries)
        {
            foreach (var nome in new[] { "Light", "Dark" })
            {
                if (!d.ThemeDictionaries.TryGetValue(nome, out var t) || t is not ResourceDictionary tema ||
                    !tema.ContainsKey("VidroCorreio")) continue;
                bool escuro = nome == "Dark";
                foreach (var chave in new[] { "VidroCorreio", "PmvniAcrilicoFlutuante" })
                    if (tema[chave] is AcrylicBrush tinta)
                    {
                        // Mesma calibração da paleta nas duas superfícies. A luz
                        // já filtra o fundo antes da aplicação da tinta.
                        tinta.AlwaysUseFallback = !VidroAtivo;
                        tinta.TintOpacity = Tinta(escuro ? .14 : .16);
                        tinta.TintLuminosityOpacity = Tinta(escuro ? .32 : .36);
                    }
                // Os cartões dividem a superfície de fundo. Não amostrar e filtrar
                // repetidamente o mesmo pixel em cada linha da lista.
                void Superficie(string chave, double minima)
                {
                    if (tema.TryGetValue(chave, out var recurso) && recurso is SolidColorBrush b)
                    {
                        var cor = b.Color;
                        cor.A = (byte)Math.Round(255 * Tinta(minima));
                        if (b.Color != cor) b.Color = cor;
                    }
                }
                Superficie("CardBackgroundFillColorDefaultBrush", MinimaCartao(escuro));
                Superficie("PmvniCartaoSobreVidro", escuro ? .38 : .35);
                Superficie("PmvniSuperficieSuave", escuro ? .44 : .48);
                Superficie("PmvniFundoPesquisa", escuro ? .75 : .74);
                Superficie("PmvniBaseDaFaixa", escuro ? .40 : .43);
                Superficie("PmvniPlanoDeTrabalho", escuro ? .40 : .55);
                foreach (var recurso in new[] { "PmvniVidroPainel", "PmvniVidroCartao" })
                {
                    if (!tema.TryGetValue(recurso, out var valor)) continue;
                    if (valor is LinearGradientBrush faixa)
                    {
                        var pontos = faixa.GradientStops;
                        if (!intensidades.TryGetValue((nome, recurso), out var baseAlfa))
                            intensidades[(nome, recurso)] = baseAlfa = pontos.Select(p => p.Color.A).ToArray();
                        for (int i = 0; i < pontos.Count; i++)
                        {
                            var cor = pontos[i].Color;
                            cor.A = (byte)Math.Round(255 * Tinta(baseAlfa[i] / 255d));
                            if (cor != pontos[i].Color) pontos[i].Color = cor;
                        }
                    }
                    else if (valor is SolidColorBrush solido)
                    {
                        double minima = recurso == "PmvniVidroPainel" ? (escuro ? .58 : .62) : (escuro ? .68 : .72);
                        var cor = solido.Color;
                        cor.A = (byte)Math.Round(255 * Tinta(minima));
                        if (cor != solido.Color) solido.Color = cor;
                    }
                }
            }
        }
        Mudou?.Invoke();
        if (ultimaPermissao == Movimento.Permitido) return;
        ultimaPermissao = Movimento.Permitido;
        MovimentoMudou?.Invoke();
    }

    internal static void Acompanhar(Window janela, FrameworkElement raiz, bool principal = false)
    {
        var fila = raiz.DispatcherQueue;
        void Preferencia(UISettings _, object args) => fila.TryEnqueue(Solicitar);
        void Contraste(AccessibilitySettings _, object args) => fila.TryEnqueue(Solicitar);
        void Tema(FrameworkElement _, object args)
        {
            if (!principal && origem != null) raiz.RequestedTheme = origem.ActualTheme;
        }
        if (principal)
        {
            origem = raiz;
            sistema.ColorValuesChanged += Preferencia;
            // Sem CoreWindow o Windows pode recusar HighContrastChanged.
            // ColorValuesChanged e ActualThemeChanged continuam atendendo a janela.
            try
            {
                acessibilidade.HighContrastChanged += Contraste;
                janela.Closed += (_, _) =>
                {
                    try { acessibilidade.HighContrastChanged -= Contraste; }
                    catch (System.Runtime.InteropServices.COMException) { }
                };
            }
            catch (System.Runtime.InteropServices.COMException e) { System.Diagnostics.Debug.WriteLine(e.Message); }
            sistema.AdvancedEffectsEnabledChanged += Preferencia;
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) sistema.AnimationsEnabledChanged += Preferencia;
        }
        else if (origem != null) origem.ActualThemeChanged += Tema;
        janela.Closed += (_, _) =>
        {
            if (!principal && origem != null) origem.ActualThemeChanged -= Tema;
            if (principal)
            {
                sistema.ColorValuesChanged -= Preferencia;
                sistema.AdvancedEffectsEnabledChanged -= Preferencia;
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) sistema.AnimationsEnabledChanged -= Preferencia;
                origem = null;
            }
        };
    }
}
