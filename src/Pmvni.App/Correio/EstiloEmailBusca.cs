using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

/// <summary>A ordem dos controles é a mesma para Tab e leitor de tela, mesmo ao redimensionar o diálogo.</summary>
internal static class EstiloEmailBusca
{
    internal static Grid Montar(ComboBox alcance, TextBox termo, CheckBox lida, CheckBox estrela,
        CheckBox anexo, IReadOnlyList<TextBox> campos)
    {
        var opcoes = new EstiloEmailFaixa { Espaco = 12, Children = { lida, estrela, anexo } };
        // O ScrollViewer do diálogo recorta o contorno de foco fora da área de conteúdo.
        var grade = new Grid { MaxWidth = 520, RowSpacing = 6, Margin = new(4, 0, 4, 4),
            Children = { alcance, termo, opcoes } };
        foreach (var campo in campos) grade.Children.Add(campo);
        void Dica() => ToolTipService.SetToolTip(termo, termo.Text.Length == 0 ? termo.PlaceholderText : termo.Text);
        Dica();
        termo.TextChanged += (_, _) => Dica();

        void Dispor(int colunas)
        {
            if (grade.ColumnDefinitions.Count == colunas) return;
            grade.ColumnSpacing = colunas > 1 ? 12 : 0;
            grade.ColumnDefinitions.Clear();
            for (int c = 0; c < colunas; c++) grade.ColumnDefinitions.Add(new());
            grade.RowDefinitions.Clear();
            int coluna = 0;
            foreach (FrameworkElement item in grade.Children)
            {
                bool inteira = item == opcoes || item is TextBox { Tag: "arquivo" };
                if (coluna == 0 || inteira)
                {
                    coluna = 0;
                    grade.RowDefinitions.Add(new() { Height = GridLength.Auto });
                }
                Grid.SetColumn(item, coluna);
                Grid.SetColumnSpan(item, inteira ? colunas : 1);
                Grid.SetRow(item, grade.RowDefinitions.Count - 1);
                coluna = inteira ? 0 : (coluna + 1) % colunas;
            }
        }

        Dispor(2);
        grade.SizeChanged += (_, args) => Dispor(args.NewSize.Width >= 404 ? 2 : 1);
        return grade;
    }
}
