using System.Globalization;
using System.Text.RegularExpressions;

namespace Pmvni.App;

internal static partial class CalculadoraPdf
{
    // A digitação aceita ponto decimal e o formato pt-BR. Só remova pontos de agrupamentos válidos.
    internal static bool TentarNumero(string texto, out double valor)
    {
        valor = 0;
        texto = texto.Trim().Replace('−', '-');
        if (texto.EndsWith(',') || texto.EndsWith('.')) return false;
        if (texto.Contains('.') && (texto.Contains(',') || texto.Count(c => c == '.') > 1))
        {
            if (!Regex.IsMatch(texto, @"^[+-]?[0-9]{1,3}(?:\.[0-9]{3})+(?:,[0-9]+)?$")) return false;
            texto = texto.Replace(".", "");
        }
        return double.TryParse(texto.Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out valor) && double.IsFinite(valor) &&
            (valor != 0 || !texto.Any(c => c is >= '1' and <= '9'));
    }

    // O PDF pode separar milhares com espaços, inclusive espaços inseparáveis já normalizados.
    // Não leia só o último grupo de uma cota inválida. O 1 de "P1 1250 mm" faz parte do código.
    const string InicioMedida = @"(?<![\w.,+±-]|\b[0-9]+ )";
    const string Numero = @"(?:[+±-] ?)?(?:[0-9]{1,3}(?: [0-9]{3})+(?:[.,][0-9]+)?|[0-9]+(?:[.,][0-9]+)*|[.,][0-9]+)(?! [0-9])";
    const string Linear = @"(?:mm|cm|m)";
    const string Quadrada = Linear + @"\s*(?:²|\^?2)";
    const string FimUnidade = @"(?![\p{L}\d²³^%]|\s*(?:[²³^/]|[23](?!\w|[.,]\d)))";
    const string Terreno = @"(?:area (?:total )?(?:do |de )?)?(?:terreno|lote)";
    const string Separador = @"\s*(?:[:=…]|\.\.+)?\s*";
    // Uma alternativa curta ("projeção", "lote") não deve driblar o qualificador
    // do rótulo inteiro ("área máxima de projeção", "área mínima do lote").
    const string Qualificador = @"(?<!\b(?:nao[ \p{Pd}]+|(?:minim[ao]|maxim[ao]|exigid[ao]|permitid[ao]) (?:area )?(?:d[aeo] )?))";
    const string UnidadeIncompativel = @"^\s*(?:%|(?:mm|cm|dm|m|km|ha|ft|in|yd|pes|pol)(?:\b|[²³23]))";

    // Na leitura automática, "1.200" pode ser 1,2 ou 1200. A escolha cabe ao analista.
    static bool LerMedida(string numero, string unidade, out decimal metros)
    {
        metros = 0;
        numero = numero.Replace(" ", "");
        if (numero.StartsWith('±'))
        {
            if (numero.Any(c => c is >= '1' and <= '9')) return false;
            numero = numero[1..];
        }
        if (Regex.IsMatch(numero, @"^[+-]?[1-9][0-9]{0,2}\.[0-9]{3}$") ||
            !TentarNumero(numero, out var valor) || Math.Abs(valor) > 1e20) return false;
        decimal fator = unidade.StartsWith("mm", StringComparison.Ordinal) ? .001m :
            unidade.StartsWith("cm", StringComparison.Ordinal) ? .01m : 1;
        if (unidade.EndsWith('²') || unidade.EndsWith('2')) fator *= fator;
        metros = (decimal)valor * fator;
        return metros != 0 || valor == 0;
    }

    internal static double?[] Detectar(string nome, string texto) => Detectar(nome, texto, out _);

