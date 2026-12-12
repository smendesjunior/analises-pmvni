using System.Text.Json.Nodes;

namespace Pmvni.App.Cad;

// Comando por frase do CAD (2026-12-11): o plano que a IA devolve é uma lista de operações de uma LISTA FECHADA. Nada do que a IA
// escreve é executado como veio: cada operação é conferida aqui (nome, pontos, entidades, limites) e reescrita no formato do app; o que
// não vale é descartado com um aviso. A página mostra o plano conferido como pré-visualização e só o "Aplicar" do analista o manda de
// volta, quando é conferido de novo contra o desenho de então e aplicado inteiro ou nada.
//
// O assistente não tem operações de desenho próprias. PlanoCad.Aplicar é o ÚNICO ponto em que ele altera o desenho, e só chama o que
// o módulo já tem: DocumentoCad.Criar (CriacaoCad.cs), DocumentoCad.EditarTexto (DocumentoCad.cs) e, do módulo de edição
// (EdicaoCad.cs), Transladar, Copiar, Girar, Excluir e Desfazer. O que se espera dessas operações:
//   - cada chamada que não lança exceção registra exatamente UM passo no histórico de DocumentoCad (o "Desfazer plano" e a reversão
//     de um plano que falhou no meio chamam Desfazer() uma vez por operação aplicada);
//   - Transladar, Copiar, Girar e Excluir aceitam os ids do visor (FeicaoCad.id) e devolvem ResultadoEdicaoCad(Mensagem, Ids);
//   - FeicaoCad.movel, giravel e excluivel (EdicaoCad.MarcarEdicao) dizem o que cada entidade aceita.

/// <summary>Uma operação do plano, já conferida. <see cref="Op"/>: <c>linha</c>, <c>polilinha</c>, <c>cota</c>, <c>texto</c>,
/// <c>mover</c>, <c>copiar</c>, <c>girar</c>, <c>excluir</c> ou <c>editarTexto</c>.</summary>
internal sealed record OperacaoDoPlanoCad
{
    public required string Op { get; init; }
    public required string Descricao { get; init; }
    public double[][]? Pontos { get; init; }
    public bool Fechada { get; init; }
    public string? Tipo { get; init; }
    public double[]? Ponto { get; init; }
    public string? Texto { get; init; }
    public double? Altura { get; init; }
    public string[]? Ids { get; init; }
    public string? Id { get; init; }
    public double Dx { get; init; }
    public double Dy { get; init; }
    public double[]? Centro { get; init; }
    public double Angulo { get; init; }

    /// <summary>A operação como a página a recebe (pré-visualização) e devolve no "Aplicar": só os campos que ela usa.</summary>
    internal JsonObject ParaPagina()
    {
        static JsonArray P(double[] p) => new(p[0], p[1]);
        var o = new JsonObject { ["op"] = Op, ["descricao"] = Descricao };
        if (Pontos is not null) o["pontos"] = new JsonArray(Pontos.Select(p => (JsonNode?)P(p)).ToArray());
        if (Op == "polilinha") o["fechada"] = Fechada;
        if (Tipo is not null) o["tipo"] = Tipo;
        if (Ponto is not null) o["ponto"] = P(Ponto);
        if (Texto is not null) o["texto"] = Texto;
        if (Altura is { } h) o["altura"] = h;
        if (Ids is not null) o["ids"] = new JsonArray(Ids.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray());
        if (Id is not null) o["id"] = Id;
        if (Op is "mover" or "copiar") { o["dx"] = Dx; o["dy"] = Dy; }
        if (Op == "girar") { o["centro"] = P(Centro!); o["angulo"] = Angulo; }
        return o;
    }
}

/// <summary>O plano falhou no meio e a reversão das operações já aplicadas também falhou: o desenho pode ter ficado com parte dele
/// (a janela reenvia o modelo à página e marca o desenho como alterado).</summary>
internal sealed class PlanoCadPelaMetadeException(string mensagem, Exception causa) : InvalidOperationException(mensagem, causa);

internal static class PlanoCad
{
    internal const int MaxOperacoes = 40;
    internal const int MaxEntidades = 60;
    const int MaxVertices = 500;
    const double MaxCoordenada = 1e12;

