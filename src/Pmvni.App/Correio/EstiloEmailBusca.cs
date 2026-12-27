using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

/// <summary>A ordem dos controles é a mesma para Tab e leitor de tela, mesmo ao redimensionar o diálogo.</summary>
internal static class EstiloEmailBusca
{
    internal static Grid Montar(ComboBox alcance, TextBox termo, CheckBox lida, CheckBox estrela,
        CheckBox anexo, IReadOnlyList<TextBox> campos)
    {
        var grade = new Grid { MaxWidth = 736, RowSpacing = 9, Margin = new(4, 2, 4, 5) };
        var opcoes = new Grid { ColumnSpacing = 14, RowSpacing = 2, Padding = new(0, 3, 0, 3),
            Children = { lida, estrela, anexo } };
        grade.Children.Add(alcance);
        grade.Children.Add(termo);
        grade.Children.Add(opcoes);
        AutomationProperties.SetAutomationId(termo, "EmailPalavras");
        foreach (var campo in campos)
        {
            AutomationProperties.SetAutomationId(campo, "EmailFiltro." + campo.Tag);
            if (campo.Tag is "desde" or "ate")
            {
                campo.PlaceholderText = "dd/mm/aaaa";
                Dicas.Aplicar(campo, campo.Header as string ?? "Data", campo.Tag is "desde"
                    ? "Informe o primeiro dia da pesquisa, como 01/12/2026."
                    : "Informe o último dia da pesquisa, como 31/12/2026.");
            }
            grade.Children.Add(campo);
        }

        var limpar = new Button { Content = "Limpar filtros", Style = VisualDialogos.Estilo("PmvniBarraButtonStyle"),
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right };
        IconeDeAcao.SetGlifo(limpar, Glifos.Limpar);
        Dicas.Aplicar(limpar, "Limpar filtros", "Apaga as palavras e os filtros sem mudar onde pesquisar.");
        limpar.Click += (_, _) =>
        {
            termo.Text = "";
            foreach (var campo in campos) campo.Text = "";
            lida.IsChecked = estrela.IsChecked = anexo.IsChecked = false;
            termo.Focus(FocusState.Programmatic);
        };
        grade.Children.Add(limpar);

        static void Colunas(Grid painel, int total)
        {
            painel.ColumnDefinitions.Clear();
            painel.RowDefinitions.Clear();
            for (int i = 0; i < total; i++) painel.ColumnDefinitions.Add(new());
        }
        static void Posicionar(Grid painel, FrameworkElement item, int linha, int coluna, int largura = 1)
        {
            while (painel.RowDefinitions.Count <= linha)
                painel.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Grid.SetColumn(item, coluna);
            Grid.SetColumnSpan(item, largura);
            Grid.SetRow(item, linha);
        }

        void Dispor(double largura)
        {
            int colunas = largura >= 650 ? 3 : largura >= 408 ? 2 : 1;
            int caixas = colunas == 1 ? 1 : 3;
            if (grade.ColumnDefinitions.Count == colunas) return;
            grade.ColumnSpacing = colunas == 1 ? 0 : 14;
            Colunas(grade, colunas);
            Posicionar(grade, alcance, 0, 0);
            Posicionar(grade, termo, colunas == 1 ? 1 : 0, colunas == 1 ? 0 : 1, Math.Max(1, colunas - 1));
            Posicionar(grade, opcoes, grade.RowDefinitions.Count, 0, colunas);
            // Não medir os três controles numa faixa horizontal sem limite. O Grid
            // reserva a altura de cada linha, inclusive com as fontes ampliadas.
            Colunas(opcoes, caixas);
            for (int i = 0; i < opcoes.Children.Count; i++)
                Posicionar(opcoes, (FrameworkElement)opcoes.Children[i], i / caixas, i % caixas);
            int coluna = 0;
            foreach (var campo in campos)
            {
                int span = campo.Tag is "arquivo" && colunas == 2 ? 2 : 1;
                if (coluna + span > colunas) coluna = 0;
                Posicionar(grade, campo, grade.RowDefinitions.Count - (coluna == 0 ? 0 : 1), coluna, span);
                coluna = (coluna + span) % colunas;
            }
            Posicionar(grade, limpar, grade.RowDefinitions.Count - (coluna == 0 ? 0 : 1), coluna, colunas - coluna);
        }
        Dispor(grade.MaxWidth);
        grade.SizeChanged += (_, args) => Dispor(args.NewSize.Width);
        return grade;
    }
}
