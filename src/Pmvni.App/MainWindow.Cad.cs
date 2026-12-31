using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using NetTopologySuite.Geometries;
using Pmvni.App.Cad;
using Pmvni.Composicao.Web;
using Pmvni.Imoveis;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    const string EnderecoCad = "https://cad.pmvni.invalid/cad.html";
    /// <summary>O resumo enviado à IA: acentos legíveis (sem \uXXXX, que triplicava o tamanho do pedido), com &lt; e &gt; ainda
    /// escapados para um texto de prancha não fechar o delimitador do pedido.</summary>
    static readonly JsonSerializerOptions JsonTerra = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };
    static readonly string[] DesenhosCad =
    [
        ComandosApp.CadLinha, ComandosApp.CadPolilinha, ComandosApp.CadPoligono,
        ComandosApp.CadCotaAlinhada, ComandosApp.CadCotaLinear, ComandosApp.CadTexto,
    ];

    /// <summary>O que a página informa a cada mudança (mensagem <c>estado</c>): é o que habilita, liga e rotula os comandos da faixa.</summary>
    readonly record struct EstadoCad(bool Documento, bool Ocupado, bool Principal, bool Revisao, bool Pan, string? Desenho,
        string Layout, string[] Layouts, int Selecao, bool Editavel, bool Movel, bool AreaVazia = false);

    TaskCompletionSource paginaCadPronta = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly CancellationTokenSource vidaCad = new();
    CancellationTokenSource? aberturaCad;
    readonly SemaphoreSlim operacaoCad = new(1);
    WebView2? webCad;
    Task? iniciandoCad;
    bool cadPronto, cadModificado, cadEmOperacao;
    DocumentoCad? documentoCad;
    string? nomeRevisaoCad;
    EstadoCad estadoCad = new(false, false, true, false, false, null, "", Array.Empty<string>(), 0, false, false);
    CancellationTokenSource? consultaTerra;
    int pedidoTerra;

    void RegistrarComandosCad()
    {
        foreach (var c in Faixas.Comandos(Faixas.Para(Modulo.Cad))
            .Where(c => c.Id.StartsWith("cad.", StringComparison.Ordinal) && c.Tipo != TipoComando.Menu))
            manipuladores[c.Id] = () =>
            {
                if (moduloAtual != Modulo.Cad || !cadPronto) return Task.CompletedTask;
                EnviarCad(new { tipo = "comando", id = c.Id[4..] });
                // O teclado segue para o desenho (Esc cancela, Enter conclui a polilinha) sem o usuário precisar clicar nele antes.
                if (c.Id is not (ComandosApp.CadAbrir or ComandosApp.CadSalvar or ComandosApp.CadNovo or ComandosApp.CadFechar))
                    FocoWeb.Tentar(webCad);
                return Task.CompletedTask;
            };
        Faixa.ItemDinamicoEscolhido += (menu, valor) =>
        {
            if (menu != ComandosApp.CadLayout || moduloAtual != Modulo.Cad || !cadPronto) return;
            EnviarCad(new { tipo = "comando", id = "layout", valor });
        };
        // A página acompanha o tema do app também quando ele muda com o CAD aberto (cores da página e do desenho).
        Raiz.ActualThemeChanged += (_, _) => AplicarTemaCad();
    }

    /// <summary>Os painéis do CAD acompanham o tema do app. O desenho mantém fundo preto e as cores do arquivo.</summary>
    void AplicarTemaCad()
    {
        if (fechada || webCad?.CoreWebView2 is not { } core) return;
        _ = AplicarTemaWebViewAsync(core, Raiz.ActualTheme == ElementTheme.Dark);
    }

    /// <summary>Página Inicial › Layout: os layouts do desenho à vista, com o atual marcado.</summary>
    IReadOnlyList<(string Texto, string Valor, string Dica)> ItensDoMenuLayoutCad() =>
        estadoCad.Layouts.Select(l => l == estadoCad.Layout
            ? ("✓ " + l, l, "Layout em exibição.")
            : (l, l, "Mostra este layout do desenho.")).ToList();

    /// <summary>Habilita, liga e rotula os comandos do CAD na faixa pelo estado do app e pelo que a página informou. Com o botão
    /// desabilitado, a dica diz o motivo.</summary>
    void HabilitarFaixaCad()
    {
        if (moduloAtual != Modulo.Cad) return;
        var e = estadoCad;
        var livre = cadPronto && !cadEmOperacao && !e.Ocupado;
        var aberto = documentoCad != null && e.Documento;
        var espera = !cadPronto ? "Aguarde o CAD carregar." : "Aguarde a operação em andamento terminar.";
        foreach (var c in Faixas.Comandos(Faixas.Para(Modulo.Cad)).Where(c => c.Id.StartsWith("cad.", StringComparison.Ordinal)))
        {
            var (sim, motivo) = c.Id switch
            {
                ComandosApp.CadAbrir or ComandosApp.CadNovo => (livre, espera),
                ComandosApp.CadMoverVista or ComandosApp.CadAproximar or ComandosApp.CadAfastar or ComandosApp.CadEnquadrar
                    => (cadPronto && aberto, "Abra um desenho."),
                _ when !aberto => (false, "Abra um desenho."),
                _ when !livre => (false, espera),
                ComandosApp.CadSalvar or ComandosApp.CadFechar or ComandosApp.CadRevisoes => (true, ""),
                ComandosApp.CadLayout => (e.Layouts.Length > 0, "O desenho não tem layouts."),
                ComandosApp.CadVerRevisao => (e.Revisao, "Carregue antes a revisão de referência em Conferências › Revisões."),
                ComandosApp.CadLimparSelecao => (e.Selecao > 0 || e.AreaVazia, "Nada selecionado."),
                // Editar, mover, desenhar e a IA valem só no desenho atual; as conferências voltam a ele sozinhas.
                _ when !e.Principal && (c.Id is ComandosApp.CadEditarTexto or ComandosApp.CadMoverEntidade or ComandosApp.CadTerra || DesenhosCad.Contains(c.Id))
                    => (false, "Volte ao desenho atual (Página Inicial › Ver revisão)."),
                // Editar (MainWindow.CadEdicao.cs): desfazer, refazer, excluir, mover, copiar, girar, Encaixe e Ortogonal.
                _ when EhComandoDeEdicaoCad(c.Id) => EstadoComandoEdicaoCad(c.Id),
                // IA › assistente (MainWindow.CadIaAssistente.cs): perguntar, comando por frase, resumo das revisões e enviar.
                _ when EhComandoDoAssistenteCad(c.Id) => EstadoComandoAssistenteCad(c.Id),
                ComandosApp.CadEditarTexto => (e.Editavel, "Selecione um único texto ou cota fora de bloco e de camada travada."),
                ComandosApp.CadMoverEntidade => (e.Movel, "Selecione uma única linha ou polilinha fora de bloco e de camada travada."),
                ComandosApp.CadTerra => consultaTerra != null ? (false, "Há uma consulta ao assistente em andamento.")
                    : (e.Selecao is > 0 and <= 30, e.Selecao == 0 ? "Selecione de 1 a 30 entidades do desenho." : "Selecione até 30 entidades."),
                _ => (true, ""),
            };
            Faixa.DefinirDica(c.Id, sim ? "" : motivo);
            Faixa.Habilitar(c.Id, sim);
        }
        Faixa.Ligar(ComandosApp.CadMoverVista, aberto && e.Pan);
        Faixa.Ligar(ComandosApp.CadVerRevisao, aberto && !e.Principal);
        foreach (var id in DesenhosCad) Faixa.Ligar(id, aberto && e.Desenho == id[4..]);
        LigarFaixaEdicaoCad(aberto);
        var layout = e.Layout.Length > 28 ? e.Layout[..27] + "…" : e.Layout;
        Faixa.DefinirRotulo(ComandosApp.CadLayout, aberto && layout.Length > 0 ? "Layout: " + layout : "Layout");
    }

    /// <summary>O desenho aberto no cabeçalho da janela, onde Relatórios mostra o processo: nome do arquivo e, embaixo, o layout à
    /// vista e se há alterações por gravar. Devolve se o bloco está à vista (<see cref="AtualizarCabecalhoDoModulo"/> o chama).</summary>
    bool AtualizarCabecalhoCad()
    {
        var doc = moduloAtual == Modulo.Cad ? documentoCad : null;
        BlocoCad.Visibility = doc != null ? Visibility.Visible : Visibility.Collapsed;
        if (doc == null) return false;
        var partes = new List<string>();
        if (cadModificado) partes.Add("Alterações não gravadas");
        if (estadoCad is { Principal: false, Revisao: true }) partes.Add("Exibindo a revisão de referência");
        else if (estadoCad.Layout.Length > 0) partes.Add("Layout " + estadoCad.Layout);
        TextoDesenhoCad.Text = doc.Nome;
        TextoDetalheCad.Text = string.Join(" · ", partes);
        TextoDetalheCad.Visibility = partes.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(TextoDesenhoCad, "Desenho aberto: " + doc.Nome);
        return true;
    }

    void AtualizarTelaCad()
    {
        if (fechada) return;
        HabilitarFaixaCad();
        AtualizarCabecalhoDoModulo();
    }

    async Task EntrarNoCadAsync()
    {
        AtualizarTelaCad();
        if (webCad?.CoreWebView2 != null) return;
        try { await (iniciandoCad ??= PrepararCadAsync()); }
        catch (Exception ex) { RegistroErros.Gravar("cad", ex); MostrarMensagem(InfoBarSeverity.Error, "Abrir CAD", ex.Message); }
        finally { iniciandoCad = null; }
    }

    // Não mantenha o renderizador da página inicial. Um desenho, mesmo sem alterações,
    // pode ter seleção, medidas e respostas da IA que só existem na página.
    void LiberarCadVazio()
    {
        if (fechada || moduloAtual == Modulo.Cad || webCad is not { } web || !cadPronto ||
            documentoCad is not null || cadModificado || cadEmOperacao || estadoCad.Documento || estadoCad.Ocupado ||
            consultaTerra is not null || consultaIaAssistente is not null || consultaIaConferencia is not null) return;
        cadPronto = false;
        paginaCadPronta = new(TaskCreationOptions.RunContinuationsAsynchronously);
        webCad = null;
        AreaCad.Children.Remove(web);
        try { web.Close(); } catch (Exception e) { RegistroErros.Gravar("cad.fechar", e); }
    }

    async Task PrepararCadAsync()
    {
        var ambiente = await AmbienteDaTelaAsync();
        var web = new WebView2();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(web, "Desenho e conferência CAD");
        AreaCad.Children.Add(web);
        try
        {
            await web.EnsureCoreWebView2Async(ambiente, FabricaWebView2.OpcoesController(ambiente));
            MotorInterface.Acompanhar(web);
            var core = web.CoreWebView2;
            await DicasWeb.InstalarAsync(core);
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.AddWebResourceRequestedFilter("https://cad.pmvni.invalid/*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (sender, e) =>
            {
                var arquivo = new Uri(e.Request.Uri).AbsolutePath;
                var recurso = arquivo switch { "/cad.html" => "cad.html", "/cad-checks.js" => "cad-checks.js", "/cad-exibir.js" => "cad-exibir.js", "/cad-edicao.js" => "cad-edicao.js", "/cad-ia-conferencia.js" => "cad-ia-conferencia.js", "/cad-ia-assistente.js" => "cad-ia-assistente.js", _ => null };
                var fluxo = recurso is null ? null : recurso == "cad.html" ? MotorInterface.Html(recurso) : typeof(MainWindow).Assembly.GetManifestResourceStream("Pmvni.App." + recurso);
                var tipo = arquivo.EndsWith(".html", StringComparison.Ordinal) ? "text/html" : "application/javascript";
                e.Response = fluxo is null ? sender.Environment.CreateWebResourceResponse(null, 404, "Not found", "")
                    : sender.Environment.CreateWebResourceResponse(fluxo.AsRandomAccessStream(), 200, "OK",
                        $"Content-Type: {tipo}; charset=utf-8\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'; script-src 'self' 'unsafe-inline'; style-src 'unsafe-inline'; img-src data:; base-uri 'none'; object-src 'none'; form-action 'none'");
            };
            core.NavigationStarting += (_, e) => e.Cancel = e.Uri != EnderecoCad;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.WebMessageReceived += (sender, e) =>
            {
                if (ReferenceEquals(webCad, web)) AoReceberCad(sender, e);
            };
            // O processo da página caiu: a faixa volta a "carregando" e a página é recarregada; o "pronto" dela devolve o desenho aberto.
            core.ProcessFailed += (remetente, _) =>
            {
                if (fechada || !ReferenceEquals(webCad, web)) return;
                cadPronto = false;
                estadoCad = estadoCad with { Documento = false, Ocupado = false, Pan = false, Desenho = null, Selecao = 0, Editavel = false, Movel = false, AreaVazia = false };
                AtualizarTelaCad();
                try { remetente.Reload(); } catch (Exception ex) { RegistroErros.Gravar("cad", ex); }
            };
            webCad = web;
            AtualizarMemoriaWeb();
            AplicarTemaCad();
            core.Navigate(EnderecoCad);
        }
        catch { AreaCad.Children.Remove(web); web.Close(); webCad = null; throw; }
    }

    void EnviarCad(object mensagem)
    {
        if (!fechada) webCad?.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(mensagem, JsonVisor));
    }

    void AplicarEstadoCad(JsonElement m)
    {
        static bool Sim(JsonElement m, string nome) => m.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.True;
        static string? Texto(JsonElement m, string nome) => m.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var layouts = m.TryGetProperty("layouts", out var lista) && lista.ValueKind == JsonValueKind.Array
            ? lista.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!).Take(200).ToArray()
            : Array.Empty<string>();
        var selecao = m.TryGetProperty("selecao", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var q) ? q : 0;
        estadoCad = new(Sim(m, "documento"), Sim(m, "ocupado"), Sim(m, "principal"), Sim(m, "revisao"), Sim(m, "pan"), Texto(m, "desenho"),
            Texto(m, "layout") ?? "", layouts, selecao, Sim(m, "editavel"), Sim(m, "movel"), Sim(m, "areaVazia"));
        AplicarEstadoEdicaoCad(m);
        AtualizarTelaCad();
    }

    async void AoReceberCad(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (e.Source != EnderecoCad || fechada) return;
        JsonDocument json;
        string? tipo;
        try
        {
            json = JsonDocument.Parse(e.WebMessageAsJson);
            tipo = json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("tipo", out var t) ? t.GetString() : null;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException) { return; }
        using var guardaJson = json;
        var msg = json.RootElement;

        // Mensagens leves, fora da trava de operação: não podem se perder enquanto o app abre, grava ou consulta a IA.
        try
        {
            switch (tipo)
            {
                case null: return;
                case "estado": AplicarEstadoCad(msg); return;
                // Exibir (MainWindow.CadExibir.cs): estado dos painéis e das medições, cores das camadas e exportação da vista.
                case "exibirEstado" or "exibirCamadas" or "exibirExportar": await ReceberCadExibirAsync(tipo, msg); return;
                case "cancelarTerra":
                    if (!msg.TryGetProperty("pedido", out var cancelar) || (cancelar.ValueKind == JsonValueKind.Number &&
                        cancelar.TryGetInt32(out var numero) && numero == pedidoTerra)) consultaTerra?.Cancel();
                    return;
                case "copiar":
                    AreaTransferencia.Copiar(msg.TryGetProperty("texto", out var copiado) ? copiado.GetString() ?? "" : "");
                    return;
                case "pronto":
                    cadPronto = true;
                    paginaCadPronta.TrySetResult();
                    if (documentoCad != null) await MostrarDocumentoCadAsync(documentoCad, false, cadModificado);
                    AtualizarTelaCad();
                    if (moduloAtual != Modulo.Cad) DispatcherQueue.TryEnqueue(LiberarCadVazio);
                    return;
                // A consulta à IA não prende o desenho: o usuário segue trabalhando e pode cancelá-la.
                case "terra": await ConsultarTerraAsync(msg); return;
                // IA › conferência automática (MainWindow.CadIaConferencia.cs): cancelável e sempre responde (iaConfResposta ou iaConfFalha).
                case "iaConf": await ReceberIaConferenciaAsync(msg); return;
                // IA › assistente (MainWindow.CadIaAssistente.cs): consultas canceláveis que sempre respondem; aplicar o plano pega a trava lá.
                case string assistente when assistente.StartsWith("assistente.", StringComparison.Ordinal):
                    await ReceberCadIaAssistenteAsync(assistente, msg);
                    return;
            }
        }
        catch (Exception ex)
        {
            if (fechada) return;
            RegistroErros.Gravar("cad", ex);
            EnviarCad(new { tipo = "erro", mensagem = ex.Message });
            return;
        }

        // A página fica "ocupada" ao pedir uma operação: toda recusa responde, senão ela não sairia mais desse estado.
        if (fechando || !await operacaoCad.WaitAsync(0))
        {
            EnviarCad(new { tipo = "cancelado", mensagem = "Aguarde a operação em andamento terminar e tente de novo." });
            return;
        }
        cadEmOperacao = true;
        HabilitarFaixaCad();
        try
        {
            switch (tipo)
            {
                case "novo":
                    if (!await ResolverAlteracoesCadAsync()) { EnviarCad(new { tipo = "cancelado" }); break; }
                    var vazio = DocumentoCad.Novo();
                    await MostrarDocumentoCadAsync(vazio, false, false);
                    documentoCad = vazio;
                    nomeRevisaoCad = null;
                    cadModificado = false;
                    break;
                case "fechar":
                    if (!await ResolverAlteracoesCadAsync()) { EnviarCad(new { tipo = "cancelado" }); break; }
                    documentoCad = null;
                    planoPendenteCad = null;
                    planoAplicadoCad = null;
                    nomeRevisaoCad = null;
                    cadModificado = false;
                    EnviarCad(new { tipo = "fechado" });
                    break;
                case "abrir":
                case "abrirRevisao":
                    var revisao = tipo == "abrirRevisao";
                    if (revisao && documentoCad == null) { EnviarCad(new { tipo = "cancelado", mensagem = "Abra um desenho antes de carregar a revisão." }); break; }
                    var caminho = await Perguntas.Atual.AbrirArquivoAsync(".dwg;.dxf");
                    if (caminho == null) { EnviarCad(new { tipo = "cancelado" }); break; }
                    if (!revisao && !await ResolverAlteracoesCadAsync()) { EnviarCad(new { tipo = "cancelado" }); break; }
                    await AbrirDocumentoCadAsync(caminho, revisao);
                    break;
                case "criar" when documentoCad != null:
                    var pontos = msg.GetProperty("pontos").Deserialize<double[][]>() ?? [];
                    var ferramenta = msg.GetProperty("ferramenta").GetString()!;
                    var camadaLayout = msg.GetProperty("layout").GetString()!;
                    var conteudo = msg.TryGetProperty("texto", out var textoCad) ? textoCad.GetString() : null;
                    double? altura = msg.TryGetProperty("altura", out var h) && h.ValueKind == JsonValueKind.Number ? h.GetDouble() : null;
                    var criado = documentoCad.Criar(ferramenta, camadaLayout, pontos, conteudo, altura);
                    cadModificado = true;
                    await MostrarDocumentoCadAsync(documentoCad, false, true, criado);
                    break;
                // Editar (MainWindow.CadEdicao.cs): desfazer, refazer, excluir, mover, copiar e girar, com histórico no documento.
                case "edicao" when documentoCad != null:
                    await ExecutarEdicaoCadAsync(msg);
                    break;
                case "mover" when documentoCad != null:
                    documentoCad.Mover(msg.GetProperty("id").GetString()!, msg.GetProperty("dx").GetDouble(), msg.GetProperty("dy").GetDouble());
                    cadModificado = true;
                    await MostrarDocumentoCadAsync(documentoCad, false, true);
                    break;
                case "editar" when documentoCad != null:
                    var id = msg.GetProperty("id").GetString()!;
                    var texto = msg.GetProperty("texto").GetString()!;
                    documentoCad.EditarTexto(id, texto);
                    cadModificado = true;
                    await MostrarDocumentoCadAsync(documentoCad, false, true);
                    break;
                case "salvarCopia" when documentoCad != null:
                    if (!await SalvarCopiaCadAsync()) EnviarCad(new { tipo = "cancelado" });
                    break;
                case "qgis":
                    if (fichaVisorAtual?.LoteSelecionado?.Geometria is not { } lote || baseDoVisor == null)
                        throw new InvalidOperationException("Em Imóveis, abra o Visualizador QGIS, clique no lote e volte ao CAD.");
                    var idLote = fichaVisorAtual.InscricaoFormatada;
                    var baseMapa = baseDoVisor;
                    EnviarCad(new { tipo = "qgis", dados = await Task.Run(() => ReferenciaCad(baseMapa, lote, idLote)) });
                    break;
                default:
                    // Pedido que não vale agora (sem desenho aberto) ou desconhecido: a página sai do estado "ocupada".
                    EnviarCad(new { tipo = "cancelado", mensagem = documentoCad == null ? "Abra um desenho antes." : "" });
                    break;
            }
        }
        catch (Exception ex) when (!fechada)
        {
            RegistroErros.Gravar("cad", ex);
            EnviarCad(new { tipo = "erro", mensagem = ex.Message });
        }
        catch (Exception) when (fechada) { }
        finally { cadEmOperacao = false; operacaoCad.Release(); AtualizarTelaCad(); }
    }

    /// <summary>Interpreta a seleção (ou explica um apontamento) com o assistente, só a pedido do usuário. Fora da trava de operação:
    /// o resumo é tirado do desenho na hora do pedido e a espera pela IA (até 4 minutos) não bloqueia a página nem a faixa. Uma consulta
    /// por vez; a página pode cancelá-la (<c>cancelarTerra</c>) e fechar a janela também a encerra (<see cref="vidaCad"/>).</summary>
    async Task ConsultarTerraAsync(JsonElement msg)
    {
        var pedido = msg.TryGetProperty("pedido", out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var n) ? n : 0;
        void Falhar(string mensagem, bool cancelada = false) => EnviarCad(new { tipo = "terraFalha", pedido, mensagem, cancelada });
        if (consultaTerra is { IsCancellationRequested: false }) { Falhar("Há uma consulta ao assistente em andamento. Aguarde a resposta ou cancele a consulta."); return; }
        if (documentoCad is not { } doc) { Falhar("Abra um desenho antes de consultar o assistente."); return; }
        var consulta = CancellationTokenSource.CreateLinkedTokenSource(vidaCad.Token);
        var marca = doc.MarcaDoHistorico();
        pedidoTerra = pedido;
        consultaTerra = consulta;
        HabilitarFaixaCad();
        try
        {
            var ids = IdsDaMensagemCad(msg, 30);
            var achado = msg.TryGetProperty("verificacao", out var achadoCad) ? achadoCad.GetString() : null;
            if (ids.Count == 0 && string.IsNullOrWhiteSpace(achado)) throw new InvalidOperationException("Selecione uma entidade ou execute uma conferência.");
            var resumo = JsonSerializer.Serialize(new { selecao = doc.ResumoSelecao(ids), verificacao = achado }, JsonTerra);
            var resultado = await ConsultarCadEscolhidoAsync(ModeloPrancha.Ler(ajustes.ModeloCad), await LerPecasAsync(),
                "Confira as relações e medidas da seleção ou explique o apontamento preservando situação e valores. Responda em até duas frases.", resumo, consulta.Token, false);
            consulta.Token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(doc, documentoCad) || !ReferenceEquals(marca, doc.MarcaDoHistorico()))
                throw new InvalidOperationException("O desenho mudou durante a consulta. Selecione a região atual.");
            var resposta = resultado.Ia + " · " + resultado.Texto;
            EnviarCad(new { tipo = "terra", pedido, texto = resposta });
        }
        catch (OperationCanceledException)
        {
            if (!fechada) Falhar("Consulta ao assistente cancelada.", cancelada: true);
        }
        catch (Exception ex)
        {
            if (fechada) return;
            RegistroErros.Gravar("cad", ex);
            Falhar(ex.Message);
        }
        finally
        {
            if (ReferenceEquals(consultaTerra, consulta)) consultaTerra = null;
            consulta.Dispose();
            if (!fechada) HabilitarFaixaCad();
        }
    }

    async Task<bool> SalvarCopiaCadAsync()
    {
        if (documentoCad is not { } doc) return false;
        // A cópia sai no formato do original (um DXF continua DXF): converter para DWG sem o usuário pedir pode perder objetos.
        // O nome sugerido leva a extensão: o seletor tira a última "extensão" do nome, e "Planta v1.2 - revisado" virava "Planta v1".
        var destino = await Perguntas.Atual.SalvarArquivoAsync(Path.GetFileNameWithoutExtension(doc.Nome) + " - revisado" + doc.ExtensaoDaCopia, doc.ExtensaoDaCopia);
        if (destino == null) return false;
        await Task.Run(() => doc.SalvarCopia(destino));
        // Só marca como gravado se o desenho aberto ainda é o que foi gravado.
        if (ReferenceEquals(doc, documentoCad)) { cadModificado = false; doc.MarcarGravado(); }
        EnviarCad(new { tipo = "salvo", mensagem = "Cópia gravada em " + destino });
        return true;
    }

    static ContentDialog DialogoSalvarDesenho(string nome) => new()
    {
        Title = "Salvar as alterações no desenho?",
        Content = nome,
        PrimaryButtonText = "Salvar cópia",
        SecondaryButtonText = "Descartar",
        CloseButtonText = "Cancelar",
        DefaultButton = ContentDialogButton.Close
    };

    async Task<bool> ResolverAlteracoesCadAsync()
    {
        if (!cadModificado || documentoCad is not { } doc) return true;
        var escolha = await filaDialogos.MostrarAsync(DialogoSalvarDesenho(doc.Nome), Glifos.SalvarComo);
        return escolha == ContentDialogResult.Secondary || (escolha == ContentDialogResult.Primary && await SalvarCopiaCadAsync());
    }

    async Task AbrirDocumentoCadAsync(string caminho, bool revisao)
    {
        using var abertura = CancellationTokenSource.CreateLinkedTokenSource(vidaCad.Token);
        aberturaCad = abertura;
        try
        {
            var novo = await Task.Run(() => DocumentoCad.Abrir(caminho), abertura.Token);
            await MostrarDocumentoCadAsync(novo, revisao, false, cancelamento: abertura.Token);
            nomeRevisaoCad = revisao ? novo.Nome : null;
            if (revisao) return;
            documentoCad = novo;
            cadModificado = false;
            AtualizarTelaCad();
        }
        catch (OperationCanceledException) when (abertura.IsCancellationRequested)
        {
            EnviarCad(new { tipo = "cancelado", mensagem = "Abertura do desenho cancelada." });
        }
        finally { aberturaCad = null; }
    }

    async Task MostrarDocumentoCadAsync(DocumentoCad doc, bool revisao, bool atualizacao, string? selecionado = null,
        CancellationToken cancelamento = default)
    {
        var json = await Task.Run(() => doc.MensagemParaVisor(revisao, atualizacao, selecionado, cancelamento), cancelamento);
        cancelamento.ThrowIfCancellationRequested();
        if (!fechada) webCad?.CoreWebView2?.PostWebMessageAsJson(json);
    }

    async Task<bool> PodeFecharCadAsync()
    {
        aberturaCad?.Cancel();
        await operacaoCad.WaitAsync();
        try { return await ResolverAlteracoesCadAsync(); }
        finally { operacaoCad.Release(); }
    }

    static bool ReferenciaUtm24S(CamadaCarregada? camada)
    {
        if (camada == null) return false;
        // O leitor da base reprojeta as camadas geográficas para o referencial municipal.
        if (camada.Geografica) return true;
        var prj = Path.ChangeExtension(camada.Fonte.Caminho, ".prj");
        if (!File.Exists(prj)) return false;
        var wkt = File.ReadAllText(prj).Replace("_", "").Replace(" ", "").ToUpperInvariant();
        return wkt.Contains("SIRGAS2000") && (wkt.Contains("UTMZONE24S") || wkt.Contains("UTM24S") ||
            wkt.Contains("\"EPSG\",\"31984\"") || wkt.Contains("\"EPSG\",31984"));
    }

    static object ReferenciaCad(BaseQgis b, Geometry geometria, string inscricao)
    {
        if (!ReferenciaUtm24S(b[Camada.Lotes]))
            throw new InvalidOperationException("A camada de lotes deve estar em SIRGAS 2000 / UTM 24S.");
        if (geometria.NumGeometries != 1 || geometria.GetGeometryN(0) is not Polygon lote)
            throw new InvalidOperationException("A comparação exige um lote cadastral com um contorno contínuo.");
        static double[][] Coordenadas(LineString anel) => anel.Coordinates.Select(p => new[] { p.X, p.Y }).ToArray();
        static double[][][] Aneis(Polygon poligono) => new[] { poligono.ExteriorRing }
            .Concat(poligono.InteriorRings).Select(Coordenadas).ToArray();
        var aneis = Aneis(lote);
        var zonas = new List<object>();
        var nomes = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        if (b[Camada.Zoneamento] is { } camada && ReferenciaUtm24S(camada))
            foreach (var zona in camada.Perto(lote.EnvelopeInternal))
            {
                var nome = zona.Atributo("ZONA");
                if (nome == null || zona.Geometria is not { } g) continue;
                for (int i = 0; i < g.NumGeometries; i++)
                {
                    if (g.GetGeometryN(i) is not Polygon p || !p.Intersects(lote) || p.Intersection(lote).Area <= 0) continue;
                    var partes = Aneis(p);
                    zonas.Add(new { name = nome, points = partes[0], rings = partes });
                    nomes.Add(nome);
                }
            }
        return new { parcelId = inscricao, crs = "SIRGAS 2000 / UTM 24S", points = aneis[0], rings = aneis, zone = string.Join(", ", nomes), zones = zonas };
    }
}
