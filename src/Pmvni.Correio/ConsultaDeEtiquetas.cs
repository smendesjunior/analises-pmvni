using System.Runtime.CompilerServices;

namespace Pmvni.Correio;

/// <summary>Uma execução por conta. Só os resultados e seus vínculos vivem até o fim da consulta.</summary>
internal sealed class ConsultaDeEtiquetas(ICorreioRemoto sessao, CancellationToken ct)
{
    readonly Dictionary<Chave, Resumo> conhecidos = [];
    readonly Dictionary<string, uint> validades = new(StringComparer.Ordinal);
    readonly HashSet<string> falhas = new(StringComparer.Ordinal);
    readonly HashSet<string> ids = new(StringComparer.Ordinal);
    readonly HashSet<ulong> threads = [];
    readonly Queue<string> referencias = new();
    readonly Queue<ulong> gmail = new();

    public static async IAsyncEnumerable<ResultadoPesquisa> BuscarAsync(ICorreioRemoto sessao,
        EtiquetaAnalista etiqueta, [EnumeratorCancellation] CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (sessao.Conta.Id != etiqueta.ContaId || string.IsNullOrWhiteSpace(etiqueta.Chave))
            throw new ArgumentException("A etiqueta não pertence à conta selecionada.");
        sessao = ConsultaEmSegundoPlano.Para(sessao);
        var busca = new ConsultaDeEtiquetas(sessao, ct);
        var pastas = await sessao.PastasAsync(ct).WaitAsync(ct).ConfigureAwait(false);
        await foreach (var etapa in busca.ExecutarAsync(pastas, etiqueta.Chave).ConfigureAwait(false))
            yield return etapa;
    }

    // Em Enviados o servidor pode guardar as marcas só nas mensagens recebidas.
    // Use os vínculos da página, sem uma consulta por envio nem busca por assunto.
    internal static async IAsyncEnumerable<ResultadoPesquisa> ContextoDosEnviosAsync(ICorreioRemoto sessao,
        IReadOnlyList<PastaRemota> pastas, IReadOnlyList<Resumo> envios, [EnumeratorCancellation] CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var busca = new ConsultaDeEtiquetas(ConsultaEmSegundoPlano.Para(sessao), ct);
        foreach (var envio in envios)
        {
            if (envio.Chave.ContaId != sessao.Conta.Id) throw new InvalidOperationException("Conta inválida.");
            if (busca.conhecidos.TryAdd(envio.Chave, envio)) busca.Programar(envio);
        }
        var alvos = pastas.Where(p => p.Selecionavel && p.Funcao is not
            (FuncaoPasta.Spam or FuncaoPasta.Lixeira or FuncaoPasta.Modelos or FuncaoPasta.Rascunhos)).ToArray();
        if (busca.gmail.Count != 0 && busca.referencias.Count == 0 &&
            alvos.FirstOrDefault(p => p.Gmail && p.Funcao == FuncaoPasta.Todas) is { } todas)
            alvos = [todas];
        await foreach (var lote in busca.ExecutarAsync(alvos, null, envios: true).ConfigureAwait(false))
            yield return lote;
    }

    void Programar(Resumo m)
    {
        if (m.GmailThreadId is { } thread)
        {
            if (threads.Add(thread)) gmail.Enqueue(thread);
        }
        else
            foreach (var id in Conversas.Referencias(m))
                if (ids.Add(id)) referencias.Enqueue(id);
    }

    public static async Task<IReadOnlyDictionary<string, int>> ContarAsync(ICorreioRemoto sessao,
        IReadOnlyList<PastaRemota> pastas, Preferencias opcoes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var busca = new ConsultaDeEtiquetas(ConsultaEmSegundoPlano.Para(sessao), ct);
        await foreach (var etapa in busca.ExecutarAsync(pastas, null).ConfigureAwait(false))
            if (etapa.Avisos.Count != 0) throw new InvalidDataException(etapa.Avisos[0]);

        // Uma resposta não lida pode herdar categorias de uma mensagem lida em outra
        // pasta. A regra de responsável e a identidade de cópias são as mesmas da aba.
        var totais = new Dictionary<string, int>(Etiqueta.Comparador(pastas.Any(p => p.Gmail) ||
            opcoes.UsaMarcadoresGmail(sessao.Conta.Id) || busca.conhecidos.Values.Any(m => m.UsaMarcadoresGmail)));
        foreach (var conversa in Conversas.Agrupar(busca.conhecidos.Values, opcoes.Etiquetas,
                     referencias: opcoes.ReferenciasEtiquetas, preferirEntrada: true))
        {
            ct.ThrowIfCancellationRequested();
            foreach (var cartao in conversa.Cartoes)
                if (!cartao.Mensagem.Lida)
                    foreach (var marca in cartao.Marcas)
                        totais[marca.Etiqueta.Chave] = totais.GetValueOrDefault(marca.Etiqueta.Chave) + 1;
        }
        return totais;
    }

