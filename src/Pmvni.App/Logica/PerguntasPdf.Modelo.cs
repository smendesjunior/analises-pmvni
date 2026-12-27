using Pmvni.Agentes;

namespace Pmvni.App;

internal static class ModeloDaPerguntaPdf
{
    // O esforço é uma opção do modelo já selecionado. A escolha de provedor pode mudar o modelo.
    internal static ModeloPrancha[] Opcoes(string comando, ModeloPrancha atual, IReadOnlyList<ModeloPrancha> catalogo)
    {
        var fonte = comando switch
        {
            "ChatGPT" => Provedor.ChatGpt,
            "Claude" => Provedor.Claude,
            "Esforço" => atual.Fonte,
            _ => throw new ArgumentException("Comando de modelo desconhecido.", nameof(comando))
        };
        // Uma preferência ausente do catálogo local deve continuar visível até a confirmação.
        return catalogo.Append(atual).Where(m => m.Fonte == fonte && (comando != "Esforço" || m.Id == atual.Id))
            .Distinct().ToArray();
    }

    internal static string Nivel(ModeloPrancha modelo) =>
        modelo.Esforco == "" ? "Padrão do app" : CatalogoIa.NomeNivel(modelo.Esforco);

    internal static string Nome(ModeloPrancha modelo) =>
        $"{Provedores.Nome(modelo.Fonte)} · {modelo.Id} · {Nivel(modelo)}";

    internal static string Rotulo(string comando, ModeloPrancha modelo) => comando switch
    {
        "Esforço" => "Esforço · " + Nivel(modelo),
        _ when comando == Provedores.Nome(modelo.Fonte) => comando + " · atual",
        _ => comando
    };
}

internal sealed record UsoModeloPdf(string Modelo, TimeSpan Duracao, TokensPrancha? Tokens, bool Falhou = false)
{
    internal string Detalhe()
    {
        var titulo = Modelo + " · " + UsoConsultaPdf.Tempo(Duracao);
        if (Falhou) titulo += " · sem resposta";
        if (Tokens is null) return titulo + "\nConsumo de tokens indisponível.";
        var valores = new List<string>();
        void Incluir(string nome, long? valor)
        {
            if (valor is >= 0) valores.Add(nome + " " + valor.Value.ToString("N0", Formatos.Cultura));
        }
        Incluir("entrada", Tokens.Entrada);
        Incluir("saída", Tokens.Saida);
        Incluir(Tokens.EntradaIncluiCache ? "cache incluído na entrada" : "cache lido", Tokens.CacheLido);
        Incluir("cache gravado", Tokens.CacheGravado);
        Incluir("raciocínio", Tokens.Raciocinio);
        return titulo + (valores.Count == 0 ? "\nConsumo de tokens indisponível." :
            "\nTokens informados · " + string.Join(" · ", valores));
    }
}

internal sealed record UsoConsultaPdf(TimeSpan Duracao, int Imagens, UsoModeloPdf Principal, UsoModeloPdf? Segunda)
{
    internal static string Tempo(TimeSpan duracao) => duracao.TotalSeconds < 0.05
        ? "< 0,1 s" : duracao.TotalSeconds.ToString("N1", Formatos.Cultura) + " s";

    internal string Resumo() => $"{Tempo(Duracao)} · {Imagens} {(Imagens == 1 ? "imagem" : "imagens")}" +
        (Segunda is null ? "" : " por modelo");
}
