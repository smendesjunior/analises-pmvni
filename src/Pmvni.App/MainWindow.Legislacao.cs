using System.Globalization;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Pmvni.Composicao.Web;
using Pmvni.Composicao.Web.Legislacao;
using Pmvni.Composicao.Web.Ponte;
using Pmvni.Legislacao;

namespace Pmvni.App;

/// <summary>Módulo Legislação (Tarefa 18; desenho §11.4–§11.7): a lista das leis anexadas (uma linha por anexo, agrupadas por esfera,
/// com filtro), o leitor de PDF (PDF.js no WebView2 da página, com a sandbox do host <c>leg.pmvni.invalid</c>), marcadores, páginas,
/// escala, a pesquisa da barra de título ("Nesta lei" pelo PDFFindController; "Em todas as leis" pelo índice do app), Copiar e Copiar
/// citação. Todo comando passa pela fila de comandos; o leitor nunca grava nada na pasta da legislação.</summary>
public sealed partial class MainWindow
{
    const string AbaLeis = "Leis";

    PaginaLegislacao P => PaginaDeLegislacao;
    bool ListaDeLeisVisivel => !P.ConsultaVisivel && P.Painel.Visibility == Visibility.Visible;
    bool MarcadoresVisiveis => ListaDeLeisVisivel && P.AbasPainel.SelectedItem == P.AbaMarcadores;
    readonly NavegacaoLegislacao navegacaoLeis = new();
    LeitorPdfJs? leitorPdf;
    Task<LeitorPdfJs>? criacaoLeitor;
    Anexo? leiAberta;
    int paginaLei, totalPaginasLei;
    double escalaLei;
    bool selecaoNaLei, selecaoPdfDaLei;
    IReadOnlyList<MarcadorLei> marcadoresLei = [];
    bool escopoTodas = true;
    IReadOnlyList<Anexo> anexosDoModulo = [];
    bool definindoPaginaLei;

    // ---------- acessores ----------
    /// <summary>A aba Leis como está: os grupos (esferas) e, em cada um, uma linha por anexo.</summary>
    internal IReadOnlyList<(string Grupo, IReadOnlyList<LinhaAnexo> Linhas)> LeisMostradas { get; private set; } = [];
    /// <summary>A aba Resultados como está: cabeçalho, aviso e, por lei, as linhas "p. N — trecho".</summary>
    internal IReadOnlyList<(string Lei, IReadOnlyList<string> Linhas)> ResultadosMostrados { get; private set; } = [];
    internal IReadOnlyList<ResultadoPesquisa> ResultadosDaPesquisa { get; private set; } = [];

