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
        bool espera = ListaDeEspera;
        if (ColunasMensagens.Visibility == Ver(exibir) && OrdenarEspera.Visibility == Ver(espera)) return;
        ColunasMensagens.Visibility = Ver(exibir);
        OrdenarEspera.Visibility = Ver(espera);
        ColunaContato.Text = espera ? "Contato" : "De";
        ColunaData.Text = espera ? "Data" : "Recebido";
        AutomationProperties.SetName(OrdenarContato, espera ? "Ordenar por contato" : "Ordenar por remetente");
        AutomationProperties.SetName(OrdenarData, espera ? "Ordenar por data da mensagem" : "Ordenar por data de recebimento");
        LargurasDaLista(TitulosMensagens, true, espera);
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

    readonly record struct DisposicaoLinhaEmail(bool Larga, bool Complemento, (int Numero, int Ano)? Processo,
        bool Acompanhamento, bool Vencido, bool Prazo);

    // Cabeçalho e linhas compartilham as larguras e os recuos. Fora das
    // pendências a data usa também a coluna recolhida e seu espaçamento.
    static void LargurasDaLista(Grid grade, bool larga, bool acompanhamento)
    {
        var colunas = grade.ColumnDefinitions;
        colunas[0].Width = new(larga ? acompanhamento ? 28 : 24 : 1, GridUnitType.Star);
        colunas[1].Width = larga ? new(48, GridUnitType.Star) : GridLength.Auto;
        colunas[2].Width = larga ? new(acompanhamento ? 24 : 28, GridUnitType.Star) : new(0);
        colunas[3].Width = new(larga && acompanhamento ? 134 : 0);
        colunas[4].Width = new(larga ? acompanhamento ? 148 : 122 : 0);
        grade.ColumnSpacing = larga ? 14 : 0;
    }

    // Reutiliza a mesma árvore e os mesmos comandos da lista virtualizada em ambas
    // as disposições. A reciclagem pode mudar o tipo da linha sem mudar a largura.
    void DistribuirResultado(Grid dados, LinhaMensagemEmail item)
    {
        bool larga = ColunasMensagens.Visibility == Visibility.Visible;
        bool complemento = item.MostrarComplemento == Visibility.Visible;
        bool acompanhamento = ListaDeEspera;
        var estado = new DisposicaoLinhaEmail(larga, complemento, item.ProcessoDaLista, acompanhamento,
            item.PrazoVencido, item.MostrarPrazo == Visibility.Visible);
        var anterior = dados.Tag as DisposicaoLinhaEmail?;
        if (anterior == estado) return;
        dados.Tag = estado;
        if (anterior?.Processo != estado.Processo)
            PreencherProtocolo((Grid)dados.FindName("ProtocoloNaLista"), estado.Processo);
        // O modelo é estável, inclusive durante a reciclagem do ListView.
        // Nunca retirar colunas da árvore visual enquanto o WinUI mede as linhas.
        LargurasDaLista(dados, larga, acompanhamento);
        void Posicionar(string nome, int original, int coluna, int linha, int altura)
        {
            var elemento = (FrameworkElement)dados.FindName(nome);
            Grid.SetRow(elemento, larga ? linha : original);
            Grid.SetColumn(elemento, larga ? coluna : 0);
            Grid.SetColumnSpan(elemento, larga ? 1 : 2);
            Grid.SetRowSpan(elemento, larga ? altura : 1);
        }
        // Com espaço para colunas, a prévia cede a primeira ao selo e à conta.
        // Na lista estreita, cada item visível ocupa uma linha de altura automática.
        bool selo = estado.Processo.HasValue;
        int linhasLargas = complemento && selo ? 3 : 2;
        Posicionar("ProtocoloNaLista", 1, 0, 1, 1);
        Posicionar("TituloDaLinha", 2, 1, 0, 1);
        Posicionar("PreviaNaLista", 3, complemento || selo ? 1 : 0, 1, linhasLargas - 1);
        Posicionar("ContaDaLinha", 6, 0, selo ? 2 : 1, 1);
        Posicionar("EtiquetasDaLinha", 7, 2, 0, 1);
        Posicionar("EsperaNaLista", 4, 3, 0, linhasLargas);
        Posicionar("PrazoNaLista", 5, 4, 1, linhasLargas - 1);
        var espera = (StackPanel)dados.FindName("EsperaNaLista");
        espera.Orientation = larga ? Orientation.Vertical : Orientation.Horizontal;
        espera.Spacing = larga ? 2 : 6;
        espera.Margin = larga ? new(0) : new(0, 3, 0, 3);
        ((TextBlock)dados.FindName("RotuloSemResposta")).Visibility = Ver(!larga);
        ((Border)dados.FindName("SeloDias")).Style = (Style)Application.Current.Resources[
            estado.Vencido ? "PmvniSeloStatusAtencaoStyle" : "PmvniSeloPesquisa"];
        var prazo = (TextBlock)dados.FindName("PrazoNaLista");
        prazo.HorizontalAlignment = larga ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        prazo.Margin = larga ? new(0, 0, 27, 0) : new(0);
        var acoes = (StackPanel)dados.FindName("AcoesDaLinha");
        acoes.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetRowSpan(acoes, larga && !estado.Prazo ? linhasLargas : 1);
        Grid.SetColumn(acoes, larga ? acompanhamento ? 4 : 3 : 1);
        Grid.SetColumnSpan(acoes, larga && !acompanhamento ? 2 : 1);
        var autor = (TextBlock)dados.FindName("AutorNaLista");
        autor.Margin = larga ? new(0) : new(0, 0, 6, 0);
        var etiquetas = (Grid)dados.FindName("EtiquetasDaLinha");
        etiquetas.VerticalAlignment = larga ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        var assunto = (TextBlock)dados.FindName("AssuntoNaLista");
        assunto.TextWrapping = larga ? TextWrapping.Wrap : TextWrapping.NoWrap;
        assunto.MaxLines = larga ? 2 : 1;
        var previa = (TextBlock)dados.FindName("PreviaNaLista");
        Grid.SetColumnSpan(previa, larga && !complemento && !selo ? 3 : 2);
        previa.TextWrapping = larga ? TextWrapping.Wrap : TextWrapping.NoWrap;
        previa.MaxLines = larga ? 2 : 1;
    }
}
