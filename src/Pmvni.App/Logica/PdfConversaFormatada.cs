using System.Text.RegularExpressions;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Texto da lateral e da cópia. O histórico mantém a resposta original do modelo.
/// Só reconhece marcação simples, sem interpretar HTML ou abrir links do documento.</summary>
internal sealed partial record PdfConversaFormatada(IReadOnlyList<PdfConversaFormatada.Linha> Linhas)
{
    internal sealed record Linha(string Marcador, bool Titulo, bool Separada, IReadOnlyList<TrechoRico> Trechos);

    public string Texto => string.Join("\n", Linhas.Select(l =>
        (l.Separada ? "\n" : "") + l.Marcador + string.Concat(l.Trechos.Select(t => t.Texto))));

    [GeneratedRegex(@"^(?:(?<titulo>#{1,6})|(?<lista>[-+*•]|\d{1,4}[.)]))\s+")]
    private static partial Regex Inicio();

    // Exige borda de palavra e conteúdo junto à marca para conservar produtos (2 * 3 * 5),
    // nomes como PLANTA_B_01 e marcas sem par. Entre crases, a expressão é literal.
    [GeneratedRegex(@"`(?<literal>[^`]+)`|(?<![\p{L}\d*_\\])(?:(?<marca>\*{1,3})(?![\s*])(?<texto>[^*]+)|(?<marca>_{1,3})(?![\s_])(?<texto>[^_]+))(?<!\s)\k<marca>(?![\p{L}\d*_])")]
    private static partial Regex Destaques();

    public static PdfConversaFormatada Ler(string resposta)
    {
        var linhas = new List<Linha>();
        bool separada = false;
        foreach (var original in resposta.ReplaceLineEndings("\n").Split('\n'))
        {
            var texto = original.Trim();
            if (texto is "" or "---" or "***")
            {
                separada = linhas.Count > 0;
                continue;
            }
            var inicio = Inicio().Match(texto);
            var marcador = inicio.Groups["lista"].Value switch
            {
                "" => "",
                "-" or "*" or "+" or "•" => "• ",
                var numero => numero + " "
            };
            var trechos = new List<TrechoRico>();
            int pos = inicio.Length;
            foreach (Match m in Destaques().Matches(texto, pos))
            {
                if (m.Index > pos) trechos.Add(new(texto[pos..m.Index]));
                int tamanho = m.Groups["marca"].Length;
                trechos.Add(tamanho == 0 ? new(m.Groups["literal"].Value)
                    : new(m.Groups["texto"].Value, Negrito: tamanho >= 2, Italico: tamanho is 1 or 3));
                pos = m.Index + m.Length;
            }
            if (pos < texto.Length) trechos.Add(new(texto[pos..]));
            linhas.Add(new(marcador, inicio.Groups["titulo"].Success, separada, trechos));
            separada = false;
        }
        return new(linhas);
    }
}
