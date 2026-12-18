using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Revisao;

namespace Pmvni.App;

internal sealed partial class JanelaFigura
{
    readonly ScrollViewer previaNota = new() { MaxHeight = 136, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 16, 0) };
    readonly TextBlock nomeNota = new() { Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"], TextWrapping = TextWrapping.Wrap };
    readonly TextBlock solucaoNota = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Left, IsTextSelectionEnabled = true };
    readonly StackPanel painelVinculos = new() { Spacing = 6 };
    readonly TextBox busca = new() { PlaceholderText = "Número, título ou providência" };
    readonly TextBlock avisoVinculo = new() { Style = (Style)Application.Current.Resources["PmvniAjusteAjuda"], TextWrapping = TextWrapping.Wrap };
    readonly Button usarProvidencia = new() { Content = "Incluir providência na legenda" };
    readonly ListView listaItens = new() { SelectionMode = ListViewSelectionMode.Multiple, MaxHeight = 240 };
    readonly HashSet<string> vinculados = new(StringComparer.Ordinal);
    record Opcao(string Id, string Titulo, string Providencia);
    List<Opcao> opcoes = [];
    List<Opcao> exibidas = [];

    Grid MontarPrevia()
    {
        var area = new Grid();
        area.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        area.RowDefinitions.Add(new RowDefinition());
        area.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        area.Children.Add(proximoVinculo);
        Grid.SetRow(rolagem, 1);
        area.Children.Add(rolagem);
        var nota = new StackPanel { Spacing = 3, Padding = new Thickness(16, 10, 16, 12) };
        nota.Children.Add(nomeNota);
        nota.Children.Add(solucaoNota);
        previaNota.Content = nota;
        Grid.SetRow(previaNota, 2);
        area.Children.Add(previaNota);
        return area;
    }

    StackPanel MontarVinculos()
    {
        AutomationNome(busca, "Buscar nos itens do relatório");
        AutomationNome(listaItens, "Itens vinculados à indicação");
        painelVinculos.Children.Add(busca);
        painelVinculos.Children.Add(avisoVinculo);
        painelVinculos.Children.Add(usarProvidencia);
        painelVinculos.Children.Add(listaItens);
        busca.TextChanged += (_, _) => { if (!preenchendo) FiltrarItens(); };
        listaItens.SelectionChanged += async (_, e) =>
        {
            if (preenchendo || selecionada is not { } id || sessao.SomenteLeitura) return;
            // A lista contém só o resultado da busca. Preservar os itens marcados fora do filtro.
            foreach (var linha in e.RemovedItems.OfType<FrameworkElement>()) vinculados.Remove((string)linha.Tag);
            foreach (var linha in e.AddedItems.OfType<FrameworkElement>()) vinculados.Add((string)linha.Tag);
            await AplicarAsync(new VincularItens(figuraId, id, vinculados.ToArray()));
        };
        usarProvidencia.Click += async (_, _) =>
        {
            if (selecionada is { } id) await AplicarAsync(new VincularItens(figuraId, id, vinculados.ToArray()));
        };
        return painelVinculos;
    }

    void BuscarItem()
    {
        busca.Focus(FocusState.Programmatic);
        busca.SelectAll();
        painelVinculos.StartBringIntoView();
    }

    void PreencherVinculos(Marcacao m, int? numero, bool trocou)
    {
        var p = sessao.Revisao.Projeto;
        var legenda = CamadaFiguras.Legenda(p, m);
        var visivel = TextosRevisados.CampoVisivel(p, figuraId, "marcacao/" + m.Id);
        nomeNota.Text = $"{numero} · {legenda.Elemento}  ({legenda.Itens})" + (visivel ? "" : " · Oculta no relatório");
        solucaoNota.Text = legenda.Texto;
        solucaoNota.Visibility = legenda.Texto.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (trocou) { busca.Text = ""; previaNota.ChangeView(null, 0, null, true); }
        listaItens.IsEnabled = !sessao.SomenteLeitura;
        vinculados.Clear();
        vinculados.UnionWith(CamadaFiguras.ItensCitados(m.Itens));
        // Mostrar os excluídos que ainda são citados. Desmarcar um deles corrige a referência quebrada.
        var excluidos = p.Itens.Where(i => !i.Incluido && vinculados.Contains(i.Id)).ToList();
        opcoes = excluidos.Select(it => new Opcao(it.Id, $"Item {it.NumeroOriginal:00} excluído", "Desmarque para retirar o vínculo.")).ToList();
        var n = 0;
        foreach (var it in p.Incluidos)
        {
            var titulo = CamadaFiguras.CampoVinculado(p, it, "titulo");
            var texto = CamadaFiguras.CampoVinculado(p, it, "providencia");
            opcoes.Add(new(it.Id, $"Item {++n:00}" + (titulo.Length > 0 ? " — " + titulo : ""),
                texto.Length > 0 ? texto : "Sem providência visível"));
        }
        var recebido = vinculados.Count != 0 && !CamadaFiguras.VinculoDoEditor(p, m);
        usarProvidencia.Visibility = recebido && !sessao.SomenteLeitura && excluidos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        avisoVinculo.Text = excluidos.Count > 0 ? "Há vínculo com item excluído. Restaure o item ou desmarque-o na lista."
            : recebido ? "Esta legenda mantém o texto recebido."
            : "A legenda acompanha a providência dos itens marcados.";
        FiltrarItens();
    }

    void FiltrarItens()
    {
        var anterior = preenchendo;
        preenchendo = true;
        try
        {
            var termo = busca.Text.Trim();
            var cultura = CultureInfo.GetCultureInfo("pt-BR").CompareInfo;
            bool Contem(string s) => cultura.IndexOf(s, termo, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
            var linhas = opcoes.Where(o => termo.Length == 0 || Contem(o.Titulo) || Contem(o.Providencia)).ToList();
            busca.Header = $"Vincular itens · {vinculados.Count} selecionado" + (vinculados.Count == 1 ? "" : "s");
            listaItens.Header = linhas.Count == 0 ? "Nenhum item encontrado" : null;
            // Mover uma seta ou validar uma legenda não deve zerar a rolagem nem reconstruir centenas de controles.
            if (!linhas.SequenceEqual(exibidas))
            {
                exibidas = linhas;
                listaItens.Items.Clear();
                foreach (var o in linhas)
                {
                    var linha = new StackPanel { Tag = o.Id, Spacing = 2, Padding = new Thickness(0, 4, 0, 4) };
                    linha.Children.Add(new TextBlock { Text = o.Titulo, TextAlignment = TextAlignment.Left, TextWrapping = TextWrapping.Wrap,
                        MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
                    linha.Children.Add(new TextBlock { Text = o.Providencia, TextWrapping = TextWrapping.Wrap,
                        MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis, Style = (Style)Application.Current.Resources["PmvniAjusteAjuda"] });
                    AutomationNome(linha, o.Titulo + ". " + o.Providencia);
                    ToolTipService.SetToolTip(linha, new TextBlock { Text = o.Titulo + "\n" + o.Providencia, TextWrapping = TextWrapping.Wrap, MaxWidth = 380 });
                    listaItens.Items.Add(linha);
                }
            }
            foreach (var linha in listaItens.Items.OfType<FrameworkElement>())
            {
                var marcar = vinculados.Contains((string)linha.Tag);
                if (listaItens.SelectedItems.Contains(linha) == marcar) continue;
                if (marcar) listaItens.SelectedItems.Add(linha);
                else listaItens.SelectedItems.Remove(linha);
            }
        }
        finally { preenchendo = anterior; }
    }
}
