using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Pmvni.Composicao;
using Pmvni.Imoveis;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>A janela da LOCALIZAÇÃO NA BASE MUNICIPAL (28/11/2026, docs/esbocos-janela/10-mapa.png), a linha <c>localizacao/01</c>: a
/// situação da identificação em menu, a prévia do mapa com "Atualizar do QGIS" (refaz pelo <see cref="MapaParaAnalise"/> com a base dos
/// Ajustes) e "Ampliar", as escolhas do quadro do terreno, "Ajustar o mapa com a IA" (a IA só traduz o pedido em <see cref="OpcoesMapa"/>;
/// nunca muda dados), os dados da base (só leitura, com a marca que tira a linha da tabela) e o texto da seção. Cada mapa refeito é uma
/// versão (<see cref="VersoesDoMapa"/>) que não muda o relatório; o ✓ aplica a escolhida (<see cref="TrocarMapa"/>, um Desfazer).</summary>
public sealed partial class MainWindow
{
    const string OrientacaoDoTextoDoMapa = "Conferir se a matrícula, o cadastro imobiliário e o projeto indicam o mesmo lote. Informar as diferenças de medida. O Editor preenche o subtítulo e a fonte a partir do QGIS.";

    /// <summary>A seção do mapa foi montada nesta atualização (senão some).</summary>
    bool mapaNaJanela;
    string assinaturaMapa = "";
    VersoesDoMapa? versoesDoMapa;
    SessaoEdicao? sessaoDoMapa;
    /// <summary>As escolhas da prévia. A versão validada só muda no ✓.</summary>
    OpcoesMapa escolhasDoMapa = MapaDaJanela.Opcoes(null);
    JsonObject? opcoesSalvasDoMapa;
    CancellationTokenSource? geracaoDoMapa;
    Task previaDoQuadro = Task.CompletedTask;
    Task gerandoPrevia = Task.CompletedTask;
    bool PreparandoPreviaDoMapa => mapaNaJanela && (!previaDoQuadro.IsCompleted || !gerandoPrevia.IsCompleted);
    int pedidoDePrevia;
    bool gerandoSoQuadro;
    Image? previaDoMapa;
    TextBlock? avisoDaPreviaDoMapa, legendaDaPreviaDoMapa, motivoSemQgisDoMapa, resumoDosDados;
    TextBlock? estadoDoPedidoDoMapa;
    string mensagemDoMapa = "";
    Button? atualizarDoQgis, ampliarMapa, cancelarMapa, ajustarMapa, validarMapa;
    TextBox? pedidoDoMapa;
    readonly List<Button> sugestoesDoMapa = [];
    PainelQuebra? versoesDoMapaPainel;
    StackPanel? listaDosDados, textoDaSecaoDoMapa;
    readonly Dictionary<CamposDoQuadro, CheckBox> marcasDoQuadro = [];
    /// <summary>A imagem que a prévia mostra (caminho na pasta de trabalho); null = sem imagem.</summary>
    string? imagemDaPreviaDoMapa;
    /// <summary>Por que o mapa ainda não pode ser refeito pelo QGIS; null = pode.</summary>
    string? semQgis;
    bool montandoMapa;

    static bool MapaRevisado(Projeto p) => p.Mapa is not null || MapaDoRelatorio.Ocultos(p).Count > 0;

    /// <summary>Monta (ou atualiza no lugar) a janela da localização; devolve a vaga do "Texto da seção".</summary>
    StackPanel MontarMapaNaJanela(Projeto p, bool editavel)
    {
        mapaNaJanela = true;
        const string linha = MapaDoRelatorio.Linha;
        var outroGrupo = grupoNaJanela != linha;
        TrocarGrupoNaJanela(linha);
        if (outroGrupo || versoesDoMapa is null || !ReferenceEquals(sessaoDoMapa, sessao))
        {
            pendentes.Validado(VersoesDoMapa.Campo);   // as versões recomeçam: a escolha de antes não vale
            versoesDoMapa = new VersoesDoMapa();
            sessaoDoMapa = sessao;
            opcoesSalvasDoMapa = MapaDoRelatorio.Opcoes(p);
            escolhasDoMapa = MapaDaJanela.Opcoes(opcoesSalvasDoMapa);
        }
        else if (!versoesDoMapa.Pendente && versoesDoMapa.QuadroPendente is null && !JsonNode.DeepEquals(opcoesSalvasDoMapa, MapaDoRelatorio.Opcoes(p)))
        {
            // Desfazer/refazer pode trocar o mapa sem fechar a janela.
            opcoesSalvasDoMapa = MapaDoRelatorio.Opcoes(p);
            escolhasDoMapa = MapaDaJanela.Opcoes(opcoesSalvasDoMapa);
        }
        R.PropId.Text = "LOCALIZAÇÃO · BASE MUNICIPAL (QGIS)";
        R.PropTitulo.Text = TituloDoMapa(p);
        // A situação da identificação tem menu próprio (Confirmado, A confirmar); a etiqueta das situações de item fica escondida.
        R.JanelaGrupoFaixaSituacao.Visibility = Visibility.Visible;
        R.PropSituacao.Visibility = Visibility.Collapsed;
        R.PropSituacaoMapa.Visibility = Visibility.Visible;
        R.PropSituacaoOriginal.Visibility = Visibility.Visible;
        R.PropSituacaoOriginal.Text = "O relatório aceita só Confirmado ou A confirmar.";
        R.JanelaGrupoIaDoGrupo.Visibility = Visibility.Collapsed;   // o "Ajustar o mapa com a IA" faz o papel da IA aqui
        semQgis = MapaDaJanela.SemQgis(p, ajustes.RedeQgisConfigurada);
        // 6.1.0: a ficha ("Dados do imóvel") faz parte da estrutura: outra ficha (mapa refeito) remonta as vagas das caixas.
        var dados = MapaDoRelatorio.Dados(p);
        var assinatura = editavel + "|" + (semQgis ?? "") + "|" + string.Join(";", dados.OfType<JsonObject>().Select(d => d["grupo"] + "/" + d["rotulo"]));
        if (assinatura != assinaturaMapa || textoDaSecaoDoMapa is null)
        {
            assinaturaMapa = assinatura;
            assinaturaCampos = "";   // as caixas (ficha e texto da seção) vão para as vagas novas
            MontarEstruturaDoMapa(p, dados);
        }
        R.PropMapa.Visibility = Visibility.Visible;
        AtualizarMapaNaJanela(p);
        return textoDaSecaoDoMapa!;
    }

