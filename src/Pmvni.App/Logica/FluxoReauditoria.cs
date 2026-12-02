using Pmvni.Agentes;

namespace Pmvni.App;

/// <summary>2026-11-29 (Reauditar) e 2026-11-30 (Refazer as vistas): os textos e as escolhas da janela de escolha (faixa Revisão, janela do item
/// e janela da vista do diagrama), sem tela (testável). A escolha vale só para essa execução: nada vai para os Ajustes. O resultado entra no
/// relatório aberto como alteração com histórico, sem desfazer as edições do analista.</summary>
public static class FluxoReauditoria
{
    public const string Titulo = "Reauditar";
    public const string TituloItem = "Reauditar este item";
    public const string TituloVistas = "Refazer as vistas";
    public const string SemExecucao = "Este relatório não veio de uma análise com IA cuja pasta ainda está neste computador. "
        + "A IA refaz a etapa a partir dos registros dessa análise.";
    public const string SemVistas = "Este relatório não tem as vistas de implantação e volumetria no Diagrama dos índices.";
    public const string SufixoMaisNovo = " · mais novo";

    // ---------- 2026-12-02: Reauditar com instrução (janela das tabelas) ----------
    public const string TituloInstrucao = "Reauditar com instrução";
    public const string DicaInstrucao = "A IA reaudita o relatório inteiro seguindo o que você escrever (por exemplo, refazer as contas com outra zona). "
        + "O resultado entra nos itens e nas tabelas como alteração com histórico; o que você editou fica como está.";
    public const string RotuloInstrucao = "O que a IA deve fazer";
    public const string ExemploInstrucao = "Ex.: Corrija os cálculos usando a zona ZR2 como base, porque a zona indicada no projeto está errada.";
    public const string ExplicacaoInstrucao = "A IA lê o seu pedido, refaz o que ele exigir nos itens e nas tabelas (índices urbanísticos, iluminação e ventilação "
        + "e chamadas do diagrama) e depois audita o relatório inteiro. O que mudar por causa do pedido fica anotado no \"conferir\" do item.";
    public const string NotaInstrucao = "A escolha vale só para esta execução (os Ajustes não mudam). Ao terminar, o resultado entra neste relatório como "
        + "alteração com histórico (um Desfazer volta tudo); o que você já editou fica como está. A zona do cabeçalho da tabela dos índices não muda por aqui.";
    public const string IniciadaInstrucao = "A reauditoria com a sua instrução começou. Acompanhe pela análise em andamento no título; ao terminar, o resultado entra neste relatório.";

    /// <summary>A instrução que serve: sem espaços nas pontas; null se vazia.</summary>
    public static string? Instrucao(string? texto) => string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();

    public static string TituloDa(EtapaRefeita etapa, int itens) =>
        etapa == EtapaRefeita.Vistas ? TituloVistas : itens == 0 ? Titulo : TituloItem;

    /// <summary>O rótulo dos seletores (o agente cujo modelo se escolhe).</summary>
    public static string Agente(EtapaRefeita etapa) => etapa == EtapaRefeita.Vistas ? "Agente gráfico" : "Auditoria final";

    public static string Nota(EtapaRefeita etapa) =>
        (etapa == EtapaRefeita.Vistas ? "Só as vistas são refeitas: a análise dos 15 grupos e a auditoria são mantidas. "
            : "Só a auditoria final é refeita: a análise dos 15 grupos é mantida. ")
        + "A escolha vale só para esta execução (os Ajustes não mudam). Ao terminar, o resultado entra neste relatório como alteração com "
        + "histórico (um Desfazer volta tudo); o que você já editou fica como está.";

    public static string Explicacao(int itens, string? item = null) => itens switch
    {
        0 => "A IA confere de novo todos os itens do relatório, em lotes, com as 28 seções e os oito controles da seção 28.",
        1 => "A IA confere de novo " + (item is null ? "este item" : "o item " + item) + " e o que dele depende no grupo; a auditoria dos demais itens fica como está.",
        _ => $"A IA confere de novo {itens} itens e o que deles depende; a auditoria dos demais itens fica como está.",
    };

    public static string Explicacao(EtapaRefeita etapa, int itens, string? item = null) => etapa == EtapaRefeita.Vistas
        ? "O agente gráfico desenha de novo as vistas de implantação e volumetria do Diagrama dos índices, a partir das pranchas. Só as imagens das vistas mudam neste relatório."
        : Explicacao(itens, item);

    public static string Iniciada(EtapaRefeita etapa, int itens) =>
        (etapa == EtapaRefeita.Vistas ? "As vistas estão sendo refeitas." : itens == 0 ? "A reauditoria do relatório começou." : "A reauditoria do item começou.")
        + " Acompanhe pela análise em andamento no título; ao terminar, o resultado entra neste relatório.";

    /// <summary>O aviso ao aplicar: o que mudou e o que ficou como o analista deixou.</summary>
    public static string Aplicado(EtapaRefeita etapa, int alterados, IReadOnlyList<string> preservados, int semCorrespondencia, int vistas = 0)
    {
        var texto = etapa == EtapaRefeita.Vistas
            ? vistas switch { 0 => "A IA não entregou vista nova; o relatório ficou como estava.", 1 => "1 vista refeita entrou no relatório.", _ => $"{vistas} vistas refeitas entraram no relatório." }
            : alterados switch { 0 => "A reauditoria não mudou nenhum item.", 1 => "A reauditoria mudou 1 item.", _ => $"A reauditoria mudou {alterados} itens." };
        if (preservados.Count > 0)
            texto += " Ficaram como você editou: " + string.Join(", ", preservados.Take(6)) + (preservados.Count > 6 ? $" e mais {preservados.Count - 6}" : "") + ".";
        if (semCorrespondencia > 0)
            texto += $" {semCorrespondencia} item(ns) da IA não têm correspondente neste relatório e não entraram.";
        return texto + (alterados > 0 || vistas > 0 ? " Desfazer volta tudo." : "");
    }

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

    /// <summary>O perfil já marcado ao abrir a janela: o do plugin (o mais novo da mesma família, se o Codex não tem aquele), com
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
