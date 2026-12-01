using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Pmvni.Composicao;
using Pmvni.Composicao.Kit;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>A janela da situação do lote (<c>planta/01</c>) e da volumetria (<c>volumetria/01</c>), 28/11/2026 (docs/esbocos-janela/
/// 8-situacao.png e 9-volumetria.png): a prévia do desenho (o SVG esquemático do kit sobre o projeto da versão escolhida, numa WebView2
/// pequena; "Ampliar" abre maior), "Remodelar com a IA" (pedido, sugestões, versões) e os "Textos do desenho" (as caixas de sempre).
/// A IA não desenha: propõe os textos da linha da vista, das chamadas dela e chamadas novas (<see cref="IaRecalculoIndices.PromptDiagrama"/>);
/// cada resposta válida vira uma versão (<see cref="VersoesDoDiagrama"/>) sem aplicar nada; o ✓ aplica a escolhida num Lote (um Desfazer).
/// Uma versão escolhida que não é a original conta como edição não validada (fechar pergunta, como nas caixas).</summary>
public sealed partial class MainWindow
{
    /// <summary>A seção do diagrama foi montada nesta atualização (senão some).</summary>
    bool diagramaNaJanela;
    string assinaturaDiagrama = "";
    VersoesDoDiagrama? versoesNaJanela;
    /// <summary>A sessão (o relatório aberto) de que as versões são: outro relatório com o mesmo grupo começa do original.</summary>
    SessaoEdicao? sessaoDasVersoes;
    /// <summary>A prévia: a WebView2 (criada na primeira vez, fechada quando a janela sai do diagrama), a imagem da análise e o aviso.</summary>
    WebView2? previaWeb;
    Task<CoreWebView2?>? criandoPreviaWeb;
    Grid? previaHost;
    Image? previaImagem;
    TextBlock? previaAviso, previaLegenda;
    Button? ampliarPrevia, remodelarDiagrama, validarVersao;
    TextBox? pedidoDoDiagrama;
    TextBlock? motivoSemRemodelar;
    PainelQuebra? versoesDoPainel;
    StackPanel? textosDoDesenho;
    /// <summary>O estado que a prévia mostra (histórico, versão): só redesenha quando muda.</summary>
    string chavePrevia = "";
    /// <summary>A página da prévia (SVG + CSS do modelo) ou o caminho da imagem da análise; null = sem desenho.</summary>
    string? paginaDaPrevia, imagemDaPrevia;
    /// <summary>Por que "Remodelar" está desligado mesmo editável (imagem da análise, vista pendente); null = pode remodelar.</summary>
    string? semRemodelar;

    // ---------- acessores do roteiro ----------
    internal bool DiagramaNaJanela => R.PropDiagrama.Visibility == Visibility.Visible;
    internal VersoesDoDiagrama? VersoesDaJanela => versoesNaJanela;
    internal TextBox? PedidoDoDiagrama => pedidoDoDiagrama;
    internal string? PaginaDaPrevia => paginaDaPrevia;
    internal bool RemodelarHabilitado => remodelarDiagrama?.IsEnabled == true;
    internal string RodapeDaJanela => R.JanelaGrupoEstado.Text;

    const string AguardandoPrevia = "Aguarde: a prévia desta vista está sendo desenhada.";

    static string TituloDaVista(string vista) => vista == Diagrama.VistaPlanta ? "Situação do lote" : "Volumetria da edificação";

    /// <summary>Monta (ou atualiza no lugar) a janela do diagrama de <paramref name="linha"/>; devolve a vaga dos "Textos do desenho".</summary>
    StackPanel MontarDiagramaNaJanela(Projeto p, string linha, string vista, bool editavel)
    {
        diagramaNaJanela = true;
        // Outro grupo na janela: as pendências do anterior já foram resolvidas por quem trocou a seleção (como em MontarCampos).
        if (grupoNaJanela != linha || versoesNaJanela?.Vista != vista || !ReferenceEquals(sessaoDasVersoes, sessao))
        {
            pendentes.Limpar();
            grupoNaJanela = linha;
            versoesNaJanela = new VersoesDoDiagrama(vista);
            sessaoDasVersoes = sessao;
            chavePrevia = "";
            // Revisão 5.2.1 (M4): nada da vista anterior vale até a prévia nova chegar (a prévia é calculada em segundo plano):
            // "Ampliar" e "Remodelar" ficam desligados e o desenho antigo some.
            paginaDaPrevia = imagemDaPrevia = null;
            semRemodelar = AguardandoPrevia;
            if (previaWeb is not null) previaWeb.Visibility = Visibility.Collapsed;
            if (previaImagem is not null) { previaImagem.Source = null; previaImagem.Visibility = Visibility.Collapsed; }
            if (ampliarPrevia is not null) ampliarPrevia.IsEnabled = false;
        }
        R.PropId.Text = "DIAGRAMA DOS ÍNDICES · " + (vista == Diagrama.VistaPlanta ? "VISTA SUPERIOR" : "VOLUMETRIA");
        R.PropTitulo.Text = TituloDaVista(vista);
        // Faixa: o desenho não tem situação; os índices são julgados nas chamadas da vista.
        R.JanelaGrupoFaixaSituacao.Visibility = Visibility.Visible;
        R.PropSituacao.Visibility = Visibility.Collapsed;
        R.PropSituacaoOriginal.Visibility = Visibility.Visible;
        R.PropSituacaoOriginal.Text = VersoesDoDiagrama.TextoDaFaixa(VersoesDoDiagrama.ChamadasDaVista(p, vista));
        R.JanelaGrupoIaDoGrupo.Visibility = Visibility.Collapsed;   // o "Remodelar" faz o papel da IA aqui
        MostrarRefazerVistasNaJanela();   // 2026-11-30: o agente gráfico da análise desenha de novo as duas vistas
        var assinatura = linha + "|" + editavel;
        if (assinatura != assinaturaDiagrama || textosDoDesenho is null)
        {
            assinaturaDiagrama = assinatura;
            assinaturaCampos = "";   // as caixas dos textos vão para a vaga nova
            MontarEstruturaDoDiagrama(vista);
        }
        R.PropDiagrama.Visibility = Visibility.Visible;
        AtualizarPreviaDoDiagrama();
        AtualizarVersoesNaJanela();
        return textosDoDesenho!;
    }

    /// <summary>A janela saiu do diagrama: a seção some, a prévia é fechada e as versões ficam para trás (as pendências já foram resolvidas
    /// por quem trocou de grupo).</summary>
    void LimparDiagrama()
    {
        R.PropDiagrama.Visibility = Visibility.Collapsed;
        R.PropSituacao.Visibility = Visibility.Visible;
        if (assinaturaDiagrama.Length == 0 && versoesNaJanela is null) return;
        assinaturaDiagrama = chavePrevia = "";
        versoesNaJanela = null;
        sessaoDasVersoes = null;
        FecharPreviaWeb();
        R.PropDiagrama.Children.Clear();
        previaHost = null;
        previaImagem = null;
        previaAviso = previaLegenda = motivoSemRemodelar = null;
        ampliarPrevia = remodelarDiagrama = validarVersao = null;
        pedidoDoDiagrama = null;
        versoesDoPainel = null;
        textosDoDesenho = null;
        paginaDaPrevia = imagemDaPrevia = semRemodelar = null;
    }

    void FecharPreviaWeb()
    {
        if (previaWeb is { } web)
        {
            (web.Parent as Panel)?.Children.Remove(web);
            web.Close();
        }
        previaWeb = null;
        criandoPreviaWeb = null;
    }

    static Style EstiloDoDiagrama(string chave) => (Style)Application.Current.Resources[chave];

    void MontarEstruturaDoDiagrama(string vista)
    {
        var web = previaWeb;
        (web?.Parent as Panel)?.Children.Remove(web);
        R.PropDiagrama.Children.Clear();

        // Prévia: o desenho (WebView2, imagem ou aviso) e a legenda com "Ampliar".
        previaHost = new Grid { Height = 240, Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White), CornerRadius = new CornerRadius(4) };
        previaImagem = new Image { Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform, Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(previaImagem, "Desenho da análise");
        previaAviso = new TextBlock { Style = EstiloDoDiagrama("PmvniSecondaryTextStyle"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Visibility = Visibility.Collapsed };
        previaHost.Children.Add(previaImagem);
        previaHost.Children.Add(previaAviso);
        if (web is not null) previaHost.Children.Add(web);
        var legenda = new Grid { ColumnSpacing = 8 };
        legenda.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        legenda.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        legenda.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        legenda.Children.Add(new FontIcon { Glyph = Glifos.Figuras, Style = EstiloDoDiagrama("PmvniIconeAcaoSecundario"), VerticalAlignment = VerticalAlignment.Center });
        previaLegenda = new TextBlock { Style = EstiloDoDiagrama("PmvniJanelaOrientacao"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(previaLegenda, 1);
        legenda.Children.Add(previaLegenda);
        ampliarPrevia = new Button { Content = "Ampliar", VerticalAlignment = VerticalAlignment.Center, IsEnabled = paginaDaPrevia is not null || imagemDaPrevia is not null };
        IconeDeAcao.SetGlifo(ampliarPrevia, Glifos.AbrirEmOutraJanela);
        AutomationProperties.SetName(ampliarPrevia, "Ampliar a prévia do desenho");
        Dicas.Aplicar(ampliarPrevia, "Ampliar", "Mostra a prévia do desenho em tamanho maior.");
        ampliarPrevia.Click += async (_, _) => await AmpliarPreviaAsync();
        Grid.SetColumn(ampliarPrevia, 2);
        legenda.Children.Add(ampliarPrevia);
        var cartaoPrevia = new StackPanel { Spacing = 8 };
        cartaoPrevia.Children.Add(previaHost);
        cartaoPrevia.Children.Add(legenda);
        R.PropDiagrama.Children.Add(new Border { Style = EstiloDoDiagrama("PmvniJanelaLinha"), Child = cartaoPrevia });

        // Remodelar com a IA: o pedido, "Remodelar", o ✓ da versão escolhida, as sugestões e as versões.
        R.PropDiagrama.Children.Add(TituloDeSecao(Glifos.Ia, "Remodelar com a IA"));
        var corpo = new StackPanel { Spacing = 8 };
        var rotulo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        rotulo.Children.Add(new FontIcon { Glyph = Glifos.Ia, Style = EstiloDoDiagrama("PmvniIconeAcaoSecundario") });
        rotulo.Children.Add(new TextBlock { Text = "Pedido para a IA", Style = EstiloDoDiagrama("PmvniJanelaRotulo") });
        corpo.Children.Add(rotulo);
        var linhaPedido = new Grid { ColumnSpacing = 8 };
        linhaPedido.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        linhaPedido.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        linhaPedido.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pedidoDoDiagrama = new TextBox
        {
            TextWrapping = TextWrapping.Wrap, AcceptsReturn = false, MinHeight = 56,
            PlaceholderText = vista == Diagrama.VistaPlanta ? "Ex.: destacar a faixa de fundos sem cota" : "Ex.: marcar a altura total acima do acesso",
        };
        AutomationProperties.SetName(pedidoDoDiagrama, "Pedido para a IA remodelar o desenho");
        pedidoDoDiagrama.KeyDown += async (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            await RemodelarDiagramaAsync();
        };
        linhaPedido.Children.Add(pedidoDoDiagrama);
        remodelarDiagrama = new Button { Content = "Remodelar", Style = EstiloDoDiagrama("PmvniBotaoPrimarioStyle"), VerticalAlignment = VerticalAlignment.Top };
        IconeDeAcao.SetGlifo(remodelarDiagrama, Glifos.Ia);
        AutomationProperties.SetName(remodelarDiagrama, "Remodelar o desenho com a IA");
        remodelarDiagrama.Click += async (_, _) => await RemodelarDiagramaAsync();
        Grid.SetColumn(remodelarDiagrama, 1);
        linhaPedido.Children.Add(remodelarDiagrama);
        validarVersao = new Button { Style = EstiloDoDiagrama("PmvniJanelaBotaoIconeDestaque"),
            Content = new FontIcon { Glyph = Glifos.Validar, Style = EstiloDoDiagrama("PmvniIconeAcao") } };
        AutomationProperties.SetName(validarVersao, "Validar a versão escolhida");
        validarVersao.Click += async (_, _) => await ValidarVersaoDoDiagramaAsync();
        Grid.SetColumn(validarVersao, 2);
        linhaPedido.Children.Add(validarVersao);
        corpo.Children.Add(linhaPedido);
        corpo.Children.Add(LinhaDeCampo.Orientacao("Descreva o desenho que você quer. A IA refaz os textos com os dados do relatório e mostra a prévia; nada vai para o relatório até você validar."));
        motivoSemRemodelar = new TextBlock { Style = EstiloDoDiagrama("PmvniJanelaOrientacao"), Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCautionBrush"], Visibility = Visibility.Collapsed };
        corpo.Children.Add(motivoSemRemodelar);

        var sugestoes = new PainelQuebra { Espaco = 8, EspacoLinhas = 8 };
        sugestoes.Children.Add(new TextBlock { Text = "Sugestões:", Style = EstiloDoDiagrama("PmvniSecondaryTextStyle"), VerticalAlignment = VerticalAlignment.Center });
        foreach (var texto in VersoesDoDiagrama.Sugestoes(vista))
        {
            var b = new Button { Content = texto };
            AutomationProperties.SetName(b, "Sugestão: " + texto);
            Dicas.Aplicar(b, texto, "Põe esta sugestão no pedido; depois clique em Remodelar.");
            b.Click += (_, _) =>
            {
                if (pedidoDoDiagrama is not { } caixa) return;
                caixa.Text = texto;
                caixa.SelectionStart = caixa.Text.Length;
                caixa.Focus(FocusState.Programmatic);
            };
            sugestoes.Children.Add(b);
        }
        corpo.Children.Add(sugestoes);
        versoesDoPainel = new PainelQuebra { Espaco = 8, EspacoLinhas = 8 };
        corpo.Children.Add(versoesDoPainel);
        corpo.Children.Add(LinhaDeCampo.Orientacao("Cada remodelação vira uma versão. Clique numa versão para ver a prévia; o ✓ valida a versão escolhida."));
        R.PropDiagrama.Children.Add(new Border { Style = EstiloDoDiagrama("PmvniJanelaLinha"), Child = corpo });

        // Textos do desenho: as caixas de sempre (LinhaDeCampo), montadas por MontarCampos nesta vaga.
        R.PropDiagrama.Children.Add(TituloDeSecao(Glifos.Texto, "Textos do desenho"));
        textosDoDesenho = new StackPanel { Spacing = 8 };
        R.PropDiagrama.Children.Add(textosDoDesenho);
    }

    /// <summary>Os botões das versões, o ✓ e o "Remodelar" conforme a versão escolhida, a edição e a consulta em andamento.</summary>
    void AtualizarVersoesNaJanela()
    {
        if (versoesNaJanela is not { } v || versoesDoPainel is null || remodelarDiagrama is null || validarVersao is null) return;
        // Revisão 5.2.1 (M5): os botões só são refeitos quando as versões ou a escolhida mudam (a prévia que chega depois não os refaz);
        // refeitos, o foco do teclado volta ao botão da mesma versão.
        var assinatura = v.Todas.Count + "|" + v.Escolhida.Numero;
        if (versoesDoPainel.Tag as string != assinatura)
        {
            var focada = versoesDoPainel.Children.OfType<Button>().FirstOrDefault(TemFoco)?.Tag as int?;
            versoesDoPainel.Tag = assinatura;
            MontarBotoesDasVersoes(v);
            if (focada is { } n && versoesDoPainel.Children.OfType<Button>().FirstOrDefault(b => b.Tag as int? == n) is { } botao)
                botao.Focus(FocusState.Keyboard);
        }
        AtualizarEstadoDasVersoes(v);
    }

    void MontarBotoesDasVersoes(VersoesDoDiagrama v)
    {
        if (versoesDoPainel is null) return;
        versoesDoPainel.Children.Clear();
        versoesDoPainel.Children.Add(new TextBlock { Text = "Versões:", Style = EstiloDoDiagrama("PmvniSecondaryTextStyle"), VerticalAlignment = VerticalAlignment.Center });
        foreach (var versao in v.Todas)
        {
            var escolhida = ReferenceEquals(versao, v.Escolhida);
            var conteudo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (escolhida || versao.Original)
                conteudo.Children.Add(new FontIcon { Glyph = escolhida ? Glifos.Validar : Glifos.Recentes, FontSize = 16 });
            conteudo.Children.Add(new TextBlock { Text = versao.Nome });
            var b = new Button { Content = conteudo };
            if (escolhida) b.Style = EstiloDoDiagrama("PmvniBotaoTonalStyle");
            AutomationProperties.SetName(b, versao.Nome + (escolhida ? ", escolhida" : ""));
            Dicas.Aplicar(b, versao.Nome, "Mostra a prévia desta versão; o ✓ valida a versão escolhida.");
            var numero = versao.Numero;
            b.Tag = numero;
            b.Click += (_, _) => EscolherVersaoDoDiagrama(numero);
            versoesDoPainel.Children.Add(b);
        }
    }

    void AtualizarEstadoDasVersoes(VersoesDoDiagrama v)
    {
        if (remodelarDiagrama is null || validarVersao is null) return;
        var editavel = Editavel;
        remodelarDiagrama.IsEnabled = editavel && !ajustandoComIa && semRemodelar is null;
        Dicas.Aplicar(remodelarDiagrama, "Remodelar", v.Vista == VistasDoDiagrama.Volumetria ? "Escolha o perfil para reconstruir a volumetria pelas pranchas do projeto." : "Pede à IA uma versão nova do desenho, sem mudar o relatório.", "Enter",
            !editavel ? MotivoRevisaoIndisponivel() : ajustandoComIa ? "Já há uma consulta à IA em andamento." : semRemodelar);
        validarVersao.IsEnabled = editavel && v.Pendente && !ajustandoComIa;
        Dicas.Aplicar(validarVersao, "Validar", "Aplica a versão escolhida ao relatório. Um Desfazer volta o desenho anterior.", null,
            !editavel ? MotivoRevisaoIndisponivel() : !v.Pendente ? "Escolha uma versão remodelada para validar." : null);
        if (motivoSemRemodelar is not null)
        {
            motivoSemRemodelar.Text = semRemodelar ?? "";
            motivoSemRemodelar.Visibility = semRemodelar is null ? Visibility.Collapsed : Visibility.Visible;
        }
        AtualizarRodapeDaJanela();
    }

    /// <summary>Clicar numa versão: a prévia passa a ser dela; uma versão que não é a original fica não validada.</summary>
    internal void EscolherVersaoDoDiagrama(int numero)
    {
        if (versoesNaJanela is not { } v || numero < 1 || numero > v.Todas.Count) return;
        v.Escolher(numero);
        if (v.Pendente) pendentes.Digitado(VersoesDoDiagrama.Campo, "versão " + numero.ToString(System.Globalization.CultureInfo.InvariantCulture), "");
        else pendentes.Validado(VersoesDoDiagrama.Campo);
        AtualizarPreviaDoDiagrama();
        AtualizarVersoesNaJanela();
    }

    /// <summary>"Remodelar": manda o pedido à IA; a resposta válida vira uma versão nova (escolhida, com a prévia); nada é aplicado.</summary>
    internal async Task<bool> RemodelarDiagramaAsync()
    {
        if (versoesNaJanela is not { } versoes || pedidoDoDiagrama is not { } caixa || ajustandoComIa || !Editavel || semRemodelar is not null
            || sessao is not { Revisao.Projeto: { } p } s) return false;
        var pedido = caixa.Text.Trim();
        if (pedido.Length == 0)
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Remodelar com a IA", "Escreva no pedido o desenho que você quer (ou escolha uma sugestão).");
            caixa.Focus(FocusState.Programmatic);
            return false;
        }
        if (versoes.Vista == VistasDoDiagrama.Volumetria)
        {
            await RefazerAsync(Pmvni.Agentes.EtapaRefeita.Vistas, [], vista: versoes.Vista, instrucaoGrafica: pedido);
            return true;
        }
        var grupo = grupoNaJanela;
        var linhas = VersoesDoDiagrama.LinhasDaVista(p, versoes.Vista);
        string saida;
        IniciarEsperaIa();
        AtualizarVersoesNaJanela();   // "Remodelar" e o ✓ desligam durante a consulta
        try { saida = await PerguntarNaRevisaoAsync(IaRecalculoIndices.PromptDiagrama(pedido, linhas, versoes.Vista)); }
        catch (Exception e)
        {
            MostrarErroDaIa(e);
            return false;
        }
        finally { TerminarEsperaIa(); }
        // A janela pode ter mudado de grupo (ou o relatório fechado) durante a consulta: a resposta não vai para outro desenho.
        if (!ReferenceEquals(sessao, s) || grupoNaJanela != grupo || !ReferenceEquals(versoesNaJanela, versoes)) return false;
        return CriarVersaoDaResposta(saida, linhas, pedido);
    }

    /// <summary>A resposta da IA (lida e conferida) vira uma versão nova, escolhida. Resposta inválida ou vazia: nenhuma versão, aviso. A IA
    /// que manteve tudo: nenhuma versão, aviso. O roteiro usa com uma resposta fixa (a consulta em si não roda nele).</summary>
    internal bool CriarVersaoDaResposta(string saida, IReadOnlyDictionary<string, Dictionary<string, string>> linhas, string pedido)
    {
        if (versoesNaJanela is not { } versoes || sessao?.Revisao.Projeto is not { } p) return false;
        if (VersoesDoDiagrama.ComandosDaResposta(saida, p, linhas, versoes.Vista) is not { } comandos)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Remodelar com a IA",
                "A resposta da IA não trouxe um desenho válido para esta vista. Nenhuma versão foi criada; tente de novo ou reescreva o pedido.");
            return false;
        }
        if (comandos.Count == 0)
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Remodelar com a IA", "A IA manteve o desenho como está. Nenhuma versão foi criada.");
            return false;
        }
        var versao = versoes.Adicionar(VersoesDoDiagrama.RotuloDoPedido(pedido), comandos);
        pendentes.Digitado(VersoesDoDiagrama.Campo, "versão " + versao.Numero.ToString(System.Globalization.CultureInfo.InvariantCulture), "");
        AtualizarPreviaDoDiagrama();
        AtualizarVersoesNaJanela();
        MostrarMensagem(InfoBarSeverity.Success, "Remodelar com a IA", versao.Nome + " criada. Confira a prévia e valide no ✓; nada mudou no relatório.");
        return true;
    }

    /// <summary>O roteiro: as linhas que a IA receberia agora para a vista da janela.</summary>
    internal IReadOnlyDictionary<string, Dictionary<string, string>>? LinhasDoDiagramaNaJanela =>
        versoesNaJanela is { } v && sessao?.Revisao.Projeto is { } p ? VersoesDoDiagrama.LinhasDaVista(p, v.Vista) : null;

    /// <summary>O Lote da versão escolhida, montado sobre o projeto de agora; null sem versão pendente.</summary>
    Comando? ComandoDaVersaoPendente(Projeto p) =>
        versoesNaJanela is { Pendente: true } v ? VersoesDoDiagrama.Lote(v.Escolhida, p, v.Vista) : null;

    /// <summary>O ✓ da versão: aplica a escolhida num Lote (um Desfazer); as versões voltam a só ter o original.</summary>
    internal async Task<bool> ValidarVersaoDoDiagramaAsync()
    {
        if (versoesNaJanela is not { Pendente: true } v || !Editavel || ajustandoComIa || sessao is not { } s) return false;
        var nome = v.Escolhida.Nome;
        var aplicou = false;
        await TentarAsync(() => NaFilaAsync(async () =>
        {
            if (!ReferenceEquals(sessao, s) || !ReferenceEquals(versoesNaJanela, v) || ComandoDaVersaoPendente(s.Revisao.Projeto) is not { } lote) return;
            await AplicarAsync(lote);
            aplicou = ultimosErros.Count == 0;
        }));
        if (!aplicou) return false;
        v.Limpar();
        pendentes.Validado(VersoesDoDiagrama.Campo);
        chavePrevia = "";
        AtualizarPropriedades();
        MostrarMensagem(InfoBarSeverity.Success, "Remodelar com a IA", nome + " validada. Um Desfazer volta o desenho anterior.");
        return true;
    }

    /// <summary>"Descartar" na pergunta das edições não validadas: a escolha volta ao original (as versões ficam para consulta).</summary>
    void DescartarVersaoDoDiagrama()
    {
        versoesNaJanela?.Escolher(1);
        AtualizarPreviaDoDiagrama();
        AtualizarVersoesNaJanela();
    }

    /// <summary>A prévia em cálculo (o roteiro espera por ela antes de ler <see cref="PaginaDaPrevia"/>); concluída quando não há cálculo.</summary>
    Task previaEmCurso = Task.CompletedTask;
    internal Task PreviaDoDiagramaPronta => previaEmCurso;

    /// <summary>A prévia da versão escolhida: o projeto candidato (<see cref="SessaoRevisao.TestarNaCopia"/>) vira o dados.json da tela e o
    /// kit desenha a vista (<see cref="Diagrama.Previa"/>). Só redesenha quando o histórico ou a versão mudam. 5.2.1: a cópia do projeto e
    /// o Lote saem aqui, na thread da interface; o teste da versão, o dados.json e o SVG, fora dela (<see cref="Task.Run(Action)"/>); um
    /// resultado que chega depois de a janela mudar de grupo, de versão ou de relatório é ignorado. Nunca lança: roda também dentro de
    /// cliques síncronos, então um erro do kit ou do pacote vira o aviso da prévia (e vai para o registro de erros).</summary>
    void AtualizarPreviaDoDiagrama()
    {
        if (versoesNaJanela is not { } v || sessao is not { } s || previaHost is null || previaLegenda is null || previaAviso is null || previaImagem is null) return;
        var chave = s.Revisao.HistoricoCompleto.Count + "|" + v.Escolhida.Numero + "|" + v.Todas.Count;
        if (chave == chavePrevia) return;
        chavePrevia = chave;
        previaEmCurso = CalcularPreviaDoDiagramaAsync(s, v, chave, grupoNaJanela);
    }

    async Task CalcularPreviaDoDiagramaAsync(SessaoEdicao s, VersoesDoDiagrama v, string chave, string? grupo)
    {
        Diagrama.PreviaDaVista previa;
        string? pagina = null, imagem = null;
        try
        {
            // Na thread da interface: a cópia do projeto (a sessão pode mudar logo depois), o Lote da versão e o CSS do modelo.
            var copia = s.Revisao.Projeto.Clonar();
            var lote = v.Escolhida.Original ? null : VersoesDoDiagrama.Lote(v.Escolhida, copia, v.Vista);
            var vista = v.Vista;
            modelo ??= ModeloOficial.Carregar();
            var css = modelo.Css;
            (previa, var svg) = await Task.Run(() =>
            {
                var projeto = lote is null ? copia : SessaoRevisao.TestarNaCopia(copia, lote);
                var pv = Diagrama.Previa(Recompositor.DadosDaTela(projeto).Json, vista);
                return (pv, pv.Svg is { } desenho ? PaginaDaPreviaHtml(css, desenho) : null);
            });
            if (!PreviaAindaVale(s, v, chave, grupo)) return;
            imagem = previa.Imagem is { } rel ? CaminhoImagem.Resolver(s.Recompositor.PastaTrabalho, rel, true) : null;
            pagina = svg;
        }
        catch (Exception e)
        {
            if (!PreviaAindaVale(s, v, chave, grupo)) return;
            if (e is not (ComandoRecusadoException or MoldeErro or InvalidOperationException)) RegistroErros.Gravar("diagrama.previa", e);
            previa = new Diagrama.PreviaDaVista(null, null, "A prévia não pôde ser desenhada: " + e.Message);
        }
        try { MostrarPreviaDoDiagrama(v, previa, pagina, imagem); }
        catch (Exception e)
        {
            // A imagem da análise que não abre (ou outro erro da tela) vira o aviso, como antes.
            RegistroErros.Gravar("diagrama.previa", e);
            MostrarPreviaDoDiagrama(v, new Diagrama.PreviaDaVista(null, null, "A prévia não pôde ser desenhada: " + e.Message), null, null);
        }
    }

    /// <summary>O resultado ainda é da prévia que a janela mostra: o mesmo relatório, grupo, versões e estado (histórico, versão escolhida).</summary>
    bool PreviaAindaVale(SessaoEdicao s, VersoesDoDiagrama v, string chave, string? grupo) =>
        !fechada && ReferenceEquals(sessao, s) && ReferenceEquals(versoesNaJanela, v) && grupoNaJanela == grupo && chavePrevia == chave && previaHost is not null;

    void MostrarPreviaDoDiagrama(VersoesDoDiagrama v, Diagrama.PreviaDaVista previa, string? pagina, string? imagem)
    {
        if (previaLegenda is null || previaAviso is null || previaImagem is null) return;
        imagemDaPrevia = imagem;
        paginaDaPrevia = pagina;
        previaImagem.Source = imagem is { } caminho ? new BitmapImage(new Uri(caminho)) : null;
        var oQue = v.Vista == Diagrama.VistaPlanta ? "medidas e áreas" : "níveis e alturas";
        var daVersao = v.Escolhida.Original ? "Prévia" : "Prévia da versão " + v.Escolhida.Numero.ToString(System.Globalization.CultureInfo.InvariantCulture);
        semRemodelar = v.Vista == VistasDoDiagrama.Volumetria ? null : previa.Imagem is not null
            ? "O desenho desta vista é a imagem da análise: a remodelação só vale para o esquema."
            : previa.Pendente is not null ? "Esta vista não tem o esquema para remodelar." : null;
        previaLegenda.Text = previa.Imagem is not null ? "Desenho da análise (imagem) · sai assim no relatório"
            : previa.Pendente is not null ? "Sem desenho esquemático nesta vista"
            : daVersao + " · sem escala · " + oQue + " vêm sozinhos da tabela de índices";
        previaAviso.Text = previa.Pendente ?? (previa.Imagem is not null && imagemDaPrevia is null ? "A imagem da análise não foi encontrada no pacote." : "");
        previaAviso.Visibility = previaAviso.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        previaImagem.Visibility = imagemDaPrevia is null ? Visibility.Collapsed : Visibility.Visible;
        if (ampliarPrevia is not null) ampliarPrevia.IsEnabled = paginaDaPrevia is not null || imagemDaPrevia is not null;
        if (previaWeb is not null) previaWeb.Visibility = paginaDaPrevia is null ? Visibility.Collapsed : Visibility.Visible;
        if (paginaDaPrevia is { } html) _ = MostrarNaPreviaWebAsync(html);
        AtualizarVersoesNaJanela();   // "Remodelar" depende do que a prévia achou (imagem da análise, vista sem esquema)
    }

    /// <summary>A página da prévia: o SVG do kit com o CSS do modelo (as classes do desenho), ajustado à caixa. Sem estado: roda fora da
    /// thread da interface.</summary>
    static string PaginaDaPreviaHtml(string css, string svg)
    {
        return "<!doctype html><html><head><meta charset=\"utf-8\"><style>" + css + "</style><style>html,body{height:100%;margin:0;"
            + "background:#fff;overflow:hidden}body{padding:6px}svg.dg{width:100%;height:100%;max-height:none}</style></head><body>" + svg + "</body></html>";
    }

    async Task MostrarNaPreviaWebAsync(string pagina)
    {
        try
        {
            if (await GarantirPreviaWebAsync() is not { } core || paginaDaPrevia != pagina) return;
            core.NavigateToString(pagina);
        }
        catch (Exception e)
        {
            RegistroErros.Gravar("diagrama.previa", e);
            if (previaAviso is not null)
            {
                previaAviso.Text = "A prévia não abriu: " + e.Message;
                previaAviso.Visibility = Visibility.Visible;
            }
        }
    }

    Task<CoreWebView2?> GarantirPreviaWebAsync()
    {
        if (previaWeb?.CoreWebView2 is { } pronto) return Task.FromResult<CoreWebView2?>(pronto);
        if (criandoPreviaWeb is { IsCompleted: false } emCurso) return emCurso;
        return criandoPreviaWeb = CriarPreviaWebAsync();
    }

    /// <summary>Uma WebView2 pequena e só local (nada de navegar, scripts, menus ou ferramentas), no mesmo ambiente da tela.</summary>
    async Task<CoreWebView2?> CriarPreviaWebAsync()
    {
        var ambiente = R.Navegador.CoreWebView2?.Environment ?? await ambienteDaTela.Task.WaitAsync(TimeSpan.FromSeconds(60));
        if (previaHost is not { } host) return null;
        var web = new WebView2 { DefaultBackgroundColor = Microsoft.UI.Colors.White, IsTabStop = false };
        AutomationProperties.SetName(web, "Prévia do desenho");
        host.Children.Add(web);
        try { await web.EnsureCoreWebView2Async(ambiente, FabricaWebView2.OpcoesController(ambiente)); }
        catch { host.Children.Remove(web); web.Close(); throw; }
        // A janela saiu do diagrama durante a criação: a WebView2 nova não fica órfã.
        if (!ReferenceEquals(previaHost, host)) { host.Children.Remove(web); web.Close(); return null; }
        previaWeb = web;
        ConfigurarWebSoLocal(web.CoreWebView2!);
        return web.CoreWebView2;
    }

    static void ConfigurarWebSoLocal(CoreWebView2 core)
    {
        var cfg = core.Settings;
        cfg.AreDefaultContextMenusEnabled = false;
        cfg.AreDevToolsEnabled = false;
        cfg.IsStatusBarEnabled = false;
        cfg.IsZoomControlEnabled = false;
        cfg.AreBrowserAcceleratorKeysEnabled = false;
        cfg.IsScriptEnabled = false;
        cfg.AreHostObjectsAllowed = false;
        core.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith("data:", StringComparison.Ordinal) && !e.Uri.StartsWith("about:", StringComparison.Ordinal)) e.Cancel = true;
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
    }

    /// <summary>"Ampliar": a mesma prévia num diálogo grande.</summary>
    async Task AmpliarPreviaAsync()
    {
        if (paginaDaPrevia is null && imagemDaPrevia is null) return;
        var titulo = versoesNaJanela is { } v ? TituloDaVista(v.Vista) + (v.Escolhida.Original ? "" : " · " + v.Escolhida.Nome) : "Prévia do desenho";
        var area = new Grid { Width = 880, Height = 560, Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White) };
        WebView2? web = null;
        if (imagemDaPrevia is { } caminho)
        {
            var img = new Image { Source = new BitmapImage(new Uri(caminho)), Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform };
            AutomationProperties.SetName(img, "Desenho da análise ampliado");
            area.Children.Add(img);
        }
        else
        {
            web = new WebView2 { DefaultBackgroundColor = Microsoft.UI.Colors.White };
            AutomationProperties.SetName(web, "Prévia do desenho ampliada");
            area.Children.Add(web);
        }
        var d = new ContentDialog { XamlRoot = Raiz.XamlRoot, Title = titulo, Content = area, CloseButtonText = "Fechar" };
        d.Resources["ContentDialogMaxWidth"] = 960.0;
        d.Resources["ContentDialogMaxHeight"] = 760.0;
        var pagina = paginaDaPrevia;
        d.Opened += async (_, _) =>
        {
            if (web is null || pagina is null) return;
            try
            {
                var ambiente = R.Navegador.CoreWebView2?.Environment ?? await ambienteDaTela.Task.WaitAsync(TimeSpan.FromSeconds(60));
                await web.EnsureCoreWebView2Async(ambiente, FabricaWebView2.OpcoesController(ambiente));
                ConfigurarWebSoLocal(web.CoreWebView2!);
                web.CoreWebView2!.NavigateToString(pagina);
            }
            catch (Exception e) { RegistroErros.Gravar("diagrama.ampliar", e); }
        };
        try { await d.ShowAsync(); }
        catch (Exception e) { RegistroErros.Gravar("diagrama.ampliar", e); }   // outro diálogo aberto: o clique não derruba o editor
        finally { web?.Close(); }
    }
}
