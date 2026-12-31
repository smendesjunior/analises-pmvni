using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MimeKit;
using System.Text;

namespace Pmvni.Correio.Transporte;

public sealed partial class CorreioMailKit : IListaPorData
{
    Task<OrdemDaLista?> IListaPorData.OrdenarPorDataAsync(string pasta, CancellationToken ct) =>
        NaFilaAsync<OrdemDaLista?>(async (cliente, token) =>
        {
            if (!cliente.Capabilities.Contains(ImapCapability.Sort)) return null;
            var atual = await AbrirAsync(cliente, pasta, false, token).ConfigureAwait(false);
            if (atual.Count <= Buscador.PorPagina) return null;
            var validade = atual.UidValidity;
            try
            {
                // A lista ordenada contém apenas os identificadores ativos. Os resumos
                // chegam em páginas e a próxima atualização reconstrói a ordem.
                var ordem = await atual.SortAsync(SearchQuery.NotDeleted, [MailKit.Search.OrderBy.ReverseDate], token)
                    .ConfigureAwait(false);
                if (atual.UidValidity != validade || ordem.Any(u => !u.IsValid || u.Validity != 0 && u.Validity != validade))
                    throw MensagemMudou();
                var uids = ordem.Select(u => u.Id).Distinct().ToArray();
                return uids.Length == 0 ? null : new(Conta.Id, pasta, validade, uids);
            }
            catch (ImapCommandException) { return null; }
            catch (NotSupportedException) { return null; }
        }, ct, leitura: true);

    static bool Gmail(ImapClient cliente) => cliente.Capabilities.Contains(ImapCapability.GMailExt1);
    static UniqueId Uid(Chave chave) => new(chave.UidValidity, chave.Uid);

    static FetchRequest PedidoResumo(ImapClient cliente, IMailFolder pasta)
    {
        var itens = MessageSummaryItems.UniqueId | MessageSummaryItems.Flags | MessageSummaryItems.Envelope |
            MessageSummaryItems.InternalDate | MessageSummaryItems.BodyStructure | MessageSummaryItems.Size |
            MessageSummaryItems.References;
        // O fallback automático de PreviewText baixa trechos de cada mensagem, inclusive durante a busca.
        if (cliente.Capabilities.Contains(ImapCapability.Preview)) itens |= MessageSummaryItems.PreviewText;
        if (pasta.Supports(FolderFeature.ModSequences)) itens |= MessageSummaryItems.ModSeq;
        if (Gmail(cliente)) itens |= MessageSummaryItems.GMailLabels | MessageSummaryItems.GMailMessageId |
            MessageSummaryItems.GMailThreadId;
        return new FetchRequest(itens, new[] { "References", "Auto-Submitted" });
    }

    static bool Disponivel(IMessageSummary m, IMailFolder pasta) => m.UniqueId.IsValid &&
        (m.UniqueId.Validity == 0 || m.UniqueId.Validity == pasta.UidValidity) && m.Envelope is not null &&
        m.Flags is { } flags && !flags.HasFlag(MessageFlags.Deleted);

    static string Secao(BodyPart parte) => string.IsNullOrEmpty(parte.PartSpecifier) ? "TEXT" : parte.PartSpecifier;

    static IEnumerable<BodyPartBasic> PartesDeArquivo(IMessageSummary m)
    {
        foreach (var parte in m.BodyParts)
        {
            if (parte.IsAttachment || !string.IsNullOrWhiteSpace(parte.FileName) ||
                (parte is not BodyPartText { IsPlain: true } && parte is not BodyPartText { IsHtml: true }))
                yield return parte;
        }
    }

    internal static (AnexoRemoto[] Anexos, AnexoRemoto[] Incorporadas) SepararArquivos(IMessageSummary m)
    {
        List<AnexoRemoto> anexos = [], incorporadas = [];
        bool temHtml = m.HtmlBody != null;
        foreach (var a in PartesDeArquivo(m))
        {
            var arquivo = new AnexoRemoto(Secao(a),
                string.IsNullOrWhiteSpace(a.FileName) ? NomeDaParte(a) : a.FileName,
                a.ContentType.MimeType.ToLowerInvariant(), a.Octets, a.ContentId?.Trim('<', '>'));
            // A estrutura MIME já inclui os recursos do HTML, mesmo em mensagens citadas.
            // Um arquivo anexado explicitamente pode ter CID e deve continuar acessível.
            if (temHtml && !a.IsAttachment && !string.IsNullOrWhiteSpace(arquivo.Cid) &&
                arquivo.Tipo.StartsWith("image/", StringComparison.Ordinal))
                incorporadas.Add(arquivo);
            else
                anexos.Add(arquivo);
        }
        return (anexos.ToArray(), incorporadas.ToArray());
    }