    /// <summary>Confere as operações (vindas da IA ou devolvidas pela página no "Aplicar") e devolve as que valem, com a descrição
    /// para a tela, e um aviso para cada uma descartada.</summary>
    /// <param name="alvo">A entidade pelo id, no desenho de agora (<see cref="DocumentoCad.AlvoDoPlano"/>).</param>
    /// <param name="selecao">As entidades que o plano pode alterar (as que foram à IA); null = qualquer uma do layout.</param>
    internal static (List<OperacaoDoPlanoCad> Operacoes, List<string> Avisos) Validar(JsonArray? operacoes, string layout,
        Func<string, AlvoDoPlanoCad?> alvo, IReadOnlySet<string>? selecao)
    {
        var validas = new List<OperacaoDoPlanoCad>();
        var avisos = new List<string>();
        if (operacoes is null) return (validas, avisos);
        int numero = 0;
        foreach (var no in operacoes)
        {
            numero++;
            if (validas.Count >= MaxOperacoes)
            {
                avisos.Add($"O plano tinha operações demais: ficaram as {MaxOperacoes} primeiras.");
                break;
            }
            try
            {
                if (no is not JsonObject o) throw new ArgumentException("não é um objeto.");
                validas.Add(Conferir(o, layout, alvo, selecao));
            }
            catch (ArgumentException e) { avisos.Add($"Operação {numero} descartada: {e.Message}"); }
        }
        return (validas, avisos);
    }

