using System.Globalization;
using System.Text;

namespace Pmvni.Revisao;

/// <summary>Alinhamento de um parágrafo do editor de texto do despacho; <see cref="Padrao"/> = o do modelo do kit.</summary>
public enum AlinhamentoRico { Padrao, Esquerda, Centro, Direita, Justificado }

/// <summary>Lista do parágrafo: marcadores ("•") ou numerada ("1.", "2."…).</summary>
public enum ListaRica { Nenhuma, Marcadores, Numerada }

/// <summary>Cor do marca-texto: as cores de realce que o Word grava em <c>w:highlight</c>.</summary>
public enum CorMarcaTexto { Nenhuma, Amarelo, Verde, Ciano, Rosa, Vermelho, Azul, Cinza }

/// <summary>Um trecho com a mesma formatação. <see cref="TamanhoPt"/> null = o tamanho do modelo.</summary>
public sealed record TrechoRico(string Texto, bool Negrito = false, bool Italico = false, bool Sublinhado = false, bool Tachado = false,
    double? TamanhoPt = null, CorMarcaTexto Marca = CorMarcaTexto.Nenhuma, string? Cor = null, string? Fonte = null, string? Posicao = null)
{
    /// <summary>Mesma formatação (para juntar trechos vizinhos).</summary>
    public bool MesmoFormato(TrechoRico o) =>
        Negrito == o.Negrito && Italico == o.Italico && Sublinhado == o.Sublinhado && Tachado == o.Tachado && TamanhoPt == o.TamanhoPt && Marca == o.Marca && Cor == o.Cor && Fonte == o.Fonte && Posicao == o.Posicao;

    public bool Simples => !Negrito && !Italico && !Sublinhado && !Tachado && TamanhoPt is null && Marca == CorMarcaTexto.Nenhuma && Cor is null && Fonte is null && Posicao is null;
}

/// <summary>Um parágrafo do editor: os trechos, o alinhamento e a lista — ou uma tabela (<see cref="Tabela"/>: linhas › células › trechos),
/// que no DOCX vira um <c>w:tbl</c> entre os parágrafos.</summary>
public sealed record ParagrafoRico(IReadOnlyList<TrechoRico> Trechos, AlinhamentoRico Alinhamento = AlinhamentoRico.Padrao, ListaRica Lista = ListaRica.Nenhuma)
{
    /// <summary>A tabela (linhas › células › trechos); null = parágrafo de texto.</summary>
    public IReadOnlyList<IReadOnlyList<IReadOnlyList<TrechoRico>>>? Tabela { get; init; }

    /// <summary>O texto do parágrafo; numa tabela, as células separadas por " | " e as linhas por "; ".</summary>
    public string Texto => Tabela is { } t
        ? string.Join("; ", t.Select(l => string.Join(" | ", l.Select(c => string.Concat(c.Select(x => x.Texto))))))
        : string.Concat(Trechos.Select(t => t.Texto));

    /// <summary>Sem texto e sem tabela.</summary>
    public bool Vazio => Tabela is null && Trechos.All(t => t.Texto.Length == 0);

    public static ParagrafoRico DeTabela(IEnumerable<IEnumerable<IEnumerable<TrechoRico>>> linhas) =>
        new([]) { Tabela = linhas.Select(l => (IReadOnlyList<IReadOnlyList<TrechoRico>>)l.Select(c => (IReadOnlyList<TrechoRico>)c.ToList()).ToList()).ToList() };

    /// <summary>Todos os trechos, inclusive os das células.</summary>
    public IEnumerable<TrechoRico> TodosOsTrechos => Tabela is { } t ? t.SelectMany(l => l.SelectMany(c => c)) : Trechos;
}

/// <summary>O texto formatado de um trecho do despacho (editor de texto da prévia, 2026-12-02): parágrafos com negrito, itálico, sublinhado,
/// tachado, tamanho, marca-texto, alinhamento e listas. É o modelo intermediário entre o editor (RichEditBox) e o DOCX
/// (<see cref="TextoRicoDocx"/>); o texto puro continua no rascunho (<see cref="TextoPlano"/>), e a formatação só vale enquanto o texto
/// puro do campo for o mesmo dela (<see cref="RascunhoDespacho.Rico"/>).</summary>
public sealed class TextoRico
{
    public TextoRico(IEnumerable<ParagrafoRico> paragrafos)
    {
        ArgumentNullException.ThrowIfNull(paragrafos);
        var lista = paragrafos.Select(Compactar).ToList();
        // Sem parágrafos vazios no fim (o editor sempre termina com uma quebra).
        while (lista.Count > 1 && lista[^1].Vazio) lista.RemoveAt(lista.Count - 1);
        if (lista.Count == 0) lista.Add(new ParagrafoRico([]));
        Paragrafos = lista;
    }