    Resumo Converter(IMailFolder pasta, IMessageSummary m)
    {
        if (!Disponivel(m, pasta)) throw MensagemMudou();
        var (anexos, incorporadas) = SepararArquivos(m);
        var env = m.Envelope!;
        var flags = m.Flags!.Value;
        var previa = NormalizarPrevia(m.PreviewText);
        var autoSubmitted = m.Headers?["Auto-Submitted"]?.Trim();
        var chave = new Chave(Conta.Id, pasta.FullName, pasta.UidValidity, m.UniqueId.Id);
        var etiquetas = m.GMailLabels?.ToArray() ?? m.Keywords?.ToArray() ?? [];
        if (MarcadorDaPasta(pasta) is { } propria && !etiquetas.Contains(propria, StringComparer.Ordinal))
            etiquetas = [.. etiquetas, propria];
        return new Resumo(chave, env.Subject ?? "", env.From.ToString(),
            env.Date ?? m.InternalDate ?? DateTimeOffset.UnixEpoch)
        {
            Para = env.To.ToString(),
            Cc = env.Cc.ToString(),
            ResponderPara = env.ReplyTo.ToString(),
            Previa = previa,
            OrigemPrevia = previa.Length == 0 ? OrigemDoTexto(m, chave) : null,
            MessageId = Conversas.Id(env.MessageId),
            EmRespostaA = Conversas.Id(env.InReplyTo),
            Referencias = m.References?.Select(Conversas.Id).Where(id => id.Length > 0).ToArray() ?? [],
            Automatica = !string.IsNullOrEmpty(autoSubmitted) && !autoSubmitted.Equals("no", StringComparison.OrdinalIgnoreCase),
            GmailMessageId = m.GMailMessageId,
            GmailThreadId = m.GMailThreadId,
            MarcadoresGmail = (m.Fields & MessageSummaryItems.GMailLabels) != 0,
            Etiquetas = etiquetas,
            Lida = flags.HasFlag(MessageFlags.Seen),
            Estrela = flags.HasFlag(MessageFlags.Flagged),
            Respondida = flags.HasFlag(MessageFlags.Answered),
            Rascunho = flags.HasFlag(MessageFlags.Draft),
            Bytes = m.Size ?? 0,
            ModSeq = m.ModSeq,
            Anexos = anexos,
            ImagensIncorporadas = incorporadas
        };
    }

    static string NomeDaParte(BodyPartBasic parte)
    {
        var extensao = parte.ContentType.MimeType.ToLowerInvariant() switch
        {
            "message/rfc822" => ".eml",
            "text/calendar" => ".ics",
            "text/vcard" or "text/x-vcard" => ".vcf",
            "application/pdf" => ".pdf",
            "image/png" => ".png",
            "image/jpeg" => ".jpg",
            "image/gif" => ".gif",
            "image/webp" => ".webp",
            _ => ".bin"
        };
        return "anexo-" + Secao(parte) + extensao;
    }

    static async Task<IMessageSummary> ObterAsync(ImapClient cliente, IMailFolder pasta, Chave chave, CancellationToken ct)
    {
        if (pasta.UidValidity != chave.UidValidity) throw MensagemMudou();
        var itens = await pasta.FetchAsync([Uid(chave)], PedidoResumo(cliente, pasta), ct).ConfigureAwait(false);
        // O servidor pode intercalar respostas FETCH de outras mensagens. Nunca aceitar o primeiro item por posição.
        if (pasta.UidValidity != chave.UidValidity) throw MensagemMudou();
        return itens.FirstOrDefault(m => m.UniqueId.Id == chave.Uid && Disponivel(m, pasta)) ?? throw MensagemMudou();
    }

    public Task<Resumo> ResumoAsync(Chave chave, CancellationToken ct)
    {
        ValidarChave(chave);
        return NaFilaAsync(async (cliente, token) =>
        {
            var pasta = await AbrirAsync(cliente, chave, false, token).ConfigureAwait(false);
            return Converter(pasta, await ObterAsync(cliente, pasta, chave, token).ConfigureAwait(false));
        }, ct, leitura: true);
    }

