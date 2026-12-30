using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using Pmvni.Revisao;

namespace Pmvni.Correio.Transporte;

public sealed partial class CorreioMailKit
{
    // A emissão e a consulta podem usar sessões diferentes da mesma conta no Editor.
    static readonly SemaphoreSlim GravacaoDeProjetos = new(1, 1);

    void ConferirContaDeProjetos()
    {
        if (!Conta.Ativa || !string.Equals(Conta.Endereco, MensagemProjetoImap.Conta, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Conta.Imap.Usuario, MensagemProjetoImap.Conta, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Conecte a conta {MensagemProjetoImap.Conta} para acessar os projetos aprovados.");
    }

    async Task<IMailFolder?> PastaProjetosAsync(ImapClient cliente, bool criar, CancellationToken ct)
    {
        const string nome = MensagemProjetoImap.Pasta;
        if (cliente.PersonalNamespaces.Count == 0) throw new InvalidOperationException("O servidor não informou a pasta pessoal.");
        var raiz = cliente.PersonalNamespaces[0];
        var caminho = Prefixo(raiz) + nome;
        if (nome.Contains(raiz.DirectorySeparator) || Compartilhada(cliente, caminho))
            throw new InvalidOperationException("Projetos aprovados deve ficar na área pessoal da conta.");
        IMailFolder pasta;
        try { pasta = await cliente.GetFolderAsync(caminho, ct).ConfigureAwait(false); }
        catch (FolderNotFoundException)
        {
            if (!criar) return null;
            var pai = cliente.GetFolder(raiz);
            await ConferirPermissoesAsync(pai, ct, AccessRight.CreateFolder).ConfigureAwait(false);
            pasta = await pai.CreateAsync(nome, true, ct).ConfigureAwait(false) ??
                throw new InvalidOperationException("Não foi possível criar a pasta Projetos aprovados.");
        }
        if (!pasta.Exists && !criar) return null;
        if (pasta.FullName != caminho || !pasta.Exists || pasta.IsNamespace || !Selecionavel(pasta) ||
            pasta.Attributes.HasFlag(FolderAttributes.Remote) || Classificar(pasta).Funcao != FuncaoPasta.Comum)
            throw new InvalidOperationException("Confira a pasta pessoal Projetos aprovados da conta de e-mail.");
        // EXAMINE e BODY.PEEK preservam as marcações de leitura. APPEND independe do modo de abertura.
        await pasta.OpenAsync(FolderAccess.ReadOnly, ct).ConfigureAwait(false);
        if (pasta.UidValidity == 0) throw MensagemMudou();
        return pasta;
    }

    static async Task<List<ProjetoImap>> IndiceProjetosAsync(IMailFolder pasta, string? id, CancellationToken ct)
    {
        var validade = pasta.UidValidity;
        var consulta = SearchQuery.NotDeleted;
        if (id != null) consulta = consulta.And(SearchQuery.HeaderContains(MensagemProjetoImap.Projeto, id));
        var uids = await pasta.SearchAsync(consulta, ct).ConfigureAwait(false);
        var pedido = new FetchRequest(MessageSummaryItems.UniqueId | MessageSummaryItems.InternalDate,
            MensagemProjetoImap.Campos);
        var lista = new List<ProjetoImap>();
        foreach (var lote in uids.Chunk(256))
        {
            var esperados = lote.Select(u => u.Id).ToHashSet();
            foreach (var m in await pasta.FetchAsync(lote, pedido, ct).ConfigureAwait(false))
            {
                var uid = m.UniqueId;
                if (!esperados.Remove(uid.Id)) continue;
                if (uid.Validity != 0 && uid.Validity != validade || m.Headers == null) throw MensagemMudou();
                var item = MensagemProjetoImap.Ler(m.Headers, uid.Id, validade, m.InternalDate ?? DateTimeOffset.UnixEpoch);
                if (item != null && (id == null || item.Id == id)) lista.Add(item);
                else if (id != null && m.Headers[MensagemProjetoImap.Projeto] == id)
                    throw new InvalidDataException("Os dados da cópia existente estão incompletos. Confira a pasta Projetos aprovados.");
            }
            if (esperados.Count > 0) throw MensagemMudou();
        }
        if (pasta.UidValidity != validade) throw MensagemMudou();
        return lista;
    }

    public Task<IReadOnlyList<ProjetoImap>> ListarProjetosAsync(CancellationToken ct)
    {
        ConferirContaDeProjetos();
        return NaFilaAsync<IReadOnlyList<ProjetoImap>>(async (cliente, token) =>
        {
            var pasta = await PastaProjetosAsync(cliente, false, token).ConfigureAwait(false);
            if (pasta == null) return [];
            var lista = await IndiceProjetosAsync(pasta, null, token).ConfigureAwait(false);
            return lista.OrderByDescending(i => i.Data).ThenByDescending(i => i.Uid).ToArray();
        }, ct, leitura: true);
    }

    public Task<byte[]> BaixarProjetoAsync(ProjetoImap item, CancellationToken ct)
    {
        ConferirContaDeProjetos();
        return NaFilaAsync(async (cliente, token) =>
        {
            var pasta = await PastaProjetosAsync(cliente, false, token).ConfigureAwait(false) ?? throw MensagemMudou();
            return await LerPdfProjetoAsync(pasta, item, token).ConfigureAwait(false);
        }, ct, leitura: true, transferencia: true);
    }

    public Task MoverProjetoParaLixeiraAsync(ProjetoImap item, CancellationToken ct)
    {
        ConferirContaDeProjetos();
        return NaFilaAsync(async (cliente, token) =>
        {
            // MailKit simula MOVE com COPY/STORE/EXPUNGE se MOVE não for nativo. Não usar essa simulação.
            if (!cliente.Capabilities.Contains(ImapCapability.Move))
                throw new InvalidOperationException("Este servidor não permite mover uma via para a Lixeira com segurança.");
            var pasta = await PastaProjetosAsync(cliente, false, token).ConfigureAwait(false) ?? throw MensagemMudou();
            var pastas = await cliente.GetFoldersAsync(cliente.PersonalNamespaces[0], false, token).ConfigureAwait(false);
            var alvos = pastas.Where(p => p.Exists && Selecionavel(p) && !p.IsNamespace && !Compartilhada(cliente, p.FullName)
                && p.FullName != pasta.FullName && !p.Attributes.HasFlag(FolderAttributes.Remote))
                .Select(p => (Pasta: p, Papel: Classificar(p))).Where(c => c.Papel.Funcao == FuncaoPasta.Lixeira)
                .OrderByDescending(c => c.Papel.Prioridade).ToArray();
            if (alvos.Length == 0 || alvos.Length > 1 && alvos[0].Papel.Prioridade == alvos[1].Papel.Prioridade ||
                Conta.Pastas.TryGetValue(FuncaoPasta.Lixeira, out var configurada) && configurada != alvos[0].Pasta.FullName)
                throw new InvalidOperationException("Identifique a Lixeira da conta antes de mover o projeto.");
            var destino = alvos[0].Pasta;
            await ConferirPermissoesAsync(destino, token, AccessRight.AppendMessages).ConfigureAwait(false);
            await ConferirPermissoesAsync(pasta, token, AccessRight.SetMessageDeleted, AccessRight.ExpungeFolder)
                .ConfigureAwait(false);
            await pasta.OpenAsync(FolderAccess.ReadWrite, token).ConfigureAwait(false);
            await ConferirProjetoAsync(pasta, item, token).ConfigureAwait(false);
            var uid = new UniqueId(item.Validade, item.Uid);
            await pasta.MoveToAsync(uid, destino, token).ConfigureAwait(false);
            AtualizarEntrada(pasta.FullName);
            AtualizarEntrada(destino.FullName);
            var restantes = await pasta.FetchAsync([uid], new FetchRequest(MessageSummaryItems.UniqueId), token)
                .ConfigureAwait(false);
            if (pasta.UidValidity != item.Validade || restantes.Any(m => m.UniqueId.Id == item.Uid))
                throw new InvalidOperationException("O servidor não confirmou a movimentação. Atualize a lista de projetos.");
            return true;
        }, ct);
    }

    static async Task<BodyPartBasic> ConferirProjetoAsync(IMailFolder pasta, ProjetoImap item, CancellationToken ct)
    {
        if (pasta.UidValidity != item.Validade || item.Uid == 0) throw MensagemMudou();
        var pedido = new FetchRequest(MessageSummaryItems.UniqueId | MessageSummaryItems.Flags |
            MessageSummaryItems.BodyStructure, MensagemProjetoImap.Campos);
        var lote = await pasta.FetchAsync([new UniqueId(item.Validade, item.Uid)], pedido, ct).ConfigureAwait(false);
        var m = lote.FirstOrDefault(r => r.UniqueId.Id == item.Uid);
        if (m?.Headers == null || m.Flags is not { } flags || flags.HasFlag(MessageFlags.Deleted) ||
            m.UniqueId.Validity != 0 && m.UniqueId.Validity != item.Validade || pasta.UidValidity != item.Validade ||
            MensagemProjetoImap.Ler(m.Headers, item.Uid, item.Validade, item.Data) != item)
            throw MensagemMudou();
        var anexos = m.BodyParts.Where(p => p.IsAttachment).ToArray();
        if (anexos is not [var parte] || !parte.ContentType.IsMimeType("application", "pdf") ||
            !string.Equals(parte.ContentTransferEncoding, "base64", StringComparison.OrdinalIgnoreCase) ||
            parte.Octets < 4 * ((item.Tamanho + 2) / 3))
            throw new InvalidDataException("Não foi encontrado o PDF completo do projeto aprovado.");
        return parte;
    }

    async Task<byte[]> LerPdfProjetoAsync(IMailFolder pasta, ProjetoImap item, CancellationToken ct)
    {
        var parte = await ConferirProjetoAsync(pasta, item, ct).ConfigureAwait(false);
        var chave = new Chave(Conta.Id, pasta.FullName, item.Validade, item.Uid);
        var bytes = new byte[checked((int)item.Tamanho)];
        using var destino = new MemoryStream(bytes, writable: true);
        await DecodificarAsync(pasta, chave, parte, destino, null, ct).ConfigureAwait(false);
        if (pasta.UidValidity != item.Validade || destino.Position != bytes.Length) throw MensagemMudou();
        MensagemProjetoImap.ConferirPdf(item, bytes);
        return bytes;
    }

    public async Task ArquivarProjetoAsync(ViaConferida via, string nome, byte[] pdf, CancellationToken ct)
    {
        ConferirContaDeProjetos();
        ct.ThrowIfCancellationRequested();
        var nova = MensagemProjetoImap.Preparar(via, nome, pdf);
        await GravacaoDeProjetos.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await NaFilaAsync(async (cliente, token) =>
            {
                var pasta = await PastaProjetosAsync(cliente, true, token).ConfigureAwait(false) ?? throw MensagemMudou();
                var validade = pasta.UidValidity;
                var anteriores = await IndiceProjetosAsync(pasta, nova.Id, token).ConfigureAwait(false);
                var gravada = MensagemProjetoImap.Existente(anteriores, nova);
                if (gravada == null)
                {
                    await ConferirPermissoesAsync(pasta, token, AccessRight.AppendMessages).ConfigureAwait(false);
                    using var mensagem = MensagemProjetoImap.Criar(nova, pdf);
                    var uid = await pasta.AppendAsync(mensagem, MessageFlags.Seen, token).ConfigureAwait(false);
                    AtualizarEntrada(pasta.FullName);
                    if (uid is { Validity: > 0 } u && u.Validity != validade) throw MensagemMudou();
                    // Mesmo sem UIDPLUS a nova via precisa aparecer na pasta, com ID e hash exatos.
                    var atuais = await IndiceProjetosAsync(pasta, nova.Id, token).ConfigureAwait(false);
                    gravada = MensagemProjetoImap.Existente(atuais, nova);
                    if (gravada == null || gravada.Validade != validade || uid is { IsValid: true } recebido && recebido.Id != gravada.Uid)
                        throw MensagemMudou();
                }
                await LerPdfProjetoAsync(pasta, gravada, token).ConfigureAwait(false);
                return true;
            }, ct, transferencia: true).ConfigureAwait(false); // Sem repetição automática após APPEND.
        }
        finally { GravacaoDeProjetos.Release(); }
    }
}
