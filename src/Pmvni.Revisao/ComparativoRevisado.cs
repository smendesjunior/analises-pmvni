using System.Text.Json.Nodes;
using Pmvni.Composicao;

namespace Pmvni.Revisao;

/// <summary>Reconcilia a cópia de apresentação. O pacote conserva a comparação recebida e o histórico do analista.</summary>
internal static class ComparativoRevisado
{
    const string Igual = "ATENDE", Diferente = "DIVERGENCIA_INTERNA", Incerto = "NAO_COMPROVADO";

    static string Resultado(JsonObject item) => item["situacao"]?.ToString() switch
    {
        "ATENDE" or "CONTA_CONFERE" => Igual,
        "DIVERGENCIA_INTERNA" or "NAO_ATENDE" or "DIVERGENCIA" => Diferente,
        _ => Incerto,
    };

    static string Contar(int quantidade, string singular, string plural) =>
        $"{quantidade} {(quantidade == 1 ? singular : plural)}";

    internal static void Aplicar(Projeto projeto, JsonObject documento, JsonArray itens)
    {
        if (documento["config"] is not JsonObject config || config["tipo"]?.ToString() != Pmvni.Composicao.Kit.Comparativo.Tipo ||
            documento["comparativo"] is not JsonObject bloco || bloco["pares"] is not JsonArray pares ||
            documento["capa"] is not JsonObject capa || capa["quadros"] is not JsonArray { Count: >= 4 } quadros ||
            quadros[2] is not JsonObject quadroPares || quadros[3] is not JsonObject quadroResultado ||
            !projeto.Itens.Any(i => i.Criado ? i.Incluido : !i.Incluido || i.Situacao.Revisada is not null ||
                i.Campos.GetValueOrDefault("titulo")?.Revisado is not null)) return;

        var lista = itens.OfType<JsonObject>().ToList();
        var incluidos = projeto.Incluidos;
        var porPar = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var iguaisOriginais = pares.OfType<JsonObject>().Where(p => Resultado(p) == Igual).Select(p => p["id"]!.ToString()).ToArray();
        for (int n = 0; n < lista.Count; n++)
        {
            var item = lista[n];
            var original = incluidos[n];
            // Pacotes antigos juntavam todos os pares iguais num cartão sem a lista de identificadores.
            IEnumerable<string> ids = item["par"] is JsonValue id ? [id.ToString()] :
                item["pares"] is JsonArray grupo ? grupo.OfType<JsonValue>().Select(i => i.ToString()) :
                !original.Criado && original.Situacao.Original?.ToString() == Igual ? iguaisOriginais :
                original.Criado && pares.Count == 1 && pares[0]?["id"]?.ToString() is { } unico ? [unico] : [];
            foreach (var chave in ids)
            {
                if (!porPar.TryGetValue(chave, out var situacoes)) porPar.Add(chave, situacoes = []);
                situacoes.Add(Resultado(item));
            }
        }

        int iguais = 0, diferentes = 0;
        foreach (var par in pares.OfType<JsonObject>())
        {
            // A retirada da única constatação de um par não comprova que as folhas são iguais.
            var decisoes = porPar.GetValueOrDefault(par["id"]?.ToString() ?? "");
            var decisao = decisoes is null ? Incerto : decisoes.Contains(Diferente) ? Diferente :
                decisoes.Contains(Incerto) ? Incerto : Igual;
            if (decisao == Igual) iguais++;
            if (decisao == Diferente) diferentes++;
            if (Resultado(par) == decisao) continue;
            par["situacao"] = decisao;
            foreach (var campo in new[] { "visual", "texto", "cotas" }) par[campo] = "—";
            par["resumo"] = decisoes is null ? "Sem item de conferência na revisão." : "Resultado revisto pelo analista.";
        }
        int naoVerificados = pares.Count - iguais - diferentes;
        int diferencas = lista.Count(i => Resultado(i) == Diferente);
        int pendentes = lista.Count(i => Resultado(i) == Incerto);
        var resultado = diferencas > 0 ? "PROJETOS DIFERENTES" :
            pendentes > 0 || pares.Count == 0 || naoVerificados > 0 ? "COMPARAÇÃO INCONCLUSIVA" : "PROJETOS IGUAIS";
        string resumo = $"{Contar(pares.Count, "par", "pares")} • {Contar(iguais, "igual", "iguais")} • {Contar(diferentes, "diferente", "diferentes")}" +
            (naoVerificados > 0 ? " • " + Contar(naoVerificados, "não verificado", "não verificados") : "");
        bloco["resultado"] = resultado;
        bloco["resumo_pares"] = resumo;
        quadroPares["cor"] = pares.Count > 0 && iguais == pares.Count ? "g" : "a";
        quadroPares["destaque"] = Contar(pares.Count, "par", "pares");
        quadroPares["apoio"] = resumo;
        quadroResultado["destaque"] = resultado;
        quadroResultado["cor"] = resultado switch { "PROJETOS IGUAIS" => "g", "PROJETOS DIFERENTES" => "r", _ => "a" };
        quadroResultado["apoio"] = Contar(diferencas, "diferença", "diferenças") +
            (pendentes > 0 ? " • " + Contar(pendentes, "ponto não verificado", "pontos não verificados") : "");
        var titulos = lista.Where(i => Resultado(i) != Igual).Select(i => i["titulo"]?.ToString()).Where(t => !string.IsNullOrWhiteSpace(t)).Take(3);
        var pontos = string.Join(" • ", titulos);
        capa["pontos_confirmar"] = pontos.Length > 0 ? pontos :
            resultado == "PROJETOS IGUAIS" ? "Nenhuma diferença encontrada" : "Conferir os pares sem verificação.";
        // A redação manual do analista prevalece sobre o texto automático.
        if (projeto.TextosDoModelo[CamposDoModelo.Conclusao]?["texto"] is null)
            documento["conclusao"] = resultado switch
            {
                "PROJETOS IGUAIS" => "Os projetos estão IGUAIS. A revisão não confirmou diferenças nos pares comparados.",
                "PROJETOS DIFERENTES" => $"Os projetos estão DIFERENTES. A revisão confirmou {Contar(diferencas, "diferença", "diferenças")}.",
                _ => "A comparação ficou INCONCLUSIVA. Há pontos sem verificação na revisão."
            };
    }
}
