using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Pmvni.Revisao;
using Pmvni.Composicao.Web;

namespace Pmvni.App;

public sealed partial class PaginaNovoDespacho
{
    LayoutDespacho? layout;
    IReadOnlyList<ParagrafoPrevia> previa = [];
    internal event Action<string,bool,IReadOnlyList<EdicaoDeCampo>>? FraseEditada;
    internal event Action<IReadOnlyList<EdicaoDeCampo>>? GrupoEditado;
    internal event Action<string, bool>? GrupoVisibilidade;
    internal event Action<string, bool, IReadOnlyList<CampoGrupo>>? CampoCabecalhoVisibilidade;
    internal event Action<string>? CampoRestaurado;
    internal event Action<bool>? MarcadorExigenciasAlterado;
    bool? exigenciasComBolinhas;
    internal event Action<string, int>? ExigenciaMovida;
    internal event Action? DesfazerPedido, RefazerPedido;
    internal Func<string, string, string, CancellationToken, Task<string>>? PedirAIaNoEditor { get; set; }
    internal Func<string, Task>? InstruirDocumento { get; set; }
    internal Func<RevisaoDespacho, Task>? RevisarDocumento { get; set; }
    internal event Action? CancelarInstrucao, EstadoIaNaFolhaAlterado;
    internal event Action<Windows.Foundation.Point>? MenuDespachoPedido;
    internal event Action? PrimeiraExigencia, NovaExigencia;
    /// <summary>A edição em curso continua a digitação anterior no mesmo campo: entra no mesmo passo do Desfazer.</summary>
    internal bool EdicaoContinua { get; private set; }
    internal event Action<string>? ExigenciaSeguinte, ExigenciaExcluida;
    internal event Action? DescartarRascunhoPedido;
    internal event Action? RascunhosPedidos;
    internal void EstadoInstrucao(bool ocupado, bool limpar = false) =>
        EnviarDocumento(new { tipo = "estadoInstrucao", ocupado, limpar });
    internal bool GrupoAguardandoIa => iaNaFolha is not null;
    internal void AbrirGrupo(string grupo, string? chave) => EnviarDocumento(new { tipo = "focar", grupo, chave });
    internal void MostrarPrevia(IReadOnlyList<ParagrafoPrevia> paragrafos, LayoutDespacho? modelo, bool? bolinhas = null)
    {
        exigenciasComBolinhas = bolinhas;
        previa = paragrafos;
        layout = modelo;
        if (modelo is not null && paragrafos.Count > 0) ExibirDocumento();
        else OcultarDocumento();
    }

    internal async Task<bool> ConcluirDigitacaoAsync()
    {
        if (!documentoPronto || DocumentoEditavel.Visibility != Visibility.Visible) return true;
        var versao = versaoFolha;
        // Um diálogo HTML não bloqueia os comandos nativos da janela. Não descarte a frase ao gerar ou sair.
        var mensagem = await DocumentoEditavel.ExecuteScriptAsync("document.querySelector('#edicaoFrase')?.open ? false : retirarRenomeacao()");
        if (versao != versaoFolha || mensagem == "null") return true;
        if (mensagem == "false")
        {
            MostrarAviso(InfoBarSeverity.Informational, "Parágrafo em edição", "Escolha Aplicar ou Cancelar na folha antes de continuar.");
            FocoWeb.Tentar(DocumentoEditavel);
            return false;
        }
        ReceberDocumento(mensagem);
        // A chave do título contém o nome. Se a operação seguinte não prosseguir (por exemplo
        // se o usuário cancelar a geração), a digitação precisa continuar pela chave nova.
        AtualizarDocumento();
        return true;
    }

    internal IReadOnlyList<ParagrafoPrevia> ParagrafosNaFolha => previa;
    internal Func<string, GrupoDespacho?>? DescreverNaFolha { get; set; }
    bool documentoInicializando, documentoPronto, recebendoDigitacao;
    int versaoFolha;
    LayoutDespacho? molduraEnviada;
    CancellationTokenSource? iaNaFolha;
    string? pedidoNaFolha, chaveAnterior, chaveRenomeada;
    static readonly JsonSerializerOptions JsonFolha = new(JsonSerializerDefaults.Web);
    /// <summary>Endereço de onde a folha é servida (o HTML embutido no aplicativo); o domínio .invalid nunca sai para a rede.</summary>
    internal const string OrigemFolha = "https://folha.pmvni.invalid/", UrlFolha = OrigemFolha + "despacho.html";

