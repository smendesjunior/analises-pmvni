using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Pmvni.Composicao.Web;
using Pmvni.Imoveis;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Visualizador QGIS (2026-11-28): a segunda vista da aba Imóveis, um mapa navegável da base QGIS já lida. A página
/// (<c>visor.html</c>, embutida no Pmvni.Imoveis) e as camadas (<see cref="DadosVisor"/>, geradas uma vez por base) são servidas da memória
/// pelo host <c>visor.pmvni.invalid</c>; nada é gravado na pasta QGIS. A página pede a ficha do lote clicado (<see cref="FichaVisor"/>),
/// e manda a lista das camadas por mensagens; as camadas e a ficha aparecem em painéis nativos (2026-11-28). Só a imagem de satélite, opcional, vem da internet.</summary>
public sealed partial class MainWindow
{
    const string HostDoVisor = "visor.pmvni.invalid";
    const string UrlDoVisor = "https://" + HostDoVisor + "/index.html";
    static readonly JsonSerializerOptions JsonVisor = new(JsonSerializerDefaults.Web);

    WebView2? webVisor;
    CoreWebView2? CoreVisor => webVisor?.CoreWebView2;
    readonly Dictionary<UIElement, Microsoft.UI.Xaml.Media.Shadow?> sombrasLocaisVisor = new();
    BaseQgis? baseDoVisor;            // a base cujas camadas estão na página
    readonly PreparacaoVisor camadasVisor = new();
    Task? abrindoVisor;
    bool visorPronto;
    bool visorEm3d;
    long proximoPedidoSelecaoVisor;
    long? selecaoEnviadaVisor;
    (long Pedido, string Tipo, IReadOnlyList<int> Indices)? selecaoPendenteVisor;   // "No mapa" pedido antes de a página ficar pronta
    bool relatorioDoVisor;            // o relatório veio da ficha do mapa: Voltar volta ao mapa
    FichaLote? fichaVisorAtual;       // a ficha à vista no painel nativo (lote selecionado no mapa)
    Task<StreetViewVisor>? referenciasStreetView;
    VistaDaRua? vistaDaRua;
    CancellationTokenSource? consultaFichaVisor;   // a consulta ao GPI do lote à vista (cancelada quando outro lote é escolhido)
    string? inscricaoDaConsultaFichaVisor;
    CheckBox? caixaSatelite;                        // a caixa "Imagem de satélite" da lista de camadas
    string notaBaseVisor = "";

