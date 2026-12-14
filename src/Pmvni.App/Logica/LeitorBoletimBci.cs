using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Pmvni.Imoveis;
using UglyToad.PdfPig;
using Page = UglyToad.PdfPig.Content.Page;

namespace Pmvni.App;

/// <summary>A inscrição pertence à linha impressa, mesmo quando o GPI desenha os rótulos
/// antes dos valores. A emissão avulsa e o relatório usam a mesma conferência.</summary>
internal static class LeitorBoletimBci
{
    internal static bool ConferirInscricao(byte[] pdf, string inscricao)
    {
        try
        {
            using var doc = PdfDocument.Open(pdf);
            return ConferirPaginas(doc, inscricao);
        }
        catch (Exception erro) when (erro is not OutOfMemoryException) { return false; }
    }

    // A inscrição só é obrigatória na primeira página. O memorial pode continuar na
    // seguinte e citar outros imóveis. Só um novo título encerra essa continuação.
    static bool ConferirPaginas(PdfDocument doc, string inscricao, List<Linha>? destino = null)
    {
        var emMemorial = false;
        for (var n = 1; n <= doc.NumberOfPages; n++)
        {
            var texto = new StringBuilder();
            foreach (var linha in Linhas(doc.GetPage(n)))
            {
                if (linha.Titulo is { } titulo)
                    emMemorial = titulo.Equals("MEMORIAL", StringComparison.OrdinalIgnoreCase);
                if (!emMemorial) texto.AppendLine(linha.Texto);
                destino?.Add(linha);
            }
            if (!DadosBci.PaginaDoBoletimConfere(texto.ToString(), inscricao, n == 1)) return false;
        }
        return doc.NumberOfPages > 0;
    }

    sealed record Linha(string Texto, string Esquerda, string Direita, string? Titulo, string? Numero);

    static IEnumerable<Linha> Linhas(Page pagina)
    {
        var palavras = pagina.GetWords().OrderByDescending(w => w.BoundingBox.Bottom).ToArray();
        // O timbre reaparece antes da continuação do memorial nas páginas seguintes.
        var topo = palavras.Where(w => w.BoundingBox.Bottom > pagina.Height * 0.85).ToArray();
        var fimDoTimbre = topo.Any(w => w.Text.Equals("CNPJ:", StringComparison.OrdinalIgnoreCase))
            ? topo.FirstOrDefault(w => w.Text.Equals("CEP:", StringComparison.OrdinalIgnoreCase))?.BoundingBox.Bottom
            : null;
        for (var i = 0; i < palavras.Length;)
        {
            var inicio = i++;
            while (i < palavras.Length && palavras[inicio].BoundingBox.Bottom - palavras[i].BoundingBox.Bottom <= 2) i++;
            var linha = palavras[inicio..i].OrderBy(w => w.BoundingBox.Left).ToArray();
            var altura = linha[0].BoundingBox.Bottom;
            if (pagina.Number > 1 && fimDoTimbre is double limite && altura >= limite - 2) continue;
            if (altura < pagina.Height * 0.05 && linha.Length == 1 && linha[0].Text == pagina.Number.ToString(CultureInfo.InvariantCulture)
                && Math.Abs(linha[0].BoundingBox.Left - pagina.Width / 2) < pagina.Width * 0.10) continue;
            var texto = new StringBuilder();
            var esquerda = new List<string>();
            var direita = new List<string>();
            for (var j = 0; j < linha.Length; j++)
            {
                if (j > 0) texto.Append(linha[j].BoundingBox.Left - linha[j-1].BoundingBox.Right > 20 ? "   " : " ");
                texto.Append(linha[j].Text);
                (linha[j].BoundingBox.Left >= pagina.Width / 2 - 4 ? direita : esquerda).Add(linha[j].Text);
            }
            var conteudo = texto.ToString().Trim();
            var cab = Limpar(conteudo).TrimEnd(':').TrimEnd();
            var numerada = Regex.Match(cab, @"^(\d{1,2})\s*[-–—]\s*(\p{L}.+)$");
            var titulo = numerada.Success || Regex.IsMatch(cab, @"^(MEMORIAL|INFORMA[CÇ][OÕ]ES DA INSCRI[CÇ][AÃ]O|INFORMA[CÇ][OÕ]ES SOBRE O PROPRIET[AÁ]RIO|VALORES DO C[AÁ]LCULO|ZONEAMENTO|V[IÍ]NCULOS?)$", RegexOptions.IgnoreCase);
            yield return new(conteudo, string.Join(' ', esquerda), string.Join(' ', direita),
                titulo ? cab : null, numerada.Success ? numerada.Groups[1].Value : null);
        }
    }

