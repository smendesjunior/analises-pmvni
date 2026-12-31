using System.Text;
using System.Text.Json;
using MailKit;
using MailKit.Net.Imap;
using MimeKit;

namespace Pmvni.Correio.Transporte;

public sealed partial class CorreioMailKit : ICatalogoRemoto
{
    internal const string NomeCatalogo = "PMVNI-Etiquetas-v1-872ae9c65ba24a55ab63e34bef5b757e";
    const string CabecalhoCatalogo = "X-PMVNI-Catalogo";
    const string RemetenteCatalogo = "etiquetas@pmvni.invalid";
    const string DominioCatalogo = "@etiquetas-v1.pmvni.invalid";
    const string TipoCatalogo = "vnd.pmvni.etiquetas+json";
    const int MaximoJson = 32 * 1024, MaximoMime = 48 * 1024;
    // Manter o diário v1 e todos os recibos de edição. Um segundo cliente pode
    // ter um APPEND em trânsito, por isso nunca compactar removendo UIDs.
    const int MaximoRegistros = 16384, MaximoDiario = 32 * 1024 * 1024;
    static readonly UTF8Encoding Utf8Catalogo = new(false, true);

    // Cada fila publica um diário completo, sem alterar os conjuntos já publicados.
    // A conexão de consultas também reconhece registros confirmados pela principal.
    sealed record Diario(string Pasta, uint Validade, uint Proximo, int Quantidade, int Bytes,
        IReadOnlyList<string> Documentos, HashSet<uint> Uids, HashSet<ulong> GmailIds)
    {
        public bool Exclusivo => Quantidade > 0 && Quantidade == Documentos.Count;
    }
    volatile Diario? _diario;
    (string Pasta, uint Validade)? _reservaVazia;