    /// <summary>"Dados do BCI (GPI) de hoje, 14:32" para o rótulo de estado da ficha.</summary>
    static string TextoBci(DateTime lidaEmUtc)
    {
        var local = lidaEmUtc.ToLocalTime();
        var dia = local.Date == DateTime.Today ? "hoje" : local.Date == DateTime.Today.AddDays(-1) ? "ontem" : local.ToString("dd/MM", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        return $"Dados do BCI (GPI) de {dia}, {local:HH\\:mm}";
    }
    (string Nome, string Mapa, string Origem, IReadOnlyList<MobilidadePmu.Registro> Registros, TrechoLogradouro? Trecho)? viaDoRelatorio;
    int? relatorioTerrenoPendente;

    void CancelarRelatorioTerreno()
    {
        if (relatorioTerrenoPendente == pedidoRelatorioImoveis) pedidoRelatorioImoveis++;
        relatorioTerrenoPendente = null;
    }

    void CancelarConsultaFichaVisor()
    {
        var anterior = consultaFichaVisor;
        consultaFichaVisor = null;
        inscricaoDaConsultaFichaVisor = null;
        if (anterior is not null)
            try { anterior.Cancel(); } catch (ObjectDisposedException) { }
    }

    void AplicarTemaVisor()
    {
        if (fechada || webVisor is not { } web) return;
        var escuro = Raiz.ActualTheme == ElementTheme.Dark;
        web.DefaultBackgroundColor = escuro
            ? Windows.UI.Color.FromArgb(255, 32, 32, 32)
            : Windows.UI.Color.FromArgb(255, 243, 243, 243);
        if (web.CoreWebView2 is { } core)
            _ = AplicarTemaWebViewAsync(core, escuro);
    }

    int pedidoFichaVisor;             // descarta fichas atrasadas quando o usuário clica em outro lote

    bool VisorAtivo => ReferenceEquals(I.AbasImoveis.SelectedItem, I.AbaVisor);
    bool PodeDemarcarTerreno => VisorAtivo && visorPronto && !visorEm3d && relatorioAberto is null;
    bool GoogleMapsAtivo => ReferenceEquals(I.AbasImoveis.SelectedItem, I.AbaGoogleMaps);
    /// <summary>O endereço que a aba Google Maps deve abrir quando ficar à vista (a ficha do lote pede um ponto).</summary>
    string? urlGoogleMapsPendente;

    void IniciarVisor()
    {
        I.AbasImoveis.SelectionChanged += async (_, _) =>
        {
            if (relatorioAberto is null) SelecionarAbaInicialDe(Modulo.Imoveis);
            await MostrarVistaDeImoveisAsync();
        };
        I.AlcaFichaVisor.Ligar(I.PainelFichaVisor, 330, DisporPaineisDoVisor);
        I.AlcaCamadasVisor.Ligar(I.PainelCamadasVisor, DisposicaoVisor.LarguraCamadas, DisporPaineisDoVisor);
        I.SuperficieMapaVisor.SizeChanged += (_, _) => DisporPaineisDoVisor();
        I.AlternarCamadasVisor.Click += (_, _) => DisporPaineisDoVisor();
        I.FecharCamadasVisor.Click += (_, _) =>
        {
            I.AlternarCamadasVisor.IsChecked = false;
            DisporPaineisDoVisor();
            I.AlternarCamadasVisor.Focus(FocusState.Programmatic);
        };
        I.FiltroCamadasVisor.TextChanged += (_, _) =>
        {
            FiltrarCamadasVisor();
            I.RolagemCamadasVisor.ChangeView(null, 0, null, true);
        };
        I.PainelCamadasVisor.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Escape) return;
            if (I.FiltroCamadasVisor.Text.Length > 0) I.FiltroCamadasVisor.Text = "";
            else
            {
                I.AlternarCamadasVisor.IsChecked = false;
                DisporPaineisDoVisor();
                FocoWeb.Tentar(webVisor);
            }
            e.Handled = true;
        };
        I.AlternarSateliteVisor.Click += (_, _) =>
        {
            var ligar = I.AlternarSateliteVisor.IsChecked == true;
            if (caixaSatelite is { } c && c.IsChecked != ligar) c.IsChecked = ligar;   // a caixa manda a camada ao mapa
            else EnviarCamada("satelite", ligar);
        };
        I.AbrirStreetViewVisor.Click += async (_, _) =>
        {
            if (!visorPronto || visorEm3d || fichaVisorAtual is null || vistaDaRua is not { } destino) return;
            await AbrirStreetViewAsync(destino.Url);
        };
        I.FecharFichaVisor.Click += (_, _) =>
        {
            CoreVisor?.PostWebMessageAsJson("""{"tipo":"fecharFicha"}""");
            FocoWeb.Tentar(webVisor);
        };
        I.RelatorioVia.Click += async (_, _) =>
        {
            if (viaDoRelatorio is not { } via || baseDoVisor is not { } baseRua) return;
            var pedido = ++pedidoRelatorioImoveis;
            try
            {
                if (!await ConferirBaseDoRelatorioAsync(baseRua, pedido) || !VisorAtivo || viaDoRelatorio != via) return;
                var html = RelatorioHtml.GerarVia(via.Nome, via.Mapa, via.Registros,
                    Pmvni.Composicao.ModeloOficial.LerArquivo("brasao.png"), via.Origem, via.Trecho);
                relatorioDoVisor = true;
                relatorioAberto = string.Concat(via.Nome.Where(c => !System.IO.Path.GetInvalidFileNameChars().Contains(c)));
                registroAberto = null;
                MostrarVistaDoRelatorioDeImoveis();
                I.TituloRelatorio.Text = "Relatório da rua • " + via.Nome;
                I.TextoVoltar.Text = "Voltar ao mapa";
                I.BotaoCotas.Visibility = Visibility.Collapsed;
                AtualizarComandosDeImoveis();
                var leitor = await GarantirLeitorImoveisAsync();
                if (pedido == pedidoRelatorioImoveis && !fechada) NavegarRelatorioImoveis(leitor, html);
                else if (I.VistaRelatorio.Visibility != Visibility.Visible) FecharLeitorImoveis();
            }
            catch (Exception e)
            {
                if (fechada || pedido != pedidoRelatorioImoveis) return;
                VoltarAPesquisaDeImoveis();
                MostrarAvisoImoveis(InfoBarSeverity.Error, "Relatório da rua", e.Message);
            }
        };
        // Ações da ficha nativa do lote.
        I.BotaoRelatorioFicha.Click += async (_, _) =>
        {
            if (fichaVisorAtual is not { } f || baseDoVisor is not { } b) return;
            if (!f.PodeGerarRelatorio) return;
            var reg = f.NoCadastro ? b.Cadastro.RegistroUnico(f.Inscricao) : null;
            if (reg is null && f.LoteSelecionado is null) return;
            await AbrirRelatorioDoImovelAsync(reg, f);
        };
        I.BotaoGoogleFicha.Click += async (_, _) => { if (fichaVisorAtual is { } f) await MostrarGoogleMapsAsync(GoogleMaps.Ponto(f.Lat, f.Lon)); };
        I.BotaoCopiarFicha.Click += (_, _) =>
        {
            if (fichaVisorAtual is not { } f) return;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var texto = $"E {f.X.ToString("F2", inv)} N {f.Y.ToString("F2", inv)} (SIRGAS 2000 / UTM 24S) | {f.Lat.ToString("F6", inv)}, {f.Lon.ToString("F6", inv)}";
            AreaTransferencia.Copiar(texto);
            MostrarMensagem(InfoBarSeverity.Success, "Coordenadas copiadas", texto);
        };
    }

    async Task AbrirStreetViewAsync(Uri url)
    {
        if (TravaDeProgramas.Permitidos is not null) return; // Assim como o Google Maps, o autoteste não abre o navegador.
        try
        {
            if (await Windows.System.Launcher.LaunchUriAsync(url)) return;
        }
        catch (Exception e) { RegistroErros.Gravar("imoveis.visor.streetview", e); }
        MostrarAvisoImoveis(InfoBarSeverity.Warning, "Street View", "Não foi possível abrir o navegador padrão.");
    }

    void ExibirDestinoStreetView(VistaDaRua? destino, string? aviso = null)
    {
        vistaDaRua = destino;
        var botao = I.AbrirStreetViewVisor;
        botao.IsEnabled = destino is not null;
        var dica = aviso ?? "Selecione um lote ou uma edificação no mapa.";
        if (destino is not null)
        {
            var via = string.IsNullOrWhiteSpace(destino.Via) ? "" : " · " + destino.Via;
            var origem = destino.Referencia3d ? "Posição do mapa 3D" : "Posição estimada pela testada";
            dica = $"{origem}{via}. Abrir no navegador. A cobertura e a imagem dependem do Google Maps.";
        }
        ToolTipService.SetToolTip(botao, dica);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(botao, dica);
    }

    async Task PrepararStreetViewAsync(BaseQgis b, FichaLote ficha, int pedido)
    {
        VistaDaRua? destino = null;
        try
        {
            var indice = await (referenciasStreetView ??= Task.Run(async () =>
            {
                try { return StreetViewVisor.Ler(await DadosVisor.Municipio3dAsync(b.Inventario.Pasta)); }
                catch (Exception e)
                {
                    RegistroErros.Gravar("imoveis.visor.referencias", e);
                    return new StreetViewVisor(); // A malha da base ativa ainda permite estimar a posição.
                }
            }));
            if (!ReferenceEquals(baseDoVisor, b) || pedido != pedidoFichaVisor || fechada) return;
            destino = await Task.Run(() => indice.ParaSelecao(b, ficha));
        }
        catch (Exception e) { RegistroErros.Gravar("imoveis.visor.testada", e); }
        if (!ReferenceEquals(baseDoVisor, b) || pedido != pedidoFichaVisor || fechada) return;
        ExibirDestinoStreetView(destino, "Sem testada ou referência de rua confiável para esta seleção.");
    }

    // ---------- painéis nativos: camadas e ficha ----------

    /// <summary>A lista de camadas que a página mandou ao carregar: uma caixa de seleção por camada, com a cor que o mapa usa; no fim, o
    /// satélite (desligado). Cada mudança vai para a página.</summary>
    void MontarCamadasDoVisor(JsonElement lista)
    {
        I.ListaCamadasVisor.Children.Clear();
        // 2026-11-28: as camadas que podem mudar de lugar, de cima para baixo, como o mapa as desenha agora (id e linha do painel).
        var reordenaveis = new List<(string Id, Grid Linha)>();
        // O nome é parte da caixa de seleção. Só a direita da linha é reservada à cor
        // e à alça, para os nomes começarem no mesmo eixo mesmo quando não há amostra.
        string? secaoAnterior = null;
        void Item(string id, string nome, string? preenche, string? traco, string tipo, bool ligada, bool reordenavel = false, bool temCor = false, string? amostraCor = null)
        {
            var secao = id switch
            {
                "rotulos" or "limites" or "numeros" or "numeracao" => "Rótulos e números",
                "satelite" => "Imagem de fundo",
                _ => "Camadas do mapa"
            };
            if (secao != secaoAnterior)
            {
                var titulo = new TextBlock { Text = secao, Style = Estilo("PmvniPainelRotulo"),
                    Margin = new Thickness(0, secaoAnterior is null ? 8 : 16, 0, 4) };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetHeadingLevel(titulo, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level3);
                I.ListaCamadasVisor.Children.Add(titulo);
                secaoAnterior = secao;
            }
            var amostra = new Border
            {
                Width = 17, Height = 17, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                CornerRadius = MotorInterface.RaioDetalhe,
                Background = Pincel(tipo is "linha" or "texto" ? traco ?? preenche : preenche),
                BorderBrush = Pincel(tipo is "linha" or "texto" ? traco ?? preenche : traco ?? "#888780"),
                BorderThickness = MotorInterface.BordaFoco,
            };
            var caixa = new CheckBox
            {
                IsChecked = ligada, MinWidth = 0, MinHeight = 36, Padding = new Thickness(10, 5, 0, 5),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                Content = new TextBlock { Text = nome, TextAlignment = TextAlignment.Left, TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center }
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(caixa, nome);
            caixa.Checked += (_, _) => EnviarCamada(id, true);
            caixa.Unchecked += (_, _) => EnviarCamada(id, false);
            if (id == "satelite")
            {
                // 2026-12-02: o botão Satélite, ao lado de Camadas, e esta caixa mostram o mesmo estado
                caixaSatelite = caixa;
                caixa.IsChecked = I.AlternarSateliteVisor.IsChecked == true;
                caixa.Checked += (_, _) => I.AlternarSateliteVisor.IsChecked = true;
                caixa.Unchecked += (_, _) => I.AlternarSateliteVisor.IsChecked = false;
            }
            // O contorno neutro permanece legível quando o traço da própria
            // camada coincide com o mapa que aparece através do acrílico.
            var moldura = new Border { Style = Estilo("PmvniContornoAmostraCamada"), Child = amostra };
            FrameworkElement cor;
            if (temCor)
            {
                var botao = new Button
                {
                    Content = moldura, Width = MotorInterface.Altura, Height = MotorInterface.Altura, Padding = MotorInterface.SemRecuo,
                    VerticalAlignment = VerticalAlignment.Center, Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderThickness = MotorInterface.SemBorda,
                };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(botao, "Cor da camada " + nome);
                Dicas.Aplicar(botao, "Cor da camada", "Clique para escolher a cor desta camada no mapa.");
                botao.Click += (_, _) => EscolherCorDaCamada(id, nome, amostraCor, botao);
                cor = botao;
            }
            else cor = new Grid { Width = 32, Height = 32, VerticalAlignment = VerticalAlignment.Center, Children = { moldura } };
            if (tipo == "texto" && !temCor) cor.Visibility = Visibility.Collapsed;

            var chave = DeteccaoPesquisa.Chave(nome + " " + id + (id switch
            {
                "app" or "hidro" => " APP canalização curso água",
                "dnit" => " BR262 BR 262 rodovia",
                "zoneamento" => " PDM zona",
                "auc" => " AUC",
                _ => ""
            }));
            var linha = new Grid { Tag = chave, ColumnSpacing = 4, Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent) };
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (reordenavel)
            {
                var alca = new Border
                {
                    Width = 24,
                    Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent), VerticalAlignment = VerticalAlignment.Stretch,
                    Child = new FontIcon { Glyph = Glifos.Arrastar, FontSize = Tipografia.Glifo14, Style = (Style)Application.Current.Resources["PmvniIconeSecundarioStyle"] },
                };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(alca, "Mover a camada " + nome);
                ToolTipService.SetToolTip(alca, "Arraste para mudar a posição da camada no mapa (por cima ou por baixo das outras)");
                LigarArrasteDaCamada(alca, linha, reordenaveis);
                Grid.SetColumn(alca, 2);
                linha.Children.Add(alca);
                reordenaveis.Add((id, linha));
            }
            Grid.SetColumn(cor, 1);
            linha.Children.Add(caixa);
            linha.Children.Add(cor);
            I.ListaCamadasVisor.Children.Add(linha);
        }
        string? Texto(JsonElement c, string nome) => c.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        bool Logico(JsonElement c, string nome) => c.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.True;
        foreach (var c in lista.EnumerateArray())
            Item(Texto(c, "id")!, Texto(c, "nome")!, Texto(c, "preenche"), Texto(c, "traco") ?? Texto(c, "amostra"), Texto(c, "tipo") ?? "poligono",
                Logico(c, "visivel"), Logico(c, "reordenavel"), Logico(c, "cor"), Texto(c, "amostra"));
        Item("satelite", "Imagem de satélite", "#5f5e5a", "#444441", "poligono", false);
        ContarCamadasDoVisor();
        FiltrarCamadasVisor();
        var faltam = new[] { Camada.Zoneamento, Camada.HidroApp, Camada.FaixaDominioDer, Camada.Logradouros }
            .Where(c => baseDoVisor?[c] is not { Feicoes.Count: > 0 }).Select(FontesQgis.Rotulo).ToList();
        notaBaseVisor = "Base QGIS somente para leitura. O satélite requer internet." +
            (faltam.Count == 0 ? "" : "\nSem dados de " + string.Join(", ", faltam) + ".");
        I.NotaCamadasVisor.Text = notaBaseVisor;
    }

    // O filtro incide apenas sobre a lista. A visibilidade no mapa e a ordem salva são independentes.
    void FiltrarCamadasVisor()
    {
        var termo = DeteccaoPesquisa.Chave(I.FiltroCamadasVisor.Text);
        var encontrou = false;
        foreach (var item in I.ListaCamadasVisor.Children)
        {
            if (item is Grid { Tag: string chave } linha)
            {
                var exibir = chave.Contains(termo, StringComparison.Ordinal);
                linha.Visibility = exibir ? Visibility.Visible : Visibility.Collapsed;
                encontrou |= exibir;
                // Reordenar com linhas ocultas mudaria a posição das camadas fora do filtro.
                if (linha.Children.FirstOrDefault() is Border alca)
                    alca.Visibility = termo.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            else item.Visibility = termo.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        I.SemCamadasVisor.Visibility = encontrou ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>A cor CSS da página (#rgb, #rrggbb, #rrggbbaa ou rgb[a](r,g,b[,a])) como pincel; o resto fica transparente.</summary>
    internal static Microsoft.UI.Xaml.Media.SolidColorBrush Pincel(string? css)
    {
        var c = (css ?? "").Trim();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (c.StartsWith('#'))
        {
            var h = c[1..];
            if (h.Length == 3) h = string.Concat(h.Select(x => $"{x}{x}"));
            if (h.Length is 6 or 8 && uint.TryParse(h, System.Globalization.NumberStyles.HexNumber, inv, out var v))
            {
                if (h.Length == 6) v = (v << 8) | 0xFF;
                return new(Windows.UI.Color.FromArgb((byte)v, (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8)));
            }
        }
        else if (c.StartsWith("rgb", StringComparison.OrdinalIgnoreCase) && c.IndexOf('(') is var i and > 0 && c.EndsWith(')'))
        {
            var p = c[(i + 1)..^1].Split(',', StringSplitOptions.TrimEntries);
            if (p.Length >= 3 && p.Take(3).All(x => byte.TryParse(x, inv, out _)))
            {
                var a = p.Length > 3 && double.TryParse(p[3], System.Globalization.NumberStyles.Float, inv, out var al) ? Math.Clamp(al, 0, 1) : 1;
                return new(Windows.UI.Color.FromArgb((byte)Math.Round(a * 255), byte.Parse(p[0], inv), byte.Parse(p[1], inv), byte.Parse(p[2], inv)));
            }
        }
        return new(Microsoft.UI.Colors.Transparent);
    }

    void ContarCamadasDoVisor()
    {
        int total = 0, visiveis = 0;
        foreach (var linha in I.ListaCamadasVisor.Children.OfType<Grid>())
        {
            total++;
            if (linha.Children.OfType<CheckBox>().Any(c => c.IsChecked == true)) visiveis++;
        }
        I.TotalCamadasVisor.Text = $"{visiveis} de {total} no mapa";
    }

    void EnviarCamada(string id, bool visivel)
    {
        ContarCamadasDoVisor();
        if (id == "satelite") I.NotaCamadasVisor.Text = notaBaseVisor;
        CoreVisor?.PostWebMessageAsJson(JsonSerializer.Serialize(new { tipo = "camada", id, visivel }, JsonVisor));
    }

    /// <summary>A cor e a ordem guardadas nos ajustes, mandadas ao mapa quando ele fica pronto.</summary>
    void EnviarPreferenciasDoVisor() =>
        CoreVisor?.PostWebMessageAsJson(JsonSerializer.Serialize(new { tipo = "preferencias", cores = ajustes.VisorCores, ordem = ajustes.VisorOrdem }, JsonVisor));

    /// <summary>"Cor…" de uma camada: o seletor de cores do Windows num painel junto ao botão.</summary>
    void EscolherCorDaCamada(string id, string nome, string? atual, FrameworkElement alvo)
    {
        var seletor = new ColorPicker { IsAlphaEnabled = false, IsMoreButtonVisible = false, ColorSpectrumShape = ColorSpectrumShape.Ring };
        if (Pincel(atual) is { Color.A: > 0 } p) seletor.Color = p.Color;
        var aplicar = new Button { Content = "Aplicar", Style = (Style)Application.Current.Resources["PmvniBotaoPrimarioStyle"] };
        IconeDeAcao.SetGlifo(aplicar, Glifos.Marca);
        var padrao = new Button { Content = "Cor padrão", IsEnabled = ajustes.VisorCores.ContainsKey(id) };
        IconeDeAcao.SetGlifo(padrao, Glifos.Restaurar);
        Dicas.Aplicar(aplicar, "Aplicar cor", $"Guarda a cor escolhida para a camada {nome} no mapa.");
        Dicas.Aplicar(padrao, "Cor padrão", $"Restaura a cor original da camada {nome} no mapa.");
        aplicar.HorizontalAlignment = padrao.HorizontalAlignment = HorizontalAlignment.Stretch;
        var botoes = new GradeAdaptavel { MaxColunas = 2, LarguraMinima = 128, Espaco = 8, Children = { aplicar, padrao } };
        var painel = new StackPanel { Spacing = 12, Width = 320 };
        painel.Children.Add(new TextBlock { Text = "Cor de " + nome, Style = (Style)Application.Current.Resources["PmvniTextoForte"] });
        painel.Children.Add(seletor);
        painel.Children.Add(botoes);
        var flyout = PartesDoMotor.CriarFlyout(painel, Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Right);
        aplicar.Click += (_, _) =>
        {
            var c = seletor.Color;
            DefinirCorDaCamada(id, $"#{c.R:x2}{c.G:x2}{c.B:x2}");
            flyout.Hide();
        };
        padrao.Click += (_, _) => { DefinirCorDaCamada(id, null); flyout.Hide(); };
        flyout.ShowAt(alvo);
    }

    void DefinirCorDaCamada(string id, string? cor)
    {
        if (cor is null) ajustes.VisorCores.Remove(id);
        else if (Ajustes.CorDoVisor(cor) is { } valida) ajustes.VisorCores[id] = valida;
        SalvarAjustes();
        CoreVisor?.PostWebMessageAsJson(JsonSerializer.Serialize(new { tipo = "cor", id, cor = cor is null ? null : Ajustes.CorDoVisor(cor) }, JsonVisor));
    }

    /// <summary>Arrastar a linha de uma camada pela alça (2026-11-29): a linha acompanha o ponteiro, as outras abrem espaço e, ao soltar,
    /// a lista fica na ordem nova e o mapa redesenha (a ordem fica nos ajustes). Esc ou a perda do ponteiro desfaz.</summary>
    void LigarArrasteDaCamada(Border alca, Grid linha, List<(string Id, Grid Linha)> lista)
    {
        uint? ponteiro = null;
        double inicioY = 0;
        int destino = -1;
        var lista2 = I.ListaCamadasVisor;
        int Indice() => lista.FindIndex(x => ReferenceEquals(x.Linha, linha));
        double Topo(Grid g) => g.TransformToVisual(lista2).TransformPoint(default).Y - (g.RenderTransform is Microsoft.UI.Xaml.Media.TranslateTransform t ? t.Y : 0);
        void Deslocar(Grid g, double y)
        {
            if (g.RenderTransform is not Microsoft.UI.Xaml.Media.TranslateTransform t) g.RenderTransform = t = new();
            t.Y = y;
        }
        void Limpar()
        {
            foreach (var (_, g) in lista) { Deslocar(g, 0); Canvas.SetZIndex(g, 0); g.Opacity = 1; }
            ponteiro = null; destino = -1;
        }
        alca.PointerPressed += (_, e) =>
        {
            if (ponteiro is not null || !e.GetCurrentPoint(alca).Properties.IsLeftButtonPressed || !alca.CapturePointer(e.Pointer)) return;
            ponteiro = e.Pointer.PointerId;
            inicioY = e.GetCurrentPoint(lista2).Position.Y;
            destino = Indice();
            Canvas.SetZIndex(linha, 1);
            linha.Opacity = .85;
            e.Handled = true;
        };
        alca.PointerMoved += (_, e) =>
        {
            if (ponteiro != e.Pointer.PointerId) return;
            var d = Indice();
            if (d < 0) return;
            var dy = e.GetCurrentPoint(lista2).Position.Y - inicioY;
            Deslocar(linha, dy);
            // o destino: quantas das outras linhas têm o meio acima do meio da linha arrastada
            var altura = linha.ActualHeight;
            var meio = Topo(linha) + altura / 2 + dy;
            var t = 0;
            for (var i = 0; i < lista.Count; i++)
                if (i != d && Topo(lista[i].Linha) + lista[i].Linha.ActualHeight / 2 < meio) t++;
            destino = t;
            for (var i = 0; i < lista.Count; i++)
                if (i != d) Deslocar(lista[i].Linha, t > d && i > d && i <= t ? -altura : t < d && i >= t && i < d ? altura : 0);
            e.Handled = true;
        };
        alca.PointerReleased += (_, e) =>
        {
            if (ponteiro != e.Pointer.PointerId) return;
            var d = Indice();
            var t = destino;
            alca.ReleasePointerCapture(e.Pointer);
            Limpar();
            e.Handled = true;
            if (d < 0 || t < 0 || t == d) return;
            // a linha muda de lugar no painel já (sem esperar a lista nova do mapa) e a ordem vai para o mapa
            var alvo = lista[t].Linha;
            var item = lista[d];
            lista2.Children.Remove(linha);
            lista2.Children.Insert(lista2.Children.IndexOf(alvo) + (t > d ? 1 : 0), linha);
            lista.RemoveAt(d);
            lista.Insert(t, item);
            DefinirOrdemDasCamadas(lista.Select(x => x.Id).ToList());
        };
        alca.PointerCaptureLost += (_, e) => { if (ponteiro == e.Pointer.PointerId) Limpar(); };
        alca.PointerCanceled += (_, e) => { if (ponteiro == e.Pointer.PointerId) Limpar(); };
    }

    /// <summary>A ordem das camadas, de cima para baixo: guardada nos ajustes e mandada ao mapa, que redesenha e devolve a lista nova.</summary>
    void DefinirOrdemDasCamadas(List<string> ordem)
    {
        ajustes.VisorOrdem.Clear();
        ajustes.VisorOrdem.AddRange(ordem);
        SalvarAjustes();
        CoreVisor?.PostWebMessageAsJson(JsonSerializer.Serialize(new { tipo = "ordem", ids = ordem }, JsonVisor));
    }

    /// <summary>Mostra a ficha no painel nativo (null limpa: nenhum lote selecionado).</summary>
    void MostrarFichaNativa(FichaLote? f, string? mensagem = null)
    {
        viaDoRelatorio = null;
        I.RelatorioVia.Visibility = Visibility.Collapsed;
        I.RotuloFichaVisor.Text = f?.Edificacao == true ? "Edificação selecionada" : "Lote selecionado";
        I.BotaoGoogleFicha.Visibility = I.BotaoCopiarFicha.Visibility = Visibility.Visible;
        StatusDaFicha(null);
        fichaVisorAtual = f;
        if (f is null) ExibirDestinoStreetView(null);
        I.ProgressoFichaVisor.IsActive = false;
        I.LinhasFichaVisor.Children.Clear();
        I.TituloFichaVisor.Visibility = f is null ? Visibility.Collapsed : Visibility.Visible;
        I.AcoesFichaVisor.Visibility = f is null ? Visibility.Collapsed : Visibility.Visible;
        I.VazioFichaVisor.Visibility = f is null ? Visibility.Visible : Visibility.Collapsed;
        I.TextoFichaVazia.Text = mensagem ?? "Clique num lote do mapa ou procure a inscrição para ver os dados do cadastro e da base.";
        if (f is null) return;
        I.TituloFichaVisor.Text = f.InscricaoFormatada.Length > 0 ? f.InscricaoFormatada : "Sem inscrição no desenho";
        I.BotaoRelatorioFicha.Visibility = f.PodeGerarRelatorio ? Visibility.Visible : Visibility.Collapsed;
        foreach (var l in f.Linhas) AdicionarLinhaFicha(l);
    }

    /// <summary>Estado da consulta ao GPI no alto da ficha: com <paramref name="consultando"/>, o anel e "Consultando GPI…"; sem texto, some.</summary>
    void StatusDaFicha(string? texto, bool consultando = false, bool alerta = false)
    {
        I.StatusFichaVisor.Visibility = texto is null ? Visibility.Collapsed : Visibility.Visible;
        I.AnelStatusFichaVisor.IsActive = consultando;
        I.AnelStatusFichaVisor.Visibility = consultando ? Visibility.Visible : Visibility.Collapsed;
        I.IconeStatusFichaVisor.Visibility = consultando ? Visibility.Collapsed : Visibility.Visible;
        I.IconeStatusFichaVisor.Glyph = alerta ? Glifos.Alerta : Glifos.Cadastro;
        I.IconeStatusFichaVisor.Foreground = alerta ? (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCautionBrush"] : null;
        if (!alerta) I.IconeStatusFichaVisor.ClearValue(FontIcon.ForegroundProperty);
        I.TextoStatusFichaVisor.Text = texto ?? "";
    }

    /// <summary>A ficha do logradouro clicado (2026-12-02): o mesmo painel e o mesmo layout da ficha do lote (rótulo à esquerda, valor
    /// à direita com o selo da fonte), um grupo por registro do SQLink e o relatório da rua nas ações.</summary>
    void MostrarFichaVia(string nome, string origem, IReadOnlyList<MobilidadePmu.Registro> registros, TrechoLogradouro? trecho)
    {
        MostrarFichaNativa(null);
        I.RotuloFichaVisor.Text = "Logradouro selecionado";
        I.TituloFichaVisor.Text = nome;
        I.TituloFichaVisor.Visibility = Visibility.Visible;
        I.VazioFichaVisor.Visibility = Visibility.Collapsed;
        I.AcoesFichaVisor.Visibility = Visibility.Visible;
        I.BotaoRelatorioFicha.Visibility = I.BotaoGoogleFicha.Visibility = I.BotaoCopiarFicha.Visibility = Visibility.Collapsed;
        AdicionarLinhaFicha(new("Origem", origem));
        if (trecho is not null)
        {
            AdicionarGrupoFicha("Eixo cadastral");
            foreach (var linha in trecho.DadosCadastrais())
                AdicionarLinhaFicha(new(linha.Rotulo, "(QGis) " + linha.Valor));
            AdicionarGrupoFicha("Levantamento viário");
            AdicionarLinhaFicha(new("Logradouro", "(SQLink) " + trecho.NomeSQLink));
        }
        if (registros.Count == 0) AdicionarLinhaFicha(new("SQLink", "Sem registros vinculados.", "alerta"));
        foreach (var r in registros)
        {
            AdicionarGrupoFicha(r.Id.Length > 0 ? $"{r.Tabela} · ID {r.Id}" : r.Tabela);
            foreach (var (campo, valor) in r.Atributos)
                if (!string.IsNullOrWhiteSpace(valor)) AdicionarLinhaFicha(new(campo.TrimEnd('?', ' '), "(SQLink) " + valor));
        }
    }

    /// <summary>O relatório da zona clicada no mapa (2026-12-17), no painel da ficha: índices urbanísticos (Anexo VI), usos do solo
    /// (Anexo V), notas e condições da zona, regras gerais e a fonte, com o atalho para a lei no site da Câmara (<see cref="ZonasPdm"/>).</summary>
    void MostrarFichaZona(string zonaDoMapa)
    {
        MostrarFichaNativa(null);
        var fonte = ZonasPdm.Fonte;
        var zona = ZonasPdm.Consultar(zonaDoMapa);
        I.RotuloFichaVisor.Text = "Zona · PDM de Venda Nova do Imigrante";
        I.TituloFichaVisor.Text = zona is null ? zonaDoMapa : $"{zona.Sigla} · {zona.Nome}";
        I.TituloFichaVisor.Visibility = Visibility.Visible;
        I.VazioFichaVisor.Visibility = Visibility.Collapsed;
        if (zona is null)
            AdicionarTextoFicha("Zona sem correspondência no quadro do PDM. Confira a sigla e o zoneamento na legislação municipal.", alerta: true);
        else
        {
            AdicionarGrupoFicha("Índices urbanísticos · Anexo VI");
            // Nas zonas naturais, a primeira nota explica o regime aplicável antes da consulta aos índices.
            if (zona.SemQuadroNoAnexoVI)
                AdicionarTextoFicha($"O Anexo VI não fixa índices para {zona.Sigla}. {zona.Observacoes.FirstOrDefault()}");
            foreach (var (campo, linha) in zona.IndicesDaFicha()) AdicionarLinhaFicha(linha, campo);
            AdicionarGrupoFicha("Usos do solo · Anexo V");
            var consulta = new HyperlinkButton
            {
                Content = "Consultar grupos e atividades", Padding = MotorInterface.RecuoLinkLista,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            consulta.Click += async (_, _) => await TentarAsync(() => ConsultarUsosAsync(zona));
            I.LinhasFichaVisor.Children.Add(consulta);
            foreach (var linha in zona.Usos) AdicionarLinhaFicha(linha);
            AdicionarGrupoFicha($"Condições e observações · {zona.Sigla}");
            foreach (var nota in zona.Observacoes.Skip(zona.SemQuadroNoAnexoVI ? 1 : 0)) AdicionarTextoFicha(nota);
        }
        AdicionarGrupoFicha("Regras gerais do PDM");
        foreach (var regra in fonte.RegrasGerais) AdicionarTextoFicha(regra);
        AdicionarGrupoFicha($"Fonte · versão de {fonte.Versao}");
        AdicionarTextoFicha(fonte.Fonte);
        if (zona is not null) AdicionarTextoFicha(zona.Referencia);
        if (fonte.Url is { } lei)
            I.LinhasFichaVisor.Children.Add(new HyperlinkButton
            {
                Content = "Abrir a lei no site da Câmara", NavigateUri = lei, Padding = MotorInterface.RecuoLinkLista, Margin = new Thickness(0, 6, 0, 0),
            });
    }

    async Task ConsultarUsosAsync(ZonaPdm zona)
    {
        var consulta = new ConsultaUsosPdm();
        void Ajustar()
        {
            consulta.Width = Math.Clamp(Raiz.ActualWidth - 112, 280, 940);
            consulta.Height = Math.Clamp(Raiz.ActualHeight - 238, 230, 552);
        }
        void AoRedimensionar(object sender, SizeChangedEventArgs e) => Ajustar();
        Ajustar();
        consulta.Carregar(zona);
        var dialogo = new ContentDialog
        {
            Title = $"Usos do solo · {zona.Sigla}", Content = consulta, CloseButtonText = "Fechar"
        };
        dialogo.Resources["ContentDialogMaxWidth"] = 1000d;
        dialogo.Resources["ContentDialogMaxHeight"] = 860d;
        Raiz.SizeChanged += AoRedimensionar;
        try { await filaDialogos.MostrarAsync(dialogo, Glifos.Mapa); }
        finally { Raiz.SizeChanged -= AoRedimensionar; }
    }

    /// <summary>Um parágrafo na ficha (notas e regras do PDM): texto corrido, selecionável, na largura do painel.</summary>
    void AdicionarTextoFicha(string texto, bool alerta = false)
    {
        var paragrafo = new TextBlock
        {
            Text = texto, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Margin = new Thickness(0, 6, 0, 2),
            Style = (Style)Application.Current.Resources["PmvniTextoCorpo"],
        };
        if (alerta) paragrafo.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCautionBrush"];
        I.LinhasFichaVisor.Children.Add(paragrafo);
    }

    void AdicionarGrupoFicha(string titulo) =>
        I.LinhasFichaVisor.Children.Add(new TextBlock
        {
            Text = titulo, Margin = new Thickness(0, 16, 0, 4), TextWrapping = TextWrapping.Wrap, FontSize = Tipografia.Subtitulo,
            Style = (Style)Application.Current.Resources["PmvniTextoForte"],
        });

    void AdicionarLinhaFicha(LinhaFicha l, string? campoDoIndice = null)
    {
        {
            var indice = campoDoIndice is not null;
            var linha = new Grid
            {
                ColumnSpacing = indice ? 8 : 12, Padding = indice ? new Thickness(0, 5, 0, 5) : new Thickness(0, 7, 0, 7),
                BorderThickness = MotorInterface.BordaInferior,
                BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"],
            };
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(indice ? 0.56 : 0.42, GridUnitType.Star) });
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(indice ? 0.44 : 0.58, GridUnitType.Star) });
            var rotulo = new TextBlock { Text = l.Rotulo, Style = (Style)Application.Current.Resources["PmvniPainelRotulo"] };
            if (campoDoIndice is not null && campoDoIndice != l.Rotulo)
            {
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(rotulo, campoDoIndice);
                ToolTipService.SetToolTip(rotulo, campoDoIndice);
            }
            var valor = new TextBlock { Text = l.Valor, Style = (Style)Application.Current.Resources[l.Tom is null && !indice ? "PmvniPainelValor" : "PmvniPainelValorForte"], TextAlignment = TextAlignment.Right };
            if (l.Tom is { } tom)
                valor.Style = (Style)Application.Current.Resources[tom switch
                {
                    "erro" => "PmvniUsoProibido",
                    "alerta" => "PmvniUsoCondicionado",
                    _ => "PmvniUsoPermitido",
                }];
            FrameworkElement conteudo = valor;
            var fonte = l.Valor.StartsWith("(BCI) ") ? "BCI" : l.Valor.StartsWith("(QGis) ") ? "QGIS" : l.Valor.StartsWith("(SQLink) ") ? "SQLink" : null;
            if (fonte is not null)
            {
                valor.Text = l.Valor[(fonte.Length + 3)..];
                var azul = Microsoft.UI.ColorHelper.FromArgb(255, 22, 79, 130);
                var selo = new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Right, CornerRadius = MotorInterface.RaioEtiqueta,
                    Padding = new Thickness(5, 0, 5, 0), BorderThickness = MotorInterface.Borda,
                    BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 138, 185, 222)),
                    Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 226, 240, 252)),
                    Child = new TextBlock { Text = fonte, FontSize = Tipografia.IndicadorCompacto, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(azul) }
                };
                var grupo = new StackPanel { Spacing = 2 };
                grupo.Children.Add(selo);
                grupo.Children.Add(valor);
                conteudo = grupo;
            }
            Grid.SetColumn(conteudo, 1);
            linha.Children.Add(rotulo);
            linha.Children.Add(conteudo);
            I.LinhasFichaVisor.Children.Add(linha);
        }
    }

    /// <summary>Mostra a vista escolhida no seletor (Pesquisa ou Visualizador QGIS); o mapa é preparado na primeira vez.</summary>
    async Task MostrarVistaDeImoveisAsync(BaseQgis? conferida = null)
    {
        if (relatorioAberto is not null) return; // com o relatório à vista, o seletor fica escondido
        var visor = VisorAtivo;
        if (!visor) CancelarRelatorioTerreno();
        Faixa.Habilitar(ComandosApp.ImoveisDemarcar, PodeDemarcarTerreno);
        var google = GoogleMapsAtivo;
        I.VistaPesquisa.Visibility = visor || google ? Visibility.Collapsed : Visibility.Visible;
        I.VistaVisor.Visibility = visor ? Visibility.Visible : Visibility.Collapsed;
        I.VistaGoogleMaps.Visibility = google ? Visibility.Visible : Visibility.Collapsed;
        if (google)
        {
            // Voltar à aba não recarrega: só um pedido novo (a ficha do lote) ou a primeira abertura navega.
            if (urlGoogleMapsPendente is { } pedido) { urlGoogleMapsPendente = null; await NavegarGoogleMapsAsync(pedido); }
            else if (I.NavegadorGoogleMaps.CoreWebView2 is null) await NavegarGoogleMapsAsync(await UrlGoogleMapsAsync());
            return;
        }
        if (!visor) return;
        if (abrindoVisor is { IsCompleted: false } emCurso) { await emCurso; return; }
        await (abrindoVisor = AbrirVisorAsync(conferida));
    }

    async Task AbrirVisorAsync(BaseQgis? conferida = null)
    {
        try
        {
            var b = conferida;
            if (b is null || !ReferenceEquals(b, baseImoveis))
            {
                var pasta = await PastaQgisEmUsoAsync();
                if (fechada || !VisorAtivo) return;
                if (pasta is null) { MostrarVazioVisor("A base QGIS está indisponível. Confira as duas pastas em Ajustes › Pastas e fontes de dados.", false); return; }
                if (baseImoveis is null) MostrarVazioVisor("Lendo a base QGIS…", true);
                b = await CarregarBaseAsync(pasta);
                if (fechada || !VisorAtivo) return;
                if (b is null) { MostrarVazioVisor("A base QGIS não pôde ser lida. Confira a pasta em Ajustes e use Ler a base de novo.", false); return; }
            }
            if (CoreVisor is not null && ReferenceEquals(baseDoVisor, b) && camadasVisor.Atual is { IsFaulted: false, IsCanceled: false })
            {
                // A base pode voltar a ficar acessível depois de um aviso temporário.
                I.VazioVisor.Visibility = Visibility.Collapsed;
                I.ProgressoVisor.IsActive = false;
                return;
            }
            _ = camadasVisor.Obter(b);
            MostrarVazioVisor("Preparando o mapa…", true);
            I.HostVisor.Visibility = Visibility.Visible;
            var core = await GarantirVisorAsync();
            if (fechada) return;
            // 2026-11-28: "Ler a base de novo" (ou pasta nova) durante a criação do WebView2 esqueceu as camadas desta base: abre de novo
            // com a base atual, em vez de navegar com camadas que não existem mais (mapa vazio).
            if (!ReferenceEquals(baseImoveis, b) || !ReferenceEquals(camadasVisor.Base, b))
            {
                if (VisorAtivo && relatorioAberto is null) await AbrirVisorAsync(baseImoveis);
                return;
            }
            referenciasStreetView = null;
            ExibirDestinoStreetView(null);
            visorPronto = false;
            if (ajustes.AnteciparSites) PrepararGpiEmSegundoPlano();
            I.VazioVisor.Visibility = Visibility.Collapsed;
            I.ProgressoVisor.IsActive = false;
            core.Navigate(UrlDoVisor);
            baseDoVisor = b;
        }
        catch (Exception e)
        {
            RegistroErros.Gravar("imoveis.visor", e);
            MostrarFalhaDoVisor("O Visualizador QGIS não abriu: " + e.Message);
        }
    }

    void MostrarFalhaDoVisor(string mensagem)
    {
        // A página pode continuar aberta com os dados antigos ou seu próprio aviso de erro.
        // Mantém o WebView para tentar de novo, deixando só o aviso nativo à vista.
        LimparEstadoDoVisor();
        I.HostVisor.Visibility = Visibility.Collapsed;
        MostrarVazioVisor(mensagem, false);
    }

    void MostrarVazioVisor(string texto, bool trabalhando)
    {
        I.VazioVisor.Visibility = Visibility.Visible;
        I.TextoVazioVisor.Text = texto;
        I.ProgressoVisor.IsActive = trabalhando;
        I.ProgressoVisor.Visibility = trabalhando ? Visibility.Visible : Visibility.Collapsed;
    }

    async Task<CoreWebView2> GarantirVisorAsync()
    {
        if (CoreVisor is { } pronto) return pronto;
        var ambiente = await AmbienteDaTelaAsync();
        var escuro = Raiz.ActualTheme == ElementTheme.Dark;
        var web = new WebView2 { DefaultBackgroundColor = escuro ? Windows.UI.Color.FromArgb(255, 32, 32, 32) : Windows.UI.Color.FromArgb(255, 243, 243, 243) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(web, "Visualizador QGIS");
        I.HostVisor.Children.Add(web);
        I.HostVisor.UpdateLayout();
        try
        {
            await web.EnsureCoreWebView2Async(ambiente, FabricaWebView2.OpcoesController(ambiente));
            MotorInterface.Acompanhar(web);
            await DicasWeb.InstalarAsync(web.CoreWebView2!);
        }
        catch { I.HostVisor.Children.Remove(web); web.Close(); throw; }
        webVisor = web;
        AtualizarMemoriaWeb();
        var core = web.CoreWebView2!;
        var cfg = core.Settings;
        cfg.AreDefaultContextMenusEnabled = false;
        cfg.IsStatusBarEnabled = false;
        cfg.IsZoomControlEnabled = false;
        cfg.AreBrowserAcceleratorKeysEnabled = false;
        cfg.IsGeneralAutofillEnabled = false;
        cfg.IsPasswordAutosaveEnabled = false;
        cfg.AreHostObjectsAllowed = false;
        cfg.IsWebMessageEnabled = true;
#if DEBUG
        cfg.AreDevToolsEnabled = true;
#else
        cfg.AreDevToolsEnabled = false;
#endif
        await AplicarTemaWebViewAsync(core, escuro);

        // A página e as camadas vêm da memória; o resto (só os ladrilhos do satélite) vai à rede normalmente.
        core.AddWebResourceRequestedFilter("https://" + HostDoVisor + "/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += async (_, e) =>
        {
            if (fechada || !ReferenceEquals(webVisor, web)) return;
            var adiamento = e.GetDeferral();
            try
            {
                var caminho = new Uri(e.Request.Uri).AbsolutePath;
                var pasta = baseDoVisor?.Inventario.Pasta;
                var origemModelo = "";
                (byte[] Corpo, string Tipo)? r = caminho switch
                {
                    "/index.html" => (MotorInterface.Html("visor.html", DadosVisor.Pagina()), "text/html; charset=utf-8"),
                    "/cena3d.html" => (MotorInterface.Html("cena3d.html", DadosVisor.Recurso("cena3d.html")), "text/html; charset=utf-8"),
                    "/municipio3d.json" => (await Task.Run(() => DadosVisor.Municipio3dAsync(pasta,
                        () => origemModelo = "\r\nX-Pmvni-Modelo-3D: incorporado")), "application/json"),
                    "/trevos.json" or "/alturas.json" or "/lugares.json" => (DadosVisor.Recurso(caminho[1..]), "application/json; charset=utf-8"),
                    "/three.min.js" or "/lugares.js" or "/marcos.js" or "/mobiliario.js" or "/espacos.js" or "/detalhes.js"
                        => (DadosVisor.Recurso(caminho[1..]), "text/javascript; charset=utf-8"),
                    "/camadas.json" when camadasVisor.Atual is { } t => (await t, "application/json; charset=utf-8"),
                    _ => null,
                };
                if (fechada || !ReferenceEquals(webVisor, web)) return;
                e.Response = r is { } ok
                    ? ambiente.CreateWebResourceResponse(new MemoryStream(ok.Corpo, false).AsRandomAccessStream(), 200, "OK",
                        $"Content-Type: {ok.Tipo}\r\nCache-Control: no-store\r\nContent-Length: {ok.Corpo.Length}{origemModelo}")
                    : ambiente.CreateWebResourceResponse(null, 404, "Not Found", "Content-Type: text/plain");
            }
            catch (Exception x)
            {
                if (fechada || !ReferenceEquals(webVisor, web)) return;
                RegistroErros.Gravar("imoveis.visor.dados", x);
                try { e.Response = ambiente.CreateWebResourceResponse(null, 500, "Erro", "Content-Type: text/plain"); }
                catch (Exception erro) when (erro is InvalidOperationException or System.Runtime.InteropServices.COMException)
                { RegistroErros.Gravar("imoveis.visor.resposta", erro); }
            }
            finally
            {
                try { adiamento.Complete(); }
                catch (Exception erro) when (erro is InvalidOperationException or System.Runtime.InteropServices.COMException)
                { if (!fechada && ReferenceEquals(webVisor, web)) RegistroErros.Gravar("imoveis.visor.adiamento", erro); }
            }
        };
        core.NavigationStarting += (_, e) =>
        {
            if (string.Equals(e.Uri, UrlDoVisor, StringComparison.Ordinal) || e.Uri.StartsWith("about:", StringComparison.Ordinal)) return;
            e.Cancel = true;
        };
        core.NewWindowRequested += async (_, e) =>
        {
            e.Handled = true;
            if (!e.IsUserInitiated || !ReferenceEquals(webVisor, web) || fechada ||
                StreetViewVisor.ValidarLink(e.Uri) is not { } url) return;
            // Ao trocar de lugar, a página limpa a ficha antes de pedir a identificação do novo prédio.
            // Com a seleção ativa, o 3D e os lugares devem apontar para a mesma testada que o 2D.
            if (I.PainelFichaVisor.Visibility == Visibility.Visible && fichaVisorAtual is not null &&
                vistaDaRua is { } destino) url = destino.Url;
            await AbrirStreetViewAsync(url);
        };
        core.DownloadStarting += (_, e) => { e.Cancel = true; e.Handled = true; };
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.WebMessageReceived += async (_, e) =>
        {
            if (!ReferenceEquals(webVisor, web) || fechada || baseDoVisor is null) return;
            if (!Uri.TryCreate(e.Source, UriKind.Absolute, out var origem) || !string.Equals(origem.Host, HostDoVisor, StringComparison.OrdinalIgnoreCase)) return;
            try { await AoReceberDoVisorAsync(e.WebMessageAsJson); }
            catch (Exception x) { RegistroErros.Gravar("imoveis.visor.mensagem", x); }
        };
        core.NavigationCompleted += (_, e) =>
        {
            if (e.IsSuccess || e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
            if (!ReferenceEquals(webVisor, web) || fechada) return;
            RegistroErros.Gravar("imoveis.visor.navegacao", new InvalidOperationException(e.WebErrorStatus.ToString()));
            MostrarFalhaDoVisor($"O mapa não abriu ({e.WebErrorStatus}). Use Ler a base de novo na faixa.");
        };
        // 2026-11-28: o processo do WebView2 caiu: este mapa é descartado e um novo é criado na próxima abertura da aba.
        core.ProcessFailed += (_, e) =>
        {
            if (e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited
                or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)) return;
            RegistroErros.Gravar("imoveis.visor.processo", new InvalidOperationException("Processo do WebView2 falhou: " + e.ProcessFailedKind + "."));
            if (!ReferenceEquals(webVisor, web) || fechada) return;
            DescartarWebDoVisor();
            MostrarVazioVisor("O mapa parou de responder. Mude para a Pesquisa e volte ao Visualizador QGIS para abri-lo de novo.", false);
        };
        return core;
    }

    CancellationTokenSource? buscaCadastroVisor;

    async Task AoReceberDoVisorAsync(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var m = doc.RootElement;
        if (m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("tipo", out var tipo)) return;
        switch (tipo.GetString())
        {
            case "instrucoesTerreno":
                MostrarMensagem(InfoBarSeverity.Informational, "Demarcar terreno", "Clique nos vértices. Enter ou duplo clique fecha o polígono e gera o relatório. Para cancelar, clique novamente na ferramenta.");
                break;
            case "regiaoLimpa":
                CancelarRelatorioTerreno();
                break;
            case "regiaoIncompleta":
                CancelarRelatorioTerreno();
                MostrarMensagem(InfoBarSeverity.Warning, "Demarcar terreno", "Marque pelo menos três vértices.");
                break;
            case "relatorioTerreno" when PodeDemarcarTerreno && baseDoVisor is { } baseTerreno && m.TryGetProperty("pontos", out var pontos):
                CancelarRelatorioTerreno();
                if (TerrenoNoMapa.VerticesDaPagina(pontos) is not { } vertices)
                {
                    CoreVisor?.PostWebMessageAsJson("""{"tipo":"revisarRegiao"}""");
                    MostrarMensagem(InfoBarSeverity.Warning, "Demarcar terreno", "Confira os vértices e tente novamente.");
                    break;
                }
                var pedidoTerreno = ++pedidoRelatorioImoveis;
                relatorioTerrenoPendente = pedidoTerreno;
                try
                {
                    if (!await ConferirBaseDoRelatorioAsync(baseTerreno, pedidoTerreno) || !VisorAtivo)
                    {
                        if (pedidoTerreno == pedidoRelatorioImoveis) CoreVisor?.PostWebMessageAsJson("""{"tipo":"revisarRegiao"}""");
                        break;
                    }
                    var html = await Task.Run(() => RelatorioHtml.GerarTerreno(baseTerreno, IndicacaoTerreno.DaRegiao(vertices),
                        Pmvni.Composicao.ModeloOficial.LerArquivo("brasao.png")));
                    if (fechada || pedidoTerreno != pedidoRelatorioImoveis || !VisorAtivo || !ReferenceEquals(baseTerreno, baseDoVisor)) break;
                    CoreVisor?.PostWebMessageAsJson("""{"tipo":"fimRelatorioTerreno"}""");
                    relatorioDoVisor = true;
                    relatorioAberto = "Terreno demarcado";
                    registroAberto = null;
                    MostrarVistaDoRelatorioDeImoveis();
                    I.TituloRelatorio.Text = "Relatório de terreno demarcado";
                    I.TextoVoltar.Text = "Voltar ao mapa";
                    I.BotaoCotas.Visibility = Visibility.Collapsed;
                    AtualizarComandosDeImoveis();
                    var leitor = await GarantirLeitorImoveisAsync();
                    if (fechada || pedidoTerreno != pedidoRelatorioImoveis || !ReferenceEquals(baseTerreno, baseDoVisor))
                    {
                        if (I.VistaRelatorio.Visibility != Visibility.Visible) FecharLeitorImoveis();
                        break;
                    }
                    NavegarRelatorioImoveis(leitor, html);
                }
                catch (Exception erro)
                {
                    if (!fechada && pedidoTerreno == pedidoRelatorioImoveis && VisorAtivo && ReferenceEquals(baseTerreno, baseDoVisor))
                    {
                        CoreVisor?.PostWebMessageAsJson("""{"tipo":"revisarRegiao"}""");
                        MostrarMensagem(InfoBarSeverity.Warning, "Relatório do terreno", erro.Message);
                    }
                }
                finally { if (relatorioTerrenoPendente == pedidoTerreno) relatorioTerrenoPendente = null; }
                break;
            case "buscarLotes" when baseDoVisor is { } cadastro &&
                m.TryGetProperty("valor", out var valor) && valor.ValueKind == JsonValueKind.String &&
                m.TryGetProperty("busca", out var busca) && busca.TryGetInt32(out var numeroBusca):
            {
                buscaCadastroVisor?.Cancel();
                using var consulta = new CancellationTokenSource();
                buscaCadastroVisor = consulta;
                var termo = valor.GetString()!;
                try
                {
                    var lotes = await Task.Run(() => cadastro.BuscarLotesNoCadastro(termo, consulta.Token), consulta.Token);
                    if (!consulta.IsCancellationRequested && ReferenceEquals(cadastro, baseDoVisor))
                        CoreVisor?.PostWebMessageAsJson(JsonSerializer.Serialize(new { tipo = "lotesDaBusca", busca = numeroBusca,
                            lotes = lotes.Select(l => new { indice = l.Posicao, rotulo = l.Rotulo }) }, JsonVisor));
                }
                catch (OperationCanceledException) when (consulta.IsCancellationRequested) { }
                finally { if (ReferenceEquals(buscaCadastroVisor, consulta)) buscaCadastroVisor = null; }
                break;
            }
            case "modo3d":
                visorEm3d = m.GetProperty("ativo").GetBoolean();
                if (visorEm3d) CancelarRelatorioTerreno();
                AtualizarVisibilidadeDaFicha(m.GetProperty("temSelecao").GetBoolean());
                break;
            case "selecaoExibida" when m.TryGetProperty("pedido", out var idSelecao) && idSelecao.TryGetInt64(out var pedidoSelecao):
                if (selecaoPendenteVisor?.Pedido != pedidoSelecao) break;
                selecaoPendenteVisor = null;
                selecaoEnviadaVisor = null;
                if (!m.GetProperty("encontrada").GetBoolean())
                    MostrarAvisoImoveis(InfoBarSeverity.Warning, "Terreno indisponível no mapa", "A camada carregada não contém a geometria escolhida.");
                break;
            case "erroCarga":
                var motivo = m.TryGetProperty("mensagem", out var erroCarga) ? erroCarga.GetString() : "Camadas indisponíveis.";
                RegistroErros.Gravar("imoveis.visor.dados", new InvalidOperationException(motivo));
                MostrarFalhaDoVisor("Não foi possível carregar as camadas. Abra o mapa novamente para tentar de novo.");
                break;
            case "pronto":
                visorPronto = true;
                // O canvas e o iframe estão fora do fundo que o AcrylicBrush do WinUI
                // consegue desfocar. A página pinta o material sob as molduras nativas.
                if (CoreVisor is not null)
                {
                    I.PainelCamadasVisor.Background = I.PainelFichaVisor.Background =
                        (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["PmvniFundoTransparente"];
                    // A sombra externa acompanha o recorte CSS. Uma sombra XAML
                    // sob o controle transparente escureceria o vidro já composto.
                    foreach (var elemento in new UIElement[] { I.PainelCamadasVisor, I.PainelFichaVisor,
                        I.AlternarCamadasVisor, I.AlternarSateliteVisor, I.AbrirStreetViewVisor })
                    {
                        if (sombrasLocaisVisor.TryAdd(elemento, elemento.ReadLocalValue(UIElement.ShadowProperty)
                            as Microsoft.UI.Xaml.Media.Shadow)) elemento.Shadow = null;
                    }
                }
                DisporPaineisDoVisor();
                if (ajustes.VisorCores.Count > 0 || ajustes.VisorOrdem.Count > 0) EnviarPreferenciasDoVisor();
                EnviarSelecaoPendenteAoVisor();
                break;
            case "camadas" when m.TryGetProperty("lista", out var lista) && lista.ValueKind == JsonValueKind.Array:
                MontarCamadasDoVisor(lista);
                break;
            case "sateliteErro" when I.AlternarSateliteVisor.IsChecked == true:
                I.NotaCamadasVisor.Text = notaBaseVisor + "\nA imagem de satélite não carregou. Confira a internet.";
                break;
            case "focarBusca":
                if (I.AlternarCamadasVisor.IsChecked == true)
                {
                    I.AlternarCamadasVisor.IsChecked = false;
                    DisporPaineisDoVisor();
                }
                break;
            case "loteamento" when m.TryGetProperty("nome", out var nomeLoteamento):
                CancelarRelatorioTerreno();
                CancelarConsultaFichaVisor();
                pedidoFichaVisor++;
                I.RolagemFichaVisor.ChangeView(null, 0, null, true);
                MostrarFichaNativa(null);
                I.RotuloFichaVisor.Text = "Perímetro do loteamento";
                I.TituloFichaVisor.Text = nomeLoteamento.GetString() ?? "";
                I.TituloFichaVisor.Visibility = Visibility.Visible;
                I.VazioFichaVisor.Visibility = Visibility.Collapsed;
                AdicionarLinhaFicha(new("Origem", "Camada Loteamentos da base QGIS"));
                AtualizarVisibilidadeDaFicha(true);
                break;
            case "zona" when m.TryGetProperty("nome", out var nomeZona):
                // 2026-12-17: a tag da zona abre o que o PDM diz dela; nome nulo = outro clique na mesma tag (ou Esc) fechou o relatório.
                CancelarRelatorioTerreno();
                CancelarConsultaFichaVisor();
                pedidoFichaVisor++;
                I.RolagemFichaVisor.ChangeView(null, 0, null, true);
                if (nomeZona.ValueKind != JsonValueKind.String || nomeZona.GetString() is not { Length: > 0 and <= 60 } zonaDoMapa)
                {
                    MostrarFichaNativa(null);
                    AtualizarVisibilidadeDaFicha(false);
                    break;
                }
                MostrarFichaZona(zonaDoMapa);
                AtualizarVisibilidadeDaFicha(true);
                break;
            case "viaPmu" when baseDoVisor is { } baseRua && m.TryGetProperty("nome", out var nomeVia):
                CancelarRelatorioTerreno();
                CancelarConsultaFichaVisor();
                pedidoFichaVisor++;
                var trecho = m.TryGetProperty("trechoQgis", out var refTrecho) && refTrecho.TryGetInt32(out var indiceTrecho)
                    ? baseRua.Mobilidade.TrechoDoEixo(indiceTrecho) : null;
                var ruaPmu = trecho?.Nome ?? nomeVia.GetString() ?? "";
                if (!m.TryGetProperty("utm",out var utm) || utm.GetArrayLength()!=2) break;
                var ponto = new NetTopologySuite.Geometries.Point(utm[0].GetDouble(),utm[1].GetDouble());
                var origem = m.TryGetProperty("origem",out var fonte) ? fonte.GetString() ?? "Eixo cadastral QGIS" : "Eixo cadastral QGIS";
                if (trecho is not null) origem = TrechoLogradouro.Fontes;
                var registros = trecho?.Registros ?? (m.TryGetProperty("refPmu",out var referencia) && referencia.TryGetInt32(out var indicePmu)
                    ? baseRua.Mobilidade.FeicaoSelecionada(indicePmu,ponto) : baseRua.Mobilidade.NoPonto(ruaPmu,ponto));
                if (registros.Count == 0 && baseRua.Mobilidade.Detalhes(ruaPmu) is { Count: >0 } peloNome)
                {
                    registros = peloNome;
                    origem += " · " + MobilidadePmu.Granularidade;
                }
                AtualizarVisibilidadeDaFicha(true);
                I.RolagemFichaVisor.ChangeView(null, 0, null, true);
                MostrarFichaVia(ruaPmu, origem, registros, trecho);
                var imagemRua = m.TryGetProperty("mapa", out var mapaRua) && mapaRua.GetString() is { } png &&
                    png.StartsWith("data:image/png;base64,", StringComparison.Ordinal) ? png : "";
                viaDoRelatorio = (ruaPmu, imagemRua, origem, registros, trecho);
                I.RelatorioVia.Visibility = Visibility.Visible;
                break;
            case "lote" or "edificacao" when m.TryGetProperty("i", out var i) && i.TryGetInt32(out var indice) && baseDoVisor is { } b:
                var edificacao = m.GetProperty("tipo").GetString() == "edificacao";
                CancelarRelatorioTerreno();
                var pedido = ++pedidoFichaVisor;
                I.RolagemFichaVisor.ChangeView(null, 0, null, true);
                AtualizarVisibilidadeDaFicha(indice >= 0);
                if (indice < 0) { CancelarConsultaFichaVisor(); MostrarFichaNativa(null); return; }   // clique fora de um lote
                MostrarFichaNativa(null, edificacao ? "Consultando a edificação…" : "Consultando o lote…");
                I.ProgressoFichaVisor.IsActive = true;
                FichaLote? ficha;
                try { ficha = await Task.Run(() => edificacao ? FichaVisor.MontarEdificacao(b, indice) : FichaVisor.Montar(b, indice)); }
                catch (Exception x)
                {
                    // 2026-11-28: uma falha ao montar a ficha não deixa o painel preso em "Consultando o lote…".
                    RegistroErros.Gravar("imoveis.visor.ficha", x);
                    if (ReferenceEquals(baseDoVisor, b) && pedido == pedidoFichaVisor) MostrarFichaNativa(null, "A ficha não pôde ser montada.");
                    return;
                }
                if (!ReferenceEquals(baseDoVisor, b) || pedido != pedidoFichaVisor) return;
                if (ficha is not null) _ = PrepararStreetViewAsync(b, ficha, pedido);
                if (ficha is not { NoCadastro: true })
                {
                    CancelarConsultaFichaVisor();
                    MostrarFichaNativa(ficha, ficha is null ? "Este lote não tem geometria na base." : null);
                    break;
                }
                var linhasBase = ficha.Linhas.Select(l => l.Rotulo.StartsWith("SQLink") ? l : l with { Valor = "(QGis) " + l.Valor }).ToList();
                // 2026-12-02: o BCI (GPI) é mais novo que a base QGIS: cada dado que ele traz substitui o da base, e o estado da consulta
                // fica no rótulo do alto da ficha. A ficha guardada aparece na hora; a consulta ao GPI só roda se ela for velha ou não existir.
                var guardada = FichaGuardada(ficha.Inscricao);
                var fresca = FichaFresca(guardada);
                MostrarFichaNativa(ficha with { Linhas = guardada is null ? linhasBase : DadosBci.Sobrepor(linhasBase, DadosBci.Linhas(guardada.Dados)) });
                if (fresca) { CancelarConsultaFichaVisor(); StatusDaFicha(TextoBci(guardada!.LidaEm)); break; }
                StatusDaFicha(guardada is null ? "Consultando GPI…" : TextoBci(guardada.LidaEm) + " · atualizando pelo GPI…", consultando: true);
                // Clicar de novo no MESMO lote não cancela a consulta dele (antes a ficha mostrava "Emissão cancelada" sem nova consulta).
                CancellationTokenSource cancelar;
                var criouCancelamento = false;
                var chaveFicha = ChaveBci.Estrita(ficha.Inscricao) ?? ficha.Inscricao;
                if (consultaFichaVisor is { IsCancellationRequested: false } emCurso && inscricaoDaConsultaFichaVisor == chaveFicha && leiturasFicha.ContainsKey(chaveFicha))
                    cancelar = emCurso;
                else
                {
                    CancelarConsultaFichaVisor();   // o lote anterior não segura mais a fila do GPI
                    cancelar = consultaFichaVisor = new CancellationTokenSource();
                    inscricaoDaConsultaFichaVisor = chaveFicha;
                    criouCancelamento = true;
                }
                // 2026-12-02: a ficha se completa enquanto o GPI responde (contribuinte, endereço e situação vêm no cabeçalho, antes das abas).
                FichaLote fichaBase = ficha;
                void Parcial(Dictionary<string, Dictionary<string, string>> dadosParciais)
                {
                    if (!ReferenceEquals(baseDoVisor, b) || pedido != pedidoFichaVisor) return;
                    var linhasBci = DadosBci.Linhas(dadosParciais);
                    if (linhasBci.Count == 0) return;
                    var posicao = I.RolagemFichaVisor.VerticalOffset;
                    var anteriores = guardada is null ? linhasBase : DadosBci.Sobrepor(linhasBase, DadosBci.Linhas(guardada.Dados));
                    MostrarFichaNativa(fichaBase with { Linhas = DadosBci.Sobrepor(anteriores, linhasBci) });
                    StatusDaFicha("Lendo o BCI no GPI…", consultando: true);
                    I.RolagemFichaVisor.ChangeView(null, posicao, null, true);
                }
                LeituraFicha leitura;
                try { leitura = await FichaCadastralAsync(ficha.Inscricao, cancelar.Token, Parcial); }
                finally
                {
                    if (criouCancelamento)
                    {
                        if (ReferenceEquals(consultaFichaVisor, cancelar)) { consultaFichaVisor = null; inscricaoDaConsultaFichaVisor = null; }
                        cancelar.Dispose();
                    }
                }
                if (!ReferenceEquals(baseDoVisor, b) || pedido != pedidoFichaVisor) return;
                var rolagem = I.RolagemFichaVisor.VerticalOffset;
                if (leitura.Aviso is null)
                {
                    MostrarFichaNativa(ficha with { Linhas = DadosBci.Sobrepor(linhasBase, DadosBci.Linhas(leitura.Dados)) });
                    StatusDaFicha(TextoBci(leitura.LidaEm));
                }
                else
                {
                    if (guardada is null) MostrarFichaNativa(ficha with { Linhas = linhasBase });
                    else MostrarFichaNativa(ficha with { Linhas = DadosBci.Sobrepor(linhasBase, DadosBci.Linhas(guardada.Dados)) });
                    StatusDaFicha((guardada is null ? "GPI sem resposta: dados da base QGIS. " : TextoBci(guardada.LidaEm) + ". GPI sem resposta agora: ")
                        + leitura.Aviso.Replace("Não foi possível gerar o boletim. ", ""), alerta: true);
                }
                I.RolagemFichaVisor.ChangeView(null, rolagem, null, true);
                break;
            case "erro":
                RegistroErros.Gravar("imoveis.visor.pagina", new InvalidOperationException(m.TryGetProperty("mensagem", out var msg) ? msg.GetString() : "erro"));
                break;
        }
    }

    /// <summary>"No mapa" de uma linha da pesquisa: muda para o Visualizador QGIS e destaca o lote (ou os lotes) ligados ao registro.</summary>
    async Task MostrarNoVisorAsync(RegistroCadastro r)
    {
        if (baseImoveis is not { } b) return;
        var indices = FichaVisor.IndicesDosLotes(b, r);
        if (indices.Count == 0)
        {
            MostrarAvisoImoveis(InfoBarSeverity.Warning, "Sem lote no mapa", $"A inscrição {Inscricoes.Formatar(r.InscricaoMunicipal)} não tem lote desenhado na base.");
            return;
        }
        await MostrarSelecaoNoVisorAsync("mostrar", indices);
    }

    async Task MostrarSelecaoNoVisorAsync(string tipo, IReadOnlyList<int> indices)
    {
        selecaoPendenteVisor = (++proximoPedidoSelecaoVisor, tipo, indices);
        if (!VisorAtivo) I.AbasImoveis.SelectedItem = I.AbaVisor;   // o seletor troca a vista e prepara o mapa
        await MostrarVistaDeImoveisAsync();
        EnviarSelecaoPendenteAoVisor();
    }

    void EnviarSelecaoPendenteAoVisor()
    {
        if (!visorPronto || selecaoPendenteVisor is not { } selecao || CoreVisor is not { } core) return;
        if (selecaoEnviadaVisor == selecao.Pedido) return;
        core.PostWebMessageAsJson(JsonSerializer.Serialize(new { tipo = selecao.Tipo, indices = selecao.Indices, pedido = selecao.Pedido }, JsonVisor));
        selecaoEnviadaVisor = selecao.Pedido;
    }

    /// <summary>Abre a aba Google Maps no endereço pedido (a troca de aba navega; já na aba, navega direto).</summary>
    async Task MostrarGoogleMapsAsync(string url)
    {
        urlGoogleMapsPendente = url;
        if (!GoogleMapsAtivo) { I.AbasImoveis.SelectedItem = I.AbaGoogleMaps; return; }
        await MostrarVistaDeImoveisAsync();
    }

    /// <summary>Google Maps dentro do app (28/11/2026, como o GED e o GPI), no navegador interno com o perfil dos sites; as janelas novas
    /// que a página pede abrem na mesma vista.</summary>
    async Task NavegarGoogleMapsAsync(string url)
    {
        if (TravaDeProgramas.Permitidos is not null) return; // roteiro e autoteste: nada de rede
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return;
        var web = I.NavegadorGoogleMaps;
        try
        {
            // Uma inicialização só, mesmo com trocas rápidas de aba.
            await (iniciandoGoogleMaps ??= IniciarGoogleMapsAsync(web));
            web.CoreWebView2!.Navigate(u.AbsoluteUri);
        }
        catch (Exception e)
        {
            iniciandoGoogleMaps = null;
            RegistroErros.Gravar("imoveis.googlemaps", e);
            MostrarAvisoImoveis(InfoBarSeverity.Warning, "Google Maps", "O navegador interno não abriu o Google Maps: " + e.Message);
        }
    }

    Task? iniciandoGoogleMaps;

    static async Task IniciarGoogleMapsAsync(WebView2 web)
    {
        await web.EnsureCoreWebView2Async(await PaginaSites.Ambiente());
        var core = web.CoreWebView2!;
        core.NewWindowRequested += (_, e) => { e.Handled = true; core.Navigate(e.Uri); };
        // 2026-11-29: escala automática. O Google Maps é feito para telas largas; no espaço da aba os elementos ficavam grandes demais.
        // A página é montada com pelo menos LarguraGoogleMaps pixels CSS de largura e a imagem é reduzida para caber na aba (a mesma
        // emulação do modo dispositivo do navegador: os cliques continuam no lugar certo). Recalculada quando a aba muda de tamanho.
        async Task Ajustar()
        {
            try
            {
                var w = web.ActualWidth; var h = web.ActualHeight;
                if (w < 50 || h < 50) return;
                var k = EscalaGoogleMaps(w);
                var dpr = web.XamlRoot?.RasterizationScale ?? 1;
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                var json = k >= 0.999
                    ? null
                    : "{\"width\":" + Math.Round(w / k).ToString(inv) + ",\"height\":" + Math.Round(h / k).ToString(inv) +
                      ",\"deviceScaleFactor\":" + dpr.ToString(inv) + ",\"mobile\":false,\"scale\":" + k.ToString("0.####", inv) + "}";
                if (json is null) await core.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride", "{}");
                else await core.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride", json);
            }
            catch (Exception e) { RegistroErros.Gravar("imoveis.googlemaps.escala", e); }
        }
        web.SizeChanged += async (_, _) => await Ajustar();
        core.NavigationCompleted += async (_, _) => await Ajustar();
        await Ajustar();
    }

    /// <summary>Largura mínima, em pixels CSS, com que o Google Maps é montado (a de um monitor comum de notebook).</summary>
    const double LarguraGoogleMaps = 1600;

    /// <summary>A redução do Google Maps para a largura da aba (em pixels independentes de dispositivo): 1 quando a aba já é larga; no
    /// mínimo 0,65, para o texto continuar legível.</summary>
    internal static double EscalaGoogleMaps(double larguraDip) => Math.Clamp(larguraDip / LarguraGoogleMaps, 0.65, 1);

    /// <summary>O endereço do Google Maps: o lote selecionado no mapa; sem lote, o centro do mapa; sem mapa, o município.</summary>
    async Task<string> UrlGoogleMapsAsync()
    {
        var url = GoogleMaps.Municipio;
        if (fichaVisorAtual is { } f) url = GoogleMaps.Ponto(f.Lat, f.Lon);
        else if (visorPronto && CoreVisor is { } core)
        {
            try
            {
                var resposta = await core.ExecuteScriptAsync("JSON.stringify(window.estadoVisor ? window.estadoVisor() : null)");
                if (JsonSerializer.Deserialize<string>(resposta) is { } texto && texto != "null")
                {
                    using var doc = JsonDocument.Parse(texto);
                    url = GoogleMaps.Ponto(doc.RootElement.GetProperty("lat").GetDouble(), doc.RootElement.GetProperty("lon").GetDouble());
                }
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or System.Runtime.InteropServices.COMException)
            {
                RegistroErros.Gravar("imoveis.visor.google", e);
            }
        }
        return url;
    }

    /// <summary>A base mudou (pasta nova ou "Ler a base de novo"): o mapa esquece as camadas; a página é recarregada na próxima abertura.</summary>
    void InvalidarVisor()
    {
        camadasVisor.Invalidar();
        selecaoPendenteVisor = null;
        DescartarWebDoVisor();
        MostrarVazioVisor("", false);
    }

    /// <summary>Descarta os controles e consultas da página anterior. O pedido pendente da pesquisa pode ser reenviado ao recuperar a mesma base.</summary>
    void LimparEstadoDoVisor()
    {
        baseDoVisor = null;
        pedidoFichaVisor++;
        CancelarRelatorioTerreno();
        consultaFichaVisor?.Cancel();
        buscaCadastroVisor?.Cancel();
        selecaoEnviadaVisor = null;
        visorEm3d = false;
        visorPronto = false;
        I.PainelCamadasVisor.ClearValue(Panel.BackgroundProperty);
        I.PainelFichaVisor.ClearValue(Panel.BackgroundProperty);
        // As grades herdam a sombra do estilo. Os botões têm uma sombra local no XAML.
        foreach (var (elemento, sombra) in sombrasLocaisVisor)
            if (sombra is null) elemento.ClearValue(UIElement.ShadowProperty);
            else elemento.Shadow = sombra;
        sombrasLocaisVisor.Clear();
        I.AlternarCamadasVisor.IsChecked = false;
        AtualizarVisibilidadeDaFicha(false);
        referenciasStreetView = null;
        I.ListaCamadasVisor.Children.Clear();
        I.FiltroCamadasVisor.Text = "";
        caixaSatelite = null;
        MostrarFichaNativa(null);
    }

    /// <summary>Tira a página do mapa (o WebView2 sai e é fechado); a próxima abertura da aba cria outra. As camadas geradas ficam.</summary>
    void DescartarWebDoVisor()
    {
        LimparEstadoDoVisor();
        if (webVisor is { } web)
        {
            webVisor = null;
            I.HostVisor.Children.Remove(web);
            try { web.Close(); } catch (Exception e) { RegistroErros.Gravar("imoveis.visor", e); }
        }
    }

    void AtualizarVisibilidadeDaFicha(bool temSelecao)
    {
        I.PainelFichaVisor.Visibility = temSelecao ? Visibility.Visible : Visibility.Collapsed;
        DisporPaineisDoVisor();
    }

    void DisporPaineisDoVisor()
    {
        var ficha = I.PainelFichaVisor;
        var layout = new DisposicaoVisor(I.SuperficieMapaVisor.ActualWidth, I.SuperficieMapaVisor.ActualHeight,
            ficha.Visibility == Visibility.Visible, I.AlcaFichaVisor.Preferida, I.AlcaCamadasVisor.Preferida);
        ficha.Width = layout.LarguraFicha;
        // Em uma ficha baixa, os comandos rolam junto com os dados. Em uma ficha alta, ficam sempre à vista.
        var acoes = I.AcoesFichaVisor;
        Panel rodape = layout.RodapeFixo ? ficha : I.ConteudoFichaVisor;
        if (acoes.Parent is Panel origem && !ReferenceEquals(origem, rodape))
        {
            origem.Children.Remove(acoes);
            rodape.Children.Add(acoes);
        }
        var camadas = visorPronto && !visorEm3d;
        Faixa.Habilitar(ComandosApp.ImoveisDemarcar, PodeDemarcarTerreno);
        void Posicionar(Control botao, TextBlock rotulo, int inicio, int largura)
        {
            botao.Visibility = camadas && largura > 0 ? Visibility.Visible : Visibility.Collapsed;
            botao.Margin = new Thickness(inicio, layout.Topo, 0, 0);
            botao.Width = largura;
            rotulo.Visibility = largura > DisposicaoVisor.LarguraIcone ? Visibility.Visible : Visibility.Collapsed;
        }
        Posicionar(I.AlternarCamadasVisor, I.RotuloCamadasVisor, DisposicaoVisor.Margem, layout.Camadas);
        Posicionar(I.AlternarSateliteVisor, I.RotuloSateliteVisor, layout.InicioSatelite, layout.Satelite);
        Posicionar(I.AbrirStreetViewVisor, I.RotuloStreetViewVisor, layout.InicioRua, layout.Rua);
        I.PainelCamadasVisor.Visibility = camadas && I.AlternarCamadasVisor.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        I.PainelCamadasVisor.Width = layout.LarguraPainel;
        I.PainelCamadasVisor.Margin = new Thickness(DisposicaoVisor.Margem, layout.TopoCamadas, DisposicaoVisor.Margem, 32 + DisposicaoVisor.Margem);
        // A mesma mensagem alinha as ferramentas e recorta o vidro por baixo do XAML.
        // As posições são relativas ao WebView. Descontar a borda só uma vez.
        if (visorPronto)
            CoreVisor?.PostWebMessageAsJson(JsonSerializer.Serialize(new
            {
                tipo = "paineis", camadas, direita = layout.Direita, estreita = layout.Estreita,
                esquerda = I.PainelCamadasVisor.Visibility == Visibility.Visible ? layout.LarguraPainel + DisposicaoVisor.Margem : 0,
                botoes = camadas ? new[] { layout.Camadas, layout.Satelite, layout.Rua } : Array.Empty<int>(),
                topoCamadas = layout.TopoCamadas - DisposicaoVisor.Borda,
                baseCamadas = I.PainelCamadasVisor.Margin.Bottom - DisposicaoVisor.Borda,
                recuo = layout.RecuoBusca, borda = DisposicaoVisor.Borda, margem = DisposicaoVisor.Margem
            }, JsonVisor));
    }
}