    public Task<IReadOnlyList<Resumo>> AtualizarResumosAsync(IReadOnlyList<Chave> chaves, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(chaves);
        ct.ThrowIfCancellationRequested();
        var distintas = chaves.Distinct().ToArray();
        if (distintas.Length == 0) return Task.FromResult<IReadOnlyList<Resumo>>([]);
        foreach (var chave in distintas) ValidarChave(chave);
        return NaFilaAsync<IReadOnlyList<Resumo>>(async (cliente, token) =>
        {
            var confirmadas = new Dictionary<Chave, Resumo>();
            foreach (var grupo in distintas.GroupBy(c => c.Pasta, StringComparer.Ordinal))
            {
                var primeira = grupo.First();
                if (grupo.Any(c => c.UidValidity != primeira.UidValidity)) throw MensagemMudou();
                var pasta = await AbrirAsync(cliente, primeira, false, token).ConfigureAwait(false);
                var procuradas = grupo.ToDictionary(c => c.Uid);
                var uids = grupo.OrderBy(c => c.Uid).Select(Uid).ToArray();
                var lote = await pasta.FetchAsync(uids, PedidoResumo(cliente, pasta), token).ConfigureAwait(false);
                if (pasta.UidValidity != primeira.UidValidity) throw MensagemMudou();
                var recebidas = new HashSet<uint>();
                foreach (var item in lote)
                {
                    // FETCH não solicitado de outro UID pode chegar intercalado ao nosso.
                    if (!procuradas.TryGetValue(item.UniqueId.Id, out var chave)) continue;
                    if (item.Flags?.HasFlag(MessageFlags.Deleted) == true) continue;
                    var resumo = Converter(pasta, item);
                    recebidas.Add(chave.Uid);
                    if (!RegistroInterno(resumo)) confirmadas[chave] = resumo;
                }
                // Uma resposta truncada também pode terminar em OK. Confirme
                // a ausência sem baixar de novo os envelopes já recebidos.
                var faltantes = uids.Where(u => !recebidas.Contains(u.Id)).ToArray();
                foreach (var bloco in faltantes.Chunk(Buscador.PorPagina))
                {
                    var criterio = SearchQuery.NotDeleted.And(SearchQuery.Uids(bloco));
                    var existentes = await pasta.SearchAsync(criterio, token).ConfigureAwait(false);
                    if (pasta.UidValidity != primeira.UidValidity || existentes.Count > 0) throw MensagemMudou();
                }
                Registrar(pasta, uids.Where(u => confirmadas.ContainsKey(procuradas[u.Id])));
            }
            return distintas.Where(confirmadas.ContainsKey).Select(c => confirmadas[c]).ToArray();
        }, ct);
    }

    // UIDNEXT delimita o intervalo sem precisar refazer o FETCH dos itens já vistos.
    // A ordem de chegada mantém as ações do pai disponíveis para a resposta seguinte.
    public Task<FaixaChegadas> ChegadasAsync(uint desde, uint ateExclusivo, CancellationToken ct) =>
        NaFilaAsync(async (cliente, token) =>
        {
            var pasta = await AbrirAsync(cliente, "INBOX", false, token).ConfigureAwait(false);
            uint validade = pasta.UidValidity;
            if (desde == 0 || desde >= ateExclusivo) return new FaixaChegadas([], validade, ateExclusivo);
            uint fim = desde + Math.Min(ateExclusivo - desde, (uint)Buscador.PorPagina);
            var faixa = new UniqueIdRange(validade, desde, fim - 1);
            var lote = await pasta.FetchAsync(faixa, PedidoResumo(cliente, pasta), token).ConfigureAwait(false);
            if (validade != pasta.UidValidity) throw MensagemMudou();
            var validos = lote.Where(m => Disponivel(m, pasta) && m.UniqueId.Id >= desde && m.UniqueId.Id < fim)
                .DistinctBy(m => m.UniqueId.Id).OrderBy(m => m.UniqueId.Id).ToArray();
            if (validos.Length < fim - desde)
            {
                // Um FETCH parcial também pode terminar em OK. Diferencie um UID
                // existente sem envelope de uma lacuna legítima antes de avançar.
                var ate = validos.Length == 0 ? ateExclusivo : fim;
                var criterio = SearchQuery.NotDeleted.And(SearchQuery.Uids(new UniqueIdRange(validade, desde, ate - 1)));
                if (validos.Length != 0)
                    criterio = criterio.And(SearchQuery.Not(SearchQuery.Uids(validos.Select(m => m.UniqueId).ToArray())));
                uint proximo;
                if (cliente.Capabilities.Contains(ImapCapability.ESearch))
                {
                    var achados = await pasta.SearchAsync(SearchOptions.Count | SearchOptions.Min, criterio, token).ConfigureAwait(false);
                    proximo = achados.Count == 0 ? ate : achados.Min?.Id ?? throw MensagemMudou();
                }
                else
                {
                    var ids = await pasta.SearchAsync(criterio, token).ConfigureAwait(false);
                    proximo = ids.Count == 0 ? ate : ids.Min(u => u.Id);
                }
                if (validade != pasta.UidValidity || proximo < fim || proximo > ate) throw MensagemMudou();
                fim = proximo;
            }
            Registrar(pasta, validos.Select(m => m.UniqueId));
            return new FaixaChegadas(validos.Select(m => Converter(pasta, m)).ToArray(), validade, fim);
        }, ct, leitura: true);

