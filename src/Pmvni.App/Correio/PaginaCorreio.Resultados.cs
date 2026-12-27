using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    static bool ConsultaLivre(AbaEmail a) => a is { Tipo: TipoAbaEmail.Pesquisa, EtiquetaExata: null } && a.Titulo == "Pesquisa · " + a.Termo;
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
        bool entrada = resultados && aba is { MeusProcessos: false, EtiquetaExata: null };
        BarraPesquisa.Visibility = Ver(entrada);
        var largura = paineis.LarguraLista;
        bool entradaGeral = !resultados && navegacao.Pasta == "INBOX";
        bool exibirGuias = entradaGeral && largura >= 475;
        NomePastaAtual.Visibility = Ver(!exibirGuias);
        Prioridades.Visibility = Ver(exibirGuias);
        MarcarLista.Visibility = Ver(largura >= 480);
        TextoBuscaAvancada.Visibility = Ver(largura >= 800);
        TextoSalvarBusca.Visibility = Ver(largura >= 960);
        Grid.SetRow(BarraPesquisa, largura < 440 ? 1 : 0);
        Grid.SetColumn(BarraPesquisa, largura < 440 ? 0 : 3);
        Grid.SetColumnSpan(BarraPesquisa, largura < 440 ? 9 : 1);
        IrParaData.Visibility = Ver(largura >= 640);
        OrdenarMensagens.Visibility = Ver(largura >= 480);
        RotuloIrPara.Visibility = RotuloFiltrar.Visibility = RotuloOrdem.Visibility = Ver(largura >= (entrada ? 1020 : 810));
        ColunasMensagens.Visibility = Ver(largura >= 850);
        TitulosMensagens.Margin = new Thickness((Opcoes.Compacta ? 19 : 56) +
            (Lista.SelectionMode == ListViewSelectionMode.Multiple ? 32 : 0), 0, 6, 0);
        PastaAtual.TextWrapping = TextWrapping.Wrap;
        PastaAtual.MaxLines = 2;
    }

    void SalvarConsulta(object sender, RoutedEventArgs e) => Fazer(() => VistaAsync(null, CampoPesquisa.Text));
    void EditarConsulta(object sender, RoutedEventArgs e) => Fazer(BuscaAvancadaAsync);

    void RedisporResultado(object sender, SizeChangedEventArgs e)
    {
        if (sender is Grid { DataContext: LinhaMensagemEmail linha } dados)
            DistribuirResultado(dados, linha);
    }

    // Reutiliza a mesma árvore e os mesmos comandos da lista virtualizada em ambas
    // as disposições. A reciclagem pode mudar o tipo da linha sem mudar a largura.
    static void DistribuirResultado(Grid dados, LinhaMensagemEmail item)
    {
        bool larga = dados.ActualWidth >= (item.Compacta ? 820 : 780);
        bool complemento = item.MostrarComplemento == Visibility.Visible;
        var estado = (larga, complemento);
        if (dados.Tag is ValueTuple<bool, bool> anterior && anterior == estado) return;
        dados.Tag = estado;
        // O modelo é estável, inclusive durante a reciclagem do ListView.
        // Nunca retirar colunas da árvore visual enquanto o WinUI mede as linhas.
        var colunas = dados.ColumnDefinitions;
        colunas[0].Width = new(larga ? 24 : 1, GridUnitType.Star);
        colunas[1].Width = larga ? new(48, GridUnitType.Star) : GridLength.Auto;
        colunas[2].Width = larga ? new(28, GridUnitType.Star) : new(0);
        colunas[3].Width = larga ? new(136) : new(0);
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
        Posicionar("PreviaNaLista", 2, complemento ? 1 : 0, 1, 1);
        Posicionar("ContaDaLinha", 3, 0, 1, 1);
        Posicionar("EtiquetasDaLinha", 4, 2, 0, 1);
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
        Grid.SetColumnSpan(previa, larga ? (complemento ? 2 : 3) : 2);
        previa.TextWrapping = larga ? TextWrapping.Wrap : TextWrapping.NoWrap;
        previa.MaxLines = larga ? 2 : 1;
    }
}
