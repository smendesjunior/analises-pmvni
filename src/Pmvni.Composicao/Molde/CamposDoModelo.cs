using Pmvni.Composicao.Kit;

namespace Pmvni.Composicao;

/// <summary>Chaves compartilhadas pela edição e pela composição. A posição antiga é aceita apenas na migração.</summary>
public static class CamposDoModelo
{
    public const string Conclusao = "conclusao";
    internal const string TituloConclusao = "titulo-conclusao";
    public const string GrupoConclusao = "grupo-sec-" + TituloConclusao;

    internal static string ComContaNominal(string fonte) =>
        fonte.Replace("{{ a.situacao|pill_vao }}", """
            {% if a._situacao_nominal %}{{ a._situacao_nominal|pill_vao }}{% if a._situacao_tecnica %} {{ a._situacao_tecnica|pill }}{% endif %}{% else %}{{ a.situacao|pill_vao }}{% endif %}{% if a._pendencia_nominal %}<div class="st pendencia-nominal">{{ a._pendencia_nominal }}</div>{% endif %}
            """, StringComparison.Ordinal);

    static readonly Lazy<Dictionary<int, string>> analise = new(() => Mapa(false));
    static readonly Lazy<Dictionary<int, string>> comparativo = new(() => Mapa(true));

    static Dictionary<int, string> Mapa(bool comparar)
    {
        var mapa = new Dictionary<int, string>();
        var m = ModeloOficial.Carregar();
        // Nunca deixe o catálogo numérico mudar de significado na próxima atualização do HTML.
        if (m.Sha256["modelo_relatorio.html"] != "83657f7d9294e408a1d946a1c8a83657d72a4646141a324180f90a8e659cc7af") return mapa;
        var fonte = RelatorioRenderer.NovasLinhas(m.Html);
        if (comparar) fonte = Comparativo.AplicarAoMolde(fonte);
        TextosDoModelo.Instrumentar(ComContaNominal(fonte), mapa);
        return mapa;
    }

    public static string? ChaveAnterior(int posicao, bool comparar) =>
        (comparar ? comparativo : analise).Value.GetValueOrDefault(posicao);
}
