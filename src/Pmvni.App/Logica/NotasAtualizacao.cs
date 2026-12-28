namespace Pmvni.App;

// As notas vêm do manifesto. Só reconheça os delimitadores de negrito
// de uma mesma linha. Conteúdo incompleto e outras marcações são texto.
internal static class NotasAtualizacao
{
    internal static IEnumerable<string> Linhas(string notas) =>
        notas.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(linha => linha.StartsWith("- ") || linha.StartsWith("* ") ? linha[2..] : linha);

    internal static IEnumerable<(string Texto, bool Negrito)> Trechos(string linha)
    {
        int pos = 0;
        while (pos < linha.Length)
        {
            int inicio = linha.IndexOf("**", pos, StringComparison.Ordinal);
            if (inicio < 0) break;
            int fim = linha.IndexOf("**", inicio + 2, StringComparison.Ordinal);
            if (fim < 0) break;
            if (inicio > pos) yield return (linha[pos..inicio], false);
            var trecho = linha[(inicio + 2)..fim];
            yield return string.IsNullOrWhiteSpace(trecho) ? (linha[inicio..(fim + 2)], false) : (trecho, true);
            pos = fim + 2;
        }
        if (pos < linha.Length) yield return (linha[pos..], false);
    }
}
