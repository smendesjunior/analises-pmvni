using System.Globalization;


namespace Pmvni.Composicao.Kit;

/// <summary>2026-12-06: o relatório comparativo de projetos (Relatórios › Comparar projetos). Usa o mesmo pacote e o mesmo modelo oficial
/// (rev. 18, arquivos travados por hash): com <c>config.tipo = "comparativo"</c> no dados.json, o <see cref="RelatorioRenderer"/> troca no molde
/// o título, os rótulos dos cartões e as etiquetas (IGUAL, DIFERENTE, NÃO VERIFICADO) e acrescenta as seções Objeto da comparação e Pares
/// comparados (bloco <c>comparativo</c> do dados.json). As situações continuam as do relatório (ATENDE, DIVERGENCIA_INTERNA, NAO_COMPROVADO…),
/// e a edição, o histórico e a conferência funcionam como no relatório de análise. As seções da análise técnica (localização, índices,
/// diagrama, iluminação) são opcionais no molde e ficam fora do comparativo.</summary>
public static class Comparativo
{
    public const string Tipo = "comparativo";

    /// <summary>O dados.json é de um relatório comparativo (<c>config.tipo</c>).</summary>
    public static bool Eh(IReadOnlyDictionary<string, object?> dados) =>
        Dados.Obter(dados, "config") is IReadOnlyDictionary<string, object?> config && Equals(Dados.Obter(config, "tipo"), Tipo);

    /// <summary>As etiquetas do comparativo, pela situação do item (a cor é a mesma do relatório de análise).</summary>
    public static IReadOnlyDictionary<string, (string Texto, string Cor)> Sit { get; } = Montar();

    static Dictionary<string, (string Texto, string Cor)> Montar()
    {
        var sit = new Dictionary<string, (string Texto, string Cor)>(Situacoes.Sit, StringComparer.Ordinal)
        {
            ["ATENDE"] = ("IGUAL", "g"),
            ["NAO_ATENDE"] = ("DIFERENTE", "r"),
            ["NAO_COMPROVADO"] = ("NÃO VERIFICADO", "a"),
            ["DIVERGENCIA_INTERNA"] = ("DIFERENTE", "o"),
            ["CONTA_CONFERE"] = ("IGUAL", "g"),
            ["PENDENTE"] = ("NÃO VERIFICADO", "a"),
            ["DIVERGENCIA"] = ("DIFERENTE", "o"),
        };
        return sit;
    }

    public static string Pill(object? k)
    {
        if (k is not string s || !Sit.TryGetValue(s, out var t))
            throw new MoldeErro("Situação desconhecida: " + PythonTexto.Repr(k) + " (use " + string.Join(", ", Sit.Keys) + ")");
        return "<span class=\"pill " + t.Cor + "\"><i></i>" + t.Texto + "</span>";
    }

    /// <summary>Os filtros do molde com as etiquetas do comparativo.</summary>
    public static IReadOnlyDictionary<string, Func<object?, object?>> Filtros { get; } =
        new Dictionary<string, Func<object?, object?>>(Kit.Filtros.Todos, StringComparer.Ordinal)
        {
            ["pill"] = v => new Seguro(Pill(v)),
            ["pill_vao"] = v => new Seguro(Pill(v)),
        };

    /// <summary>A contagem no alto das diferenças: "IGUAL 3 • DIFERENTE 5 • NÃO VERIFICADO 1".</summary>
    public static string Resumo(IEnumerable<object?> itens)
    {
        var lista = itens.ToList();
        int Conta(params string[] k) => lista.Count(i => k.Contains(Dados.Exigir(i, "situacao") as string));
        string Parte(string rotulo, int n) => rotulo + " " + n.ToString(CultureInfo.InvariantCulture);
        var partes = new List<string>
        {
            Parte("IGUAL", Conta("ATENDE")),
            Parte("DIFERENTE", Conta("DIVERGENCIA_INTERNA", "NAO_ATENDE")),
        };
        if (Conta("NAO_COMPROVADO") != 0) partes.Add(Parte("NÃO VERIFICADO", Conta("NAO_COMPROVADO")));
        if (Conta("DECISAO_DO_ANALISTA") != 0) partes.Add(Parte(Situacoes.Sit["DECISAO_DO_ANALISTA"].Texto, Conta("DECISAO_DO_ANALISTA")));
        return string.Join(" • ", partes);
    }

    /// <summary>Estilo das seções novas (o CSS oficial não muda: estas regras vão no &lt;style&gt; do próprio molde).</summary>
    const string Estilo = """
        .cmp-lados { margin:4px 0 10px; }
        .cmp-lado { border:1px solid #DDE4EB; border-radius:9px; padding:7px 10px; break-inside:avoid; }
        .cmp-lado p { margin:2px 0; }
        .cmp-res { margin:8px 0 12px; }
        .tb.cmp td { font-size:7.3pt; overflow-wrap:anywhere; }
        .tb.cmp td.nm b { font-size:8pt; }
        </style>
        """;

