using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

public sealed partial class FaixaDeOpcoes
{
    bool buscaEmailVisivel;
    bool gruposExpandidos;
    bool estiloCorreio;
    MenuFlyout? menuDosGrupos;
    IReadOnlyList<AbaFaixa>? abasDosGrupos;
    readonly Dictionary<string, RadioMenuFlyoutItem> gruposEmail = new(StringComparer.Ordinal);

    internal void BuscaEmailVisivel(bool visivel)
    {
        if (visivel == buscaEmailVisivel) return;
        buscaEmailVisivel = visivel;
        if (definicao?.Modulo == Modulo.Correio) ApresentarGruposEmail();
    }

    void ApresentarGruposEmail()
    {
        bool email = definicao?.Modulo == Modulo.Correio;
        if (!email && !estiloCorreio) return;
        if (estiloCorreio != email)
        {
            estiloCorreio = email;
            CartaoFaixa.Margin = email ? new(0, 0, 0, 2) : new(0, 8, 0, 2);
            SombraFaixa.Visibility = email ? Visibility.Collapsed : Visibility.Visible;
            if (email)
            {
                PainelComandos.Background = null;
                PainelComandos.Padding = new(6, 3, 6, 3);
                PainelComandos.BorderThickness = new(0);
            }
            else
            {
                PainelComandos.ClearValue(Border.BackgroundProperty);
                PainelComandos.ClearValue(Border.PaddingProperty);
                PainelComandos.ClearValue(Border.BorderThicknessProperty);
            }
        }
        GruposEmail.Visibility = email ? Visibility.Visible : Visibility.Collapsed;
        LinhaTopo.Visibility = !email || gruposExpandidos || buscaEmailVisivel ? Visibility.Visible : Visibility.Collapsed;
        if (!email) { GruposEmail.Flyout = null; return; }
        var nome = AbaAtual ?? Faixas.NomePaginaInicial;
        GrupoEmailAtual.Text = nome == Faixas.NomePaginaInicial ? "Início" : nome;
        GrupoEmailAtual.Visibility = gruposExpandidos || ActualWidth is > 0 and < 680 ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(GruposEmail, "Grupos de comandos do e-mail · " + nome);
        if (!ReferenceEquals(abasDosGrupos, definicao!.Abas))
        {
            abasDosGrupos = definicao.Abas;
            gruposEmail.Clear();
            menuDosGrupos = new MenuFlyout();
            foreach (var aba in abasDosGrupos)
            {
                var item = new RadioMenuFlyoutItem { Text = aba.Nome, GroupName = "GrupoDoCorreio" };
                item.Click += (sender, _) => EscolherAba(((RadioMenuFlyoutItem)sender).Text);
                gruposEmail.Add(aba.Nome, item);
                menuDosGrupos.Items.Add(item);
            }
            menuDosGrupos.Items.Add(new MenuFlyoutSeparator());
            var expandir = new ToggleMenuFlyoutItem { Text = "Mostrar abas da faixa", IsChecked = gruposExpandidos };
            expandir.Click += (sender, _) =>
            {
                gruposExpandidos = ((ToggleMenuFlyoutItem)sender).IsChecked;
                ApresentarGruposEmail();
                if (gruposExpandidos) Movimento.Faixa(LinhaTopo);
            };
            menuDosGrupos.Items.Add(expandir);
        }
        // O popup pode estar fechado e sem grupo de rádio realizado. Também limpe
        // explicitamente a aba anterior ao mudar pelo teclado ou pela faixa expandida.
        foreach (var (chave, item) in gruposEmail)
            if (item.IsChecked != (chave == nome)) item.IsChecked = chave == nome;
        if (GruposEmail.Flyout != menuDosGrupos) GruposEmail.Flyout = menuDosGrupos;
    }
}
