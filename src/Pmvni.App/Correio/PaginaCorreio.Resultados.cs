using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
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
        var largura = paineis.LarguraLista;
        // As vistas prontas já estão salvas. No espaço compacto, busca
        // avançada e salvar pesquisa permanecem no menu Filtrar.
        bool entrada = resultados && aba is { MeusProcessos: false, EtiquetaExata: null } &&
            (!ListaDeEspera || ConsultaLivre(aba)) && largura >= 640;
        BarraPesquisa.Visibility = Ver(entrada);
        bool entradaGeral = !resultados && navegacao.Pasta == "INBOX";
        // A prioridade continua filtrando ao estreitar a lista. Mantenha a
        // opção Todas ao alcance, mesmo com as pastas abertas.
        bool guiasAbaixo = entradaGeral && largura < 475;
        NomePastaAtual.Visibility = Ver(!entradaGeral || guiasAbaixo);
        NomePastaAtual.Margin = new Thickness(largura >= 640 && !Opcoes.Compacta ? 16 : 6, 0, 4, 0);
        Prioridades.Visibility = Ver(entradaGeral);
        Grid.SetRow(Prioridades, guiasAbaixo ? 1 : 0);
        Grid.SetColumn(Prioridades, guiasAbaixo ? 0 : 2);
        Grid.SetColumnSpan(Prioridades, guiasAbaixo ? CabecalhoLista.ColumnDefinitions.Count : 1);
        CantoSelecao.Visibility = Ver(largura >= 350);
        TextoBuscaAvancada.Visibility = TextoSalvarBusca.Visibility = Ver(largura >= 1040);
        IrParaData.Visibility = Ver(largura >= 560);
        RotuloSelecionar.Visibility = Ver(largura >= (entrada ? 1200 : 920));
        RotuloIrPara.Visibility = RotuloFiltrar.Visibility = RotuloOrdem.Visibility = Ver(largura >= (entrada ? 940 : 785));
        SituacaoEspera.Visibility = Ver(resultados && ListaDeEspera && largura >= 950);
        TitulosMensagens.Margin = new Thickness(LinhaMensagemEmail.RecuoAutor(Opcoes.Compacta), 0, 6, 0);
        if (paineis.Lista) DisporColunas(largura - 28 >= 850);
        PastaAtual.TextWrapping = TextWrapping.Wrap;
        PastaAtual.MaxLines = 2;
    }

    void DisporColunas(bool exibir)
    {
        // Um único ponto de mudança para cabeçalho e linhas, inclusive nas
        // escalas fracionárias. Atualize só os contêineres já materializados.
        bool espera = ListaDeEspera, enviados = ListaDeEnviados;
        var contato = espera ? "Contato" : enviados ? "Para" : "De";
        if (ColunasMensagens.Visibility == Ver(exibir) && ColunaContato.Text == contato) return;
        ColunasMensagens.Visibility = Ver(exibir);
        ColunaContato.Text = contato;
        ColunaData.Text = espera ? "Data" : enviados ? "Enviado" : "Recebido";
        AutomationProperties.SetName(OrdenarContato, espera ? "Ordenar por contato" :
            enviados ? "Ordenar por destinatário" : "Ordenar por remetente");
        AutomationProperties.SetName(OrdenarData, espera ? "Ordenar por data da mensagem" :
            enviados ? "Ordenar por data de envio" : "Ordenar por data de recebimento");
        LargurasDaLista(TitulosMensagens, true);
        if (Lista.ItemsPanelRoot is not Panel painel) return;
        foreach (var item in painel.Children.OfType<ListViewItem>())
            if (item.Content is LinhaMensagemEmail linha && item.ContentTemplateRoot is Grid raizLinha &&
                raizLinha.FindName("DadosDaLinha") is Grid dados)
                DistribuirResultado(dados, linha);
    }

    void SalvarConsulta(object sender, RoutedEventArgs e) => Fazer(() => VistaAsync(null, CampoPesquisa.Text));
    void EditarConsulta(object sender, RoutedEventArgs e) => Fazer(BuscaAvancadaAsync);

    void RedisporResultado(object sender, SizeChangedEventArgs e)
    {
        if (sender is Grid { DataContext: LinhaMensagemEmail linha } dados)
            DistribuirResultado(dados, linha);
    }

    readonly record struct DisposicaoLinhaEmail(bool Larga, bool Estreita, (int Numero, int Ano)? Processo,
        bool NaoLida, int? Dias, bool Prazo);

    // A largura do processo não depende de haver um selo nesta linha. O assunto
    // absorve a sobra quando contato e etiquetas atingem suas larguras úteis.
    static void LargurasDaLista(Grid grade, bool larga)
    {
        var colunas = grade.ColumnDefinitions;
        colunas[0].Width = new(larga ? 21 : 1, GridUnitType.Star);
        colunas[0].MinWidth = larga ? 110 : 0;
        colunas[0].MaxWidth = larga ? 176 : double.PositiveInfinity;
        colunas[1].Width = larga ? new(108) : GridLength.Auto;
        colunas[2].Width = larga ? new(59, GridUnitType.Star) : GridLength.Auto;
        colunas[3].Width = larga ? new(20, GridUnitType.Star) : new(0);
        // Os nomes de responsáveis e o vínculo cabem em uma linha nas vistas
        // largas. Na lista menor o texto quebra sem deslocar a coluna de dias.
        colunas[3].MinWidth = larga ? 136 : 0;
        colunas[3].MaxWidth = 176;
        colunas[4].Width = new(larga ? 76 : 0);
        colunas[5].Width = new(larga ? 112 : 0);
        grade.ColumnSpacing = larga ? 6 : 0;
    }

    void TemaSeloDias(FrameworkElement sender, object? args)
    {
        if (sender is Border { Child: TextBlock texto } selo)
        {
            if (selo.Tag is int dias && janela is MainWindow principal &&
                principal.CoresDosDiasSemResposta(dias, selo.ActualTheme) is { } cores)
            {
                selo.Background = cores.Fundo;
                texto.Foreground = cores.Texto;
            }
            else
            {
                selo.ClearValue(Border.BackgroundProperty);
                texto.ClearValue(TextBlock.ForegroundProperty);
            }
        }
    }

    // Reutiliza a mesma árvore e os mesmos comandos da lista virtualizada em ambas
    // as disposições. A reciclagem pode mudar o tipo da linha sem mudar a largura.
    void DistribuirResultado(Grid dados, LinhaMensagemEmail item)
    {
        bool larga = ColunasMensagens.Visibility == Visibility.Visible;
        bool estreita = !larga && dados.ActualWidth is > 0 and < 410;
        var estado = new DisposicaoLinhaEmail(larga, estreita, item.ProcessoDaLista, item.TemNaoLidas,
            item.Espera?.Dias, item.MostrarPrazo == Visibility.Visible);
        var anterior = dados.Tag as DisposicaoLinhaEmail?;
        if (anterior == estado) return;
        dados.Tag = estado;
        if (anterior?.Processo != estado.Processo)
            PreencherProtocolo((Grid)dados.FindName("ProtocoloNaLista"), estado.Processo);
        if (anterior?.NaoLida != estado.NaoLida)
        {
            var estilo = (Style)Resources[estado.NaoLida ? "MensagemNaoLidaEmail" : "MensagemLidaEmail"];
            ((TextBlock)dados.FindName("AutorNaLista")).Style = estilo;
            ((TextBlock)dados.FindName("AssuntoNaLista")).Style = estilo;
        }
        if (anterior == null || anterior.Value.Dias != estado.Dias)
        {
            var selo = (Border)dados.FindName("SeloDias");
            selo.Tag = estado.Dias;
            TemaSeloDias(selo, null);
        }
        if (anterior is { } ultima && ultima.Larga == larga && ultima.Estreita == estreita && ultima.Prazo == estado.Prazo) return;
        // O modelo é estável, inclusive durante a reciclagem do ListView.
        // Nunca retirar colunas da árvore visual enquanto o WinUI mede as linhas.
        LargurasDaLista(dados, larga);
        void Posicionar(string nome, int original, int coluna, int linha, int altura)
        {
            var elemento = (FrameworkElement)dados.FindName(nome);
            Grid.SetRow(elemento, larga ? linha : original);
            Grid.SetColumn(elemento, larga ? coluna : 0);
            Grid.SetColumnSpan(elemento, larga ? 1 : 3);
            Grid.SetRowSpan(elemento, larga ? altura : 1);
        }
        Posicionar("ContaDaLinha", 1, 0, 1, 1);
        var protocolo = (Grid)dados.FindName("ProtocoloNaLista");
        Grid.SetRowSpan(protocolo, larga ? 2 : 1);
        protocolo.Margin = larga || estreita ? default : new(0, 0, 8, 0);
        Posicionar("AssuntoEPrevia", 2, 2, 0, 2);
        Posicionar("EtiquetasDaLinha", 3, 3, 0, 2);
        Posicionar("EsperaNaLista", 4, 4, 0, 2);
        Posicionar("PrazoNaLista", 5, 5, 1, 1);
        var espera = (StackPanel)dados.FindName("EsperaNaLista");
        espera.Orientation = larga || estreita ? Orientation.Vertical : Orientation.Horizontal;
        espera.Spacing = larga ? 2 : 6;
        espera.Margin = larga ? new(0) : new(0, 3, 0, 3);
        ((TextBlock)dados.FindName("RotuloSemResposta")).Visibility = Ver(!larga);
        var prazo = (TextBlock)dados.FindName("PrazoNaLista");
        prazo.HorizontalAlignment = larga ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        // Em colunas, o atalho só aparece na célula vazia de etiquetas.
        // Em linhas compactas continua antes da data e da estrela.
        var acoes = (Grid)dados.FindName("AcoesDaLinha");
        acoes.HorizontalAlignment = larga ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        Grid.SetRow(acoes, estreita ? 6 : 0);
        Grid.SetRowSpan(acoes, larga && !estado.Prazo ? 2 : 1);
        Grid.SetColumn(acoes, larga ? 3 : estreita ? 0 : 2);
        Grid.SetColumnSpan(acoes, larga || estreita ? 3 : 1);
        var autor = (TextBlock)dados.FindName("AutorNaLista");
        autor.Margin = larga ? default : new(0, 0, 6, 0);
        autor.TextWrapping = TextWrapping.Wrap;
        autor.MaxLines = 2;
        var etiquetas = (Grid)dados.FindName("EtiquetasDaLinha");
        etiquetas.VerticalAlignment = larga ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        var assunto = (TextBlock)dados.FindName("AssuntoNaLista");
        assunto.TextWrapping = TextWrapping.Wrap;
        assunto.MaxLines = 2;
        var previa = (TextBlock)dados.FindName("PreviaNaLista");
        previa.MaxLines = larga ? 1 : 2;
    }
}
