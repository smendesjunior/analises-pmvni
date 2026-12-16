using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pmvni.Composicao;

/// <summary>Leitura mínima de um PDF (sem dependências): número de páginas e tamanho (MediaBox) em mm. Conta os objetos
/// <c>/Type /Page</c> (também os guardados em fluxos de objetos, como o Word grava) e confere com o <c>/Count</c> da raiz <c>/Pages</c>; recusa o que não sabe ler
/// (páginas de tamanhos diferentes, contagens que não batem) com <see cref="InvalidDataException"/>.</summary>
public sealed record InfoPdf(int Paginas, double LarguraMm, double AlturaMm)
{
    static readonly Regex RePagina = new(@"/Type\s*/Page(?![A-Za-z0-9])", RegexOptions.CultureInvariant);
    static readonly Regex ReNoPaginas = new(@"/Type\s*/Pages(?![A-Za-z0-9])", RegexOptions.CultureInvariant);
    static readonly Regex Contagem = new(@"/Count\s+([0-9]+)", RegexOptions.CultureInvariant);
    static readonly Regex Caixa = new(@"/MediaBox\s*\[\s*([-+\d.]+)\s+([-+\d.]+)\s+([-+\d.]+)\s+([-+\d.]+)\s*\]", RegexOptions.CultureInvariant);
    static readonly Regex Objeto = new(@"\d+\s+\d+\s+obj\b(.*?)\bendobj", RegexOptions.CultureInvariant | RegexOptions.Singleline);
    static readonly Regex FonteBase = new(@"/BaseFont\s*/([^\s/\[\]<>(){}%]+)", RegexOptions.CultureInvariant);
    static readonly Regex PrefixoSubconjunto = new(@"^[A-Z]{6}\+", RegexOptions.CultureInvariant);
    const double MmPorPt = 25.4 / 72;

    /// <summary>Os nomes de <c>/BaseFont</c> do PDF, sem o prefixo de subconjunto (<c>BAAAAA+Verdana</c> → <c>Verdana</c>), sem repetir, na
    /// ordem em que aparecem.</summary>
    public static IReadOnlyList<string> Fontes(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        var texto = ComObjetosDosFluxos(Encoding.Latin1.GetString(pdf));
        var nomes = new List<string>();
        foreach (Match m in FonteBase.Matches(texto))
        {
            var nome = PrefixoSubconjunto.Replace(m.Groups[1].Value, "");
            if (nome.Length > 0 && !nomes.Contains(nome, StringComparer.Ordinal)) nomes.Add(nome);
        }
        return nomes;
    }

    public static InfoPdf Ler(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        var texto = Encoding.Latin1.GetString(pdf);
        if (!texto.StartsWith("%PDF-", StringComparison.Ordinal)) throw new InvalidDataException("Não é um PDF.");
        // 2026-12-07: o Word grava as páginas, as fontes e a árvore /Pages dentro de fluxos de objetos (/ObjStm, FlateDecode); antes o
        // leitor recusava esses PDFs e o despacho ficava sem PDF. Agora os objetos de cada fluxo são abertos e lidos como os de fora.
        texto = ComObjetosDosFluxos(texto);
        var paginas = RePagina.Count(texto);
        // /Count da raiz: o maior entre os nós /Pages (a raiz soma todos).
        var contagem = Objeto.Matches(texto).Select(m => m.Groups[1].Value).Where(o => ReNoPaginas.IsMatch(o))
            .Select(o => Contagem.Match(o)).Where(m => m.Success).Select(m => int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : int.MaxValue)
            .DefaultIfEmpty(-1).Max();
        if (paginas == 0 || contagem != paginas)
            throw new InvalidDataException($"Contagem de páginas do PDF incoerente: {paginas} objetos /Page, /Count {contagem}.");
        var caixas = Caixa.Matches(texto).Select(m =>
        {
            double V(int i) => double.TryParse(m.Groups[i].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v)
                ? v : throw new InvalidDataException("/MediaBox ilegível no PDF.");
            return (L: Math.Abs(V(3) - V(1)) * MmPorPt, A: Math.Abs(V(4) - V(2)) * MmPorPt);
        }).ToList();
        if (caixas.Count == 0) throw new InvalidDataException("PDF sem /MediaBox.");
        var (l, a) = caixas[0];
        if (caixas.Any(c => Math.Abs(c.L - l) > 0.01 || Math.Abs(c.A - a) > 0.01))
            throw new InvalidDataException("O PDF tem páginas de tamanhos diferentes.");
        return new InfoPdf(paginas, l, a);
    }

