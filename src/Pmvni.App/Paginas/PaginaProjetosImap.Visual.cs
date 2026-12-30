using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

internal sealed partial class PaginaProjetosImap
{
    static Style Estilo(string chave) => (Style)Application.Current.Resources[chave];

    static void Identificar(FrameworkElement alvo, string id, string nome)
    {
        AutomationProperties.SetAutomationId(alvo, "ProjetosImap" + id);
        AutomationProperties.SetName(alvo, nome);
    }

    static TextBlock Texto(string valor, string estilo, int linhas = 0) => new()
    {
        Text = valor, Style = Estilo(estilo), TextWrapping = TextWrapping.Wrap, MaxLines = linhas,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
    };

    static FontIcon Icone(string glifo) => new() { Glyph = glifo, Style = Estilo("PmvniIconeAcao") };

    static ListView Lista(string id, string nome)
    {
        var lista = new ListView
        {
            SelectionMode = ListViewSelectionMode.Single, Padding = MotorInterface.SemRecuo,
            ItemContainerStyle = Estilo("PmvniItemProcesso"),
            ItemTemplate = (DataTemplate)Application.Current.Resources["PmvniConteudoItemProcesso"]
        };
        Identificar(lista, id, nome);
        return lista;
    }

    // A lista virtualiza os dados da pasta. Só as linhas efetivamente exibidas ganham controles.
    void PrepararLinha(ListViewBase _, ContainerContentChangingEventArgs e)
    {
        // O ListView controla Content e o repõe durante a virtualização. Preencher só o suporte do modelo.
        if (e.ItemContainer.ContentTemplateRoot is not Border suporte) return;
        suporte.Child = null;
        if (e.InRecycleQueue) return;
        var linha = e.Item switch
        {
            Grupo grupo => LinhaProcesso(grupo),
            Via via => LinhaArquivo(via),
            _ => null
        };
        if (linha is null) return;
        var descricao = e.Item.ToString();
        suporte.Child = linha;
        AutomationProperties.SetName(e.ItemContainer, descricao);
        ToolTipService.SetToolTip(linha, descricao);
        e.Handled = true;
    }

