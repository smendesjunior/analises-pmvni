using MimeKit;
using Pmvni.Revisao;

namespace Pmvni.Correio;

public sealed record ProgressoHistorico(string Pasta, int Impressas, int? TotalPasta);

public static class Exportacao
{
    public static Task<int> ExportarAsync(IEnumerable<ICorreioRemoto> sessoes, CofreCorreio cofre, string destino,
        IProgress<ProgressoHistorico>? progresso, CancellationToken ct, Chave? unica = null) => Task.Run(async () =>
    {
        using var impresso = new HistoricoDoCorreio.Impressao(unica == null ? "Histórico de e-mails" : "Mensagem", ct);
        int concluidas = 0;
        foreach (var remoto in sessoes)
        {
            ct.ThrowIfCancellationRequested();
            if (unica is { } chave)
            {
                if (chave.ContaId == remoto.Conta.Id)
                    await ImprimirAsync(remoto, await remoto.ResumoAsync(chave, ct));
                continue;
            }
            var conta = remoto.Conta;
            var pastas = await remoto.PastasAsync(ct);
            var grupos = new Dictionary<string, string>();
            string raiz = Guid.NewGuid().ToString("N");
            impresso.Pasta(raiz, null, conta.Endereco, conta.Endereco);
            foreach (var pasta in pastas.OrderBy(p => p.Nome, StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                var caminho = "";
                string pai = raiz;
                foreach (var parte in pasta.Nome.Split(pasta.Delimitador, StringSplitOptions.RemoveEmptyEntries))
                {
                    caminho = caminho.Length > 0 ? caminho + pasta.Delimitador + parte : parte;
                    if (!grupos.TryGetValue(caminho, out var id))
                    {
                        grupos[caminho] = id = Guid.NewGuid().ToString("N");
                        impresso.Pasta(id, pai, parte, conta.Endereco + " › " + caminho);
                    }
                    pai = id;
                }
                if (!pasta.Selecionavel) continue;
                var chaves = new Dictionary<uint, DateTimeOffset>();
                uint? antes = null, validade = pasta.UidValidity;
                int? total = pasta.Total;
                progresso?.Report(new(pasta.Nome, concluidas, total));
                do
                {
                    var lote = await remoto.PaginaAsync(pasta.Nome, antes, Buscador.PorPagina, ct);
                    if (validade != null && validade != 0 && validade != lote.UidValidity)
                        throw new InvalidOperationException("A pasta foi recriada durante a exportação.");
                    validade = lote.UidValidity;
                    total ??= lote.Total;
                    foreach (var item in lote.Itens)
                    {
                        if (item.Chave.UidValidity != validade || item.Chave.Pasta != pasta.Nome ||
                            item.Chave.ContaId != conta.Id || !chaves.TryAdd(item.Chave.Uid, item.Data))
                            throw new InvalidDataException("O servidor devolveu uma ocorrência repetida ou de outra pasta.");
                    }
                    if (!lote.HaMais) break;
                    antes = lote.Itens.Min(m => m.Chave.Uid);
                } while (true);
                if (total != null && chaves.Count != total)
                    throw new InvalidOperationException("A pasta mudou durante a exportação. Tente novamente.");
                foreach (var item in chaves.OrderBy(p => p.Value).ThenBy(p => p.Key))
                {
                    var chaveAtual = new Chave(conta.Id, pasta.Nome, validade.Value, item.Key);
                    var resumo = await remoto.ResumoAsync(chaveAtual, ct);
                    if (resumo.Chave != chaveAtual) throw new InvalidDataException("A mensagem mudou.");
                    await ImprimirAsync(remoto, resumo);
                    progresso?.Report(new(pasta.Nome, ++concluidas, chaves.Count));
                }
            }
        }
        return impresso.Publicar(destino);

        async Task ImprimirAsync(ICorreioRemoto remoto, Resumo r)
        {
            var corpo = await remoto.CorpoAsync(r.Chave, ct);
            string texto = corpo.Texto;
            if (corpo.Truncado)
            {
                await using var temporario = cofre.Temporario();
                await remoto.OriginalAsync(r.Chave, temporario, ct);
                temporario.Position = 0;
                using var original = await MimeMessage.LoadAsync(temporario, MimeContentStorage.Source, ct);
                texto = CorpoMensagem.ExtrairTexto(original);
            }
            impresso.Mensagem(r.Assunto, r.De, r.Para, r.Cc, r.Data, texto, string.Join(", ", r.Anexos.Select(a => a.Nome)));
        }
    }, ct);
}