    static readonly Regex FluxoDeObjetos = new(@"\d+\s+\d+\s+obj\s*(<<(?:(?!endobj|stream).)*?/Type\s*/ObjStm\b(?:(?!endobj|stream).)*?>>)\s*stream\r?\n", RegexOptions.CultureInvariant | RegexOptions.Singleline);
    static readonly Regex Inteiro = new(@"/(N|First|Length)\s+([0-9]+)(?![0-9])(?!\s+[0-9]+\s+R)", RegexOptions.CultureInvariant);

    /// <summary>O texto do PDF com os objetos guardados nos fluxos de objetos (<c>/Type /ObjStm</c>, com <c>/FlateDecode</c> ou sem filtro)
    /// acrescentados no fim como objetos comuns (<c>n 0 obj … endobj</c>). Retira os corpos originais para não contar duas vezes
    /// as páginas de fluxos sem compressão. Um fluxo que não abre (outro filtro, dados corrompidos) fica de fora: a contagem então não bate e o
    /// PDF é recusado como antes.</summary>
    internal static string ComObjetosDosFluxos(string texto)
    {
        if (!texto.Contains("/ObjStm", StringComparison.Ordinal)) return texto;
        static int Numero(string valor) =>
            int.TryParse(valor, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n
                : throw new InvalidDataException("Número inválido no fluxo de objetos do PDF.");

        var externo = new StringBuilder();
        var cursor = 0;
        var extra = new StringBuilder();
        foreach (Match m in FluxoDeObjetos.Matches(texto))
        {
            if (m.Index < cursor) continue;
            var dic = m.Groups[1].Value;
            var valores = Inteiro.Matches(dic).GroupBy(x => x.Groups[1].Value).ToDictionary(g => g.Key, g => Numero(g.First().Groups[2].Value));
            var inicio = m.Index + m.Length;
            int fim;
            if (valores.TryGetValue("Length", out var tamanho))
            {
                if (tamanho > texto.Length - inicio) throw new InvalidDataException("Fluxo de objetos do PDF truncado.");
                fim = inicio + tamanho;
            }
            else if ((fim = texto.IndexOf("endstream", inicio, StringComparison.Ordinal)) < 0) continue;
            // Os índices das próximas correspondências continuam relativos ao texto original.
            externo.Append(texto, cursor, inicio - cursor);
            cursor = fim;
            if (!valores.TryGetValue("N", out var n) || !valores.TryGetValue("First", out var primeiro)) continue;
            var bruto = Encoding.Latin1.GetBytes(texto[inicio..fim]);
            string conteudo;
            try
            {
                if (Regex.IsMatch(dic, @"/Filter\s*/FlateDecode\b"))
                {
                    using var entrada = new System.IO.Compression.ZLibStream(new MemoryStream(bruto), System.IO.Compression.CompressionMode.Decompress);
                    using var saida = new MemoryStream();
                    entrada.CopyTo(saida);
                    conteudo = Encoding.Latin1.GetString(saida.ToArray());
                }
                else if (!dic.Contains("/Filter", StringComparison.Ordinal)) conteudo = Encoding.Latin1.GetString(bruto);
                else continue;
            }
            catch (InvalidDataException) { continue; }
            if (primeiro > conteudo.Length) continue;
            // O cabeçalho do fluxo: N pares "número deslocamento"; cada objeto vai do seu deslocamento (a partir de /First) até o próximo.
            var numeros = Regex.Matches(conteudo[..primeiro], @"[0-9]+").Select(x => Numero(x.Value)).ToList();
            if (n > numeros.Count / 2) continue;
            var corpo = conteudo.Length - primeiro;
            for (var i = 0; i < n; i++)
            {
                var de = numeros[2 * i + 1];
                var ate = i + 1 < n ? numeros[2 * i + 3] : corpo;
                if (de > ate || ate > corpo) throw new InvalidDataException("Deslocamento inválido no fluxo de objetos do PDF.");
                extra.Append('\n').Append(numeros[2 * i]).Append(" 0 obj\n").Append(conteudo, primeiro + de, ate - de).Append("\nendobj\n");
            }
        }
        return cursor == 0 ? texto : externo.Append(texto, cursor, texto.Length - cursor).Append(extra).ToString();
    }
}
