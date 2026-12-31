using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Pmvni.Composicao.Web;
using Pmvni.Legislacao;
using Windows.System;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    const string HostPdf = "https://pdf.pmvni.invalid/";
    const string InicioPdf = HostPdf + "pdf.html";
    WebView2? webPdf;
    TaskCompletionSource inicioPdf = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly JsonSerializerOptions jsonPdf = new(JsonSerializerDefaults.Web);
    string chavePdf = "", caminhoPdf = "", alcancePdf = "Automático", modoPdf = "Técnico";
    bool pdfDoDisco;
    byte[]? bytesPdf;
    bool abrindoPdf, prontoPdf;
    double larguraPdf = 390;
    CancellationTokenSource? consultaPdf;
    TaskCompletionSource<JsonElement>? capturaPdf;
    string requisicaoPdf = "";
    JsonElement[] regioesPdf = [];
    static string DadosPdf => Path.Combine(PastaDados.Raiz, "PDF");
    static string PreferenciasPdf => Path.Combine(DadosPdf,"preferencias.json");
    string SessaoPdf => Path.Combine(DadosPdf,chavePdf+".json");
    sealed class PreferenciasDaPrancha
    {
        public List<string> Ocultas { get; set; } = [];
        public double Largura { get; set; } = 390;
        public List<string> Recentes { get; set; } = [];
        public List<string> Favoritos { get; set; } = [];
    }
    sealed record TurnoPdf(string Pergunta, string Resposta, string Modelo, JsonElement[] Regioes, DateTimeOffset Data, int Conversa)
    {
        public List<FontePrancha> Fontes { get; init; } = [];
        public string[] Arquivos { get; init; } = [];
        public bool Comparacao { get; init; }
        public string? AlcanceSemFontes { get; init; }
        public string? ChaveModelo { get; init; }
        public bool Consulta { get; init; }
        public UsoConsultaPdf? Uso { get; init; }
        public double[]? ValoresCalculo { get; init; }
        public AcaoPdf? Comando { get; init; }
        public string Estado { get; set; } = "";
    }
    sealed class HistoricoPdf
    {
        public List<TurnoPdf> Turnos { get; set; } = [];
        public int Conversa { get; set; }
        public string Rascunho { get; set; } = "";
    }
    PreferenciasDaPrancha preferenciasPdf = new();
    HistoricoPdf historicoPdf = new();

    readonly HashSet<string> leiturasPdfFalhas = new(StringComparer.OrdinalIgnoreCase);

    T LerDadosPdf<T>(string arquivo) where T:new()
    {
        // Regiões são JSON livre. Verifique os campos usados ao montar os botões de evidência
        // antes de devolver a sessão, para um histórico inválido não impedir a abertura do PDF.
        static bool RegiaoValida(JsonElement regiao) =>
            regiao.ValueKind == JsonValueKind.Object &&
            regiao.TryGetProperty("page", out var pagina) && pagina.ValueKind == JsonValueKind.Number &&
            pagina.TryGetInt32(out var numero) && numero > 0 &&
            (!regiao.TryGetProperty("filename", out var nome) || nome.ValueKind is JsonValueKind.String or JsonValueKind.Null);

        try
        {
            leiturasPdfFalhas.Remove(arquivo);
            var valor = JsonSerializer.Deserialize<T>(File.ReadAllText(arquivo), jsonPdf);
            if (valor is null ||
                valor is PreferenciasDaPrancha p && (p.Ocultas is null || p.Recentes is null || p.Favoritos is null) ||
                valor is HistoricoPdf h && (h.Rascunho is null || h.Turnos is null || h.Turnos.Any(t =>
                    t is null || t.Pergunta is null || t.Resposta is null || t.Modelo is null || t.Estado is null ||
                    t.Regioes is null || !t.Regioes.All(RegiaoValida) || t.Arquivos is null ||
                    t.Fontes is null || t.Fontes.Any(f => f is null || f.Id is null))))
                throw new JsonException("Dados incompletos da página PDF.");
            return valor;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new(); }
        catch (JsonException e)
        {
            try { File.Copy(arquivo, arquivo + "." + Guid.NewGuid().ToString("N") + ".bak"); }
            catch (Exception copia) { leiturasPdfFalhas.Add(arquivo); System.Diagnostics.Debug.WriteLine(copia.Message); }
            StatusPdf.Text = "Não foi possível recuperar os dados. " + e.Message;
        }
        catch (Exception e)
        {
            leiturasPdfFalhas.Add(arquivo);
            StatusPdf.Text = "Não foi possível recuperar os dados. " + e.Message;
        }
        return new();
    }
    void GravarDadosPdf(string arquivo, object dados)
    {
        // O valor inicial de uma leitura frustrada não pode substituir o último arquivo válido.
        if (leiturasPdfFalhas.Contains(arquivo))
        {
            StatusPdf.Text = "Não foi possível ler o arquivo anterior. As alterações não foram salvas. Reabra o PDF ou o Editor.";
            return;
        }
        var temp = arquivo + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temp,JsonSerializer.Serialize(dados,jsonPdf));
            File.Move(temp,arquivo,true);
        }
        finally { File.Delete(temp); }
    }
    void SalvarPdf()
    {
        if (Autoteste.Ativo) return;
        try
        {
            Directory.CreateDirectory(DadosPdf);
            preferenciasPdf.Largura = larguraPdf;
            GravarDadosPdf(PreferenciasPdf,preferenciasPdf);
            if (chavePdf.Length>0 && prontoPdf)
            {
                historicoPdf.Rascunho = PedidoPdf.Text;
                GravarDadosPdf(SessaoPdf,historicoPdf);
            }
        }
        catch (Exception e) { StatusPdf.Text = "Não foi possível salvar o histórico. " + e.Message; }
    }
    void CancelarConsultaPdf()
    {
        consultaPdf?.Cancel();
        PostPdf(new { type="cancel",key=chavePdf,request=requisicaoPdf });
    }
    void FecharPdf()
    {
        consultaPdf?.Cancel();
        if (webPdf is null) return;
        SalvarPdf();
        try { webPdf.Close(); } catch { }
    }
    void AtualizarModeloPdf()
    {
        if(compararModeloPdf==ajustes.ModeloPdf){compararModeloPdf=null;modoPdf="Técnico";}
        NomeModeloPdf.Text = ModeloDaPerguntaPdf.Nome(ModeloPrancha.Ler(ajustes.ModeloPdf));
        ToolTipService.SetToolTip(NomeModeloPdf, NomeModeloPdf.Text);
        var anexos = EvidenciasPdf.RotularAnexos(documentosPdf.Values, [Path.GetFileName(caminhoPdf)]);
        ContextoPdf.Text = alcancePdf+" · "+modoPdf + string.Concat(fontesPdf.Concat(anexos.Select(a=>a.Nome)).Select(s=>" · "+s)) +
            (ModeloPrancha.TentarLer(compararModeloPdf) is { } outro ? " · " + ModeloDaPerguntaPdf.Nome(outro) : "");
        ToolTipService.SetToolTip(ContextoPdf, ContextoPdf.Text);
        EnviarPdf.IsEnabled = prontoPdf && consultaPdf is null && aberturaReferenciaPdf is null;
        HabilitarFaixaPdf();
    }
    void HabilitarFaixaPdf()
    {
        if(moduloAtual!=Modulo.Pdf || Faixa.Definicao?.Modulo!=Modulo.Pdf)return;
        var livre = consultaPdf == null && aberturaReferenciaPdf == null;
        var temHistorico = historicoPdf.Turnos.Any(t=>t.Conversa==historicoPdf.Conversa && t.Consulta);
        var modelo = ModeloPrancha.Ler(ajustes.ModeloPdf);
        foreach(var (id,a) in CatalogoPdf.Acoes)
        {
            if(a.Grupo=="Modelo" && a.Nome is "ChatGPT" or "Claude" or "Esforço")
                Faixa.DefinirRotulo(id, ModeloDaPerguntaPdf.Rotulo(a.Nome, modelo));
            bool habilitado=a.Nome switch
            {
                "Abrir referência" => prontoPdf&&livre,
                _ when a.Grupo=="Calculadora" => livre,
                "Repetir" => prontoPdf&&temHistorico&&livre,
                "Cancelar" => consultaPdf!=null,
                "Tempo e consumo disponível" or "Arquivos consultados" => temHistorico,
                _ when a.Grupo=="Modelo" => livre,
                "Limpar seleção" or "Marcar seleção" => prontoPdf&&regioesPdf.Length>0,
                "Mostrar lateral" or "Recolher faixa" or "Tela cheia" => true,
                _ when a.Grupo is "Arquivo" or "Guia" or "Favoritos" => true,
                _ => prontoPdf&&livre
            };
            Faixa.Habilitar(id,habilitado);
        }
    }

    void RegistrarPdf()
    {
        consultarModeloPdf = PerguntarPranchaAsync;
        preferenciasPdf = LerDadosPdf<PreferenciasDaPrancha>(PreferenciasPdf);
        preferenciasPdf.Favoritos = preferenciasPdf.Favoritos.Where(t=>!string.IsNullOrWhiteSpace(t)).Distinct().ToList();
        larguraPdf = Math.Clamp(preferenciasPdf.Largura, 300, 820);
        preferenciasPdf.Ocultas = preferenciasPdf.Ocultas.Intersect(CatalogoPdf.Faixa.Abas
            .Skip(1).SkipLast(1).Select(a => a.Nome)).ToList();
        manipuladores[ComandosApp.PdfAbrir] = () => AbrirDocumentoPdfAsync();
        manipuladores[ComandosApp.ProcessosAnalisarPdf] = async () =>
        {
            var caminho = entradaEscolhida?.Caminho;
            await MudarModuloAsync(Modulo.Pdf);
            if (string.Equals(Path.GetExtension(caminho),".pdf",StringComparison.OrdinalIgnoreCase)) await AbrirDocumentoPdfAsync(caminho);
            else await EscolherPdfAsync(true);
        };
        foreach (var (id,acao) in CatalogoPdf.Acoes)
            manipuladores[id] = () => ComandoPdfAsync(acao);
        AbrirPdf.Click += async (_,_) => await AbrirDocumentoPdfAsync();
        RecentesPdf.Click += async (_,_) => await EscolherPdfAsync(false);
        AlternarPdf.Click += (_,_) => MostrarLateralPdf(LateralPdf.Visibility != Visibility.Visible);
        FecharLateralPdf.Click += (_,_) => MostrarLateralPdf(false);
        DivisorPdf.Ligar(LateralPdf, 390, () =>
        {
            larguraPdf = DivisorPdf.Preferida;
            AjustarPainelPdf();
        }, larguraPdf);
        CorpoPdf.SizeChanged += (_,_) => AjustarPainelPdf();
        EnviarPdf.Click += async (_,_) => await EnviarPedidoPdfAsync();
        CancelarPdf.Click += (_,_) => CancelarConsultaPdf();
        PedidoPdf.KeyDown += async (_,e) =>
        {
            if (e.Key != VirtualKey.Enter || !Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)) return;
            e.Handled = true;
            await EnviarPedidoPdfAsync();
        };
        PrepararConversaPdf();
        VistaPdf.SelectionChanged += (_,_) => { ExibirConversaPdf(); Movimento.Painel(MensagensPdf); };
        NovaPdf.Click += (_,_) => TrocarConversaPdf(
            historicoPdf.Turnos.Select(t=>t.Conversa).Append(historicoPdf.Conversa).Max()+1, nova:true);
        Raiz.ActualThemeChanged += (_,_) => TemaPdf();
    }
    void TemaPdf()
    {
        if (fechada || webPdf?.CoreWebView2 is not { } core) return;
        _ = AplicarTemaWebViewAsync(core, Raiz.ActualTheme == ElementTheme.Dark);
    }
    static (bool compacto, double largura) DimensoesPainelPdf(double janela, double preferida)
    {
        const double margem = DisposicaoVisor.Margem;
        // Só sobrepor a prancha quando não houver lugar para os dois lados.
        var compacto = janela < 700;
        var maximo = Math.Max(0, janela - 2 * margem - (compacto ? (janela >= 582 ? 270 : 0) : 340));
        return (compacto, Math.Min(Math.Clamp(preferida, 300, 820), maximo));
    }

    void AjustarPainelPdf()
    {
        var w = CorpoPdf.ActualWidth;
        if (w <= 0) return;
        var (compacto, largura) = DimensoesPainelPdf(w, larguraPdf);
        var visivel = LateralPdf.Visibility == Visibility.Visible;
        LateralPdf.Width = largura;
        DivisorPdf.Visibility = w <= 300 + 2 * DisposicaoVisor.Margem ? Visibility.Collapsed : Visibility.Visible;
        // O mesmo contêiner dispõe o estado vazio e o WebView2. A folha, a busca e o recorte
        // passam a usar a área disponível sem converter as coordenadas do documento.
        var reserva = visivel && (!compacto || w >= 582) ? largura + 2 * DisposicaoVisor.Margem : 0;
        AreaPdf.Margin = new Thickness(0, 0, reserva, 0);
    }
    void MostrarLateralPdf(bool sim=true)
    {
        var abrindo = sim && LateralPdf.Visibility != Visibility.Visible;
        LateralPdf.Visibility = sim ? Visibility.Visible : Visibility.Collapsed;
        AjustarPainelPdf();
        if (abrindo) Movimento.Lateral(LateralPdf);
    }
    async Task EscolherPdfAsync(bool processo)
    {
        try
        {
            var pasta = processoEscolhido?.Pasta;
            if (processo && pasta is null) { StatusPdf.Text="Selecione o processo na página Processos."; MostrarLateralPdf(); return; }
            var leitura = processo ? await Task.Run(() => ArquivosDaPrancha.Listar(pasta!)) : null;
            var arquivos = leitura?.Caminhos ?? preferenciasPdf.Recentes;
            if (leitura is not null && arquivos.Count > 300)
            {
                var escolha = await PerguntarAnexosPdfAsync("Abrir PDF", arquivos.Select(f => Path.GetRelativePath(pasta!, f)).ToArray(),
                    pasta + leitura.Aviso, abrir: true);
                if (escolha.Count == 1 && !fechada) await AbrirDocumentoPdfAsync(Path.Combine(pasta!, escolha[0]));
                return;
            }
            var menu = PartesDoMotor.CriarMenu();
            if (leitura is { Omitidos: > 0 })
                menu.Items.Add(new MenuFlyoutItem { Text = leitura.Aviso.Trim(), IsEnabled = false });
            foreach (var arquivo in arquivos)
            {
                var item = new MenuFlyoutItem { Text = processo ? Path.GetRelativePath(pasta!,arquivo) : arquivo };
                Dicas.Aplicar(item, item.Text, "Abre este documento no leitor de PDF do Editor.");
                item.Click += async (_,_) => await AbrirDocumentoPdfAsync(arquivo);
                menu.Items.Add(item);
            }
            if (arquivos.Count==0)
            {
                var indisponivel = new MenuFlyoutItem { Text="Nenhum PDF disponível",IsEnabled=false };
                Dicas.Aplicar(indisponivel, indisponivel.Text, "A lista de PDFs está vazia.");
                menu.Items.Add(indisponivel);
            }
            menu.ShowAt(ArquivoPdf);
        }
        catch(Exception e){ MostrarLateralPdf(); StatusPdf.Text=e.Message; }
    }
    async Task AbrirDocumentoPdfAsync(string? caminho=null, byte[]? anexo=null)
    {
        if (abrindoPdf) return;
        abrindoPdf=true;
        try
        {
            caminho ??= await Perguntas.Atual.AbrirArquivoAsync(".pdf");
            if (string.IsNullOrEmpty(caminho)) return;
            if (!string.Equals(Path.GetExtension(caminho),".pdf",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Escolha um arquivo PDF.");
            StatusPdf.Text="Abrindo a prancha…";
            var dados = anexo ?? await File.ReadAllBytesAsync(caminho);
            var hash = await Task.Run(()=>Convert.ToHexString(SHA256.HashData(dados)));
            try { await PrepararPdfAsync(); }
            catch
            {
                if(webPdf!=null){ AreaPdf.Children.Remove(webPdf);webPdf.Close();webPdf=null; }
                VazioPdf.Visibility=Visibility.Visible;
                inicioPdf=new(TaskCreationOptions.RunContinuationsAsynchronously);
                throw;
            }
            consultaPdf?.Cancel();
            SalvarPdf();
            prontoPdf=false;
            bytesPdf=dados;
            chavePdf=hash;
            caminhoPdf=caminho;
            pdfDoDisco=anexo is null && Path.IsPathFullyQualified(caminho);
            filtroDoHistoricoPdf=""; modoPdf="Técnico"; compararModeloPdf=null;
            fontesPdf.Clear();
            documentosPdf.Clear();
            LimparReferenciaPdf();
            alcancePdf="Automático";
            historicoPdf=LerDadosPdf<HistoricoPdf>(SessaoPdf);
            PedidoPdf.Text=historicoPdf.Rascunho;
            ArquivoPdf.Text=Path.GetFileName(caminho);
            VazioPdf.Visibility=Visibility.Collapsed;
            webPdf!.Visibility=Visibility.Visible;
            regioesPdf=[];
            resultadosBuscaPdf=[];
            SelecoesPdf.Children.Clear();
            VistaPdf.SelectedIndex=0;
            ExibirConversaPdf();
            AtualizarModeloPdf();
            PostPdf(new { type="open",key=chavePdf,filename=Path.GetFileName(caminho) });
        }
        catch(Exception e){ MostrarLateralPdf(); StatusPdf.Text=e.Message; }
        finally { abrindoPdf=false; }
    }
    void PostPdf(object msg) => webPdf?.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(msg,jsonPdf));

    async Task PrepararPdfAsync()
    {
        if (webPdf is null)
        {
            var ambiente=await AmbienteDaTelaAsync();
            var web=new WebView2 { DefaultBackgroundColor = Microsoft.UI.Colors.Transparent };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(web, "Prancha PDF e ferramentas de seleção");
            webPdf=web;
            AreaPdf.Children.Add(web);
            await web.EnsureCoreWebView2Async(ambiente,FabricaWebView2.OpcoesController(ambiente));
            MotorInterface.Acompanhar(web);
            AtualizarMemoriaWeb();
            TemaPdf();
            var core=web.CoreWebView2;
            await DicasWeb.InstalarAsync(core);
            core.Settings.AreHostObjectsAllowed=false;
            core.Settings.AreDefaultContextMenusEnabled=false;
            core.Settings.IsStatusBarEnabled=false;
            core.Settings.IsZoomControlEnabled=false;
            core.AddWebResourceRequestedFilter(HostPdf+"*",CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (sender,e) =>
            {
                var file=new Uri(e.Request.Uri).AbsolutePath.TrimStart('/');
                Stream? stream=null;
                if (file=="doc/"+chavePdf && bytesPdf!=null) stream=new MemoryStream(bytesPdf,false);
                else if(candidataPdf is { } candidata && file=="ref/"+candidata.Hash) stream=new MemoryStream(candidata.Dados,false);
                else if(file=="ref/"+hashReferenciaPdf && referenciaPdf!=null) stream=new MemoryStream(referenciaPdf,false);
                else if (file == "pdf.html") stream = MotorInterface.Html(file);
                else if (file is "pdf.js" or "pdf-inicio.js") stream=typeof(MainWindow).Assembly.GetManifestResourceStream("Pmvni.App."+file);
                else if (file.StartsWith("pdfjs/") && RecursosLegislacao.ShaPdfJs.ContainsKey(file[6..]) && RecursosLegislacao.Ler(file) is { } data)
                    stream=new MemoryStream(data,false);
                var tipo=Path.GetExtension(file) switch { ".html"=>"text/html; charset=utf-8",".js" or ".mjs"=>"text/javascript; charset=utf-8",
                    ".wasm"=>"application/wasm",_=>(file.StartsWith("doc/")||file.StartsWith("ref/"))?"application/pdf":"application/octet-stream" };
                e.Response=stream is null ? sender.Environment.CreateWebResourceResponse(null,404,"Not found","") :
                    sender.Environment.CreateWebResourceResponse(stream.AsRandomAccessStream(),200,"OK",
                    $"Content-Type: {tipo}\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'; script-src 'self' 'wasm-unsafe-eval'; worker-src 'self'; style-src 'unsafe-inline'; connect-src 'self'; img-src data: blob:; font-src 'self' data: blob:; base-uri 'none'; form-action 'none'");
            };
            core.NavigationStarting+=(_,e)=>e.Cancel=e.Uri!=InicioPdf;
            core.NewWindowRequested+=(_,e)=>e.Handled=true;
            core.WebMessageReceived+=(remetente,args)=>{if(ReferenceEquals(webPdf,web)) ReceberPdf(remetente,args);};
            core.NavigationCompleted+=(_,args)=>
            {
                if(ReferenceEquals(webPdf,web)&&!args.IsSuccess)
                    inicioPdf.TrySetException(new InvalidOperationException("O leitor PDF não carregou. "+args.WebErrorStatus));
            };
            core.ProcessFailed+=(_,_)=>
            {
                if(fechada||!ReferenceEquals(webPdf,web))return;
                SalvarPdf();
                consultaPdf?.Cancel();
                prontoPdf=false;
                LimparReferenciaPdf();
                webPdf=null;
                inicioPdf.TrySetException(new InvalidOperationException("O leitor PDF foi interrompido."));
                inicioPdf=new(TaskCreationOptions.RunContinuationsAsynchronously);
                AreaPdf.Children.Remove(web);
                web.Close();
                VazioPdf.Visibility=Visibility.Visible;
                StatusPdf.Text="O leitor PDF foi interrompido. Abra novamente a prancha.";
                AtualizarModeloPdf();
            };
            core.Navigate(InicioPdf);
        }
        await inicioPdf.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    async void ReceberPdf(CoreWebView2 sender,CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (fechada || e.Source!=InicioPdf) return;
        try
        {
            using var doc=JsonDocument.Parse(e.WebMessageAsJson);
            var m=doc.RootElement;
            var tipo=m.GetProperty("type").GetString();
            if (tipo=="bootError"){inicioPdf.TrySetException(new InvalidOperationException(m.GetProperty("text").GetString()));return;}
            if (tipo=="ready"){inicioPdf.TrySetResult();return;}
            if (m.GetProperty("key").GetString()!=chavePdf) return;
            switch(tipo)
            {
                case "choose": await AbrirDocumentoPdfAsync();break;
                case "opened":
                    prontoPdf=true;
                    // Anexos IMAP abertos em memória não têm caminho local para reabrir.
                    if (Path.IsPathFullyQualified(caminhoPdf))
                    {
                        preferenciasPdf.Recentes.Remove(caminhoPdf);
                        preferenciasPdf.Recentes.Insert(0,caminhoPdf);
                        preferenciasPdf.Recentes=preferenciasPdf.Recentes.Take(12).ToList();
                    }
                    StatusPdf.Text="Arraste para selecionar. Ctrl adiciona outra região.";
                    AtualizarModeloPdf();SalvarPdf();break;
                case "referenceResult":
                    if(aberturaReferenciaPdf is null || m.GetProperty("request").GetString()!=aberturaReferenciaPdf)break;
                    aberturaReferenciaPdf=null;
                    if(m.TryGetProperty("error",out var falha))
                    {
                        MostrarLateralPdf();
                        StatusPdf.Text=falha.GetString() ?? "Não foi possível abrir a referência.";
                    }
                    else if(candidataPdf is { } aceita)
                    {
                        (hashReferenciaPdf,referenciaPdf)=aceita;
                        StatusPdf.Text="Selecione no PDF de referência. Use Principal para voltar.";
                    }
                    candidataPdf=null;
                    AtualizarModeloPdf();
                    break;
                case "items":
                    var anteriores=regioesPdf;
                    var tinhaSelecao=regioesPdf.Length>0;
                    regioesPdf=m.GetProperty("items").EnumerateArray().Select(i=>i.Clone()).ToArray();
                    MostrarRegioesPdf();
                    if(regioesPdf.LastOrDefault() is {ValueKind:JsonValueKind.Object} ultima &&
                        (ultima.TryGetProperty("scale",out _) || ultima.TryGetProperty("degrees",out _)))
                        MostrarLateralPdf();
                    if(tinhaSelecao!=(regioesPdf.Length>0))HabilitarFaixaPdf();
                    if(calculoAguardandoSelecaoPdf is {} calculo && consultaPdf==null && prontoPdf &&
                        moduloAtual==Modulo.Pdf && !CalculoDaSelecaoPdf.MesmasRegioes(anteriores,regioesPdf))
                    {
                        if(regioesPdf.Length>0)await CalcularNaSelecaoPdfAsync(calculo);
                        else FormularioCalculoPdf(calculo,new double?[CalculadoraPdf.Campos(calculo).Length],[],
                            "Selecione um trecho ou informe as medidas.",aguardarSelecao:true);
                    }
                    break;
                case "matches":
                case "matchesRestored":
                    if (tipo=="matches") MostrarLateralPdf();
                    resultadosBuscaPdf=m.GetProperty("items").EnumerateArray().Select(a=>a.Clone()).ToArray();
                    if (VistaPdf.SelectedIndex == 4) ExibirConversaPdf();
                    else if (tipo=="matches") VistaPdf.SelectedIndex = 4;
                    break;
                case "capture":
                    if (m.GetProperty("request").GetString()==requisicaoPdf) capturaPdf?.TrySetResult(m.Clone());
                    break;
                case "note":StatusPdf.Text=m.GetProperty("text").GetString();break;
                case "error":
                    if(m.TryGetProperty("request",out var pedido) && pedido.ValueKind==JsonValueKind.String &&
                        (pedido.GetString()!=requisicaoPdf || capturaPdf==null))break;
                    MostrarLateralPdf();
                    StatusPdf.Text=m.GetProperty("text").GetString();
                    if (m.TryGetProperty("request",out var id) && id.GetString()==requisicaoPdf) capturaPdf?.TrySetException(new InvalidOperationException(StatusPdf.Text));
                    if(!prontoPdf){webPdf!.Visibility=Visibility.Collapsed;VazioPdf.Visibility=Visibility.Visible;}
                    break;
                case "calibrate":
                    var chave=chavePdf;
                    var valor=await ValoresPdfAsync("Calibrar escala","Comprimento conhecido (m)");
                    if(valor is not null && chave==chavePdf)
                        PostPdf(new { type="calibrated",key=chavePdf,scale=new { page=m.GetProperty("page"),area=m.GetProperty("area"),k=valor[0]/m.GetProperty("length").GetDouble() } });
                    break;
            }
        }
        catch(Exception erro){StatusPdf.Text=erro.Message;}
    }
}
