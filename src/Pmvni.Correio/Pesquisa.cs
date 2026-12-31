using System.Globalization;
using System.Text.RegularExpressions;
using Pmvni.Revisao;

namespace Pmvni.Correio;

public enum AlcancePesquisa { Pasta, Conta, Todas }
public sealed partial record Pesquisa(ConsultaRemota Remota, string? Pasta = null, string? Etiqueta = null,
    string? Responsavel = null, string? Arquivo = null, string? Processo = null, bool Anexos = false, string? Estado = null)
{
    // null distingue a pesquisa digitada de uma pasta virtual sem analista escolhido.
    public EtiquetaAnalista[]? Analistas { get; init; }
    // Uma etiqueta da lateral é identificada pela chave remota dentro da conta.
    // Ela não é uma pesquisa por nome nem muda o filtro de Meus processos.
    internal EtiquetaAnalista? EtiquetaExata { get; init; }

    // Um estado local vazio é uma resposta completa. Não existe equivalente
    // IMAP para um prazo ou um adiamento deste computador.
    internal PreferenciaConversa[]? Marcadas { get; private init; }
    internal Pesquisa ComEstadosDe(Preferencias opcoes, DateTimeOffset agora) =>
        Preferencias.CorrespondeAoEstado(null, Estado, agora) == null ? this :
        this with { Marcadas = opcoes.Conversas.Where(p => Preferencias.CorrespondeAoEstado(p, Estado, agora) == true).ToArray() };

    internal bool IncluiConta(string id) =>
        Marcadas == null || Marcadas.Any(p => p.Referencia == null || p.Referencia.Value.ContaId == id);

    // Ao editar, mantenha as aspas das palavras livres e os operadores sem
    // campo próprio. Assim "de:ana" continua texto literal ao alterar outro filtro.
    internal static (Dictionary<string, string> Campos, List<string> Termos, bool Anexos, bool Estrela, bool NaoLidas)
        Separar(string consulta, bool paraFormulario)
    {
        var campos = new Dictionary<string, string>();
        var termos = new List<string>();
        bool anexos = false, estrela = false, naoLidas = false;
        foreach (Match token in Palavras().Matches(consulta.Trim()))
        {
            var chave = token.Groups[1].Value.ToLowerInvariant();
            var valor = token.Groups[2].Value.Trim('"').Trim();
            if (paraFormulario && (chave == "estado" || valor.Length == 0))
            {
                termos.Add(token.Value);
                continue;
            }
            if (valor.Length == 0) continue;
            if (chave is "tem" or "é" or "is" or "e" or "estado") valor = valor.ToLowerInvariant();
            switch (chave)
            {
                case "tem" when valor is "anexo" or "anexos": anexos = true; break;
                case "é" or "is" or "e" when valor is "estrela" or "sinalizado" or "starred": estrela = true; break;
                case "é" or "is" or "e" when valor is "nao-lido" or "não-lido" or "unread": naoLidas = true; break;
                case "de" or "para" or "assunto" or "conteúdo" or "conteudo" or "pasta" or "responsável" or "responsavel"
                  or "etiqueta" or "arquivo" or "processo" or "desde" or "até" or "ate" or "estado":
                    campos[chave.Replace('á', 'a').Replace('ú', 'u').Replace('é', 'e')] = valor;
                    break;
                default: termos.Add(!paraFormulario && chave == "" ? valor : token.Value); break;
            }
        }
        return (campos, termos, anexos, estrela, naoLidas);
    }

    public static Pesquisa Interpretar(string consulta)
    {
        var (campos, termos, anexos, estrela, naoLidas) = Separar(consulta, paraFormulario: false);
        string? Campo(string nome) => campos.GetValueOrDefault(nome);
        DateTime? Data(string nome)
        {
            if (Campo(nome) is not { } data) return null;
            if (DateTime.TryParseExact(data, ["d/M/yyyy", "yyyy-MM-dd"], CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var d) && d < DateTime.MaxValue.Date) return d;
            throw new FormatException("Use uma data como 31/12/2026.");
        }
        var desde = Data("desde");
        var antes = Data("ate")?.AddDays(1);
        if (desde >= antes) throw new FormatException("Confira a ordem das datas.");
        return new(new(termos.Count == 0 ? null : string.Join(' ', termos), Campo("de"), Campo("para"), Campo("assunto"),
            Campo("conteudo"), desde, antes, naoLidas, estrela), Campo("pasta"), Campo("etiqueta"), Campo("responsavel"),
            Campo("arquivo"), Campo("processo"), anexos, Campo("estado"));
    }

    public IEnumerable<string> Realce => new[] { Remota.Texto, Remota.Assunto, Remota.Corpo, Remota.De, Remota.Para,
        Arquivo, Processo, Responsavel, Etiqueta }.OfType<string>().Where(v => v.Length > 0);

    // Texto, períodos e endereços são decididos por SEARCH no IMAP. Predicados de metadados
    // só são avaliados após calcular as etiquetas herdadas.
    public bool Aceita(Cartao c)
    {
        var m = c.Mensagem;
        if (EtiquetaExata is { } exata && !exata.Corresponde(c)) return false;
        if (Analistas is { Length: > 0 } filtros && !filtros.Any(f => f.Corresponde(c))) return false;
        if (Remota.NaoLidas && m.Lida || Remota.Estrela && !m.Estrela) return false;
        if (Anexos && m.Anexos.Length == 0 || Arquivo != null && !m.Anexos.Any(a => Contem(a.Nome, Arquivo))) return false;
        if (Pasta != null && !Contem(m.Chave.Pasta, Pasta)) return false;
        if (Processo is { } proc && (c.Processo is not { } p ||
            !(proc == "*" || p == AnexosDoCorreio.DoAssunto(proc) || int.TryParse(proc, out var n) && p.Numero == n))) return false;
        if (Etiqueta != null && !c.Marcas.Any(e => Nome(e, Etiqueta))) return false;
        if (Responsavel != null && !c.Marcas.Any(e => e.Etiqueta.Tipo == TipoEtiqueta.Responsavel && Nome(e, Responsavel))) return false;
        return true;
        static bool Nome(Marca m, string nome) => Contem(m.Etiqueta.Nome, nome) || m.Etiqueta.Chave.Equals(nome, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool Contem(string s, string termo) => CultureInfo.GetCultureInfo("pt-BR").CompareInfo
        .IndexOf(s, termo, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    [GeneratedRegex(@"(?:(\p{L}+):)?(""[^""]*""|[^\s]+)", RegexOptions.CultureInvariant)]
    private static partial Regex Palavras();
}

// Pasta vazia representa uma conta cuja lista de pastas ainda não chegou.
// Esse marcador nunca é enviado ao servidor como nome de pasta.
public sealed record CursorPesquisa(string ContaId, string Pasta, uint? Validade, uint? Antes, bool PorEtiqueta = false)
{
    internal PreferenciaConversa[]? Diretas { get; init; }
    internal ConsultaRemota? Conversa { get; init; }
    internal bool Cabecalhos { get; init; }
}

public sealed record ResultadoPesquisa(IReadOnlyList<Resumo> Itens, IReadOnlyList<string> Avisos)
{
    public IReadOnlyList<CursorPesquisa> Proximas { get; init; } = [];
    public bool HerancaLimitada { get; init; }
    public bool ConferindoHistorico { get; init; }
    internal bool ProximaEtapaAutomatica { get; init; }
    public bool Parcial => ConferindoHistorico || HerancaLimitada || Avisos.Count > 0 || Proximas.Count > 0;
}

/// <summary>Consultas por conta paralelas limitadas. As pastas de cada conta usam a mesma fila.</summary>
public static class Buscador
{
    public const int PorPagina = 75;
    const int ContasPorEtapa = 3, ConsultasPorConta = 4, ConsultasAutomaticasPorConta = 16, ResumosPorConta = 2 * PorPagina;
    static readonly TimeSpan PrazoPorPasta = TimeSpan.FromSeconds(30);

    // Cada entrega contém um lote de uma conta e a posição de todas as contas.
    // Se o usuário abrir uma mensagem, a volta pode retomar até a pasta em trânsito.
    internal static async IAsyncEnumerable<ResultadoPesquisa> EtapasPesquisaAsync(IEnumerable<ICorreioRemoto> sessoes,
        Pesquisa pesquisa, string? pasta, IReadOnlyList<CursorPesquisa>? continuacao,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var filtros = pesquisa.Analistas;
        bool acompanhar = AcompanhamentoDireto(pesquisa, pasta);
        bool textual = filtros == null && pesquisa.EtiquetaExata == null && pesquisa.Marcadas == null &&
            pesquisa.Remota is { Texto: not null } or { De: not null } or { Para: not null } or
                { Assunto: not null } or { Corpo: not null };
        if (filtros == null && !acompanhar && !textual)
        {
            yield return await BuscarAsync(sessoes, pesquisa, pasta, ct, continuacao).ConfigureAwait(false);
            yield break;
        }
        ct.ThrowIfCancellationRequested();
        // O IMAP TEXT pode varrer gigabytes antes de responder. Entregue primeiro
        // os cabeçalhos e mantenha o cursor de TEXT mesmo ao sair para ler um resultado.
        bool antecipar = textual && pesquisa.Remota is { Texto: not null, Corpo: null };
        if (textual) sessoes = sessoes.Select(ConsultaEmSegundoPlano.Para);
        var (contas, fila) = Preparar(sessoes, pesquisa, pasta, continuacao, filtros);
        if (fila.Length == 0)
        {
            yield return new([], []);
            yield break;
        }
        var pendentes = fila.ToDictionary(g => g.Key, IReadOnlyList<CursorPesquisa> (g) =>
            antecipar && continuacao == null && pasta != null ? ComCabecalhos(g).ToArray() : g.ToArray());
        var vistas = antecipar ? new HashSet<Chave>() : null;
        var proximas = new Queue<(string Id, int Consultas, int Resumos)>(fila.Select(g => (g.Key, 0, 0)));
        var ativas = new Dictionary<Task<ResultadoPesquisa>, (string Id, int Consultas, int Resumos)>();
        using var vida = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bool falhou = false;
        try
        {
            while (proximas.Count != 0 || ativas.Count != 0)
            {
                ct.ThrowIfCancellationRequested();
                while (ativas.Count < ContasPorEtapa && proximas.TryDequeue(out var vez))
                {
                    var chaves = filtros?.Where(f => f.ContaId == vez.Id).Select(f => f.Chave).Distinct().ToArray();
                    var tarefa = BuscarNaContaAsync(contas[vez.Id], pendentes[vez.Id], pesquisa, pasta, chaves,
                        vida.Token, null, PrazoPorPasta, maximoConsultas: acompanhar ? ConsultasPorConta : 1,
                        maximoResumos: acompanhar ? ResumosPorConta : ResumosPorConta - vez.Resumos,
                        antecipar: antecipar);
                    ativas.Add(tarefa, vez);
                }
                var pronta = await Task.WhenAny(ativas.Keys).ConfigureAwait(false);
                ativas.Remove(pronta, out var atual);
                var lote = await pronta.ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                var anterior = pendentes[atual.Id][0];
                pendentes[atual.Id] = lote.Proximas;
                falhou |= lote.Avisos.Count != 0;

                if (vistas != null) lote = lote with { Itens = lote.Itens.Where(m => vistas.Add(m.Chave)).ToArray() };
                int resumos = atual.Resumos + lote.Itens.Count, consultas = atual.Consultas + 1;
                // As referências locais já delimitam o trabalho. Um FETCH expirado
                // devolve o mesmo cursor. Guarde-o e as buscas de movidas para retomada.
                // Na varredura de Meus processos limite também as pastas sem resultados.
                bool continuar = acompanhar
                    ? lote.Proximas.FirstOrDefault() is { Diretas: not null } proxima && proxima != anterior
                    : lote.Avisos.Count == 0 && lote.Proximas.Count > 0 &&
                        resumos < ResumosPorConta && consultas < ConsultasAutomaticasPorConta;
                if (continuar) proximas.Enqueue((atual.Id, consultas, resumos));

                var cursores = pendentes.Values.SelectMany(p => p).ToArray();
                yield return lote with
                {
                    Proximas = cursores,
                    ProximaEtapaAutomatica = proximas.Count != 0 || ativas.Count != 0,
                    HerancaLimitada = pesquisa.Etiqueta != null || pesquisa.Responsavel != null ||
                        filtros is { Length: > 0 } && (cursores.Length != 0 || falhou)
                };
            }
        }
        finally
        {
            // A enumeração também pode terminar por navegação ou troca de conta.
            vida.Cancel();
            try { await Task.WhenAll(ativas.Keys).ConfigureAwait(false); }
            catch (OperationCanceledException) when (vida.IsCancellationRequested) { }
        }
    }

    public static Task<ResultadoPesquisa> BuscarAsync(IEnumerable<ICorreioRemoto> sessoes,
        Pesquisa pesquisa, string? pasta, CancellationToken ct, IReadOnlyList<CursorPesquisa>? continuacao = null) =>
        BuscarPaginaAsync(sessoes, pesquisa, pasta, ct, continuacao,
            pesquisa.Analistas != null || AcompanhamentoDireto(pesquisa, pasta)
                ? PrazoPorPasta : TimeSpan.FromSeconds(continuacao == null ? 4 : 15));

    static (Dictionary<string, ICorreioRemoto> Contas, IGrouping<string, CursorPesquisa>[] Fila) Preparar(
        IEnumerable<ICorreioRemoto> sessoes, Pesquisa pesquisa, string? pasta, IReadOnlyList<CursorPesquisa>? continuacao,
        EtiquetaAnalista[]? filtros)
    {
        var porChave = filtros is { Length: > 0 };
        var contas = sessoes.Where(s => pesquisa.IncluiConta(s.Conta.Id) && (!porChave || filtros!.Any(a => a.ContaId == s.Conta.Id)))
            .DistinctBy(s => s.Conta.Id).ToDictionary(s => s.Conta.Id);
        var fila = (continuacao ?? contas.Keys.SelectMany(id => Iniciar(id, pasta, porChave, pesquisa)).ToArray())
            .Where(c => contas.ContainsKey(c.ContaId)).GroupBy(c => c.ContaId).ToArray();
        return (contas, fila);
    }

    internal static async Task<ResultadoPesquisa> BuscarPaginaAsync(IEnumerable<ICorreioRemoto> sessoes,
        Pesquisa pesquisa, string? pasta, CancellationToken ct, IReadOnlyList<CursorPesquisa>? continuacao, TimeSpan duracao)
    {
        ct.ThrowIfCancellationRequested();
        EtiquetaAnalista[]? filtros = pesquisa.EtiquetaExata is { } exata ? [exata] : pesquisa.Analistas;
        var (contas, fila) = Preparar(sessoes, pesquisa, pasta, continuacao, filtros);
        // A pesquisa livre tem um orçamento por rodada. Em Meus processos a fila
        // e o LIST de uma conta não podem consumir o prazo das outras pastas.
        using var prazo = pesquisa.Analistas == null ? CancellationTokenSource.CreateLinkedTokenSource(ct) : null;
        prazo?.CancelAfter(duracao);
        var etapas = new ResultadoPesquisa[Math.Min(ContasPorEtapa, fila.Length)];
        var opcoes = new ParallelOptions { MaxDegreeOfParallelism = ContasPorEtapa, CancellationToken = ct };
        await Parallel.ForAsync(0, etapas.Length, opcoes, async (i, token) =>
        {
            var grupo = fila[i];
            var chaves = filtros?.Where(a => a.ContaId == grupo.Key).Select(a => a.Chave).Distinct().ToArray();
            etapas[i] = await BuscarNaContaAsync(contas[grupo.Key], grupo, pesquisa, pasta, chaves, token,
                prazo?.Token, duracao);
        }).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        // Uma conta lenta volta ao fim da fila. Para datas iguais a ordem não depende
        // de qual servidor respondeu primeiro.
        var proximas = fila.Skip(etapas.Length).SelectMany(g => g).Concat(etapas.SelectMany(e => e.Proximas)).ToArray();
        var itens = etapas.SelectMany(e => e.Itens).DistinctBy(m => m.Chave).OrderByDescending(m => m.Data).ToArray();
        var avisos = etapas.SelectMany(e => e.Avisos).ToArray();
        return new(itens, avisos)
        {
            Proximas = proximas,
            HerancaLimitada = pesquisa.Etiqueta != null || pesquisa.Responsavel != null ||
                filtros is { Length: > 0 } && (proximas.Length != 0 || avisos.Length > 0)
        };
    }

    static IEnumerable<CursorPesquisa> ComCabecalhos(IEnumerable<CursorPesquisa> pastas) =>
        pastas.Select(c => c with { Cabecalhos = true }).Concat(pastas);

    static async Task<ResultadoPesquisa> BuscarNaContaAsync(ICorreioRemoto sessao, IEnumerable<CursorPesquisa> grupo,
        Pesquisa pesquisa, string? pasta, string[]? chaves, CancellationToken ct, CancellationToken? prazoDaRodada,
        TimeSpan duracao, int maximoConsultas = ConsultasPorConta, int maximoResumos = ResumosPorConta, bool antecipar = false)
    {
        using var porLote = prazoDaRodada == null ? CancellationTokenSource.CreateLinkedTokenSource(ct) : null;
        porLote?.CancelAfter(duracao);
        var prazo = prazoDaRodada ?? porLote!.Token;
        var conta = sessao.Conta;
        var resultados = new List<Resumo>();
        var problemas = new List<string>();
        var restantes = new List<CursorPesquisa>();
        var retomar = new List<CursorPesquisa>();
        IEnumerable<CursorPesquisa> pastas = grupo;
        if (grupo.First().Diretas is { } marcadas)
        {
            restantes.AddRange(grupo.Skip(1));
            // Uma linha por conversa marcada. O histórico completo é carregado ao abrir.
            // FETCH por UID evita listar todas as pastas e percorrer a caixa inteira.
            var chavesLocais = marcadas.Where(p => !p.EnvioNaoLocalizado).Select(p => p.Referencia!.Value).Distinct().ToArray();
            if (marcadas.Any(p => p.EnvioNaoLocalizado))
                problemas.Add($"{conta.Endereco} · Há prazos preservados sem envio localizado após a mudança da pasta.");
            try
            {
                var lote = await NoPrazoAsync(sessao.AtualizarResumosAsync(chavesLocais, prazo), prazo);
                if (lote.Any(m => !chavesLocais.Contains(m.Chave))) throw new InvalidDataException();
                resultados.AddRange(lote);
            }
            catch (Exception erro) when (!ct.IsCancellationRequested)
            {
                // Uma falha de rede não indica que a mensagem foi movida.
                if (prazo.IsCancellationRequested || erro is TimeoutException)
                    return new([], [$"{conta.Endereco} · Consulta demorada. Use “Continuar pesquisa”."]) { Proximas = grupo.ToArray() };
                if (erro is IOException)
                    return new([], [$"{conta.Endereco} · Conexão interrompida. Use “Continuar pesquisa”."]) { Proximas = grupo.ToArray() };
                // A pasta original pode ter sido renomeada ou recriada.
            }
            ct.ThrowIfCancellationRequested();
            var ausentes = marcadas.Where(p => !resultados.Any(m => m.Chave == p.Referencia)).ToArray();
            if (ausentes.Length == 0) return new(resultados, []) { Proximas = restantes };
            pastas = RecuperarMovidas(conta.Id, ausentes, problemas).ToArray();
        }
        if (pasta == null && pastas.Any(c => c.Pasta.Length == 0))
        {
            try
            {
                prazo.ThrowIfCancellationRequested();
                var lista = await NoPrazoAsync(sessao.PastasAsync(prazo), prazo);
                var todas = lista.Where(p => p.Selecionavel && p.Nome.Length > 0)
                    .OrderBy(p => p.Funcao switch { FuncaoPasta.Entrada => 0, FuncaoPasta.Enviados => 1, _ => 2 })
                    .DistinctBy(p => p.Nome, StringComparer.Ordinal)
                    .Select(p => new CursorPesquisa(conta.Id, p.Nome, p.UidValidity is > 0 ? p.UidValidity : null, null)).ToArray();
                // Inclua marcas explícitas antigas e as respostas que só herdam a etiqueta.
                // Uma retomada pode misturar pastas já paginadas com conversas ainda sem LIST.
                pastas = pastas.First().Conversa != null
                    ? pastas.SelectMany(c => c.Pasta.Length == 0 ? todas.Select(t => t with { Conversa = c.Conversa }) : [c])
                    : antecipar ? ComCabecalhos(todas)
                    : chaves is { Length: > 0 } ? todas.Select(c => c with { PorEtiqueta = true }).Concat(todas) : todas;
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                problemas.Add(prazo.IsCancellationRequested ? "Listagem demorada. Use “Continuar pesquisa”." : "Conta indisponível");
                restantes.AddRange(pastas);
                pastas = [];
            }
        }
        int consultas = 0;
        foreach (var cursor in pastas)
        {
            ct.ThrowIfCancellationRequested();
            string nome = cursor.Pasta;
            if (nome.Length == 0 || pasta != null && nome != pasta ||
                pesquisa.Pasta != null && !Pesquisa.Contem(nome, pesquisa.Pasta)) continue;
            if (consultas >= maximoConsultas || resultados.Count >= maximoResumos || prazo.IsCancellationRequested)
            {
                restantes.Add(cursor);
                continue;
            }
            try
            {
                consultas++;
                var criterio = cursor.Conversa ?? (cursor.PorEtiqueta ? pesquisa.Remota with { ChavesEtiquetas = chaves ?? [] } : pesquisa.Remota);
                int limite = Math.Min(PorPagina, maximoResumos - resultados.Count);
                if (cursor.Cabecalhos) criterio = criterio with { Cabecalhos = true };
                else if (porLote != null && (criterio.Texto != null || criterio.Corpo != null))
                    criterio = criterio with { PorFaixas = true };
                porLote?.CancelAfter(duracao);
                // O número do processo é conferido no assunto. Sem outro filtro
                // remoto, basta a página de resumos, inclusive na fase de herança.
                var leitura = pesquisa.Analistas != null && criterio == new ConsultaRemota()
                    ? sessao.PaginaAsync(nome, cursor.Antes, limite, prazo)
                    : sessao.BuscarAsync(nome, criterio, cursor.Antes, limite, prazo);
                var lote = await NoPrazoAsync(leitura, prazo);
                if (lote.UidValidity == 0 || cursor.Validade is { } validade && lote.UidValidity != validade ||
                    lote.Itens.Any(r => r.Chave.ContaId != conta.Id || r.Chave.Pasta != nome ||
                        r.Chave.UidValidity != lote.UidValidity || r.Chave.Uid == 0 || r.Chave.Uid >= cursor.Antes))
                {
                    problemas.Add($"{nome} mudou. Atualize a pesquisa.");
                    continue;
                }
                resultados.AddRange(lote.Itens);
                if (!lote.HaMais) continue;
                if (lote.ContinuarAntesDe is { } fronteira)
                {
                    if (fronteira <= 1 || fronteira >= cursor.Antes || lote.Itens.Any(m => m.Chave.Uid < fronteira))
                        problemas.Add($"{nome} mudou. Atualize a pesquisa.");
                    else retomar.Add(cursor with { Validade = lote.UidValidity, Antes = fronteira });
                }
                else if (lote.Itens.Count == 0) problemas.Add($"{nome} mudou. Atualize a pesquisa.");
                else retomar.Add(cursor with { Validade = lote.UidValidity, Antes = lote.Itens.Min(m => m.Chave.Uid) });
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Um provedor pode recusar a consulta composta. A etapa TEXT
                // ainda cobre os campos do cabeçalho e não deve ser bloqueada.
                if (cursor.Cabecalhos) continue;
                if (cursor.PorEtiqueta && !prazo.IsCancellationRequested)
                    problemas.Add($"Pesquisa por etiqueta indisponível em {nome}. Conferindo as mensagens por página.");
                else
                {
                    problemas.Add(prazo.IsCancellationRequested ? $"Pesquisa demorada em {nome}. Use “Continuar pesquisa”." : $"{nome} indisponível");
                    retomar.Add(cursor);
                }
            }
        }
        restantes.AddRange(retomar);
        return new(resultados, problemas.Select(problema => $"{conta.Endereco} · {problema}").ToArray())
        {
            Proximas = restantes
        };
    }

    static bool SomenteReferencias(Pesquisa pesquisa, string? pasta) =>
        pesquisa.Marcadas != null && pesquisa.Marcadas.All(p => p.Referencia != null) &&
        pasta == null && pesquisa.Pasta == null && pesquisa.Remota == new ConsultaRemota() &&
        !pesquisa.Anexos && pesquisa.Arquivo == null && pesquisa.Processo == null &&
        pesquisa.Etiqueta == null && pesquisa.Responsavel == null;

    static bool AcompanhamentoDireto(Pesquisa pesquisa, string? pasta) =>
        pesquisa.Estado is "prazo" or "aguardando" && pesquisa.Analistas == null &&
        pesquisa.EtiquetaExata == null && SomenteReferencias(pesquisa, pasta);

    static IEnumerable<CursorPesquisa> Iniciar(string id, string? pasta, bool porChave, Pesquisa pesquisa)
    {
        if (!porChave && SomenteReferencias(pesquisa, pasta))
        {
            var marcadas = pesquisa.Marcadas!.Where(p => p.Referencia?.ContaId == id);
            if (pesquisa.Estado is "prazo" or "aguardando")
                marcadas = marcadas.OrderBy(p => p.EnvioAutomatico ?? DateTimeOffset.MaxValue);
            foreach (var lote in marcadas.Chunk(PorPagina))
                yield return new(id, "", null, null) { Diretas = lote };
            yield break;
        }
        if (pasta != null && porChave) yield return new(id, pasta, null, null, true);
        yield return new(id, pasta ?? "", null, null);
    }

    static IEnumerable<CursorPesquisa> RecuperarMovidas(string id, PreferenciaConversa[] ausentes, List<string> problemas)
    {
        foreach (var p in ausentes)
        {
            if (p.GmailThreadId is { } thread)
                yield return new(id, "", null, null) { Conversa = new(GmailThreadId: thread) };
            else if (p.Vinculos is { Length: > 0 } ids)
            {
                var lote = new List<string>();
                int bytes = 0;
                foreach (var vinculo in ids)
                {
                    var custo = ConsultaRemota.BytesReferencia(vinculo);
                    if (lote.Count >= 20 || lote.Count > 0 && bytes + custo > ConsultaRemota.OrcamentoReferencias)
                    {
                        yield return new(id, "", null, null) { Conversa = new(Referencias: [.. lote]) };
                        lote.Clear();
                        bytes = 0;
                    }
                    lote.Add(vinculo);
                    bytes += custo;
                }
                if (lote.Count > 0) yield return new(id, "", null, null) { Conversa = new(Referencias: [.. lote]) };
            }
            else problemas.Add("Uma mensagem marcada não está disponível na pasta de origem e não tem identificação para localização.");
        }
    }

    // Um transporte pode demorar a encerrar o comando cancelado. A resposta tardia
    // não pode avançar o cursor nem alterar a lista entregue à janela.
    static async Task<T> NoPrazoAsync<T>(Task<T> operacao, CancellationToken ct)
    {
        try { return await operacao.WaitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _ = operacao.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            throw;
        }
    }

    // No IMAP sem X-GM-THRID, uma resposta pode conter apenas o ID da mensagem
    // imediatamente anterior. Reúna as referências novas por lote sem percorrer a caixa.
    public static async Task<ResultadoPesquisa> HistoricoAsync(ICorreioRemoto sessao, Resumo alvo,
        IReadOnlyList<PastaRemota> pastas, CancellationToken ct, bool verificarTodaConversa = false)
    {
        ResultadoPesquisa? resultado = null;
        await foreach (var etapa in EtapasHistoricoAsync(sessao, alvo, pastas, ct, verificarTodaConversa).ConfigureAwait(false))
            resultado = etapa;
        return resultado!;
    }

    // A primeira resposta já permite ler e responder. O segundo trecho confere
    // ramificações sem repetir a consulta inicial e ainda responde ao cancelamento.
    public static async IAsyncEnumerable<ResultadoPesquisa> EtapasHistoricoAsync(ICorreioRemoto sessao, Resumo alvo,
        IReadOnlyList<PastaRemota> pastas, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct,
        bool verificarTodaConversa = false)
    {
        if (sessao.Conta.Id != alvo.Chave.ContaId) throw new InvalidOperationException("Conta inválida.");
        ct.ThrowIfCancellationRequested();
        const int maximoItens = 1500, maximoPassos = 32;
        var itens = new Dictionary<Chave, Resumo> { [alvo.Chave] = alvo };
        var avisos = new HashSet<string>(StringComparer.Ordinal);
        var ordem = pastas.Where(p => p.Selecionavel && (p.Nome == alvo.Chave.Pasta ||
                p.Funcao is not (FuncaoPasta.Spam or FuncaoPasta.Lixeira or FuncaoPasta.Modelos)))
            .DistinctBy(p => p.Nome).OrderByDescending(p => p.Nome == alvo.Chave.Pasta)
            .ThenByDescending(p => p.Funcao == FuncaoPasta.Enviados).ToArray();
        if (ordem.All(p => p.Nome != alvo.Chave.Pasta))
            avisos.Add("A pasta de origem não está mais disponível.");
        var consultadas = new HashSet<string>(StringComparer.Ordinal);
        var validades = new Dictionary<string, uint>(StringComparer.Ordinal) { [alvo.Chave.Pasta] = alvo.Chave.UidValidity };
        var falhas = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in ordem)
        {
            if (p.UidValidity is not (> 0) || p.Nome == alvo.Chave.Pasta) continue;
            validades[p.Nome] = p.UidValidity.Value;
        }
        bool alvoConfirmado = false;
        var pendentes = new Queue<string>();
        void Programar(string id)
        {
            if (id.Length is 0 or > 998 || id.Any(char.IsControl) || id.Contains('<') || id.Contains('>')) return;
            if (consultadas.Add(id)) pendentes.Enqueue(id);
        }
        foreach (var id in Conversas.Referencias(alvo).Reverse()) Programar(id);
        bool gmail = alvo.GmailThreadId != null;
        if (!gmail && pendentes.Count == 0)
        {
            yield return new([alvo], avisos.ToArray());
            yield break;
        }
        bool limite = false;

        for (int passo = 0; passo < maximoPassos && (pendentes.Count > 0 || gmail); passo++)
        {
            var termos = new List<string>();
            int bytes = 0;
            // Cada ID é consultado em três campos. O transporte divide um ID isolado
            // que extrapole a cota, sem cortá-lo, descartá-lo ou enviar uma busca vazia.
            while (termos.Count < 20 && pendentes.TryPeek(out var id))
            {
                int custo = ConsultaRemota.BytesReferencia(id);
                if (termos.Count != 0 && bytes + custo > ConsultaRemota.OrcamentoReferencias) break;
                termos.Add(pendentes.Dequeue());
                bytes += custo;
            }
            var consulta = new ConsultaRemota(Referencias: [.. termos], GmailThreadId: alvo.GmailThreadId)
            {
                Historico = passo == 0 ? null : (alvo.Chave, itens)
            };
            var novas = new List<Resumo>();
            foreach (var p in ordem)
            {
                if (falhas.Contains(p.Nome)) continue;
                ct.ThrowIfCancellationRequested();
                try
                {
                    uint? antes = null;
                    while (true)
                    {
                        var lote = await sessao.BuscarAsync(p.Nome, consulta, antes, PorPagina, ct).ConfigureAwait(false);
                        ct.ThrowIfCancellationRequested();
                        if (lote.UidValidity == 0 || validades.TryGetValue(p.Nome, out var v) && v != lote.UidValidity ||
                            lote.HaMais && lote.Itens.Count == 0 || lote.Itens.Any(m =>
                                m.Chave.ContaId != alvo.Chave.ContaId || m.Chave.Pasta != p.Nome ||
                                m.Chave.UidValidity != lote.UidValidity || m.Chave.Uid == 0 || m.Chave.Uid >= antes))
                            throw new InvalidDataException();
                        validades[p.Nome] = lote.UidValidity;
                        foreach (var m in lote.Itens)
                        {
                            if (m.Chave == alvo.Chave)
                            {
                                alvoConfirmado = true;
                                itens[m.Chave] = m;
                                continue;
                            }
                            if (itens.ContainsKey(m.Chave)) continue;
                            if (itens.Count >= maximoItens)
                            {
                                avisos.Add("O histórico excedeu o limite de mensagens por conversa.");
                                limite = true;
                                break;
                            }
                            itens.Add(m.Chave, m);
                            novas.Add(m);
                        }
                        if (limite || !lote.HaMais) break;
                        antes = lote.Itens.Min(m => m.Chave.Uid);
                    }
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    falhas.Add(p.Nome);
                    avisos.Add($"Não foi possível consultar {p.Nome}.");
                }
                if (limite) break;
            }
            if (limite) break;
            if (gmail) { pendentes.Clear(); break; }
            if (novas.Any(m => Conversas.Referencias(m).Any(id => !consultadas.Contains(id))))
            {
                // Pesquisas de cabeçalho podem devolver IDs ambíguos por aproximação.
                // Não siga referências de componentes desconectados do alvo.
                var grupo = Conversas.Agrupar(itens.Values, [], alvo.Chave).Single(c => c.Contem(alvo.Chave));
                var relacionadas = grupo.Cartoes.SelectMany(c => c.Ocorrencias).Select(m => m.Chave).ToHashSet();
                foreach (var m in novas.Where(m => relacionadas.Contains(m.Chave)))
                    foreach (var referencia in Conversas.Referencias(m)) Programar(referencia);
            }
            if (passo == 0 && !verificarTodaConversa && pendentes.Count > 0)
            {
                yield return new(itens.Values.ToArray(), avisos.ToArray()) { ConferindoHistorico = true };
                ct.ThrowIfCancellationRequested();
            }
        }
        if (!limite && pendentes.Count > 0) avisos.Add("O histórico contém mais referências do que foi possível conferir.");
        if (verificarTodaConversa && !alvoConfirmado)
            avisos.Add("A pesquisa não confirmou a mensagem de origem.");
        yield return new(itens.Values.ToArray(), avisos.ToArray());
    }
}