    /// <summary>"Lote 18-A na base municipal" (pela ficha), senão "Lote na base municipal".</summary>
    static string TituloDoMapa(Projeto p)
    {
        var lote = MapaDoRelatorio.Dados(p).OfType<JsonObject>().FirstOrDefault(d => d["rotulo"]?.ToString() == "Lote / quadra")?["valor"]?.ToString();
        return MapaDaJanela.Titulo(lote);
    }

    /// <summary>A janela saiu da localização: a seção some e as versões ficam para trás (as pendências já foram resolvidas por quem trocou
    /// de grupo). Uma geração em andamento é cancelada.</summary>
    void LimparMapa()
    {
        R.PropMapa.Visibility = Visibility.Collapsed;
        if (assinaturaMapa.Length == 0 && versoesDoMapa is null) return;
        R.PropSituacao.Visibility = Visibility.Visible;
        R.PropSituacaoMapa.Visibility = Visibility.Collapsed;
        pedidoDePrevia++;
        geracaoDoMapa?.Cancel();
        assinaturaMapa = "";
        versoesDoMapa = null;
        sessaoDoMapa = null;
        R.PropMapa.Children.Clear();
        marcasDoQuadro.Clear();
        previaDoMapa = null;
        avisoDaPreviaDoMapa = legendaDaPreviaDoMapa = motivoSemQgisDoMapa = resumoDosDados = null;
        atualizarDoQgis = ampliarMapa = cancelarMapa = ajustarMapa = validarMapa = marcarTerreno = null;
        mensagemDoMapa = "";
        estadoDoPedidoDoMapa = null;
        pedidoDoMapa = null;
        sugestoesDoMapa.Clear();
        versoesDoMapaPainel = null;
        listaDosDados = textoDaSecaoDoMapa = null;
        imagemDaPreviaDoMapa = semQgis = null;
    }

    static Style EstiloDoMapa(string chave) => (Style)Application.Current.Resources[chave];

    /// <summary>As vagas das caixas dos valores da ficha (<c>dados/N/valor</c>), na seção "Dados do imóvel" (6.1.0).</summary>
    readonly Dictionary<string, StackPanel> vagasDosDados = new(StringComparer.Ordinal);

