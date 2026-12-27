namespace Pmvni.App;

/// <summary>Atalhos de teclado do app (desenho §5.5): tecla canônica → id do comando. É o mesmo mapa para os
/// <c>KeyboardAccelerator</c>s da janela e para a mensagem <c>atalho</c> da página (as 22 teclas que <c>edicao.ts</c> repassa; Ctrl+1 … Ctrl+5 levam aos módulos do trilho).
/// Nomes canônicos: modificadores na ordem Ctrl, Alt, Shift; letras maiúsculas; <c>Plus</c>/<c>Minus</c>; teclas pelo nome do
/// <c>KeyboardEvent.key</c> (<c>ArrowUp</c>, <c>Delete</c>, <c>F2</c>).</summary>
public static class Atalhos
{
    public static IReadOnlyDictionary<string, string> Mapa { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Ctrl+O"] = ComandosApp.ArquivoAbrir,
        ["Ctrl+I"] = ComandosApp.ArquivoImportar,
        ["Ctrl+S"] = ComandosApp.ArquivoSalvar,
        ["Ctrl+Shift+S"] = ComandosApp.ArquivoSalvarComo,
        ["Ctrl+E"] = ComandosApp.ArquivoExportarPdf,
        ["Ctrl+P"] = ComandosApp.ArquivoImprimir,
        ["Ctrl+Z"] = ComandosApp.EditarDesfazer,
        ["Ctrl+Y"] = ComandosApp.EditarRefazer,
        ["Ctrl+F"] = ComandosApp.PesquisaFocar,
        ["Alt+ArrowUp"] = ComandosApp.InicioItemAnterior,
        ["Alt+ArrowDown"] = ComandosApp.InicioItemProximo,
        ["Delete"] = ComandosApp.InicioExcluirRestaurar,
        ["F2"] = ComandosApp.InicioEditarTexto,
        ["F6"] = ComandosApp.JanelaRegioes,
        ["Ctrl+0"] = ComandosApp.ExibirLargura,
        ["Ctrl+Plus"] = ComandosApp.ExibirMais,
        ["Ctrl+Minus"] = ComandosApp.ExibirMenos,
        ["Ctrl+1"] = ComandosApp.ModuloRelatorios,
        ["Ctrl+2"] = ComandosApp.ModuloDespachos,
        ["Ctrl+3"] = ComandosApp.ModuloProcessos,
        ["Ctrl+4"] = ComandosApp.ModuloLegislacao,
        ["Ctrl+5"] = ComandosApp.ModuloAjustes,
    };

    /// <summary>Os atalhos do leitor da Legislação (desenho §11.4): exatamente as 16 teclas que <c>leitor.ts</c> repassa ao host (as do leitor e Ctrl+1 … Ctrl+5 do trilho).</summary>
    public static IReadOnlyDictionary<string, string> MapaLegislacao { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Ctrl+F"] = ComandosApp.PesquisaFocar,
        ["Ctrl+C"] = ComandosApp.LegislacaoCopiar,
        ["Ctrl+Shift+C"] = ComandosApp.LegislacaoCopiarCitacao,
        ["Ctrl+Plus"] = ComandosApp.LegislacaoZoomMais,
        ["Ctrl+Minus"] = ComandosApp.LegislacaoZoomMenos,
        ["Ctrl+0"] = ComandosApp.LegislacaoAjustarLargura,
        ["Alt+ArrowUp"] = ComandosApp.LegislacaoPaginaAnterior,
        ["Alt+ArrowDown"] = ComandosApp.LegislacaoPaginaProxima,
        ["F3"] = ComandosApp.LegislacaoOcorrenciaProxima,
        ["Shift+F3"] = ComandosApp.LegislacaoOcorrenciaAnterior,
        ["Ctrl+P"] = ComandosApp.ArquivoImprimir,
        ["Ctrl+1"] = ComandosApp.ModuloRelatorios,
        ["Ctrl+2"] = ComandosApp.ModuloDespachos,
        ["Ctrl+3"] = ComandosApp.ModuloProcessos,
        ["Ctrl+4"] = ComandosApp.ModuloLegislacao,
        ["Ctrl+5"] = ComandosApp.ModuloAjustes,
    };

