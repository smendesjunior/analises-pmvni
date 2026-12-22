namespace Pmvni.Agentes;

/// <summary>Os textos que acompanham a análise. <see cref="TratamentoDoProcesso"/> vai na entrada que o Editor entrega ao plugin (analise-chatgpt ou
/// analise-claude). <see cref="PrimeiraLinha"/> e <see cref="CabecalhoDiretrizes"/> ficam só para ler o <c>pedido.md</c> de registros antigos.</summary>
public static class PedidoAgente
{
    /// <summary>A primeira linha do pedido que o Editor 2.2 mandava à sessão controladora do Codex (registros antigos começam com ela).</summary>
    public const string PrimeiraLinha =
        "Use $analise para analisar o processo PMVNI desta pasta, com as 28 seções, as referências do índice do kit e o relatório oficial em PDF.";

    /// <summary>Como o pedido digitado entra nos plugins (2026-11-16): diretriz complementar, que não muda as etapas da análise.</summary>
    public const string CabecalhoDiretrizes =
        "Diretrizes do usuário (complementares: execute todas as etapas e seções da análise normalmente; isto só acrescenta pontos a " +
        "verificar, por exemplo as pendências dos despachos anteriores, e não substitui, não pula nem encurta nenhuma etapa):";

    /// <summary>2026-12-03: a autorização de dados da entrada, com o serviço que de fato trata as peças (antes a análise com o Claude também
    /// dizia ChatGPT, Codex e OpenAI). 2026-12-21: o comparativo de projetos informa o próprio plugin em <paramref name="plugin"/> (antes a
    /// entrada dele citava o plugin da análise); sem ele, vale o plugin da análise do provedor.</summary>
    public static string TratamentoDosDados(Provedor provedor, string? plugin = null) => provedor switch
    {
        Provedor.Claude => TratamentoDoProcesso.Replace("com ChatGPT, o Codex", "com Claude, o Claude Code", StringComparison.Ordinal)
            .Replace("plugin analise podem tratar na OpenAI", $"plugin {plugin ?? "analise-claude"} podem tratar na Anthropic", StringComparison.Ordinal),
        Provedor.Antigravity => TratamentoDoProcesso.Replace("com ChatGPT, o Codex", "com o Antigravity, o agy", StringComparison.Ordinal)
            .Replace("plugin analise podem tratar na OpenAI", $"plugin {plugin ?? "analise-antigravity"} podem tratar no Google", StringComparison.Ordinal),
        _ => plugin is null ? TratamentoDoProcesso
            : TratamentoDoProcesso.Replace("plugin analise podem tratar", $"plugin {plugin} podem tratar", StringComparison.Ordinal),
    };

    public const string TratamentoDoProcesso = "Na análise iniciada pelo usuário no Editor de Relatórios com ChatGPT, o Codex e as sessões técnicas do plugin analise podem tratar na OpenAI os dados pessoais necessários das peças do processo selecionado, inclusive nomes em caminhos, arquivos e pranchas. A autorização vale somente para essa análise. Preservar o sigilo do cadastro municipal, de outros processos e de dados sem relação com o pedido. Não publicar dados do processo, enviá-los a conectores adicionais ou gravá-los na memória da IA.";
}
