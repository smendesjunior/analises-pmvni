using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

public static class PeticaoDaPrancha
{
    static readonly Regex Identificador = new(
        @"^\s*(?:FINALIZADO\s*-\s*)?(?:(?:PROCESSO|PROCC?|PETI[ÇC][ÃA]O)(?:\s*[._-]\s*|\s+|(?=\d)))?(?<n>[\p{L}\p{Nd}][\p{L}\p{Nd}._-]*)\s*[-_]\s*(?<ano>(?:19|20)[0-9]{2})(?=\s*-|\s*$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Data = new(@"(?<!\d)[0-9]{4}-[0-9]{2}-[0-9]{2}(?!\d)");
    static readonly Regex PastaAuxiliar = new(@"^\s*(?:FOLHAS?|PRANCHAS?|REVIS[ÃA]O|DESPACHO)\s+\d",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string? Identificar(string caminho)
    {
        string? numero = null;
        var arquivo = new FileInfo(caminho);
        IEnumerable<string> Nomes()
        {
            yield return Path.GetFileNameWithoutExtension(arquivo.Name);
            for (var pasta = arquivo.Directory; pasta is not null; pasta = pasta.Parent)
            {
                // Use o mesmo prefixo no arquivo e na pasta, inclusive em PROCESSO123 e em identificadores como PROCURA.
                var identidade = Identificador.Match(pasta.Name);
                if (identidade.Success)
                {
                    // Em pastas criadas pelo Editor, o código interno representa um protocolo
                    // literal. Só o leitor de processos confere o marcador e recupera esse texto.
                    var id = identidade.Groups["n"].Value;
                    if (id.StartsWith("PMVNI-ID-", StringComparison.OrdinalIgnoreCase))
                    {
                        var lido = Processos.Interpretar(pasta.FullName);
                        if (lido.Identificador != id && lido.Protocolo is { } literal) yield return literal;
                    }
                    else yield return pasta.Name;
                    continue;
                }
                // A busca livre também interpreta datas, números de revisão e intervalos ("FOLHAS 1-10")
                // como protocolos. Nessas pastas, procure a identidade do processo na pasta superior.
                if (PastaAuxiliar.IsMatch(pasta.Name) || Data.Matches(pasta.Name).Any(m => DateOnly.TryParseExact(m.Value, "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _))) continue;
                var processo = Processos.Interpretar(pasta.FullName);
                // Uma pasta de arquivo também pode ter quatro algarismos entre hífens.
                // Só aceite anos válidos para petições, como no nome do PDF e na criação.
                if (processo.Ano is >= 1900 and <= 2099 && processo.Protocolo is { } protocolo) yield return protocolo;
            }
        }
        foreach (var nome in Nomes())
        {
            if (nome.Contains('/'))
            {
                if (numero is not null && !string.Equals(numero, nome, StringComparison.OrdinalIgnoreCase)) return null;
                numero = nome;
                continue;
            }
            var m = Identificador.Match(nome);
            if (!m.Success) continue;
            var encontrado = m.Groups["n"].Value + "/" + m.Groups["ano"].Value;
            if (numero is not null && !string.Equals(numero, encontrado, StringComparison.OrdinalIgnoreCase)) return null;
            numero = encontrado;
        }
        return numero;
    }
}