    async void ExibirDocumento()
    {
        DocumentoEditavel.Visibility = Visibility.Visible;

        if (recebendoDigitacao) return;
        if (documentoPronto) { AtualizarDocumento(); return; }
        if (documentoInicializando) return;
        documentoInicializando = true;
        try
        {
            var ambiente = await FabricaWebView2.CriarAmbienteAsync();
            await DocumentoEditavel.EnsureCoreWebView2Async(ambiente, FabricaWebView2.OpcoesController(ambiente));
            MotorInterface.Acompanhar(DocumentoEditavel);
            var web = DocumentoEditavel.CoreWebView2;
            await MainWindow.AplicarTemaWebViewAsync(web, ActualTheme == ElementTheme.Dark);
            // Com o controlador InPrivate pronto, aplique o fundo também à superfície nativa.
            DocumentoEditavel.DefaultBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            await DicasWeb.InstalarAsync(web);
            // Gramática: o motor de regras vai embutido no aplicativo e entra na folha antes de ela carregar; nada sai do computador.
            using (var gramatica = new StreamReader(typeof(PaginaNovoDespacho).Assembly.GetManifestResourceStream("Pmvni.App.gramatica-despacho.js")!))
                await web.AddScriptToExecuteOnDocumentCreatedAsync(gramatica.ReadToEnd());
            // 6.3.0: o menu do navegador continua sem aparecer (Handled), mas o pedido chega aqui para a folha receber as sugestões do
            // corretor ortográfico da palavra clicada (itens "spellCheck") e mostrá-las no menu dela.
            web.Settings.AreDefaultContextMenusEnabled = true;
            web.ContextMenuRequested += async (_, e) =>
            {
                e.Handled = true;
                try
                {
                    if (!documentoPronto || DocumentoEditavel.Visibility != Visibility.Visible) return;
                    var alvo = e.ContextMenuTarget;
                    var rotulos = e.MenuItems
                        .Where(i => i.Kind == CoreWebView2ContextMenuItemKind.Command && i.IsEnabled && string.Equals(i.Name, "spellCheck", StringComparison.OrdinalIgnoreCase))
                        .Select(i => i.Label).ToArray();
                    var resposta = await OrtografiaDespacho.DoMenuAsync(versaoFolha, alvo.IsEditable, alvo.HasSelection,
                        alvo.HasSelection ? alvo.SelectionText : null, e.Location.X, e.Location.Y, rotulos);
                    if (resposta is not null && documentoPronto && versaoFolha == resposta.Versao &&
                        DocumentoEditavel.Visibility == Visibility.Visible)
                        web.PostWebMessageAsJson(JsonSerializer.Serialize(resposta, JsonFolha));
                }
                catch (Exception erro) when (erro is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException) { }
            };
            web.Settings.AreHostObjectsAllowed = false;
            web.NavigationStarting += (_, e) => { if (e.Uri != "about:blank" && e.Uri != UrlFolha) e.Cancel = true; };
            web.NewWindowRequested += (_, e) => e.Handled = true;
            // O Colar da faixa e do botão direito lê a área de transferência; a folha só carrega o HTML embutido no aplicativo.
            web.PermissionRequested += (_, e) =>
            {
                if (e.PermissionKind == CoreWebView2PermissionKind.ClipboardRead && e.Uri.StartsWith(OrigemFolha, StringComparison.OrdinalIgnoreCase))
                    e.State = CoreWebView2PermissionState.Allow;
            };
            web.WebMessageReceived += (_, e) => ReceberDocumento(e.WebMessageAsJson);
            // 7.2.13: a folha abre por um endereço https servido daqui. Com NavigateToString o documento é about:blank, que não é
            // contexto seguro: navigator.clipboard não existe e o Colar do menu só mostrava "Use Ctrl+V para colar".
            using var arquivo = MotorInterface.Html("despacho.html");
            using var copia = new MemoryStream();
            arquivo.CopyTo(copia);
            var folha = copia.ToArray();
            web.AddWebResourceRequestedFilter(OrigemFolha + "*", CoreWebView2WebResourceContext.All);
            web.WebResourceRequested += (_, e) => e.Response = e.Request.Uri == UrlFolha
                ? ambiente.CreateWebResourceResponse(new MemoryStream(folha, writable: false).AsRandomAccessStream(), 200, "OK", "Content-Type: text/html; charset=utf-8\nCache-Control: no-store")
                : ambiente.CreateWebResourceResponse(null, 404, "Not Found", "");
            web.Navigate(UrlFolha);
        }
        catch (Exception erro)
        {
            RegistroErros.Gravar("folha do despacho", erro);
            MostrarAviso(InfoBarSeverity.Error, "Não foi possível abrir a folha", MensagensDeErro.ParaUsuario(erro));
            documentoInicializando = false;
        }
    }