    public Task<PaginaRemota> PaginaAsync(string pasta, uint? antesUid, int limite, CancellationToken ct) =>
        NaFilaAsync(async (cliente, token) =>
        {
            var atual = await AbrirAsync(cliente, pasta, false, token).ConfigureAwait(false);
            limite = Math.Clamp(limite, 1, 100);
            if (antesUid is null) await cliente.NoOpAsync(token).ConfigureAwait(false);
            if (atual.Count == 0 || antesUid is <= 1) return new PaginaRemota([], false, atual.UidValidity, atual.Count);
            var pedido = PedidoResumo(cliente, atual);
            var validade = atual.UidValidity;
            // Somente a primeira leitura usa números de sequência. Para continuar, use a fronteira de UIDs
            // da página anterior, que permanece estável mesmo que novas mensagens cheguem entre leituras.
            var lote = antesUid is null
                ? await atual.FetchAsync(Math.Max(atual.Count - limite, 0), atual.Count - 1, pedido, token).ConfigureAwait(false)
                : await atual.FetchAsync(new UniqueIdRange(validade, (uint)Math.Max(1L, (long)antesUid.Value - limite),
                    antesUid.Value - 1), pedido, token).ConfigureAwait(false);
            if (validade != atual.UidValidity) throw MensagemMudou();
            var validos = lote.Where(m => Disponivel(m, atual) && (antesUid is null || m.UniqueId.Id < antesUid))
                .DistinctBy(m => m.UniqueId.Id).OrderByDescending(m => m.UniqueId.Id).Take(limite).ToArray();
            // Um FETCH parcial não deve deslocar o limite da próxima página sobre um UID não lido.
            if (validos.Length < Math.Min(limite, atual.Count))
                return await BuscarNaPastaAsync(cliente, atual, new ConsultaRemota(), antesUid, limite, token).ConfigureAwait(false);
            Registrar(atual, validos.Select(m => m.UniqueId));
            var itens = validos.Select(m => Converter(atual, m)).Where(m => !RegistroInterno(m)).ToArray();
            bool haMais = validos.Length > 0 && validos[^1].Index > 0;
            if (itens.Length == 0 && haMais)
                return await BuscarNaPastaAsync(cliente, atual, new ConsultaRemota(), validos[^1].UniqueId.Id, limite, token)
                    .ConfigureAwait(false);
            return new PaginaRemota(itens, haMais, validade, atual.Count - (validos.Length - itens.Length));
        }, ct, leitura: true);

    static readonly UnicodeEncoding Utf16Be = new(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true);

    // X-GM-LABELS usa nomes de pastas. No IMAP4rev1, o STORE do MailKit aplica UTF-7
    // modificado, mas HasGMailLabel escreve o texto de pesquisa na codificação de SEARCH.
    // Usar a mesma representação do STORE, inclusive para '&' literal e pares substitutos.
    internal static string MarcadorParaBusca(string chave, bool utf8)
    {
        if (utf8 || chave.All(c => c is >= ' ' and <= '~' && c != '&')) return chave;
        var destino = new StringBuilder(chave.Length);
        for (int i = 0; i < chave.Length;)
        {
            if (chave[i] is >= ' ' and <= '~')
            {
                if (chave[i] == '&') destino.Append("&-");
                else destino.Append(chave[i]);
                i++;
                continue;
            }
            int inicio = i++;
            while (i < chave.Length && chave[i] is < ' ' or > '~') i++;
            var grupo = Convert.ToBase64String(Utf16Be.GetBytes(chave[inicio..i])).TrimEnd('=').Replace('/', ',');
            destino.Append('&').Append(grupo).Append('-');
        }
        return destino.ToString();
    }

    string? _prefixoProvado;
    bool _separarCabecalhos;

    // Há servidores que só pesquisam IDs inteiros ou ignoram delimitadores.
    // Antes de usar um prefixo como condição redundante, prove-o nos três
    // cabeçalhos de um UID já lido na mesma conexão, conta, pasta e validade.
    async Task<string?> PrefixoAsync(IMailFolder pasta, ConsultaRemota c, CancellationToken ct)
    {
        if (_prefixoProvado == "" || c.Historico is not { } historico ||
            c.Referencias is not { Length: >= 3 } ids) return null;
        var comum = 0;
        while (comum < Math.Min(12, ids[0].Length) && char.IsAsciiLetterOrDigit(ids[0][comum]) &&
            ids.All(id => id.Length > comum && id[comum] == ids[0][comum])) comum++;
        string inicio = comum >= 3 ? ids[0][..comum] : "";
        var prefixo = "<" + inicio;
        if (_prefixoProvado == prefixo) return prefixo;
        bool Compativel(string valor) => valor.Length > 0 && valor.StartsWith(inicio, StringComparison.Ordinal);
        var prova = historico.Lidos.Values.FirstOrDefault(m =>
            m.Chave.ContaId == Conta.Id && m.Chave.Pasta == pasta.FullName && m.Chave.UidValidity == pasta.UidValidity &&
            Compativel(m.MessageId) && Compativel(m.EmRespostaA) && m.Referencias.Any(Compativel));
        if (prova is null) return null;
        var teste = SearchQuery.Uids([Uid(prova.Chave)])
            .And(SearchQuery.HeaderContains("Message-ID", prefixo))
            .And(SearchQuery.HeaderContains("In-Reply-To", prefixo))
            .And(SearchQuery.HeaderContains("References", prefixo));
        try
        {
            var achados = await pasta.SearchAsync(teste, ct).ConfigureAwait(false);
            if (achados.Count == 1 && achados[0].Id == prova.Chave.Uid && prova.Chave.UidValidity == pasta.UidValidity)
                return _prefixoProvado = prefixo;
        }
        catch (ImapCommandException) { /* Retome a pesquisa exata sem a condição adicional. */ }
        _prefixoProvado = "";
        return null;
    }

