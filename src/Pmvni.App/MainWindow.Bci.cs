using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Pmvni.Imoveis;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Boletim de Cadastro Imobiliário (BCI) oficial do GPI, gerado direto em PDF (2026-11-17, pedido do usuário: "sem abrir site nem nada").
/// O GPI roda num navegador invisível, com o mesmo perfil e sessão do módulo GPI, sempre "visível" para o WebView2 (opacidade 0, atrás das
/// páginas, sem receber cliques) para a página ter layout real. Fluxo conferido no GPI real em 17/11/2026: busca de funcionalidades →
/// Contribuintes Manutenção → Inscrição Municipal + Igual → única linha exata → Consultar → ficha em Consulta conferida → Boletim Cadastral, cujo
/// envio (POST para .../acessoclientbase/report) é refeito pelo script para receber o PDF em vez de abrir uma aba.
/// Resistência a atualizações do GPI: o app usa só o que aparece na tela (rótulos e botões), nunca as chamadas internas do site (GWT-RPC, que
/// mudam a cada versão); cada falha diz o passo em que parou (aviso e log), oferece "Abrir no GPI" para terminar por lá, e Ajustes ›
/// Fontes de dados tem "Testar o boletim" para conferir o fluxo inteiro antes de precisar.</summary>
public sealed partial class MainWindow
{
    WebView2? gpiOculto;
    Task<CoreWebView2>? criandoGpiOculto;
    DispatcherTimer? ociosoGpi;

    // Os navegadores auxiliares do GPI e do GED não guardam formulários do usuário.
    // Reutilize-os nas consultas seguidas e libere-os um minuto depois do último uso.
    static readonly TimeSpan TempoOciosoConsulta = TimeSpan.FromMinutes(1);

    void LiberarFilaGpi()
    {
        filaFicha.Release();
        if (fechada || gpiOculto is null) return;
        if (ociosoGpi is null)
        {
            ociosoGpi = new DispatcherTimer { Interval = TempoOciosoConsulta };
            ociosoGpi.Tick += (_, _) => EncerrarGpiOcioso();
        }
        ociosoGpi.Stop();
        ociosoGpi.Start();
    }

    void EncerrarGpiOcioso()
    {
        if (filaFicha.CurrentCount == 0 || preparandoGpi is { IsCompleted: false }) return;
        FecharGpiOculto();
    }

    void LimparConsultaGpi()
    {
        cancelarBci?.Cancel();
        cancelaPreparo?.Cancel();
        CancelarConsultaFichaVisor();
        if (consultaRelatorioImoveis is { IsCancellationRequested: false } relatorio &&
            (fechada || !relatorioSemBci && registroAberto is not null))
        {
            relatorio.Cancel();
            if (!fechada && relatorioAberto is not null)
                FalhaDoRelatorioImoveis(new BciIncompletoException("A sessão do GPI mudou. Tente novamente para atualizar a ficha."), false);
        }
        FecharGpiOculto();
    }

    void FecharGpiOculto()
    {
        ociosoGpi?.Stop();
        var web = gpiOculto;
        gpiOculto = null;
        criandoGpiOculto = null;
        adaptadorBci = null;
        coordenadorBci = null;
        if (web is null) return;
        (web.Parent as Panel)?.Children.Remove(web);
        try { web.Close(); } catch (Exception) { }
    }

    Task<CoreWebView2> GpiOcultoAsync()
    {
        if (fechada) throw new OperationCanceledException();
        if (criandoGpiOculto is { IsFaulted: false, IsCanceled: false } t) return t;
        return criandoGpiOculto = CriarGpiOcultoAsync();
    }