    async IAsyncEnumerable<ResultadoPesquisa> ExecutarAsync(IReadOnlyList<PastaRemota> pastas, string? chave, bool envios = false)
    {
        ct.ThrowIfCancellationRequested();
        var ordem = pastas.Where(p => p.Selecionavel && p.Nome.Length != 0)
            .OrderBy(p => p.Funcao switch { FuncaoPasta.Entrada => 0, FuncaoPasta.Enviados => 1, _ => 2 })
            .DistinctBy(p => p.Nome, StringComparer.Ordinal).ToArray();
        if (ordem.Length == 0) throw new InvalidDataException("A conta não informou as pastas disponíveis.");
        foreach (var pasta in ordem)
            if (pasta.UidValidity is > 0 and var v) validades[pasta.Nome] = v;

        // A primeira etapa usa a chave literal ou UNSEEN, nunca uma segunda
        // pesquisa em branco. Cada lote pode ser exibido assim que chegar.
        if (!envios)
        {
            var inicial = chave == null ? new ConsultaRemota(NaoLidas: true) :
                new ConsultaRemota { ChavesEtiquetas = [chave] };
            foreach (var pasta in ordem)
                await foreach (var lote in PaginasAsync(pasta.Nome, inicial, chave == null).ConfigureAwait(false))
                    yield return lote;
        }

        // Uma única expansão para todas as sementes, por pasta e por lote, inclusive
        // quando a resposta só referencia a anterior. Nunca agendar o mesmo ID duas vezes.
        while (referencias.Count != 0 || gmail.Count != 0)
        {
            ct.ThrowIfCancellationRequested();
            var consultas = PrepararConsultas(envios);
            foreach (var pasta in ordem)
            {
                foreach (var consulta in consultas)
                {
                    if (falhas.Contains(pasta.Nome)) break;
                    await foreach (var lote in PaginasAsync(pasta.Nome, consulta, false).ConfigureAwait(false))
                        yield return lote;
                }
            }
        }
        ct.ThrowIfCancellationRequested();
    }

    List<ConsultaRemota> PrepararConsultas(bool envios)
    {
        var consultas = new List<ConsultaRemota>();
        if (envios)
        {
            foreach (var lote in gmail.Chunk(Buscador.PorPagina))
                consultas.Add(new() { ConversasGmail = lote, Historico = (default, conhecidos) });
            gmail.Clear();
        }
        else while (gmail.TryDequeue(out var thread))
            consultas.Add(new(GmailThreadId: thread) { Historico = (default, conhecidos) });
        while (referencias.Count != 0)
        {
            var grupo = new List<string>();
            int bytes = 0;
            while (grupo.Count < 20 && referencias.TryPeek(out var id))
            {
                var custo = ConsultaRemota.BytesReferencia(id);
                if (grupo.Count > 0 && bytes + custo > ConsultaRemota.OrcamentoReferencias) break;
                bytes += custo;
                grupo.Add(referencias.Dequeue());
            }
            consultas.Add(new(Referencias: [.. grupo]) { Historico = (default, conhecidos) });
        }
        return consultas;
    }

    async IAsyncEnumerable<ResultadoPesquisa> PaginasAsync(string pasta, ConsultaRemota consulta, bool contar)
    {
        uint? antes = null;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var novos = new List<Resumo>();
            bool mais = false;
            try
            {
                var validade = validades.GetValueOrDefault(pasta);
                PaginaRemota pagina;
                if (contar && sessao is IContagemEtiquetas rapido)
                {
                    var itens = await rapido.NaoLidasDaPastaAsync(pasta, validade, ct).WaitAsync(ct).ConfigureAwait(false);
                    if (itens.Count == 0) yield break;
                    pagina = new(itens, false, itens[0].Chave.UidValidity);
                }
                else pagina = await sessao.BuscarAsync(pasta, consulta, antes, Buscador.PorPagina, ct)
                    .WaitAsync(ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (pagina.UidValidity == 0 || validade != 0 && validade != pagina.UidValidity ||
                    pagina.HaMais && pagina.Itens.Count == 0 ||
                    pagina.Itens.Any(m => m.Chave.ContaId != sessao.Conta.Id || m.Chave.Pasta != pasta ||
                        m.Chave.UidValidity != pagina.UidValidity || m.Chave.Uid == 0 || m.Chave.Uid >= antes))
                    throw new InvalidDataException("O servidor mudou a lista durante a consulta.");
                validades[pasta] = pagina.UidValidity;
                mais = pagina.HaMais;
                if (mais) antes = pagina.Itens.Min(m => m.Chave.Uid);
                foreach (var m in pagina.Itens)
                {
                    if (conhecidos.ContainsKey(m.Chave)) continue;
                    if (consulta.ChavesEtiquetas is [var chave] && !m.Etiquetas.Contains(chave, m.ComparadorEtiquetas) ||
                        consulta.NaoLidas && m.Lida ||
                        consulta.GmailThreadId.HasValue && consulta.GmailThreadId != m.GmailThreadId ||
                        consulta.ConversasGmail is { } grupo && (m.GmailThreadId is not { } idGmail || !grupo.Contains(idGmail)) ||
                        consulta.Referencias is { } alvos && !Conversas.Referencias(m).Intersect(alvos, StringComparer.Ordinal).Any())
                        continue;
                    conhecidos.Add(m.Chave, m);
                    novos.Add(m);
                    Programar(m);
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Não recoloque o mesmo cursor com falha no início de uma fila automática.
                falhas.Add(pasta);
            }
            ct.ThrowIfCancellationRequested();
            if (falhas.Contains(pasta))
            {
                yield return new([], [$"Não foi possível conferir {pasta}."]);
                yield break;
            }
            if (novos.Count > 0) yield return new(novos, []);
            if (!mais) yield break;
        }
    }
}