    // Alguns servidores distinguem até nomes com e sem acento em SEARCH.
    // Limite a expansão a uma substituição por vez e mantenha frases longas
    // dentro do orçamento do comando, mesmo repetidas nos cinco campos.
    internal static IEnumerable<string> Grafias(string texto)
    {
        yield return texto;
        if (texto.Length > 128) yield break;
        string simples = new(texto.Normalize(NormalizationForm.FormD)
            .Where(c => char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
        if (simples.Length == 0) yield break;
        if (simples != texto) yield return simples;
        if (simples.Length > 32 || !simples.All(c => char.IsAsciiLetter(c) || c is ' ' or '-')) yield break;
        int restantes = 12;
        for (int i = 0; i < simples.Length; i++)
        {
            string opcoes = char.ToLowerInvariant(simples[i]) switch
            {
                'a' => "áãâà", 'e' => "éê", 'i' => "í", 'o' => "óôõ", 'u' => "úü", 'c' => "ç", _ => ""
            };
            foreach (char letra in opcoes)
            {
                string variante = simples[..i] + letra + simples[(i + 1)..];
                if (variante.Equals(texto, StringComparison.OrdinalIgnoreCase)) continue;
                yield return variante;
                if (--restantes == 0) yield break;
            }
        }
    }

    internal static SearchQuery Consulta(ConsultaRemota c, bool gmail, bool utf8 = false, string? prefixo = null,
        string? marcadorDaPasta = null, bool literal = false)
    {
        var filtro = SearchQuery.NotDeleted;
        if (!string.IsNullOrWhiteSpace(c.Texto))
        {
            IEnumerable<string> grafias = literal ? [c.Texto] : Grafias(c.Texto);
            SearchQuery[] termos = c.Cabecalhos
                ? grafias.SelectMany(t => new[] { SearchQuery.SubjectContains(t), SearchQuery.FromContains(t),
                    SearchQuery.ToContains(t), SearchQuery.CcContains(t), SearchQuery.BccContains(t) }).ToArray()
                : grafias.Select(SearchQuery.MessageContains).ToArray();
            filtro = filtro.And(Ou(termos, 0, termos.Length));
        }
        if (!string.IsNullOrWhiteSpace(c.De)) filtro = filtro.And(SearchQuery.FromContains(c.De));
        if (!string.IsNullOrWhiteSpace(c.Para))
            filtro = filtro.And(SearchQuery.ToContains(c.Para).Or(SearchQuery.CcContains(c.Para)).Or(SearchQuery.BccContains(c.Para)));
        if (!string.IsNullOrWhiteSpace(c.Assunto)) filtro = filtro.And(SearchQuery.SubjectContains(c.Assunto));
        if (!string.IsNullOrWhiteSpace(c.Corpo)) filtro = filtro.And(SearchQuery.BodyContains(c.Corpo));
        if (c.Desde is { } desde) filtro = filtro.And(SearchQuery.SentSince(desde.Date));
        if (c.Antes is { } antes) filtro = filtro.And(SearchQuery.SentBefore(antes.Date));
        if (c.NaoLidas) filtro = filtro.And(SearchQuery.NotSeen);
        if (c.Estrela) filtro = filtro.And(SearchQuery.Flagged);
        if (c.ChavesEtiquetas is { } chaves)
        {
            if (chaves.Length is 0 or > ConsultaRemota.MaximoChavesEtiquetas ||
                chaves.Any(chave => !ChaveValida(chave, gmail)))
                throw new ArgumentException("Escolha de uma a 16 etiquetas válidas da conta.");
            // A presença na pasta do Gmail já satisfaz o OU de etiquetas quando a chave
            // exata foi pedida. X-GM-LABELS pode omiti-la. Preserve os demais critérios.
            if (!gmail || marcadorDaPasta == null || !chaves.Contains(marcadorDaPasta, StringComparer.Ordinal))
            {
                var marcas = chaves.Distinct(gmail ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase)
                    .Select(chave => gmail ? SearchQuery.HasGMailLabel(MarcadorParaBusca(chave, utf8)) :
                        SearchQuery.HasKeyword(chave)).ToArray();
                filtro = filtro.And(Ou(marcas, 0, marcas.Length));
            }
        }
        if (c.MessageId is not null) filtro = filtro.And(SearchQuery.HeaderContains("Message-ID", IdExato(c.MessageId)));
        if (c.ConversasGmail is { } idsGmail)
        {
            if (!gmail || idsGmail.Length is 0 or > Buscador.PorPagina || idsGmail.Contains(0UL))
                throw new InvalidOperationException("A consulta de conversas do Gmail é inválida.");
            var termos = idsGmail.Select(id => SearchQuery.GMailThreadId(id)).ToArray();
            return filtro.And(Ou(termos, 0, termos.Length));
        }
        if (gmail && c.GmailThreadId is { } thread)
            return filtro.And(SearchQuery.GMailThreadId(thread));
        if (c.Referencias is { Length: > 0 })
        {
            var ids = c.Referencias.Select(IdExato).Distinct(StringComparer.Ordinal).ToArray();
            SearchQuery Campo(string nome)
            {
                var termos = ids.Select(id => SearchQuery.HeaderContains(nome, id)).ToArray();
                var exata = Ou(termos, 0, termos.Length);
                return prefixo is null || (nome == "Message-ID" && prefixo == "<")
                    ? exata : SearchQuery.HeaderContains(nome, prefixo).And(exata);
            }
            // O servidor ainda precisa confirmar pelo menos um ID completo.
            filtro = filtro.And(Campo("Message-ID").Or(Campo("In-Reply-To")).Or(Campo("References")));
        }
        else if (c.GmailThreadId is not null)
            throw new InvalidOperationException("O servidor não oferece esta pesquisa por conversa do Gmail.");
        return filtro;

        static SearchQuery Ou(SearchQuery[] termos, int inicio, int tamanho) => tamanho == 1 ? termos[inicio] :
            Ou(termos, inicio, tamanho / 2).Or(Ou(termos, inicio + tamanho / 2, tamanho - tamanho / 2));
    }

    static string IdExato(string id)
    {
        var limpo = Conversas.Id(id);
        if (limpo.Length is 0 or > 998 || limpo.Any(char.IsControl) || limpo.Contains('<') || limpo.Contains('>'))
            throw new ArgumentException("Message-ID inválido.");
        return "<" + limpo + ">";
    }

    public Task<PaginaRemota> BuscarAsync(string pasta, ConsultaRemota consulta, uint? antesUid, int limite, CancellationToken ct)
    {
        // A seleção da interface pode mudar enquanto aguardamos a fila da conexão.
        if (consulta.ChavesEtiquetas is { } chaves)
        {
            if (chaves.Length > ConsultaRemota.MaximoChavesEtiquetas)
                throw new ArgumentException("Use até 16 etiquetas por pesquisa e conta.");
            consulta = consulta with { ChavesEtiquetas = [.. chaves] };
        }
        return NaFilaAsync(async (cliente, token) =>
        {
            var atual = await AbrirAsync(cliente, pasta, false, token).ConfigureAwait(false);
            limite = Math.Clamp(limite, 1, 100);
            // No IMAP sem o índice do Gmail, um TEXT sem faixa pode exceder o
            // prazo da pasta antes de retornar até a primeira ocorrência. Conte
            // UIDs existentes, sem baixar conteúdo ou presumir UIDs consecutivos.
            const int faixa = 150;
            uint? proxima = null;
            var validade = atual.UidValidity;
            if (consulta.PorFaixas && !Gmail(cliente) && atual.Count > faixa && !(antesUid <= faixa + 1))
            {
                var (ids, total) = await IdentificadoresDaBuscaAsync(cliente, atual, new(), validade, antesUid,
                    faixa + 1, token).ConfigureAwait(false);
                if (validade != atual.UidValidity) throw MensagemMudou();
                if (total > faixa)
                {
                    proxima = ids.OrderByDescending(u => u.Id).ElementAt(faixa - 1).Id;
                    consulta = consulta with { UidMinimo = proxima };
                }
            }
            var pagina = await BuscarNaPastaAsync(cliente, atual, consulta, antesUid, limite, token).ConfigureAwait(false);
            if (validade != atual.UidValidity) throw MensagemMudou();
            // Se o lote encheu, a menor ocorrência ainda é o próximo cursor.
            return proxima == null ? pagina : pagina with
            {
                HaMais = true, Total = null, ContinuarAntesDe = pagina.HaMais ? null : proxima
            };
        }, ct, leitura: true);
    }

    async Task<(IList<UniqueId> Uids, int Total)> IdentificadoresDaBuscaAsync(ImapClient cliente, IMailFolder pasta,
        ConsultaRemota consulta, uint validade, uint? antesUid, int limite, CancellationToken ct)
    {
        bool gmail = Gmail(cliente), utf8 = pasta.Supports(FolderFeature.UTF8);
        var marcador = consulta.ChavesEtiquetas == null ? null : MarcadorDaPasta(pasta);
        bool porReferencias = !(gmail && consulta.GmailThreadId.HasValue) && consulta.Referencias is { Length: > 0 };
        bool dividir = porReferencias && (_separarCabecalhos || (consulta.Referencias is [var isolada] &&
            ConsultaRemota.BytesReferencia(isolada) > ConsultaRemota.OrcamentoReferencias));
        SearchQuery Limitar(SearchQuery criterio)
        {
            uint inicio = consulta.UidMinimo ?? 1;
            if (antesUid is { } antes)
                return criterio.And(SearchQuery.Uids(new UniqueIdRange(validade, inicio, antes - 1)));
            // UID n:* também inclui o último item quando n está além do fim da
            // pasta. Exclua a faixa já conferida para não repetir o FETCH.
            return inicio == 1 ? criterio :
                criterio.And(SearchQuery.Not(SearchQuery.Uids(new UniqueIdRange(validade, 1, inicio - 1))));
        }
        void Conferir()
        {
            ct.ThrowIfCancellationRequested();
            if (pasta.UidValidity != validade) throw MensagemMudou();
        }

        if (!dividir)
        {
            bool literal = false;
            var prefixo = porReferencias ? await PrefixoAsync(pasta, consulta, ct).ConfigureAwait(false) : null;
            while (true)
            {
                Conferir();
                var criterio = Limitar(Consulta(consulta, gmail, utf8, prefixo, marcador, literal));
                try
                {
                    if (cliente.Capabilities.Contains(ImapCapability.Partial))
                    {
                        var r = await pasta.SearchAsync(SearchOptions.Count, criterio,
                            new PartialRange(-1, -limite), ct).ConfigureAwait(false);
                        return (r.UniqueIds, r.Count);
                    }
                    // IMAP4rev1 sem PARTIAL devolve apenas os identificadores.
                    var uids = await pasta.SearchAsync(criterio, ct).ConfigureAwait(false);
                    return (uids, uids.Count);
                }
                catch (ImapCommandException ex) when (!literal && consulta.Texto != null &&
                    ex.Response == ImapCommandResponse.Bad)
                {
                    literal = true;
                }
                catch (ImapCommandException ex) when (porReferencias && ex.Response == ImapCommandResponse.Bad)
                {
                    // Alguns servidores aceitam a prova de prefixo mas não o grupo
                    // dentro de OR. Tente a busca exata sem o predicado redundante.
                    if (prefixo is null) break;
                    _prefixoProvado = "";
                    prefixo = null;
                }
            }
        }

        // Servidor sem OR de cabeçalhos ou um ID isolado que não cabe três vezes
        // no mesmo comando. Nunca omita os demais filtros nem faça FETCH dos corpos.
        // Não trate NO (permissão, limite etc.) como incompatibilidade de sintaxe.
        var comum = Limitar(Consulta(consulta with { Referencias = null, GmailThreadId = null }, gmail, utf8,
            marcadorDaPasta: marcador));
        var ids = consulta.Referencias!.Select(IdExato).Distinct(StringComparer.Ordinal).ToArray();
        var unicos = new HashSet<UniqueId>();
        Conferir();
        foreach (var campo in new[] { "Message-ID", "In-Reply-To", "References" })
        {
            foreach (var id in ids)
            {
                var um = comum.And(SearchQuery.HeaderContains(campo, id));
                var encontrados = await pasta.SearchAsync(um, ct).ConfigureAwait(false);
                Conferir();
                unicos.UnionWith(encontrados);
            }
        }
        // Só memorize a alternativa quando todas as consultas simples funcionarem.
        if (!dividir) _separarCabecalhos = true;
        return (unicos.ToArray(), unicos.Count);
    }

    async Task<PaginaRemota> BuscarNaPastaAsync(ImapClient cliente, IMailFolder pasta, ConsultaRemota consulta,
        uint? antesUid, int limite, CancellationToken ct)
    {
        while (true)
        {
            var pagina = await BuscarPaginaAsync(cliente, pasta, consulta, antesUid, limite, ct).ConfigureAwait(false);
            if (!pagina.Itens.Any(RegistroInterno)) return pagina;
            var itens = pagina.Itens.Where(m => !RegistroInterno(m)).ToArray();
            if (itens.Length > 0 || !pagina.HaMais)
                return pagina with { Itens = itens, Total = pagina.Total - (pagina.Itens.Count - itens.Length) };
            // Uma página inteira de metadados em Todos os e-mails não encerra a busca.
            if (pagina.Itens[^1].Chave.Uid >= antesUid) throw MensagemMudou();
            antesUid = pagina.Itens[^1].Chave.Uid;
        }
    }

    async Task<PaginaRemota> BuscarPaginaAsync(ImapClient cliente, IMailFolder pasta, ConsultaRemota consulta,
        uint? antesUid, int limite, CancellationToken ct)
    {
        if (antesUid <= (consulta.UidMinimo ?? 1) || consulta.ChavesEtiquetas is { Length: 0 })
            return new PaginaRemota([], false, pasta.UidValidity, 0);
        var validade = pasta.UidValidity;
        var (uids, total) = await IdentificadoresDaBuscaAsync(cliente, pasta, consulta, validade, antesUid, limite, ct)
            .ConfigureAwait(false);
        if (pasta.UidValidity != validade) throw MensagemMudou();
        if (uids.Count == 0) return new PaginaRemota([], false, validade, 0);
        var pagina = uids.OrderByDescending(u => u.Id).Take(limite).ToArray();
        // SEARCH continua no servidor para todos os IDs e todas as pastas.
        // Um resumo repetido no mesmo histórico já seria ignorado por chave,
        // exceto a mensagem de origem, sempre reconfirmada com FETCH.
        var buscar = pagina;
        List<Resumo>? lidos = null;
        if (consulta.Historico is { } historico)
        {
            lidos = new(pagina.Length);
            var novos = new List<UniqueId>();
            foreach (var uid in pagina)
            {
                var chave = new Chave(Conta.Id, pasta.FullName, validade, uid.Id);
                if (chave != historico.Alvo && historico.Lidos.TryGetValue(chave, out var m) && m.Chave == chave)
                    lidos.Add(m);
                else novos.Add(uid);
            }
            if (novos.Count == 0)
            {
                Registrar(pasta, pagina);
                return new PaginaRemota(lidos, total > pagina.Length, validade, total);
            }
            buscar = novos.ToArray();
        }
        var lote = await pasta.FetchAsync(buscar, PedidoResumo(cliente, pasta), ct).ConfigureAwait(false);
        if (pasta.UidValidity != validade) throw MensagemMudou();
        var completos = ConferirResultado(pasta, buscar, lote);
        var etiquetas = consulta.ChavesEtiquetas?.ToHashSet(Gmail(cliente) ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        var itens = completos.Select(m => Converter(pasta, m))
            .Where(m => etiquetas == null || etiquetas.Overlaps(m.Etiquetas));
        if (lidos is { Count: > 0 }) itens = itens.Concat(lidos);
        Registrar(pasta, pagina);
        return new PaginaRemota(itens.OrderByDescending(m => m.Chave.Uid).ToArray(), total > pagina.Length, validade, total);
    }

    // SEARCH identificou estes UIDs. Uma resposta FETCH incompleta, mesmo com OK,
    // não prova ausência em Enviados nem autoriza avançar a página da busca.
    static IMessageSummary[] ConferirResultado(IMailFolder pasta, UniqueId[] pedidos, IEnumerable<IMessageSummary> lote)
    {
        var filtro = pedidos.Select(u => u.Id).ToHashSet();
        var completos = lote.Where(m => Disponivel(m, pasta) && filtro.Contains(m.UniqueId.Id))
            .DistinctBy(m => m.UniqueId.Id).ToArray();
        if (completos.Length != filtro.Count)
            throw new InvalidOperationException("O servidor não confirmou todas as mensagens encontradas. Atualize a pasta.");
        return completos;
    }

    public Task<Chave?> ProcurarMessageIdAsync(string pasta, string id, CancellationToken ct) =>
        NaFilaAsync(async (cliente, token) =>
        {
            var atual = await AbrirAsync(cliente, pasta, false, token).ConfigureAwait(false);
            return await LocalizarAsync(cliente, atual, id, null, token).ConfigureAwait(false);
        }, ct, leitura: true);

    async Task<Chave?> LocalizarAsync(ImapClient cliente, IMailFolder pasta, string id, uint? aPartirDe, CancellationToken ct)
    {
        var validade = pasta.UidValidity;
        var criterio = Consulta(new ConsultaRemota(MessageId: id), Gmail(cliente));
        var uids = await pasta.SearchAsync(criterio, ct).ConfigureAwait(false);
        if (pasta.UidValidity != validade) throw MensagemMudou();
        var anteriores = aPartirDe is null && Classificar(pasta).Funcao == FuncaoPasta.Rascunhos &&
            !cliente.Capabilities.Contains(ImapCapability.UidPlus);
        var candidatos = anteriores ? uids.OrderByDescending(u => u.Id).Take(100).ToArray() :
            uids.Where(uid => aPartirDe is null || uid.Id >= aPartirDe).Take(101).ToArray();
        if (candidatos.Length == 0) return null;
        if (candidatos.Length > 100)
            throw new InvalidOperationException("Muitas ocorrências com o mesmo identificador. Confira a pasta remota.");
        var pedido = new FetchRequest(MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.Flags);
        var lote = await pasta.FetchAsync(candidatos, pedido, ct).ConfigureAwait(false);
        if (pasta.UidValidity != validade) throw MensagemMudou();
        var completos = ConferirResultado(pasta, candidatos, lote);
        if (completos.Any(m => string.IsNullOrWhiteSpace(m.Envelope!.MessageId))) throw MensagemMudou();
        var correspondentes = completos.Where(m => Conversas.Id(m.Envelope!.MessageId) == Conversas.Id(id)).ToArray();
        // Neste caso a consulta anterior ao APPEND só estabelece o limite inferior. Não excluir
        // versões anteriores e nunca aplicar o desempate a Enviados ou à confirmação de um APPEND.
        if (anteriores && correspondentes.Length > 1 &&
            correspondentes.All(m => m.Flags?.HasFlag(MessageFlags.Draft) == true))
            return new Chave(Conta.Id, pasta.FullName, pasta.UidValidity, correspondentes.Max(m => m.UniqueId.Id));
        if (correspondentes.Length > 1)
            throw new InvalidOperationException("Há mais de uma ocorrência deste Message-ID. Confira as cópias antes de continuar.");
        return correspondentes.Length == 0 ? null :
            new Chave(Conta.Id, pasta.FullName, pasta.UidValidity, correspondentes[0].UniqueId.Id);
    }
}
