using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Pmvni.App.Correio.Composicao;

public sealed partial class PainelDeEscrita
{
    // São cores do conteúdo MIME escolhido pelo autor. A faixa e seus textos seguem o tema do Editor.
    static readonly (string Nome, uint Rgb)[] amostras =
    [
        ("Preto", 0x111111), ("Cinza", 0x62666A), ("Vermelho", 0xBB252B), ("Laranja", 0xC44B02),
        ("Marrom", 0x86500C), ("Verde", 0x086A40), ("Azul", 0x1263AE), ("Roxo", 0x6F3CA3),
        ("Branco", 0xFFFFFF), ("Prata", 0xDADEE1), ("Rosa", 0xFFBDD1), ("Pêssego", 0xFFCE9F),
        ("Amarelo", 0xFFE570), ("Menta", 0xA0E5BD), ("Azul-claro", 0xBFDFFF), ("Lilás", 0xE5C2FA)
    ];

    static Color Cor(uint rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    static Button AmostraDeCor(Color cor)
    {
        double lado = MotorInterface.Altura;
        const double diametro = 20;
        double recuo = (lado - diametro) / 2;
        var amostra = new Border { Background = new SolidColorBrush(cor), Width = diametro, Height = diametro,
            CornerRadius = new CornerRadius(GeometriaDoMotor.RaioInterno(Math.Min(MotorInterface.Raio.TopLeft, lado / 2), recuo, 0)) };
        return new Button { Style = (Style)Application.Current.Resources["PmvniVarAmostraCorEscrita"], Content = amostra };
    }

    Ferramenta EscolherCor(bool fundo)
    {
        string titulo = fundo ? "Realce do texto" : "Cor da fonte";
        string limpar = fundo ? "Sem realce" : "Cor automática";
        var amostra = new Border { Height = 3, Width = 17, CornerRadius = MotorInterface.RaioAmostra };
        var sinal = Icone(fundo ? Glifos.MarcaTexto : Glifos.CorDaFonte);
        var grade = new StackPanel { Spacing = 1, Children = { sinal, amostra } };
        var botao = new Button { Content = grade, Width = 30, Height = MotorInterface.Altura, Padding = MotorInterface.SemRecuo,
            Style = (Style)Resources["AcaoDeFormato"], AllowFocusOnInteraction = false };
        var menu = new Flyout();
        botao.Flyout = menu;
        Color? atual = null;
        Color Atual()
        {
            var f = Corpo.Document.Selection.CharacterFormat;
            return fundo ? f.BackgroundColor : editor.CorOriginal(f.ForegroundColor);
        }
        void Atualizar()
        {
            var cor = Atual();
            if (cor == atual) return;
            atual = cor;
            amostra.Background = cor.A == 0 ? sinal.Foreground : new SolidColorBrush(cor);
        }
        Task Mudar(Color? escolha) => Formatar(() =>
        {
            var f = Corpo.Document.Selection.CharacterFormat;
            var normal = Corpo.Document.GetDefaultCharacterFormat();
            if (fundo) f.BackgroundColor = escolha ?? normal.BackgroundColor;
            else f.ForegroundColor = escolha is { } cor ? editor.CorNaTela(cor) : editor.TintaAutomatica;
        });
        async Task Personalizar()
        {
            var cor = Atual();
            var paleta = new ColorPicker { IsAlphaEnabled = false, Color = cor.A == 0 ? Cor(fundo ? 0xFFE570u : 0x086A40u) : cor,
                IsMoreButtonVisible = true, IsColorSliderVisible = true, IsColorChannelTextInputVisible = true };
            if (await PerguntarAsync(titulo, new StackPanel { Children = { paleta } }, "Aplicar") == ContentDialogResult.Primary)
                await Mudar(paleta.Color);
        }
        menu.Opening += (_, _) =>
        {
            if (menu.Content != null) return;
            var painel = new StackPanel { Spacing = 6, Children = { Texto(titulo) } };
            for (int i = 0; i < amostras.Length; i += 8)
            {
                var linha = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
                foreach (var (nome, rgb) in amostras.Skip(i).Take(8))
                {
                    var cor = Cor(rgb);
                    var opcao = AmostraDeCor(cor);
                    AutomationProperties.SetName(opcao, nome);
                    ToolTipService.SetToolTip(opcao, nome);
                    opcao.Click += async (_, _) => { menu.Hide(); await ExecutarAsync(() => Mudar(cor)); };
                    linha.Children.Add(opcao);
                }
                painel.Children.Add(linha);
            }
            var normal = new Button { Content = limpar, HorizontalAlignment = HorizontalAlignment.Stretch };
            normal.Click += async (_, _) => { menu.Hide(); await ExecutarAsync(() => Mudar(null)); };
            painel.Children.Add(normal);
            var outras = new Button { Content = "Outras cores…", HorizontalAlignment = HorizontalAlignment.Stretch };
            outras.Click += async (_, _) => { menu.Hide(); await ExecutarAsync(Personalizar); };
            painel.Children.Add(outras);
            menu.Content = painel;
        };
        MenuFlyoutItemBase Menu()
        {
            var grupo = new MenuFlyoutSubItem { Text = titulo, Icon = Icone(fundo ? Glifos.MarcaTexto : Glifos.CorDaFonte) };
            var normal = new MenuFlyoutItem { Text = limpar };
            normal.Click += async (_, _) => await ExecutarAsync(() => Mudar(null));
            grupo.Items.Add(normal);
            var outras = new MenuFlyoutItem { Text = "Escolher cor…" };
            outras.Click += async (_, _) => await ExecutarAsync(Personalizar);
            grupo.Items.Add(outras);
            return grupo;
        }
        return new(titulo, botao, fundo ? 7 : 6, 2, Menu, Atualizar);
    }
}
