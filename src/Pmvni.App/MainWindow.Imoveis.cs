using System.Globalization;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Pmvni.Composicao.Web;
using Pmvni.Imoveis;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Módulo Imóveis (2026-11-16): a base QGIS da pasta escolhida em Ajustes › Pastas e fontes de dados é lida uma vez, fora da thread da
/// janela (cadastro SQLite e camadas), e fica na memória até mudar uma fonte, a pasta ou o usuário pedir "Ler a base de novo". A pesquisa é em memória;
/// "Abrir relatório" monta a análise territorial e o relatório HTML, mostrado no WebView2 da página (o mesmo ambiente InPrivate do app),
/// com Salvar PDF e Imprimir. O Visualizador QGIS (mapa navegável, 2026-11-28) fica em MainWindow.Visor.cs. Nada é gravado na pasta QGIS.</summary>
public sealed partial class MainWindow
{
    PaginaImoveis I => PaginaDeImoveis;
    BaseQgis? baseImoveis;
    string? pastaDaBaseImoveis;
    Task<BaseQgis?>? carregandoBase;
    CancellationTokenSource? cancelarBase;
    CancellationTokenSource? cancelarPesquisa;
    Consulta? consultaImoveis;
    PaginaResultado? resultadoImoveis;
    string? relatorioAberto;     // inscrição do relatório à vista (null = pesquisa)
    RegistroCadastro? registroAberto;
    FichaLote? fichaDoRelatorio;
    bool cotasImoveis = true;    // cotas do lote no mapa (botão Cotas do relatório; só na sessão)
    const string OrigemRelatorioImoveis = "https://relatorio-imoveis.pmvni.invalid/";
    (string Url, byte[] Html)? paginaRelatorioImoveis;
    WebView2? leitorImoveis;
    Task<CoreWebView2>? criandoLeitorImoveis;   // 2026-11-28: um leitor só, mesmo com dois pedidos durante a criação
    int pedidoRelatorioImoveis;                 // descarta o relatório atrasado (Cotas, Voltar ou outro imóvel no meio)
    ulong? navegacaoRelatorioImoveis;
    bool relatorioImoveisPronto;
    CancellationTokenSource? consultaRelatorioImoveis;
    Func<bool, string>? redesenhoImoveis; // somente o relatório aberto, com a base e o BCI que o originaram
    bool relatorioSemBci;
    bool gravandoPdfImoveis;
    CoreWebView2? CoreImoveis => leitorImoveis?.CoreWebView2;

    // Larguras das colunas da tabela de resultados (as mesmas no cabeçalho e nas linhas).
    // 2026-12-04: Ações com 364 (os três botões somam ~350; os 430 de antes tiravam ~70 px de Contribuinte, Endereço e Bairro) e
    // largura mínima nas colunas de texto, para a 1280 px o nome e o bairro não ficarem reduzidos a poucas letras.
    static readonly GridLength[] ColunasImoveis =
    [
        new(122), new(2, GridUnitType.Star), new(3, GridUnitType.Star), new(1.3, GridUnitType.Star), new(68), new(124), new(364),
    ];
    static readonly double[] MinimosImoveis = [0, 110, 150, 72, 0, 0, 0];
    static readonly string[] TitulosImoveis = ["Inscrição municipal", "Contribuinte", "Endereço", "Bairro", "Situação", "Vínculo com o mapa", "Ações"];

    void IniciarImoveis()
    {
        foreach (var c in TextosConsulta.Condicoes) I.CaixaCondicao.Items.Add(new ComboBoxItem { Content = TextosConsulta.Rotulo(c), Tag = c });
        I.CaixaCondicao.SelectedIndex = 0;
        MontarLinha(I.CabecalhoTabela, TitulosImoveis.Select(t =>
        {
            var rotulo = new TextBlock
            {
                Text = t, Style = (Style)Application.Current.Resources["PmvniPainelRotulo"],
                TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis,
            };
            ToolTipService.SetToolTip(rotulo, t);
            return (FrameworkElement)rotulo;
        }).ToArray());
        I.BotaoLimparPesquisa.Click += (_, _) => LimparPesquisaImoveis();
        I.BotaoPesquisar.Click += async (_, _) => await PesquisarImoveisAsync(1);
        I.CaixaValor.KeyDown += async (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            await PesquisarImoveisAsync(1);
        };
        I.CaixaValor.TextChanged += (_, _) => AtualizarDicaDeteccao();
        I.CaixaParametro.SelectionChanged += (_, _) => AtualizarDicaDeteccao();
        I.BotaoAnterior.Click += async (_, _) => { if (consultaImoveis is { } c) await PesquisarImoveisAsync(c.Pagina - 1, c); };
        I.BotaoProxima.Click += async (_, _) => { if (consultaImoveis is { } c) await PesquisarImoveisAsync(c.Pagina + 1, c); };
        I.BotaoConfigurar.Click += async (_, _) => await ConfigurarPastaQgisAsync();
        I.BotaoConfigurarVazio.Click += async (_, _) => await ConfigurarPastaQgisAsync();
        I.BotaoVoltar.Click += (_, _) => VoltarAPesquisaDeImoveis();
        I.BotaoPdf.Click += async (_, _) => await SalvarPdfDoImovelAsync();
        I.BotaoImprimir.Click += (_, _) => ImprimirRelatorioImovel();
        IniciarVisor();
        I.TentarRelatorio.Click += async (_, _) =>
            await AbrirRelatorioDoImovelAsync(registroAberto, fichaDoRelatorio, somenteTerritorial: relatorioSemBci);
        I.SomenteTerritorial.Click += async (_, _) =>
            await AbrirRelatorioDoImovelAsync(registroAberto, fichaDoRelatorio, somenteTerritorial: true);
        I.BotaoCotas.Click += async (_, _) =>
        {
            cotasImoveis = I.BotaoCotas.IsChecked == true; // vale para os próximos relatórios, até fechar o app
            if (registroAberto is not null || fichaDoRelatorio is not null)
                await AbrirRelatorioDoImovelAsync(registroAberto, fichaDoRelatorio, relatorioSemBci, redesenhar: true);
        };

        manipuladores[ComandosApp.ImoveisConfigurar] = ConfigurarPastaQgisAsync;
        manipuladores[ComandosApp.ImoveisRecarregar] = () => { InvalidarBaseImoveis(); return EntrarEmImoveisAsync(); };
        manipuladores[ComandosApp.ImoveisVoltar] = () => { VoltarAPesquisaDeImoveis(); return Task.CompletedTask; };
        manipuladores[ComandosApp.ImoveisSalvarPdf] = SalvarPdfDoImovelAsync;
        manipuladores[ComandosApp.ImoveisDemarcar] = () =>
        {
            if (PodeDemarcarTerreno)
            {
                CoreVisor?.PostWebMessageAsJson("""{"tipo":"demarcarTerreno"}""");
                webVisor?.Focus(FocusState.Programmatic);
            }
            return Task.CompletedTask;
        };
        manipuladores[ComandosApp.ImoveisImprimir] = () => { ImprimirRelatorioImovel(); return Task.CompletedTask; };

        // Ajustes › Pastas e fontes de dados
        var a = PaginaDeAjustes;
        a.BotaoEscolherQgisRede.Click += async (_, _) => await EscolherOrigemAsync(qgis: true, rede: true);
        a.BotaoEscolherQgisAlternativa.Click += async (_, _) => await EscolherOrigemAsync(qgis: true, rede: false);
        a.BotaoEscolherAlfrescoRede.Click += async (_, _) => await EscolherOrigemAsync(qgis: false, rede: true);
        a.BotaoEscolherAlfrescoAlternativa.Click += async (_, _) => await EscolherOrigemAsync(qgis: false, rede: false);
        a.BotaoVerificarQgis.Click += async (_, _) => await ConferirOrigemAsync(true);
        a.BotaoVerificarAlfresco.Click += async (_, _) => await ConferirOrigemAsync(false);
        a.BotaoAbrirQgis.Click += async (_, _) => await ConferirOrigemAsync(true, abrir: true);
        a.BotaoAbrirAlfresco.Click += async (_, _) => await ConferirOrigemAsync(false, abrir: true);
        AtualizarAjustesDasBases();
        AtualizarDicasDaPaginacaoDeImoveis(null);
    }

