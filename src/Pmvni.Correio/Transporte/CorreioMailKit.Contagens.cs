using MailKit;
using MailKit.Search;

namespace Pmvni.Correio
{
    internal interface IContagemEtiquetas
    {
        // Inclui respostas sem marca própria para o agrupamento por conversa.
        // Os resumos destinam-se só à contagem, sem anexos nem prévias.
        Task<IReadOnlyList<Resumo>> NaoLidasDaPastaAsync(string pasta, uint? validade, CancellationToken ct);
    }
}

namespace Pmvni.Correio.Transporte
{
    public sealed partial class CorreioMailKit : IContagemEtiquetas
    {
        public async Task<IReadOnlyList<Resumo>> NaoLidasDaPastaAsync(string pasta, uint? validade, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            // Uma única pesquisa por pasta, independentemente do tamanho do catálogo.
            // Não deduzir o total a partir de uma página nem do último STATUS da pasta.
            var (gmail, inicio, uids) = await NaFilaAsync(async (cliente, token) =>
            {
                var atual = await AbrirAsync(cliente, pasta, false, token).ConfigureAwait(false);
                uint versao = atual.UidValidity;
                if (validade is > 0 && validade != versao) throw MensagemMudou();
                var criterio = SearchQuery.NotSeen.And(SearchQuery.NotDeleted);
                var ids = await atual.SearchAsync(criterio, token).ConfigureAwait(false);
                if (atual.UidValidity != versao) throw MensagemMudou();
                return (Gmail(cliente), versao, ids);
            }, ct, leitura: true).ConfigureAwait(false);

            var naoLidas = new List<Resumo>(uids.Count);
            // Somente os metadados usados por Conversas.Agrupar para identificar
            // cópias, reconhecer respostas e resolver as etiquetas herdadas.
            var campos = MessageSummaryItems.UniqueId | MessageSummaryItems.Flags | MessageSummaryItems.Envelope |
                MessageSummaryItems.InternalDate | MessageSummaryItems.Size | MessageSummaryItems.References;
            if (gmail) campos |= MessageSummaryItems.GMailLabels | MessageSummaryItems.GMailMessageId |
                MessageSummaryItems.GMailThreadId;
            var pedido = new FetchRequest(campos);

            // Devolver a fila entre lotes para não bloquear a leitura de um e-mail.
            // Mesmo com UIDs esparsos de dez dígitos o comando fica abaixo de 4 KiB.
            foreach (var lote in uids.DistinctBy(u => u.Id).Chunk(300))
            {
                ct.ThrowIfCancellationRequested();
                if (lote.Any(u => !u.IsValid || u.Validity != 0 && u.Validity != inicio)) throw MensagemMudou();
                var itens = await NaFilaAsync(async (cliente, token) =>
                {
                    var atual = await AbrirAsync(cliente, pasta, false, token).ConfigureAwait(false);
                    if (Gmail(cliente) != gmail || atual.UidValidity != inicio) throw MensagemMudou();
                    var resposta = await atual.FetchAsync(lote, pedido, token).ConfigureAwait(false);
                    if (atual.UidValidity != inicio) throw MensagemMudou();
                    var completos = ConferirResultado(atual, lote, resposta);
                    if (completos.Any(m => (m.Fields & campos) != campos)) throw MensagemMudou();
                    return completos.Where(m => !m.Flags!.Value.HasFlag(MessageFlags.Seen))
                        .Select(m => Converter(atual, m)).ToArray();
                }, ct, leitura: true).ConfigureAwait(false);
                naoLidas.AddRange(itens);
            }
            ct.ThrowIfCancellationRequested();
            return naoLidas;
        }
    }
}
