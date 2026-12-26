using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    static bool ConsultaLivre(AbaEmail a) => a.Tipo == TipoAbaEmail.Pesquisa && a.Titulo == "Pesquisa · " + a.Termo;
    static string RotuloDaAba(AbaEmail a)
    {
        if (!ConsultaLivre(a)) return a.Titulo;
        var f = Pesquisa.Separar(a.Termo!, paraFormulario: true);
        var partes = new List<string>(f.Termos);
        foreach (var (chave, valor) in f.Campos)
        {
            partes.Add(chave switch
            {
                "processo" => valor == "*" ? "Processos" : "Processo " + valor,
                "etiqueta" => valor,
                "de" => "De " + valor,
                "para" => "Para " + valor,
                "ate" => "Até " + valor,
                "desde" => "Desde " + valor,
                "conteudo" => "Conteúdo · " + valor,
                "responsavel" => "Responsável · " + valor,
                _ => char.ToUpperInvariant(chave[0]) + chave[1..] + " · " + valor
            });
        }
        if (f.Anexos) partes.Add("Com anexos");
        if (f.NaoLidas) partes.Add("Não lidas");
        if (f.Estrela) partes.Add("Com estrela");
        return partes.Count == 0 ? "Pesquisa" : string.Join(" · ", partes);
    }
    static string NomeDaLista(AbaEmail a) => ConsultaLivre(a) ? "Resultados" : a.Titulo;

    void DisporPesquisa(DisposicaoCorreio paineis)
    {
        bool resultados = aba is { Tipo: TipoAbaEmail.Pesquisa } && alvo == null;
        SeloPesquisa.Visibility = Ver(resultados);
        Situacao.TextWrapping = resultados ? TextWrapping.Wrap : TextWrapping.NoWrap;
        bool entrada = resultados && aba is { MeusProcessos: false };
        BarraPesquisa.Visibility = Ver(entrada);
        // O campo usa a mesma linha que os comandos se ainda houver espaço para
        // editar o termo. O alcance e a paginação pertencem à consulta em curso.
        var largura = paineis.LarguraLista;
        bool juntos = entrada && largura >= 810;
        var colunas = CabecalhoLista.ColumnDefinitions;
        colunas[1].Width = juntos ? GridLength.Auto : new(1, GridUnitType.Star);
        colunas[2].Width = juntos ? new(1, GridUnitType.Star) : GridLength.Auto;
        PastaAtual.MaxWidth = juntos ? Math.Min(290, largura * .22) : double.PositiveInfinity;
        PastaAtual.TextWrapping = resultados ? TextWrapping.Wrap : TextWrapping.NoWrap;
        PastaAtual.MaxLines = resultados ? 2 : 1;
        if (!entrada) return;
        Grid.SetRow(BarraPesquisa, juntos ? 0 : 1);
        Grid.SetColumn(BarraPesquisa, juntos ? 2 : 0);
        Grid.SetColumnSpan(BarraPesquisa, juntos ? 1 : 6);
        TextoBuscaAvancada.Visibility = Ver(largura >= 1030 || !juntos && largura >= 510);
        TextoSalvarBusca.Visibility = Ver(largura >= 1170 || !juntos && largura >= 710);
    }

    void EnviarConsulta(object sender, RoutedEventArgs e) => Fazer(() => PesquisarAsync(ConsultaAtual.Text));
    void SalvarConsulta(object sender, RoutedEventArgs e) => Fazer(() => VistaAsync(null, ConsultaAtual.Text));
    void EditarConsulta(object sender, RoutedEventArgs e) => Fazer(BuscaAvancadaAsync);

    void TeclarConsulta(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            EnviarConsulta(sender, e);
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            ConsultaAtual.Text = TermoDaPesquisa ?? "";
            Lista.Focus(FocusState.Keyboard);
        }
    }

    void RedisporResultado(object sender, SizeChangedEventArgs e)
    {
        if (sender is Grid { DataContext: LinhaMensagemEmail linha } dados)
            DistribuirResultado(dados, linha.ResultadoPesquisa);
    }

    // Reutiliza a mesma árvore e os mesmos comandos da lista virtualizada em ambas
    // as disposições. A reciclagem pode mudar o tipo da linha sem mudar a largura.
    static void DistribuirResultado(Grid dados, bool resultado)
    {
        bool larga = resultado && dados.ActualWidth >= 780;
        var colunas = dados.ColumnDefinitions;
        if ((colunas.Count == 4) == larga) return;
        colunas[0].Width = new(larga ? 24 : 1, GridUnitType.Star);
        colunas[1].Width = larga ? new(48, GridUnitType.Star) : GridLength.Auto;
        // Só o resultado largo precisa reservar colunas para etiquetas e ações.
        // As linhas da caixa de entrada mantêm apenas as duas colunas originais.
        if (larga)
        {
            colunas.Add(new() { Width = new(28, GridUnitType.Star) });
            colunas.Add(new() { Width = new(116) });
        }
        else
        {
            colunas.RemoveAt(3);
            colunas.RemoveAt(2);
        }
        dados.ColumnSpacing = larga ? 14 : 0;
        void Posicionar(string nome, int original, int coluna, int linha, int altura)
        {
            var elemento = (FrameworkElement)dados.FindName(nome);
            Grid.SetRow(elemento, larga ? linha : original);
            Grid.SetColumn(elemento, larga ? coluna : 0);
            Grid.SetColumnSpan(elemento, larga ? 1 : 2);
            Grid.SetRowSpan(elemento, larga ? altura : 1);
        }
        Posicionar("TituloDaLinha", 1, 1, 0, 1);
        Posicionar("PreviaNaLista", 2, 1, 1, 1);
        Posicionar("ContaDaLinha", 3, 0, 1, 1);
        Posicionar("EtiquetasDaLinha", 4, 2, 0, 2);
        var acoes = (StackPanel)dados.FindName("AcoesDaLinha");
        acoes.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetRowSpan(acoes, larga ? 2 : 1);
        Grid.SetColumn(acoes, larga ? 3 : 1);
        var autor = (TextBlock)dados.FindName("AutorNaLista");
        autor.Margin = larga ? new(0) : new(0, 0, 6, 0);
        var etiquetas = (Grid)dados.FindName("EtiquetasDaLinha");
        etiquetas.VerticalAlignment = larga ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        var assunto = (TextBlock)dados.FindName("AssuntoNaLista");
        assunto.TextWrapping = larga ? TextWrapping.Wrap : TextWrapping.NoWrap;
        assunto.MaxLines = larga ? 2 : 1;
        var previa = (TextBlock)dados.FindName("PreviaNaLista");
        previa.TextWrapping = larga ? TextWrapping.Wrap : TextWrapping.NoWrap;
        previa.MaxLines = larga ? 2 : 1;
    }
}
