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

    static FolderNamespace RaizProjetos(ImapClient cliente) => cliente.PersonalNamespaces.Count > 0
        ? cliente.PersonalNamespaces[0] : throw new InvalidOperationException("O servidor não informou a pasta pessoal.");

    bool PastaPessoal(ImapClient cliente, IMailFolder pasta) => pasta.Exists && !pasta.IsNamespace &&
        !pasta.Attributes.HasFlag(FolderAttributes.Remote) && !Compartilhada(cliente, pasta.FullName) &&
        Classificar(pasta).Funcao == FuncaoPasta.Comum;

    static async Task ExaminarProjetosAsync(IMailFolder pasta, CancellationToken ct)
    {
        // EXAMINE e BODY.PEEK preservam as marcações de leitura. APPEND independe do modo de abertura.
        if (!Selecionavel(pasta)) throw new InvalidOperationException("A pasta não permite abrir arquivos.");
        await pasta.OpenAsync(FolderAccess.ReadOnly, ct).ConfigureAwait(false);
        if (pasta.UidValidity == 0) throw MensagemMudou();
    }

    async Task<IMailFolder> PastaDaViaAsync(ImapClient cliente, ProjetoImap item, CancellationToken ct)
    {
        var raiz = RaizProjetos(cliente);
        var local = PastaArquivoImap.Identificar(item.Pasta, Prefixo(raiz), raiz.DirectorySeparator);
        if (local == null || local.Localizar(item) != item || item.Despacho != (local.Etapa.Length != 0) ||
            Compartilhada(cliente, item.Pasta)) throw MensagemMudou();
        var pasta = await PastaAsync(cliente, item.Pasta, ct).ConfigureAwait(false);
        if (!PastaPessoal(cliente, pasta)) throw MensagemMudou();
        await ExaminarProjetosAsync(pasta, ct).ConfigureAwait(false);
        if (pasta.UidValidity != item.Validade) throw MensagemMudou();
        return pasta;
    }

    async Task<IMailFolder> CriarEstruturaAsync(ImapClient cliente, DestinoArquivoImap destino, bool despacho,
        CancellationToken ct)
    {
        var raiz = RaizProjetos(cliente);
        var delim = raiz.DirectorySeparator;
        var caminhos = PastaArquivoImap.Validar(destino, despacho, delim);
        var prefixo = Prefixo(raiz);
        var existentes = (await cliente.GetFoldersAsync(raiz, false, ct).ConfigureAwait(false))
            .Where(p => p.Exists && p.FullName.StartsWith(prefixo + PastaArquivoImap.Raiz, StringComparison.OrdinalIgnoreCase))
            .ToLookup(p => p.FullName, StringComparer.OrdinalIgnoreCase);
        var resolvidas = new Dictionary<string, IMailFolder>(StringComparer.OrdinalIgnoreCase);
        var atual = cliente.GetFolder(raiz);
        foreach (var caminho in caminhos)
        {
            atual = cliente.GetFolder(raiz);
            var nome = prefixo;
            foreach (var segmento in caminho)
            {
                nome += segmento;
                if (!resolvidas.TryGetValue(nome, out var filha))
                {
                    if (Compartilhada(cliente, nome) || existentes[nome].Count() > 1)
                        throw new InvalidOperationException("Não foi possível identificar uma única pasta pessoal do processo.");
                    filha = existentes[nome].SingleOrDefault();
                    if (filha == null)
                    {
                        if (atual.DirectorySeparator != delim) throw MensagemMudou();
                        await ConferirPermissoesAsync(atual, ct, AccessRight.CreateFolder).ConfigureAwait(false);
                        try
                        {
                            filha = await atual.CreateAsync(segmento, true, ct).ConfigureAwait(false);
                        }
                        catch (ImapCommandException)
                        {
                            // Outra sessão pode ter criado a mesma pasta simultaneamente (ALREADYEXISTS).
                            try { filha = await atual.GetSubfolderAsync(segmento, ct).ConfigureAwait(false); }
                            catch { throw; }
                        }
                        if (filha == null)
                            throw new InvalidOperationException("Não foi possível criar a pasta do processo na conta.");
                    }
                    if (!PastaPessoal(cliente, filha) || !nome.Equals(filha.FullName, StringComparison.OrdinalIgnoreCase))
                        throw MensagemMudou();
                    resolvidas.Add(nome, filha);
                }
                atual = filha;
                nome = atual.FullName + delim;
            }
        }
        // Validar coloca por último o caminho que deve receber este arquivo.
        await ExaminarProjetosAsync(atual, ct).ConfigureAwait(false);
        return atual;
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
                    throw new InvalidDataException("Os dados da cópia existente estão incompletos. Confira a pasta do processo.");
            }
            if (esperados.Count > 0) throw MensagemMudou();
        }
        if (pasta.UidValidity != validade) throw MensagemMudou();
        return lista;
    }

    // O ID acompanha a emissão mesmo quando uma estação renomeia o processo ou move a via.
    // Consulte apenas os diretórios de arquivo da conta institucional, sem examinar a caixa de entrada.
    async Task<List<ProjetoImap>> IndiceGlobalAsync(ImapClient cliente, string? id, CancellationToken token)
    {
        var raiz = RaizProjetos(cliente);
        var prefixo = Prefixo(raiz);
        var status = cliente.Capabilities.Contains(ImapCapability.ListStatus) ? StatusItems.Count : StatusItems.None;
        var pastas = await cliente.GetFoldersAsync(raiz, status, false, token).ConfigureAwait(false);
        var lista = new List<ProjetoImap>();
        foreach (var pasta in pastas)
        {
            var local = PastaArquivoImap.Identificar(pasta.FullName, prefixo, raiz.DirectorySeparator);
            if (local == null || !PastaPessoal(cliente, pasta) || !Selecionavel(pasta)) continue;
            if (status == StatusItems.None && !pasta.IsOpen)
                await pasta.StatusAsync(StatusItems.Count, token).ConfigureAwait(false);
            if (pasta.Count == 0 && !pasta.IsOpen) continue;
            await ExaminarProjetosAsync(pasta, token).ConfigureAwait(false);
            foreach (var item in await IndiceProjetosAsync(pasta, id, token).ConfigureAwait(false))
                if (id != null || item.Despacho == (local.Etapa.Length != 0)) lista.Add(local.Localizar(item));
        }
        return lista;
    }

    public Task<IReadOnlyList<ProjetoImap>> ListarProjetosAsync(CancellationToken ct)
    {
        ConferirContaDeProjetos();
        return NaFilaAsync<IReadOnlyList<ProjetoImap>>(async (cliente, token) =>
        {
            var lista = await IndiceGlobalAsync(cliente, null, token).ConfigureAwait(false);
            return lista.OrderByDescending(i => i.Data).ThenByDescending(i => i.Uid).ToArray();
        }, ct, leitura: true);
    }

    public Task<byte[]> BaixarProjetoAsync(ProjetoImap item, CancellationToken ct)
    {
        ConferirContaDeProjetos();
        return NaFilaAsync(async (cliente, token) =>
        {
            var pasta = await PastaDaViaAsync(cliente, item, token).ConfigureAwait(false);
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
            var pasta = await PastaDaViaAsync(cliente, item, token).ConfigureAwait(false);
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
            MensagemProjetoImap.Ler(m.Headers, item.Uid, item.Validade, item.Data) !=
                (item with { Pasta = "", Processo = "", Etapa = "", AnoProcesso = 0 }))
            throw MensagemMudou();
        var anexos = m.BodyParts.Where(p => p.IsAttachment).ToArray();
        if (anexos is not [var parte] || !parte.ContentType.IsMimeType("application", "pdf") ||
            !string.Equals(parte.ContentTransferEncoding, "base64", StringComparison.OrdinalIgnoreCase) ||
            parte.Octets < 4 * ((item.Tamanho + 2) / 3))
            throw new InvalidDataException("Não foi encontrado o PDF completo na pasta do processo.");
        return parte;
    }

    async Task<byte[]> LerPdfProjetoAsync(IMailFolder pasta, ProjetoImap item, CancellationToken ct)
    {
        MensagemProjetoImap.ConferirTamanho(item.Tamanho);
        var parte = await ConferirProjetoAsync(pasta, item, ct).ConfigureAwait(false);
        var chave = new Chave(Conta.Id, pasta.FullName, item.Validade, item.Uid);
        var bytes = new byte[checked((int)item.Tamanho)];
        using var destino = new MemoryStream(bytes, writable: true);
        await DecodificarAsync(pasta, chave, parte, destino, null, ct).ConfigureAwait(false);
        if (pasta.UidValidity != item.Validade || destino.Position != bytes.Length) throw MensagemMudou();
        MensagemProjetoImap.ConferirPdf(item, bytes);
        return bytes;
    }

    public async Task ArquivarProjetoAsync(ViaConferida via, string nome, byte[] pdf, DestinoArquivoImap destino, CancellationToken ct,
        bool somenteConferir = false)
    {
        ConferirContaDeProjetos();
        ct.ThrowIfCancellationRequested();
        var nova = MensagemProjetoImap.Preparar(via, nome, pdf);
        using var mensagem = MensagemProjetoImap.Criar(nova, pdf);
        if (!somenteConferir && Conta.LimiteBytes is > 0)
        {
            // APPEND usa CRLF. Conte cabeçalhos, limites e quebras de base64 sem duplicar o anexo.
            var formato = MimeKit.FormatOptions.Default.Clone();
            formato.NewLineFormat = MimeKit.NewLineFormat.Dos;
            formato.EnsureNewLine = true;
            using var medidor = new MimeKit.IO.MeasuringStream();
            await mensagem.WriteToAsync(formato, medidor, ct).ConfigureAwait(false);
            if (medidor.Length > Conta.LimiteBytes)
                throw new InvalidDataException($"A mensagem codificada tem {medidor.Length:N0} bytes e excede o limite da conta de {Conta.LimiteBytes:N0} bytes.");
        }
        await GravacaoDeProjetos.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await NaFilaAsync(async (cliente, token) =>
            {
                var raiz = RaizProjetos(cliente);
                var alvo = PastaArquivoImap.Validar(destino, nova.Despacho, raiz.DirectorySeparator)[^1];
                var caminho = Prefixo(raiz) + string.Join(raiz.DirectorySeparator, alvo);
                var anteriores = await IndiceGlobalAsync(cliente, nova.Id, token).ConfigureAwait(false);
                var gravada = MensagemProjetoImap.Existente(anteriores, nova, caminho);
                if (gravada == null)
                {
                    if (somenteConferir)
                        throw new InvalidDataException("A via já conferida não foi localizada no arquivo institucional. Confira a pasta e a Lixeira antes de registrar.");
                    var pasta = await CriarEstruturaAsync(cliente, destino, nova.Despacho, token).ConfigureAwait(false);
                    var validade = pasta.UidValidity;
                    // Outra estação pode ter concluído a entrega durante a criação das pastas.
                    UniqueId? uid = null;
                    if (MensagemProjetoImap.Existente(await IndiceProjetosAsync(pasta, nova.Id, token).ConfigureAwait(false), nova) == null)
                    {
                        await ConferirPermissoesAsync(pasta, token, AccessRight.AppendMessages).ConfigureAwait(false);
                        uid = await pasta.AppendAsync(mensagem, MessageFlags.Seen, token).ConfigureAwait(false);
                        AtualizarEntrada(pasta.FullName);
                        if (uid is { Validity: > 0 } u && u.Validity != validade) throw MensagemMudou();
                    }
                    // IMAP não oferece APPEND condicional. Ambiguidade após uma corrida impede a publicação do QR.
                    var atuais = await IndiceGlobalAsync(cliente, nova.Id, token).ConfigureAwait(false);
                    gravada = MensagemProjetoImap.Existente(atuais, nova, caminho);
                    if (gravada == null || gravada.Validade != validade || uid is { IsValid: true } recebido && recebido.Id != gravada.Uid)
                        throw MensagemMudou();
                }
                var encontrada = await PastaDaViaAsync(cliente, gravada, token).ConfigureAwait(false);
                await LerPdfProjetoAsync(encontrada, gravada, token).ConfigureAwait(false);
                return true;
            }, ct, transferencia: true).ConfigureAwait(false); // Sem repetição automática após APPEND.
        }
        finally { GravacaoDeProjetos.Release(); }
    }
}
