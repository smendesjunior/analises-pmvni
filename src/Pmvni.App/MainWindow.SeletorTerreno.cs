using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using Pmvni.Composicao.Web;
using Pmvni.Imoveis;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>O seletor do terreno no mapa (2026-11-29): quando a consulta automática não identificou o lote (sem feição, resultado
/// CANDIDATO ou situação A_CONFIRMAR, <see cref="TerrenoNoMapa.PrecisaIndicar"/>), a janela da localização mostra "Marcar o terreno no
/// mapa". Ele abre um diálogo com o mapa da base municipal (a mesma página e as mesmas camadas do Visualizador QGIS, <c>visor.html</c> em
/// modo seletor, servida da memória pelo host <c>seletor.pmvni.invalid</c>), sem satélite por padrão e com o interruptor "Satélite" no
/// painel. O analista clica num lote da base ou desenha um polígono ou um retângulo; "Usar este terreno" refaz o mapa nativo, o quadro e a
/// ficha por esse caminho (como "Atualizar do QGIS": uma versão do mapa, validada no ✓, um Desfazer, no histórico), com a indicação
/// gravada no mapa e no dados.json (<c>localizacao.terreno_indicado</c>).</summary>
public sealed partial class MainWindow
{
    const string HostDoSeletor = "seletor.pmvni.invalid";
    const string UrlDoSeletor = "https://" + HostDoSeletor + "/index.html";

    Button? marcarTerreno;
    bool seletorAberto;

    /// <summary>O botão "Marcar o terreno no mapa" da prévia do mapa (montado com os outros botões).</summary>
    Button CriarBotaoMarcarTerreno()
    {
        marcarTerreno = new Button { Content = "Marcar o terreno no mapa", Visibility = Visibility.Collapsed };
        IconeDeAcao.SetGlifo(marcarTerreno, Glifos.Mapa);
        AutomationProperties.SetName(marcarTerreno, "Marcar o terreno no mapa da base municipal");
        marcarTerreno.Click += async (_, _) => await AbrirSeletorDoTerrenoAsync();
        return marcarTerreno;
    }

    /// <summary>Mostra o botão só quando o lote não foi identificado automaticamente; desligado com o motivo quando não dá para abrir.</summary>
    void AtualizarBotaoMarcarTerreno(Projeto p, bool editavel, bool gerando)
    {
        if (marcarTerreno is null) return;
        var precisa = TerrenoNoMapa.PrecisaIndicar(p);
        marcarTerreno.Visibility = precisa ? Visibility.Visible : Visibility.Collapsed;
        if (!precisa) return;
        var motivo = !editavel ? MotivoRevisaoIndisponivel() : gerando ? "O mapa está sendo gerado." : ajustandoComIa ? "Já há uma consulta à IA em andamento."
            : TerrenoNoMapa.SemSeletor(p, ajustes.RedeQgisConfigurada);
        marcarTerreno.IsEnabled = motivo is null && !seletorAberto;
        Dicas.Aplicar(marcarTerreno, "Marcar o terreno no mapa",
            "A consulta automática não identificou o lote. Clique no lote da base ou desenhe a região do terreno; o mapa, o quadro e a ficha são refeitos a partir dela.",
            null, motivo);
    }

    /// <summary>A escolha feita no seletor (o lote clicado ou a região desenhada), com o resumo para o painel.</summary>
    sealed record EscolhaDoSeletor(IndicacaoTerreno Indicacao, string Titulo, IReadOnlyList<string> Linhas, string? Aviso);

    /// <summary>"Marcar o terreno no mapa": abre o seletor; a escolha confirmada refaz o mapa (uma versão nova, sem mudar o relatório).</summary>
    internal async Task<bool> AbrirSeletorDoTerrenoAsync()
    {
        if (seletorAberto || versoesDoMapa is not { } versoes || geracaoDoMapa is not null || !Editavel || ajustandoComIa
            || sessao is not { Revisao.Projeto: { } p } s || TerrenoNoMapa.SemSeletor(p, ajustes.RedeQgisConfigurada) is { } recusa)
            return false;
        seletorAberto = true;
        AtualizarMapaNaJanela(p);
        WebView2? web = null;
        try
        {
            var pasta = await PastaQgisEmUsoAsync();
            var b = pasta is null ? null : await CarregarBaseAsync(pasta);
            if (b is null)
            {
                MostrarMensagem(InfoBarSeverity.Warning, "Marcar o terreno no mapa", "A base QGIS não pôde ser lida. Confira a pasta em Ajustes e tente de novo.");
                return false;
            }
            // Camadas que falharam antes são geradas de novo (como no Visualizador QGIS); antes ficavam falhas até reler a base.
            var camadas = camadasVisor.Obter(b);
            var inscricaoDoRelatorio = MapaDaJanela.Inscricao(MapaDoRelatorio.Dados(p));
            var gravada = MapaDoRelatorio.Indicacao(p);
            var anterior = TerrenoNoMapa.Ler(gravada);
            // A consulta usa o registro SHP. A página usa a posição na lista sem geometrias nulas.
            var feicaoInicial = gravada is not null
                ? TerrenoNoMapa.PosicaoGravada(b, gravada)
                : TerrenoNoMapa.FeicaoInicial(p) is { } original ? b.PosicaoDaFeicaoLote(original) : null;

            EscolhaDoSeletor? escolha = null;
            var pedido = 0;

            // ---------- o painel ----------
            var painel = new StackPanel { Spacing = 10 };
            painel.Children.Add(new TextBlock { Text = "Como indicar o terreno", Style = EstiloDoMapa("PmvniJanelaRotulo") });
            var modos = new RadioButtons { MaxColumns = 1 };
            modos.Items.Add("Clicar num lote da base");
            modos.Items.Add("Desenhar um polígono");
            modos.Items.Add("Desenhar um retângulo");
            modos.SelectedIndex = anterior is { Modo: ModoIndicacao.Regiao } ? 1 : 0;
            AutomationProperties.SetName(modos, "Como indicar o terreno");
            painel.Children.Add(modos);
            var instrucao = new TextBlock { Style = EstiloDoMapa("PmvniJanelaOrientacao"), TextWrapping = TextWrapping.Wrap };
            painel.Children.Add(instrucao);

            var satelite = new ToggleSwitch { Header = "Satélite", OnContent = "Imagem de satélite ao fundo", OffContent = "Só a base municipal", IsOn = false };
            AutomationProperties.SetName(satelite, "Mostrar a imagem de satélite ao fundo");
            var notaSatelite = new TextBlock { Style = EstiloDoMapa("PmvniJanelaOrientacao"), TextWrapping = TextWrapping.Wrap };
            var semRede = TravaDeProgramas.Permitidos is not null ? "No roteiro e no autoteste o app não usa a internet: o satélite fica desligado."
                : !System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable() ? "Sem internet: a imagem de satélite (Google) não pode ser carregada. Os lotes, ruas e zonas da base continuam no mapa."
                : null;
            satelite.IsEnabled = semRede is null;
            notaSatelite.Text = semRede ?? "Imagem: Google Satellite, como no QGIS (internet; se o Google não responder, Esri World Imagery). Os dados do terreno vêm sempre da base municipal.";
            painel.Children.Add(satelite);
            painel.Children.Add(notaSatelite);

            painel.Children.Add(new MenuFlyoutSeparator());
            var tituloEscolha = new TextBlock { Style = EstiloDoMapa("PmvniJanelaRotulo"), TextWrapping = TextWrapping.Wrap };
            var linhasEscolha = new TextBlock { Style = EstiloDoMapa("PmvniSecondaryTextStyle"), TextWrapping = TextWrapping.Wrap };
            var avisoEscolha = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed,
                Foreground = (Brush)Application.Current.Resources["SystemFillColorCautionBrush"] };
            var progresso = new ProgressRing { IsActive = false, Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left };
            painel.Children.Add(tituloEscolha);
            painel.Children.Add(progresso);
            painel.Children.Add(linhasEscolha);
            painel.Children.Add(avisoEscolha);

            // ---------- o mapa ----------
            var hostMapa = new Grid { CornerRadius = MotorInterface.RaioDetalhe };
            var aviso = new TextBlock { Text = "Preparando o mapa da base municipal…", Style = EstiloDoMapa("PmvniSecondaryTextStyle"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var tentarNovamente = new Button { Content = "Tentar novamente", Visibility = Visibility.Collapsed,
                HorizontalAlignment = HorizontalAlignment.Center };
            var estadoMapa = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 12 };
            estadoMapa.Children.Add(aviso);
            estadoMapa.Children.Add(tentarNovamente);
            hostMapa.Children.Add(estadoMapa);
            var conteudo = new Grid();
            var colunaPainel = new ColumnDefinition();
            var linhaPainel = new RowDefinition();
            conteudo.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            conteudo.ColumnDefinitions.Add(colunaPainel);
            conteudo.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
            conteudo.RowDefinitions.Add(linhaPainel);
            conteudo.Children.Add(hostMapa);
            var rolagem = new ScrollViewer { Content = painel, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Style = VisualDialogos.Estilo("PmvniRolagemFlutuante") };
            conteudo.Children.Add(rolagem);

            void DisporSeletor()
            {
                // Reserva as margens, o título e os comandos do diálogo. A WebView acompanha
                // a célula restante e mantém a posição e o desenho ao mudar a orientação.
                conteudo.Width = Math.Clamp(Raiz.ActualWidth - 112, 0, 1136);
                conteudo.Height = Math.Clamp(Raiz.ActualHeight - 224, 240, 600);
                bool empilhar = conteudo.Width < 640;
                conteudo.ColumnSpacing = empilhar ? 0 : 16;
                conteudo.RowSpacing = empilhar ? 8 : 0;
                colunaPainel.Width = new GridLength(empilhar ? 0 : 300);
                linhaPainel.Height = empilhar ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
                Grid.SetColumn(rolagem, empilhar ? 0 : 1);
                Grid.SetRow(rolagem, empilhar ? 1 : 0);
            }
            void AoRedimensionarSeletor(object sender, SizeChangedEventArgs args) => DisporSeletor();
            DisporSeletor();

            var dialogo = new ContentDialog
            {
                XamlRoot = Raiz.XamlRoot, RequestedTheme = Raiz.ActualTheme, Title = "Marcar o terreno no mapa", Content = conteudo,
                PrimaryButtonText = "Usar este terreno", CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Primary,
                IsPrimaryButtonEnabled = false,
            };
            dialogo.Resources["ContentDialogMaxWidth"] = 1220.0;
            dialogo.Resources["ContentDialogMaxHeight"] = 860.0;

            void MostrarEscolha(EscolhaDoSeletor? e, string? vazio = null)
            {
                escolha = e;
                progresso.IsActive = false;
                dialogo.IsPrimaryButtonEnabled = e is not null;
                tituloEscolha.Text = e?.Titulo ?? "Nenhum terreno escolhido";
                linhasEscolha.Text = e is null ? vazio ?? "" : string.Join("\n", e.Linhas);
                avisoEscolha.Text = e?.Aviso ?? "";
                avisoEscolha.Visibility = e?.Aviso is null ? Visibility.Collapsed : Visibility.Visible;
            }

            string Modo() => modos.SelectedIndex switch { 1 => "poligono", 2 => "retangulo", _ => "lote" };
            void Instruir()
            {
                instrucao.Text = Modo() switch
                {
                    "poligono" => "Clique nos cantos do terreno; duplo clique ou Enter fecha o polígono. Backspace tira o último ponto, Esc limpa. Arraste para mover o mapa e use a roda para aproximar.",
                    "retangulo" => "Arraste no mapa para desenhar o retângulo do terreno. Esc limpa. Use a roda para aproximar (neste modo o arraste desenha).",
                    _ => "Aproxime o mapa e clique no lote do terreno. Procure por CPF, nome, inscrição, endereço ou outro dado cadastral na caixa do mapa. Arraste para mover e use a roda para aproximar.",
                };
            }
            Instruir();
            MostrarEscolha(null, "Escolha o terreno no mapa.");

            var escuroSeletor = Raiz.ActualTheme == ElementTheme.Dark;
            web = new WebView2
            {
                DefaultBackgroundColor = escuroSeletor
                    ? Windows.UI.Color.FromArgb(255, 32, 32, 32)
                    : Windows.UI.Color.FromArgb(255, 250, 250, 248)
            };
            AutomationProperties.SetName(web, "Mapa da base municipal para marcar o terreno");
            CoreWebView2? core = null;
            var visivel = false;
            var modoEscolhido = Modo();
            var versaoModo = 0;
            var versaoNaPagina = -1;

            void Enviar(object m) => core?.PostWebMessageAsJson(JsonSerializer.Serialize(m, JsonVisor));
            void EnviarModo() => Enviar(new { tipo = "seletor", modo = modoEscolhido, versaoModo });
            void EnviarSatelite() => Enviar(new { tipo = "camada", id = "satelite", visivel = satelite.IsEnabled && satelite.IsOn });

            modos.SelectionChanged += (_, _) =>
            {
                if (modos.SelectedIndex < 0 || modoEscolhido == Modo()) return;
                modoEscolhido = Modo();
                versaoModo++;
                Instruir();
                pedido++;
                MostrarEscolha(null, "Escolha o terreno no mapa.");
                if (visivel) EnviarModo();
            };
            satelite.Toggled += (_, _) => { if (visivel) EnviarSatelite(); };

            using var fimDaBusca = new CancellationTokenSource();
            dialogo.Closed += (_, _) => { pedido++; fimDaBusca.Cancel(); };
            var tokenBusca = fimDaBusca.Token;

            tentarNovamente.Click += (_, _) =>
            {
                if (tokenBusca.IsCancellationRequested || core is null) return;
                try
                {
                    tentarNovamente.Visibility = Visibility.Collapsed;
                    aviso.Text = "Preparando o mapa da base municipal…";
                    web.Visibility = Visibility.Visible;
                    // A geração pode ter terminado normalmente e a página ter recebido JSON inválido.
                    if (ReferenceEquals(camadasVisor.Atual, camadas)) camadasVisor.Invalidar();
                    camadas = camadasVisor.Obter(b);
                    core.Navigate(UrlDoSeletor);
                }
                catch (Exception x)
                {
                    RegistroErros.Gravar("mapa.seletor.recarregar", x);
                    web.Visibility = Visibility.Collapsed;
                    aviso.Text = "O mapa não abriu. Cancele e abra o seletor novamente.";
                }
            };

            async Task AoReceber(string json)
            {
                if (tokenBusca.IsCancellationRequested) return;
                using var doc = JsonDocument.Parse(json);
                var m = doc.RootElement;
                if (m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("tipo", out var tipo)) return;
                // Ignorar antes de incrementar pedido: uma mensagem antiga não deve invalidar
                // a consulta ou a escolha válida que já está no painel.
                var modoAtual = visivel && versaoNaPagina == versaoModo;
                switch (tipo.GetString())
                {
                    case "modoSeletorRecebido" when m.TryGetProperty("versaoModo", out var versao) &&
                        versao.TryGetInt32(out var recebida) && recebida == versaoModo:
                        versaoNaPagina = recebida;
                        break;
                    case "erroCarga":
                        var motivoCarga = m.TryGetProperty("mensagem", out var falha) && falha.ValueKind == JsonValueKind.String
                            ? falha.GetString() : "Camadas indisponíveis.";
                        RegistroErros.Gravar("mapa.seletor.dados", new InvalidOperationException(motivoCarga));
                        pedido++;
                        visivel = false;
                        versaoNaPagina = -1;
                        MostrarEscolha(null, "Aguarde o carregamento do mapa para escolher o terreno.");
                        web.Visibility = Visibility.Collapsed;
                        aviso.Text = "Não foi possível carregar as camadas do mapa.";
                        aviso.Visibility = Visibility.Visible;
                        tentarNovamente.Visibility = Visibility.Visible;
                        break;
                    case "pronto":
                        visivel = true;
                        web.Visibility = Visibility.Visible;
                        aviso.Visibility = Visibility.Collapsed;
                        tentarNovamente.Visibility = Visibility.Collapsed;
                        if (ajustes.VisorCores.Count > 0 || ajustes.VisorOrdem.Count > 0)
                            Enviar(new { tipo = "preferencias", cores = ajustes.VisorCores, ordem = ajustes.VisorOrdem });
                        EnviarModo();
                        EnviarSatelite();
                        if (versaoModo != 0) break; // o usuário mudou a indicação enquanto a base carregava
                        if (modoEscolhido == "poligono" && anterior is { Modo: ModoIndicacao.Regiao } r)
                            Enviar(new { tipo = "regiao", pontos = r.Vertices.Select(v => new[] { v.X, v.Y }).ToArray() });
                        else if (modoEscolhido == "lote" && feicaoInicial is { } f && IndicacaoNoMapa.Lote(b, f) is not null)
                            Enviar(new { tipo = "mostrar", indices = new[] { f } });   // a página devolve o "lote" e a ficha aparece
                        break;
                    case "buscarLotes" when m.TryGetProperty("valor", out var valor) && valor.ValueKind == JsonValueKind.String
                        && m.TryGetProperty("busca", out var busca) && busca.TryGetInt32(out var numeroBusca):
                    {
                        try
                        {
                            var termo = valor.GetString()!;
                            var lotes = await Task.Run(() => b.BuscarLotesNoCadastro(termo, tokenBusca), tokenBusca);
                            if (!tokenBusca.IsCancellationRequested)
                                Enviar(new { tipo = "lotesDaBusca", busca = numeroBusca,
                                    lotes = lotes.Select(l => new { indice = l.Posicao, rotulo = l.Rotulo }) });
                        }
                        catch (OperationCanceledException) when (tokenBusca.IsCancellationRequested) { }
                        break;
                    }
                    case "sateliteErro":
                        satelite.IsOn = false;
                        satelite.IsEnabled = false;
                        notaSatelite.Text = "A imagem de satélite não carregou (sem internet?). Os lotes, ruas e zonas da base continuam no mapa.";
                        break;
                    case "lote" when modoAtual && modoEscolhido == "lote" &&
                        m.TryGetProperty("i", out var i) && i.TryGetInt32(out var indice):
                    {
                        var meu = ++pedido;
                        if (indice < 0) { MostrarEscolha(null, "Clique dentro de um lote do mapa."); return; }
                        MostrarEscolha(null);
                        tituloEscolha.Text = "Consultando o lote…";
                        progresso.IsActive = true;
                        EscolhaDoSeletor? e;
                        try { e = await Task.Run(() => EscolhaDoLote(b, indice, inscricaoDoRelatorio)); }
                        catch (Exception x)
                        {
                            RegistroErros.Gravar("mapa.seletor.ficha", x);
                            e = null;
                        }
                        if (meu != pedido) return;
                        MostrarEscolha(e, "Este lote não tem polígono na base.");
                        break;
                    }
                    case "regiao" when modoAtual && modoEscolhido != "lote" && m.TryGetProperty("pontos", out var pontos):
                    {
                        var meu = ++pedido;
                        if (TerrenoNoMapa.VerticesDaPagina(pontos) is not { } vertices) { MostrarEscolha(null, "A região não pôde ser lida. Desenhe de novo."); return; }
                        MostrarEscolha(null);
                        progresso.IsActive = true;
                        tituloEscolha.Text = "Conferindo a região…";
                        var (e, motivo) = await Task.Run(() => EscolhaDaRegiao(b, vertices, inscricaoDoRelatorio));
                        if (meu != pedido) return;
                        MostrarEscolha(e, motivo);
                        if (e is null) Enviar(new { tipo = "revisarRegiao" });
                        break;
                    }
                    case "regiaoLimpa" when modoAtual && modoEscolhido != "lote":
                        pedido++;
                        MostrarEscolha(null, "Desenhe a região do terreno no mapa.");
                        break;
                    case "regiaoIncompleta" when modoAtual && modoEscolhido == "poligono":
                        pedido++;
                        MostrarEscolha(null, "Marque pelo menos três pontos para fechar a região.");
                        break;
                    case "erro":
                        RegistroErros.Gravar("mapa.seletor.pagina", new InvalidOperationException(m.TryGetProperty("mensagem", out var msg) ? msg.GetString() : "erro"));
                        break;
                }
            }

            dialogo.Opened += async (_, _) =>
            {
                try
                {
                    var ambiente = R.Navegador.CoreWebView2?.Environment ?? await ambienteDaTela.Task.WaitAsync(TimeSpan.FromSeconds(60));
                    if (tokenBusca.IsCancellationRequested) return;
                    hostMapa.Children.Insert(0, web);
                    await web.EnsureCoreWebView2Async(ambiente, FabricaWebView2.OpcoesController(ambiente));
                    if (tokenBusca.IsCancellationRequested) return;
                    core = web.CoreWebView2!;
                    await AplicarTemaWebViewAsync(core, Raiz.ActualTheme == ElementTheme.Dark);
                    await DicasWeb.InstalarAsync(core);
                    if (tokenBusca.IsCancellationRequested) return;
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
                    // A página e as camadas vêm da memória; só os ladrilhos do satélite, se ligado, vão à rede.
                    core.AddWebResourceRequestedFilter("https://" + HostDoSeletor + "/*", CoreWebView2WebResourceContext.All);
                    core.WebResourceRequested += async (sender, e) =>
                    {
                        var adiamento = e.GetDeferral();
                        try
                        {
                            (byte[] Corpo, string Tipo)? r = new Uri(e.Request.Uri).AbsolutePath switch
                            {
                                "/index.html" => (MotorInterface.Html("visor.html", DadosVisor.Pagina()), "text/html; charset=utf-8"),
                                "/lugares.js" => (DadosVisor.Recurso("lugares.js"), "text/javascript; charset=utf-8"),
                                "/lugares.json" => (DadosVisor.Recurso("lugares.json"), "application/json; charset=utf-8"),
                                "/camadas.json" => (await camadas, "application/json; charset=utf-8"),
                                _ => null,
                            };
                            e.Response = r is { } ok
                                ? sender.Environment.CreateWebResourceResponse(new MemoryStream(ok.Corpo, false).AsRandomAccessStream(), 200, "OK",
                                    $"Content-Type: {ok.Tipo}\r\nCache-Control: no-store\r\nContent-Length: {ok.Corpo.Length}")
                                : sender.Environment.CreateWebResourceResponse(null, 404, "Not Found", "Content-Type: text/plain");
                        }
                        catch (Exception x)
                        {
                            RegistroErros.Gravar("mapa.seletor.dados", x);
                            e.Response = sender.Environment.CreateWebResourceResponse(null, 500, "Erro", "Content-Type: text/plain");
                        }
                        finally { adiamento.Complete(); }
                    };
                    core.NavigationStarting += (_, e) =>
                    {
                        if (string.Equals(e.Uri, UrlDoSeletor, StringComparison.Ordinal) || e.Uri.StartsWith("about:", StringComparison.Ordinal)) return;
                        e.Cancel = true;
                    };
                    core.NewWindowRequested += (_, e) => e.Handled = true;
                    core.DownloadStarting += (_, e) => { e.Cancel = true; e.Handled = true; };
                    core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
                    core.WebMessageReceived += async (_, e) =>
                    {
                        if (!Uri.TryCreate(e.Source, UriKind.Absolute, out var origem) || !string.Equals(origem.Host, HostDoSeletor, StringComparison.OrdinalIgnoreCase)) return;
                        try { await AoReceber(e.WebMessageAsJson); }
                        catch (Exception x) { RegistroErros.Gravar("mapa.seletor.mensagem", x); }
                    };
                    core.NavigationCompleted += (_, e) =>
                    {
                        if (e.IsSuccess || e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
                        aviso.Text = $"O mapa não abriu ({e.WebErrorStatus}). Feche e tente de novo.";
                        aviso.Visibility = Visibility.Visible;
                        if (!tokenBusca.IsCancellationRequested) tentarNovamente.Visibility = Visibility.Visible;
                    };
                    core.Navigate(UrlDoSeletor);
                }
                catch (Exception) when (tokenBusca.IsCancellationRequested) { }
                catch (Exception x)
                {
                    RegistroErros.Gravar("mapa.seletor", x);
                    aviso.Text = "O mapa não abriu: " + x.Message;
                    aviso.Visibility = Visibility.Visible;
                }
            };

            ContentDialogResult resultado;
            Raiz.SizeChanged += AoRedimensionarSeletor;
            try { resultado = await filaDialogos.MostrarAsync(dialogo); }
            catch (Exception x)
            {
                RegistroErros.Gravar("mapa.seletor", x);   // outro diálogo aberto: o clique não derruba o editor
                return false;
            }
            finally { Raiz.SizeChanged -= AoRedimensionarSeletor; }
            if (resultado != ContentDialogResult.Primary || escolha is not { } escolhida || !visivel) return false;
            // A janela pode ter mudado de grupo (ou o relatório fechado) com o seletor aberto: a escolha não vai para outro lugar.
            if (!ReferenceEquals(sessao, s) || !ReferenceEquals(versoesDoMapa, versoes) || s.Revisao.Projeto is not { } agora) return false;
            var ind = IndicacaoGravada(b, escolhida.Indicacao, inscricaoDoRelatorio);
            seletorAberto = false;
            return await AtualizarMapaDoQgisAsync(TerrenoNoMapa.RotuloDaVersao(ind), escolhasDoMapa, ind, b);
        }
        catch (Exception x)
        {
            RegistroErros.Gravar("mapa.seletor", x);
            MostrarMensagem(InfoBarSeverity.Warning, "Marcar o terreno no mapa", "O seletor do mapa falhou: " + x.Message.Trim() + " Nada mudou no relatório.");
            return false;
        }
        finally
        {
            seletorAberto = false;
            if (web is not null)
            {
                try { web.Close(); } catch (Exception x) { RegistroErros.Gravar("mapa.seletor", x); }
            }
            if (sessao?.Revisao.Projeto is { } depois && mapaNaJanela) AtualizarMapaNaJanela(depois);
        }
    }

    /// <summary>O resumo do lote clicado (a ficha do Visualizador QGIS), com o aviso quando a inscrição não é a do relatório.</summary>
    static EscolhaDoSeletor? EscolhaDoLote(BaseQgis b, int indice, string? inscricaoDoRelatorio)
    {
        if (IndicacaoNoMapa.Lote(b, indice) is null || FichaVisor.Montar(b, indice) is not { } f) return null;
        var linhas = f.Linhas.Where(l => l.Rotulo is "Área do terreno" or "Zona" or "Quadra e lote" or "Lote" or "Endereço" or "Loteamento")
            .Select(l => l.Rotulo + ": " + l.Valor).ToList();
        linhas.Add("Feição " + f.LoteSelecionado!.Indice.ToString(Formatos.Cultura) + " da camada de lotes");
        string? aviso = null;
        if (!string.IsNullOrWhiteSpace(inscricaoDoRelatorio) && MapaDaJanela.RecusaDeInscricao(inscricaoDoRelatorio, f.Inscricao) is not null)
            aviso = "A inscrição deste lote (" + (f.InscricaoFormatada.Length > 0 ? f.InscricaoFormatada : "sem inscrição") + ") não é a do relatório ("
                + Inscricoes.Formatar(inscricaoDoRelatorio) + "). Confira antes de usar.";
        var titulo = "Lote " + (f.InscricaoFormatada.Length > 0 ? f.InscricaoFormatada : "sem inscrição");
        return new EscolhaDoSeletor(IndicacaoTerreno.DoLote(indice), titulo, linhas, aviso);
    }

    /// <summary>O resumo da região desenhada (área e lotes da base que ela cobre); null com o motivo se não serve.</summary>
    static (EscolhaDoSeletor? Escolha, string? Motivo) EscolhaDaRegiao(BaseQgis b, IReadOnlyList<(double X, double Y)> vertices, string? inscricaoDoRelatorio)
    {
        var i = IndicacaoTerreno.DaRegiao(vertices);
        if (IndicacaoNoMapa.Recusa(b, i) is { } motivo) return (null, motivo);
        var p = IndicacaoNoMapa.Poligono(vertices, out _)!;
        var cobertos = IndicacaoNoMapa.LotesNaRegiao(b, p);
        var br = Formatos.Cultura;
        var linhas = new List<string> { "Área desenhada: " + p.Area.ToString("N2", br) + " m²", vertices.Count.ToString(br) + " vértices (SIRGAS 2000 / UTM 24S)" };
        if (cobertos.Count > 0)
            linhas.Add("Cobre " + (cobertos.Count == 1 ? "o lote " : "os lotes ") + string.Join(", ", cobertos.Take(4).Select(f =>
                f.Atributo("InscImob") is { Length: > 0 } ins ? Inscricoes.Formatar(ins.Trim()) : "feição " + f.Indice.ToString(br))) + (cobertos.Count > 4 ? "…" : ""));
        else linhas.Add("Não cobre nenhum lote desenhado na base.");
        linhas.Add(string.IsNullOrWhiteSpace(inscricaoDoRelatorio) ? "Sem inscrição no relatório: o quadro sai sem inscrição."
            : "Identificada pela inscrição do relatório (" + Inscricoes.Formatar(inscricaoDoRelatorio) + ").");
        return (new EscolhaDoSeletor(i, "Região desenhada", linhas, null), null);
    }

    /// <summary>A indicação como fica gravada: a inscrição e a área do lote (a da base, senão a calculada) ou da região.</summary>
    static JsonObject IndicacaoGravada(BaseQgis b, IndicacaoTerreno i, string? inscricaoDoRelatorio)
    {
        if (i.Modo == ModoIndicacao.Lote && IndicacaoNoMapa.Lote(b, i.Feicao!.Value) is { } lote)
        {
            var gravada = TerrenoNoMapa.Gravar(i, lote.Atributo("InscImob")?.Trim(), IndicacaoNoMapa.Area(b, i) ?? 0, [], DateTimeOffset.Now);
            gravada["feicao_shp"] = lote.Indice;
            gravada["geometria_sha256"] = TerrenoNoMapa.Assinatura(lote);
            return gravada;
        }
        var p = IndicacaoNoMapa.Poligono(i.Vertices, out _)!;
        return TerrenoNoMapa.Gravar(i, inscricaoDoRelatorio, p.Area, IndicacaoNoMapa.LotesNaRegiao(b, p).Select(f => f.Indice).ToList(), DateTimeOffset.Now);
    }
}