    /// <summary>Uma linha em branco separa recortes. Cada campo exige uma única medida inequívoca,
    /// com unidade indicada na cota ou no cabeçalho. Nunca atribui papéis pela ordem dos números.</summary>
    internal static double?[] Detectar(string nome, string texto, out string[] evidencias)
    {
        var candidatos = Campos(nome).Select(_ => new Dictionary<decimal, string>()).ToArray();
        foreach (string parte in Regex.Split(texto, @"\r?\n[ \t]*\r?\n"))
        {
            var original = Regex.Replace(parte.Normalize(), @"\s+", " ").Trim();
            if (original.Length == 0) continue;
            var s = PesquisaGeral.Normalizar(original).Replace('−', '-');
            if (s.Length != original.Length) continue; // Os índices devem corresponder aos da evidência.
            string Fonte(Match m) => original.Substring(m.Index, m.Length).Trim();

            void Campo(int i, string rotulo, string unidade = Linear, decimal fator = 1)
            {
                string cabecalho = @"(?:\((?<cab>" + unidade + @")\)" + Separador + @")?";
                string padrao = @"\b" + Qualificador + "(?:" + rotulo + @")\b" + Separador + cabecalho +
                    @"(?<n>" + Numero + @")(?![.,]\d|\d)(?:\s*(?<u>" + unidade + @")" + FimUnidade + @")?";
                foreach (Match m in Regex.Matches(s, padrao))
                {
                    string cab = m.Groups["cab"].Value, u = m.Groups["u"].Value;
                    if (u.Length == 0)
                    {
                        if (cab.Length == 0 || Regex.IsMatch(s.AsSpan(m.Index + m.Length), UnidadeIncompativel)) continue;
                        u = cab;
                    }
                    else if (cab.Length > 0 && cab.TrimEnd(' ', '²', '^', '2') != u.TrimEnd(' ', '²', '^', '2')) continue;
                    if (LerMedida(m.Groups["n"].Value, u, out var v)) candidatos[i].TryAdd(v * fator, Fonte(m));
                }
            }

            switch (nome)
            {
                case "Rampa":
                    Campo(0, @"desnivel(?: total)?(?: da rampa)?|delta h|δh");
                    Campo(1, @"(?:projecao|comprimento) (?:horizontal|em planta)(?: da rampa)?|distancia horizontal");
                    break;
                case "Escada":
                    Campo(0, @"(?:profundidade do )?piso|p(?=\s*[:=])", fator: 100);
                    Campo(1, @"(?:altura do )?espelho|e(?=\s*[:=])", fator: 100);
                    break;
                case "Ocupação":
                    Campo(0, @"(?:area (?:de |da )?)?projecao(?: da edificacao)?|area projetada", Quadrada);
                    Campo(1, Terreno, Quadrada);
                    break;
                case "Aproveitamento":
                    Campo(0, @"(?:area (?:total |construida )?)?computavel", Quadrada);
                    Campo(1, Terreno, Quadrada);
                    break;
                case "Permeabilidade":
                    Campo(0, @"(?:area (?:total )?)?permeavel", Quadrada);
                    Campo(1, Terreno, Quadrada);
                    break;
                case "Iluminação":
                case "Ventilação":
                    Campo(0, nome == "Iluminação" ? @"(?:area (?:de )?)?iluminacao" :
                        @"area efetiva de ventilacao|(?:area (?:de )?)?ventilacao efetiva", Quadrada);
                    Campo(1, @"area (?:do |de )?(?:piso|ambiente)", Quadrada);
                    break;
                case "Escala":
                    Campo(0, @"(?:(?:distancia|medida|comprimento) (?:no |em )?)?papel", fator: 100);
                    foreach (Match m in Regex.Matches(s, @"\b(?:1\s*:|esc(?:ala)?\.?\s*:?\s*1\s*/)\s*(?<n>" +
                        Numero + @")(?![.,]\d|\w|\s*(?:/|%|(?:mm|cm|m)\b))"))
                        if (LerMedida(m.Groups["n"].Value, "", out var n) && n > 0) candidatos[1].TryAdd(n, Fonte(m));
                    break;
                case "Unidades":
                    if (Regex.IsMatch(s, @"[0-9]\s*(?:mm|cm|m)?\s*[×x]\s*[0-9]")) break;
                    foreach (Match m in Regex.Matches(s, InicioMedida + @"(?<n>" + Numero + @")\s*(?<u>" + Linear + @")" + FimUnidade))
                        if (LerMedida(m.Groups["n"].Value, m.Groups["u"].Value, out var valor))
                            candidatos[0].TryAdd(valor, Fonte(m));
                    break;
                case "Áreas":
                    Campo(0, @"largura(?: do retangulo)?");
                    Campo(1, @"comprimento(?: do retangulo)?");
                    foreach (Match m in Regex.Matches(s, InicioMedida + @"(?<![x×] ?)(?<a>" + Numero + @")\s*(?<u>" + Linear +
                        @")?\s*[×x]\s*(?<b>" + Numero + @")\s*(?<v>" + Linear + @")" + FimUnidade + @"(?!\s*[×x]\s*\d)"))
                    {
                        string ua = m.Groups["u"].Success ? m.Groups["u"].Value : m.Groups["v"].Value;
                        if (!LerMedida(m.Groups["a"].Value, ua, out var a) ||
                            !LerMedida(m.Groups["b"].Value, m.Groups["v"].Value, out var b)) continue;
                        candidatos[0].TryAdd(a, Fonte(m));
                        candidatos[1].TryAdd(b, Fonte(m));
                    }
                    break;
                case "Desnível":
                    Campo(0, @"(?:nivel|cota) (?:inicial|de partida|de inicio)");
                    Campo(1, @"(?:nivel|cota) (?:final|de chegada|de termino)");
                    break;
                case "Vagas":
                    Campo(0, @"area (?:considerada|de calculo|computavel para vagas)", Quadrada);
                    Campo(1, @"area por vaga|1 vaga (?:a cada|por)|1 vaga\s*/\s*(?=\d)", Quadrada);
                    foreach (Match m in Regex.Matches(s, InicioMedida + @"(?<n>" + Numero + @")\s*(?<u>" + Quadrada + @")\s*/\s*vaga\b"))
                        if (LerMedida(m.Groups["n"].Value, m.Groups["u"].Value, out var area))
                            candidatos[1].TryAdd(area, Fonte(m));
                    break;
            }
        }

        if (nome == "Rampa")
        {
            var niveis = Detectar("Desnível", texto, out var fontes);
            if (niveis is [double inicial, double final])
                candidatos[0].TryAdd(Math.Abs((decimal)final - (decimal)inicial), string.Join(" · ", fontes));
        }
        var dados = new double?[candidatos.Length];
        evidencias = new string[candidatos.Length];
        for (int i = 0; i < candidatos.Length; i++)
        {
            evidencias[i] = "";
            if (candidatos[i].Count != 1) continue;
            var (valor, fonte) = candidatos[i].Single();
            if (ErroDeSinal(nome, i, valor) != null) continue;
            dados[i] = (double)valor;
            evidencias[i] = fonte;
        }
        return dados;
    }
}
