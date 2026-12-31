using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Pmvni.Revisao;

/// <summary>Sugestões a partir de campos impressos na prancha. Não usa o titular do certificado,
/// o autor do arquivo nem o nome de quem assinou o PDF como responsável pelo projeto.</summary>
public static class LeitorDadosPrancha
{
    const RegexOptions Opcoes = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static readonly Regex Rotulo = new(
        @"^(?:(?:(?:N[ÚU]MERO|N[.º°O]+) D[AO] )?(?<numero>PETI[ÇC][ÃA]O|PROCESSO|PROTOCOLO)" +
        @"(?:\s*(?:N[ÚU]MERO|N[.º°O]+))?|(?:NOME D[AO] )?(?:(?<prof>PROFISSIONAL(?: RESPONS[ÁA]VEL)?|" +
        @"RESPONS[ÁA]VEL T[ÉE]CNIC[OA](?: (?:DO|PELO) PROJETO)?|AUTOR[A]? DO PROJETO)|" +
        @"REQUERENTE|PROPRIET[ÁA]RI[OA](?: DO IM[ÓO]VEL)?))\s*(?:[:–—-]\s*|(?=\d)|$)", Opcoes);
    static readonly Regex Numero = new(@"^(?<id>[0-9]{1,9}[a-z]{0,3})\s*[/_-]\s*(?<ano>(?:19|20)[0-9]{2})$", Opcoes);
    static readonly Regex Documento = new(@"\b(?:CPF|CNPJ|RG|CAU|CREA|CRT|ART|RRT|REGISTRO PROFISSIONAL)\b", Opcoes);
    static readonly Regex Invalido = new(
        @"\b(?:ASSINAD[OA]|ASSINATURA|DIGITALMENTE|CERTIFICADO|TITULAR|ANALISTA|DECLARA|PREENCHER|" +
        @"NOME|RESPONS[ÁA]VEL|PROFISSIONAL|PROPRIET[ÁA]RI[OA]|REQUERENTE|PROTOCOLO|PROJETO|PRANCHA|" +
        @"ENDERE[ÇC]O|LOCAL|OBRA|DATA|ESCALA|N[ÃA]O|INFORMADO|OUTROS)\b", Opcoes);

    /// <summary>Retém só o nome. Um campo sem nome seguro fica em branco para revisão.</summary>
    public static string NomeSeguro(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor) || valor.Length > 512 || valor.IndexOfAny(['\r', '\n']) >= 0) return "";
        var nome = Regex.Replace(valor.Trim(), @"\s+", " ").Normalize();
        var documento = Documento.Match(nome);
        if (documento.Success) nome = nome[..documento.Index].TrimEnd(' ', '-', '–', '—', ',', '(', '|', '·', '/');
        if (nome.Length is < 4 or > 160 || Invalido.IsMatch(nome) ||
            Regex.IsMatch(nome, @"(?:\p{L}{2,}\s+){2}e\s+\p{L}{2,}\s+\p{L}{2,}", Opcoes) ||
            !Regex.IsMatch(nome, @"^\p{L}[\p{L}.'’\-]*(?: (?:&|[\p{L}.'’\-]+))+$") ||
            nome.Split(' ').Count(p => p.Count(char.IsLetter) >= 2) < 2) return "";
        return nome;
    }

    public static (string Peticao, string Profissional, string Requerente) Ler(byte[] pdf) => Ler(pdf, out _);

    /// <summary>A leitura inconclusiva ou com números divergentes exige revisão, mesmo se o caminho sugerir um número.</summary>
    public static (string Peticao, string Profissional, string Requerente) Ler(byte[] pdf, out bool revisarPeticao, CancellationToken ct = default)
    {
        var numeros = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var profissionais = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var requerentes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            ct.ThrowIfCancellationRequested();
            using var doc = PdfDocument.Open(pdf);
            foreach (var pagina in doc.GetPages())
            {
                ct.ThrowIfCancellationRequested();
                var campos = Campos(pagina).ToArray();
                for (var i = 0; i < campos.Length; i++)
                {
                    var campo = campos[i];
                    var rotulo = Rotulo.Match(campo.Texto);
                    if (!rotulo.Success) continue;
                    var valor = campo.Texto[rotulo.Length..].Trim();
                    if (valor.Length == 0)
                    {
                        // Em carimbos tabulados o valor costuma vir logo abaixo, na mesma coluna.
                        for (var j = i + 1; j < campos.Length && campo.Y - campos[j].Y <= campo.Altura * 3; j++)
                        {
                            if (campo.Y - campos[j].Y < 1 || Math.Abs(campos[j].X - campo.X) > campo.Altura) continue;
                            if (!Rotulo.IsMatch(campos[j].Texto)) valor = campos[j].Texto;
                            break;
                        }
                    }
                    if (rotulo.Groups["numero"].Success)
                    {
                        var numero = Numero.Match(valor);
                        if (numero.Success) numeros.Add(numero.Groups["id"].Value + "/" + numero.Groups["ano"].Value);
                    }
                    else if (NomeSeguro(valor) is { Length: > 0 } nome)
                        (rotulo.Groups["prof"].Success ? profissionais : requerentes).Add(nome);
                }
            }
        }
        catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException))
        {
            // Se uma página falhar, as demais podem esconder um conflito com o valor já lido.
            revisarPeticao = true;
            return ("", "", "");
        }
        revisarPeticao = numeros.Count > 1;
        static string Unico(HashSet<string> valores) => valores.Count == 1 ? valores.Single() : "";
        return (Unico(numeros), Unico(profissionais), Unico(requerentes));
    }

    // O CAD pode gravar os textos por camada, fora da ordem visual. Agrupe pela linha de base
    // e separe colunas distantes para que o texto da vizinha não complete o nome.
    static IEnumerable<(string Texto, double X, double Y, double Altura)> Campos(Page pagina)
    {
        var palavras = pagina.GetWords().Where(p => p.TextOrientation == TextOrientation.Horizontal)
            .OrderByDescending(p => p.Letters[0].StartBaseLine.Y).ToArray();
        for (var i = 0; i < palavras.Length;)
        {
            var inicio = i++;
            var y = palavras[inicio].Letters[0].StartBaseLine.Y;
            while (i < palavras.Length && y - palavras[i].Letters[0].StartBaseLine.Y < 1) i++;
            var linha = palavras[inicio..i].OrderBy(p => p.BoundingBox.Left).ToArray();
            for (var j = 0; j < linha.Length;)
            {
                var k = j++;
                var altura = Math.Max(2, linha[k].BoundingBox.Height);
                while (j < linha.Length && linha[j].BoundingBox.Left - linha[j - 1].BoundingBox.Right < 3 * altura) j++;
                // O separador pode estar dentro da mesma palavra do PDF. Cada coluna
                // começa no primeiro glifo dela, não na margem esquerda do carimbo.
                var trecho = new System.Text.StringBuilder();
                var x = 0d;
                foreach (var palavra in linha[k..j])
                {
                    if (trecho.Length > 0) trecho.Append(' ');
                    foreach (var letra in palavra.Letters)
                    {
                        if (letra.Value == "|")
                        {
                            if (trecho.Length > 0) yield return (trecho.ToString().TrimEnd(), x, y, altura);
                            trecho.Clear();
                            continue;
                        }
                        if (trecho.Length == 0)
                        {
                            if (string.IsNullOrWhiteSpace(letra.Value)) continue;
                            x = letra.StartBaseLine.X;
                        }
                        trecho.Append(letra.Value);
                    }
                }
                if (trecho.Length > 0) yield return (trecho.ToString().TrimEnd(), x, y, altura);
            }
        }
    }
}