    const string Secoes = """
        {# ───────────────────── OBJETO DA COMPARAÇÃO E PARES ───────────────────── #}
        {% if comparativo %}
        <div class="sec"><div><h2>OBJETO DA COMPARAÇÃO</h2>{% if comparativo.objetivo %}<p>{{ comparativo.objetivo }}</p>{% endif %}</div>{% if comparativo.resultado %}<div class="tag">RESULTADO: <b>{{ comparativo.resultado }}</b></div>{% endif %}</div>
        <div class="two cmp-lados"><div class="cmp-lado"><div class="lbl">PROJETO A{% if comparativo.projeto_a.rotulo %} — {{ comparativo.projeto_a.rotulo }}{% endif %}</div>{% if comparativo.projeto_a.descricao %}<p>{{ comparativo.projeto_a.descricao }}</p>{% endif %}{% for p in comparativo.projeto_a.pecas %}<p class="m">{{ p }}</p>{% endfor %}</div>
        <div class="cmp-lado"><div class="lbl">PROJETO B{% if comparativo.projeto_b.rotulo %} — {{ comparativo.projeto_b.rotulo }}{% endif %}</div>{% if comparativo.projeto_b.descricao %}<p>{{ comparativo.projeto_b.descricao }}</p>{% endif %}{% for p in comparativo.projeto_b.pecas %}<p class="m">{{ p }}</p>{% endfor %}</div></div>
        {% if comparativo.pares %}
        <div class="sec"><div><h2>PARES COMPARADOS</h2><p>Cada prancha ou documento do projeto A ao lado do correspondente no projeto B, com o resultado da conferência visual, do texto e das cotas.</p></div>{% if comparativo.resumo_pares %}<div class="tag">{{ comparativo.resumo_pares }}</div>{% endif %}</div>
        <table class="tb cmp"><colgroup><col style="width:7%"><col style="width:17%"><col style="width:17%"><col style="width:14%"><col style="width:14%"><col style="width:14%"><col style="width:17%"></colgroup>
        <thead><tr><th>PAR</th><th>PROJETO A</th><th>PROJETO B</th><th>VISUAL</th><th>TEXTO</th><th>COTAS</th><th>RESULTADO</th></tr></thead><tbody>
        {% for p in comparativo.pares %}<tr class="{{ p.situacao|cor }}{% if loop.even %} z{% endif %}"><td class="nm"><b>{{ p.id }}</b></td><td>{{ p.a }}</td><td>{{ p.b }}</td><td>{{ p.visual }}</td><td>{{ p.texto }}</td><td>{{ p.cotas }}</td><td>{{ p.situacao|pill }}{% if p.resumo %}<div class="st">{{ p.resumo }}</div>{% endif %}</td></tr>
        {% endfor %}</tbody></table>
        {% endif %}
        {% endif %}

        {# ───────────────────────── ANÁLISE ───────────────────────── #}
        """;

    /// <summary>As trocas no molde oficial (texto já com \n). Cada trecho tem de existir no molde: se a revisão mudar e algum sumir, o render
    /// falha com o trecho que faltou (os testes conferem).</summary>
    public static readonly IReadOnlyList<(string De, string Para)> Trocas =
    [
        ("<title>Relatório Técnico de Análise — {{ capa.processo }}</title>", "<title>Relatório Comparativo de Projetos — {{ capa.processo }}</title>"),
        ("\"RELATÓRIO TÉCNICO  •  PÁGINA \"", "\"RELATÓRIO COMPARATIVO  •  PÁGINA \""),
        ("</style>\n</head>", Estilo.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n</head>"),
        ("<h1>RELATÓRIO TÉCNICO<br>DE ANÁLISE</h1>", "<h1>RELATÓRIO<br>COMPARATIVO</h1>"),
        ("<b>PONTOS A CONFIRMAR</b>", "<b>PRINCIPAIS DIFERENÇAS</b>"),
        ("{# ───────────────────────── ANÁLISE ───────────────────────── #}\n", Secoes.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n"),
        ("<h2>ANÁLISE</h2><p>Conferência técnica de cada item, com a situação encontrada, a providência e a base legal.</p>",
            "<h2>DIFERENÇAS ENCONTRADAS</h2><p>Cada diferença entre os projetos (visual, de texto ou de cota), onde está em cada um e o que fazer. Os pares iguais vêm no fim.</p>"),
        ("<div class=\"lbl\">VERIFICAÇÃO TÉCNICA</div>", "<div class=\"lbl\">O QUE FOI COMPARADO</div>"),
        ("<div class=\"lbl\">BASE LEGAL</div>", "<div class=\"lbl\">NO PROJETO A</div>"),
        ("<div class=\"lbl\">REFERÊNCIA NO PROJETO</div>", "<div class=\"lbl\">NO PROJETO B</div>"),
        ("<h2>FONTES E REFERÊNCIAS</h2><p>Documentos do processo, legislação e bases consultadas.</p>",
            "<h2>ARQUIVOS COMPARADOS</h2><p>Os arquivos de cada projeto e as ferramentas usadas na comparação.</p>"),
        ("<p>Situação do processo nesta {{ capa.rotulo_data|lower }}.</p>", "<p>Os projetos estão iguais? Resultado da comparação.</p>"),
    ];

    /// <summary>Aplica as <see cref="Trocas"/> ao molde oficial.</summary>
    public static string AplicarAoMolde(string fonte)
    {
        foreach (var (de, para) in Trocas)
        {
            if (!fonte.Contains(de, StringComparison.Ordinal))
                throw new MoldeErro("O modelo oficial não tem o trecho esperado pelo relatório comparativo: " + de);
            fonte = fonte.Replace(de, para, StringComparison.Ordinal);
        }
        return fonte;
    }
}
