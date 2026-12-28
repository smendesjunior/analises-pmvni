using MailKit;
using MailKit.Net.Imap;
using MimeKit;

namespace Pmvni.Correio.Transporte;

// Somente uma resposta negativa do próprio APPEND garante que é seguro liberar nova tentativa.
internal sealed class CopiaRecusadaException() : InvalidOperationException(
    "O servidor recusou a cópia. Confira a pasta, as permissões e o espaço disponível.");

public sealed partial class CorreioMailKit
{
    internal static bool ChaveValida(string? chave, bool gmail)
    {
        if (string.IsNullOrWhiteSpace(chave) || chave.Length > 1024 || chave.Any(char.IsControl)) return false;
        if (gmail)
        {
            // Não converter uma unidade incompleta em U+FFFD e consultar ou gravar outra marca.
            for (int i = 0; i < chave.Length; i++)
            {
                if (!char.IsSurrogate(chave[i])) continue;
                if (!char.IsSurrogatePair(chave, i)) return false;
                i++;
            }
            return !chave.StartsWith('\\') && !Entrada(chave) &&
                !chave.StartsWith("[Gmail]", StringComparison.OrdinalIgnoreCase) &&
                !chave.StartsWith("[GoogleMail]", StringComparison.OrdinalIgnoreCase) &&
                !chave.StartsWith("[Google Mail]", StringComparison.OrdinalIgnoreCase);
        }
        return chave.All(c => c is > ' ' and < '\u007f' && !"(){%*\"\\]".Contains(c));
    }

    internal static bool PodeGravar(string chave, MessageFlags permanentes, IEnumerable<string> permitidas) =>
        ChaveValida(chave, false) && (permanentes.HasFlag(MessageFlags.UserDefined) ||
            permitidas.Contains(chave, StringComparer.OrdinalIgnoreCase));

    static void ExigirFlags(IMailFolder pasta, MessageFlags flags)
    {
        if ((pasta.PermanentFlags & flags) != flags)
            throw new InvalidOperationException("O servidor não permite salvar este estado de forma permanente na pasta.");
    }