    void IniciarPaginaLegislacao()
    {
        IniciarLeituraPadronizada();
        IniciarListaDeLeis();
        P.ConsultaMudou += AtualizarComandos;
        P.AbasPainel.SelectionChanged += (_, _) => MostrarVistaDoPainel();
        P.FiltroLeis.TextChanged += (_, _) => MontarListaDeLeis();
        P.ListaLeis.ItemClick += async (_, e) =>
        {
            if (e.ClickedItem is FrameworkElement { Tag: string id }) await AbrirLeiAsync(id);
        };
        P.ArvoreMarcadores.ItemInvoked += async (_, e) =>
        {
            // Como a caixa da página: uma falha do leitor vira aviso, não exceção solta.
            if ((e.InvokedItem as TreeViewNode)?.Content is NoMarcador { Externo: false } m) await TentarAsync(() => IrMarcadorLegislacaoAsync(m.Caminho));
        };
        P.ListaResultados.ItemClick += async (_, e) =>
        {
            if (e.ClickedItem is FrameworkElement { Tag: TrechoAchado t }) await AbrirResultadoAsync(t.Resultado, t.Termo);
        };
        P.BotaoAnexar.Click += async (_, _) => await AnexarLegislacaoAsync();
        P.BotaoAbrirAjustes.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(GerenciarAnexosAsync));
        P.BotaoPaginaAnterior.Click += async (_, _) => await ExecutarComandoAsync(ComandosApp.LegislacaoPaginaAnterior);
        P.BotaoPaginaProxima.Click += async (_, _) => await ExecutarComandoAsync(ComandosApp.LegislacaoPaginaProxima);
        P.BotaoZoomMenos.Click += async (_, _) => await ExecutarComandoAsync(ComandosApp.LegislacaoZoomMenos);
        P.BotaoZoomMais.Click += async (_, _) => await ExecutarComandoAsync(ComandosApp.LegislacaoZoomMais);
        P.CaixaPagina.ValueChanged += async (_, e) =>
        {
            if (definindoPaginaLei || double.IsNaN(e.NewValue) || leiAberta is null) return;
            await IrPaginaLegislacaoAsync((int)Math.Round(e.NewValue));
        };
        P.BotaoCancelarAnexo.Click += (_, _) => cancelarAnexo?.Cancel();
        if (cancelarAnexo is not null) ComecarProgressoLegislacao();
        if (anexosDoModulo.Count > 0) LinhasLegislacaoMudaram(anexosDoModulo);
    }

    void IniciarLegislacao()
    {
        // Anexar PDFs… pela faixa: o seletor entra na fila, a leitura dos arquivos corre fora dela (como o botão dos Ajustes).
        manipuladores[ComandosApp.LegislacaoConsultar] = () => P.AbrirConsultaAsync();
        manipuladores[ComandosApp.LegislacaoAnexar] = () => { DispatcherQueue.TryEnqueue(() => _ = AnexarLegislacaoAsync()); return Task.CompletedTask; };
        manipuladores[ComandosApp.LegislacaoGerenciar] = GerenciarAnexosAsync;
        manipuladores[ComandosApp.LegislacaoCopiar] = CopiarSelecaoNaVezAsync;
        manipuladores[ComandosApp.LegislacaoCopiarCitacao] = CopiarCitacaoNaVezAsync;
        manipuladores[ComandosApp.LegislacaoPaginaAnterior] = () => IrPaginaNaVezAsync(paginaLei - 1);
        manipuladores[ComandosApp.LegislacaoPaginaProxima] = () => IrPaginaNaVezAsync(paginaLei + 1);
        manipuladores[ComandosApp.LegislacaoEscopoLei] = () => TrocarEscopoAsync(todas: false);
        manipuladores[ComandosApp.LegislacaoEscopoTodas] = () => TrocarEscopoAsync(todas: true);
        manipuladores[ComandosApp.LegislacaoOcorrenciaAnterior] = async () => await ProcurarNaVezAsync(CaixaPesquisa.Text, -1);
        manipuladores[ComandosApp.LegislacaoOcorrenciaProxima] = async () => await ProcurarNaVezAsync(CaixaPesquisa.Text, 1);
        manipuladores[ComandosApp.LegislacaoZoomMenos] = () => ZoomLeiNaVezAsync("menos");
        manipuladores[ComandosApp.LegislacaoZoomMais] = () => ZoomLeiNaVezAsync("mais");
        manipuladores[ComandosApp.LegislacaoAjustarLargura] = () => ZoomLeiNaVezAsync("largura");
        manipuladores[ComandosApp.LegislacaoPaginaInteira] = () => ZoomLeiNaVezAsync("pagina");
        manipuladores[ComandosApp.LegislacaoMarcadores] = () =>
        {
            var visiveis = MarcadoresVisiveis;
            P.ConsultaVisivel = false;
            MostrarAbaDaLegislacao(visiveis ? P.AbaLeis : P.AbaMarcadores);
            return Task.CompletedTask;
        };
        manipuladores[ComandosApp.LegislacaoLista] = () =>
        {
            if (P.ConsultaVisivel)
            {
                P.ConsultaVisivel = false;
                MostrarAbaDaLegislacao(P.AbaLeis);
                return Task.CompletedTask;
            }
            P.Painel.Visibility = P.Painel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            if (P.Painel.Visibility == Visibility.Visible) Movimento.Lateral(P.Painel, esquerda: true);
            AtualizarComandos();
            return Task.CompletedTask;
        };
    }

    /// <summary>Relê a lista e refaz os índices que faltam. O leitor nasce ao abrir a primeira lei.</summary>
    async Task EntrarNaLegislacaoAsync()
    {
        await TentarAsync(async () =>
        {
            await AtualizarListaLegislacaoAsync();
            if (reindexacao.IsCompleted && !legislacao.Acervo.SomenteLeitura)
                reindexacao = legislacao.ReindexarPendentesAsync(cancelarReindexacao.Token);
            await ReabrirLeiPendenteAsync();
        });
    }

    /// <summary>A lei aberta foi substituída com outro módulo à frente: reabre com o arquivo novo quando o usuário voltar à Legislação.</summary>
    (string Id, int Pagina)? reabrirAoEntrar;

    async Task ReabrirLeiPendenteAsync()
    {
        // O usuário pode ter saído enquanto a atualização aguardava a fila. Nesse caso o pedido continua pendente.
        if (fechada || moduloAtual != Modulo.Legislacao || reabrirAoEntrar is not { } r) return;
        reabrirAoEntrar = null;
        if (leiAberta?.Id == r.Id) await AbrirLeiNaVezAsync(r.Id, r.Pagina, null);
    }

    /// <summary>O leitor sobre o WebView2 da página (criado uma vez, InPrivate pela mesma fábrica e no mesmo ambiente da tela).</summary>
    Task<LeitorPdfJs> GarantirLeitorAsync()
    {
        if (leitorPdf is not null) return Task.FromResult(leitorPdf);
        if (criacaoLeitor is { IsFaulted: false, IsCanceled: false } && !leitorCaiu) return criacaoLeitor;
        // A sandbox entra uma vez por core: depois de uma falha (ou do processo do leitor cair), o WebView2 é trocado por um novo
        // (nada de handlers em dobro).
        if (criacaoLeitor is not null) TrocarWebView2DoLeitor();
        leitorCaiu = false;
        return criacaoLeitor = CriarLeitorAsync();
    }

    /// <summary>O processo do WebView2 do leitor caiu (2026-11-28): o leitor é refeito na próxima lei aberta.</summary>
    bool leitorCaiu;

    async Task<LeitorPdfJs> CriarLeitorAsync()
    {
        var ambiente = await AmbienteDaTelaAsync();
        if (P.Leitor.CoreWebView2 is null) await P.Leitor.EnsureCoreWebView2Async(ambiente, FabricaWebView2.OpcoesController(ambiente));
        var core = P.Leitor.CoreWebView2!;
        var l = await LeitorPdfJs.SobreAsync(core, legislacao.Servidor);
        l.Evento += AoEventoDoLeitor;
        core.ProcessFailed += (_, e) => AoFalharProcessoDoLeitor(l, e);
        leitorPdf = l;
        AtualizarMemoriaWeb();
        AplicarTemaLeitor();
        return l;
    }

    /// <summary>2026-11-28: sem isto, um leitor cujo processo caiu ficava para sempre (toda lei aberta falhava). Agora ele sai, a lei
    /// aberta fecha (aba Leis) e a próxima abertura cria um leitor novo num WebView2 novo.</summary>
    void AoFalharProcessoDoLeitor(LeitorPdfJs l, CoreWebView2ProcessFailedEventArgs e)
    {
        if (e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited
            or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)) return;
        RegistroErros.Gravar("legislacao.leitor.processo", new InvalidOperationException("Processo do WebView2 falhou: " + e.ProcessFailedKind + "."));
        if (!ReferenceEquals(leitorPdf, l) || fechada) return;
        var aberta = leiAberta is not null;
        navegacaoLeis.SoltarDocumento();
        leitorPdf = null;
        leitorCaiu = true;
        l.Evento -= AoEventoDoLeitor;
        Descartar();
        _ = NaFilaAsync(() => leitorCaiu && leitorPdf is null ? TentarAsync(FecharLeiNaVezAsync) : Task.CompletedTask);
        if (aberta) MostrarMensagem(InfoBarSeverity.Warning, "O leitor da lei parou", "Abra a lei de novo na aba Leis.");

        async void Descartar()
        {
            try { await l.DisposeAsync(); }
            catch (Exception x) { RegistroErros.Gravar("legislacao.leitor", x); }
        }
    }

    void TrocarWebView2DoLeitor()
    {
        var antigo = P.Leitor;
        if (antigo.Parent is not Grid grade) return;
        var i = grade.Children.IndexOf(antigo);
        try { antigo.Close(); } catch (Exception e) { RegistroErros.Gravar("legislacao.leitor", e); }
        var novo = new WebView2 { Opacity = 0, DefaultBackgroundColor = Microsoft.UI.Colors.Transparent, IsTabStop = false, IsHitTestVisible = false };
        // O substituto fica no mesmo lugar da grade (sem isto, ia para a linha 0 e a lei aparecia numa faixa estreita no alto).
        Grid.SetRow(novo, Grid.GetRow(antigo));
        Grid.SetColumn(novo, Grid.GetColumn(antigo));
        Grid.SetRowSpan(novo, Grid.GetRowSpan(antigo));
        Grid.SetColumnSpan(novo, Grid.GetColumnSpan(antigo));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(novo, "PDF da lei");
        grade.Children[i] = novo;
        P.Leitor = novo;
    }

    /// <summary>O tema do app chega à página do leitor (só o fundo em volta das páginas muda; as páginas continuam brancas).</summary>
    async void AplicarTemaLeitor()
    {
        try
        {
            if (P.Leitor.CoreWebView2 is not { } web) return;
            var escuro = Raiz.ActualTheme == ElementTheme.Dark;
            web.Profile.PreferredColorScheme = escuro ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;
            await web.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia",
                "{\"features\":[{\"name\":\"prefers-color-scheme\",\"value\":\"" + (escuro ? "dark" : "light") + "\"}]}");
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine("[tema do leitor] " + e.Message); }
    }

    void AoEventoDoLeitor(MensagemWeb m)
    {
        // O PDF.js também emite eventos enquanto solta a lei anterior e monta a nova.
        // A página da leitura padronizada é a do trecho selecionado, mesmo com o PDF oculto.
        if (fechada || navegacaoLeis.Documento is null) return;
        switch (m.Tipo)
        {
            case "paginaMudou":
                if (NaLeituraPadronizada) return;
                if (Numero(m.Dados, "atual") is { } a) paginaLei = a;
                if (Numero(m.Dados, "total") is { } t && t > 0) totalPaginasLei = t;
                AtualizarRodapeLegislacao();
                AtualizarComandos();
                break;
            case "zoomMudou":
                if (m.Dados.TryGetProperty("escala", out var e) && e.ValueKind == JsonValueKind.Number) escalaLei = e.GetDouble();
                AtualizarRodapeLegislacao();
                break;
            case "selecaoMudou":
                selecaoPdfDaLei = m.Dados.TryGetProperty("temSelecao", out var s) && s.ValueKind == JsonValueKind.True;
                if (!NaLeituraPadronizada) AtualizarSelecaoDaLei();
                break;
            case "atalho":
                if (moduloAtual == Modulo.Legislacao && m.Dados.TryGetProperty("tecla", out var k) && k.ValueKind == JsonValueKind.String
                    && Atalhos.Comando(k.GetString()!, Modulo.Legislacao) is { } id)
                    _ = ComandoDoLeitorAsync(id);
                break;
        }
    }

    static int? Numero(JsonElement d, string nome) =>
        d.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

    static string Percentual(double escala) => Math.Round(escala * 100).ToString("0", CultureInfo.InvariantCulture) + "%";

    // ---------- lista de leis (uma linha por anexo, agrupadas por esfera) ----------

    /// <summary>A lista mudou (anexo novo, excluído, renomeado, substituído): a aba Leis acompanha; a lei aberta que foi excluída
    /// fecha o leitor (aba Leis, nada aberto) e a que foi substituída reabre com o arquivo novo.</summary>
    partial void LinhasLegislacaoMudaram(IReadOnlyList<Anexo> anexos)
    {
        anexosDoModulo = anexos;
        if (legislacaoCriada is null) return;
        if (anexos.Count > 0) _ = TentarAsync(CarregarIndiceDaListaAsync);
        P.TotalAcervo.Text = anexos.Count == 1 ? "1 documento" : $"{anexos.Count} documentos";
        MontarListaDeLeis();
        if (leiAberta is not { } aberta) return;
        var atual = anexos.FirstOrDefault(a => a.Id == aberta.Id);
        if (atual is null) _ = NaFilaAsync(() => TentarAsync(async () => { if (leiAberta?.Id == aberta.Id) await FecharLeiNaVezAsync(); }));
        else if (atual.Sha256 != aberta.Sha256)
        {
            // Substituída (em Ajustes, por exemplo): reabre sem trocar de módulo; fora da Legislação, reabre ao voltar a ela.
            reabrirAoEntrar = (aberta.Id, paginaLei);
            if (moduloAtual == Modulo.Legislacao) _ = NaFilaAsync(() => TentarAsync(ReabrirLeiPendenteAsync));
        }
        else
        {
            reabrirAoEntrar = null;
            leiAberta = atual; // título e esfera novos (a citação usa o título da linha)
        }
    }

    void MostrarAbaDaLegislacao(SelectorBarItem aba)
    {
        if (!aba.IsEnabled) return;
        if (P.Painel.Visibility != Visibility.Visible)
        {
            P.Painel.Visibility = Visibility.Visible;
            Movimento.Lateral(P.Painel, esquerda: true);
            Faixa.Ligar(ComandosApp.LegislacaoLista, ListaDeLeisVisivel);
        }
        SelecionarAba(aba);
    }

    void SelecionarAba(SelectorBarItem aba)
    {
        if (!aba.IsEnabled) return;
        P.AbasPainel.SelectedItem = aba;
        MostrarVistaDoPainel();
    }

    void MostrarVistaDoPainel()
    {
        var aba = P.AbasPainel.SelectedItem;
        FrameworkElement vista = aba == P.AbaMarcadores ? P.ArvoreMarcadores : aba == P.AbaResultados ? P.VistaResultados : P.VistaLeis;
        var mudou = vista.Visibility != Visibility.Visible;
        P.VistaLeis.Visibility = aba == P.AbaLeis || aba is null ? Visibility.Visible : Visibility.Collapsed;
        P.ArvoreMarcadores.Visibility = aba == P.AbaMarcadores ? Visibility.Visible : Visibility.Collapsed;
        P.VistaResultados.Visibility = aba == P.AbaResultados ? Visibility.Visible : Visibility.Collapsed;
        if (mudou && P.Painel.Visibility == Visibility.Visible) Movimento.Faixa(vista);
        Faixa.Ligar(ComandosApp.LegislacaoMarcadores, MarcadoresVisiveis);
    }

    void MontarMarcadores()
    {
        P.ArvoreMarcadores.RootNodes.Clear();
        void Acrescentar(IList<TreeViewNode> destino, IReadOnlyList<MarcadorLei> itens, IReadOnlyList<int> caminho)
        {
            for (var i = 0; i < itens.Count; i++)
            {
                var c = caminho.Append(i).ToArray();
                var no = new TreeViewNode { Content = new NoMarcador(itens[i].Titulo, itens[i].Externo, c), IsExpanded = false };
                Acrescentar(no.Children, itens[i].Filhos, c);
                destino.Add(no);
            }
        }
        Acrescentar(P.ArvoreMarcadores.RootNodes, marcadoresLei, []);
        P.AbaMarcadores.IsEnabled = marcadoresLei.Count > 0;
        if (marcadoresLei.Count == 0 && P.AbasPainel.SelectedItem == P.AbaMarcadores) SelecionarAba(P.AbaLeis);
    }

    // ---------- abrir e fechar uma lei ----------

    /// <summary>Abre a lei no leitor (o PDF é registrado no servidor com um token novo; a anterior é fechada e sai do servidor), na
    /// página pedida e, com termo, já com a pesquisa "Nesta lei" a partir dessa página. Na fila de comandos.</summary>
    internal Task<bool> AbrirLeiAsync(string id, int? pagina = null, string? termo = null, bool ocr = false)
    {
        var origem = moduloAtual;
        var pedido = navegacaoLeis.Solicitar();
        return NaFilaAsync(() => !fechada && moduloAtual == origem && navegacaoLeis.PedidoAtual(pedido)
            ? AbrirLeiNaVezAsync(id, pagina, termo, pedido, ocr) : Task.FromResult(false));
    }

    async Task<bool> AbrirLeiNaVezAsync(string id, int? pagina, string? termo, long? pedido = null, bool ocr = false)
    {
        bool Superado() => fechada || moduloAtual != Modulo.Legislacao || pedido is { } n && !navegacaoLeis.PedidoAtual(n);
        try
        {
            if (moduloAtual != Modulo.Legislacao) await MudarModuloAsync(Modulo.Legislacao);
            if (Superado()) return false;
            // Pesquisa geral e referências no PDF pedem uma lei em primeiro plano.
            // A recarga automática do anexo substituído não deve fechar o portal.
            if (pedido.HasValue) P.ConsultaVisivel = false;
            var anexo = (await Task.Run(legislacao.Acervo.Listar)).FirstOrDefault(a => a.Id == id);
            if (Superado()) return false;
            if (anexo is null) { MostrarMensagem(InfoBarSeverity.Warning, "Lei não encontrada", "Esta lei não está mais anexada."); return false; }
            var l = await GarantirLeitorAsync();
            var caminho = await Task.Run(() => legislacao.Acervo.CaminhoPdf(id, anexo.Sha256));
            if (Superado() || !ReferenceEquals(leitorPdf, l)) return false;
            P.AvisoErro.IsOpen = P.AvisoSemCopia.IsOpen = P.AvisoSemTexto.IsOpen = false;
            if (caminho is null)
            {
                await FecharLeiNaVezAsync();
                P.AvisoSemCopia.IsOpen = true;
                return false;
            }
            // Uma vez iniciada a troca, concluir o estado do leitor antes da próxima abertura da fila.
            navegacaoLeis.SoltarDocumento();
            figurasLeitura?.Cancel();
            LeiAberta aberta;
            try { aberta = await l.AbrirAsync(caminho, pagina, ocr ? null : termo); }
            catch (ExtracaoRecusadaException e)
            {
                await FecharLeiNaVezAsync();
                P.AvisoErro.Title = "";
                P.AvisoErro.Message = e.Falha switch
                {
                    FalhaExtracao.Senha => MensagensAnexo.Senha(anexo.ArquivoOriginal),
                    FalhaExtracao.Invalido => MensagensAnexo.Invalido(anexo.ArquivoOriginal),
                    _ => MensagemDoLeitor(e, anexo.ArquivoOriginal),
                };
                P.AvisoErro.AbrirAviso();
                return false;
            }
            if (fechada || !ReferenceEquals(leitorPdf, l)) return false;
            if (leiAberta?.Id != anexo.Id) SelecionarAbaInicialDe(Modulo.Legislacao);
            reabrirAoEntrar = null;
            leiAberta = anexo;
            totalPaginasLei = aberta.Paginas;
            paginaLei = pagina is { } p ? Math.Clamp(p, 1, Math.Max(1, aberta.Paginas)) : 1;
            escalaLei = aberta.Escala;
            selecaoPdfDaLei = selecaoNaLei = false;
            marcadoresLei = aberta.Marcadores;
            P.Leitor.Opacity = 1;
            P.TextoNadaAberto.Visibility = Visibility.Collapsed;
            P.AvisoSemTexto.IsOpen = !anexo.TemTexto;
            MontarMarcadores();
            await MostrarLeituraPadronizadaAsync(anexo);
            if (fechada || !ReferenceEquals(leitorPdf, l) || leiAberta?.Id != id) return false;
            navegacaoLeis.ExibirDocumento();
            if (pagina is not null && (termo is null || ocr) && leituraPadronizadaLigada) SelecionarPdfPorComando();
            // Ao seguir um resultado, as setas de ocorrência e F3 percorrem a lei escolhida.
            escopoTodas = termo is null && ajustes.LegislacaoEscopo == "todas";
            AtualizarDicaDaPesquisaLegislacao();
            if (termo is not null)
            {
                termosPesquisa[Modulo.Legislacao] = termo;
                if (moduloAtual == Modulo.Legislacao)
                {
                    definindoPesquisa = true;
                    try { CaixaPesquisa.Text = termo; }
                    finally { definindoPesquisa = false; }
                }
                if (ocr) TextoPesquisa.Text = $"Página {paginaLei} · OCR";
                else MostrarContadorDaLei(termo, leituraPadronizadaLigada ? BuscarNaLeitura(termo, 0, paginaLei) : aberta.Procurado ?? new ProcuraLei(0, 0, null));
            }
            else if (moduloAtual == Modulo.Legislacao) TextoPesquisa.Text = "";
            AtualizarRodapeLegislacao();
            AtualizarComandos();
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            var texto = Erro(e);
            try { await FecharLeiNaVezAsync(); } catch (Exception x) { RegistroErros.Gravar("legislacao.fechar", x); }
            MostrarMensagem(InfoBarSeverity.Error, "Não foi possível abrir a lei", texto);
            return false;
        }
    }

    static string MensagemDoLeitor(ExtracaoRecusadaException e, string nome)
    {
        RegistroErros.Gravar("legislacao.leitor", e);
        return MensagensAnexo.LeitorFalhou(nome);
    }

    /// <summary>Fecha a lei aberta: a página a solta, o registro do PDF sai do servidor (a URL dele passa a 403), aba Leis, nada aberto.</summary>
    async Task FecharLeiNaVezAsync()
    {
        navegacaoLeis.SoltarDocumento();
        var l = leitorPdf;
        var estavaAberta = leiAberta is not null;
        reabrirAoEntrar = null;
        leiAberta = null;
        marcadoresLei = [];
        selecaoPdfDaLei = selecaoNaLei = false;
        paginaLei = totalPaginasLei = 0;
        if (l is not null) await l.FecharAsync();
        if (fechada) return;
        if (estavaAberta) SelecionarAbaInicialDe(Modulo.Legislacao);
        P.Leitor.Opacity = 0;
        EsconderLeituraPadronizada();
        P.Leitor.Visibility = Visibility.Visible;
        P.TextoNadaAberto.Visibility = Visibility.Visible;
        P.AvisoSemTexto.IsOpen = false;
        MontarMarcadores();
        escopoTodas = true;
        AtualizarDicaDaPesquisaLegislacao();
        if (moduloAtual == Modulo.Legislacao) TextoPesquisa.Text = "";
        SelecionarAba(P.AbaLeis);
        AtualizarRodapeLegislacao();
        AtualizarComandos();
    }

    // ---------- páginas, marcadores e escala ----------

    Task ComandoDoLeitorAsync(string id)
    {
        var documento = navegacaoLeis.Documento;
        return NaFilaAsync(() => !fechada && moduloAtual == Modulo.Legislacao && navegacaoLeis.AindaAberto(documento)
            ? ExecutarComandoAsync(id) : Task.CompletedTask);
    }

    internal Task IrPaginaLegislacaoAsync(int pagina)
    {
        var documento = navegacaoLeis.Documento;
        return NaFilaAsync(() => !fechada && navegacaoLeis.AindaAberto(documento)
            ? TentarAsync(() => IrPaginaNaVezAsync(pagina)) : Task.CompletedTask);
    }

    // Página, marcadores e escala são comandos do PDF original. O leitor precisa ficar visível antes de navegar.
    void ExibirPdfDaLei()
    {
        if (!P.ConsultaVisivel && !NaLeituraPadronizada) return;
        P.ConsultaVisivel = false;
        SelecionarPdfPorComando();
        P.Leitor.UpdateLayout();
    }

    async Task IrPaginaNaVezAsync(int pagina)
    {
        if (leiAberta is null || leitorPdf is null) return;
        ExibirPdfDaLei();
        (paginaLei, totalPaginasLei) = await leitorPdf.IrPaginaAsync(pagina);
        AtualizarRodapeLegislacao();
        AtualizarComandos();
    }

    internal Task<bool> IrMarcadorLegislacaoAsync(IReadOnlyList<int> caminho)
    {
        var documento = navegacaoLeis.Documento;
        return NaFilaAsync(async () =>
        {
            if (fechada || !navegacaoLeis.AindaAberto(documento) || leitorPdf is null) return false;
            ExibirPdfDaLei();
            var posicao = await leitorPdf.IrMarcadorAsync(caminho);
            if (fechada || !navegacaoLeis.AindaAberto(documento)) return false;
            (paginaLei, totalPaginasLei) = posicao;
            AtualizarRodapeLegislacao();
            AtualizarComandos();
            return true;
        });
    }

    async Task ZoomLeiNaVezAsync(string acao)
    {
        if (leiAberta is null || leitorPdf is not { } leitor) return;
        if (NaLeituraPadronizada) await IrPaginaNaVezAsync(paginaLei);
        else ExibirPdfDaLei();
        if (!ReferenceEquals(leitorPdf, leitor)) return;
        escalaLei = await leitor.ZoomAsync(acao);
        AtualizarRodapeLegislacao();
    }

    void AtualizarRodapeLegislacao()
    {
        if (fechada) return;
        var aberta = leiAberta is not null;
        definindoPaginaLei = true;
        try
        {
            P.CaixaPagina.Maximum = Math.Max(1, totalPaginasLei);
            P.CaixaPagina.Value = Math.Max(1, paginaLei);
        }
        finally { definindoPaginaLei = false; }
        // O leitor permanece carregado e transparente mesmo sem lei aberta.
        P.Leitor.IsTabStop = P.Leitor.IsHitTestVisible = aberta;
        P.CaixaPagina.IsEnabled = aberta;
        P.TextoTotalPaginas.Text = "de " + (aberta ? totalPaginasLei : 0).ToString(CultureInfo.InvariantCulture);
        P.TextoEscala.Text = aberta ? Percentual(escalaLei) : "";
        P.BotaoPaginaAnterior.IsEnabled = aberta && paginaLei > 1;
        P.BotaoPaginaProxima.IsEnabled = aberta && paginaLei < totalPaginasLei;
        AtualizarDicasDoRodapeDaLei(aberta);
    }

    // ---------- pesquisa (a caixa da barra de título no módulo Legislação; desenho §11.6) ----------

    async Task TrocarEscopoAsync(bool todas)
    {
        if (!todas && leiAberta is null) return;
        P.ConsultaVisivel = false;
        escopoTodas = todas;
        AtualizarDicaDaPesquisaLegislacao();
        AtualizarComandos();
        await PesquisarNaLegislacaoAsync(CaixaPesquisa.Text, 0);
    }

    void AtualizarDicaDaPesquisaLegislacao()
    {
        if (moduloAtual != Modulo.Legislacao) return;
        // O texto de espera é o da pesquisa geral; o alvo ("Pesquisar nesta lei" / "em todas as leis") fica na dica do módulo.
        dicaDoModulo = DicaDaPesquisaDe(Modulo.Legislacao);
        AplicarDicaDaPesquisa(null);
    }

    /// <summary>O pedido da caixa de pesquisa com a Legislação à vista (na fila de comandos): "Nesta lei" procura no PDF aberto;
    /// "Em todas as leis", no índice. Caixa vazia volta à aba Leis.</summary>
    async Task PesquisarNaLegislacaoAsync(string termo, int passo)
    {
        // Enter pede a pesquisa no acervo. Digitação na busca geral e OCR podem ocorrer sobre o portal.
        if (passo != 0) P.ConsultaVisivel = false;
        if (termo.Length == 0 && P.AbasPainel.SelectedItem == P.AbaResultados) SelecionarAba(P.AbaLeis);
        if (escopoTodas || leiAberta is null) await PesquisarEmTodasNaVezAsync(termo);
        else await ProcurarNaVezAsync(termo, passo);
    }

    async Task<string> ProcurarNaVezAsync(string termo, int passo)
    {
        if (leiAberta is null || leitorPdf is null) return "";
        if (passo != 0) P.ConsultaVisivel = false; // F3 e Shift+F3 também chegam diretamente pela faixa.
        // Nas folhas digitalizadas o PDF.js não tem caracteres para realçar. Mostre as páginas
        // encontradas pelo índice local e abra o PDF original quando o usuário as escolher.
        if (leiAberta.PaginasSemTexto.Count > 0 && termo.Trim().Length >= 2)
        {
            var anexo = leiAberta;
            var indice = await legislacao.IndiceAsync();
            var resultados = await Task.Run(() => indice.Pesquisar(termo, anexo.Paginas, somenteAnexo: anexo.Id));
            if (fechada || leiAberta?.Id != anexo.Id || leiAberta.Sha256 != anexo.Sha256) return "";
            if (!anexo.TemTexto || resultados.Resultados.Any(r => r.Ocr))
            {
                if (passo != 0 && resultados.Resultados.Count > 0)
                {
                    // F3 percorre páginas com resultados mesmo sem uma camada de texto no PDF.
                    var achados = resultados.Resultados;
                    var proximo = passo > 0
                        ? achados.FirstOrDefault(r => r.Pagina > paginaLei) ?? achados[0]
                        : achados.LastOrDefault(r => r.Pagina < paginaLei) ?? achados[^1];
                    await IrPaginaNaVezAsync(proximo.Pagina);
                    TextoPesquisa.Text = $"Página {proximo.Pagina}" + (proximo.Ocr ? " · OCR" : "");
                    return TextoPesquisa.Text;
                }
                var paginas = resultados.Total == 1 ? "1 página nesta lei" : $"{resultados.Total} páginas nesta lei";
                MostrarResultados(resultados, resultados.Total == 0 ? "Nenhum resultado nesta lei" : paginas, termo);
                TextoPesquisa.Text = paginas;
                return paginas;
            }
        }
        if (termo.Length > 0 && !leiAberta.TemTexto)
        {
            TextoPesquisa.Text = "Este PDF não tem texto pesquisável.";
            return TextoPesquisa.Text;
        }
        var r = leituraPadronizadaLigada && ReferenceEquals(P.ModoLeitura.SelectedItem, P.ModoPadronizado)
            ? BuscarNaLeitura(termo, passo, paginaLei) : await leitorPdf.ProcurarAsync(termo, passo);
        MostrarContadorDaLei(termo, r);
        return TextoPesquisa.Text;
    }

    void MostrarContadorDaLei(string termo, ProcuraLei r)
    {
        if (fechada) return;
        if (r.Pagina is { } p && p != paginaLei) { paginaLei = p; AtualizarRodapeLegislacao(); AtualizarComandos(); }
        if (moduloAtual != Modulo.Legislacao) return;
        TextoPesquisa.Text = termo.Length == 0 ? "" : r.Total == 0 ? "Nenhuma ocorrência"
            : $"{r.Atual.ToString(CultureInfo.InvariantCulture)} de {r.Total.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>Pesquisa em todas as leis anexadas (índice em memória, sem caixa nem acento): a aba Resultados com "N resultados em K
    /// leis", uma linha por página com ocorrência, agrupadas por lei; termo curto ⇒ "Digite ao menos 2 caracteres.".</summary>
    async Task<Pesquisa> PesquisarEmTodasNaVezAsync(string termo)
    {
        var vazia = new Pesquisa([], 0, 0);
        TextoPesquisa.Text = "";
        var normalizado = Pmvni.Legislacao.TextoPesquisa.Normalizar(termo);
        if (normalizado.Length == 0)
        {
            MostrarResultados(vazia, "", termo);
            if (P.AbasPainel.SelectedItem == P.AbaResultados) SelecionarAba(P.AbaLeis);
            return vazia;
        }
        if (normalizado.Length < 2)
        {
            MostrarResultados(vazia, "Digite ao menos 2 caracteres.", termo);
            return vazia;
        }
        var indice = await legislacao.IndiceAsync();
        var p = await Task.Run(() => indice.Pesquisar(termo));
        var cabecalho = p.Total == 0 ? "Nenhum resultado"
            : (p.Total == 1 ? "1 resultado" : $"{p.Total.ToString(CultureInfo.InvariantCulture)} resultados")
              + (p.Leis == 1 ? " em 1 lei" : $" em {p.Leis.ToString(CultureInfo.InvariantCulture)} leis");
        MostrarResultados(p, cabecalho, termo);
        return p;
    }

    async Task AtualizarConsultaAposOcrAsync()
    {
        if (fechada || moduloAtual != Modulo.Legislacao) return;
        var termo = CaixaPesquisa.Text;
        await NaFilaAsync(() => TentarAsync(async () =>
        {
            if (fechada || moduloAtual != Modulo.Legislacao) return;
            if (!string.IsNullOrWhiteSpace(P.FiltroLeis.Text)) MontarListaDeLeis();
            AtualizarComandosLegislacao();
            if (termo.Length >= 2 && CaixaPesquisa.Text == termo && P.AbasPainel.SelectedItem == P.AbaResultados)
                await PesquisarNaLegislacaoAsync(termo, 0);
        }));
    }

    void MostrarResultados(Pesquisa p, string cabecalho, string termo)
    {
        if (fechada) return;
        ResultadosDaPesquisa = p.Resultados;
        P.TextoResultados.Text = cabecalho;
        var cortado = p.Total > p.Resultados.Count;
        var avisos = new List<string>();
        if (cortado) avisos.Add($"Mostrando os {p.Resultados.Count} primeiros de {p.Total} resultados.");
        if (legislacao.PreparandoOcr && termo.Trim().Length >= 2) avisos.Add("Reconhecendo texto das páginas digitalizadas…");
        if (p.Resultados.Any(r => r.Ocr)) avisos.Add("Confira os trechos de OCR no PDF original.");
        P.AvisoResultados.Text = string.Join(" ", avisos);
        P.AvisoResultados.Visibility = avisos.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var lista = P.ListaResultados;
        lista.Items.Clear();
        var grupos = new List<(string, IReadOnlyList<string>)>();
        foreach (var g in p.Resultados.GroupBy(r => r.AnexoId))
        {
            var titulo = anexosDoModulo.FirstOrDefault(a => a.Id == g.Key)?.Titulo ?? g.Key;
            lista.Items.Add(new TextBlock
            {
                Text = titulo, Margin = new Thickness(6, 10, 0, 2), TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false,
                Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"],
            });
            var linhas = new List<string>();
            foreach (var r in g)
            {
                var texto = $"p. {r.Pagina.ToString(CultureInfo.InvariantCulture)}{(r.Ocr ? " · OCR" : "")} — {r.Trecho}";
                linhas.Add(texto);
                var item = new TextBlock { Text = texto, Tag = new TrechoAchado(r, termo), Style = (Style)Application.Current.Resources["PmvniPainelValor"],
                    IsTextSelectionEnabled = false, Padding = new Thickness(4, 3, 4, 5) };
                lista.Items.Add(item);
            }
            grupos.Add((titulo, linhas));
        }
        ResultadosMostrados = grupos;
        P.AbaResultados.IsEnabled = cabecalho.Length > 0;
        if (cabecalho.Length > 0) MostrarAbaDaLegislacao(P.AbaResultados);
    }

    /// <summary>Clicar num resultado: abre a lei naquela página e passa a pesquisa para "Nesta lei" com o mesmo termo, a partir dessa
    /// página (a ocorrência selecionada é a dessa página).</summary>
    internal Task<bool> AbrirResultadoAsync(ResultadoPesquisa r, string termo) =>
        AbrirLeiAsync(r.AnexoId, r.Pagina, termo, r.Ocr);

    // ---------- copiar e citar (desenho §11.7) ----------

    async Task CopiarSelecaoNaVezAsync()
    {
        if (leitorPdf is null || leiAberta is null) return;
        var s = NaLeituraPadronizada ? SelecaoPadronizada() : await leitorPdf.ObterSelecaoAsync();
        var texto = Citacao.TextoParaCopiar(s.Texto);
        if (texto.Length > 0) AreaTransferencia.Copiar(texto);
    }

    async Task CopiarCitacaoNaVezAsync()
    {
        if (leitorPdf is null || leiAberta is not { } lei) return;
        var s = NaLeituraPadronizada ? SelecaoPadronizada() : await leitorPdf.ObterSelecaoAsync();
        if (s.PaginaInicial is not { } pi || s.PaginaFinal is not { } pf) return;
        if (Citacao.De(s.Texto, lei.Titulo, pi, pf) is { } citacao) AreaTransferencia.Copiar(citacao);
    }

    /// <summary>Gerenciar anexos abre Ajustes › Legislação na seção Leis anexadas.</summary>
    async Task GerenciarAnexosAsync()
    {
        await MudarModuloAsync(Modulo.Ajustes, () =>
            PaginaDeAjustes.MostrarSecao(CategoriasAjustes.Legislacao, PaginaDeAjustes.SecaoLegislacao));
    }

    void AtualizarComandosLegislacao()
    {
        if (legislacao is null || legislacaoCriada is null) return;
        var lei = leiAberta is not null && leitorPdf is not null;
        var pesquisavel = leiAberta is { } anexo && (anexo.TemTexto || indiceDaLista?.TemOcr(anexo) == true);
        var selecaoVisivel = selecaoNaLei && !P.ConsultaVisivel;
        var h = ComandosLegislacao.Habilitados(lei, pesquisavel, selecaoVisivel, marcadoresLei.Count > 0, legislacao.Acervo.SomenteLeitura, escopoTodas,
            paginaLei, totalPaginasLei);
        foreach (var id in IdsDaLegislacao) Faixa.Habilitar(id, h.Contains(id));
        var dicaCopiar = selecaoVisivel ? "Copiar o trecho selecionado (Ctrl+C)" : ComandosLegislacao.DicaSemSelecao;
        var dicaCitar = selecaoVisivel ? "Copiar o trecho selecionado como citação, com o título e a página (Ctrl+Shift+C)" : ComandosLegislacao.DicaSemSelecao;
        Faixa.DefinirDica(ComandosApp.LegislacaoCopiar, dicaCopiar);
        Faixa.DefinirDica(ComandosApp.LegislacaoCopiarCitacao, dicaCitar);
        Faixa.MarcarItem(ComandosApp.LegislacaoEscopoLei, !escopoTodas);
        Faixa.MarcarItem(ComandosApp.LegislacaoEscopoTodas, escopoTodas);
        Faixa.Ligar(ComandosApp.LegislacaoLista, ListaDeLeisVisivel);
        Faixa.Ligar(ComandosApp.LegislacaoMarcadores, MarcadoresVisiveis);
        P.BotaoPaginaAnterior.IsEnabled = lei && paginaLei > 1;
        P.BotaoPaginaProxima.IsEnabled = lei && paginaLei < totalPaginasLei;
        P.BotaoZoomMenos.IsEnabled = Faixa.Habilitado(ComandosApp.LegislacaoZoomMenos);
        P.BotaoZoomMais.IsEnabled = Faixa.Habilitado(ComandosApp.LegislacaoZoomMais);
        AtualizarDicasDoRodapeDaLei(lei);
    }

    void AtualizarDicasDoRodapeDaLei(bool lei)
    {
        const string abrir = "Abra uma lei para usar este controle.";
        Dicas.Aplicar(P.CaixaPagina, "Página", "Digite o número da página que deseja ler.", motivo: P.CaixaPagina.IsEnabled ? null : abrir);
        Dicas.AplicarComando(P.BotaoPaginaAnterior, ComandosApp.LegislacaoPaginaAnterior, "Página anterior", Modulo.Legislacao,
            P.BotaoPaginaAnterior.IsEnabled ? null : lei ? "Você está na primeira página." : abrir);
        Dicas.AplicarComando(P.BotaoPaginaProxima, ComandosApp.LegislacaoPaginaProxima, "Próxima página", Modulo.Legislacao,
            P.BotaoPaginaProxima.IsEnabled ? null : lei ? "Você está na última página." : abrir);
        Dicas.AplicarComando(P.BotaoZoomMenos, ComandosApp.LegislacaoZoomMenos, "Diminuir o zoom", Modulo.Legislacao,
            P.BotaoZoomMenos.IsEnabled ? null : abrir);
        Dicas.AplicarComando(P.BotaoZoomMais, ComandosApp.LegislacaoZoomMais, "Aumentar o zoom", Modulo.Legislacao,
            P.BotaoZoomMais.IsEnabled ? null : abrir);
    }

    static readonly string[] IdsDaLegislacao = Faixas.Comandos(Faixas.Para(Modulo.Legislacao))
        .Select(c => c.Id).Where(id => id.StartsWith("legislacao.", StringComparison.Ordinal)).Distinct(StringComparer.Ordinal).ToArray();
}