    /// <summary>Imóveis: o <see cref="Mapa"/>, com Ctrl+P no Imprimir do relatório do imóvel (<see cref="ComandosApp.ImoveisImprimir"/>) e
    /// Ctrl+E no Salvar PDF… dele (<see cref="ComandosApp.ImoveisSalvarPdf"/>; 2026-11-28, UI-10: antes exportava o relatório escondido).</summary>
    public static IReadOnlyDictionary<string, string> MapaImoveis { get; } =
        Mapa.ToDictionary(p => p.Key, p => p.Value switch
        {
            ComandosApp.ArquivoImprimir => ComandosApp.ImoveisImprimir,
            ComandosApp.ArquivoExportarPdf => ComandosApp.ImoveisSalvarPdf,
            _ => p.Value,
        }, StringComparer.Ordinal);

    // Nas faixas com teclas próprias, só a pesquisa geral e a navegação vêm do mapa de Relatórios.
    // Ctrl+F dentro da página PDF continua sendo tratado pela própria página.
    static IEnumerable<KeyValuePair<string, string>> Navegacao() => Mapa.Where(p =>
        p.Value.StartsWith("modulo.", StringComparison.Ordinal) || p.Value == ComandosApp.PesquisaFocar);

    // No formulário e no monitor o arquivo anterior pode continuar aberto, mas suas folhas estão ocultas.
    static readonly Dictionary<string, string> MapaDaAnalise = new(Navegacao(), StringComparer.Ordinal);

    static readonly Dictionary<string, string> MapaProcessos = new(Navegacao(), StringComparer.Ordinal)
    {
        ["Ctrl+O"] = ComandosApp.ProcessosAbrirArquivo,
        ["Ctrl+I"] = ComandosApp.ProcessosImportarAnalise,
        ["Ctrl+P"] = ComandosApp.ArquivoImprimir,
    };

    static readonly Dictionary<string, string> MapaProcessosRelatorio = new(MapaProcessos, StringComparer.Ordinal)
    {
        ["Ctrl+O"] = ComandosApp.ProcessosAbrirRelatorio,
    };

    // A tecla, o Enter e o duplo clique abrem a mesma entrada. Análises e pacotes ficam no Editor.
    internal static string AbrirEntrada(TipoLinhaDetalhe? tipo) => tipo is TipoLinhaDetalhe.Relatorio or TipoLinhaDetalhe.Analise
        ? ComandosApp.ProcessosAbrirRelatorio : ComandosApp.ProcessosAbrirArquivo;

    static readonly Dictionary<string, string> MapaDespachos = new(Navegacao(), StringComparer.Ordinal)
    {
        ["Ctrl+O"] = ComandosApp.DespachosAbrir,
        ["Ctrl+P"] = ComandosApp.ArquivoImprimir,
    };

    static readonly Dictionary<string, string> MapaPdf = new(Navegacao(), StringComparer.Ordinal)
    {
        ["Ctrl+O"] = ComandosApp.PdfAbrir,
        ["F11"] = CatalogoPdf.Acoes.Single(p => p.Value.Nome == "Tela cheia").Key,
    };

    static readonly Dictionary<string, string> MapaCad = new(Navegacao(), StringComparer.Ordinal)
    {
        ["Ctrl+O"] = ComandosApp.CadAbrir,
        ["Ctrl+Shift+S"] = ComandosApp.CadSalvar,
        // CAD › Editar (2026-12-11): com o foco no desenho, a página trata as teclas (cad-edicao.js); aqui, com o foco na faixa.
        ["Ctrl+Z"] = ComandosApp.CadEditarDesfazer,
        ["Ctrl+Y"] = ComandosApp.CadEditarRefazer,
        ["Delete"] = ComandosApp.CadEditarExcluir,
        ["F3"] = ComandosApp.CadEditarEncaixe,
        ["F8"] = ComandosApp.CadEditarOrtogonal,
    };