    public Task<Resumo> AlterarAsync(Chave chave, Alteracao alteracao, CancellationToken ct)
    {
        ValidarChave(chave);
        return NaFilaAsync(async (cliente, token) =>
        {
            var pasta = await AbrirAsync(cliente, chave, true, token).ConfigureAwait(false);
            var atual = await ObterAsync(cliente, pasta, chave, token).ConfigureAwait(false);
            if (alteracao.SeModSeq is not null && alteracao.SeModSeq != atual.ModSeq)
                throw MensagemMudou();
            bool gmail = Gmail(cliente);
            var comparador = gmail ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
            var presentes = gmail ? new HashSet<string>(atual.GMailLabels ?? [], comparador)
                : new HashSet<string>(atual.Keywords ?? Enumerable.Empty<string>(), comparador);
            var incluir = (alteracao.Adicionar ?? []).Distinct(comparador).ToArray();
            var retirar = (alteracao.Remover ?? []).Distinct(comparador).ToArray();
            if (incluir.Intersect(retirar, comparador).Any())
                throw new ArgumentException("Uma mesma etiqueta não pode ser incluída e removida ao mesmo tempo.");
            if (incluir.Concat(retirar).Any(k => !ChaveValida(k, gmail)))
                throw new ArgumentException("A chave é inválida ou corresponde a um marcador de sistema.");
            if (MarcadorDaPasta(pasta) is { } propria)
            {
                // Remover a etiqueta da pasta selecionada invalida o UID usado para confirmar o STORE.
                if (retirar.Contains(propria, comparador))
                    throw new InvalidOperationException("Para remover a etiqueta desta pasta, abra a mensagem em outra pasta, como Todos os e-mails.");
                presentes.Add(propria);
            }
            incluir = incluir.Where(k => !presentes.Contains(k)).ToArray();
            retirar = retirar.Where(presentes.Contains).ToArray();
            if (!gmail && incluir.Concat(retirar).Any(k => !PodeGravar(k, pasta.PermanentFlags, pasta.PermanentKeywords)))
                throw new InvalidOperationException("O servidor restringe etiquetas nesta pasta. A alteração não foi sincronizada.");

            var ligar = MessageFlags.None;
            var desligar = MessageFlags.None;
            void Preparar(bool? valor, MessageFlags flag)
            {
                if (valor is null || atual.Flags!.Value.HasFlag(flag) == valor) return;
                if (valor.Value) ligar |= flag;
                else desligar |= flag;
            }
            Preparar(alteracao.Lida, MessageFlags.Seen);
            Preparar(alteracao.Estrela, MessageFlags.Flagged);
            Preparar(alteracao.Respondida, MessageFlags.Answered);
            var mudancas = ligar | desligar;
            ExigirFlags(pasta, mudancas);
            var direitos = new List<AccessRight>();
            if (mudancas.HasFlag(MessageFlags.Seen)) direitos.Add(AccessRight.SetMessageSeen);
            if ((mudancas & ~MessageFlags.Seen) != 0 || incluir.Length + retirar.Length > 0)
                direitos.Add(AccessRight.SetMessageFlags);
            if (direitos.Count == 0) return Converter(pasta, atual);
            await ConferirPermissoesAsync(pasta, token, direitos.ToArray()).ConfigureAwait(false);

            // Não usar FLAGS (=). Gravar cada diferença por UID preserva palavras-chave desconhecidas.
            // Confirmar o acréscimo antes de remover um responsável evita perdê-lo se o primeiro STORE falhar.
            var gravou = false;
            async Task Aplicar(StoreAction acao, MessageFlags flags, string[] etiquetas)
            {
                if (flags == MessageFlags.None && etiquetas.Length == 0) return;
                if (pasta.UidValidity != chave.UidValidity) throw MensagemMudou();
                bool ok;
                if (gmail && etiquetas.Length > 0)
                    ok = await pasta.StoreAsync(Uid(chave), new StoreLabelsRequest(acao, etiquetas)
                        { Silent = true, UnchangedSince = atual.ModSeq }, token).ConfigureAwait(false);
                else
                    ok = await pasta.StoreAsync(Uid(chave), new StoreFlagsRequest(acao, flags, etiquetas)
                        { Silent = true, UnchangedSince = atual.ModSeq }, token).ConfigureAwait(false);
                if (!ok) throw MensagemMudou();
                gravou = true;
                AtualizarEntrada(chave.Pasta);
                atual = await ObterAsync(cliente, pasta, chave, token).ConfigureAwait(false);
                bool adicionar = acao == StoreAction.Add;
                var confirmadas = gmail ? atual.GMailLabels?.AsEnumerable() : atual.Keywords;
                if ((atual.Flags & flags) != (adicionar ? flags : MessageFlags.None) ||
                    etiquetas.Any(k => (confirmadas?.Contains(k, comparador) == true) != adicionar))
                    throw new InvalidOperationException("O servidor não confirmou todas as alterações. Atualize a pasta.");
            }

            try
            {
                if (gmail)
                {
                    await Aplicar(StoreAction.Add, MessageFlags.None, incluir).ConfigureAwait(false);
                    await Aplicar(StoreAction.Remove, MessageFlags.None, retirar).ConfigureAwait(false);
                    incluir = retirar = [];
                }
                await Aplicar(StoreAction.Add, ligar, incluir).ConfigureAwait(false);
                await Aplicar(StoreAction.Remove, desligar, retirar).ConfigureAwait(false);
                // Um STORE posterior pode coincidir com outra sessão. O último FETCH
                // precisa confirmar a intenção inteira antes de habilitar Desfazer.
                var confirmado = Converter(pasta, atual);
                if (alteracao.Lida is { } lida && confirmado.Lida != lida ||
                    alteracao.Estrela is { } estrela && confirmado.Estrela != estrela ||
                    alteracao.Respondida is { } respondida && confirmado.Respondida != respondida ||
                    (alteracao.Adicionar ?? []).Any(k => !confirmado.Etiquetas.Contains(k, comparador)) ||
                    (alteracao.Remover ?? []).Any(k => confirmado.Etiquetas.Contains(k, comparador)))
                    throw MensagemMudou();
                return confirmado;
            }
            catch (Exception ex) when (gravou && ex is InvalidOperationException or CommandException)
            {
                throw new InvalidOperationException("A alteração pode estar parcial. Atualize a pasta e confira os marcadores.");
            }
        }, ct);
    }