    public IReadOnlyList<ParagrafoRico> Paragrafos { get; }

    /// <summary>Compara os valores de cada trecho e célula, inclusive estilos que não aparecem no Markdown.</summary>
    public bool MesmoConteudo(TextoRico? outro)
    {
        if (ReferenceEquals(this, outro)) return true;
        if (outro is null || Paragrafos.Count != outro.Paragrafos.Count) return false;
        for (var i = 0; i < Paragrafos.Count; i++)
        {
            var a = Paragrafos[i];
            var b = outro.Paragrafos[i];
            if (a.Alinhamento != b.Alinhamento || a.Lista != b.Lista || !a.Trechos.SequenceEqual(b.Trechos)) return false;
            if (a.Tabela is null && b.Tabela is null) continue;
            if (a.Tabela is null || b.Tabela is null || a.Tabela.Count != b.Tabela.Count) return false;
            for (var l = 0; l < a.Tabela.Count; l++)
            {
                var x = a.Tabela[l];
                var y = b.Tabela[l];
                if (x.Count != y.Count) return false;
                for (var c = 0; c < x.Count; c++)
                    if (!x[c].SequenceEqual(y[c])) return false;
            }
        }
        return true;
    }

    /// <summary>O texto sem formatação, um parágrafo por linha (<c>\n</c>), sem os marcadores das listas.</summary>
    public string TextoPlano => string.Join("\n", Paragrafos.Select(p => p.Texto));

    /// <summary>Há algo além do texto puro de um parágrafo só (formatação, alinhamento, lista ou mais de um parágrafo).</summary>
    public bool TemFormatacao => Paragrafos.Count > 1
        || Paragrafos.Any(p => p.Tabela is not null || p.Alinhamento != AlinhamentoRico.Padrao || p.Lista != ListaRica.Nenhuma || p.Trechos.Any(t => !t.Simples));

    /// <summary>Os tamanhos escolhidos no editor (pt), para a validação do DOCX aceitar o <c>w:sz</c> deles.</summary>
    public IEnumerable<double> Tamanhos => Paragrafos.SelectMany(p => p.TodosOsTrechos).Select(t => t.TamanhoPt).OfType<double>().Distinct();

    public static TextoRico DeTexto(string texto) =>
        new((texto ?? "").ReplaceLineEndings("\n").Split('\n').Select(l => new ParagrafoRico(l.Length == 0 ? [] : [new TrechoRico(l)])));

    /// <summary>Apara as pontas e, se pedido, tira um ponto final. Na exigência, também se aparam os espaços
    /// antes do ponto que fica no texto, como em <see cref="ConteudoDespacho.Exigencia"/>.</summary>
    public TextoRico Aparado(bool semPontoFinal, bool apararAntesDoPonto = false)
    {
        // A pontuação e os espaços podem estar em trechos de estilos diferentes. Só a primeira
        // e a última linha de texto precisam ser aparadas. As tabelas são blocos independentes.
        var lista = Paragrafos.ToList();
        bool EmBranco(ParagrafoRico p) => p.Tabela is null && p.Trechos.All(t => string.IsNullOrWhiteSpace(t.Texto));
        while (lista.Count > 0 && EmBranco(lista[^1])) lista.RemoveAt(lista.Count - 1);
        var inicio = lista.FindIndex(p => !EmBranco(p));
        if (inicio < 0) return DeTexto("");
        if (inicio > 0) lista.RemoveRange(0, inicio);
        if (lista[0].Tabela is null)
        {
            var t = lista[0].Trechos.SkipWhile(x => string.IsNullOrWhiteSpace(x.Texto)).ToList();
            t[0] = t[0] with { Texto = t[0].Texto.TrimStart() };
            lista[0] = lista[0] with { Trechos = t };
        }
        TrechoRico? ponto = null;
        while (lista.Count > 0 && lista[^1].Tabela is null)
        {
            var trechos = lista[^1].Trechos.ToList();
            while (trechos.Count > 0)
            {
                var fim = trechos[^1].Texto.TrimEnd();
                // Exigencia também elimina espaços antes do ponto quando não há fundamento.
                if ((semPontoFinal || apararAntesDoPonto) && ponto is null && fim.EndsWith('.'))
                {
                    ponto = trechos[^1] with { Texto = "." };
                    fim = fim[..^1].TrimEnd();
                }
                if (fim.Length == 0) { trechos.RemoveAt(trechos.Count - 1); continue; }
                trechos[^1] = trechos[^1] with { Texto = fim };
                if (!semPontoFinal && ponto is not null) trechos.Add(ponto);
                lista[^1] = lista[^1] with { Trechos = trechos };
                return new TextoRico(lista);
            }
            lista.RemoveAt(lista.Count - 1);
        }
        if (!semPontoFinal && ponto is not null) lista.Add(new ParagrafoRico([ponto]));
        return new TextoRico(lista);
    }