    void MontarEstruturaDoMapa(Projeto p, JsonArray dados)
    {
        R.PropMapa.Children.Clear();
        marcasDoQuadro.Clear();
        vagasDosDados.Clear();

        // 6.1.0: "Dados do imóvel" primeiro — a ficha, agrupada (identificação e inscrição, zona, áreas, o resto), cada valor numa caixa
        // editável (LinhaDeCampo, montada por MontarCampos na vaga dela) com a marca que tira a linha da tabela da seção.
        R.PropMapa.Children.Add(TituloDeSecao(Glifos.Lista, FichaDoImovel.Titulo, primeiro: true));
        resumoDosDados = new TextBlock { Style = EstiloDoMapa("PmvniSecondaryTextStyle"), TextWrapping = TextWrapping.Wrap };
        R.PropMapa.Children.Add(resumoDosDados);
        var porGrupo = new Dictionary<string, StackPanel>(StringComparer.Ordinal);
        var grupos = FichaDoImovel.OrdemDosGrupos(dados.OfType<JsonObject>().Select(d => d["grupo"]?.ToString() ?? ""));
        foreach (var g in grupos)
        {
            var corpoDoGrupo = new StackPanel { Spacing = 8 };
            if (g.Length > 0) R.PropMapa.Children.Add(new TextBlock { Text = g, Style = EstiloDoMapa("PmvniJanelaRotulo"), Margin = new Thickness(0, 4, 0, 0) });
            R.PropMapa.Children.Add(corpoDoGrupo);
            porGrupo[g] = corpoDoGrupo;
        }
        for (var i = 0; i < dados.Count; i++)
        {
            if (dados[i] is not JsonObject d || (d["rotulo"]?.ToString() ?? "").Length == 0) continue;
            var vaga = new StackPanel();
            vagasDosDados[MapaDoRelatorio.CampoDoValor(i)] = vaga;
            porGrupo[d["grupo"]?.ToString() ?? ""].Children.Add(vaga);
        }
        R.PropMapa.Children.Add(LinhaDeCampo.Orientacao("Os valores vêm da base municipal (QGIS) e das peças do processo. Corrija só com documento à vista; o ✓ grava e a ficha do relatório acompanha. Desmarque a linha para tirá-la da tabela."));

        Dicas.Aplicar(R.PropSituacaoMapa, "Situação da identificação", "Escolha se o lote da base é o do processo.");

        // Mapa no relatório: a prévia, "Atualizar do QGIS", "Ampliar" e o quadro do terreno.
        var cartao = new StackPanel { Spacing = 8 };
        cartao.Children.Add(new TextBlock { Text = "Mapa no relatório", Style = EstiloDoMapa("PmvniJanelaRotulo") });
        var host = new Grid { Height = 300, Background = new SolidColorBrush(Microsoft.UI.Colors.White), CornerRadius = MotorInterface.RaioDetalhe };
        // A estrutura pode ser refeita com a mesma imagem (alteração de ficha ou modo de leitura).
        // O controle novo também precisa receber a fonte em AtualizarPreviaDoMapa.
        imagemDaPreviaDoMapa = null;
        previaDoMapa = new Image { Stretch = Stretch.Uniform };
        AutomationProperties.SetName(previaDoMapa, "Prévia do mapa de localização");
        avisoDaPreviaDoMapa = new TextBlock { Style = EstiloDoMapa("PmvniSecondaryTextStyle"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12),
            Foreground = new SolidColorBrush(Microsoft.UI.Colors.Black),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Visibility = Visibility.Collapsed };
        host.Children.Add(previaDoMapa);
        host.Children.Add(avisoDaPreviaDoMapa);
        cartao.Children.Add(host);
        legendaDaPreviaDoMapa = new TextBlock { Style = EstiloDoMapa("PmvniJanelaOrientacao"), TextWrapping = TextWrapping.Wrap };
        cartao.Children.Add(legendaDaPreviaDoMapa);

        var botoes = new PainelQuebra { Espaco = 8, EspacoLinhas = 8 };
        atualizarDoQgis = new Button { Content = "Atualizar do QGIS" };
        IconeDeAcao.SetGlifo(atualizarDoQgis, Glifos.Atualizar);
        AutomationProperties.SetName(atualizarDoQgis, "Atualizar o mapa do QGIS");
        atualizarDoQgis.Click += async (_, _) => await AtualizarMapaDoQgisAsync("atualizado do QGIS", escolhasDoMapa);
        botoes.Children.Add(atualizarDoQgis);
        ampliarMapa = new Button { Content = "Ampliar" };
        IconeDeAcao.SetGlifo(ampliarMapa, Glifos.AbrirEmOutraJanela);
        AutomationProperties.SetName(ampliarMapa, "Ampliar a prévia do mapa");
        Dicas.Aplicar(ampliarMapa, "Ampliar", "Mostra a prévia do mapa em tamanho maior.");
        ampliarMapa.Click += async (_, _) => await AmpliarMapaAsync();
        botoes.Children.Add(ampliarMapa);
        // 2026-11-29: só aparece quando a consulta automática não identificou o lote (MainWindow.SeletorTerreno.cs).
        botoes.Children.Add(CriarBotaoMarcarTerreno());
        cancelarMapa = new Button { Content = "Cancelar", Visibility = Visibility.Collapsed };
        IconeDeAcao.SetGlifo(cancelarMapa, Glifos.Fechar);
        AutomationProperties.SetName(cancelarMapa, "Cancelar a geração do mapa");
        Dicas.Aplicar(cancelarMapa, "Cancelar", "Para a geração do mapa; nada muda no relatório.");
        cancelarMapa.Click += (_, _) => { if (geracaoDoMapa is { } geracao) geracao.Cancel(); else if (ajustandoComIa) CancelarIa(); };
        botoes.Children.Add(cancelarMapa);
        cartao.Children.Add(botoes);
        cartao.Children.Add(LinhaDeCampo.Orientacao("A prévia acompanha as escolhas abaixo. Use Atualizar do QGIS para consultar a base novamente."));
        motivoSemQgisDoMapa = new TextBlock { Style = EstiloDoMapa("PmvniJanelaOrientacao"), TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.Resources["SystemFillColorCautionBrush"], Visibility = Visibility.Collapsed };
        cartao.Children.Add(motivoSemQgisDoMapa);

        cartao.Children.Add(new TextBlock { Text = "Mostrar no quadro do terreno", Style = EstiloDoMapa("PmvniJanelaRotulo"), Margin = new Thickness(0, 4, 0, 0) });
        var quadro = new PainelQuebra { Espaco = 8, EspacoLinhas = 4 };
        foreach (var (campo, nome) in MapaLocalizacao.NomesDoQuadro)
        {
            var marca = new CheckBox { Content = nome, MinWidth = 0 };
            AutomationProperties.SetName(marca, "Mostrar " + nome + " no quadro do terreno");
            var c = campo;
            marca.Checked += (_, _) => EscolherNoQuadro(c, true);
            marca.Unchecked += (_, _) => EscolherNoQuadro(c, false);
            marcasDoQuadro[campo] = marca;
            quadro.Children.Add(marca);
        }
        cartao.Children.Add(quadro);
        cartao.Children.Add(LinhaDeCampo.Orientacao("Desmarque tudo para ocultar o quadro. As observações passam para a ficha do imóvel."));
        versoesDoMapaPainel = new PainelQuebra { Espaco = 8, EspacoLinhas = 8 };
        cartao.Children.Add(versoesDoMapaPainel);
        validarMapa = new Button { Content = "Aplicar mapa ao relatório", Style = EstiloDoMapa("PmvniBotaoPrimarioStyle") };
        IconeDeAcao.SetGlifo(validarMapa, Glifos.Validar);
        AutomationProperties.SetName(validarMapa, "Aplicar mapa ao relatório");
        validarMapa.Click += async (_, _) => await ValidarVersaoDoMapaAsync();
        cartao.Children.Add(validarMapa);
        R.PropMapa.Children.Add(new Border { Style = EstiloDoMapa("PmvniJanelaLinha"), Child = cartao });

        // A IA e as marcas do quadro compartilham a prévia e a validação acima.
        R.PropMapa.Children.Add(TituloDeSecao(Glifos.Ia, "Ajustar o mapa com a IA"));
        var corpo = new StackPanel { Spacing = 8 };
        var linhaPedido = new Grid { ColumnSpacing = 8 };
        linhaPedido.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        linhaPedido.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pedidoDoMapa = new TextBox { TextWrapping = TextWrapping.Wrap, AcceptsReturn = false, PlaceholderText = "Ex.: aproxime o lote e mostre os nomes dos vizinhos" };
        AutomationProperties.SetName(pedidoDoMapa, "Pedido para a IA ajustar o mapa");
        pedidoDoMapa.KeyDown += async (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            await AjustarMapaComIaAsync();
        };
        linhaPedido.Children.Add(pedidoDoMapa);
        ajustarMapa = new Button { Content = "Ajustar", Style = EstiloDoMapa("PmvniBotaoPrimarioStyle"), VerticalAlignment = VerticalAlignment.Top };
        IconeDeAcao.SetGlifo(ajustarMapa, Glifos.Ia);
        AutomationProperties.SetName(ajustarMapa, "Ajustar o mapa com a IA");
        ajustarMapa.Click += async (_, _) => await AjustarMapaComIaAsync();
        Grid.SetColumn(ajustarMapa, 1);
        linhaPedido.Children.Add(ajustarMapa);
        linhaPedido.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        linhaPedido.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var pedido = pedidoDoMapa;
        var ajustar = ajustarMapa;
        linhaPedido.SizeChanged += (_, e) =>
        {
            var estreita = e.NewSize.Width < 340;
            Grid.SetColumnSpan(pedido, estreita ? 2 : 1);
            Grid.SetRow(ajustar, estreita ? 1 : 0);
            linhaPedido.RowSpacing = estreita ? 6 : 0;
        };
        corpo.Children.Add(linhaPedido);
        estadoDoPedidoDoMapa = CartoesDePainel.Apoio(mensagemDoMapa);
        estadoDoPedidoDoMapa.TextWrapping = TextWrapping.Wrap;
        estadoDoPedidoDoMapa.Visibility = mensagemDoMapa.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(estadoDoPedidoDoMapa, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        corpo.Children.Add(estadoDoPedidoDoMapa);
        corpo.Children.Add(LinhaDeCampo.Orientacao("Peça mudanças de enquadramento ou do que aparece (vizinhos, cotas, quadro). A IA refaz o mapa pelo QGIS; os dados continuam os da base."));
        var sugestoes = new PainelQuebra { Espaco = 8, EspacoLinhas = 8 };
        sugestoes.Children.Add(new TextBlock { Text = "Sugestões:", Style = EstiloDoMapa("PmvniSecondaryTextStyle"), VerticalAlignment = VerticalAlignment.Center });
        sugestoesDoMapa.Clear();
        foreach (var texto in MapaDaJanela.Sugestoes)
        {
            var b = new Button { Content = texto };
            AutomationProperties.SetName(b, "Sugestão: " + texto);
            Dicas.Aplicar(b, texto, "Põe esta sugestão no pedido; depois clique em Ajustar.");
            b.Click += (_, _) =>
            {
                if (pedidoDoMapa is not { } caixa) return;
                caixa.Text = texto;
                caixa.SelectionStart = caixa.Text.Length;
                caixa.Focus(FocusState.Programmatic);
            };
            sugestoesDoMapa.Add(b);
            sugestoes.Children.Add(b);
        }
        corpo.Children.Add(sugestoes);
        corpo.Children.Add(LinhaDeCampo.Orientacao("Confira a nova versão na prévia acima e escolha Aplicar mapa ao relatório."));
        R.PropMapa.Children.Add(new Border { Style = EstiloDoMapa("PmvniJanelaLinha"), Child = corpo });

        // Conclusão da localização: a caixa de sempre (LinhaDeCampo), montada por MontarCampos nesta vaga.
        R.PropMapa.Children.Add(TituloDeSecao(Glifos.Texto, "Conclusão da localização"));
        textoDaSecaoDoMapa = new StackPanel { Spacing = 8 };
        R.PropMapa.Children.Add(textoDaSecaoDoMapa);
    }

    /// <summary>Os valores da janela: a situação, as escolhas, a prévia, as versões e os dados (a estrutura fica).</summary>
    void AtualizarMapaNaJanela(Projeto p)
    {
        if (versoesDoMapa is not { } v) return;
        montandoMapa = true;
        try
        {
            var editavel = Editavel;
            var gerando = geracaoDoMapa is not null;
            // Situação da identificação.
            var situacaoDoMapa = R.PropSituacaoMapa;
            var codigo = TabelasRevisao.SituacaoEfetiva(p, MapaDoRelatorio.Linha);
            situacaoDoMapa.Tag = codigo;
            situacaoDoMapa.Content = MapaDaJanela.NomeDaSituacao(codigo).ToUpper(Formatos.Cultura);
            situacaoDoMapa.IsEnabled = editavel;
            var menu = PartesDoMotor.CriarMenu(FlyoutPlacementMode.BottomEdgeAlignedLeft);
            foreach (var (c, nome) in MapaDoRelatorio.Situacoes)
            {
                var item = new ToggleMenuFlyoutItem { Text = nome, IsChecked = c == codigo, IsEnabled = editavel };
                Dicas.Aplicar(item, item.Text, "Define a situação da identificação do imóvel no mapa.");
                var escolhido = c;
                item.Click += async (_, _) => await DefinirSituacaoDoMapaAsync(escolhido);
                menu.Items.Add(item);
            }
            var divergente = new ToggleMenuFlyoutItem { Text = "Divergente", IsEnabled = false };
            ToolTipService.SetToolTip(divergente, MapaDoRelatorio.MotivoSemDivergente);
            menu.Items.Add(divergente);
            situacaoDoMapa.Flyout = menu;

            // As escolhas do quadro.
            foreach (var (campo, marca) in marcasDoQuadro)
            {
                marca.IsChecked = (escolhasDoMapa.Quadro ?? MapaDaJanela.QuadroPadrao).HasFlag(campo);
                marca.IsEnabled = editavel && (!gerando || gerandoSoQuadro) && !ajustandoComIa;
                ToolTipService.SetToolTip(marca, !editavel ? MotivoRevisaoIndisponivel() : gerando && !gerandoSoQuadro ? "Espere o mapa ser gerado para mudar o quadro." : null);
            }

            // Os botões.
            var motivo = !editavel ? MotivoRevisaoIndisponivel() : gerando ? "O mapa está sendo gerado." : ajustandoComIa ? "Já há uma consulta à IA em andamento." : null;
            if (atualizarDoQgis is not null)
            {
                atualizarDoQgis.IsEnabled = motivo is null && MotivoSemBaseDaPrevia is null;
                Dicas.Aplicar(atualizarDoQgis, "Atualizar do QGIS", "Refaz mapa, legenda e quadro com a base atual, sem mudar o relatório.", null, motivo ?? MotivoSemBaseDaPrevia);
            }
            if (ajustarMapa is not null)
            {
                ajustarMapa.IsEnabled = motivo is null;
                Dicas.Aplicar(ajustarMapa, "Ajustar", "Pede à IA as escolhas do mapa e refaz pelo QGIS, sem mudar o relatório.", "Enter", motivo);
            }
            if (validarMapa is not null)
            {
                validarMapa.IsEnabled = editavel && v.Pendente && v.QuadroPendente is null && !gerando && !ajustandoComIa;
                Dicas.Aplicar(validarMapa, "Aplicar mapa ao relatório", "Aplica a versão escolhida. Desfazer recupera o mapa anterior.", null,
                    !editavel ? MotivoRevisaoIndisponivel() : v.QuadroPendente is not null ? v.Rodape : !v.Pendente ? "Escolha uma versão refeita para validar." : null);
            }
            if (pedidoDoMapa is not null) pedidoDoMapa.IsReadOnly = !editavel || gerando || ajustandoComIa;
            foreach (var sugestao in sugestoesDoMapa) sugestao.IsEnabled = motivo is null;
            if (cancelarMapa is not null) cancelarMapa.Visibility = gerando || ajustandoComIa ? Visibility.Visible : Visibility.Collapsed;
            AtualizarBotaoMarcarTerreno(p, editavel, gerando);
            if (motivoSemQgisDoMapa is not null)
            {
                motivoSemQgisDoMapa.Text = MotivoSemBaseDaPrevia ?? "";
                motivoSemQgisDoMapa.Visibility = MotivoSemBaseDaPrevia is null ? Visibility.Collapsed : Visibility.Visible;
            }

            AtualizarVersoesDoMapa(v);
            AtualizarPreviaDoMapa(p, v);
            AtualizarDadosDoMapa(p, editavel);
        }
        finally { montandoMapa = false; }
        AtualizarRodapeDaJanela();
    }

    void AtualizarVersoesDoMapa(VersoesDoMapa v)
    {
        if (versoesDoMapaPainel is null) return;
        versoesDoMapaPainel.Children.Clear();
        if (v.Todas.Count == 1) return;   // só o mapa do relatório: nada a escolher
        versoesDoMapaPainel.Children.Add(new TextBlock { Text = "Versões:", Style = EstiloDoMapa("PmvniSecondaryTextStyle"), VerticalAlignment = VerticalAlignment.Center });
        foreach (var versao in v.Todas)
        {
            var escolhida = ReferenceEquals(versao, v.Escolhida);
            var conteudo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (escolhida || versao.Original)
                conteudo.Children.Add(new FontIcon { Glyph = escolhida ? Glifos.Validar : Glifos.Recentes, FontSize = Tipografia.Glifo16 });
            conteudo.Children.Add(new TextBlock { Text = versao.Nome });
            var b = new Button { Content = conteudo, IsEnabled = !ajustandoComIa && geracaoDoMapa is null };
            if (escolhida) b.Style = EstiloDoMapa("PmvniBotaoTonalStyle");
            AutomationProperties.SetName(b, versao.Nome + (escolhida ? ", escolhida" : ""));
            Dicas.Aplicar(b, versao.Nome, "Mostra a prévia desta versão; o ✓ valida a versão escolhida.");
            var numero = versao.Numero;
            b.Click += (_, _) => EscolherVersaoDoMapa(numero);
            versoesDoMapaPainel.Children.Add(b);
        }
    }

    /// <summary>A prévia: a imagem da versão escolhida (a 1 é a do relatório), da pasta de trabalho da sessão.</summary>
    void AtualizarPreviaDoMapa(Projeto p, VersoesDoMapa v)
    {
        if (sessao is not { } s || previaDoMapa is null || legendaDaPreviaDoMapa is null || avisoDaPreviaDoMapa is null) return;
        var rel = v.Escolhida.Mapa?["imagem"]?.GetValue<string>() ?? MapaDoRelatorio.Imagem(p);
        var novoQuadro = v.QuadroPendente is not null;
        var caminho = novoQuadro || rel is null ? null : CaminhoImagem.Resolver(s.Recompositor.PastaTrabalho, rel, true);
        if (caminho != imagemDaPreviaDoMapa)
        {
            imagemDaPreviaDoMapa = caminho;
            previaDoMapa.Source = caminho is null ? null : new BitmapImage(new Uri(caminho));
        }
        avisoDaPreviaDoMapa.Text = novoQuadro
            ? geracaoDoMapa is not null || !previaDoQuadro.IsCompleted ? "Atualizando o quadro do terreno…"
                : MotivoSemBaseDaPrevia ?? "Prévia indisponível. Clique em Atualizar do QGIS para tentar novamente."
            : caminho is null ? "A imagem do mapa não foi encontrada no pacote." : "";
        avisoDaPreviaDoMapa.Visibility = caminho is null ? Visibility.Visible : Visibility.Collapsed;
        legendaDaPreviaDoMapa.Text = geracaoDoMapa is not null ? "Gerando o mapa pelo QGIS… (pode levar alguns segundos)"
            : novoQuadro ? "Escolhas pendentes · o mapa do relatório foi mantido"
            : v.Escolhida.Original ? (p.Mapa is null ? "Mapa do relatório · como veio da análise" : "Mapa do relatório · refeito na revisão")
            : "Prévia da versão " + v.Escolhida.Numero.ToString(Formatos.Cultura) + " · ainda não validada";
        if (ampliarMapa is not null)
        {
            ampliarMapa.IsEnabled = caminho is not null;
            Dicas.Aplicar(ampliarMapa, "Ampliar", "Mostra a prévia do mapa em tamanho maior.", null, caminho is null ? "Não há imagem do mapa para ampliar." : null);
        }
    }

    /// <summary>O resumo da ficha ("13 dados no relatório · do QGIS"); as caixas dos valores são montadas por MontarCampos (6.1.0). Com uma
    /// versão do mapa ainda não validada, o resumo avisa que a ficha dela só entra com o ✓.</summary>
    void AtualizarDadosDoMapa(Projeto p, bool editavel)
    {
        if (resumoDosDados is null) return;
        var v = versoesDoMapa;
        var (titulo, _) = MapaDaJanela.Resumo(MapaDoRelatorio.Dados(p), MapaDoRelatorio.Ocultos(p));
        resumoDosDados.Text = titulo + (p.Mapa is not null ? " · do QGIS" : " · da análise")
            + (v is { Pendente: true } ? " · a versão escolhida do mapa traz outra ficha: valide-a no ✓ para editá-la aqui" : "");
    }

    // ---------- ações ----------

    internal async Task DefinirSituacaoDoMapaAsync(string codigo)
    {
        if (!Editavel || sessao is null) return;
        await TentarAsync(() => AplicarAsync(new DefinirSituacao(MapaDoRelatorio.Linha, codigo)));
    }

    /// <summary>A marca de uma linha dos dados da base: tira (ou devolve) a linha da tabela da seção. Aplica na hora, um Desfazer.</summary>
    internal async Task DefinirDadoNoRelatorioAsync(string rotulo, bool noRelatorio)
    {
        if (montandoMapa || !Editavel || sessao is null) return;
        await TentarAsync(() => AplicarAsync(new DefinirVisibilidadeDoCampo(MapaDoRelatorio.Linha, MapaDoRelatorio.CampoDoDado(rotulo), noRelatorio)));
    }

    // Uma versão recém-gerada pode ter uma indicação manual antes de ela existir no relatório.
    string? MotivoSemBaseDaPrevia => versoesDoMapa?.Escolhida.Mapa?["indicacao"] is JsonObject ? null : semQgis;

    /// <summary>Invalida a imagem anterior já no clique. Os cliques seguidos geram uma única nova prévia.</summary>
    void EscolherNoQuadro(CamposDoQuadro campo, bool mostrar)
    {
        if (montandoMapa || versoesDoMapa is not { } v || sessao?.Revisao.Projeto is not { } p || !Editavel) return;
        var q = escolhasDoMapa.Quadro ?? MapaDaJanela.QuadroPadrao;
        var quadro = mostrar ? q | campo : q & ~campo;
        if (q == quadro) return;
        escolhasDoMapa = escolhasDoMapa with { Quadro = quadro };
        v.DefinirQuadro(quadro, MapaDoRelatorio.Opcoes(p));
        pendentes.Digitado(VersoesDoMapa.Campo, v.TextoPendente, "");
        EstadoDoPedidoDoMapa("");
        var pedido = ++pedidoDePrevia;
        if (gerandoSoQuadro) geracaoDoMapa?.Cancel();
        previaDoQuadro = v.QuadroPendente is not null && MotivoSemBaseDaPrevia is null
            ? PrepararQuadroAsync(pedido, v) : Task.CompletedTask;
        if (validarMapa is not null)
            validarMapa.IsEnabled = v.Pendente && v.QuadroPendente is null && geracaoDoMapa is null && !ajustandoComIa;
        AtualizarPreviaDoMapa(p, v);
        AtualizarRodapeDaJanela();
    }

    async Task PrepararQuadroAsync(int pedido, VersoesDoMapa versoes)
    {
        await Task.Delay(400);
        if (pedido != pedidoDePrevia) return;
        await gerandoPrevia; // aguarda o cancelamento da renderização anterior sem concorrer pela base
        if (fechada || pedido != pedidoDePrevia || !ReferenceEquals(versoes, versoesDoMapa) || versoes.QuadroPendente is null) return;
        previaDoQuadro = Task.CompletedTask;
        if (!ajustandoComIa && !seletorAberto && Editavel && MotivoSemBaseDaPrevia is null)
            await AtualizarMapaDoQgisAsync("quadro do terreno", escolhasDoMapa, soQuadro: true);
        else if (sessao?.Revisao.Projeto is { } p) AtualizarPreviaDoMapa(p, versoes);
    }

    internal void EscolherVersaoDoMapa(int numero)
    {
        if (versoesDoMapa is not { } v || numero < 1 || numero > v.Todas.Count) return;
        pedidoDePrevia++;
        geracaoDoMapa?.Cancel();
        v.Escolher(numero);
        if (sessao?.Revisao.Projeto is { } projeto)
            escolhasDoMapa = MapaDaJanela.Opcoes(v.Escolhida.Mapa?["opcoes"] as JsonObject ?? MapaDoRelatorio.Opcoes(projeto));
        pendentes.Digitado(VersoesDoMapa.Campo, v.TextoPendente, "");
        if (sessao?.Revisao.Projeto is { } p) AtualizarMapaNaJanela(p);
    }

    /// <summary>"Descartar" na pergunta das edições não validadas: a escolha volta ao mapa do relatório (as versões ficam para consulta).</summary>
    void DescartarVersaoDoMapa()
    {
        EscolherVersaoDoMapa(1);
    }

    /// <summary>O Lote da versão escolhida; null sem versão pendente.</summary>
    Comando? ComandoDaVersaoDoMapa() => versoesDoMapa?.Lote(versoesDoMapa.Escolhida.Rotulo, pendentes);

    /// <summary>"Atualizar do QGIS" (e o fim do ajuste pela IA): refaz o mapa pela base dos Ajustes com <paramref name="escolhas"/>, fora da
    /// thread da interface (com Cancelar); o mapa novo vira uma versão escolhida, sem mudar o relatório.</summary>
    /// <param name="indicacao">2026-11-29: o terreno marcado agora no seletor do mapa (<see cref="TerrenoNoMapa.Gravar"/>), com a base já lida
    /// em <paramref name="baseLida"/>. Sem ele, vale o terreno já indicado (o da versão escolhida, senão o do relatório): com a indicação, o
    /// mapa sai do lote ou da região indicada, e não da consulta automática.</param>
    internal Task<bool> AtualizarMapaDoQgisAsync(string rotulo, OpcoesMapa escolhas, JsonObject? indicacao = null, BaseQgis? baseLida = null, bool soQuadro = false)
    {
        if (geracaoDoMapa is not null) return Task.FromResult(false);
        pedidoDePrevia++;
        previaDoQuadro = Task.CompletedTask;
        var tarefa = GerarPreviaDoMapaAsync(rotulo, escolhas, indicacao, baseLida, soQuadro);
        gerandoPrevia = tarefa;
        return tarefa;
    }

    async Task<bool> GerarPreviaDoMapaAsync(string rotulo, OpcoesMapa escolhas, JsonObject? indicacao, BaseQgis? baseLida, bool soQuadro)
    {
        if (versoesDoMapa is not { } versoes || geracaoDoMapa is not null || !Editavel || sessao is not { Revisao.Projeto: { } p } s) return false;
        indicacao ??= (versoes.Pendente ? versoes.Escolhida.Mapa?["indicacao"] as JsonObject : null) ?? MapaDoRelatorio.Indicacao(p);
        if (indicacao is null && semQgis is not null) return false;
        var versaoInicial = versoes.Escolhida;
        var terreno = TerrenoNoMapa.Ler(indicacao);
        if (indicacao is not null && terreno is null)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Mapa da localização", "Indicação inválida. Marque o terreno novamente no mapa.");
            return false;
        }
        var feicao = MapaDaJanela.Feicao(p.Documento);
        var inscricao = MapaDaJanela.Inscricao(p);
        // O terreno indicado à mão é o do processo, pela palavra do analista: o mapa sai com o lote confirmado (traço cheio); a situação da
        // identificação continua no menu dela.
        var confirmado = terreno is not null || TabelasRevisao.SituacaoEfetiva(p, MapaDoRelatorio.Linha) == "CONFIRMADO";
        var opcoes = MapaDaJanela.ParaGerar(p, escolhas);
        using var cancelar = new CancellationTokenSource();
        geracaoDoMapa = cancelar;
        gerandoSoQuadro = soQuadro;
        var ct = cancelar.Token;
        try
        {
            AtualizarMapaNaJanela(p);
            var pasta = baseLida?.Inventario.Pasta ?? await ajustes.ResolverPastaQgisAsync()
                ?? throw new IOException("A pasta prioritária e a alternativa da base QGIS estão indisponíveis.");
            var (mapa, png) = await Task.Run(() =>
            {
                var m = terreno is not null
                    ? TerrenoNoMapa.GerarIndicacao(CacheBaseQgis.Sessao.Obter(pasta, ct: ct), indicacao!, opcoes with { Candidato = !confirmado }, inscricao)
                    : feicao is { } f ? MapaParaAnalise.Gerar(pasta, f, confirmado, ct, opcoes: opcoes)
                    : MapaParaAnalise.PorInscricao(pasta, inscricao!, confirmado, opcoes, ct);
                ct.ThrowIfCancellationRequested();
                return (m, MapaParaAnalise.ImagemPng(m));
            }, ct);
            // A janela pode ter mudado de grupo (ou o relatório fechado) durante a geração: o mapa não vai para outro lugar.
            ct.ThrowIfCancellationRequested();
            if (!ReferenceEquals(sessao, s) || !ReferenceEquals(versoesDoMapa, versoes) ||
                !ReferenceEquals(versaoInicial, versoes.Escolhida)) return false;
            // Como na importação: a feição da base atual tem de ser o lote do relatório (a base pode ter mudado e os índices também).
            // O terreno indicado à mão não passa por essa conferência: o analista escolheu o lote (o seletor avisa quando a inscrição difere).
            if (terreno is null && (MapaDaJanela.RecusaDaBase(p.Documento, inscricao, mapa.IdentidadeBase)
                ?? MapaDaJanela.RecusaDeInscricao(inscricao, mapa.Inscricao)) is { } recusa)
            {
                EstadoDoPedidoDoMapa(recusa);
                MostrarMensagem(InfoBarSeverity.Warning, "Mapa da localização", recusa);
                return false;
            }
            return CriarVersaoDoMapa(rotulo, MapaDaJanela.Valor(s.Revisao.Projeto, mapa, s.AdicionarImagem(png), escolhas, indicacao), png);
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(versoesDoMapa, versoes) && (!soQuadro || previaDoQuadro.IsCompleted && versoes.QuadroPendente is not null))
                EstadoDoPedidoDoMapa("Geração do mapa cancelada.");
            return false;
        }
        catch (Exception e)
        {
            // Qualquer falha com a base externa (geometria, shapefile, imagem, disco): aviso na janela, o relatório fica como estava; o clique
            // é um async void e uma exceção solta derrubaria o editor.
            RegistroErros.Gravar("mapa.qgis", e);
            if (ReferenceEquals(versoesDoMapa, versoes) && MapaDaJanela.AvisoDeFalha(e) is { } aviso)
            {
                EstadoDoPedidoDoMapa(aviso);
                MostrarMensagem(InfoBarSeverity.Warning, "Mapa da localização", aviso);
            }
            return false;
        }
        finally
        {
            geracaoDoMapa = null;
            gerandoSoQuadro = false;
            if (sessao?.Revisao.Projeto is { } agora && mapaNaJanela) AtualizarMapaNaJanela(agora);
        }
    }

    /// <summary>O mapa refeito vira uma versão nova, escolhida (a pendência da janela). Igual ao mapa do relatório: nenhuma versão. O
    /// roteiro usa com um mapa fixo (a base QGIS não roda nele).</summary>
    internal bool CriarVersaoDoMapa(string rotulo, JsonObject valor, byte[] png)
    {
        if (versoesDoMapa is not { } v || sessao?.Revisao.Projeto is not { } p) return false;
        if (JsonNode.DeepEquals(valor, v.Escolhida.Mapa ?? p.Mapa))
        {
            EstadoDoPedidoDoMapa("O QGIS gerou o mesmo mapa da versão selecionada.");
            return false;
        }
        var mesmaImagem = valor["imagem"]?.ToString() == (v.Escolhida.Mapa?["imagem"]?.ToString() ?? MapaDoRelatorio.Imagem(p));
        var versao = v.Adicionar(rotulo, valor, png);
        escolhasDoMapa = MapaDaJanela.Opcoes(valor["opcoes"] as JsonObject ?? MapaDoRelatorio.Opcoes(p));
        pendentes.Digitado(VersoesDoMapa.Campo, v.TextoPendente, "");
        if (geracaoDoMapa is null) AtualizarMapaNaJanela(p);
        EstadoDoPedidoDoMapa(versao.Nome + (mesmaImagem ? ". As opções mudaram, mas o desenho deste lote ficou igual." : " gerada pelo QGIS.") +
            " Confira a prévia e escolha Aplicar mapa ao relatório.");
        if (!gerandoSoQuadro || mesmaImagem) MostrarMensagem(mesmaImagem ? InfoBarSeverity.Warning : InfoBarSeverity.Success, "Mapa da localização",
            mesmaImagem ? "As opções mudaram, mas o desenho ficou igual. Confira o enquadramento e os dados disponíveis antes de validar."
                : versao.Nome + " criada. Confira a prévia e valide no ✓; nada mudou no relatório.");
        return true;
    }

    /// <summary>"Ajustar": a IA traduz o pedido em escolhas do mapa; resposta válida refaz o mapa pelo QGIS (uma versão nova). Resposta
    /// inválida ou vazia: nenhuma versão, aviso (Review Focus 5).</summary>
    internal async Task<bool> AjustarMapaComIaAsync()
    {
        if (versoesDoMapa is not { } versoes || pedidoDoMapa is not { } caixa || ajustandoComIa || geracaoDoMapa is not null || !Editavel
            || sessao is not { } s) return false;
        var pedido = caixa.Text.Trim();
        if (pedido.Length == 0)
        {
            EstadoDoPedidoDoMapa("Escrever o que mudar no mapa ou escolher uma sugestão.");
            caixa.Focus(FocusState.Programmatic);
            return false;
        }
        var versao = versoes.Escolhida;
        var indicacao = versao.Mapa?["indicacao"] as JsonObject ?? MapaDoRelatorio.Indicacao(s.Revisao.Projeto);
        if (semQgis is { } motivo && indicacao is null)
        {
            EstadoDoPedidoDoMapa(motivo);
            return false;
        }

        var janela = versaoJanelaGrupo;
        // As caixas do quadro podem ter mudado desde a geração da versão selecionada.
        pedidoDePrevia++;
        previaDoQuadro = Task.CompletedTask;
        var atuais = escolhasDoMapa;
        var ajuste = MapaDaJanela.ResolverPedido(pedido, atuais);
        if (ajuste is null)
        {
            IniciarEsperaIa();
            AtualizarMapaNaJanela(s.Revisao.Projeto);
            EstadoDoPedidoDoMapa("Interpretando o pedido para esta versão do mapa…");
            try
            {
                var prompt = MapaDaJanela.Prompt(pedido, atuais, s.Revisao.Projeto, versao);
                var saida = await PerguntarNaRevisaoAsync(prompt);
                cancelamentoIa?.Token.ThrowIfCancellationRequested();
                ajuste = MapaDaJanela.InterpretarResposta(saida, atuais, pedido);
            }
            catch (Exception e)
            {
                if (ReferenceEquals(versoesDoMapa, versoes))
                {
                    MostrarErroDaIa(e);
                    EstadoDoPedidoDoMapa(InfoMensagemAtual.Message);
                }
                return false;
            }
            finally { TerminarEsperaIa(); }
        }
        if (janela != versaoJanelaGrupo || !ReferenceEquals(sessao, s) || !ReferenceEquals(versoesDoMapa, versoes) ||
            !ReferenceEquals(versao, versoes.Escolhida) || caixa.Text.Trim() != pedido) return false;
        if (ajuste?.Novas is not { } novas)
        {
            EstadoDoPedidoDoMapa(ajuste?.Motivo ?? "A IA devolveu uma resposta inválida. Tentar novamente.");
            return false;
        }

        EstadoDoPedidoDoMapa("Gerando a prévia no QGIS…");
        return await AtualizarMapaDoQgisAsync(MapaDaJanela.RotuloDoPedido(pedido), novas, indicacao);
    }

    void EstadoDoPedidoDoMapa(string texto)
    {
        mensagemDoMapa = texto;
        if (estadoDoPedidoDoMapa is not { } estado) return;
        estado.Text = texto;
        estado.Visibility = texto.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>O ✓ da versão: aplica a escolhida num Lote (um Desfazer); as versões voltam a só ter o mapa do relatório.</summary>
    internal async Task<bool> ValidarVersaoDoMapaAsync()
    {
        if (versoesDoMapa is not { Pendente: true, QuadroPendente: null } v || !Editavel || ajustandoComIa || geracaoDoMapa is not null || sessao is not { } s) return false;
        var escolhida = v.Escolhida;
        var janela = versaoJanelaGrupo;
        var nome = escolhida.Nome;
        var aplicou = false;
        await TentarAsync(() => NaFilaAsync(async () =>
        {
            if (!ReferenceEquals(sessao, s) || !ReferenceEquals(versoesDoMapa, v) || !ReferenceEquals(escolhida, v.Escolhida) ||
                janela != versaoJanelaGrupo || v.Lote(escolhida.Rotulo, pendentes) is not { } lote) return;
            aplicou = await AplicarResultadoDaRevisaoAsync(s, lote, () => janela == versaoJanelaGrupo &&
                ReferenceEquals(versoesDoMapa, v) && ReferenceEquals(escolhida, v.Escolhida) && v.QuadroPendente is null);
        }));
        if (!aplicou || !ReferenceEquals(sessao, s) || !ReferenceEquals(versoesDoMapa, v) || v.QuadroPendente is not null ||
            !ReferenceEquals(escolhida, v.Escolhida)) return false;
        v.Limpar();
        pendentes.Validado(VersoesDoMapa.Campo);
        AtualizarPropriedades();
        EstadoDoPedidoDoMapa(nome + " aplicada ao relatório.");
        MostrarMensagem(InfoBarSeverity.Success, "Mapa da localização", nome + " validada. Um Desfazer volta o mapa anterior.");
        return true;
    }

    /// <summary>"Ampliar": a mesma imagem num diálogo grande.</summary>
    async Task AmpliarMapaAsync()
    {
        if (imagemDaPreviaDoMapa is not { } caminho) return;
        var titulo = versoesDoMapa is { Pendente: true } v ? "Mapa da localização · " + v.Escolhida.Nome : "Mapa da localização";
        var area = new Grid
        {
            Width = Math.Clamp(Raiz.ActualWidth - 112, 0, 880),
            Height = Math.Clamp(Raiz.ActualHeight - 208, 0, 660),
            Background = new SolidColorBrush(Microsoft.UI.Colors.White),
        };
        var img = new Image { Source = new BitmapImage(new Uri(caminho)), Stretch = Stretch.Uniform };
        AutomationProperties.SetName(img, "Mapa da localização ampliado");
        area.Children.Add(img);
        var d = new ContentDialog { XamlRoot = Raiz.XamlRoot, Title = titulo, Content = area, CloseButtonText = "Fechar" };
        d.Resources["ContentDialogMaxWidth"] = 960.0;
        d.Resources["ContentDialogMaxHeight"] = 860.0;
        try { await filaDialogos.MostrarAsync(d); }   // com outro diálogo aberto, espera a vez
        catch (Exception e) { RegistroErros.Gravar("mapa.ampliar", e); }
    }
}