    public Task<Chave?> MoverAsync(Chave chave, string destino, bool copiar, CancellationToken ct)
    {
        ValidarChave(chave);
        return NaFilaAsync<Chave?>(async (cliente, token) =>
        {
            var origem = await AbrirAsync(cliente, chave, !copiar, token).ConfigureAwait(false);
            var alvo = await PastaAsync(cliente, destino, token).ConfigureAwait(false);
            if (!Selecionavel(alvo) || origem.FullName == alvo.FullName)
                throw new ArgumentException("Escolha outra pasta da conta para o destino.");
            await ConferirPermissoesAsync(alvo, token, AccessRight.AppendMessages).ConfigureAwait(false);
            var uidPlus = cliente.Capabilities.Contains(ImapCapability.UidPlus);
            if (!copiar)
            {
                if (!cliente.Capabilities.Contains(ImapCapability.Move) && !uidPlus)
                    throw new InvalidOperationException("Este servidor não oferece movimentação segura por UID. Use Copiar.");
                await ConferirPermissoesAsync(origem, token, AccessRight.SetMessageDeleted, AccessRight.ExpungeFolder)
                    .ConfigureAwait(false);
                if (!cliente.Capabilities.Contains(ImapCapability.Move)) ExigirFlags(origem, MessageFlags.Deleted);
            }
            await ObterAsync(cliente, origem, chave, token).ConfigureAwait(false);
            var uid = copiar ? await origem.CopyToAsync(Uid(chave), alvo, token).ConfigureAwait(false) :
                await origem.MoveToAsync(Uid(chave), alvo, token).ConfigureAwait(false);
            if (!copiar) AtualizarEntrada(origem.FullName);
            AtualizarEntrada(alvo.FullName);
            if (uid is { IsValid: true, Validity: > 0 } novo)
                return new Chave(Conta.Id, alvo.FullName, novo.Validity, novo.Id);
            // Sem COPYUID não é seguro oferecer Desfazer por semelhança de assunto ou de remetente.
            return null;
        }, ct);
    }

    public Task ExcluirAsync(Chave chave, CancellationToken ct)
    {
        ValidarChave(chave);
        return NaFilaAsync(async (cliente, token) =>
        {
            // Em servidores sem UIDPLUS o fallback do MailKit retira e repõe \Deleted
            // de outras mensagens ao redor de um EXPUNGE geral. Não permitir esse caminho.
            if (!cliente.Capabilities.Contains(ImapCapability.UidPlus))
                throw new InvalidOperationException("O servidor não permite expurgar somente a mensagem escolhida.");
            var pasta = await AbrirAsync(cliente, chave, true, token).ConfigureAwait(false);
            await ConferirPermissoesAsync(pasta, token, AccessRight.SetMessageDeleted, AccessRight.ExpungeFolder)
                .ConfigureAwait(false);
            ExigirFlags(pasta, MessageFlags.Deleted);
            var mensagem = await ObterAsync(cliente, pasta, chave, token).ConfigureAwait(false);
            var pedido = new StoreFlagsRequest(StoreAction.Add, MessageFlags.Deleted)
                { Silent = true, UnchangedSince = mensagem.ModSeq };
            if (!await pasta.StoreAsync(Uid(chave), pedido, token).ConfigureAwait(false) ||
                pasta.UidValidity != chave.UidValidity)
                throw MensagemMudou();
            await pasta.ExpungeAsync([Uid(chave)], token).ConfigureAwait(false);
            AtualizarEntrada(chave.Pasta);
            var restante = await pasta.FetchAsync([Uid(chave)], new FetchRequest(MessageSummaryItems.UniqueId), token)
                .ConfigureAwait(false);
            if (restante.Any(m => m.UniqueId.Id == chave.Uid))
                throw new InvalidOperationException("A exclusão não foi confirmada pelo servidor. Atualize a pasta.");
            return true;
        }, ct);
    }