    // A janela marca como tratada toda tecla que retorna um comando. Remover aqui os que seriam
    // descartados mais tarde, para não tomar Delete, Ctrl+Z, F6 etc. dos controles de outros módulos.
    static IReadOnlyDictionary<string, string> CriarMapa(Modulo m) => m switch
    {
        Modulo.Relatorios => Mapa,
        Modulo.Legislacao => MapaLegislacao,
        Modulo.Despachos => MapaDespachos,
        Modulo.Processos => MapaProcessos,
        Modulo.Pdf => MapaPdf,
        Modulo.Cad => MapaCad,
        _ => (m == Modulo.Imoveis ? MapaImoveis : Mapa)
            .Where(p => !ComandosApp.SoNoModuloRelatorios(p.Value)
                && (p.Value != ComandosApp.ArquivoImprimir || ComandosImpressao.Modulos.Contains(m)))
            .ToDictionary(StringComparer.Ordinal),
    };

    static readonly Dictionary<Modulo, IReadOnlyDictionary<string, string>> Mapas =
        Enum.GetValues<Modulo>().ToDictionary(m => m, CriarMapa);

    // Cada tecla é registrada uma única vez e resolvida no mapa do módulo visível.
    internal static IEnumerable<string> TeclasDaJanela =>
        Mapas.Values.SelectMany(m => m.Keys).Append("Ctrl+K").Distinct(StringComparer.Ordinal);

    /// <summary>Atalhos aceitos pela janela no módulo visível.</summary>
    public static IReadOnlyDictionary<string, string> MapaDe(Modulo m, bool novoRelatorioAberto = false,
        TipoLinhaDetalhe? entrada = null) => m switch
    {
        Modulo.Relatorios when novoRelatorioAberto => MapaDaAnalise,
        Modulo.Processos when AbrirEntrada(entrada) == ComandosApp.ProcessosAbrirRelatorio => MapaProcessosRelatorio,
        _ => Mapas[m],
    };

    /// <summary>O comando da tecla no módulo <paramref name="m"/>, ou null.</summary>
    public static string? Comando(string tecla, Modulo m, bool novoRelatorioAberto = false, TipoLinhaDetalhe? entrada = null) =>
        MapaDe(m, novoRelatorioAberto, entrada).TryGetValue(tecla == "Ctrl+K" ? "Ctrl+F" : tecla, out var id) ? id : null;

    static readonly Dictionary<Modulo, Dictionary<string, string>> PorComando =
        Mapas.ToDictionary(m => m.Key, m => m.Value.ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal));

    /// <summary>O comando da tecla canônica, ou null se ela não é atalho do app.</summary>
    public static string? Comando(string tecla) => Mapa.TryGetValue(tecla == "Ctrl+K" ? "Ctrl+F" : tecla, out var id) ? id : null;

    /// <summary>A tecla canônica do comando (para dicas e para a lista de atalhos), ou null se ele não tem atalho.</summary>
    public static string? Tecla(string id) => Tecla(id, Modulo.Relatorios);

    /// <summary>A tecla do comando no módulo (para dicas e para a lista de atalhos), ou null.</summary>
    public static string? Tecla(string id, Modulo m) =>
        PorComando[m].GetValueOrDefault(id);

    /// <summary>A tecla como o usuário lê: "Ctrl++", "Alt+↑", "Del".</summary>
    public static string Legivel(string tecla) => tecla
        .Replace("Plus", "+", StringComparison.Ordinal).Replace("Minus", "−", StringComparison.Ordinal)
        .Replace("ArrowUp", "↑", StringComparison.Ordinal).Replace("ArrowDown", "↓", StringComparison.Ordinal)
        .Replace("Delete", "Del", StringComparison.Ordinal);
}