    /// <summary>O texto numa linha só, com a formatação dos trechos (2026-12-06: os campos de uma linha, como protocolo, requerente,
    /// assunto, destinatário, título do grupo e área, também se editam no editor completo). Os parágrafos com texto ficam separados por um
    /// espaço e as pontas são aparadas, como em <see cref="TextoEditado.Normalizar"/>: o texto puro dele é o
    /// <c>TextoEditado.Normalizar(TextoPlano)</c>. Uma tabela entra como o texto dela; sem alinhamento nem lista.</summary>
    public TextoRico EmUmaLinha()
    {
        var trechos = new List<TrechoRico>();
        foreach (var p in Paragrafos.Where(p => p.Texto.Length > 0))
        {
            if (trechos.Count > 0) trechos.Add(new TrechoRico(" "));
            if (p.Tabela is not null) trechos.Add(new TrechoRico(TextoEditado.Normalizar(p.Texto)));
            else trechos.AddRange(p.Trechos.Select(t => t with { Texto = Sem(t.Texto) }));
        }
        // As pontas: espaços do começo e do fim, atravessando trechos que ficam vazios.
        while (trechos.Count > 0 && trechos[0].Texto.TrimStart().Length == 0) trechos.RemoveAt(0);
        if (trechos.Count > 0) trechos[0] = trechos[0] with { Texto = trechos[0].Texto.TrimStart() };
        while (trechos.Count > 0 && trechos[^1].Texto.TrimEnd().Length == 0) trechos.RemoveAt(trechos.Count - 1);
        if (trechos.Count > 0) trechos[^1] = trechos[^1] with { Texto = trechos[^1].Texto.TrimEnd() };
        return new TextoRico([new ParagrafoRico(trechos)]);

        // Uma quebra dentro do trecho (rara: o editor separa parágrafos) vira espaço, como no texto puro.
        static string Sem(string texto) => texto.ReplaceLineEndings(" ").Replace((char)0x2028, ' ').Replace((char)0x2029, ' ');
    }

    /// <summary>Junta trechos vizinhos com o mesmo formato e tira os vazios.</summary>
    static ParagrafoRico Compactar(ParagrafoRico p)
    {
        if (p.Tabela is { } tabela)
            return p with { Tabela = tabela.Select(l => (IReadOnlyList<IReadOnlyList<TrechoRico>>)l.Select(Juntar).ToList()).ToList() };
        return p with { Trechos = Juntar(p.Trechos) };
    }

    static IReadOnlyList<TrechoRico> Juntar(IEnumerable<TrechoRico> trechos)
    {
        var lista = new List<TrechoRico>();
        foreach (var t in trechos.Where(t => t.Texto.Length > 0))
        {
            if (lista.Count > 0 && lista[^1].MesmoFormato(t)) lista[^1] = lista[^1] with { Texto = lista[^1].Texto + t.Texto };
            else lista.Add(t);
        }
        return lista;
    }

