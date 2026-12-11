using System.Text.Json;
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
    readonly TaskCompletionSource paginaCadPronta = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly CancellationTokenSource vidaCad = new();
    readonly SemaphoreSlim operacaoCad = new(1);
    WebView2? webCad;
    Task? iniciandoCad;
    bool cadPronto, cadModificado, cadEmOperacao;
    DocumentoCad? documentoCad;
    string? nomeArquivoCad;

    void RegistrarComandosCad()
    {
        foreach (var c in Faixas.Comandos(Faixas.Para(Modulo.Cad)).Where(c => c.Id.StartsWith("cad.", StringComparison.Ordinal)))
            manipuladores[c.Id] = () =>
            {
                if (moduloAtual == Modulo.Cad && cadPronto) EnviarCad(new { tipo = "comando", id = c.Id[4..] });
                return Task.CompletedTask;
            };
    }

    void HabilitarFaixaCad()
    {
        if (moduloAtual != Modulo.Cad) return;
        foreach (var c in Faixas.Comandos(Faixas.Para(Modulo.Cad)).Where(c => c.Id.StartsWith("cad.", StringComparison.Ordinal)))
            Faixa.Habilitar(c.Id, cadPronto && !cadEmOperacao && (c.Id == ComandosApp.CadAbrir || documentoCad != null));
    }

    async Task EntrarNoCadAsync()
    {
        HabilitarFaixaCad();
        if (webCad?.CoreWebView2 != null) return;
        try { await (iniciandoCad ??= PrepararCadAsync()); }
        catch (Exception ex) { MostrarMensagem(InfoBarSeverity.Error, "Abrir CAD", ex.Message); }
        finally { iniciandoCad = null; }
    }

    async Task PrepararCadAsync()
    {
        var ambiente = R.Navegador.CoreWebView2?.Environment ?? await ambienteDaTela.Task.WaitAsync(TimeSpan.FromSeconds(60));
        var web = new WebView2();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(web, "Desenho e conferência CAD");
        PainelCad.Children.Add(web);
        try
        {
            await web.EnsureCoreWebView2Async(ambiente, FabricaWebView2.OpcoesController(ambiente));
            var core = web.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Profile.PreferredColorScheme = Raiz.ActualTheme == ElementTheme.Dark
                ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;
            core.AddWebResourceRequestedFilter("https://cad.pmvni.invalid/*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (sender, e) =>
            {
                var arquivo = new Uri(e.Request.Uri).AbsolutePath;
                var recurso = arquivo switch { "/cad.html" => "cad.html", "/cad-checks.js" => "cad-checks.js", _ => null };
                var fluxo = recurso is null ? null : typeof(MainWindow).Assembly.GetManifestResourceStream("Pmvni.App." + recurso);
                var tipo = arquivo.EndsWith(".html", StringComparison.Ordinal) ? "text/html" : "application/javascript";
                e.Response = fluxo is null ? sender.Environment.CreateWebResourceResponse(null, 404, "Not found", "")
                    : sender.Environment.CreateWebResourceResponse(fluxo.AsRandomAccessStream(), 200, "OK",
                        $"Content-Type: {tipo}; charset=utf-8\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'; script-src 'self' 'unsafe-inline'; style-src 'unsafe-inline'; img-src data:; base-uri 'none'; object-src 'none'; form-action 'none'");
            };
            core.NavigationStarting += (_, e) => e.Cancel = e.Uri != EnderecoCad;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.WebMessageReceived += AoReceberCad;
            webCad = web;
            core.Navigate(EnderecoCad);
        }
        catch { PainelCad.Children.Remove(web); web.Close(); webCad = null; throw; }
    }

    void EnviarCad(object mensagem)
    {
        if (!fechada) webCad?.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(mensagem, JsonVisor));
    }

    async void AoReceberCad(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (e.Source != EnderecoCad || fechada || fechando) return;
        if (!await operacaoCad.WaitAsync(0)) return;
        cadEmOperacao = true;
        HabilitarFaixaCad();
        try
        {
            using var json = JsonDocument.Parse(e.WebMessageAsJson);
            var msg = json.RootElement;
            var tipo = msg.GetProperty("tipo").GetString();
            switch (tipo)
            {
                case "pronto":
                    cadPronto = true;
                    paginaCadPronta.TrySetResult();
                    if (documentoCad != null) await MostrarDocumentoCadAsync(documentoCad, false, cadModificado);
                    break;
                case "novo":
                    if (!await ResolverAlteracoesCadAsync()) { EnviarCad(new { tipo = "cancelado" }); break; }
                    var vazio = DocumentoCad.Novo();
                    await MostrarDocumentoCadAsync(vazio, false, false);
                    documentoCad = vazio;
                    nomeArquivoCad = "Desenho novo";
                    cadModificado = false;
                    break;
                case "fechar":
                    if (!await ResolverAlteracoesCadAsync()) { EnviarCad(new { tipo = "cancelado" }); break; }
                    documentoCad = null;
                    nomeArquivoCad = null;
                    cadModificado = false;
                    EnviarCad(new { tipo = "fechado" });
                    break;
                case "abrir":
                case "abrirRevisao":
                    var revisao = tipo == "abrirRevisao";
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
                case "terra" when documentoCad != null:
                    var ids = msg.GetProperty("ids").EnumerateArray().Select(v => v.GetString()!).Distinct().Take(31).ToArray();
                    if (ids.Length > 30) throw new InvalidOperationException("Selecione até 30 entidades para conferir com o Terra.");
                    var achado = msg.TryGetProperty("verificacao", out var achadoCad) ? achadoCad.GetString() : null;
                    if (ids.Length == 0 && string.IsNullOrWhiteSpace(achado)) throw new InvalidOperationException("Selecione uma entidade ou execute uma conferência.");
                    var resumo = JsonSerializer.Serialize(new { selecao = documentoCad.ResumoSelecao(ids), verificacao = achado }, JsonVisor);
                    var resposta = await AssistenteCad.ResponderAsync(await LerPecasAsync(), ajustes.RotaCodex, resumo, string.IsNullOrWhiteSpace(achado), vidaCad.Token);
                    EnviarCad(new { tipo = "terra", texto = resposta });
                    break;
                case "copiar":
                    AreaTransferencia.Copiar(msg.GetProperty("texto").GetString() ?? "");
                    break;
            }
        }
        catch (Exception ex) when (!fechada)
        {
            RegistroErros.Gravar("cad", ex);
            EnviarCad(new { tipo = "erro", mensagem = ex.Message });
        }
        catch (Exception) when (fechada) { }
        finally { cadEmOperacao = false; operacaoCad.Release(); if (!fechada) HabilitarFaixaCad(); }
    }

    async Task<bool> SalvarCopiaCadAsync()
    {
        if (documentoCad == null) return false;
        var destino = await Perguntas.Atual.SalvarArquivoAsync(nomeArquivoCad + " - revisado", ".dwg");
        if (destino == null) return false;
        await Task.Run(() => documentoCad.SalvarCopia(destino));
        cadModificado = false;
        EnviarCad(new { tipo = "salvo", mensagem = "Cópia gravada em " + destino });
        return true;
    }

    async Task<bool> ResolverAlteracoesCadAsync()
    {
        if (!cadModificado) return true;
        var dialogo = new ContentDialog
        {
            Title = "Salvar as alterações no desenho?",
            Content = nomeArquivoCad,
            PrimaryButtonText = "Salvar cópia",
            SecondaryButtonText = "Descartar",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Close
        };
        var escolha = await filaDialogos.MostrarAsync(dialogo);
        return escolha == ContentDialogResult.Secondary || (escolha == ContentDialogResult.Primary && await SalvarCopiaCadAsync());
    }

    async Task AbrirDocumentoCadAsync(string caminho, bool revisao)
    {
        var novo = await Task.Run(() => DocumentoCad.Abrir(caminho));
        await MostrarDocumentoCadAsync(novo, revisao, false);
        if (revisao) return;
        documentoCad = novo;
        nomeArquivoCad = Path.GetFileNameWithoutExtension(caminho);
        cadModificado = false;
    }

    async Task MostrarDocumentoCadAsync(DocumentoCad doc, bool revisao, bool atualizacao, string? selecionado = null)
    {
        var json = await Task.Run(() => JsonSerializer.Serialize(new {
            tipo = revisao ? "revisao" : "documento", dados = doc.Modelo(), atualizacao, selecionado
        }, JsonVisor));
        if (!fechada) webCad?.CoreWebView2?.PostWebMessageAsJson(json);
    }

    async Task<bool> PodeFecharCadAsync()
    {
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
