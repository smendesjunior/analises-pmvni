using Pmvni.Composicao;

namespace Pmvni.App;

/// <summary>Conclusão e Fontes na janela do grupo (28/11/2026): só os textos que vêm dos dados se editam (os títulos fixos do modelo,
/// como "CONCLUSÃO" e "FONTES E REFERÊNCIAS", não), com rótulos e orientação próprios. Clicar numa fonte abre a janela das Fontes inteira.
/// Lê o catálogo de textos do relatório (<see cref="TextoDoModelo"/>), na ordem do documento.</summary>
public static class GruposEspeciais
{
    public const string Conclusao = "CONCLUSÃO";
    public const string Fontes = "FONTES E REFERÊNCIAS";
    const string Prefixo = "Grupo · ";

    /// <summary>A chave do grupo da seção com esse título (<see cref="Conclusao"/> ou <see cref="Fontes"/>), ou null.</summary>
    public static string? Grupo(IReadOnlyDictionary<string, TextoDoModelo> textos, string titulo) =>
        textos.FirstOrDefault(x => x.Key.StartsWith("grupo-sec-", StringComparison.Ordinal) && x.Value.Original == Prefixo + titulo).Key;

    public static bool Especial(IReadOnlyDictionary<string, TextoDoModelo> textos, string chave) =>
        chave == Grupo(textos, Conclusao) || chave == Grupo(textos, Fontes);

    /// <summary>Uma fonte (o bloco dela) abre a janela das Fontes inteira; qualquer outro grupo abre a si mesmo.</summary>
    public static string GrupoParaAbrir(IReadOnlyDictionary<string, TextoDoModelo> textos, string chave) =>
        chave.StartsWith("grupo-rf-", StringComparison.Ordinal) && textos.TryGetValue(chave, out var g) && g.Grupo is { } pai && pai == Grupo(textos, Fontes)
            ? pai : chave;

    /// <summary>O texto está na capa (dentro do bloco <c>cover</c> do modelo): o clique abre a janela da capa, não a do texto do modelo
    /// (os textos da capa se editam pela linha <c>capa/01</c>, um só caminho por texto).</summary>
    public static bool NaCapa(IReadOnlyDictionary<string, TextoDoModelo> textos, string chave)
    {
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        for (var c = chave; c is not null && vistos.Add(c); c = textos.TryGetValue(c, out var t) ? t.Grupo : null)
            if (c.StartsWith("grupo-cover-", StringComparison.Ordinal) && textos.ContainsKey(c)) return true;
        return false;
    }

    /// <summary>O texto (ou a imagem do mapa, que leva a chave do primeiro texto do bloco) está na LOCALIZAÇÃO NA BASE MUNICIPAL (bloco
    /// <c>locblk</c>): o clique abre a janela do mapa (a linha <c>localizacao/01</c>, 28/11/2026), não a do texto do modelo.</summary>
    public static bool NaLocalizacao(IReadOnlyDictionary<string, TextoDoModelo> textos, string chave)
    {
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        for (var c = chave; c is not null && vistos.Add(c); c = textos.TryGetValue(c, out var t) ? t.Grupo : null)
            if (c.StartsWith("grupo-locblk-", StringComparison.Ordinal) && textos.ContainsKey(c)) return true;
        return false;
    }

    /// <summary>As caixas da janela de um grupo especial: chave do texto, rótulo e orientação. Vazia para outros grupos.</summary>
    public static IReadOnlyList<(string Chave, string Rotulo, string Orientacao)> Campos(IReadOnlyDictionary<string, TextoDoModelo> textos, string grupo)
    {
        var campos = new List<(string, string, string)>();
        if (grupo == Grupo(textos, Conclusao))
        {
            // O subtítulo "Situação do processo nesta {{ capa.rotulo_data }}." é do modelo: a variável depois de "nesta" fica de fora.
            string anterior = "";
            var deficit = 0;
            foreach (var (chave, t) in Membros(textos, grupo))
            {
                var doSubtitulo = t.Variavel && anterior.TrimEnd().EndsWith("nesta", StringComparison.Ordinal);
                anterior = t.Original;
                if (!t.Variavel || doSubtitulo) continue;
                if (campos.Count == 0)
                    campos.Add((chave, "Conclusão", "Resumir em 3 ou 4 frases o que foi apresentado, o que atende e o que falta. Indicar o próximo passo."));
                else
                    campos.Add((chave, "Déficit de vãos " + ++deficit, "Informar quanto falta para atender ao mínimo de iluminação e ventilação."));
            }
        }
        else if (grupo == Grupo(textos, Fontes))
        {
            var n = 0;
            foreach (var (fonte, _) in textos.Where(x => x.Key.StartsWith("grupo-rf-", StringComparison.Ordinal) && x.Value.Grupo == grupo))
            {
                n++;
                var parte = 0;
                foreach (var (chave, t) in Membros(textos, fonte))
                {
                    if (!t.Variavel) continue;
                    var (nome, orientacao) = parte++ switch
                    {
                        0 => ("nome", "Indicar o nome do documento, da lei ou da base consultada."),
                        1 => ("texto", "Citar as folhas ou os artigos usados e a data da consulta."),
                        _ => ("link", "Informar o endereço eletrônico oficial, se houver."),
                    };
                    campos.Add((chave, $"Fonte {n} · {nome}", orientacao));
                }
            }
        }
        return campos;
    }

    static IEnumerable<(string Chave, TextoDoModelo Texto)> Membros(IReadOnlyDictionary<string, TextoDoModelo> textos, string grupo) =>
        textos.Where(x => x.Value.Grupo == grupo && !x.Key.StartsWith("grupo-", StringComparison.Ordinal)).Select(x => (x.Key, x.Value));
}
