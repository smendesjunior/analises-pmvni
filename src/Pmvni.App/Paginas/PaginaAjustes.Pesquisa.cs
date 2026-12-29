using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

/// <summary>Pesquisa geral (2026-11-17): a página entrega as linhas que mostra (categoria, grupo, título e ajuda, lidos da própria tela, então
/// uma linha nova entra sozinha) e traz uma delas à vista com o foco no controle dela.</summary>
public sealed partial class PaginaAjustes
{
    IReadOnlyList<OpcaoAjusteTela>? opcoesDaTela;

    /// <summary>As linhas e os grupos de cartões de cada categoria, na ordem da tela. Lidas uma vez (as páginas são criadas uma vez); listas
    /// geradas (leis anexadas, agentes) ficam de fora.</summary>
    internal IReadOnlyList<OpcaoAjusteTela> OpcoesDaTela() => opcoesDaTela ??= LerOpcoes();

    IReadOnlyList<OpcaoAjusteTela> LerOpcoes()
    {
        PrepararSites();
        var recursos = Application.Current.Resources;
        var estiloTitulo = recursos.TryGetValue(OpcoesCategoriaAjustes.EstiloTitulo, out var t) ? t as Style : null;
        var estiloGrupo = recursos.TryGetValue(OpcoesCategoriaAjustes.EstiloGrupo, out var g) ? g as Style : null;
        var estiloLinha = Resources.TryGetValue("Linha", out var l) ? l as Style : null;
        var lista = new List<OpcaoAjusteTela>();
        foreach (var c in CategoriasAjustes.Menu)
        {
            if (ObterCategoria(c.Tag) is not { } pagina) continue;
            var opcoes = new OpcoesCategoriaAjustes(c, lista);
            Visitar(pagina);

            void Visitar(DependencyObject? o)
            {
                switch (o)
                {
                    // O catálogo sobrevive às atualizações desses painéis. Os controles recriados perderiam o foco.
                    case Panel painel when painel == PainelModelosIa || painel == GruposDoPlugin || painel == GradeComparativo
                        || painel == LinhasModelos || painel == ListaComponentesKit:
                        return;
                    case TextBlock { IsTextSelectionEnabled: false } tb when estiloGrupo is not null && ReferenceEquals(tb.Style, estiloGrupo):
                        opcoes.Grupo(tb.Text, tb);
                        return;
                    case TextBlock tb when tb != TituloResumoKit && estiloTitulo is not null && ReferenceEquals(tb.Style, estiloTitulo):
                        opcoes.Linha(tb.Text, LinhaDe(tb, estiloLinha), AjudaAoLado(tb));
                        return;
                    case Control campo:
                        // Só os rótulos fixos. Não ler o valor digitado, o item selecionado nem o conteúdo recolhido.
                        var rotulo = campo switch
                        {
                            ComboBox caixa => caixa.Header,
                            TextBox texto => texto.Header,
                            CheckBox marca => marca.Content,
                            Expander expansor => expansor.Header,
                            // A pesquisa só leva ao botão. As ações temporárias não entram no catálogo permanente.
                            Button botao when botao != BotaoCancelarLegislacao && botao != BotaoReiniciarAtualizacao
                                && botao.Visibility == Visibility.Visible => Dicas.GetTitulo(botao) ?? botao.Content as string ?? AutomationProperties.GetName(botao),
                            _ => null,
                        };
                        if (rotulo is string { Length: > 0 } nome)
                            opcoes.Campo(nome, AutomationProperties.GetName(campo), campo);
                        return;
                    case Panel p:
                        foreach (var filho in p.Children) Visitar(filho);
                        return;
                    case Border b:
                        Visitar(b.Child);
                        return;
                }
            }
        }
        return lista;
    }

    /// <summary>A frase de ajuda que vem logo depois do título, no mesmo painel.</summary>
    static string AjudaAoLado(TextBlock titulo)
    {
        if (titulo.Parent is not Panel p) return "";
        var i = p.Children.IndexOf(titulo);
        // Os textos nomeados podem mudar depois da pesquisa (por exemplo, o caminho da pasta).
        return i >= 0 && i + 1 < p.Children.Count && p.Children[i + 1] is TextBlock ajuda && string.IsNullOrEmpty(ajuda.Name)
            ? ajuda.Text : "";
    }

    /// <summary>Procura a linha inteira, incluindo os controles ao lado do texto.</summary>
    static FrameworkElement LinhaDe(TextBlock titulo, Style? estiloLinha)
    {
        FrameworkElement atual = titulo;
        for (var i = 0; i < 4 && atual.Parent is FrameworkElement pai; i++)
        {
            if (pai is LinhaComAcoes) return pai;
            if (pai is GradeAdaptavel campos && campos.Children.OfType<TextBox>().Any()) return campos;
            if (pai is Grid grade && (estiloLinha is null || ReferenceEquals(grade.Style, estiloLinha))) return grade;
            // Nos cartões PDF e CAD, os seletores ficam abaixo do painel de ícone e título.
            if (pai is StackPanel { Parent: Border } cartao && cartao.Children.OfType<ComboBox>().Any()) return cartao;
            atual = pai;
        }
        return titulo.Parent as FrameworkElement ?? titulo;
    }

    /// <summary>Mostra a categoria da opção, rola até a linha e põe o foco no controle dela (caixa, chave, botão), como as Configurações do Windows.</summary>
    internal void MostrarOpcao(OpcaoAjusteTela opcao)
    {
        MostrarCategoria(opcao.Categoria);
        if (opcao.Alvo is not FrameworkElement alvo) return;
        if (alvo is Expander expansor) expansor.IsExpanded = true;
        // A categoria acabou de ficar visível: rola e foca depois da medida dela.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (CategoriaAtual != opcao.Categoria || Visibility != Visibility.Visible || alvo.XamlRoot is null) return;
            alvo.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.25, AnimationDesired = Movimento.Permitido });
            if (!opcao.EhGrupo && PrimeiroControle(alvo) is { } controle) controle.Focus(FocusState.Keyboard);
        });
    }

    /// <summary>O primeiro controle focável e habilitado dentro da linha (em largura: o controle da linha vem antes dos de dentro dele).</summary>
    static Control? PrimeiroControle(DependencyObject raiz)
    {
        var fila = new Queue<DependencyObject>();
        fila.Enqueue(raiz);
        while (fila.Count > 0)
        {
            var o = fila.Dequeue();
            if (o is UIElement { Visibility: Visibility.Collapsed } or Control { IsEnabled: false }) continue;
            if (o is Control { IsTabStop: true } c) return c;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) fila.Enqueue(VisualTreeHelper.GetChild(o, i));
        }
        return null;
    }
}