    /// <summary>O marcador de cada parágrafo ("•", "1.", "2."…; "" fora de lista): a numeração recomeça a cada lista nova.</summary>
    public IReadOnlyList<string> Marcadores()
    {
        var m = new List<string>();
        var n = 0;
        ListaRica anterior = ListaRica.Nenhuma;
        foreach (var p in Paragrafos)
        {
            n = p.Lista == ListaRica.Numerada && anterior == ListaRica.Numerada ? n + 1 : 1;
            m.Add(p.Tabela is not null ? "" : p.Lista switch
            {
                ListaRica.Marcadores => "•",
                ListaRica.Numerada => n.ToString(CultureInfo.InvariantCulture) + ".",
                _ => "",
            });
            anterior = p.Lista;
        }
        return m;
    }

    /// <summary>Forma compacta para conferência e testes (ex.: <c>[J]**negrito** _itálico_</c>).</summary>
    public override string ToString()
    {
        var sb = new StringBuilder();
        foreach (var p in Paragrafos)
        {
            if (sb.Length > 0) sb.Append('\n');
            if (p.Tabela is not null) { sb.Append(TextoRicoMarkdown.Escrever(new TextoRico([p]))); continue; }
            if (p.Alinhamento != AlinhamentoRico.Padrao) sb.Append('[').Append(p.Alinhamento.ToString()[0]).Append(']');
            if (p.Lista != ListaRica.Nenhuma) sb.Append(p.Lista == ListaRica.Marcadores ? "• " : "# ");
            foreach (var t in p.Trechos)
            {
                var a = (t.Negrito ? "**" : "") + (t.Italico ? "_" : "") + (t.Sublinhado ? "__" : "") + (t.Tachado ? "~~" : "");
                sb.Append(a);
                if (t.TamanhoPt is { } tam) sb.Append('{').Append(tam.ToString(CultureInfo.InvariantCulture)).Append('}');
                if (t.Marca != CorMarcaTexto.Nenhuma) sb.Append("==");
                if (t.Fonte is not null) sb.Append(t.Fonte);
                if (t.Posicao is not null) sb.Append(t.Posicao);
                if (t.Cor is not null) sb.Append('{').Append(t.Cor).Append('}');
                sb.Append(t.Texto);
                if (t.Marca != CorMarcaTexto.Nenhuma) sb.Append("==");
                sb.Append(new string(a.Reverse().ToArray()));
            }
        }
        return sb.ToString();
    }

    /// <summary>Cor RGB de cada marca-texto (a mesma do Word), para o editor e a prévia.</summary>
    public static (byte R, byte G, byte B) Rgb(CorMarcaTexto c) => c switch
    {
        CorMarcaTexto.Amarelo => (0xFF, 0xFF, 0x00),
        CorMarcaTexto.Verde => (0x00, 0xFF, 0x00),
        CorMarcaTexto.Ciano => (0x00, 0xFF, 0xFF),
        CorMarcaTexto.Rosa => (0xFF, 0x00, 0xFF),
        CorMarcaTexto.Vermelho => (0xFF, 0x00, 0x00),
        CorMarcaTexto.Azul => (0x00, 0x00, 0xFF),
        CorMarcaTexto.Cinza => (0xC0, 0xC0, 0xC0),
        _ => (0xFF, 0xFF, 0xFF),
    };

    /// <summary>A marca-texto de uma cor de fundo do editor (a mais próxima das sete; branco/transparente = nenhuma).</summary>
    public static CorMarcaTexto DeRgb(byte a, byte r, byte g, byte b)
    {
        if (a < 128 || (r > 0xF0 && g > 0xF0 && b > 0xF0)) return CorMarcaTexto.Nenhuma;
        return Enum.GetValues<CorMarcaTexto>().Where(c => c != CorMarcaTexto.Nenhuma)
            .MinBy(c => { var (cr, cg, cb) = Rgb(c); return (cr - r) * (cr - r) + (cg - g) * (cg - g) + (cb - b) * (cb - b); });
    }

    /// <summary>Nome em português de cada cor (dicas e leitores de tela).</summary>
    public static string Nome(CorMarcaTexto c) => c switch
    {
        CorMarcaTexto.Amarelo => "Amarelo", CorMarcaTexto.Verde => "Verde", CorMarcaTexto.Ciano => "Azul-claro", CorMarcaTexto.Rosa => "Rosa",
        CorMarcaTexto.Vermelho => "Vermelho", CorMarcaTexto.Azul => "Azul", CorMarcaTexto.Cinza => "Cinza", _ => "Sem marca-texto",
    };
}
