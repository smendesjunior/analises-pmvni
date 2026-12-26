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

public sealed record CursorPesquisa(string ContaId, string Pasta, uint? Validade, uint? Antes, bool PorEtiqueta = false);

public sealed record ResultadoPesquisa(IReadOnlyList<Resumo> Itens, IReadOnlyList<string> Avisos)
{
    public IReadOnlyList<CursorPesquisa> Proximas { get; init; } = [];
    public bool HerancaLimitada { get; init; }
    public bool ConferindoHistorico { get; init; }
    public bool Parcial => ConferindoHistorico || HerancaLimitada || Avisos.Count > 0 || Proximas.Count > 0;
}

/// <summary>Consultas por conta paralelas limitadas. As pastas de cada conta usam a mesma fila.</summary>
public static class Buscador
{
    public const int PorPagina = 75;
    public static async Task<ResultadoPesquisa> BuscarAsync(IEnumerable<ICorreioRemoto> sessoes,
        Pesquisa pesquisa, string? pasta, CancellationToken ct, IReadOnlyList<CursorPesquisa>? continuacao = null)
    {
        var itens = new List<Resumo>();
        var avisos = new List<string>();
        var proximas = new List<CursorPesquisa>();
        await Parallel.ForEachAsync(sessoes, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ct },
            async (sessao, token) =>
            {
                var conta = sessao.Conta;
                var chaves = pesquisa.Analistas?.Where(a => a.ContaId == conta.Id).Select(a => a.Chave).Distinct().ToArray();
                if (pesquisa.Analistas is { Length: > 0 } && chaves is not { Length: > 0 }) return;
                var resultados = new List<Resumo>();
                var problemas = new List<string>();
                var restantes = new List<CursorPesquisa>();
                try
                {
                    IEnumerable<CursorPesquisa> pastas;
                    if (continuacao != null) pastas = continuacao.Where(c => c.ContaId == conta.Id);
                    else
                    {
                        IEnumerable<string> nomes = pasta == null ? (await sessao.PastasAsync(token)).Where(p => p.Selecionavel)
                            .Select(p => p.Nome) : [pasta];
                        var todas = nomes.Distinct(StringComparer.Ordinal).Select(n => new CursorPesquisa(conta.Id, n, null, null)).ToArray();
                        // Primeiro recupere as atribuições explícitas, inclusive muito antigas.
                        // A página comum preserva respostas que só herdam o responsável.
                        pastas = chaves is { Length: > 0 } ? todas.Select(c => c with { PorEtiqueta = true }).Concat(todas) : todas;
                    }
                    foreach (var cursor in pastas)
                    {
                        token.ThrowIfCancellationRequested();
                        string nome = cursor.Pasta;
                        if (pesquisa.Pasta != null && !Pesquisa.Contem(nome, pesquisa.Pasta)) continue;
                        if (pasta != null && nome != pasta) continue;
                        // As pastas ainda não consultadas terão prioridade sobre outra página da mesma pasta.
                        if (resultados.Count >= 600) { restantes.Add(cursor); continue; }
                        try
                        {
                            var criterio = cursor.PorEtiqueta ? pesquisa.Remota with { ChavesEtiquetas = chaves ?? [] } : pesquisa.Remota;
                            var lote = await sessao.BuscarAsync(nome, criterio, cursor.Antes, PorPagina, token);
                            if (cursor.Validade is { } validade && lote.UidValidity != validade ||
                                lote.Itens.Any(r => r.Chave.ContaId != conta.Id || r.Chave.Pasta != nome ||
                                    r.Chave.UidValidity != lote.UidValidity || r.Chave.Uid == 0 || r.Chave.Uid >= cursor.Antes))
                            {
                                problemas.Add($"{nome} mudou. Atualize a pesquisa.");
                                continue;
                            }
                            resultados.AddRange(lote.Itens);
                            if (!lote.HaMais) continue;
                            if (lote.Itens.Count == 0) problemas.Add($"{nome} mudou. Atualize a pesquisa.");
                            else restantes.Add(cursor with { Validade = lote.UidValidity, Antes = lote.Itens.Min(m => m.Chave.Uid) });
                        }
                        catch (Exception) when (!token.IsCancellationRequested)
                        {
                            if (cursor.PorEtiqueta)
                                problemas.Add($"Pesquisa por etiqueta indisponível em {nome}. Conferindo as mensagens por página.");
                            else
                            {
                                problemas.Add($"{nome} indisponível");
                                restantes.Add(cursor);
                            }
                        }
                    }
                }
                catch (Exception) when (!token.IsCancellationRequested) { problemas.Add("Conta indisponível"); }
                lock (itens)
                {
                    itens.AddRange(resultados);
                    avisos.AddRange(problemas.Select(problema => $"{conta.Endereco} · {problema}"));
                    proximas.AddRange(restantes.OrderBy(c => c.Antes.HasValue));
                }
            });
        return new(itens.DistinctBy(m => m.Chave).OrderByDescending(m => m.Data).ToList(), avisos)
        {
            Proximas = proximas,
            HerancaLimitada = pesquisa.Etiqueta != null || pesquisa.Responsavel != null ||
                pesquisa.Analistas is { Length: > 0 } && (proximas.Count != 0 || avisos.Count > 0)
        };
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
