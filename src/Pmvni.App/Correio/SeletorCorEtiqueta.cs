using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;

namespace Pmvni.App;

internal sealed partial class SeletorCorEtiqueta : StackPanel
{
    readonly ColorPicker seletor = new()
    {
        IsAlphaEnabled = false, IsHexInputVisible = true, IsAlphaSliderVisible = false,
        IsMoreButtonVisible = false, IsColorChannelTextInputVisible = false, MaxWidth = 365
    };
    readonly Border previa = new();
    readonly TextBlock codigo = PaginaCorreio.Legenda("");
    readonly List<(string Cor, FontIcon Visto)> amostras = [];
    Etiqueta exemplo;

    internal string Cor => $"#{seletor.Color.R:X2}{seletor.Color.G:X2}{seletor.Color.B:X2}";

    internal SeletorCorEtiqueta(Etiqueta etiqueta)
    {
        exemplo = etiqueta;
        Spacing = 6;
        seletor.Color = CoresEmail.CorEtiqueta(etiqueta);
        AutomationProperties.SetName(seletor, "Cor personalizada da etiqueta");
        AutomationProperties.SetAutomationId(seletor, "EmailCorPersonalizada");
        var linha = new EstiloEmailFaixa { Espaco = 6 };
        linha.Children.Add(previa);
        linha.Children.Add(codigo);
        Children.Add(linha);
        var cores = new Grid { ColumnSpacing = 4, RowSpacing = 4 };
        const int colunas = 6;
        for (int i = 0; i < colunas; i++) cores.ColumnDefinitions.Add(new());
        foreach (var (nome, valor) in PaletaEtiquetasEmail.Paleta)
        {
            var cor = CoresEmail.CorEtiqueta(etiqueta with { Cor = valor });
            var visto = new FontIcon { Glyph = Glifos.Marca, FontSize = Tipografia.Glifo13,
                Foreground = new SolidColorBrush(CorVisto(cor)) };
            int indice = amostras.Count;
            amostras.Add((valor, visto));
            var amostra = new Border { Width = 22, Height = 22, Background = new SolidColorBrush(cor),
                CornerRadius = MotorInterface.RaioBloco, Child = visto };
            var botao = new Button { Content = amostra, Width = MotorInterface.Altura,
                HorizontalAlignment = HorizontalAlignment.Center, Padding = MotorInterface.RecuoCor };
            if (indice % colunas == 0) cores.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Grid.SetRow(botao, indice / colunas);
            Grid.SetColumn(botao, indice % colunas);
            AutomationProperties.SetName(botao, nome);
            AutomationProperties.SetAutomationId(botao, $"EmailAmostraCor{amostras.Count}");
            ToolTipService.SetToolTip(botao, $"{nome} · {valor}");
            botao.Click += (_, _) => seletor.Color = cor;
            cores.Children.Add(botao);
        }
        Children.Add(cores);
        Children.Add(new Expander { Header = "Outras cores e código hexadecimal", Content = seletor,
            HorizontalAlignment = HorizontalAlignment.Stretch });
        seletor.ColorChanged += (_, _) => Atualizar();
        Atualizar();
    }

    static Windows.UI.Color CorVisto(Windows.UI.Color fundo)
    {
        static double Linear(double x) => x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
        double luminancia = .2126 * Linear(fundo.R / 255d) + .7152 * Linear(fundo.G / 255d) + .0722 * Linear(fundo.B / 255d);
        return luminancia > .179 ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White;
    }

    internal void Exibir(string nome, TipoEtiqueta tipo)
    {
        exemplo = exemplo with { Nome = string.IsNullOrWhiteSpace(nome) ? "Nova etiqueta" : nome.Trim(), Tipo = tipo };
        Atualizar();
    }

    void Atualizar()
    {
        string cor = Cor;
        previa.Child = CoresEmail.Amostra(exemplo with { Cor = cor });
        var nome = PaletaEtiquetasEmail.Paleta.FirstOrDefault(p => p.Cor == cor).Nome;
        codigo.Text = nome == null ? cor : $"{nome} · {cor}";
        foreach (var (valor, visto) in amostras)
            visto.Visibility = valor == cor ? Visibility.Visible : Visibility.Collapsed;
    }
}
