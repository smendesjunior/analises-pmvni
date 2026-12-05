using System.Text.RegularExpressions;

namespace Pmvni.Imoveis;

/// <summary>Campos da obra nos formulários do Alfresco. O timbre e o domicílio do requerente aparecem no mesmo OCR.</summary>
public sealed record DadosImovelAlfresco(IReadOnlyList<string> Enderecos, IReadOnlyList<string> Inscricoes)
{
    public IReadOnlyList<string> Loteamentos { get; init; } = [];

    public IReadOnlyList<string> TerrenosCandidatos { get; init; } = [];

    const RegexOptions Opcoes = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    const string Via = @"(?:rua|r\.|avenida|av[.\-]?|rodovia|estrada|travessa|alameda|praça|loteamento)\s+";

    public static DadosImovelAlfresco Extrair(string texto)
    {
        var enderecos = new List<string>();
        var inscricoes = new List<string>();
        void IncluirEndereco(string bruto)
        {
            var valor = Regex.Replace(bruto, @"\s+", " ").Trim(' ', '.', ';');
            valor = Regex.Replace(valor, @",\s*Venda Nova do Imigrante\b.*$", "", Opcoes);
            valor = Regex.Replace(valor, @",\s*~\s*", ", ");
            if (Regex.IsMatch(valor, "^" + Via, Opcoes) && !enderecos.Contains(valor, StringComparer.OrdinalIgnoreCase))
                enderecos.Add(valor);
        }
        foreach (Match m in Regex.Matches(texto, @"\b(?:endere[çc]o|local|localiza[çc][aã]o)\s+(?:da\s+(?:obra|constru[çc][aã]o|edifica[çc][aã]o)|do\s+(?:im[óo]vel|terreno|empreendimento))\s*[:\-]\s*([^\r\n]{3,160})", Opcoes))
            IncluirEndereco(m.Groups[1].Value);

        // Nas licenças antigas, o endereço da obra fica entre INTERESSADO e ATIVIDADE.
        // A camada de texto pode representar a cedilha por pontuação.
        foreach (Match m in Regex.Matches(texto,
            @"\blicen[çc]a\s+para\s+constru[çc][ãa]o[^\r\n]{0,100}\s+interessad[oa][^\r\n]{1,180}\s+" +
            @"endere(?:[çc]|[(),'’]{1,5})o\s*:\s*([^\r\n]{3,160})\s+atividade\s*:", Opcoes))
            IncluirEndereco(m.Groups[1].Value);

        // Texto corrido de requerimentos e memoriais, restrito à localização da construção ou do imóvel.
        foreach (Match m in Regex.Matches(texto, @"\b(?:obra|terreno|im[óo]vel|edifica[çc][ãa]o|constru[çc][ãa]o)\s+(?:(?:est[áa]|ser[áa])\s+)?(?:localizad[oa]|situad[oa])\s+(?:(?:n[ao]|[àa])\s+)?(" + Via + @"[^\r\n;:]{2,120})", Opcoes))
            IncluirEndereco(m.Groups[1].Value);
        // O requerimento distingue o domicílio do local da obra: "... m², localizado [via], bairro [bairro], sendo o referido lote ...".
        foreach (Match m in Regex.Matches(texto, @"\bm[²2]\s*,?\s*localizad[oa]\s+(?:(?:n[ao]|[àa])\s+)?(" + Via +
            @"[^,;:\r\n]{2,110}),?\s+bairro\s+([\p{L}][\p{L} .'-]{1,70}?)\s*,?\s+sendo\s+o\s+referido\s+lote", Opcoes))
            IncluirEndereco(m.Groups[1].Value + ", Bairro " + m.Groups[2].Value.Trim());
        // A abertura de ruas ou demarcação de lotes identifica o empreendimento antes da leitura de duas linhas dos alvarás: com ela, o
        // ENDEREÇO do alvará é a sede do interessado, não o local da obra.
        var loteamentos = new List<string>();
        foreach (Match m in Regex.Matches(texto, @"\b(?:abertura\s+de\s+ruas|demarca[çc][ãa]o\s+de\s+lotes)\s+do\s+(loteamento\s+[\p{L}][\p{L} ]{1,60})\s*,\s*localizad[oa]", Opcoes))
        {
            IncluirEndereco(m.Groups[1].Value);
            loteamentos.Add(Regex.Replace(m.Groups[1].Value, @"\s+", " ").Trim());
        }
        // Nos alvarás digitalizados o endereço pode ocupar duas linhas antes de ATIVIDADE.
        if (enderecos.Count == 0)
        {
            foreach (Match m in Regex.Matches(texto,
                @"\bendere[çc]o(?:\s+da\s+obra)?\s*:\s*(" + Via +
                @"[\p{L}\d\sº°ª.,'/–-]{3,145}?)\s+atividade\s*:", Opcoes))
            {
                var inicio = Math.Max(0, m.Index - 650);
                var cabecalho = texto[inicio..m.Index];
                if (Regex.IsMatch(cabecalho, @"\b(?:alvar[áa]|licen[çc]a|interessad[oa])\b", Opcoes) &&
                    !Regex.IsMatch(m.Groups[1].Value, @"\b(?:recibo|arrecada[çc][aã]o|CPF|CNPJ|residente|telefone)\b", Opcoes))
                    IncluirEndereco(m.Groups[1].Value);
            }
        }

        foreach (Match m in Regex.Matches(texto, @"\binscri[çc][ãa]o\s*(?:municipal|imobili[áa]ria|reduzida)?\s*[:#-]?\s*(\d[\d.\-]*\d)\b", Opcoes))
            inscricoes.Add(m.Groups[1].Value);
        // O formulário antigo usa CADASTRO ECONÔMICO para a chave distrito.setor.quadra.lote.
        foreach (Match m in Regex.Matches(texto, @"\bcadastro\s+econ[ôo]mico\s*:\s*(\d{1,2})\.(\d{1,2})\.(\d{3})\.(\d{4})(?![\d.])", Opcoes))
            inscricoes.Add($"{m.Groups[1].Value.PadLeft(2, '0')}.{m.Groups[2].Value.PadLeft(2, '0')}.{m.Groups[3].Value}.{m.Groups[4].Value}");
        return new(enderecos, inscricoes.Distinct().ToList()) { Loteamentos = loteamentos.Distinct(StringComparer.OrdinalIgnoreCase).ToList() };
    }
}