    static OperacaoDoPlanoCad Conferir(JsonObject o, string layout, Func<string, AlvoDoPlanoCad?> alvo, IReadOnlySet<string>? selecao)
    {
        var op = GeometriaDaIaCad.Texto(o["op"]) ?? throw new ArgumentException("falta o nome da operação.");
        AlvoDoPlanoCad Entidade(string id)
        {
            var a = alvo(id) ?? throw new ArgumentException($"a entidade {GeometriaDaIaCad.Limpo(id, 40)} não existe no desenho.");
            if (a.Layout != layout) throw new ArgumentException($"a entidade {a.Id} está em outro layout.");
            if (selecao is not null && !selecao.Contains(a.Id)) throw new ArgumentException($"a entidade {a.Id} não está na seleção.");
            return a;
        }
        // As entidades da operação; "pode" diz o que a edição aceita nelas (uma recusada descarta a operação, com o motivo).
        AlvoDoPlanoCad[] Entidades(Func<AlvoDoPlanoCad, bool> pode, string verbo)
        {
            var ids = (o["ids"] as JsonArray)?.Select(GeometriaDaIaCad.Texto).Where(s => s is not null).Select(s => s!).Distinct(StringComparer.Ordinal).ToArray() ?? [];
            if (ids.Length == 0) throw new ArgumentException("faltam as entidades (ids).");
            if (ids.Length > MaxEntidades) throw new ArgumentException($"mais de {MaxEntidades} entidades numa operação.");
            var es = ids.Select(Entidade).ToArray();
            if (es.FirstOrDefault(e => !pode(e)) is { } recusada)
                throw new ArgumentException($"a entidade {recusada.Id} ({recusada.Tipo}) não pode ser {verbo} (camada travada, plano inclinado ou tipo sem suporte).");
            return es;
        }
        (double Dx, double Dy) Deslocamento()
        {
            if (Coordenada(o["dx"]) is not { } dx || Coordenada(o["dy"]) is not { } dy) throw new ArgumentException("faltam dx e dy.");
            if (dx == 0 && dy == 0) throw new ArgumentException("o deslocamento é zero.");
            return (dx, dy);
        }
        static string Quantas(int n) => n == 1 ? "1 entidade" : n + " entidades";
        static string Delta(double dx, double dy) => $"Δx = {GeometriaDaIaCad.Fmt(dx)}, Δy = {GeometriaDaIaCad.Fmt(dy)}";

        switch (op)
        {
            case "linha":
            {
                var p = Pontos(o["pontos"], 2, 2);
                return new() { Op = op, Pontos = p, Descricao = $"Criar linha de {Par(p[0])} a {Par(p[1])}, com {GeometriaDaIaCad.Fmt(GeometriaDaIaCad.Dist(p[0], p[1]))} de comprimento" };
            }
            case "polilinha":
            {
                bool fechada = o["fechada"] is JsonValue v && v.TryGetValue<bool>(out var sim) && sim;
                var p = Pontos(o["pontos"], 2, MaxVertices);
                if (fechada && p.Length > 2 && Mesmo(p[0], p[^1])) p = p[..^1];
                if (fechada && p.Distinct(new MesmoPonto()).Take(3).Count() < 3) throw new ArgumentException("um contorno fechado precisa de três vértices distintos.");
                return new()
                {
                    Op = op, Pontos = p, Fechada = fechada,
                    Descricao = $"Criar polilinha {(fechada ? "fechada" : "aberta")} com {p.Length} vértices, a partir de {Par(p[0])}",
                };
            }
            case "cota":
            {
                var tipo = GeometriaDaIaCad.Texto(o["tipo"]) ?? "alinhada";
                if (tipo is not ("alinhada" or "linear")) throw new ArgumentException("o tipo da cota deve ser alinhada ou linear.");
                var p = Pontos(o["pontos"], 3, 3);
                return new() { Op = op, Tipo = tipo, Pontos = p, Descricao = $"Criar cota {tipo} entre {Par(p[0])} e {Par(p[1])}" };
            }
            case "texto":
            {
                var ponto = PontoValido(o["ponto"]) ?? throw new ArgumentException("falta o ponto de inserção do texto.");
                var texto = GeometriaDaIaCad.Texto(o["texto"]) ?? throw new ArgumentException("falta o texto.");
                if (texto.Length > 2000) throw new ArgumentException("texto com mais de 2.000 caracteres.");
                double? altura = null;
                if (o["altura"] is not null)
                    altura = GeometriaDaIaCad.Numero(o["altura"]) is { } h && h > 0 && h <= MaxCoordenada ? h : throw new ArgumentException("a altura do texto deve ser maior que zero.");
                return new() { Op = op, Ponto = ponto, Texto = texto, Altura = altura, Descricao = $"Inserir o texto «{GeometriaDaIaCad.Limpo(texto, 60)}» em {Par(ponto)}" };
            }
            case "mover":
            {
                var es = Entidades(e => e.Movel, "movida");
                var (dx, dy) = Deslocamento();
                return new() { Op = op, Ids = es.Select(e => e.Id).ToArray(), Dx = dx, Dy = dy, Descricao = $"Mover {Quantas(es.Length)}: {Delta(dx, dy)}" };
            }
            case "copiar":
            {
                var es = Entidades(e => e.Movel, "copiada");
                var (dx, dy) = Deslocamento();
                return new() { Op = op, Ids = es.Select(e => e.Id).ToArray(), Dx = dx, Dy = dy, Descricao = $"Copiar {Quantas(es.Length)}: {Delta(dx, dy)}" };
            }
            case "girar":
            {
                var es = Entidades(e => e.Giravel, "girada");
                var centro = PontoValido(o["centro"]) ?? throw new ArgumentException("falta o centro do giro.");
                if (GeometriaDaIaCad.Numero(o["angulo"]) is not { } angulo || angulo == 0 || Math.Abs(angulo) >= 360)
                    throw new ArgumentException("o ângulo do giro deve ser diferente de zero e menor que 360 graus.");
                return new()
                {
                    Op = op, Ids = es.Select(e => e.Id).ToArray(), Centro = centro, Angulo = angulo,
                    Descricao = $"Girar {Quantas(es.Length)} em {GeometriaDaIaCad.Fmt(angulo)}° em torno de {Par(centro)}",
                };
            }
            case "excluir":
            {
                var es = Entidades(e => e.Excluivel, "excluída");
                return new() { Op = op, Ids = es.Select(e => e.Id).ToArray(), Descricao = $"Excluir {Quantas(es.Length)}" };
            }
            case "editarTexto":
            {
                var id = GeometriaDaIaCad.Texto(o["id"]) ?? throw new ArgumentException("falta a entidade (id).");
                var e = Entidade(id);
                if (!e.Editavel) throw new ArgumentException($"a entidade {e.Id} ({e.Tipo}) não tem texto editável.");
                var texto = GeometriaDaIaCad.Texto(o["texto"]) ?? throw new ArgumentException("falta o texto novo.");
                if (texto.Length > 8000) throw new ArgumentException("texto com mais de 8.000 caracteres.");
                return new() { Op = op, Id = e.Id, Texto = texto, Descricao = $"Trocar o texto «{GeometriaDaIaCad.Limpo(e.TextoAtual, 40)}» por «{GeometriaDaIaCad.Limpo(texto, 60)}»" };
            }
            default:
                throw new ArgumentException($"«{GeometriaDaIaCad.Limpo(op, 30)}» não está na lista de operações permitidas.");
        }
    }

    static string Par(double[] p) => $"({GeometriaDaIaCad.Fmt(p[0])}; {GeometriaDaIaCad.Fmt(p[1])})";
    static bool Mesmo(double[] a, double[] b) => a[0] == b[0] && a[1] == b[1];