    async Task<CoreWebView2> CriarGpiOcultoAsync()
    {
        if (gpiOculto is { } velho) { (velho.Parent as Panel)?.Children.Remove(velho); try { velho.Close(); } catch (Exception) { } }
        var web = new WebView2
        {
            Width = 1400, Height = 900, Opacity = 0, IsHitTestVisible = false, IsTabStop = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(web, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        gpiOculto = web;
        var pai = (Panel)PaginaDeImoveis.Parent;
        pai.Children.Insert(0, web);
        try
        {
            var ambiente = await PaginaSites.Ambiente();
            ConferirWeb();
            await web.EnsureCoreWebView2Async(ambiente);
            ConferirWeb();
            var core = web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = ConfigSites.PreenchimentoDoNavegador;
            core.Settings.IsGeneralAutofillEnabled = ConfigSites.PreenchimentoDoNavegador;
            core.IsMuted = true;
            core.NewWindowRequested += (_, e) => e.Handled = true;   // nada abre janela a partir do GPI invisível
            core.DownloadStarting += (_, e) => e.Cancel = true;
            // 2026-11-28: o processo do WebView2 caiu: o GPI invisível é refeito no próximo boletim (o adaptador pede o core de novo).
            core.ProcessFailed += (_, e) =>
            {
                if (e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited
                    or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)) return;
                RegistroErros.Gravar("sites.bci.processo", new InvalidOperationException("Processo do WebView2 falhou: " + e.ProcessFailedKind + "."));
                if (ReferenceEquals(gpiOculto, web)) criandoGpiOculto = null;
            };
            await PaginaDeSites.PrepararPerfilAsync(core);
            ConferirWeb();
            if (!Autoteste.Ativo) await NavegarAsync(core, Modulos.Endereco(Modulo.Gpi));
            ConferirWeb();
            return core;
        }
        catch
        {
            pai.Children.Remove(web);
            try { web.Close(); } catch (Exception) { }
            if (ReferenceEquals(gpiOculto, web)) gpiOculto = null;
            throw;
        }

        void ConferirWeb()
        {
            if (fechada || !ReferenceEquals(gpiOculto, web)) throw new OperationCanceledException();
        }
    }

    /// <summary>Navega e espera o fim DESTA navegação (2026-11-28: pelo NavigationId da primeira partida depois do pedido; um
    /// NavigationCompleted de uma navegação anterior não conta), no máximo 60 s; os manipuladores saem também no tempo-limite.</summary>
    static async Task NavegarAsync(CoreWebView2 core, string url, CancellationToken ct = default)
    {
        var fim = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ulong? id = null;
        void Partiu(CoreWebView2 s, CoreWebView2NavigationStartingEventArgs e) { if (id is null && !e.IsRedirected) id = e.NavigationId; }
        void Pronto(CoreWebView2 s, CoreWebView2NavigationCompletedEventArgs e) { if (id is { } n && e.NavigationId == n) fim.TrySetResult(); }
        core.NavigationStarting += Partiu;
        core.NavigationCompleted += Pronto;
        try
        {
            core.Navigate(url);
            await fim.Task.WaitAsync(TimeSpan.FromSeconds(60), ct);
        }
        finally
        {
            core.NavigationStarting -= Partiu;
            core.NavigationCompleted -= Pronto;
        }
    }

    /// <summary>"Gerar boletim cadastral" de uma linha de Imóveis: tudo no GPI invisível; no fim, o PDF oficial é gravado e aberto.</summary>
    async Task GerarBciDoImovelAsync(RegistroCadastro reg)
    {
        if (ChaveBci.Estrita(reg.InscricaoMunicipal) is null)
        {
            MostrarAvisoBci(InfoBarSeverity.Warning, ChaveBci.Texto(new ResultadoBci(EstadoBci.InscricaoInvalida)), emCurso: false);
            return;
        }
        // O botão Cancelar vale desde a procura da pasta. Um novo pedido substitui o anterior
        // sem deixar que o retorno dele retire o botão ou mostre outro diálogo.
        using var pedido = new CancellationTokenSource();
        var anterior = cancelarBci;
        cancelarBci = pedido;
        anterior?.Cancel();
        try { await GerarBoletimAsync(reg, pedido.Token); }
        catch (OperationCanceledException) when (pedido.IsCancellationRequested)
        {
            if (!fechada && cancelarBci == pedido)
                MostrarAvisoBci(InfoBarSeverity.Informational, ChaveBci.Texto(new(EstadoBci.Cancelado)), emCurso: false);
        }
        finally { if (cancelarBci == pedido) cancelarBci = null; }
    }

    async Task GerarBoletimAsync(RegistroCadastro reg, CancellationToken ct)
    {
        MostrarAvisoBci(InfoBarSeverity.Informational, "Procurando o processo deste imóvel…", emCurso: true);
        var (seguir, documentos) = await PastaDoProcessoDoImovelAsync(reg, ct);
        ct.ThrowIfCancellationRequested();
        if (!seguir || fechada) return;
        var r = await ExecutarBciNaFilaAsync(reg.InscricaoMunicipal, m => MostrarAvisoBci(InfoBarSeverity.Informational, m, emCurso: true), ct);
        ct.ThrowIfCancellationRequested();
        if (fechada) return;
        if (r.Estado == EstadoBci.Aberto && r.Pdf is { } pdf)
        {
            // Sem processo ("Só abrir, sem salvar"): o PDF vai para uma pasta temporária do app e só é aberto.
            var semVinculo = documentos is null;
            var pasta = documentos ?? PastaTemporariaDeBoletins();
            var arquivo = GravarBoletim(pasta, reg.InscricaoMunicipal, reg.Contribuinte, pdf);
            MostrarAvisoBci(InfoBarSeverity.Success, ChaveBci.Texto(r) + (semVinculo ? " Aberto sem salvar em processo (cópia temporária)." : " Gravado em " + arquivo), emCurso: false, arquivo: arquivo);
            AbrirBoletim(arquivo, reg.InscricaoMunicipal);
            return;
        }
        var grave = r.Estado is EstadoBci.Cancelado or EstadoBci.LoginNecessario ? InfoBarSeverity.Informational : InfoBarSeverity.Warning;
        MostrarAvisoBci(grave, ChaveBci.Texto(r), emCurso: false, planoB: r.Estado is not (EstadoBci.Cancelado or EstadoBci.Ocupado or EstadoBci.InscricaoInvalida));
    }

    async Task<ResultadoBci> ExecutarBciAsync(string inscricao, Action<string> andamento)
    {
        // Testar o GPI pelos Ajustes não deve interromper um boletim em curso no módulo Imóveis.
        if (cancelarBci is not null) return new(EstadoBci.Ocupado);
        using var cts = new CancellationTokenSource();
        cancelarBci = cts;
        try { return await ExecutarBciNaFilaAsync(inscricao, andamento, cts.Token); }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { return new(EstadoBci.Cancelado); }
        finally { if (cancelarBci == cts) cancelarBci = null; }
    }

    async Task<ResultadoBci> ExecutarBciNaFilaAsync(string inscricao, Action<string> andamento, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        andamento("Gerando o boletim cadastral de " + inscricao + " no GPI…");
        // O preparo usa o mesmo navegador do boletim. Ele cede a vez antes da emissão.
        cancelaPreparo?.Cancel();
        await filaFicha.WaitAsync(ct);
        ResultadoBci r;
        try
        {
            ct.ThrowIfCancellationRequested();
            coordenadorBci ??= new CoordenadorBci(AdaptadorBci, e => RegistroErros.Gravar("sites.bci", e));
            r = await EmitirBoletimConferidoAsync(inscricao, ct);
        }
        finally { LiberarFilaGpi(); }
        if (r.Estado != EstadoBci.Aberto)
            RegistroErros.Gravar("sites.bci.passo", new InvalidOperationException("BCI " + r.Estado + " no passo " + (r.Passo ?? "?") + ": " + (r.Detalhe ?? "")));
        return r;
    }

    async Task<ResultadoBci> EmitirBoletimConferidoAsync(string inscricao, CancellationToken ct, bool conferirNoRelatorio = false)
    {
        var tempo = System.Diagnostics.Stopwatch.StartNew();
        var resultado = await coordenadorBci!.GerarAsync(inscricao, ct);
        if (!conferirNoRelatorio && resultado.Pdf is { } pdf && !await Task.Run(() => LeitorBoletimBci.ConferirInscricao(pdf, inscricao), ct))
            resultado = new(EstadoBci.Falha, Detalhe: "O PDF recebido não confirmou a inscrição solicitada. Nenhum arquivo foi gravado.", Passo: "conferência do PDF");
        ct.ThrowIfCancellationRequested();
        var (total, passos) = (tempo.ElapsedMilliseconds, AdaptadorBci.Tempos.ToList());
        var diagnostico = resultado with { Pdf = null, Detalhe = null };
        _ = Task.Run(() => DiarioTemposGpi(diagnostico, total, passos));
        return resultado;
    }

    void MostrarAvisoBci(InfoBarSeverity s, string mensagem, bool emCurso, bool planoB = false, string? arquivo = null, bool irParaProcessos = false)
    {
        MostrarAvisoImoveis(s, "Boletim cadastral", mensagem);
        if (arquivo is not null)
        {
            // Sucesso: "Abrir PDF" e "Abrir pasta" (pedido do usuário), mesmo com o PDF já aberto.
            var abrirPdf = new Button { Content = Rotulo(Glifos.Abrir, "Abrir PDF") };
            Brilho.SetAtivo(abrirPdf, false);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(abrirPdf, "Abrir PDF do boletim cadastral");
            Dicas.Aplicar(abrirPdf, "Abrir PDF", "Mostra o boletim cadastral no visualizador.");
            abrirPdf.Click += (_, _) => AbrirBoletim(arquivo, Path.GetFileNameWithoutExtension(arquivo));
            var abrirPasta = new Button { Content = Rotulo(Glifos.AbrirPasta, "Abrir pasta") };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(abrirPasta, "Abrir pasta do boletim cadastral");
            Dicas.Aplicar(abrirPasta, "Abrir pasta", "Abre o Explorador com o boletim selecionado.");
            abrirPasta.Click += (_, _) =>
            {
                try { TravaDeProgramas.Iniciar(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + arquivo + "\""))?.Dispose(); }
                catch (Exception e) { RegistroErros.Gravar("sites.bci.pasta", e); }
            };
            I.Aviso.ActionButton = null;
            I.Aviso.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 8), Children = { abrirPdf, abrirPasta } };
            return;
        }
        Button? botao = null;
        if (irParaProcessos)
        {
            botao = new Button { Content = "Abrir Processos" };
            IconeDeAcao.SetGlifo(botao, Glifos.Pasta);
            Dicas.Aplicar(botao, "Abrir Processos", "Abre o módulo Processos para localizar ou criar a pasta do processo.");
            botao.Click += async (_, _) => await MudarModuloAsync(Modulo.Processos);
        }
        else if (emCurso)
        {
            botao = new Button { Content = "Cancelar" };
            IconeDeAcao.SetGlifo(botao, Glifos.NaoConfigurado);
            Dicas.Aplicar(botao, "Cancelar", "Interrompe a geração do boletim.");
            var pedido = cancelarBci;
            botao.Click += (_, _) => { if (pedido == cancelarBci) pedido?.Cancel(); };
        }
        else if (planoB)
        {
            botao = new Button { Content = "Abrir no GPI" };
            IconeDeAcao.SetGlifo(botao, Glifos.Abrir);
            Dicas.Aplicar(botao, "Abrir no GPI", "Abre o GPI para terminar por lá (Tributário › Cadastro de Contribuintes › Contribuintes Manutenção).");
            botao.Click += async (_, _) => await MudarModuloAsync(Modulo.Gpi);
        }
        I.Aviso.ActionButton = botao;
    }

    /// <summary>A pasta DOCUMENTOS do processo do imóvel (<see cref="VinculoBci"/>): pistas rápidas primeiro (inscrição da consulta QGIS da
    /// análise, requerente da pasta). Sem inscrição exata, lê também os PDFs de DOCUMENTOS e PROJETO.
    /// Confirma o destino antes de emitir. "Só abrir, sem salvar em processo" devolve (true, null).</summary>
    async Task<(bool Seguir, string? Documentos)> PastaDoProcessoDoImovelAsync(RegistroCadastro reg, CancellationToken ct)
    {
        void Aviso(string m) => MostrarAvisoBci(InfoBarSeverity.Warning, m, emCurso: false, irParaProcessos: true);
        var raiz = ajustes.PastaProcessosEfetiva;
        bool Interromper()
        {
            ct.ThrowIfCancellationRequested();
            if (fechada) return true;
            if (raiz == ajustes.PastaProcessosEfetiva) return false;
            Aviso("A pasta de processos mudou durante a busca. Gere o boletim novamente.");
            return true;
        }

        var existe = await Task.Run(() => Directory.Exists(raiz), ct).WaitAsync(ct);
        if (Interromper()) return (false, null);
        if (!existe)
        {
            Aviso($"Confira o acesso à pasta de processos {raiz} em Ajustes antes de gerar o boletim.");
            return (false, null);
        }
        IReadOnlyList<Processo> processos;
        try { processos = await Task.Run(() => Processos.Listar(raiz, ct).Itens, ct).WaitAsync(ct); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { processos = []; }
        if (Interromper()) return (false, null);
        var insc = reg.InscricaoMunicipal;
        var socios = VinculoBci.Socios(reg.Campos, reg.Contribuinte);
        var pistas = await Task.Run(() => processos.Select(p =>
        {
            ct.ThrowIfCancellationRequested();
            return new PistasProcesso(p, DetectorProcesso.Inscricao(p.Pasta), null);
        }).ToList(), ct).WaitAsync(ct);
        if (Interromper()) return (false, null);
        // Pontuar também percorre o texto dos PDFs. Faça isso fora da UI, um processo por
        // vez, sem reter uma segunda cópia de todos os documentos até o fim da busca.
        Task<List<NotaProcesso>> PontuarAsync(bool lerPdfs) => Task.Run(() => pistas.Select(p =>
        {
            ct.ThrowIfCancellationRequested();
            if (lerPdfs) p = p with { TextoPdfs = TextoDosPdfs(p.Processo.Pasta, ct) };
            ct.ThrowIfCancellationRequested();
            return VinculoBci.Pontuar(insc, reg.Contribuinte, socios, p);
        }).ToList(), ct).WaitAsync(ct);
        var notas = await PontuarAsync(false);
        if (Interromper()) return (false, null);
        var (escolhido, _) = VinculoBci.Escolher(notas);
        // Mesmo lote (60) e mesmo requerente (50) somam mais que a inscrição exata (100).
        // Só dispense a leitura dos documentos quando a unidade do vencedor for a solicitada.
        var chave = ChaveBci.Estrita(insc);
        if (escolhido is null || chave is null ||
            !pistas.Any(p => p.Processo == escolhido.Processo && Inscricoes.Normalizar(p.InscricaoAnalise) == chave))
        {
            MostrarAvisoBci(InfoBarSeverity.Informational, "Procurando o processo deste imóvel nos documentos (escritura, matrícula, projeto)…", emCurso: true);
            notas = await PontuarAsync(true);
            if (Interromper()) return (false, null);
        }

        // Sempre confirma onde salvar (2026-11-17, pedido do usuário): o processo achado (marcado), os outros prováveis, outra pasta ou um processo novo.
        var candidatos = notas.Where(n => n.Nota > 0).OrderByDescending(n => n.Nota).ThenBy(n => n.Processo.NomePasta, StringComparer.CurrentCultureIgnoreCase).Take(6).ToList();
        var itens = candidatos.Select(n => n.Processo.NomePasta + "  (" + n.Motivo + ")").ToList();
        var iOutro = itens.Count; itens.Add("Outro processo… (escolher a pasta)");
        var iNovo = itens.Count; itens.Add("Criar novo processo…");
        var iSoAbrir = itens.Count; itens.Add("Só abrir o boletim, sem salvar em processo");
        var quem = reg.Contribuinte + (socios.Count > 0 ? " · sócios: " + string.Join(", ", socios) : "");
        var texto = candidatos.Count > 0
            ? "Processo achado para " + ChaveBci.Estrita(insc) + " (" + quem + "). Confirme onde salvar o boletim, na pasta DOCUMENTOS."
            : "Nenhum processo achado para " + ChaveBci.Estrita(insc) + " (" + quem + "). Escolha uma pasta de processo ou crie um processo novo.";
        var escolha = await Perguntas.Atual.EscolherNaListaAsync("Onde salvar o boletim?", texto, itens, -1, "");
        if (Interromper()) return (false, null);
        string? pasta = null;
        if (escolha is { } k && k < candidatos.Count) pasta = candidatos[k].Processo.Pasta;
        else if (escolha == iOutro) pasta = await Perguntas.Atual.EscolherPastaAsync();
        else if (escolha == iNovo) pasta = (await CriarPastaProcessoAsync(reg.Contribuinte))?.Pasta;
        else if (escolha == iSoAbrir) return (true, null);
        if (Interromper()) return (false, null);
        if (pasta is null)
        {
            MostrarAvisoBci(InfoBarSeverity.Informational, "Boletim não gerado: nenhuma pasta escolhida.", emCurso: false);
            return (false, null);
        }
        var documentos = Path.Combine(pasta, "DOCUMENTOS");
        Directory.CreateDirectory(documentos);
        return (true, documentos);
    }

    static readonly Dictionary<(string, DateTime), string> textosLidos = new();

    /// <summary>O texto das 3 primeiras páginas dos PDFs de DOCUMENTOS e PROJETO (até 2 níveis, 40 arquivos, 60 MB cada), guardado por arquivo.</summary>
    static string TextoDosPdfs(string pasta, CancellationToken ct)
    {
        var sb = new System.Text.StringBuilder();
        var arquivos = new List<FileInfo>();
        foreach (var sub in new[] { "DOCUMENTOS", "PROJETO" })
        {
            ct.ThrowIfCancellationRequested();
            var d = new DirectoryInfo(Path.Combine(pasta, sub));
            if (!d.Exists) continue;
            try
            {
                foreach (var f in d.EnumerateFiles("*.pdf", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true }))
                {
                    ct.ThrowIfCancellationRequested();
                    if (f.Length <= 60L * 1024 * 1024 && !f.Name.StartsWith("BCI - ", StringComparison.OrdinalIgnoreCase)) arquivos.Add(f);
                    if (arquivos.Count == 40) break;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (arquivos.Count == 40) break;
        }
        foreach (var f in arquivos)
        {
            ct.ThrowIfCancellationRequested();
            var chave = (f.FullName, f.LastWriteTimeUtc);
            string? texto;
            lock (textosLidos) textosLidos.TryGetValue(chave, out texto);
            if (texto is null)
            {
                try
                {
                    using var doc = UglyToad.PdfPig.PdfDocument.Open(f.FullName);
                    var partes = new List<string>();
                    for (var n = 1; n <= Math.Min(3, doc.NumberOfPages); n++)
                    {
                        ct.ThrowIfCancellationRequested();
                        partes.Add(UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor.ContentOrderTextExtractor.GetText(doc.GetPage(n)));
                    }
                    texto = string.Join("\f", partes);
                }
                // Um PDF temporariamente indisponível volta a ser lido no próximo pedido.
                catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException)) { continue; }
                // Teto do guardado (o texto de 3 páginas por PDF, a sessão inteira): passou disso, recomeça do zero.
                lock (textosLidos) { if (textosLidos.Count >= 2000) textosLidos.Clear(); textosLidos[chave] = texto; }
            }
            sb.Append(texto).Append('\f');
        }
        return sb.ToString();
    }

    static StackPanel Rotulo(string glifo, string texto) => new()
    {
        Orientation = Orientation.Horizontal, Spacing = 8,
        Children = { new FontIcon { Glyph = glifo, FontSize = Tipografia.Glifo16 }, new TextBlock { Text = texto } },
    };

    /// <summary>Grava o PDF na pasta DOCUMENTOS do processo como "BCI - CONTRIBUINTE - 01011180077002.pdf" (pedido do usuário, 2026-11-17); o mesmo
    /// nome é trocado pela versão nova. Caracteres que o Windows não aceita em nome de arquivo saem.</summary>
    static string GravarBoletim(string pasta, string inscricao, string? contribuinte, byte[] pdf)
    {
        var invalidos = Path.GetInvalidFileNameChars();
        var nome = new string((contribuinte ?? "").Where(c => !invalidos.Contains(c)).ToArray()).Trim().TrimEnd('.');
        nome = System.Text.RegularExpressions.Regex.Replace(nome, @"\s+", " ");
        if (nome.Length > 120) nome = nome[..120].Trim();
        var arquivo = Path.Combine(pasta, "BCI - " + (nome.Length > 0 ? nome.ToUpperInvariant() + " - " : "") + ChaveBci.Estrita(inscricao) + ".PDF");
        File.WriteAllBytes(ArquivoGerado.Caminho(arquivo), pdf);
        return arquivo;
    }

    /// <summary>%TEMP%\PMVNI-Boletins (boletins abertos "sem salvar em processo"); os arquivos com mais de um dia saem antes (2026-11-28).</summary>
    static string PastaTemporariaDeBoletins()
    {
        var pasta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "PMVNI-Boletins")).FullName;
        try
        {
            foreach (var f in Directory.EnumerateFiles(pasta))
                try { if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-1)) File.Delete(f); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* aberto: sai na próxima */ }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* limpeza é só conveniência */ }
        return pasta;
    }

    /// <summary>Janelas abertas a partir da principal (PDF do boletim, evidência da análise): fecham junto com ela (2026-11-28).</summary>
    readonly List<Window> janelasSoltas = [];

    void GuardarJanelaSolta(Window janela)
    {
        janelasSoltas.Add(janela);
        janela.Closed += (_, _) => janelasSoltas.Remove(janela);
    }

    void FecharJanelasSoltas()
    {
        foreach (var j in janelasSoltas.ToList()) try { j.Close(); } catch (Exception) { /* já fechada */ }
        janelasSoltas.Clear();
    }

    /// <summary>Abre o PDF numa janela do app (o visualizador do WebView2 tem salvar e imprimir); se falhar, no programa padrão de PDF.</summary>
    async void AbrirBoletim(string arquivo, string inscricao)
    {
        var janelaFechada = false;
        try
        {
            var janela = new Window { Title = "Boletim cadastral " + inscricao };
            var web = new WebView2();
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(web, "PDF do boletim cadastral");
            var raizBoletim = new Grid { Children = { web } };
            JanelaDoMotor.Configurar(janela, raizBoletim, Raiz.ActualTheme, mica: false, fundoPadrao: false, acompanharTemaDe: Raiz);
            janela.Closed += (_, _) => { janelaFechada = true; web.Close(); };
            GuardarJanelaSolta(janela);
            janela.AppWindow.Resize(new Windows.Graphics.SizeInt32(1000, 1100));
            janela.Activate();
            await web.EnsureCoreWebView2Async(await PaginaSites.Ambiente());
            if (janelaFechada || fechada) return;
            web.CoreWebView2.Navigate(new Uri(arquivo).AbsoluteUri);
        }
        catch (Exception e)
        {
            if (janelaFechada || fechada) return;
            RegistroErros.Gravar("sites.bci.abrir", e);
            try { TravaDeProgramas.Iniciar(new System.Diagnostics.ProcessStartInfo(arquivo) { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) { RegistroErros.Gravar("sites.bci.abrir2", ex); }
        }
    }

    /// <summary>Ajustes › Pastas e fontes de dados › "Testar o boletim": roda o fluxo inteiro com uma inscrição e diz em que passo parou. Nada é gravado.</summary>
    internal async Task TestarBoletimAsync(string inscricao, TextBlock saida)
    {
        if (ChaveBci.Estrita(inscricao) is null) { saida.Text = "Digite uma inscrição municipal com 14 algarismos."; return; }
        var r = await ExecutarBciAsync(inscricao, m => saida.Text = m);
        saida.Text = r.Estado == EstadoBci.Aberto
            ? "Tudo certo: o GPI devolveu o boletim (" + (r.Pdf?.Length / 1024 ?? 0) + " KB" + (r.Ano is { Length: > 0 } a ? ", ano " + a : "") + "). Nada foi gravado."
            : "Parou em: " + (r.Passo ?? "?") + ". " + ChaveBci.Texto(r);
    }

    // A sessão, a pesquisa e a leitura das abas de cada consulta usam o mesmo relógio.
    AdaptadorGpi? adaptadorBci;
    AdaptadorGpi AdaptadorBci => adaptadorBci ??= new AdaptadorGpi(this);

    /// <summary>O adaptador do GPI: scripts curtos (<see cref="ScriptsSites.Gpi"/>) e esperas com tempo-limite, sempre na thread da janela.</summary>
    sealed class AdaptadorGpi(MainWindow j) : IAdaptadorGpi
    {
        CoreWebView2? core;

        async Task<JsonElement> Op(object arg, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            core = await j.GpiOcultoAsync().WaitAsync(ct);   // o GPI invisível é refeito se o processo cair
            ct.ThrowIfCancellationRequested();
            var r = await core.ExecuteScriptAsync(ScriptsSites.Chamar(ScriptsSites.Gpi, arg)).AsTask().WaitAsync(ct);
            ct.ThrowIfCancellationRequested();
            using var d = JsonDocument.Parse(r);
            return d.RootElement.Clone();
        }

        static bool B(JsonElement e, string p) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.True;
        static string S(JsonElement e, string p) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

        static async Task<JsonElement?> EsperarAsync(Func<CancellationToken, Task<JsonElement?>> cond, TimeSpan limite, CancellationToken ct)
        {
            using var prazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
            prazo.CancelAfter(limite);
            try
            {
                while (true)
                {
                    prazo.Token.ThrowIfCancellationRequested();
                    if (await cond(prazo.Token) is { } ok) return ok;
                    await Task.Delay(150, prazo.Token);
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && prazo.IsCancellationRequested) { return null; }
        }

        /// <summary>Espera o GPI assentar: logado (a busca de funcionalidades existe) ou pedindo senha; null se nenhum dos dois em 40 s
        /// (sem sessão, o GPI chega a mandar para outro endereço).</summary>
        async Task<bool?> Logado(CancellationToken ct)
        {
            bool? r = null;
            await EsperarAsync(async t =>
            {
                var x = await Op(new { op = "estado" }, t);
                if (B(x, "ok") && B(x, "logado")) { r = true; return x; }
                if (B(x, "ok") && B(x, "senha")) { r = false; return x; }
                return null;
            }, TimeSpan.FromSeconds(40), ct);
            return r;
        }

        public async Task<bool> GarantirSessaoAsync(CancellationToken ct)
        {
            Tempos.Clear();
            relogio.Restart();
            ct.ThrowIfCancellationRequested();
            core = await j.GpiOcultoAsync().WaitAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (!(core.Source ?? "").StartsWith("https://gpi12.cloud.el.com.br/", StringComparison.Ordinal))
                await NavegarAsync(core, Modulos.Endereco(Modulo.Gpi), ct);   // ficou fora do GPI (sessão caiu): volta ao início
            var r = await Logado(ct);
            if (r == true) { Marcar("sessao"); return true; }
            if (r == false && await j.PaginaDeSites.EntrarSozinhoAsync(Modulo.Gpi, core, ct) && await Logado(ct) == true) return true;
            // Pode ser que o usuário tenha entrado agora pelo módulo GPI: recarrega uma vez com os cookies novos.
            await NavegarAsync(core, Modulos.Endereco(Modulo.Gpi), ct);
            return await Logado(ct) == true;
        }

        public async Task<FichaGpi?> ConferirAbertaAsync(string inscricao, CancellationToken ct)
        {
            var x = await Op(new { op = "fichaAberta", insc = inscricao }, ct);
            Marcar("conferir ficha");
            return B(x, "ok") ? new(S(x, "inscricao"), S(x, "ano"), B(x, "consulta")) : null;
        }

        public async Task<bool> AbrirManutencaoAsync(CancellationToken ct)
        {
            var mexeu = false;
            var viu = false;
            var recuperou = false;
            long proximoClique = 0, prazoFechar = 0;
            var tela = await EsperarAsync(async t =>
            {
                var x = await Op(new { op = "estado" }, t);
                if (B(x, "carregando")) { viu = true; return null; }
                // A ficha anterior pode terminar de abrir depois de o usuário trocar de lote.
                // Não insista na manutenção por trás dela. Clique uma vez e confira a saída.
                if (B(x, "ficha"))
                {
                    if (recuperou) return x;
                    mexeu = true;
                    if (prazoFechar == 0)
                    {
                        viu = false;
                        if (B(await Op(new { op = "fecharFicha" }, t), "ok"))
                            prazoFechar = Environment.TickCount64 + 3000;
                    }
                    if (Environment.TickCount64 < prazoFechar) return null;
                    // Fechar ausente, ambíguo ou ignorado. Recupere só o navegador oculto,
                    // uma única vez, sem selecionar qualquer outro botão da página.
                    recuperou = true;
                    Marcar("fechamento");
                    t.ThrowIfCancellationRequested();
                    await NavegarAsync(core!, Modulos.Endereco(Modulo.Gpi), t);
                    if (await Logado(t) != true) return x;
                    Marcar("recuperacao");
                    return null;
                }
                if (B(x, "manutencao")) return x;
                if (Environment.TickCount64 < proximoClique) return null;
                await Op(new { op = "abrirTela" }, t);
                mexeu = true;
                proximoClique = Environment.TickCount64 + 900;
                return null;
            }, TimeSpan.FromSeconds(30), ct);
            var ok = tela is { } pronta && B(pronta, "manutencao") && !B(pronta, "ficha");
            if (ok && mexeu)
            {
                // Fechar a ficha ou abrir a tela faz o GPI recarregar a lista ~1,8 s depois: espera essa recarga passar antes de pesquisar.
                await EsperarAsync(async t => { var x = await Op(new { op = "estado" }, t); if (B(x, "carregando")) viu = true; return viu && !B(x, "carregando") ? x : null; },
                    TimeSpan.FromSeconds(4), ct);
                await Task.Delay(250, ct);
            }
            Marcar("manutencao");
            return ok;
        }

        /// <summary>"Igual" primeiro (a inscrição tem 14 algarismos fixos: o GPI devolve só aquele cadastro). Sem nenhuma linha, tenta "Contém",
        /// caso o GPI guarde a inscrição com outra formatação; a conferência exata é sempre feita aqui (só a inscrição pedida vale).</summary>
        public async Task<IReadOnlyList<CandidatoGpi>> PesquisarExatoAsync(string inscricao, CancellationToken ct)
        {
            var igual = await PesquisarAsync(inscricao, "Igual", ct);
            var r = igual.Count > 0 ? igual : await PesquisarAsync(inscricao, "Contém", ct);
            Marcar("pesquisa");
            return r;
        }

        async Task<IReadOnlyList<CandidatoGpi>> PesquisarAsync(string inscricao, string cond, CancellationToken ct)
        {
            var p = await Op(new { op = "pesquisar", insc = inscricao, cond }, ct);
            for (var i = 0; i < 3 && B(p, "mudou"); i++)
            {
                await Task.Delay(1200, ct);   // o GPI redesenha a barra de pesquisa depois de trocar o filtro
                p = await Op(new { op = "pesquisar", insc = inscricao, cond }, ct);
            }
            if (!B(p, "ok") || B(p, "mudou")) throw new InvalidOperationException("a pesquisa do GPI não aceitou o filtro (" + S(p, "erro") + ")");
            async Task<JsonElement?> Lista(TimeSpan limite) =>
                await EsperarAsync(async t => { var x = await Op(new { op = "linhas", insc = inscricao, cond }, t); return B(x, "pronto") ? x : null; }, limite, ct);
            // 2026-12-02: às vezes o GPI ignora o clique na lupa (a lista não carrega nem esvazia) e a espera ia até 40 s para falhar.
            // Sem resposta em 8 s, a pesquisa é refeita uma vez (a tela da manutenção reaberta, se o GPI a fechou) antes de desistir.
            var r = await Lista(TimeSpan.FromSeconds(8));
            if (r is null)
            {
                await AbrirManutencaoAsync(ct);
                p = await Op(new { op = "pesquisar", insc = inscricao, cond }, ct);
                if (B(p, "mudou")) { await Task.Delay(1200, ct); p = await Op(new { op = "pesquisar", insc = inscricao, cond }, ct); }
                r = B(p, "ok") ? await Lista(TimeSpan.FromSeconds(25)) : null;
            }
            if (r is null) throw new TimeoutException("a lista do GPI não respondeu");
            return r.Value.GetProperty("linhas").EnumerateArray().Select(l => new CandidatoGpi(S(l, "inscricao"), S(l, "tipo"))).ToList();
        }

        public async Task<FichaGpi?> AbrirConsultaAsync(string inscricao, CancellationToken ct)
        {
            var c = await Op(new { op = "consultar", insc = inscricao }, ct);
            if (!B(c, "ok")) return null;
            var f = await EsperarAsync(async t => { var x = await Op(new { op = "ficha", insc = inscricao }, t); return B(x, "pronto") ? x : null; }, TimeSpan.FromSeconds(30), ct);
            return f is { } v ? new FichaGpi(S(v, "inscricao"), S(v, "ano"), B(v, "consulta")) : null;
        }

        /// <summary>Os tempos de cada passo da última consulta (2026-12-02), para o diário <c>logs\gpi-tempos.log</c>.</summary>
        internal readonly List<(string Passo, long Ms)> Tempos = [];
        readonly System.Diagnostics.Stopwatch relogio = System.Diagnostics.Stopwatch.StartNew();
        internal void Marcar(string passo) { Tempos.Add((passo, relogio.ElapsedMilliseconds)); relogio.Restart(); }

        /// <param name="parcial">2026-12-02: chamado depois do cabeçalho e de cada aba, com o que já foi lido (a ficha aparece aos poucos).</param>
        public async Task LerAbasAsync(string inscricao, Dictionary<string, Dictionary<string, string>> dados, CancellationToken ct,
            Action<Dictionary<string, Dictionary<string, string>>>? parcial = null)
        {
            Marcar("abrir a ficha");
            var cadastro = new Dictionary<string, string>();
            var lista = await EsperarAsync(async t => {
                var x = await Op(new { op = "dadosFicha", insc = inscricao }, t);
                // O primeiro retorno traz o cabeçalho antes de o GPI ocultar a aba de cadastro.
                // Aceite os dois retornos somente para a inscrição conferida nesta consulta.
                if (x.TryGetProperty("cabecalho", out var cab) && cab.ValueKind == JsonValueKind.Object &&
                    ChaveBci.Estrita(S(cab, "TrbContribuinteCadastro.inscricaoMunicipal")) == inscricao)
                    foreach (var p in cab.EnumerateObject())
                        if (p.Value.ValueKind == JsonValueKind.String && DadosBci.CampoDoCadastro(p.Name))
                            cadastro.TryAdd("GPI - " + p.Name, p.Value.GetString()!);
                return x.TryGetProperty("abas", out _) ? x : null;
            }, TimeSpan.FromSeconds(10), ct) ?? throw new TimeoutException("Ficha do Contribuinte indisponível");
            if (cadastro.Count == 0) throw new InvalidDataException("A inscrição não foi confirmada no cabeçalho do GPI.");
            dados[DadosBci.AbaCadastro] = cadastro;
            Marcar("cabecalho");
            parcial?.Invoke(dados);
            // Uma aba lenta não deve consumir o tempo de todas as outras. Só ela é relida ao final.
            var faltantes = new List<string>();
            foreach (var item in lista.GetProperty("abas").EnumerateArray())
            {
                var aba = item.GetString()!;
                if (!await LerAba(aba, 3)) faltantes.Add(aba);
            }
            foreach (var aba in faltantes) await LerAba(aba, 3);

            async Task<bool> LerAba(string aba, int segundos)
            {
                // As sondagens da mesma tentativa devem aguardar a aba, sem reabrir o painel a cada leitura.
                var tentativa = Guid.NewGuid().ToString("N");
                var painel = await EsperarAsync(async t => {
                    var x = await Op(new { op = "dadosFicha", insc = inscricao, aba, tentativa }, t);
                    return x.ValueKind == JsonValueKind.Object && x.TryGetProperty("campos", out var campos) &&
                        campos.ValueKind == JsonValueKind.Object ? x : null;
                }, TimeSpan.FromSeconds(segundos), ct);
                var lidos = painel?.GetProperty("campos").Deserialize<Dictionary<string, string>>();
                var valido = lidos is { Count: > 0 } && !lidos.Values.Contains(DadosBci.AbaSemCampos) &&
                    lidos.Values.Any(v => !string.IsNullOrWhiteSpace(v));
                dados[aba] = valido ? lidos! : new() { ["Consulta"] = DadosBci.AbaSemCampos };
                Marcar("aba");
                parcial?.Invoke(dados);
                return valido;
            }
        }

        /// <summary>2026-12-07: o boletim que veio como página em vez de PDF, numa linha de <c>logs\gpi-boletim.log</c> (as 100 últimas):
        /// apenas estado e tipo da resposta, sem campos cadastrais ou texto da página.</summary>
        static void DiarioBoletimGpi(JsonElement resposta)
        {
            lock (travaDiarioGpi)
            try
            {
                Directory.CreateDirectory(RegistroErros.Pasta);
                var arquivo = Path.Combine(RegistroErros.Pasta, "gpi-boletim.log");
                var linha = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{DiagnosticoGpi.Boletim(resposta)}";
                var linhas = File.Exists(arquivo) ? File.ReadLines(arquivo).TakeLast(99).ToList() : [];
                linhas.Add(linha);
                File.WriteAllLines(arquivo, linhas);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        public async Task<byte[]?> EmitirAsync(string inscricao, CancellationToken ct)
        {
            var pedido = Guid.NewGuid().ToString("N");
            try
            {
                var pdf = await EmissaoBci.AguardarAsync((op, t) => Op(new { op, insc = inscricao, pedido }, t), ct);
                Marcar("emissao");
                if (S(pdf, "tipo") != "application/pdf" || S(pdf, "base64").Length == 0)
                {
                    DiarioBoletimGpi(pdf);
                    var estado = pdf.TryGetProperty("status", out var status) ? status.ToString() : "";
                    throw new InvalidOperationException(estado is "401" or "403"
                        ? "O GPI recusou o acesso ao boletim. Confira a sessão em GPI."
                        : "O GPI não devolveu um PDF válido. " + S(pdf, "erro"));
                }
                return Convert.FromBase64String(S(pdf, "base64"));
            }
            finally
            {
                // O mesmo pedido encerra os observadores da página sem invalidar a emissão seguinte.
                if (core != null)
                {
                    try
                    {
                        await core.ExecuteScriptAsync(ScriptsSites.Chamar(ScriptsSites.Gpi,
                            new { op = "cancelarBoletim", insc = inscricao, pedido })).AsTask().WaitAsync(TimeSpan.FromSeconds(1));
                    }
                    catch (Exception erro) when (erro is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(erro.Message); }
                }
            }
        }
    }
}