    static string Chave(string nome) => string.Concat(nome.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToUpperInvariant();

    static string Limpar(string nome) => Regex.Replace(nome.Trim(), @"\s+", " ");

    // Um valor já confirmado na tela tem precedência. A aba e o nome precisam coincidir
    // com os da ficha atual, inclusive quando a impressão traz o número do campo.
    static bool CompletarCampo(Dictionary<string, string> campos, string par)
    {
        if (par.Length == 0) return false;
        var texto = Limpar(par).Normalize();
        var prefixo = Regex.Match(texto, @"^(\d+\.\d+)\s*[-–—]\s*");
        var chave = Chave(texto[prefixo.Length..]);
        var separador = chave.IndexOf(':');
        var nomeImpresso = separador >= 0 ? chave[..separador].TrimEnd() : null;
        foreach (var campo in campos.Keys.OrderByDescending(k => k.Length))
        {
            var rotulo = Regex.Match(campo, @"^(\d+\.\d+)\s*[-–—]\s*(.+)$");
            if (!rotulo.Success || prefixo.Success && prefixo.Groups[1].Value != rotulo.Groups[1].Value) continue;
            var nome = Chave(Limpar(rotulo.Groups[2].Value));
            if (nomeImpresso is not null && nomeImpresso != nome) continue;
            if (!chave.StartsWith(nome, StringComparison.Ordinal) || chave.Length <= nome.Length || chave[nome.Length] is not (' ' or ':')) continue;
            var valor = texto[(prefixo.Length + nome.Length)..].TrimStart(' ', ':');
            if (valor.Length == 0 || valor == "-") return false;
            if (string.IsNullOrWhiteSpace(campos[campo]) || campos[campo] is "Sem preenchimento" or "Opção marcada sem descrição" or "on" or "off")
                campos[campo] = valor;
            return true;
        }
        return false;
    }

    internal static Dictionary<string, string> Completar(byte[] pdf, string inscricao, Dictionary<string, Dictionary<string, string>> abas)
    {
        if (DadosBci.FalhaDaLeitura(abas, inscricao, null) is { } falha) throw new BciIncompletoException(falha);
        using var doc = PdfDocument.Open(pdf);
        var linhas = new List<Linha>();
        if (!ConferirPaginas(doc, inscricao, linhas))
            throw new BciIncompletoException("O GPI emitiu um PDF, mas a inscrição atual não foi confirmada no boletim. Confira o imóvel no GPI e tente de novo.");
        var secoes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var titulo = "";
        Dictionary<string, string>? campos = null;
        var leuAba = false;
        foreach (var linha in linhas)
        {
            if (linha.Titulo is { } cab)
            {
                titulo = cab;
                campos = linha.Numero is { } numero
                    ? abas.FirstOrDefault(a => a.Key != DadosBci.AbaCadastro && a.Key.Split('-', 2)[0].Trim() == numero).Value
                    : null;
                continue;
            }
            if (titulo.Length == 0) continue;
            if (campos is not null)
            {
                leuAba |= CompletarCampo(campos, linha.Esquerda);
                leuAba |= CompletarCampo(campos, linha.Direita);
                continue;
            }
            secoes[titulo] = secoes.TryGetValue(titulo, out var anterior) ? anterior + "\n" + linha.Texto : linha.Texto;
        }
        if (secoes.Count == 0 && !leuAba)
            throw new BciIncompletoException("O GPI emitiu um PDF sem seções cadastrais legíveis. Confira o boletim no GPI.");
        DadosBci.CompletarComBoletim(abas, secoes);
        return secoes;
    }
}
