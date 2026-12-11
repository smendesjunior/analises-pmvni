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
    internal event Action<IReadOnlyList<EdicaoDeCampo>>? GrupoEditado;
    internal event Action<string, bool>? GrupoVisibilidade;
    internal event Action<string, bool, IReadOnlyList<CampoGrupo>>? CampoCabecalhoVisibilidade;
    internal event Action<string>? CampoRestaurado;
    internal event Action<string, int>? ExigenciaMovida;
    internal event Action? DesfazerPedido, RefazerPedido;
    internal Func<string, string, string, CancellationToken, Task<string>>? PedirAIaNoEditor { get; set; }
    internal Func<string, Task>? InstruirDocumento { get; set; }
    internal event Action<Windows.Foundation.Point>? MenuDespachoPedido;
    internal event Action? PrimeiraExigencia, NovaExigencia;
    /// <summary>A edição em curso continua a digitação anterior no mesmo campo: entra no mesmo passo do Desfazer.</summary>
    internal bool EdicaoContinua { get; private set; }
    internal event Action<string>? ExigenciaSeguinte, ExigenciaExcluida;
    internal event Action? DescartarRascunhoPedido;
    internal void EstadoInstrucao(bool ocupado, bool limpar = false) =>
        EnviarDocumento(new { tipo = "estadoInstrucao", ocupado, limpar });
    internal bool GrupoAguardandoIa => iaNaFolha is not null;
    internal void AbrirGrupo(string grupo, string? chave) => EnviarDocumento(new { tipo = "focar", grupo, chave });
    internal void MostrarPrevia(IReadOnlyList<ParagrafoPrevia> paragrafos, LayoutDespacho? modelo)
    {
        previa = paragrafos;
        layout = modelo;
        if (modelo is not null && paragrafos.Count > 0) ExibirDocumento();
        else OcultarDocumento();
    }

    internal async Task ConcluirDigitacaoAsync()
    {
        if (!documentoPronto || DocumentoEditavel.Visibility != Visibility.Visible) return;
        var json = await DocumentoEditavel.ExecuteScriptAsync("JSON.stringify(retirarRenomeacao())");
        if (JsonSerializer.Deserialize<string>(json) is { } mensagem) ReceberDocumento(mensagem);
    }

    internal IReadOnlyList<ParagrafoPrevia> ParagrafosNaFolha => previa;
    internal Func<string, GrupoDespacho?>? DescreverNaFolha { get; set; }
    bool documentoInicializando, documentoPronto, recebendoDigitacao;
    int versaoFolha;
    LayoutDespacho? molduraEnviada;
    CancellationTokenSource? iaNaFolha;
    static readonly JsonSerializerOptions JsonFolha = new(JsonSerializerDefaults.Web);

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
            var web = DocumentoEditavel.CoreWebView2;
            // 6.3.0: o menu do navegador continua sem aparecer (Handled), mas o pedido chega aqui para a folha receber as sugestões do
            // corretor ortográfico da palavra clicada (itens "spellCheck") e mostrá-las no menu dela.
            web.Settings.AreDefaultContextMenusEnabled = true;
            web.ContextMenuRequested += (_, e) =>
            {
                e.Handled = true;
                try
                {
                    var sugestoes = e.MenuItems
                        .Where(i => i.Kind == CoreWebView2ContextMenuItemKind.Command && i.IsEnabled && string.Equals(i.Name, "spellCheck", StringComparison.OrdinalIgnoreCase))
                        .Select(i => (i.Label ?? "").Replace("&", "").Trim())
                        .Where(t => t.Length is > 0 and <= 40 && !t.Contains('…') && !t.Contains("...") && t.Split(' ').Length <= 3
                            && !System.Text.RegularExpressions.Regex.IsMatch(t, "dicion|dictionary|ortogr|spell|idioma|language", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        .Distinct().Take(6).ToList();
                    if (sugestoes.Count > 0 && documentoPronto)
                        web.PostWebMessageAsJson(JsonSerializer.Serialize(new { tipo = "sugestoes", itens = sugestoes }, JsonFolha));
                }
                catch (Exception erro) when (erro is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException) { }
            };
            web.Settings.AreHostObjectsAllowed = false;
            web.NavigationStarting += (_, e) => { if (e.Uri != "about:blank" && !e.Uri.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase)) e.Cancel = true; };
            web.NewWindowRequested += (_, e) => e.Handled = true;
            // O botão Colar da faixa lê a área de transferência; a folha só carrega o HTML embutido no aplicativo.
            web.PermissionRequested += (_, e) => { if (e.PermissionKind == CoreWebView2PermissionKind.ClipboardRead) e.State = CoreWebView2PermissionState.Allow; };
            web.WebMessageReceived += (_, e) => ReceberDocumento(e.WebMessageAsJson);
            using var arquivo = typeof(PaginaNovoDespacho).Assembly.GetManifestResourceStream("Pmvni.App.despacho.html")!;
            using var leitor = new StreamReader(arquivo);
            DocumentoEditavel.NavigateToString(leitor.ReadToEnd());
        }
        catch (Exception erro)
        {
            RegistroErros.Gravar("folha do despacho", erro);
            MostrarAviso(InfoBarSeverity.Error, "Não foi possível abrir a folha", MensagensDeErro.ParaUsuario(erro));
            documentoInicializando = false;
        }
    }

    void OcultarDocumento()
    {
        versaoFolha++;
        iaNaFolha?.Cancel();
        DocumentoEditavel.Visibility = Visibility.Collapsed;
        previa = [];
        layout = null;
    }

    void EnviarDocumento(object mensagem)
    {
        if (documentoPronto) DocumentoEditavel.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(mensagem, JsonFolha));
    }

    void AtualizarDocumento()
    {
        if (layout is not { } l || DocumentoEditavel.Visibility != Visibility.Visible) return;
        if (!ReferenceEquals(molduraEnviada, l))
        {
            molduraEnviada = l;
            EnviarDocumento(new { tipo = "modelo", l.LarguraPt, l.AlturaPt, l.TopoDoCorpoPt, l.MargemDireitaPt, l.MargemBaixoPt,
                l.MargemEsquerdaPt, l.Fonte, l.TamanhoPt, l.Linhas, l.Rodape, imagens = l.Imagens.Select(i => new { i.Bytes, i.XPt, i.YPt,
                    i.LarguraPt, i.AlturaPt, i.CorteEsquerdo, i.CorteDireito, i.CorteTopo, i.CorteBaixo,
                    mime = i.Bytes.AsSpan().StartsWith("<svg"u8) || i.Bytes.AsSpan().StartsWith("<?xml"u8) ? "image/svg+xml" :
                        i.Bytes.Length > 1 && i.Bytes[0] == 0xff ? "image/jpeg" : "image/png" }) });
        }
        var grupos = previa.Select(p => p.Grupo).OfType<string>().Distinct().Select(id => DescreverNaFolha?.Invoke(id))
            .OfType<GrupoDespacho>().Select(g => new { g.Id, g.Tipo, g.Visivel, g.Situacao,
                campos = g.Campos.Select(c => new { c.Chave, c.Rotulo, c.Valor }) });
        var paragrafos = previa.Select(p => new { p.Grupo, p.Oculto, estilo = p.Estilo.ToString(), formato = l.Formato(p.Modelo),
            trechos = p.TrechosOuTexto.Select(t => new { t.Chave, t.Texto, t.Valor, t.Negrito, t.Faltando,
                curto = t.Chave is { } c && (ConteudoDespacho.EmUmaLinha(c) || c is "cabecalho:data" or ConteudoDespacho.ChaveIntervencao),
                direto = t.Chave is { } campo && ConteudoDespacho.RedacaoNaFolha(campo),
                rotulo = t.Chave is { } chave ? GruposDespacho.NomeDoCampo(chave) : null,
                formatavel = t.Chave is { } k && ConteudoDespacho.AceitaFormatacao(k),
                rico = t.Rico is null ? null : TextoRicoJson.Escrever(t.Rico) }) });
        EnviarDocumento(new { tipo = "documento", versao = ++versaoFolha, grupos, paragrafos });
    }

    async void ReceberDocumento(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject m) return;
            string S(string nome) => m[nome]?.GetValue<string>() ?? "";
            var tipo = S("tipo");
            if (tipo == "pronto") { documentoPronto = true; AtualizarDocumento(); return; }
            if (m["versao"]?.GetValue<int>() != versaoFolha || DocumentoEditavel.Visibility != Visibility.Visible) return;
            var grupo = S("grupo");
            var chave = S("chave");
            bool CampoValido() => previa.SelectMany(p => p.TrechosOuTexto).Any(t => t.Chave == chave)
                || DescreverNaFolha?.Invoke(grupo)?.Campos.Any(c => c.Chave == chave) == true;
            switch (tipo)
            {
                case "editar" when CampoValido() && TextoRicoJson.Ler(m["rico"]) is { } rico:
                    recebendoDigitacao = true;
                    EdicaoContinua = m["continua"] is JsonValue continua && continua.TryGetValue<bool>(out var juntar) && juntar;
                    try { GrupoEditado?.Invoke([new(chave, rico.TextoPlano, ConteudoDespacho.AceitaFormatacao(chave) ? rico : null)]); }
                    finally { recebendoDigitacao = false; EdicaoContinua = false; }
                    break;
                case "menuDespacho":
                    MenuDespachoPedido?.Invoke(new(m["x"]?.GetValue<double>() ?? 0, m["y"]?.GetValue<double>() ?? 0));
                    break;
                case "exigenciaSeguinte" when GruposDespacho.IdDaExigencia(grupo) is { } origem && chave == grupo + ":texto":
                    ExigenciaSeguinte?.Invoke(origem);
                    break;
                case "primeiraExigencia":
                    PrimeiraExigencia?.Invoke();
                    break;
                case "novaExigencia":
                    NovaExigencia?.Invoke();
                    break;
                case "instruirDocumento" when InstruirDocumento is { } instruir: await instruir(S("instrucao")); break;
                case "atualizar": AtualizarDocumento(); break;
                case "visibilidade" when DescreverNaFolha?.Invoke(grupo) is { } g:
                    if (grupo == GruposDespacho.Cabecalho && g.Campos.Any(c => c.Chave == chave))
                        CampoCabecalhoVisibilidade?.Invoke(chave, m["incluir"]?.GetValue<bool>() == true, g.Campos);
                    else if (grupo != GruposDespacho.Cabecalho) GrupoVisibilidade?.Invoke(grupo, !g.Visivel);
                    break;
                case "mover" when GruposDespacho.IdDaExigencia(grupo) is { } id: ExigenciaMovida?.Invoke(id, m["delta"]?.GetValue<int>() == -1 ? -1 : 1); break;
                case "excluir" when GruposDespacho.IdDaExigencia(grupo) is { } excluida: ExigenciaExcluida?.Invoke(excluida); break;
                case "descartarRascunho": DescartarRascunhoPedido?.Invoke(); break;
                case "restaurar" when CampoValido(): CampoRestaurado?.Invoke(chave); break;
                case "desfazer": DesfazerPedido?.Invoke(); break;
                case "refazer": RefazerPedido?.Invoke(); break;
                case "cancelarIa": iaNaFolha?.Cancel(); break;
                case "ia" when CampoValido() && PedirAIaNoEditor is { } pedir && TextoRicoJson.Ler(m["rico"]) is { } original:
                    if (iaNaFolha is not null) break;
                    using (var cts = new CancellationTokenSource())
                    {
                        var versao = versaoFolha;
                        iaNaFolha = cts;
                        try
                        {
                            var instrucao = S("instrucao");
                            if (TextoRicoJson.Ler(m["contexto"]) is { } contexto)
                                instrucao += "\nAplicar somente à seleção. Devolver apenas o texto substituto. Campo completo para contexto: " + TextoRicoMarkdown.Escrever(contexto);
                            var resposta = IaAjusteTexto.LerMarkdown(await pedir(chave, instrucao, TextoRicoMarkdown.Escrever(original), cts.Token));
                            if (resposta is null) throw new InvalidOperationException("A IA não devolveu texto para a seleção.");
                            if (versao == versaoFolha && !cts.IsCancellationRequested)
                                EnviarDocumento(new { tipo = "resposta", chave, pedido = S("pedido"), rico = TextoRicoJson.Escrever(TextoRicoMarkdown.Ler(resposta, original)) });
                        }
                        catch (OperationCanceledException) { }
                        finally { iaNaFolha = null; EnviarDocumento(new { tipo = "fimIa" }); }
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