    static void MontarLinha(Grid g, FrameworkElement[] celulas)
    {
        g.ColumnDefinitions.Clear();
        g.Children.Clear();
        for (var i = 0; i < ColunasImoveis.Length; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = ColunasImoveis[i], MinWidth = MinimosImoveis[i] });
            if (i >= celulas.Length) continue;
            celulas[i].VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(celulas[i], i);
            g.Children.Add(celulas[i]);
        }
    }

    // ---------- entrar, carregar ----------

    /// <summary>Ao abrir o módulo: sem pasta, a tela pede a configuração; com pasta, a base é lida (uma vez) em segundo plano.</summary>
    async Task EntrarEmImoveisAsync()
    {
        AtualizarComandosDeImoveis();
        var pasta = await PastaQgisEmUsoAsync();
        if (fechada) return;
        I.TextoPasta.Text = string.IsNullOrWhiteSpace(pasta) ? "A base QGIS está indisponível." : "Fonte de dados: pasta QGIS configurada";
        ToolTipService.SetToolTip(I.TextoPasta, pasta);
        if (string.IsNullOrWhiteSpace(pasta))
        {
            const string aviso = "Confira a pasta prioritária e a alternativa em Ajustes › Pastas e fontes de dados.";
            MostrarVazioImoveis(aviso, configurar: true);
            if (VisorAtivo) MostrarVazioVisor(aviso, false);
            return;
        }
        var anterior = baseImoveis;
        var lida = await CarregarBaseAsync(pasta);
        if (fechada || !string.Equals(pastaDaBaseImoveis, pasta, StringComparison.OrdinalIgnoreCase)) return;
        if (lida is null)
        {
            if (VisorAtivo && relatorioAberto is null && carregandoBase is null)
                MostrarVazioVisor("A base QGIS não pôde ser lida. Confira a pasta em Ajustes e use Ler a base de novo.", false);
            return;
        }
        if (!ReferenceEquals(lida, baseImoveis)) return;
        if (ReferenceEquals(anterior, lida)) MostrarResultadosOuVazio(); // uma base nova já atualizou a página
        if (VisorAtivo && relatorioAberto is null) await MostrarVistaDeImoveisAsync(lida);
    }

    /// <summary>A pasta QGIS da base já lida; só sonda a rede (até 3 s por pasta) quando ainda não há base. 2026-12-03: antes a pasta era
    /// resolvida a cada pesquisa, página e clique, e uma queda da rede relia a base inteira e fechava o relatório aberto, embora a base
    /// em memória servisse. Trocar de pasta continua valendo por "Ler a base de novo" e pelos Ajustes, que invalidam a base.</summary>
    async Task<string?> PastaQgisEmUsoAsync()
    {
        // Uma troca de origem enquanto a rede responde invalida também a sondagem anterior.
        while (!fechada)
        {
            if (baseImoveis is not null && pastaDaBaseImoveis is { } emUso) return emUso;
            var origens = ajustes.PastasQgis;
            var caminho = await ajustes.ResolverPastaQgisAsync();
            if (fechada) return null;
            if (origens == ajustes.PastasQgis) return baseImoveis is null ? caminho : pastaDaBaseImoveis ?? caminho;
        }
        return null;
    }

    Task<BaseQgis?> CarregarBaseAsync(string pasta)
    {
        if (!string.Equals(pastaDaBaseImoveis, pasta, StringComparison.OrdinalIgnoreCase))
        {
            if (pastaDaBaseImoveis is not null) InvalidarBaseImoveis();
            pastaDaBaseImoveis = pasta;
        }
        if (carregandoBase is { IsCompleted: false } emCurso) return emCurso;
        var origem = cancelarBase = new CancellationTokenSource();
        var ct = origem.Token;
        // Uma conferência de metadados não deve apagar a página nem interromper a pesquisa atual.
        if (baseImoveis is null)
        {
            I.TextoProgresso.Text = "Lendo a base QGIS…";
            I.Progresso.Visibility = Visibility.Visible;
            I.Aviso.IsOpen = false;
            MostrarVazioImoveis("Lendo a base QGIS…", configurar: false);
        }
        var progresso = new Progress<string>(t =>
        {
            if (!fechada && ReferenceEquals(cancelarBase, origem) && baseImoveis is null) I.TextoProgresso.Text = t;
        });
        return carregandoBase = CarregarAsync();

        async Task<BaseQgis?> CarregarAsync()
        {
            try
            {
                var b = await Task.Run(() => CacheBaseQgis.Sessao.Obter(pasta, progresso, ct), ct);
                if (ct.IsCancellationRequested || fechada) return null;
                if (ReferenceEquals(baseImoveis, b)) return b;
                if (baseImoveis is not null) LimparSelecoesDaBase();
                baseImoveis = b;
                PreencherParametros(b);
                var faltam = b.Inventario.Faltando.Select(FontesQgis.Rotulo).ToList();
                I.TextoContagem.Text = ContagemInicialImoveis(b);
                if (faltam.Count > 0) MostrarAvisoImoveis(InfoBarSeverity.Warning, "Camadas que não estão na pasta", string.Join(", ", faltam) + ". O relatório indica o que não foi consultado.");
                MostrarResultadosOuVazio();
                return b;
            }
            catch (OperationCanceledException) { return null; }
            catch (Exception e)
            {
                if (ct.IsCancellationRequested || fechada) return null;
                RegistroErros.Gravar("imoveis.carregar", e);
                MostrarAvisoImoveis(InfoBarSeverity.Error, "A base QGIS não abriu", e.Message + " Confira a pasta em Ajustes › Pastas e fontes de dados e use Ler a base de novo.");
                MostrarVazioImoveis("A base QGIS não pôde ser lida.", configurar: true);
                I.TextoContagem.Text = "";
                return null;
            }
            finally
            {
                if (ReferenceEquals(cancelarBase, origem))
                {
                    cancelarBase = null;
                    carregandoBase = null;
                    if (!fechada && cancelarPesquisa is null) I.Progresso.Visibility = Visibility.Collapsed;
                }
                origem.Dispose();
                AtualizarComandosDeImoveis();
            }
        }
    }

    void PreencherParametros(BaseQgis b)
    {
        var anterior = (I.CaixaParametro.SelectedItem as ComboBoxItem)?.Tag as string;
        I.CaixaParametro.Items.Clear();
        // "Detectar automaticamente" é a primeira opção e o padrão (2026-11-17); as colunas da base vêm depois, como antes.
        I.CaixaParametro.Items.Add(new ComboBoxItem { Content = DeteccaoPesquisa.RotuloAutomatico, Tag = DeteccaoPesquisa.Automatico });
        foreach (var c in b.Cadastro.Campos) I.CaixaParametro.Items.Add(new ComboBoxItem { Content = c.Rotulo, Tag = c.Id });
        var alvo = I.CaixaParametro.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == (anterior ?? DeteccaoPesquisa.Automatico));
        I.CaixaParametro.SelectedItem = alvo ?? I.CaixaParametro.Items.FirstOrDefault();
        bairrosImoveis = b.Cadastro.Registros.Select(r => r.Bairro).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        loteamentosImoveis = b.Cadastro.Registros.Select(r => r.Campo("loteamento") ?? "").Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        AtualizarDicaDeteccao();
    }

    List<string> bairrosImoveis = [], loteamentosImoveis = [];

    bool DetectandoImoveis => (I.CaixaParametro.SelectedItem as ComboBoxItem)?.Tag as string == DeteccaoPesquisa.Automatico;

    /// <summary>Com "Detectar automaticamente": mostra, enquanto o usuário digita, o campo que a pesquisa vai usar.</summary>
    void AtualizarDicaDeteccao()
    {
        var valor = I.CaixaValor.Text;
        if (!DetectandoImoveis || baseImoveis is not { } b || string.IsNullOrWhiteSpace(valor)) { I.PainelDeteccao.Visibility = Visibility.Collapsed; return; }
        I.TextoDeteccao.Text = DeteccaoPesquisa.Detectar(valor, b.Cadastro.Campos, bairrosImoveis, loteamentosImoveis).Descricao;
        I.PainelDeteccao.Visibility = Visibility.Visible;
    }

    /// <summary>A pasta mudou (ou "Ler a base de novo"): cancela leitura e pesquisa em curso e esquece a base, a consulta e os resultados.</summary>
    void InvalidarBaseImoveis()
    {
        geracaoPesquisaImoveis++;
        CacheBaseQgis.Sessao.Invalidar();
        cancelarBase?.Cancel();
        cancelarBase = null;
        carregandoBase = null;
        // 2026-11-28: a leitura cancelada não esconde o progresso (ela já não é a atual): sai aqui, com o "Lendo a base QGIS…".
        I.Progresso.Visibility = Visibility.Collapsed;
        baseImoveis = null;
        pastaDaBaseImoveis = null;
        I.CaixaParametro.Items.Clear();
        LimparSelecoesDaBase();
        MostrarResultadosOuVazio();
        AtualizarComandosDeImoveis();
    }

    // Os índices do visor e as linhas da pesquisa só identificam imóveis na base que os produziu.
    void LimparSelecoesDaBase()
    {
        cancelarPesquisa?.Cancel();
        consultaImoveis = null;
        resultadoImoveis = null;
        I.ListaResultados.Items.Clear();
        I.TextoPaginacao.Text = "";
        I.ResumoVinculos.Visibility = Visibility.Collapsed;
        I.BotaoAnterior.IsEnabled = I.BotaoProxima.IsEnabled = false;
        AtualizarDicasDaPaginacaoDeImoveis(null);
        InvalidarVisor();
        VoltarAPesquisaDeImoveis();
    }

    // ---------- pesquisa ----------

    static string ContagemInicialImoveis(BaseQgis b) =>
        b.Inventario.BaseCadastral is null ? "Cadastro imobiliário indisponível. O Visualizador QGIS permite demarcar terrenos no mapa." :
        $"{b.Cadastro.Registros.Count.ToString("N0", CultureInfo.GetCultureInfo("pt-BR"))} imóveis vigentes no cadastro. Escolha o parâmetro, a condição, digite o valor e tecle Enter.";

    int geracaoPesquisaImoveis;

    void LimparPesquisaImoveis()
    {
        geracaoPesquisaImoveis++;
        cancelarPesquisa?.Cancel();
        I.CaixaValor.Text = "";
        if (I.CaixaParametro.Items.Count > 0) I.CaixaParametro.SelectedIndex = 0;
        I.CaixaCondicao.SelectedIndex = 0;
        consultaImoveis = null;
        resultadoImoveis = null;
        I.ListaResultados.Items.Clear();
        I.TextoPaginacao.Text = "";
        I.ResumoVinculos.Visibility = Visibility.Collapsed;
        I.BotaoAnterior.IsEnabled = I.BotaoProxima.IsEnabled = false;
        AtualizarDicasDaPaginacaoDeImoveis(null);
        I.Aviso.IsOpen = false;
        if (baseImoveis is { } b)
        {
            I.TextoContagem.Text = ContagemInicialImoveis(b);
            MostrarResultadosOuVazio();
        }
        I.CaixaValor.Focus(FocusState.Programmatic);
    }

    async Task PesquisarImoveisAsync(int pagina, Consulta? repetir = null)
    {
        var geracao = ++geracaoPesquisaImoveis;
        var pasta = await PastaQgisEmUsoAsync();
        if (geracao != geracaoPesquisaImoveis || fechada) return;
        if (pasta is null) { await ConfigurarPastaQgisAsync(); return; }
        var b = await CarregarBaseAsync(pasta);
        if (b is null || geracao != geracaoPesquisaImoveis || fechada) return;
        // Anterior/Próxima repetem a consulta FEITA; o que estiver digitado nas caixas sem pesquisar não entra.
        var campo = repetir?.CampoId;
        var condicao = repetir?.Condicao ?? default;
        var valor = repetir?.Valor ?? I.CaixaValor.Text;
        if (repetir is null)
        {
            if ((I.CaixaParametro.SelectedItem as ComboBoxItem)?.Tag is not string c || (I.CaixaCondicao.SelectedItem as ComboBoxItem)?.Tag is not Condicao k) return;
            (campo, condicao) = (c, k);
        }
        if (string.IsNullOrWhiteSpace(valor))
        {
            MostrarAvisoImoveis(InfoBarSeverity.Informational, "Digite um valor", "A pesquisa não lista o cadastro inteiro: digite o que procurar.");
            I.CaixaValor.Focus(FocusState.Programmatic);
            return;
        }
        I.Aviso.IsOpen = false;
        cancelarPesquisa?.Cancel();
        var cts = cancelarPesquisa = new CancellationTokenSource();
        var consulta = new Consulta(campo!, condicao, valor.Trim(), Math.Max(1, pagina), 50);
        I.TextoProgresso.Text = "Pesquisando…";
        I.Progresso.Visibility = Visibility.Visible;
        try
        {
            var (r, selos) = await Task.Run(() =>
            {
                var p = Pesquisa.Aplicar(b.Cadastro.Registros, b.Cadastro.Campos, consulta, cts.Token);
                return (p, p.Itens.Select(i => TextosConsulta.Selo(i, b.VinculoRapido(i),
                    b.Cadastro.Sucessoras(i.InscricaoMunicipal).Select(s => s.InscricaoMunicipal).FirstOrDefault())).ToList());
            }, cts.Token);
            if (cts.IsCancellationRequested || fechada || geracao != geracaoPesquisaImoveis) return;
            consultaImoveis = consulta;
            resultadoImoveis = r;
            MostrarResultados(r, selos);
            if (r.Deteccao is { } dt) { I.TextoDeteccao.Text = dt; I.PainelDeteccao.Visibility = Visibility.Visible; }
        }
        catch (OperationCanceledException) { }
        catch (ArgumentException e) { MostrarAvisoImoveis(InfoBarSeverity.Warning, "Pesquisa não feita", e.Message); }
        finally
        {
            if (ReferenceEquals(cancelarPesquisa, cts))
            {
                cancelarPesquisa = null;
                if (!fechada) I.Progresso.Visibility = Visibility.Collapsed;
            }
            cts.Dispose();
        }
    }

    /// <summary>Pesquisa uma inscrição (a que substituiu uma inscrição baixada): Inscrição municipal, Igual.</summary>
    async Task PesquisarInscricaoAsync(string inscricao)
    {
        if (I.CaixaParametro.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == "inscricao_municipal") is { } campo) I.CaixaParametro.SelectedItem = campo;
        if (I.CaixaCondicao.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag is Condicao.Igual) is { } igual) I.CaixaCondicao.SelectedItem = igual;
        I.CaixaValor.Text = inscricao;
        await PesquisarImoveisAsync(1);
    }

    void MostrarResultados(PaginaResultado r, IReadOnlyList<SeloVinculo> selos)
    {
        // O resumo e a linha acompanham a troca de tema mesmo com a pesquisa já aberta.
        static Style EstiloVinculo(TomVinculo tom) => (Style)Application.Current.Resources[tom switch
        {
            TomVinculo.Sucesso => "PmvniSeloStatusSucessoStyle",
            TomVinculo.Neutro => "PmvniSeloStatusNeutroStyle",
            TomVinculo.Erro => "PmvniSeloStatusErroStyle",
            _ => "PmvniSeloStatusAtencaoStyle",
        }];

        var br = CultureInfo.GetCultureInfo("pt-BR");
        I.ResumoVinculos.Children.Clear();
        foreach (var grupo in selos.GroupBy(selo => (selo.Texto, selo.Tom)))
        {
            I.ResumoVinculos.Children.Add(new Border
            {
                Style = EstiloVinculo(grupo.Key.Tom),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 4, 10, 4),
                Child = new TextBlock { Text = $"{grupo.Count()} · {grupo.Key.Texto}", Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"] },
            });
        }
        I.ResumoVinculos.Visibility = selos.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        I.ListaResultados.Items.Clear();
        for (var i = 0; i < r.Itens.Count; i++)
        {
            var reg = r.Itens[i];
            var sv = selos[i];
            var linha = new Grid { Padding = new Thickness(12, 8, 12, 8), ColumnSpacing = 12, Style = (Style)Application.Current.Resources["PmvniGradeLinhaStyle"], BorderThickness = new Thickness(0, 0, 0, 1) };
            TextBlock T(string? s, bool forte = false) => new()
            {
                Text = s ?? "", Style = (Style)Application.Current.Resources[forte ? "PmvniPainelValorForte" : "PmvniPainelValor"],
                TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var selo = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Style = EstiloVinculo(sv.Tom),
                Child = new TextBlock { Text = sv.Texto, Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"], TextTrimming = TextTrimming.CharacterEllipsis },
            };
            ToolTipService.SetToolTip(selo, sv.Dica);
            FrameworkElement celulaSelo = selo;
            if (sv.Sucessora is { } suc)
            {
                var ver = new HyperlinkButton
                {
                    Content = new TextBlock { Text = "Ver inscrição atual", Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] },
                    Padding = new Thickness(0),
                };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ver, $"Ver a inscrição atual {suc}");
                Dicas.Aplicar(ver, "Ver inscrição atual", $"Pesquisa a inscrição {suc}, que substituiu esta.");
                ver.Click += async (_, _) => await PesquisarInscricaoAsync(suc);
                celulaSelo = new StackPanel { Spacing = 2, Children = { selo, ver } };
            }
            var abrir = new Button { Content = "Relatório", Padding = new Thickness(10, 5, 10, 6) };
            IconeDeAcao.SetGlifo(abrir, Glifos.Relatorio);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(abrir, "Abrir relatório do imóvel " + reg.InscricaoMunicipal);
            Dicas.Aplicar(abrir, "Abrir relatório", "Mostra os dados cadastrais e territoriais do imóvel.");
            abrir.Click += async (_, _) => await AbrirRelatorioDoImovelAsync(reg);
            // 2026-11-17: o Boletim de Cadastro Imobiliário oficial, emitido pelo GPI com a inscrição municipal desta linha.
            // Visual comum, igual ao "Relatório" ao lado: o verde da tela é "Pesquisar".
            var gerar = new Button { Content = "Gerar boletim", Padding = new Thickness(10, 5, 10, 6) };
            IconeDeAcao.SetGlifo(gerar, Glifos.Documento);
            Brilho.SetAtivo(gerar, false);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(gerar, "Gerar boletim cadastral do imóvel " + reg.InscricaoMunicipal);
            Dicas.Aplicar(gerar, "Gerar boletim cadastral", "Escolhe onde salvar e emite pelo GPI o boletim oficial desta inscrição.");
            gerar.Click += async (_, _) =>
            {
                try { await GerarBciDoImovelAsync(reg); }
                catch (Exception e) { RegistroErros.Gravar("sites.bci", e); MostrarAvisoImoveis(InfoBarSeverity.Error, "Boletim cadastral", e.Message); }
            };
            // 2026-11-28: o lote desta linha no Visualizador QGIS (sem lote no desenho, o botão fica desligado com o motivo).
            // Com o glifo oficial do QGIS (Recursos/IconesMarcas.xaml), o mesmo da aba Visualizador QGIS.
            var mapa = new Button
            {
                Padding = new Thickness(10, 5, 10, 6),
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    Children = { new IconeMarca { Marca = "Qgis" }, new TextBlock { Text = "No mapa" } },
                },
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(mapa, "Mostrar no Visualizador QGIS o lote do imóvel " + reg.InscricaoMunicipal);
            var semLote = sv.Tom is TomVinculo.Erro or TomVinculo.Neutro;
            mapa.IsEnabled = !semLote;
            Dicas.Aplicar(mapa, "Mostrar no mapa", "Abre o Visualizador QGIS com o lote deste imóvel destacado.",
                motivo: semLote ? "Este imóvel não tem lote desenhado na base." : null);
            mapa.Click += async (_, _) => await MostrarNoVisorAsync(reg);
            // 2026-11-28: cada botão com a largura do próprio texto (nada cortado), lado a lado, na coluna Ações.
            var acoes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Left, Children = { abrir, mapa, gerar } };
            MontarLinha(linha, [T(reg.InscricaoMunicipal, true), T(reg.Contribuinte), T(reg.Endereco), T(reg.Bairro), T(reg.Situacao), celulaSelo, acoes]);
            ToolTipService.SetToolTip(linha.Children[2], reg.Endereco);
            I.ListaResultados.Items.Add(linha);
        }
        var de = r.Total == 0 ? 0 : (r.Pagina - 1) * r.Tamanho + 1;
        var ate = (r.Pagina - 1) * r.Tamanho + r.Itens.Count;
        I.TextoContagem.Text = r.Total switch
        {
            0 => "Nenhum imóvel encontrado. Confira o valor ou tente outra condição.",
            1 => "1 imóvel encontrado.",
            _ => $"{r.Total.ToString("N0", br)} imóveis encontrados.",
        };
        I.TextoPaginacao.Text = r.Total == 0 ? "" : $"{de}–{ate} de {r.Total.ToString("N0", br)} • página {r.Pagina} de {r.Paginas}";
        I.BotaoAnterior.IsEnabled = r.Pagina > 1;
        I.BotaoProxima.IsEnabled = r.Pagina < r.Paginas;
        AtualizarDicasDaPaginacaoDeImoveis(r);
        MostrarResultadosOuVazio();
    }

    void AtualizarDicasDaPaginacaoDeImoveis(PaginaResultado? resultado)
    {
        const string pesquisar = "Faça uma pesquisa com resultados para navegar pelas páginas.";
        Dicas.Aplicar(I.BotaoAnterior, "Página anterior", "Volta à página anterior dos resultados.",
            motivo: I.BotaoAnterior.IsEnabled ? null : resultado is null or { Total: 0 } ? pesquisar : "Você está na primeira página.");
        Dicas.Aplicar(I.BotaoProxima, "Próxima página", "Avança para a próxima página dos resultados.",
            motivo: I.BotaoProxima.IsEnabled ? null : resultado is null or { Total: 0 } ? pesquisar : "Você está na última página.");
    }

    void MostrarResultadosOuVazio()
    {
        var tem = resultadoImoveis is { Total: > 0 };
        I.ListaResultados.Visibility = tem ? Visibility.Visible : Visibility.Collapsed;
        I.Vazio.Visibility = tem ? Visibility.Collapsed : Visibility.Visible;
        I.BotaoConfigurarVazio.Visibility = Visibility.Collapsed;
        I.TextoVazio.Text = resultadoImoveis is null ? "Os imóveis encontrados aparecem aqui, com o vínculo com o mapa e o botão Abrir relatório." : "Nenhum imóvel encontrado.";
    }

    void MostrarVazioImoveis(string texto, bool configurar)
    {
        I.ListaResultados.Visibility = Visibility.Collapsed;
        I.Vazio.Visibility = Visibility.Visible;
        I.TextoVazio.Text = texto;
        I.BotaoConfigurarVazio.Visibility = configurar ? Visibility.Visible : Visibility.Collapsed;
    }

    void MostrarAvisoImoveis(InfoBarSeverity s, string titulo, string mensagem)
    {
        I.Aviso.Severity = s;
        I.Aviso.ActionButton = null;   // os botões do boletim (2026-11-17) só valem para a mensagem dele
        I.Aviso.Content = null;
        I.Aviso.Title = titulo;
        I.Aviso.Message = mensagem;
        I.Aviso.IsOpen = true;
    }

    /// <summary>A leitura da Ficha do Contribuinte no GPI. <see cref="LidaEm"/> é quando o GPI respondeu (as do cache são de antes).</summary>
    sealed record LeituraFicha(Dictionary<string, Dictionary<string, string>> Dados, string? Aviso, DateTime LidaEm = default);
    readonly Dictionary<string, (Task<LeituraFicha> Leitura, CancellationToken Cancelar)> leiturasFicha = new();
    readonly SemaphoreSlim filaFicha = new(1, 1);

    // 2026-12-02 (consulta quase em tempo real): as fichas lidas ficam guardadas em disco por inscrição. Clicar de novo num lote já
    // consultado mostra o BCI na hora; com menos de ValidadeCacheBci, nem consulta o GPI; mais velha, mostra a guardada e atualiza.
    static readonly TimeSpan ValidadeCacheBci = TimeSpan.FromHours(12);

    /// <summary>A guardada ainda vale sem nova consulta: lida há menos de <see cref="ValidadeCacheBci"/> e já com os campos do cabeçalho pelo
    /// rótulo da tela (2026-12-02; as lidas antes disso não tinham nome, logradouro, bairro nem situação e são lidas de novo).</summary>
    static bool FichaFresca(LeituraFicha? l) => l is not null && DateTime.UtcNow - l.LidaEm < ValidadeCacheBci
        && l.Dados.TryGetValue(DadosBci.AbaCadastro, out var cab) && cab.Keys.Any(k => k.StartsWith("GPI - Rótulo - ", StringComparison.Ordinal));
    static string ArquivoCacheBci => Path.Combine(PastaDados.Raiz, "imoveis", "bci-fichas.json");
    Dictionary<string, LeituraFicha>? cacheBci;

    Dictionary<string, LeituraFicha> CacheBci()
    {
        if (cacheBci is not null) return cacheBci;
        cacheBci = new(StringComparer.Ordinal);
        try
        {
            if (File.Exists(ArquivoCacheBci))
                foreach (var (k, v) in JsonSerializer.Deserialize<Dictionary<string, LeituraFicha>>(File.ReadAllBytes(ArquivoCacheBci)) ?? [])
                    if (v?.Dados is not null && v.LidaEm <= DateTime.UtcNow && DateTime.UtcNow - v.LidaEm < TimeSpan.FromDays(30)
                        && DadosBci.FalhaDaLeitura(v.Dados, k, v.Aviso) is null)
                    {
                        DadosBci.LimparCabecalho(v.Dados);
                        cacheBci[k] = v;
                    }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { RegistroErros.Gravar("imoveis.cacheBci", e); }
        return cacheBci;
    }

    /// <summary>A ficha guardada da inscrição (null se nunca foi lida com sucesso).</summary>
    LeituraFicha? FichaGuardada(string inscricao) =>
        ChaveBci.Estrita(inscricao) is { } k && CacheBci().TryGetValue(k, out var l) ? l : null;

    void GuardarFicha(string inscricao, LeituraFicha l)
    {
        if (l.Aviso is not null || l.Dados.Count == 0 || ChaveBci.Estrita(inscricao) is not { } k) return;
        var cache = CacheBci();
        cache[k] = l;
        // A gravação (o arquivo de todas as fichas de 30 dias) sai da thread da janela: uma cópia do guardado agora, uma gravação por vez,
        // e só a mais nova da fila vai ao disco (ela já leva as anteriores).
        _ = GravarCacheBciAsync(new Dictionary<string, LeituraFicha>(cache, StringComparer.Ordinal), ++versaoCacheBci);
    }

    readonly SemaphoreSlim gravandoCacheBci = new(1, 1);
    int versaoCacheBci;

    async Task GravarCacheBciAsync(Dictionary<string, LeituraFicha> copia, int versao)
    {
        await gravandoCacheBci.WaitAsync();
        try
        {
            if (versao != versaoCacheBci) return;
            await Task.Run(() =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ArquivoCacheBci)!);
                var temp = ArquivoCacheBci + ".tmp";
                File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(copia));
                File.Move(temp, ArquivoCacheBci, true);
            });
        }
        catch (Exception e) when (e is not OutOfMemoryException) { RegistroErros.Gravar("imoveis.cacheBci", e); }
        finally { gravandoCacheBci.Release(); }
    }

    async Task<LeituraFicha> FichaCadastralAsync(string inscricao, CancellationToken cancelar = default,
        Action<Dictionary<string, Dictionary<string, string>>>? parcial = null)
    {
        var chave = ChaveBci.Estrita(inscricao) ?? inscricao;
        // A mesma inscrição pode chegar formatada no relatório e só com dígitos no mapa.
        // Uma consulta abandonada pelo visor não cancela a nova solicitação do relatório.
        if (leiturasFicha.TryGetValue(chave, out var pendente) && !pendente.Cancelar.IsCancellationRequested)
        {
            LeituraFicha lida;
            try { lida = await pendente.Leitura.WaitAsync(cancelar); }
            catch (OperationCanceledException) when (cancelar.IsCancellationRequested) { return new([], "Consulta trocada por outro lote."); }
            if (lida.Aviso is null || !pendente.Cancelar.IsCancellationRequested || cancelar.IsCancellationRequested) return lida;
            return await FichaCadastralAsync(inscricao, cancelar, parcial);
        }
        var tarefa = Consultar();
        leiturasFicha[chave] = (tarefa, cancelar);
        try { return await tarefa; }
        finally
        {
            if (leiturasFicha.TryGetValue(chave, out var atual) && ReferenceEquals(atual.Leitura, tarefa)) leiturasFicha.Remove(chave);
        }

        async Task<LeituraFicha> Consultar()
        {
            cancelaPreparo?.Cancel();   // a preparação em segundo plano cede a vez a quem está esperando
            try { await filaFicha.WaitAsync(cancelar); }
            catch (OperationCanceledException) { return new([], "Consulta trocada por outro lote."); }
            var preparar = false;
            try
            {
                var dados = new Dictionary<string, Dictionary<string, string>>();
                var adaptador = AdaptadorBci;
                coordenadorBci ??= new CoordenadorBci(adaptador, e => RegistroErros.Gravar("imoveis.ficha", e));
                var inicio = System.Diagnostics.Stopwatch.StartNew();
                var resultado = await coordenadorBci.GerarAsync(inscricao, cancelar,
                    (insc, ct) => adaptador.LerAbasAsync(insc, dados, ct, parcial));
                preparar = resultado.Estado == EstadoBci.Aberto;
                var aviso = DadosBci.FalhaDaLeitura(dados, inscricao, resultado.Estado == EstadoBci.Aberto ? null : ChaveBci.Texto(resultado));
                var leitura = new LeituraFicha(dados, aviso, DateTime.UtcNow);
                GuardarFicha(inscricao, leitura);
                var (totalMs, passos) = (inicio.ElapsedMilliseconds, adaptador.Tempos.ToList());
                _ = Task.Run(() => DiarioTemposGpi(inscricao, resultado, totalMs, passos));   // o diário também fora da thread da janela
                return leitura;
            }
            finally
            {
                filaFicha.Release();
                // Não repita em segundo plano uma falha de tela, de sessão ou uma consulta cancelada.
                if (preparar && !fechada) PrepararGpiEmSegundoPlano(aposLeitura: true);
            }
        }
    }

    /// <summary>2026-12-02: uma linha por consulta ao GPI em <c>&lt;dados&gt;\logs\gpi-tempos.log</c> (as 300 últimas), com o tempo total e o de
    /// cada passo, para saber onde a consulta demora. Só a inscrição, o estado e os tempos; nenhum dado do contribuinte.</summary>
    static readonly object travaDiarioGpi = new();
    static void DiarioTemposGpi(string inscricao, ResultadoBci r, long totalMs, IReadOnlyList<(string Passo, long Ms)> passos)
    {
        lock (travaDiarioGpi)
        try
        {
            var arquivo = Path.Combine(RegistroErros.Pasta, "gpi-tempos.log");
            Directory.CreateDirectory(RegistroErros.Pasta);
            var linha = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{ChaveBci.Estrita(inscricao) ?? "?"}\t{r.Estado}\ttotal {totalMs} ms\t"
                + string.Join(" · ", passos.Select(p => $"{p.Passo} {p.Ms}")) + (r.Passo is { } parou && r.Estado != EstadoBci.Aberto ? "\tparou em: " + parou : "");
            var linhas = File.Exists(arquivo) ? File.ReadAllLines(arquivo).TakeLast(299).ToList() : [];
            linhas.Add(linha);
            File.WriteAllLines(arquivo, linhas);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    Task? preparandoGpi;
    CancellationTokenSource? cancelaPreparo;

    /// <summary>Deixa o GPI pronto para a próxima consulta sem ninguém esperando: sessão aberta, ficha anterior fechada e a tela
    /// Contribuintes Manutenção já recarregada (a recarga de ~2 s depois de fechar a ficha deixa de cair no próximo clique).</summary>
    void PrepararGpiEmSegundoPlano(bool aposLeitura = false)
    {
        if (TravaDeProgramas.Permitidos is not null || preparandoGpi is { IsCompleted: false }) return;
        preparandoGpi = Preparar();

        async Task Preparar()
        {
            using var limite = new CancellationTokenSource();
            cancelaPreparo = limite;
            var obteve = false;
            try
            {
                // Não feche a ficha que o relatório pode usar logo a seguir. Durante a espera a fila fica livre.
                if (aposLeitura) await Task.Delay(TimeSpan.FromSeconds(30), limite.Token);
                else await Task.Yield();
                if (fechada || limite.IsCancellationRequested || !(obteve = await filaFicha.WaitAsync(0))) return;
                limite.CancelAfter(TimeSpan.FromSeconds(60));
                var adaptador = new AdaptadorGpi(this);
                if (await adaptador.GarantirSessaoAsync(limite.Token)) await adaptador.AbrirManutencaoAsync(limite.Token);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine("GPI: " + e.Message); }
            finally { cancelaPreparo = null; if (obteve) filaFicha.Release(); }
        }
    }

    // ---------- relatório ----------

    async Task<bool> ConferirBaseDoRelatorioAsync(BaseQgis exibida, int pedido)
    {
        if (!ReferenceEquals(baseImoveis, exibida))
        {
            MostrarAvisoImoveis(InfoBarSeverity.Warning, "Seleção desatualizada", "A base do mapa mudou. Selecione o imóvel de novo.");
            return false;
        }
        var atual = await CarregarBaseAsync(exibida.Inventario.Pasta);
        if (fechada || atual is null) return false;
        if (ReferenceEquals(atual, exibida)) return pedido == pedidoRelatorioImoveis;
        if (VisorAtivo && relatorioAberto is null) await AbrirVisorAsync();
        if (fechada) return false;
        MostrarAvisoImoveis(InfoBarSeverity.Warning, "Base QGIS atualizada",
            "Os arquivos mudaram desde a seleção. Selecione novamente o imóvel ou a via na base atualizada.");
        return false;
    }

    void EsperarRelatorioImoveis(string etapa)
    {
        I.HostLeitor.Visibility = Visibility.Visible;
        I.EstadoRelatorio.Visibility = Visibility.Visible;
        I.EtapaRelatorio.Text = etapa;
        I.ProgressoRelatorio.Visibility = Visibility.Visible;
        I.ProgressoRelatorio.IsActive = true;
        I.MotivoRelatorio.Visibility = I.TentarRelatorio.Visibility = I.SomenteTerritorial.Visibility = Visibility.Collapsed;
    }

    void FalhaDoRelatorioImoveis(Exception erro, bool permiteTerritorial)
    {
        // Não volte automaticamente ao mapa. O aviso na pesquisa ficava invisível para quem abriu pela ficha.
        relatorioImoveisPronto = false;
        navegacaoRelatorioImoveis = null;
        paginaRelatorioImoveis = null;
        I.HostLeitor.Visibility = Visibility.Collapsed;
        I.EstadoRelatorio.Visibility = Visibility.Visible;
        I.ProgressoRelatorio.IsActive = false;
        I.ProgressoRelatorio.Visibility = Visibility.Collapsed;
        I.EtapaRelatorio.Text = erro is BciIncompletoException ? "O relatório cadastral precisa do BCI completo" : "O relatório não abriu";
        I.MotivoRelatorio.Text = erro.Message;
        I.MotivoRelatorio.Visibility = Visibility.Visible;
        I.TentarRelatorio.Visibility = registroAberto is not null || fichaDoRelatorio is not null ? Visibility.Visible : Visibility.Collapsed;
        I.SomenteTerritorial.Visibility = permiteTerritorial ? Visibility.Visible : Visibility.Collapsed;
        AtualizarComandosDeImoveis();
    }

    async Task AbrirRelatorioDoImovelAsync(RegistroCadastro? r, FichaLote? ficha = null, bool somenteTerritorial = false, bool redesenhar = false)
    {
        if ((ficha is null ? baseImoveis : baseDoVisor) is not { } b || (r is null && ficha?.LoteSelecionado is null))
        {
            MostrarAvisoImoveis(InfoBarSeverity.Warning, "Selecione o imóvel", "A base ou o lote selecionado não está mais disponível.");
            return;
        }
        var pedido = ++pedidoRelatorioImoveis;
        var selecao = pedidoFichaVisor;
        if (!await ConferirBaseDoRelatorioAsync(b, pedido)) return;
        if (ficha is not null && (selecao != pedidoFichaVisor || !ficha.MesmaSelecaoParaRelatorio(fichaVisorAtual)))
        {
            MostrarAvisoImoveis(InfoBarSeverity.Warning, "A seleção do mapa mudou", "Abra o relatório a partir da ficha do lote atual.");
            return;
        }
        consultaRelatorioImoveis?.Cancel();
        using var consulta = consultaRelatorioImoveis = new CancellationTokenSource();
        var ct = consulta.Token;
        relatorioDoVisor = ficha is not null;
        relatorioSemBci = somenteTerritorial;
        if (!redesenhar) redesenhoImoveis = null;
        I.Aviso.IsOpen = false;
        var identificador = r?.InscricaoMunicipal ?? (ficha!.Inscricao.Length > 0 ? ficha.Inscricao : $"Lote {ficha.Indice + 1}");
        MostrarVistaDoRelatorioDeImoveis();
        var aoMapa = relatorioDoVisor;
        I.TextoVoltar.Text = aoMapa ? "Voltar ao mapa" : "Voltar à pesquisa";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(I.BotaoVoltar, I.TextoVoltar.Text);
        Dicas.Aplicar(I.BotaoVoltar, I.TextoVoltar.Text, aoMapa ? "Volta ao Visualizador QGIS, com o lote como estava." : "Volta à pesquisa, com os resultados como estavam.");
        I.TituloRelatorio.Text = r is null || somenteTerritorial ? $"Relatório territorial • {identificador}" : $"Relatório cadastral e territorial • {r.InscricaoMunicipal} • {r.Endereco}";
        EsperarRelatorioImoveis("Preparando o relatório…");
        relatorioAberto = identificador;
        // Cotas redesenha a folha no mesmo navegador. Não exportar a versão anterior durante a consulta.
        relatorioImoveisPronto = false;
        navegacaoRelatorioImoveis = null;
        paginaRelatorioImoveis = null;
        registroAberto = r;
        fichaDoRelatorio = ficha;
        I.BotaoCotas.Visibility = Visibility.Visible;
        I.BotaoCotas.IsChecked = cotasImoveis;
        AtualizarComandosDeImoveis();
        bool Atual() => pedido == pedidoRelatorioImoveis && relatorioAberto == identificador && !fechada;
        try
        {
            var brasao = Pmvni.Composicao.ModeloOficial.LerArquivo("brasao.png");
            var cotas = cotasImoveis;
            Func<bool, string> renderizar;
            if (redesenhar && redesenhoImoveis is { } pronto) renderizar = pronto;
            else if (somenteTerritorial || r is null)
            {
                var lote = ficha ?? (r is not null && FichaVisor.IndicesDosLotes(b, r) is [var posicao]
                    ? await Task.Run(() => FichaVisor.Montar(b, posicao, ct), ct) : null);
                if (lote is not { PodeGerarRelatorio: true }) throw new InvalidOperationException("Selecione um único lote no mapa para abrir o relatório territorial.");
                renderizar = mostrarCotas => somenteTerritorial
                    ? RelatorioHtml.GerarLoteSemBci(b, lote, brasao, mostrarCotas)
                    : RelatorioHtml.GerarLoteSemCadastro(b, lote, brasao, mostrarCotas);
            }
            else renderizar = await PrepararRelatorioCadastralAsync(r, brasao);
            if (!Atual()) return;
            EsperarRelatorioImoveis("Montando o mapa e as tabelas…");
            var html = await Task.Run(() => renderizar(cotas), ct);
            if (!Atual()) return;
            redesenhoImoveis = renderizar;
            EsperarRelatorioImoveis("Abrindo o relatório…");
            var core = await GarantirLeitorImoveisAsync();
            // 2026-11-28: Voltar (ou outro pedido) durante a criação do leitor: nada de navegar; sem relatório à vista, o leitor sai.
            if (!Atual())
            {
                if (relatorioAberto is null) FecharLeitorImoveis();
                return;
            }
            NavegarRelatorioImoveis(core, html);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested || !Atual()) { }
        catch (Exception e)
        {
            if (!Atual()) return;
            RegistroErros.Gravar("imoveis.relatorio", e);
            bool territorial = e is BciIncompletoException && r is not null && !somenteTerritorial &&
                (ficha?.PodeGerarRelatorio ?? (FichaVisor.IndicesDosLotes(b, r).Count == 1));
            FalhaDoRelatorioImoveis(e, territorial);
        }
        finally
        {
            if (ReferenceEquals(consultaRelatorioImoveis, consulta)) consultaRelatorioImoveis = null;
        }

        async Task<Func<bool, string>> PrepararRelatorioCadastralAsync(RegistroCadastro r, byte[] brasao)
        {
            EsperarRelatorioImoveis("Conferindo a ficha do imóvel no GPI…");
            // a ficha do BCI lida há pouco (no Visualizador, por exemplo) serve ao relatório sem consultar o GPI de novo
            var (fichaGpi, aviso, lidaEm) = FichaGuardada(r.InscricaoMunicipal) is { } guardada && FichaFresca(guardada)
                ? guardada : await FichaCadastralAsync(r.InscricaoMunicipal, ct);
            if (!Atual()) throw new OperationCanceledException(ct);
            // 2026-12-07 (usuário): o relatório cadastral só sai com o BCI lido por inteiro; o aviso diz o motivo e o usuário tenta de novo.
            if (DadosBci.FalhaDaLeitura(fichaGpi, r.InscricaoMunicipal, aviso) is { } incompleto)
                throw new BciIncompletoException(incompleto + " Tente novamente para reler a ficha do imóvel.");
            // Com a ficha guardada, FichaCadastralAsync não roda: a preparação em segundo plano também cede a vez aqui (antes o
            // relatório podia esperar até 60 s por ela).
            cancelaPreparo?.Cancel();
            EsperarRelatorioImoveis("Conferindo o boletim cadastral no GPI…");
            await filaFicha.WaitAsync(ct);
            ResultadoBci boletim;
            try
            {
                if (!Atual()) throw new OperationCanceledException(ct);
                coordenadorBci ??= new CoordenadorBci(AdaptadorBci, e => RegistroErros.Gravar("imoveis.ficha", e));
                // A leitura do complemento também valida o PDF. Não processe as páginas duas vezes.
                boletim = await EmitirBoletimConferidoAsync(r.InscricaoMunicipal, ct, conferirNoRelatorio: true);
            }
            finally { filaFicha.Release(); }
            if (!Atual()) throw new OperationCanceledException(ct);
            if (boletim.Pdf is not { } pdf) throw new BciIncompletoException(ChaveBci.Texto(boletim));
            return await Task.Run<Func<bool, string>>(() =>
            {
                var dados = DadosBci.CopiarParaRelatorio(fichaGpi);
                Dictionary<string, string> complemento;
                try
                {
                    complemento = LeitorBoletimBci.Completar(pdf, r.InscricaoMunicipal, dados);
                }
                catch (BciIncompletoException) { throw; }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    RegistroErros.Gravar("imoveis.boletim", e);
                    throw new BciIncompletoException("Não foi possível conferir o boletim cadastral do imóvel. Tente novamente para consultar o GPI.");
                }
                var analise = ficha?.LoteSelecionado is { } lote ? b.AnalisarSelecionado(r, lote) : b.Analisar(r);
                var data = DateTimeOffset.Now;
                return mostrarCotas => RelatorioHtml.Gerar(b, analise, brasao, data, mostrarCotas, dados, aviso, complemento, lidaEm);
            }, ct);
        }
    }

    void NavegarRelatorioImoveis(CoreWebView2 core, string html)
    {
        // O SVG de uma demarcação extensa pode ultrapassar os 2 MB de NavigateToString.
        var url = OrigemRelatorioImoveis + Guid.NewGuid().ToString("N") + ".html";
        relatorioImoveisPronto = false;
        navegacaoRelatorioImoveis = null;
        paginaRelatorioImoveis = (url, System.Text.Encoding.UTF8.GetBytes(html));
        core.Navigate(url);
    }

    Task<CoreWebView2> GarantirLeitorImoveisAsync()
    {
        if (CoreImoveis is { } pronto) return Task.FromResult(pronto);
        if (criandoLeitorImoveis is { IsCompleted: false } emCurso) return emCurso;
        return criandoLeitorImoveis = CriarLeitorImoveisAsync();
    }

    async Task<CoreWebView2> CriarLeitorImoveisAsync()
    {
        var ambiente = R.Navegador.CoreWebView2?.Environment ?? await ambienteDaTela.Task.WaitAsync(TimeSpan.FromSeconds(60));
        var web = new WebView2 { DefaultBackgroundColor = Microsoft.UI.Colors.Transparent };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(web, "Relatório do imóvel");
        I.HostLeitor.Children.Add(web);
        I.HostLeitor.UpdateLayout();
        try { await web.EnsureCoreWebView2Async(ambiente, FabricaWebView2.OpcoesController(ambiente)); }
        catch { I.HostLeitor.Children.Remove(web); web.Close(); throw; }
        leitorImoveis = web;
        var core = web.CoreWebView2!;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.AddWebResourceRequestedFilter(OrigemRelatorioImoveis + "*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (sender, e) =>
        {
            e.Response = paginaRelatorioImoveis is { } pagina && pagina.Url == e.Request.Uri
                ? sender.Environment.CreateWebResourceResponse(new MemoryStream(pagina.Html, false).AsRandomAccessStream(),
                    200, "OK", "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store")
                : sender.Environment.CreateWebResourceResponse(null, 404, "Not Found", "Cache-Control: no-store");
        };
        // Página só local: nada de navegar para fora do relatório (links externos abrem no navegador do Windows).
        core.NavigationStarting += (s, e) =>
        {
            if (e.Uri == paginaRelatorioImoveis?.Url)
            {
                navegacaoRelatorioImoveis = e.NavigationId;
                relatorioImoveisPronto = false;
                AtualizarComandosDeImoveis();
                return;
            }
            if (e.Uri.StartsWith(OrigemRelatorioImoveis, StringComparison.Ordinal)) { e.Cancel = true; return; }
            if (e.Uri.StartsWith("data:", StringComparison.Ordinal) || e.Uri.StartsWith("about:", StringComparison.Ordinal)) return;
            e.Cancel = true;
            if (TravaDeProgramas.Permitidos is null && Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && u.Scheme is "http" or "https")
                _ = Windows.System.Launcher.LaunchUriAsync(u);
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.NavigationCompleted += (_, e) =>
        {
            if (fechada || !ReferenceEquals(leitorImoveis, web) || e.NavigationId != navegacaoRelatorioImoveis) return;
            relatorioImoveisPronto = e.IsSuccess && e.HttpStatusCode < 400 && core.Source == paginaRelatorioImoveis?.Url;
            I.ProgressoRelatorio.IsActive = false;
            I.EstadoRelatorio.Visibility = Visibility.Collapsed;
            AtualizarComandosDeImoveis();
            if (relatorioImoveisPronto) return;
            var erro = new InvalidOperationException($"O visualizador recusou a página ({e.WebErrorStatus}, HTTP {e.HttpStatusCode}).");
            RegistroErros.Gravar("imoveis.relatorio.navegacao", erro);
            FalhaDoRelatorioImoveis(erro, permiteTerritorial: false);
        };
        return core;
    }

    void FecharLeitorImoveis()
    {
        relatorioImoveisPronto = false;
        navegacaoRelatorioImoveis = null;
        if (leitorImoveis is not { } leitor) return;
        leitorImoveis = null;
        paginaRelatorioImoveis = null;
        I.HostLeitor.Children.Remove(leitor);
        leitor.Close();
    }

    void VoltarAPesquisaDeImoveis()
    {
        bool relatorioVisivel = I.VistaRelatorio.Visibility == Visibility.Visible;
        consultaRelatorioImoveis?.Cancel();
        redesenhoImoveis = null;
        relatorioSemBci = false;
        I.EstadoRelatorio.Visibility = Visibility.Collapsed;
        I.HostLeitor.Visibility = Visibility.Visible;
        relatorioAberto = null;
        registroAberto = null;
        fichaDoRelatorio = null;
        pedidoRelatorioImoveis++;
        I.ProgressoRelatorio.IsActive = false;
        FecharLeitorImoveis();
        I.VistaRelatorio.Visibility = Visibility.Collapsed;
        AtualizarMolduraDasPaginas();
        I.CabecalhoImoveis.Visibility = Visibility.Visible;
        // Volta à vista de onde o relatório foi aberto: o mapa (ficha do lote) ou a pesquisa.
        if (relatorioDoVisor && !VisorAtivo) I.AbasImoveis.SelectedItem = I.AbaVisor;
        relatorioDoVisor = false;
        I.VistaPesquisa.Visibility = VisorAtivo || GoogleMapsAtivo ? Visibility.Collapsed : Visibility.Visible;
        I.VistaVisor.Visibility = VisorAtivo ? Visibility.Visible : Visibility.Collapsed;
        I.VistaGoogleMaps.Visibility = GoogleMapsAtivo ? Visibility.Visible : Visibility.Collapsed;
        AtualizarComandosDeImoveis();
        if (relatorioVisivel) SelecionarAbaInicialDe(Modulo.Imoveis);
    }

    void MostrarVistaDoRelatorioDeImoveis()
    {
        bool abrindoVista = I.VistaRelatorio.Visibility != Visibility.Visible;
        I.CabecalhoImoveis.Visibility = I.VistaPesquisa.Visibility = I.VistaVisor.Visibility = I.VistaGoogleMaps.Visibility = Visibility.Collapsed;
        I.VistaRelatorio.Visibility = Visibility.Visible;
        AtualizarMolduraDasPaginas();
        if (abrindoVista) SelecionarAbaInicialDe(Modulo.Imoveis);
    }

    bool PodeExportarRelatorioImovel => relatorioAberto is not null && relatorioImoveisPronto && !gravandoPdfImoveis;

    void ImprimirRelatorioImovel()
    {
        if (PodeExportarRelatorioImovel) CoreImoveis?.ShowPrintUI(CoreWebView2PrintDialogKind.Browser);
    }

    async Task SalvarPdfDoImovelAsync()
    {
        if (!PodeExportarRelatorioImovel || relatorioAberto is not { } insc || CoreImoveis is not { } core) return;
        var pedido = pedidoRelatorioImoveis;
        var tipo = relatorioSemBci || registroAberto is null ? "territorial" : "cadastral";
        var destino = await Perguntas.Atual.SalvarArquivoAsync($"Relatorio {tipo} {insc}.pdf", ".pdf");
        if (destino is null || !ReferenceEquals(CoreImoveis, core) || pedido != pedidoRelatorioImoveis || !PodeExportarRelatorioImovel) return;
        // 2026-11-28: durante a gravação, Voltar e um novo Salvar PDF ficam desligados (Voltar fecharia o leitor no meio do PDF).
        gravandoPdfImoveis = true;
        AtualizarComandosDeImoveis();
        try
        {
            var cfg = core.Environment.CreatePrintSettings();
            cfg.ShouldPrintHeaderAndFooter = false;
            cfg.ShouldPrintBackgrounds = true;
            cfg.PageWidth = 210 / 25.4;
            cfg.PageHeight = 297 / 25.4;
            cfg.MarginTop = cfg.MarginBottom = cfg.MarginLeft = cfg.MarginRight = 0;
            var ok = await core.PrintToPdfAsync(destino, cfg);
            if (ok) MostrarMensagem(InfoBarSeverity.Success, "PDF gravado", destino);
            else MostrarMensagem(InfoBarSeverity.Error, "O PDF não foi gravado", "Confira se o arquivo não está aberto em outro programa e tente de novo.");
        }
        catch (Exception e)
        {
            RegistroErros.Gravar("imoveis.pdf", e);
            MostrarMensagem(InfoBarSeverity.Error, "O PDF não foi gravado", e.Message);
        }
        finally
        {
            gravandoPdfImoveis = false;
            if (!fechada) AtualizarComandosDeImoveis();
        }
    }

    void AtualizarComandosDeImoveis()
    {
        var comRelatorio = relatorioAberto is not null;
        Faixa.Habilitar(ComandosApp.ImoveisVoltar, comRelatorio && !gravandoPdfImoveis);
        Faixa.Habilitar(ComandosApp.ImoveisSalvarPdf, PodeExportarRelatorioImovel);
        I.BotaoVoltar.IsEnabled = !gravandoPdfImoveis;
        I.BotaoPdf.IsEnabled = I.BotaoImprimir.IsEnabled = I.BotaoCotas.IsEnabled = PodeExportarRelatorioImovel;
        Faixa.Habilitar(ComandosApp.ImoveisImprimir, PodeExportarRelatorioImovel);
        Faixa.Habilitar(ComandosApp.ImoveisRecarregar, !gravandoPdfImoveis && carregandoBase is not { IsCompleted: false });
        Faixa.Habilitar(ComandosApp.ImoveisConfigurar, !gravandoPdfImoveis);
        Faixa.Habilitar(ComandosApp.ImoveisDemarcar, PodeDemarcarTerreno);
    }

    // ---------- Ajustes › Pastas e fontes de dados ----------

    Task ConfigurarPastaQgisAsync() => IrParaCategoriaAsync(CategoriasAjustes.Pastas);

    void AtualizarAjustesDasBases()
    {
        var a = PaginaDeAjustes;
        var qgis = ajustes.PastasQgis;
        var alfresco = ajustes.PastasAlfresco;
        a.CaixaQgisRede.Text = qgis.Rede;
        a.CaixaQgisAlternativa.Text = qgis.Alternativa;
        a.CaixaAlfrescoRede.Text = alfresco.Rede;
        a.CaixaAlfrescoAlternativa.Text = alfresco.Alternativa;
    }

    async Task EscolherOrigemAsync(bool qgis, bool rede)
    {
        var pasta = await Perguntas.Atual.EscolherPastaAsync();
        if (pasta is null) return;
        var resultado = qgis ? PaginaDeAjustes.ResultadoQgis : PaginaDeAjustes.ResultadoAlfresco;
        if (rede) pasta = Pmvni.Agentes.CaminhoCompartilhado.Obter(pasta) ?? pasta;
        var anterior = (ajustes.PastaQgisRede, ajustes.PastaQgis, ajustes.PastaAlfrescoRede, ajustes.PastaAlfrescoAlternativa);
        if (qgis && rede) ajustes.PastaQgisRede = pasta;
        else if (qgis) ajustes.PastaQgis = pasta;
        else if (rede) ajustes.PastaAlfrescoRede = pasta;
        else ajustes.PastaAlfrescoAlternativa = pasta;
        try { ajustes.Salvar(PastaDados.Itinerante); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            (ajustes.PastaQgisRede, ajustes.PastaQgis, ajustes.PastaAlfrescoRede, ajustes.PastaAlfrescoAlternativa) = anterior;
            resultado.Severity = InfoBarSeverity.Error;
            resultado.Title = "A pasta não foi salva";
            resultado.Message = e.Message;
            resultado.IsOpen = true;
            return;
        }
        if (qgis) InvalidarBaseImoveis();
        AtualizarAjustesDasBases();
        await ConferirOrigemAsync(qgis);
    }

    int verificacaoQgis, verificacaoAlfresco;

    async Task ConferirOrigemAsync(bool qgis, bool abrir = false)
    {
        var a = PaginaDeAjustes;
        var pedido = qgis ? ++verificacaoQgis : ++verificacaoAlfresco;
        var pastas = qgis ? ajustes.PastasQgis : ajustes.PastasAlfresco;
        bool Atual() => !fechada && pedido == (qgis ? verificacaoQgis : verificacaoAlfresco) &&
            pastas == (qgis ? ajustes.PastasQgis : ajustes.PastasAlfresco);
        var resultado = qgis ? a.ResultadoQgis : a.ResultadoAlfresco;
        if (qgis) a.ProgressoQgis.Visibility = Visibility.Visible;
        try
        {
            var pasta = qgis ? await ajustes.ResolverPastaQgisAsync() : await pastas.ResolverAsync();
            if (!Atual()) return;
            resultado.Severity = pasta is null ? InfoBarSeverity.Warning : InfoBarSeverity.Success;
            resultado.Title = pasta is null ? "As duas pastas estão indisponíveis"
                : pasta == pastas.Rede ? "Usando a pasta prioritária" : "Usando a pasta alternativa";
            resultado.Message = pasta ?? "Confira os endereços e o acesso às pastas.";
            resultado.IsOpen = true;
            if (pasta is null) return;
            if (abrir)
            {
                if (!AberturaExterna.AbrirPasta(pasta))
                {
                    resultado.Severity = InfoBarSeverity.Warning;
                    resultado.Title = "O Windows não conseguiu abrir a pasta";
                }
                return;
            }
            if (!qgis) return;
            var inv = await Task.Run(() => FontesQgis.Verificar(pasta));
            if (!Atual()) return;
            var avisos = inv.Avisos.Where(x => !x.StartsWith("Camada não encontrada", StringComparison.Ordinal)).Take(6).ToList();
            var texto = pasta + "\n" + FontesQgis.Resumo(inv) + (avisos.Count > 0 ? "\n" + string.Join("\n", avisos) : "");
            if (!inv.Utilizavel) MostrarResultadoQgis(InfoBarSeverity.Warning, "Pasta salva, mas sem fontes QGIS reconhecidas", texto);
            else if (inv.BaseCadastral is null) MostrarResultadoQgis(InfoBarSeverity.Warning, "Mapa disponível, sem cadastro imobiliário", texto);
            else if (inv.Faltando.Any()) MostrarResultadoQgis(InfoBarSeverity.Warning, "Pasta acessível, com camadas faltando", texto);
            else MostrarResultadoQgis(InfoBarSeverity.Success, "Pasta acessível e completa", texto);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (!Atual()) return;
            resultado.Severity = InfoBarSeverity.Error;
            resultado.Title = "A pasta não está acessível";
            resultado.Message = e.Message + " Tente de novo quando ela estiver disponível.";
            resultado.IsOpen = true;
        }
        finally
        {
            if (qgis && !fechada && pedido == verificacaoQgis) a.ProgressoQgis.Visibility = Visibility.Collapsed;
        }
    }

    void MostrarResultadoQgis(InfoBarSeverity s, string titulo, string mensagem)
    {
        var b = PaginaDeAjustes.ResultadoQgis;
        b.Severity = s;
        b.Title = titulo;
        b.Message = mensagem;
        b.IsOpen = true;
    }
}