    internal void AplicarTemaDocumento()
    {
        if (DocumentoEditavel.CoreWebView2 is { } web)
            _ = MainWindow.AplicarTemaWebViewAsync(web, ActualTheme == ElementTheme.Dark);
    }

    bool atualizandoZoom;

    void AcomodarBarra(object sender, SizeChangedEventArgs e)
    {
        var estreita = e.NewSize.Width < 960;
        BarraRodape.RowSpacing = estreita ? 4 : 0;
        Grid.SetColumnSpan(GrupoZoom, estreita ? 3 : 1);
        Grid.SetRow(EstadoFolha, estreita ? 1 : 0);
        Grid.SetRow(EstadoCampo, estreita ? 1 : 0);
        Grid.SetColumn(EstadoCampo, estreita ? 0 : 1);
        Grid.SetColumnSpan(EstadoCampo, estreita ? 2 : 1);
    }

    void AcaoBarra(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string acao }) return;
        if (acao is "pendencia" or "contar") FocoWeb.Tentar(DocumentoEditavel);
        EnviarDocumento(new { tipo = "barra", versao = versaoFolha, acao });
    }

    internal void OcultarDocumento(bool trocarDespacho = false)
    {
        // Trocar de processo pode reutilizar o modelo. A conferência do mesmo despacho conserva o zoom.
        if (trocarDespacho) molduraEnviada = null;
        versaoFolha++;
        CancelarIaNaFolha();
        chaveAnterior = chaveRenomeada = null;
        BarraRodape.Visibility = Visibility.Collapsed;
        DocumentoEditavel.Visibility = Visibility.Collapsed;
        previa = [];
        layout = null;
    }

    void EnviarDocumento(object mensagem)
    {
        if (documentoPronto) DocumentoEditavel.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(mensagem, JsonFolha));
    }

    void AtualizarDocumento(bool apenasTitulo = false)
    {
        if (layout is not { } l || DocumentoEditavel.Visibility != Visibility.Visible) return;
        if (!ReferenceEquals(molduraEnviada, l))
        {
            molduraEnviada = l;
            EnviarDocumento(new { tipo = "modelo", l.LarguraPt, l.AlturaPt, l.TopoDoCorpoPt, l.MargemDireitaPt, l.MargemBaixoPt,
                PreenchimentoDocx.ReservaAssinaturaPt,
                l.MargemEsquerdaPt, l.Fonte, l.TamanhoPt, l.Linhas, l.Rodape, l.Inscricoes, imagens = l.Imagens.Select(i => new { i.Bytes, i.XPt, i.YPt,
                    i.LarguraPt, i.AlturaPt, i.CorteEsquerdo, i.CorteDireito, i.CorteTopo, i.CorteBaixo, i.RotacaoGraus,
                    mime = i.Bytes.AsSpan().StartsWith("<svg"u8) || i.Bytes.AsSpan().StartsWith("<?xml"u8) ? "image/svg+xml" :
                        i.Bytes.Length > 1 && i.Bytes[0] == 0xff ? "image/jpeg" : "image/png" }) });
        }
        var grupos = previa.Select(p => p.Grupo).OfType<string>().Distinct().Select(id => DescreverNaFolha?.Invoke(id))
            .OfType<GrupoDespacho>().Select(g => new { g.Id, g.Tipo, g.Visivel, g.Situacao,
                campos = g.Campos.Select(c => new { c.Chave, c.Rotulo, c.Valor }) });
        // Ao passar do título para a exigência, uma colagem já pode estar a caminho.
        // Sincronize a chave sem invalidar a versão ou reconstruir os outros campos.
        if (apenasTitulo && chaveAnterior is not null && chaveRenomeada is not null &&
            previa.FirstOrDefault(p => p.Chave == chaveRenomeada) is { Grupo: not null } titulo)
        {
            EnviarDocumento(new { tipo = "tituloConfirmado", versao = versaoFolha, chaveAnterior, chaveRenomeada,
                grupo = titulo.Grupo, grupos, marcador = titulo.Faltando is null ? null : titulo.Texto });
            chaveAnterior = chaveRenomeada = null;
            return;
        }
        // Mesma separação que o DOCX para os cinco modelos.
        FormatoParagrafo FormatoNaFolha(ParagrafoPrevia p) =>
            p.Estilo == EstiloPrevia.Data
                ? l.Formato(p.Modelo) with { AntesPt = PreenchimentoDocx.EspacoAntesDaDataPt, MantemComProximo = false }
                : l.Formato(p.Modelo);
        var paragrafos = previa.Select(p => new { p.Grupo, p.Oculto, estilo = p.Estilo.ToString(), formato = FormatoNaFolha(p),
            trechos = p.TrechosOuTexto.Select(t => new { t.Chave, t.Texto, t.Valor, t.Negrito, t.Faltando,
                // O fundamento é guardado numa linha só: a folha não aceita Enter nem quebras coladas nele.
                curto = t.Chave is { } c && (ConteudoDespacho.EmUmaLinha(c) || c is "cabecalho:data" or ConteudoDespacho.ChaveIntervencao
                    || c.EndsWith(":fundamento", StringComparison.Ordinal)),
                direto = t.Chave is { } campo && ConteudoDespacho.RedacaoNaFolha(campo),
                rotulo = t.Chave is { } chave ? GruposDespacho.NomeDoCampo(chave) : null,
                formatavel = t.Chave is { } k && ConteudoDespacho.AceitaFormatacao(k),
                rico = t.Rico is null ? null : TextoRicoJson.Escrever(t.Rico) }) });
        // Uma reconstrução troca os nós e os intervalos de seleção. Uma resposta antiga
        // nunca pode atingir a nova folha nem impedir o início de outra consulta.
        CancelarIaNaFolha();
        EnviarDocumento(new { tipo = "documento", versao = ++versaoFolha, grupos, paragrafos, exigenciasComBolinhas, chaveAnterior, chaveRenomeada });
        chaveAnterior = chaveRenomeada = null;
    }

    void EncerrarIaNaFolha()
    {
        iaNaFolha = null;
        EnviarDocumento(new { tipo = "fimIa", pedido = pedidoNaFolha });
        pedidoNaFolha = null;
        EstadoIaNaFolhaAlterado?.Invoke();
    }

    void CancelarIaNaFolha()
    {
        if (iaNaFolha is not { } cts) return;
        EncerrarIaNaFolha();
        cts.Cancel();
    }

    async void ReceberDocumento(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject m) return;
            string S(string nome) => m[nome]?.GetValue<string>() ?? "";
            var tipo = S("tipo");
            if (tipo == "pronto")
            {
                // Navegar cria uma nova superfície no Chromium. Aplique a transparência nela antes de montar as folhas.
                try
                {
                    await DocumentoEditavel.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setDefaultBackgroundColorOverride",
                        """{"color":{"r":0,"g":0,"b":0,"a":0}}""");
                }
                catch (Exception erro) { System.Diagnostics.Debug.WriteLine("[fundo do despacho] " + erro.Message); }
                documentoPronto = true;
                // Uma página recarregada (F5 com o foco na folha) perdeu o modelo: o papel e as margens vão de novo.
                molduraEnviada = null;
                AtualizarDocumento();
                return;
            }
            if (m["versao"]?.GetValue<int>() != versaoFolha || DocumentoEditavel.Visibility != Visibility.Visible)
            {
                if (tipo == "ia") EnviarDocumento(new { tipo = "fimIa", pedido = S("pedido") });
                return;
            }
            var grupo = S("grupo");
            var chave = S("chave");
            bool CampoValido() => previa.SelectMany(p => p.TrechosOuTexto).Any(t => t.Chave == chave)
                || DescreverNaFolha?.Invoke(grupo)?.Campos.Any(c => c.Chave == chave) == true;
            switch (tipo)
            {
                case "estadoBarra":
                    var zoom = m["zoom"]!.GetValue<int>();
                    var faltando = m["faltando"]!.GetValue<int>();
                    atualizandoZoom = true;
                    try { ControleZoom.Value = zoom; }
                    finally { atualizandoZoom = false; }
                    TextoZoom.Text = $"{zoom} %";
                    EstadoPagina.Content = S("pagina");
                    EstadoPalavras.Content = S("palavras");
                    Pendentes.Content = $"{faltando} a preencher";
                    Pendentes.Visibility = faltando > 0 ? Visibility.Visible : Visibility.Collapsed;
                    EstadoCampo.Text = S("campo");
                    BarraRodape.Visibility = Visibility.Visible;
                    break;
                case "editarFraseAprovacao" when grupo is "paragrafo:considerando_area" or "paragrafo:considerando_pedido"
                    && previa.FirstOrDefault(p => p.Grupo == grupo)?.TrechosOuTexto is { Count: 2 or 3 } partes
                    && partes[0].Chave is { } esquerda && partes[^1].Chave is { } direita
                    && TextoRicoJson.Ler(m["antes"]) is { } antes && TextoRicoJson.Ler(m["depois"]) is { } depois:
                    FraseEditada?.Invoke(grupo, m["incluir"]?.GetValue<bool>() != false,
                        [new(esquerda, antes.TextoPlano, antes), new(direita, depois.TextoPlano, depois)]);
                    AbrirGrupo(grupo, chave);
                    break;
                case "unirParagrafo" when GruposDespacho.IndiceDoBloco(grupo) is int indice
                    && previa.FirstOrDefault(p => p.Grupo == grupo && p.Modelo == indice) is { } bloco
                    && bloco.TrechosOuTexto.Any(t => t.Chave?.StartsWith("corpo:form", StringComparison.Ordinal) == true):
                    var inteiro = FormularioDespacho.UnirTrechos(bloco);
                    var destino = ConteudoDespacho.ChaveTexto(indice);
                    GrupoEditado?.Invoke([new(destino, inteiro.TextoPlano, inteiro)]);
                    AbrirGrupo(grupo, destino);
                    break;
                case "editar" when CampoValido() && TextoRicoJson.Ler(m["rico"]) is { } rico:
                    var totalAnterior = previa.Count;
                    recebendoDigitacao = true;
                    EdicaoContinua = m["continua"] is JsonValue continua && continua.TryGetValue<bool>(out var juntar) && juntar;
                    try { GrupoEditado?.Invoke([new(chave, rico.TextoPlano, ConteudoDespacho.AceitaFormatacao(chave) ? rico : null)]); }
                    finally { recebendoDigitacao = false; EdicaoContinua = false; }
                    // Durante a digitação só a prévia nativa é recomposta. Ela determina se
                    // um campo apagado é obrigatório, sem reconstruir a folha nem mover o cursor.
                    if (string.IsNullOrWhiteSpace(rico.TextoPlano) &&
                        previa.SelectMany(p => p.TrechosOuTexto).FirstOrDefault(t => t.Chave == chave && t.Faltando is not null) is { } marcador)
                        EnviarDocumento(new { tipo = "marcador", versao = versaoFolha, chave, texto = marcador.Texto });
                    if (chave.StartsWith("grupo:", StringComparison.Ordinal))
                    {
                        chaveAnterior = chave;
                        chaveRenomeada = "grupo:" + TextoEditado.Normalizar(rico.TextoPlano);
                        // Se o nome já existia, houve fusão dos grupos e a folha precisa ser recomposta.
                        if (m["confirmarTitulo"]?.GetValue<bool>() == true)
                            AtualizarDocumento(apenasTitulo: previa.Count == totalAnterior);
                    }
                    break;
                case "menuDespacho":
                    MenuDespachoPedido?.Invoke(new(m["x"]?.GetValue<double>() ?? 0, m["y"]?.GetValue<double>() ?? 0));
                    break;
                case "exigenciaSeguinte" when GruposDespacho.IdDaExigencia(grupo) is { } origem && chave == grupo + ":texto":
                    ExigenciaSeguinte?.Invoke(origem);
                    break;
                case "marcadorExigencias" when exigenciasComBolinhas.HasValue && m["bolinhas"] is JsonValue valor && valor.TryGetValue<bool>(out var bolinhas):
                    MarcadorExigenciasAlterado?.Invoke(bolinhas);
                    break;
                case "primeiraExigencia":
                    PrimeiraExigencia?.Invoke();
                    break;
                case "novaExigencia":
                    NovaExigencia?.Invoke();
                    break;
                case "instruirDocumento" when InstruirDocumento is { } instruir: await instruir(S("instrucao")); break;
                case "revisarDocumento" when RevisarDocumento is { } revisar:
                    if (S("acao") == "reescrever") await revisar(RevisaoDespacho.Reescrever);
                    else if (S("acao") == "revisar") await revisar(RevisaoDespacho.Revisar);
                    break;
                case "cancelarInstrucao": CancelarInstrucao?.Invoke(); break;
                case "atualizar": AtualizarDocumento(); break;
                case "visibilidade" when DescreverNaFolha?.Invoke(grupo) is { } g:
                    if (grupo == GruposDespacho.Cabecalho && g.Campos.Any(c => c.Chave == chave))
                        CampoCabecalhoVisibilidade?.Invoke(chave, m["incluir"]?.GetValue<bool>() == true, g.Campos);
                    else if (grupo != GruposDespacho.Cabecalho) GrupoVisibilidade?.Invoke(grupo, !g.Visivel);
                    break;
                case "mover" when GruposDespacho.IdDaExigencia(grupo) is { } id: ExigenciaMovida?.Invoke(id, m["delta"]?.GetValue<int>() == -1 ? -1 : 1); break;
                case "excluir" when GruposDespacho.IdDaExigencia(grupo) is { } excluida: ExigenciaExcluida?.Invoke(excluida); break;
                case "descartarRascunho": DescartarRascunhoPedido?.Invoke(); break;
                case "rascunhos": RascunhosPedidos?.Invoke(); break;
                case "restaurar" when CampoValido(): CampoRestaurado?.Invoke(chave); break;
                case "desfazer": DesfazerPedido?.Invoke(); break;
                case "refazer":
                    RefazerPedido?.Invoke();
                    // Uma edição nova invalida Refazer. Se o histórico não redesenhou
                    // a folha, sincronize a chave que contém o novo título do grupo.
                    if (chaveAnterior is not null) AtualizarDocumento();
                    break;
                case "cancelarIa": CancelarIaNaFolha(); break;
                case "ia":
                    var pedido = S("pedido");
                    if (iaNaFolha is not null || !CampoValido() || PedirAIaNoEditor is not { } pedir || TextoRicoJson.Ler(m["rico"]) is not { } original)
                    {
                        EnviarDocumento(new { tipo = "fimIa", pedido });
                        break;
                    }
                    using (var cts = new CancellationTokenSource())
                    {
                        var versao = versaoFolha;
                        iaNaFolha = cts;
                        pedidoNaFolha = pedido;
                        try
                        {
                            EstadoIaNaFolhaAlterado?.Invoke();
                            var instrucao = S("instrucao");
                            if (TextoRicoJson.Ler(m["contexto"]) is { } contexto)
                                instrucao += "\nAplicar somente à seleção. Devolver apenas o texto substituto. Campo completo para contexto: " + TextoRicoMarkdown.Escrever(contexto);
                            var resposta = IaAjusteTexto.LerMarkdown(await pedir(chave, instrucao, TextoRicoMarkdown.Escrever(original), cts.Token));
                            if (versao != versaoFolha || cts.IsCancellationRequested) return;
                            var revisado = resposta is null ? null : TextoRicoMarkdown.Ler(resposta, original);
                            if (revisado is null || !revisado.Paragrafos.SelectMany(p => p.TodosOsTrechos).Any(t => !string.IsNullOrWhiteSpace(t.Texto)))
                            {
                                MostrarAviso(InfoBarSeverity.Warning, "A IA não alterou o trecho", "A resposta não contém texto. A edição foi mantida.");
                                return;
                            }
                            if (ConteudoDespacho.EmUmaLinha(chave) && (revisado.Paragrafos.Count > 1 ||
                                revisado.Paragrafos[0] is { Tabela: not null } or { Lista: not ListaRica.Nenhuma }))
                                revisado = revisado.EmUmaLinha();
                            if (!ConteudoDespacho.AceitaFormatacao(chave))
                                revisado = TextoRico.DeTexto(revisado.TextoPlano.ReplaceLineEndings(" "));
                            EnviarDocumento(new { tipo = "resposta", chave, pedido, rico = TextoRicoJson.Escrever(revisado) });
                        }
                        catch (OperationCanceledException) { }
                        catch (Exception) when (cts.IsCancellationRequested) { }
                        finally { if (ReferenceEquals(iaNaFolha, cts)) EncerrarIaNaFolha(); }
                    }
                    break;
            }
        }
        catch (Exception erro)
        {
            RegistroErros.Gravar("edição do despacho", erro);
            MostrarAviso(InfoBarSeverity.Error, "Falha na edição do despacho", MensagensDeErro.ParaUsuario(erro));
        }
    }
}