    sealed class MesmoPonto : IEqualityComparer<double[]>
    {
        public bool Equals(double[]? a, double[]? b) => a is not null && b is not null && Mesmo(a, b);
        public int GetHashCode(double[] p) => HashCode.Combine(p[0], p[1]);
    }

    static double? Coordenada(JsonNode? no) => GeometriaDaIaCad.Numero(no) is { } v && Math.Abs(v) <= MaxCoordenada ? v : null;

    static double[]? PontoValido(JsonNode? no) =>
        GeometriaDaIaCad.Ponto(no) is { } p && Math.Abs(p[0]) <= MaxCoordenada && Math.Abs(p[1]) <= MaxCoordenada ? p : null;

    static double[][] Pontos(JsonNode? no, int minimo, int maximo)
    {
        if (no is not JsonArray lista) throw new ArgumentException("faltam os pontos.");
        if (lista.Count < minimo || lista.Count > maximo)
            throw new ArgumentException(minimo == maximo ? $"a operação pede {minimo} pontos." : $"a operação pede de {minimo} a {maximo} pontos.");
        var pontos = lista.Select(p => PontoValido(p) ?? throw new ArgumentException("há um ponto inválido (use [x, y] em unidades do desenho).")).ToArray();
        for (int i = 1; i < pontos.Length; i++)
            if (Mesmo(pontos[i - 1], pontos[i])) throw new ArgumentException("dois pontos consecutivos coincidem.");
        return pontos;
    }

    /// <summary>Aplica o plano conferido ao desenho, inteiro ou nada: se uma operação falha, as anteriores são desfeitas
    /// (<see cref="Desfazer"/>) e a exceção segue. Devolve quantos passos entraram no histórico do desenho (um por operação), a
    /// última entidade criada, se o plano terminou criando uma (a página a seleciona), e o que a edição avisou (entidades que ela
    /// deixou como estavam). Chamado dentro da trava de operação do CAD: é o único ponto em que o assistente altera o desenho.</summary>
    internal static (int Passos, string? Criada, List<string> Notas) Aplicar(DocumentoCad doc, IReadOnlyList<OperacaoDoPlanoCad> operacoes, string layout)
    {
        int passos = 0;
        string? criada = null;
        var notas = new List<string>();
        void Notar(ResultadoEdicaoCad resultado)
        {
            // A edição segue com as entidades que aceitou e diz, na frase dela, quantas ficaram como estavam.
            if (resultado.Mensagem.Contains("como estava", StringComparison.Ordinal)) notas.Add(resultado.Mensagem);
        }
        try
        {
            foreach (var op in operacoes)
            {
                criada = null;
                switch (op.Op)
                {
                    case "linha": criada = doc.Criar("linha", layout, op.Pontos!); break;
                    case "polilinha": criada = doc.Criar(op.Fechada ? "poligono" : "polilinha", layout, op.Pontos!); break;
                    case "cota": criada = doc.Criar(op.Tipo == "linear" ? "cotaLinear" : "cotaAlinhada", layout, op.Pontos!); break;
                    case "texto": criada = doc.Criar("texto", layout, [op.Ponto!], op.Texto, op.Altura); break;
                    case "mover": Notar(doc.Transladar(op.Ids!, op.Dx, op.Dy)); break;
                    case "copiar": Notar(doc.Copiar(op.Ids!, op.Dx, op.Dy)); break;
                    case "girar": Notar(doc.Girar(op.Ids!, op.Centro![0], op.Centro![1], op.Angulo)); break;
                    case "excluir": Notar(doc.Excluir(op.Ids!)); break;
                    case "editarTexto": doc.EditarTexto(op.Id!, op.Texto!); break;
                    default: throw new InvalidOperationException("Operação fora da lista do plano: " + op.Op);
                }
                passos++;
            }
        }
        catch (Exception falha)
        {
            try { Desfazer(doc, passos); }
            catch (Exception e)
            {
                throw new PlanoCadPelaMetadeException(falha.Message + " Parte do plano pode ter ficado no desenho (" + e.Message + "): confira antes de salvar.", falha);
            }
            throw;
        }
        return (passos, criada, notas);
    }

    /// <summary>Desfaz os <paramref name="passos"/> mais recentes do histórico do desenho (os de um plano recém-aplicado).</summary>
    internal static void Desfazer(DocumentoCad doc, int passos)
    {
        for (int i = 0; i < passos; i++) doc.Desfazer();
    }
}
