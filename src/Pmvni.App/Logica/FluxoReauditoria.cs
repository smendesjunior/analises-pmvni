using Pmvni.Agentes;

namespace Pmvni.App;

/// <summary>2026-11-29 (Reauditar): os textos e as escolhas da janela "Reauditar" (faixa Revisão e janela do item), sem tela (testável).
/// A escolha vale só para a reauditoria: nada vai para os Ajustes.</summary>
public static class FluxoReauditoria
{
    public const string Titulo = "Reauditar";
    public const string TituloItem = "Reauditar este item";
    public const string SemExecucao = "Este relatório não veio de uma análise com IA cuja pasta ainda está neste computador. "
        + "A reauditoria refaz só a auditoria final, a partir dos registros dessa análise.";
    public const string Nota = "Só a auditoria final é refeita: a análise dos 15 grupos é mantida. A escolha vale só para esta reauditoria "
        + "(os Ajustes não mudam). Ao terminar, o relatório reauditado é salvo como um novo arquivo na etapa e abre no lugar deste; "
        + "edições feitas neste relatório depois de pedir a reauditoria ficam só no arquivo atual.";
    public const string SufixoMaisNovo = " · mais novo";

    public static string Explicacao(int itens, string? item = null) => itens switch
    {
        0 => "A IA confere de novo todos os itens do relatório, as 28 seções e os oito controles da seção 28.",
        1 => "A IA confere de novo " + (item is null ? "este item" : "o item " + item) + " e o que dele depende no grupo; a auditoria dos demais itens fica como está.",
        _ => $"A IA confere de novo {itens} itens e o que deles depende; a auditoria dos demais itens fica como está.",
    };

    public static string Iniciada(int itens) =>
        (itens == 0 ? "A reauditoria do relatório começou." : "A reauditoria do item começou.")
        + " Acompanhe pela análise em andamento no título; ao terminar, o relatório reauditado abre aqui.";

    /// <summary>Os modelos que a janela oferece: no Claude, só os <c>claude-*</c>; no ChatGPT, os do Codex instalado com o Terra e o Sol mais
    /// novos primeiro, marcados "· mais novo".</summary>
    public static IReadOnlyList<ModeloIa> Modelos(Provedor provedor, IReadOnlyList<ModeloIa> catalogo)
    {
        ArgumentNullException.ThrowIfNull(catalogo);
        if (provedor == Provedor.Claude)
            return catalogo.Where(m => m.Id.StartsWith("claude-", StringComparison.Ordinal)).ToList();
        var ids = catalogo.Select(m => m.Id).ToList();
        var destaques = new[] { "terra", "sol" }.Select(f => ModelosInstalados.MaisNovo(ids, f)).OfType<string>().ToList();
        return destaques.Select(id => catalogo.First(m => m.Id == id)).Select(m => m with { Nome = m.Nome + SufixoMaisNovo })
            .Concat(catalogo.Where(m => !destaques.Contains(m.Id))).ToList();
    }

    /// <summary>O perfil já marcado ao abrir a janela: o da auditoria no plugin (o mais novo da mesma família, se o Codex não tem aquele), com
    /// um nível que o modelo aceita; sem perfil no plugin, o primeiro modelo da lista no nível padrão dele.</summary>
    public static (string Modelo, string Esforco)? Padrao(IReadOnlyList<ModeloIa> modelos, string? modeloDoPlugin, string? esforcoDoPlugin)
    {
        ArgumentNullException.ThrowIfNull(modelos);
        if (modelos.Count == 0) return modeloDoPlugin is null ? null : (modeloDoPlugin, esforcoDoPlugin ?? "medium");
        var ids = modelos.Select(m => m.Id).ToList();
        var id = modeloDoPlugin is not null && ids.Contains(modeloDoPlugin) ? modeloDoPlugin
            : modeloDoPlugin is not null && ModelosInstalados.FamiliaDe(modeloDoPlugin) is { } f && ModelosInstalados.MaisNovo(ids, f) is { } novo ? novo
            : ids[0];
        var modelo = modelos.First(m => m.Id == id);
        var niveis = modelo.Niveis.Count > 0 ? modelo.Niveis : CatalogoIa.NiveisPadrao;
        var nivel = esforcoDoPlugin is not null && niveis.Contains(esforcoDoPlugin) ? esforcoDoPlugin
            : modelo.NivelPadrao is { } n && niveis.Contains(n) ? n : niveis.Contains("medium") ? "medium" : niveis[0];
        return (id, nivel);
    }
}
