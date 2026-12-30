using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Composition.SystemBackdrops;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // --captura com PMVNI_CAPTURA_APENAS=aparencia. Usa os próprios controles e um perfil descartável.
    async Task ConferirAparenciaAsync(string pasta)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR")))
            throw new InvalidOperationException("A captura requer perfil de teste.");
        var fase = new FaseDoAnel();
        var anel = new AnelDoMonitor(fase);
        var mini = new ProgressRing { Width = 20, Height = 20, IsActive = true };
        var cartao = new Border
        {
            Style = (Style)Application.Current.Resources["PmvniSuperficieCartao"],
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(18),
            Child = new StackPanel { Spacing = 8, Children = { anel, mini } }
        };
        Grid.SetRowSpan(cartao, Raiz.RowDefinitions.Count);
        Grid.SetColumnSpan(cartao, Raiz.ColumnDefinitions.Count);
        Canvas.SetZIndex(cartao, 100);
        Raiz.Children.Add(cartao);
        var secundaria = new Window();
        var raizSecundaria = new Grid();
        JanelaDoMotor.Configurar(secundaria, raizSecundaria, Raiz.ActualTheme);
        App.MostrarJanela(secundaria);
        try
        {
            foreach (var tema in new[] { ElementTheme.Light, ElementTheme.Dark })
            {
                Raiz.RequestedTheme = tema;
                anel.Mostrar(88, "88%", "Análise pausada", false, true, false, "", "");
                await Task.Delay(600);
                if (!NosDe(mini).OfType<ArcoDoMotor>().Any())
                    throw new InvalidOperationException("O ProgressRing não recebeu o modelo do motor.");
                if (raizSecundaria.ActualTheme != tema || secundaria.SystemBackdrop is not null)
                    throw new InvalidOperationException("A janela secundária não acompanhou o tema.");
                // O texto precisa acompanhar o tema mesmo antes do próximo evento de progresso.
                if (!new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
                    foreach (var texto in new[] { anel.Percentual, anel.Legenda })
                        if (texto.Foreground is not SolidColorBrush tinta || tinta.Color.A < 180 ||
                            (tinta.Color.R + tinta.Color.G + tinta.Color.B > 3 * 128) != (tema == ElementTheme.Dark))
                            throw new InvalidOperationException($"O texto do anel perdeu contraste no tema {tema}.");
                var inicio = fase.Onda;
                await Task.Delay(220);
                if (Movimento.Permitido && fase.Onda == inicio) throw new InvalidOperationException("A malha não se moveu.");
                await CapturaXaml.CapturarXamlAsync(cartao, Path.Combine(pasta, $"resumo-{tema}.png"));
                anel.FocoAnelUI(true);
                await Task.Delay(500);
                if (!anel.IsLoaded || fase.Exibido != 88)
                    throw new InvalidOperationException("A ampliação perdeu o estado de pausa.");
                await CapturaXaml.CapturarXamlAsync(anel, Path.Combine(pasta, $"pausa-{tema}.png"));
                anel.Mostrar(null, "—", "Preparando documentos", true, false, false, "", "");
                await Task.Delay(250);
                await CapturaXaml.CapturarXamlAsync(anel, Path.Combine(pasta, $"indeterminado-{tema}.png"));
                anel.Mostrar(93, "93%", "Em andamento", true, false, false, "", "");
                await Task.Delay(450);
                anel.FocoAnelUI(false);
                await Task.Delay(350);
                if (fase.Alvo != 93) throw new InvalidOperationException("A redução perdeu a medição.");
                var painel = CriarPainelAparencia();
                painel.ShowAt(BotaoAparencia);
                await Task.Delay(600);
                var conteudo = (FrameworkElement)painel.Content;
                await CapturaXaml.CapturarXamlAsync(conteudo, Path.Combine(pasta, $"painel-{tema}.png"));
                var reguas = NosDe(conteudo).OfType<Slider>().ToArray();
                if (reguas.Length != 2 || reguas[0].Value != 100 || reguas[1].Value != 10)
                    throw new InvalidOperationException("Padrões de vidro inesperados.");
                // Alterar o próprio painel aberto deve aplicar a paleta sem exigir que seja reaberto.
                var opcoes = NosDe(conteudo).OfType<ToggleSwitch>().ToArray();
                var vidro = opcoes[2];
                if (!new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
                {
                    var superficie = (SolidColorBrush)AparenciaDoMotor.Pincel(conteudo, "PmvniCartaoSobreVidro");
                    var acrilico = (AcrylicBrush)AparenciaDoMotor.Pincel(conteudo, "PmvniAcrilicoFlutuante");
                    byte maximo = superficie.Color.A;
                    if (Movimento.TransparenciaPermitida && (maximo > 100 || acrilico.TintOpacity > .17))
                        throw new InvalidOperationException("Vidro opaco demais no máximo.");
                    reguas[0].Value = 0;
                    await Task.Delay(150);
                    if (AparenciaDoMotor.VidroAtivo || superficie.Color.A != 255 || !acrilico.AlwaysUseFallback)
                        throw new InvalidOperationException("O nível zero não tornou o vidro opaco.");
                    reguas[0].Value = 100;
                    vidro.IsOn = false;
                    await Task.Delay(150);
                    if (AparenciaDoMotor.VidroAtivo || superficie.Color.A != 255 || !acrilico.AlwaysUseFallback)
                        throw new InvalidOperationException("Desligar a transparência não tornou o vidro opaco.");
                    vidro.IsOn = true;
                    await Task.Delay(150);
                    if (superficie.Color.A != maximo || acrilico.AlwaysUseFallback == Movimento.TransparenciaPermitida)
                        throw new InvalidOperationException("Falha ao religar o vidro no painel aberto.");
                }
                reguas[0].Value = 53;
                reguas[1].Value = 31;
                opcoes[1].IsOn = false;
                if(NosDe(conteudo).OfType<ComboBox>().Any())throw new InvalidOperationException("Seletor de fundo indevido.");
                await Task.Delay(300);
                if (AparenciaDoMotor.Vidro != 53 || DesfoqueDoFundo.RaioMenu != 31 || Movimento.Permitido)
                    throw new InvalidOperationException("O painel não atualizou o motor aberto.");
                if (secundaria.SystemBackdrop is not null ||
                    SystemBackdrop is not null)
                    throw new InvalidOperationException("O fundo deveria ser opaco nas duas janelas.");
                var depois = new Border { Style = cartao.Style };
                raizSecundaria.Children.Add(depois);
                await Task.Delay(100);
                if (cartao.Background is not SolidColorBrush antes || depois.Background is not SolidColorBrush novo ||
                    Math.Abs(antes.Color.A - 255 * AparenciaDoMotor.Tinta(AparenciaDoMotor.MinimaCartao(tema == ElementTheme.Dark))) > 1 ||
                    antes.Color.A != novo.Color.A)
                    throw new InvalidOperationException("A tinta divergiu entre cartão existente e cartão novo.");
                raizSecundaria.Children.Remove(depois);
                var parado = fase.Onda;
                await Task.Delay(220);
                if (fase.Onda != parado) throw new InvalidOperationException("A animação não parou.");
                var restaurar = NosDe(conteudo).OfType<Button>().First(b => Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(b) == "RestaurarAparencia");
                new ButtonAutomationPeer(restaurar).Invoke();
                await Task.Delay(400);
                if (AparenciaDoMotor.Vidro != 100 || AparenciaDoMotor.Raio != 10)
                    throw new InvalidOperationException("Falha ao restaurar o perfil.");
                painel.Hide();
                await Task.Delay(250);
            }
        }
        finally
        {
            Raiz.Children.Remove(cartao);
            secundaria.Close();
        }
        await File.WriteAllTextAsync(Path.Combine(pasta, "aparencia.ok"), "Claro, escuro, vidro a 0%, 53% e 100%, desligar e religar, perfil, pausa, retomada e ampliação.");
    }
}