    static Grid ColunasDoProcesso(bool cabecalho, FrameworkElement processo, FrameworkElement requerente)
    {
        var linha = new Grid
        {
            Style = Estilo(cabecalho ? "PmvniCabecalhoProcessos" : "PmvniLinhaProcesso"),
            Padding = new Thickness(14, cabecalho ? 0 : 8, 14, cabecalho ? 0 : 8),
            MinHeight = 46, ColumnSpacing = 8
        };
        linha.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 98 });
        linha.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        Grid.SetColumn(requerente, 1);
        linha.Children.Add(processo);
        linha.Children.Add(requerente);
        return linha;
    }

    static Grid LinhaProcesso(Grupo grupo) => ColunasDoProcesso(false,
        Texto(grupo.Processo, "PmvniTextoForte", 2), Texto(grupo.Requerente, "PmvniTextoCorpo", 2));

    Grid LinhaArquivo(Via via)
    {
        var linha = new Grid { Style = Estilo("PmvniLinhaProcesso"), ColumnSpacing = 10, Padding = new Thickness(12, 10, 12, 10) };
        linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        linha.ColumnDefinitions.Add(new ColumnDefinition());
        linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var glifo = Icone(via.Item.Despacho ? Glifos.Despacho : Glifos.Documento);
        glifo.VerticalAlignment = VerticalAlignment.Top;
        glifo.Margin = new Thickness(0, 4, 0, 0);
        linha.Children.Add(glifo);
        var tipo = new Border
        {
            Style = Estilo("PmvniSeloPesquisa"), HorizontalAlignment = HorizontalAlignment.Left,
            Child = Texto(via.Tipo, "PmvniTextoSeloPesquisa")
        };
        var dados = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new PainelQuebra { Espaco = 8, EspacoLinhas = 4, CentrarNaLinha = true,
                    Children = { tipo, Texto(via.Info, "PmvniSecondaryTextStyle") } },
                Texto(via.Item.Nome, "PmvniAjusteTitulo", 2)
            }
        };
        Grid.SetColumn(dados, 1);
        linha.Children.Add(dados);
        var mais = new Button { Style = Estilo("PmvniJanelaBotaoIcone"), Content = Icone(Glifos.MaisOpcoes) };
        Identificar(mais, (via.Item.Despacho ? "OpcoesDespacho" : "Opcoes") + via.Item.Uid, $"Ações de {via.Item.Nome}, {via.Tipo}");
        Dicas.Aplicar(mais, "Mais opções", "Abrir, salvar, enviar por e-mail, copiar ou mover este PDF para a lixeira.");
        mais.Click += (_, _) =>
        {
            if (!ocupado) MenuDaVia(via).ShowAt(mais);
        };
        Grid.SetColumn(mais, 2);
        linha.Children.Add(mais);
        if (via.Cabecalho is null) return linha;
        var bloco = new Grid();
        var etapa = Texto(via.Cabecalho, "PmvniTextoForte", 2);
        etapa.Margin = new Thickness(12, 10, 12, 0);
        AdicionarLinha(bloco, etapa);
        AdicionarLinha(bloco, linha);
        return bloco;
    }

    static Grid Painel(string estilo = "PmvniPainelLateral")
    {
        var painel = new Grid { Style = Estilo(estilo) };
        painel.Loaded += (_, _) => PaineisUI.Ligar(painel);
        return painel;
    }

    static void AdicionarLinha(Grid painel, FrameworkElement elemento, bool expandir = false)
    {
        Grid.SetRow(elemento, painel.RowDefinitions.Count);
        painel.RowDefinitions.Add(new RowDefinition { Height = expandir ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        painel.Children.Add(elemento);
    }

    static Border PainelArquivos(string nome, string glifo, TextBlock total, ListView lista, TextBlock vazio)
    {
        var cabecalho = new Grid { Padding = new Thickness(12, 10, 12, 8), ColumnSpacing = 6 };
        cabecalho.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cabecalho.ColumnDefinitions.Add(new ColumnDefinition());
        cabecalho.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cabecalho.Children.Add(Icone(glifo));
        var rotulo = Texto(nome, "PmvniTituloSecao");
        Grid.SetColumn(rotulo, 1);
        Grid.SetColumn(total, 2);
        cabecalho.Children.Add(rotulo);
        cabecalho.Children.Add(total);
        vazio.Margin = new Thickness(16);
        vazio.HorizontalAlignment = HorizontalAlignment.Center;
        vazio.TextAlignment = TextAlignment.Center;
        var conteudo = new Grid();
        AdicionarLinha(conteudo, cabecalho);
        AdicionarLinha(conteudo, new Grid { Children = { lista, vazio } }, true);
        var cartao = new Border { Style = Estilo("PmvniAjusteGrupo"), Padding = new Thickness(4), Child = conteudo };
        cartao.Loaded += (_, _) => PaineisUI.Ligar(cartao);
        return cartao;
    }

    void MontarArquivos(Grid arquivos, double espaco)
    {
        AdicionarLinha(arquivos, abas);
        var paineis = new Grid();
        paineis.ColumnDefinitions.Add(new ColumnDefinition());
        paineis.ColumnDefinitions.Add(new ColumnDefinition());
        var projetos = PainelArquivos(abaVias.Text, Glifos.Documento, totalVias, vias, vazio);
        var etapas = PainelArquivos(abaDespachos.Text, Glifos.Despacho, totalDespachos, despachos, vazioDespachos);
        paineis.Children.Add(projetos);
        paineis.Children.Add(etapas);
        AdicionarLinha(arquivos, paineis, true);

        void Ajustar()
        {
            // A largura útil já considera a escala do monitor e o espaço real da coluna de pesquisa.
            bool emAbas = paineis.ActualWidth is > 0 and < 620;
            bool mostrarEtapas = abas.SelectedItem == abaDespachos;
            abas.Visibility = emAbas ? Visibility.Visible : Visibility.Collapsed;
            paineis.ColumnSpacing = emAbas ? 0 : espaco;
            Grid.SetColumnSpan(projetos, emAbas ? 2 : 1);
            Grid.SetColumn(etapas, emAbas ? 0 : 1);
            Grid.SetColumnSpan(etapas, emAbas ? 2 : 1);
            projetos.Visibility = !emAbas || !mostrarEtapas ? Visibility.Visible : Visibility.Collapsed;
            etapas.Visibility = !emAbas || mostrarEtapas ? Visibility.Visible : Visibility.Collapsed;
        }
        Ajustar();
        paineis.SizeChanged += (_, _) => Ajustar();
        abas.SelectionChanged += (_, _) => Ajustar();
    }

    Grid MontarPagina()
    {
        var espaco = (double)Application.Current.Resources["PmvniEspacoModulo"];
        var pagina = new Grid { Padding = (Thickness)Application.Current.Resources["PmvniRecuoPaginaModulo"] };
        var status = new Grid { ColumnSpacing = 8 };
        status.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        status.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(andamento, 1);
        status.Children.Add(anel);
        status.Children.Add(andamento);
        Grid.SetColumnSpan(aviso, 2);
        status.Children.Add(aviso);
        void Espacar() => status.Margin = new Thickness(0, 0, 0, aviso.IsOpen || anel.IsActive ? espaco : 0);
        aviso.RegisterPropertyChangedCallback(InfoBar.IsOpenProperty, (_, _) => Espacar());
        anel.RegisterPropertyChangedCallback(ProgressRing.IsActiveProperty, (_, _) => Espacar());
        AdicionarLinha(pagina, status);

        var corpo = new Grid { ColumnSpacing = espaco };
        corpo.ColumnDefinitions.Add(new ColumnDefinition());
        corpo.ColumnDefinitions.Add(new ColumnDefinition());
        corpo.RowDefinitions.Add(new RowDefinition());
        corpo.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        AdicionarLinha(pagina, corpo, true);

        var lateral = new Grid { RowSpacing = espaco };
        var filtros = Painel();
        filtros.Padding = new Thickness(16, 12, 16, 6);
        filtros.RowSpacing = 6;
        var rotulo = Texto("Meus processos", "PmvniTextoForte");
        rotulo.FontSize = (double)Application.Current.Resources["PmvniTipoTituloFicha"];
        var topo = new Grid { ColumnSpacing = 8 };
        topo.ColumnDefinitions.Add(new ColumnDefinition());
        topo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topo.Children.Add(rotulo);
        Grid.SetColumn(quantidade, 1);
        topo.Children.Add(quantidade);
        AdicionarLinha(filtros, topo);
        AdicionarLinha(filtros, new Grid { Children =
        {
            pesquisa, new FontIcon { Glyph = Glifos.Pesquisar, Style = Estilo("PmvniLupaPesquisa") }
        } });
        var barraAnos = new ScrollViewer
        {
            Content = anos, HorizontalScrollMode = ScrollMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            IsTabStop = false, Margin = new Thickness(-5, 0, -5, 0)
        };
        AdicionarLinha(filtros, barraAnos);
        AdicionarLinha(filtros, compacto);
        var rolagem = new ScrollViewer
        {
            Content = filtros, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        AdicionarLinha(lateral, rolagem);
        var lista = Painel();
        AdicionarLinha(lista, ColunasDoProcesso(true, numero, nome));
        AdicionarLinha(lista, processos, true);
        AdicionarLinha(lateral, lista, true);
        corpo.Children.Add(lateral);

        var arquivos = Painel("PmvniPlacaNavegacao");
        arquivos.Padding = new Thickness(10, 8, 10, 8);
        var identidade = new Grid { ColumnSpacing = 8, Padding = new Thickness(10, 6, 10, 10) };
        identidade.ColumnDefinitions.Add(new ColumnDefinition());
        identidade.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titulo.MaxLines = 2;
        identidade.Children.Add(titulo);
        Grid.SetColumn(detalhe, 1);
        identidade.Children.Add(detalhe);
        AdicionarLinha(arquivos, identidade);
        MontarArquivos(arquivos, espaco);
        corpo.Children.Add(arquivos);

        // Em largura reduzida o seletor substitui a lista de processos e o PDF fica logo abaixo.
        void Dimensionar(double largura, double altura)
        {
            estreito = largura < 720;
            rolagem.MaxHeight = Math.Max(76, altura * (estreito ? .46 : .65));
            compacto.Visibility = estreito ? Visibility.Visible : Visibility.Collapsed;
            processos.Visibility = estreito ? Visibility.Collapsed : Visibility.Visible;
            corpo.ColumnDefinitions[0].Width = estreito ? new GridLength(1, GridUnitType.Star) : new GridLength(Math.Clamp(largura * .31, 284, 413));
            corpo.ColumnDefinitions[1].Width = estreito ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            corpo.RowDefinitions[0].Height = estreito ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
            corpo.RowDefinitions[1].Height = estreito ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            corpo.ColumnSpacing = estreito ? 0 : espaco;
            corpo.RowSpacing = estreito ? espaco : 0;
            Grid.SetRow(arquivos, estreito ? 1 : 0);
            Grid.SetColumn(arquivos, estreito ? 0 : 1);
        }
        Dimensionar(1200, 700);
        corpo.SizeChanged += (_, e) => Dimensionar(e.NewSize.Width, e.NewSize.Height);
        return pagina;
    }
}