    static bool VersaoConhecida(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12, AllowDuplicateProperties = false });
            var raiz = doc.RootElement;
            return raiz.ValueKind == JsonValueKind.Object && raiz.TryGetProperty("Versao", out var valor) &&
                valor.ValueKind == JsonValueKind.Number && valor.TryGetInt32(out var versao) && versao == 1;
        }
        catch (JsonException) { return false; }
    }

    internal static MimeMessage RegistroCatalogo(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (json.Length > MaximoJson || Utf8Catalogo.GetByteCount(json) > MaximoJson || !VersaoConhecida(json))
            throw new ArgumentException("O registro de etiquetas deve usar a versão 1 e ter no máximo 32 KiB.", nameof(json));
        var mensagem = new MimeMessage
        {
            MessageId = Guid.NewGuid().ToString("N") + DominioCatalogo,
            Subject = NomeCatalogo,
            Body = new MimePart("application", TipoCatalogo)
            {
                Content = new MimeContent(new MemoryStream(Utf8Catalogo.GetBytes(json), writable: false)),
                ContentTransferEncoding = ContentEncoding.Base64
            }
        };
        mensagem.From.Add(new MailboxAddress("", RemetenteCatalogo));
        mensagem.Headers.Add(CabecalhoCatalogo, NomeCatalogo);
        return mensagem;
    }

    internal static string? DecodificarRegistro(Stream fluxo)
    {
        if (fluxo.Length is 0 or > MaximoMime) return null;
        try
        {
            using var mensagem = MimeMessage.Load(fluxo);
            if (mensagem.Headers[CabecalhoCatalogo] != NomeCatalogo || mensagem.Subject != NomeCatalogo ||
                mensagem.MessageId is not { } id || !id.EndsWith(DominioCatalogo, StringComparison.Ordinal) ||
                !Guid.TryParseExact(id.AsSpan(0, id.Length - DominioCatalogo.Length), "N", out _) ||
                mensagem.From is not [MailboxAddress { Address: RemetenteCatalogo }] ||
                mensagem.To.Count + mensagem.Cc.Count + mensagem.Bcc.Count != 0 ||
                mensagem.Headers.Contains(HeaderId.Received) || mensagem.Headers.Contains(HeaderId.ReturnPath) ||
                mensagem.Body is not MimePart { ContentTransferEncoding: ContentEncoding.Base64, Content: { } conteudo } parte ||
                !parte.ContentType.IsMimeType("application", TipoCatalogo)) return null;
            using var dados = new MemoryStream();
            conteudo.DecodeTo(dados);
            if (dados.Length > MaximoJson) return null;
            var json = Utf8Catalogo.GetString(dados.GetBuffer(), 0, (int)dados.Length);
            return VersaoConhecida(json) ? json : null;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidDataException) { return null; }
    }

    static InvalidOperationException ConflitoCatalogo() =>
        new("A pasta de etiquetas está em uso ou não é exclusiva do Editor. Confira as pastas da conta.");

    internal static void ConferirCapacidade(int registros, long? bytes, bool acrescentar = false)
    {
        if (registros <= MaximoRegistros - (acrescentar ? 1 : 0) &&
            (bytes == null || bytes <= MaximoDiario - (acrescentar ? MaximoMime : 0))) return;
        var uso = bytes == null ? "" : $" e {bytes / 1048576d:N2} de {MaximoDiario / 1048576} MiB";
        throw new CapacidadeCatalogoException($"O histórico de etiquetas atingiu o limite com {registros:N0} de " +
            $"{MaximoRegistros:N0} registros{uso}. A sincronização foi suspensa nesta sessão. " +
            "As alterações locais foram preservadas. Solicite a revisão da capacidade da conta.");
    }

    bool PodeSerCatalogo(ImapClient cliente, IMailFolder pasta) =>
        cliente.PersonalNamespaces.Count > 0 && pasta.FullName == Prefixo(cliente.PersonalNamespaces[0]) + NomeCatalogo &&
        !Compartilhada(cliente, pasta.FullName) && pasta.Exists && !pasta.IsNamespace && Selecionavel(pasta) &&
        (pasta.Attributes & (FolderAttributes.HasChildren | FolderAttributes.Remote)) == 0 &&
        Classificar(pasta).Funcao == FuncaoPasta.Comum &&
        !Conta.Pastas.Values.Any(nome => nome == pasta.FullName ||
            nome.StartsWith(pasta.FullName + pasta.DirectorySeparator, StringComparison.Ordinal));

    async Task<(IMailFolder? Pasta, bool Criada)> PastaCatalogoAsync(ImapClient cliente, bool criar, CancellationToken ct)
    {
        if (cliente.PersonalNamespaces.Count == 0) throw ConflitoCatalogo();
        var espaco = cliente.PersonalNamespaces[0];
        var nome = Prefixo(espaco) + NomeCatalogo;
        if (NomeCatalogo.Contains(espaco.DirectorySeparator) || Compartilhada(cliente, nome)) throw ConflitoCatalogo();
        IMailFolder pasta;
        bool criada = false;
        try { pasta = await cliente.GetFolderAsync(nome, ct).ConfigureAwait(false); }
        catch (FolderNotFoundException)
        {
            _diario = null;
            _reservaVazia = null;
            if (!criar) return (null, false);
            var raiz = cliente.GetFolder(espaco);
            pasta = await raiz.CreateAsync(NomeCatalogo, true, ct).ConfigureAwait(false) ?? throw ConflitoCatalogo();
            criada = true;
        }
        if (!PodeSerCatalogo(cliente, pasta)) throw ConflitoCatalogo();
        return (pasta, criada);
    }

    async Task<Diario> AtualizarDiarioAsync(ImapClient cliente, IMailFolder pasta, CancellationToken ct)
    {
        if (_diario is { } salvo && salvo.Pasta == pasta.FullName && !pasta.IsOpen)
        {
            await pasta.StatusAsync(StatusItems.Count | StatusItems.UidValidity | StatusItems.UidNext, ct).ConfigureAwait(false);
            if (salvo.Proximo != 0 && pasta.UidValidity == salvo.Validade && pasta.UidNext?.Id == salvo.Proximo &&
                pasta.Count == salvo.Quantidade) return salvo;
        }
        // EXISTS sozinho não atualiza UIDNEXT. EXAMINE não expurga mensagens.
        if (pasta.IsOpen && cliente.Capabilities.Contains(ImapCapability.Unselect))
            await pasta.CloseAsync(false, ct).ConfigureAwait(false);
        await pasta.OpenAsync(FolderAccess.ReadOnly, ct).ConfigureAwait(false);
        uint validade = pasta.UidValidity, proximo = pasta.UidNext?.Id ?? 0;
        int quantidade = pasta.Count;
        if (validade == 0) throw MensagemMudou();
        ConferirCapacidade(quantidade, null);
        var baseAnterior = _diario;
        if (baseAnterior is null || baseAnterior.Pasta != pasta.FullName || validade != baseAnterior.Validade ||
            baseAnterior.Proximo == 0 || proximo < baseAnterior.Proximo || quantidade < baseAnterior.Quantidade)
            baseAnterior = null;
        if (baseAnterior?.Proximo == proximo && quantidade == baseAnterior.Quantidade) return baseAnterior;

        var campos = MessageSummaryItems.UniqueId | MessageSummaryItems.Size;
        if (Gmail(cliente)) campos |= MessageSummaryItems.GMailMessageId;
        var pedido = new FetchRequest(campos, new[] { CabecalhoCatalogo });
        IMessageSummary[] lote = [];
        if (baseAnterior is not null && proximo > baseAnterior.Proximo)
        {
            var faixa = new UniqueIdRange(validade, baseAnterior.Proximo, proximo - 1);
            var novos = await pasta.FetchAsync(faixa, pedido, ct).ConfigureAwait(false);
            lote = novos.Where(m => m.UniqueId.Id >= baseAnterior.Proximo && m.UniqueId.Id < proximo).ToArray();
        }
        // Uma exclusão em outro cliente pode coincidir com a chegada de novos UIDs.
        if (baseAnterior is null || baseAnterior.Quantidade + lote.Length != quantidade)
        {
            baseAnterior = null;
            if (quantidade > 0) lote = (await pasta.FetchAsync(0, quantidade - 1, pedido, ct).ConfigureAwait(false)).ToArray();
            else lote = [];
        }
        if (validade != pasta.UidValidity || pasta.Count != quantidade ||
            lote.Length + (baseAnterior?.Quantidade ?? 0) != quantidade ||
            lote.Any(m => !m.UniqueId.IsValid || m.Size is null || m.UniqueId.Validity != 0 && m.UniqueId.Validity != validade ||
                proximo > 0 && m.UniqueId.Id >= proximo) ||
            lote.DistinctBy(m => m.UniqueId.Id).Count() != lote.Length) throw MensagemMudou();
        var candidatos = lote.Where(m => m.Size <= MaximoMime && m.Headers?[CabecalhoCatalogo] == NomeCatalogo)
            .OrderBy(m => m.UniqueId.Id).ToArray();
        long bytes = (baseAnterior?.Bytes ?? 0) + candidatos.Sum(m => (long)m.Size!.Value);
        ConferirCapacidade(quantidade, bytes);
        var documentos = new List<string>(baseAnterior?.Documentos ?? []);
        var uids = new HashSet<uint>(baseAnterior?.Uids ?? []);
        var gmailIds = new HashSet<ulong>(baseAnterior?.GmailIds ?? []);
        foreach (var bloco in candidatos.Chunk(100))
        {
            // BODY.PEEK por UID, em lotes. Não confiar na ordem de respostas FETCH.
            var pedidos = bloco.ToDictionary(m => m.UniqueId.Id);
            var respostas = new Dictionary<uint, string?>();
            await ((IImapFolder)pasta).GetStreamsAsync(bloco.Select(m => m.UniqueId).ToArray(),
                (_, _, uid, fluxo, _) =>
                {
                    if (pedidos.TryGetValue(uid.Id, out var item) && fluxo.Length == item.Size)
                        respostas[uid.Id] = DecodificarRegistro(fluxo);
                    return Task.CompletedTask;
                }, ct).ConfigureAwait(false);
            if (validade != pasta.UidValidity || respostas.Count != bloco.Length) throw MensagemMudou();
            foreach (var m in bloco)
            {
                if (respostas[m.UniqueId.Id] is not { } json) continue;
                documentos.Add(json);
                uids.Add(m.UniqueId.Id);
                if (m.GMailMessageId is { } id) gmailIds.Add(id);
            }
        }
        if (validade != pasta.UidValidity || pasta.Count != quantidade) throw MensagemMudou();
        if (quantidade != 0) _reservaVazia = null;
        return _diario = new Diario(pasta.FullName, validade, proximo, quantidade, (int)bytes,
            documentos.AsReadOnly(), uids, gmailIds);
    }

    async Task<bool> OcultarCatalogoAsync(ImapClient cliente, IMailFolder pasta, CancellationToken ct)
    {
        if (!PodeSerCatalogo(cliente, pasta)) return false;
        try { return (await AtualizarDiarioAsync(cliente, pasta, ct).ConfigureAwait(false)).Exclusivo; }
        catch (Exception ex) when (ex is InvalidOperationException or ImapCommandException or FolderNotFoundException)
        {
            // Em dúvida, mantenha a pasta visível. Uma falha do catálogo não bloqueia o correio.
            return false;
        }
    }

    // No Gmail o mesmo item também pode aparecer em Todos os e-mails. Apenas
    // IDs já confirmados pela leitura do MIME privado podem ser ocultados.
    bool RegistroInterno(Resumo item)
    {
        bool Confirmado(Diario? diario) => diario != null &&
            (diario.Pasta == item.Chave.Pasta && diario.Validade == item.Chave.UidValidity && diario.Uids.Contains(item.Chave.Uid) ||
             item.GmailMessageId is { } id && diario.GmailIds.Contains(id) && item.Assunto == NomeCatalogo);
        return Confirmado(_diario) || Confirmado(_principal?._diario);
    }

    Task<IReadOnlyList<string>> ICatalogoRemoto.LerCatalogoAsync(CancellationToken ct) =>
        NaFilaAsync<IReadOnlyList<string>>(async (cliente, token) =>
        {
            var (pasta, _) = await PastaCatalogoAsync(cliente, false, token).ConfigureAwait(false);
            if (pasta is null) return [];
            return (await AtualizarDiarioAsync(cliente, pasta, token).ConfigureAwait(false)).Documentos;
        }, ct, leitura: true);

    async Task ICatalogoRemoto.AcrescentarCatalogoAsync(string json, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var registro = RegistroCatalogo(json);
        await NaFilaAsync(async (cliente, token) =>
        {
            var (pasta, criada) = await PastaCatalogoAsync(cliente, true, token).ConfigureAwait(false);
            if (pasta is null) throw ConflitoCatalogo();
            var diario = await AtualizarDiarioAsync(cliente, pasta, token).ConfigureAwait(false);
            // O nome sozinho não autoriza ocupar uma pasta vazia criada por outra pessoa.
            if (criada && diario.Quantidade == 0) _reservaVazia = (diario.Pasta, diario.Validade);
            if (!diario.Exclusivo && _reservaVazia != (diario.Pasta, diario.Validade)) throw ConflitoCatalogo();
            ConferirCapacidade(diario.Quantidade, diario.Bytes, acrescentar: true);
            await ConferirPermissoesAsync(pasta, token, AccessRight.AppendMessages).ConfigureAwait(false);
            await pasta.AppendAsync(registro, MessageFlags.Seen, token).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false); // APPEND nunca é repetido em caso de confirmação ambígua.
    }
}