    public async Task<Chave?> AnexarAsync(string pasta, MimeMessage mensagem, bool rascunho, CancellationToken ct) =>
        (await AnexarComOrigemAsync(pasta, mensagem, rascunho, ct).ConfigureAwait(false)).Chave;

    // APPENDUID vincula a ocorrência ao comando atual. Uma ocorrência preexistente
    // ou localizada por pesquisa depois do APPEND precisa de conferência do conteúdo.
    internal Task<(Chave? Chave, bool UidIncluido)> AnexarComOrigemAsync(string pasta, MimeMessage mensagem,
        bool rascunho, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(mensagem);
        return NaFilaAsync<(Chave?, bool)>(async (cliente, token) =>
        {
            var destino = await PastaAsync(cliente, pasta, token).ConfigureAwait(false);
            if (!Selecionavel(destino)) throw new InvalidOperationException("Selecione uma pasta remota válida.");
            await ConferirPermissoesAsync(destino, token, AccessRight.AppendMessages).ConfigureAwait(false);
            if (!rascunho && Classificar(destino).Funcao == FuncaoPasta.Enviados &&
                !string.IsNullOrWhiteSpace(mensagem.MessageId))
            {
                await AbrirAsync(cliente, pasta, false, token).ConfigureAwait(false);
                var anterior = await LocalizarAsync(cliente, destino, mensagem.MessageId, null, token).ConfigureAwait(false);
                if (anterior is not null) return (anterior, false);
            }
            bool uidPlus = cliente.Capabilities.Contains(ImapCapability.UidPlus);
            if (!destino.IsOpen && !uidPlus)
                await destino.StatusAsync(StatusItems.UidNext | StatusItems.UidValidity, token).ConfigureAwait(false);
            var minimo = destino.UidNext?.Id;
            var validade = destino.UidValidity;
            if (!uidPlus && destino.IsOpen && !string.IsNullOrWhiteSpace(mensagem.MessageId))
            {
                // UIDNEXT não acompanha necessariamente um EXISTS em pasta já selecionada.
                // A revisão anterior pode permanecer quando o servidor só oferece EXPUNGE global.
                var consulta = Consulta(new ConsultaRemota(MessageId: mensagem.MessageId), Gmail(cliente));
                var existentes = await destino.SearchAsync(consulta, token).ConfigureAwait(false);
                var ultimo = existentes.Count == 0 ? 0u : existentes.Max(u => u.Id);
                if (ultimo == uint.MaxValue || validade != destino.UidValidity) throw MensagemMudou();
                minimo = Math.Max(minimo ?? 1u, ultimo + 1);
            }
            var opcoes = FormatOptions.Default.Clone();
            opcoes.HiddenHeaders.Clear(); // Cco pertence ao rascunho e à cópia privada da conta, nunca ao fio SMTP.
            var flags = MessageFlags.Seen | (rascunho ? MessageFlags.Draft : MessageFlags.None);
            UniqueId? uid;
            try { uid = await destino.AppendAsync(opcoes, mensagem, flags, token).ConfigureAwait(false); }
            catch (ImapCommandException) { throw new CopiaRecusadaException(); }
            AtualizarEntrada(destino.FullName);
            if (uid is { IsValid: true, Validity: > 0 } novo)
                return (new Chave(Conta.Id, destino.FullName, novo.Validity, novo.Id), true);
            // APPEND confirmado sem APPENDUID. Nunca associar por inferência a uma revisão anterior.
            if (minimo is null || validade == 0 || string.IsNullOrWhiteSpace(mensagem.MessageId)) return (null, false);
            var atual = await AbrirAsync(cliente, pasta, false, token).ConfigureAwait(false);
            if (atual.UidValidity != validade) return (null, false);
            return (await LocalizarAsync(cliente, atual, mensagem.MessageId, minimo, token).ConfigureAwait(false), false);
        }, ct, transferencia: true);
    }
}
