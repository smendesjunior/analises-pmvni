using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;

namespace Pmvni.Correio.Transporte;

public sealed partial class CorreioMailKit : IMigracaoDePastas
{
    // A fila IMAP é a única leitora e escritora. Uma reconexão do monitor não
    // libera a pasta após uma queda no MOVE ou um COPYUID inconclusivo.
    readonly HashSet<(string Pasta, uint Validade)> _movimentosIncertos = [];

    static InvalidOperationException OrigemInsegura() =>
        new("Selecione uma pasta pessoal de analista, inscrita e sem subpastas. Confira as pastas da conta.");

    static InvalidOperationException MovimentoIncerto() =>
        new("Não foi possível confirmar a movimentação. Confira a origem e a Entrada antes de continuar.");

    bool UsaGmail(ImapClient cliente) => Gmail(cliente) ||
        Conta.Imap.Host.TrimEnd('.').ToLowerInvariant() is "imap.gmail.com" or "imap.googlemail.com";

    internal static bool ChaveDeUsuario(string chave) => ChaveValida(chave, false) &&
        !chave.StartsWith('$') && !chave.Equals("Junk", StringComparison.OrdinalIgnoreCase) &&
        !chave.Equals("NonJunk", StringComparison.OrdinalIgnoreCase) && !chave.Equals("NotJunk", StringComparison.OrdinalIgnoreCase);

    public Task<IReadOnlyList<string>> ChavesDaEntradaAsync(CancellationToken ct) =>
        NaFilaAsync<IReadOnlyList<string>>(async (cliente, token) =>
        {
            if (UsaGmail(cliente)) return [];
            // Um EXAMINE devolve FLAGS sem SEARCH ou FETCH, mesmo em caixas grandes.
            // UNSELECT é a única forma de fechar explicitamente sem qualquer expurgo.
            var entrada = cliente.Inbox;
            if (entrada.IsOpen && cliente.Capabilities.Contains(ImapCapability.Unselect))
                await entrada.CloseAsync(false, token).ConfigureAwait(false);
            await entrada.OpenAsync(FolderAccess.ReadOnly, token).ConfigureAwait(false);
            return entrada.AcceptedKeywords.Concat(entrada.PermanentKeywords).Where(ChaveDeUsuario)
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        }, ct, leitura: true);

    internal enum SituacaoReserva { Ausente, Presente, Incerta }

    internal sealed record Reserva(string Original, string Temporaria, string? Id)
    {
        internal SituacaoReserva Conferir(IEnumerable<(bool Existe, string Nome, string? Id)> pastas)
        {
            bool presente = false;
            foreach (var pasta in pastas)
            {
                if (!pasta.Existe) continue; // Uma inscrição órfã não é uma pasta.
                if (pasta.Nome.Equals(Original, StringComparison.OrdinalIgnoreCase)) return SituacaoReserva.Incerta;
                if (pasta.Nome.Equals(Temporaria, StringComparison.OrdinalIgnoreCase))
                {
                    if (presente || pasta.Nome != Temporaria || !string.IsNullOrEmpty(Id) && pasta.Id != Id)
                        return SituacaoReserva.Incerta;
                    presente = true;
                }
                else if (!string.IsNullOrEmpty(Id) && pasta.Id == Id) return SituacaoReserva.Incerta;
            }
            return presente ? SituacaoReserva.Presente : SituacaoReserva.Ausente;
        }
    }

    async Task<IMailFolder> PastaDeAnalistaAsync(ImapClient cliente, string nome, uint validade, CancellationToken ct,
        Reserva? reserva = null, bool retirarInscricao = false)
    {
        if (!Conta.Ativa || validade == 0 || string.IsNullOrWhiteSpace(nome) || nome.Any(char.IsControl) || Entrada(nome) ||
            UsaGmail(cliente) ||
            !cliente.Capabilities.Contains(ImapCapability.Namespace) || cliente.PersonalNamespaces.Count == 0 ||
            Compartilhada(cliente, nome))
            throw OrigemInsegura();
        if (_movimentosIncertos.Contains((reserva?.Original ?? nome, validade))) throw MovimentoIncerto();

        // GetFolderAsync pode devolver a pasta em cache. Exigir LIST recente e uma
        // correspondência sem homônimos, inclusive quando o servidor ignora maiúsculas.
        var raiz = cliente.PersonalNamespaces[0];
        var status = cliente.Capabilities.Contains(ImapCapability.ObjectID) &&
            cliente.Capabilities.Contains(ImapCapability.ListStatus) ? StatusItems.MailboxId : StatusItems.None;
        var lista = await cliente.GetFoldersAsync(raiz, status, false, ct).ConfigureAwait(false);
        var candidatas = lista.Where(p => p.FullName.Equals(nome, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (candidatas is not [var pasta] || pasta.FullName != nome || !pasta.Exists || !Selecionavel(pasta) ||
            (pasta.Attributes & (FolderAttributes.Remote | FolderAttributes.HasChildren)) != 0)
            throw OrigemInsegura();
        Proteger(pasta);
        var prefixo = Prefixo(raiz);
        string? Analista(IMailFolder p) => PastasDeAnalistas.AnalistaDaPasta(
            new(p.FullName, Delimitador: p.DirectorySeparator) { PrefixoRaiz = prefixo });
        char separador = pasta.DirectorySeparator;
        if (reserva != null && (nome != reserva.Temporaria || !string.IsNullOrEmpty(reserva.Id) && pasta.Id != reserva.Id ||
            lista.Any(p => p.Exists && p.FullName.Equals(reserva.Original, StringComparison.OrdinalIgnoreCase) ||
                p.FullName.StartsWith(reserva.Original + separador, StringComparison.OrdinalIgnoreCase))))
            throw OrigemInsegura();
        var pessoa = reserva == null ? Analista(pasta) : null;
        if (reserva == null && pessoa == null ||
            Conta.Pastas.Values.Any(n => n.Equals(nome, StringComparison.OrdinalIgnoreCase) ||
                n.StartsWith(nome + separador, StringComparison.OrdinalIgnoreCase)) ||
            lista.Any(p => p.FullName.StartsWith(nome + separador, StringComparison.OrdinalIgnoreCase) ||
                p.FullName != nome && (pessoa?.Equals(Analista(p), StringComparison.OrdinalIgnoreCase) == true ||
                    !string.IsNullOrEmpty(pasta.Id) && p.Id == pasta.Id)))
            throw OrigemInsegura();

        var inscritas = await cliente.GetFoldersAsync(raiz, true, ct).ConfigureAwait(false);
        // Alguns servidores transferem a inscrição junto com o RENAME.
        if (reserva != null && retirarInscricao && inscritas.Any(p => p.FullName == nome))
        {
            await pasta.StatusAsync(StatusItems.UidValidity, ct).ConfigureAwait(false);
            if (pasta.UidValidity != validade) throw OrigemInsegura();
            await pasta.UnsubscribeAsync(ct).ConfigureAwait(false);
            inscritas = await cliente.GetFoldersAsync(raiz, true, ct).ConfigureAwait(false);
        }
        if (inscritas.Any(p => p.FullName == nome) != (reserva == null) ||
            (await pasta.GetSubfoldersAsync(false, ct).ConfigureAwait(false)).Count != 0)
            throw OrigemInsegura();
        return pasta;
    }

    static void ExigirMove(ImapClient cliente)
    {
        if (!cliente.Capabilities.Contains(ImapCapability.Move) || !cliente.Capabilities.Contains(ImapCapability.UidPlus))
            throw new InvalidOperationException("O servidor precisa oferecer MOVE e UIDPLUS para reorganizar mensagens.");
    }

    static MessageFlags Persistentes(IMessageSummary mensagem) =>
        mensagem.Flags!.Value & ~(MessageFlags.Recent | MessageFlags.UserDefined);

    // COPYUID identifica a ocorrência. Estes campos confirmam que o resumo, os
    // anexos e os marcadores foram preservados sem transferir o conteúdo da mensagem.
    static bool Preservou(Resumo antes, Resumo depois, HashSet<string> esperadas) =>
        antes.MessageId == depois.MessageId && antes.Data == depois.Data && antes.Bytes == depois.Bytes &&
        antes.Assunto == depois.Assunto && antes.De == depois.De && antes.Para == depois.Para &&
        antes.Cc == depois.Cc && antes.ResponderPara == depois.ResponderPara &&
        antes.EmRespostaA == depois.EmRespostaA && antes.Referencias.SequenceEqual(depois.Referencias) &&
        antes.Anexos.SequenceEqual(depois.Anexos) &&
        antes.ImagensIncorporadas.SequenceEqual(depois.ImagensIncorporadas) && esperadas.SetEquals(depois.Etiquetas);

    public Task<Chave> MoverParaEntradaAsync(Chave origem, string etiqueta, CancellationToken ct) =>
        MoverParaEntradaAsync(origem, etiqueta, static _ => Task.CompletedTask, ct);

    public Task<Chave> MoverParaEntradaAsync(Chave origem, string etiqueta,
        Func<CancellationToken, Task> antesDeMover, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(antesDeMover);
        ValidarChave(origem);
        if (!ChaveDeUsuario(etiqueta)) throw new ArgumentException("Escolha uma etiqueta IMAP válida.", nameof(etiqueta));
        return NaFilaAsync(async (cliente, token) =>
        {
            ExigirMove(cliente);
            var pasta = await PastaDeAnalistaAsync(cliente, origem.Pasta, origem.UidValidity, token).ConfigureAwait(false);
            var entrada = await AbrirAsync(cliente, "INBOX", true, token).ConfigureAwait(false);
            if (!Entrada(entrada.FullName) || entrada.UidNext is not { IsValid: true } proximo ||
                (!string.IsNullOrEmpty(pasta.Id) && entrada.Id == pasta.Id))
                throw MovimentoIncerto();
            await ConferirPermissoesAsync(entrada, token, AccessRight.OpenFolder, AccessRight.AppendMessages,
                AccessRight.SetMessageFlags).ConfigureAwait(false);
            uint validadeEntrada = entrada.UidValidity;
            var flagsEntrada = entrada.PermanentFlags;
            var permitidas = entrada.PermanentKeywords.ToArray();

            // Selecionar a Entrada antes da origem força um novo SELECT da pasta,
            // mesmo quando o usuário já a estava lendo em outra parte do Editor.
            pasta = await AbrirAsync(cliente, origem, true, token).ConfigureAwait(false);
            await ConferirPermissoesAsync(pasta, token, AccessRight.OpenFolder, AccessRight.SetMessageFlags,
                AccessRight.SetMessageDeleted, AccessRight.ExpungeFolder).ConfigureAwait(false);
            var mensagem = await ObterAsync(cliente, pasta, origem, token).ConfigureAwait(false);
            var antes = Converter(pasta, mensagem);
            var flags = Persistentes(mensagem);
            var esperadas = antes.Etiquetas.ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool marcar = esperadas.Add(etiqueta);
            if (antes.Rascunho || antes.Bytes <= 0 || mensagem.InternalDate == null ||
                (flags & flagsEntrada) != flags || esperadas.Any(k => !PodeGravar(k, flagsEntrada, permitidas)) ||
                (marcar && !PodeGravar(etiqueta, pasta.PermanentFlags, pasta.PermanentKeywords)))
                throw new InvalidOperationException("Não foi possível garantir a preservação da mensagem e das etiquetas na Entrada.");

            if (marcar)
            {
                var adicionar = new StoreFlagsRequest(StoreAction.Add, MessageFlags.None, [etiqueta])
                    { Silent = true, UnchangedSince = mensagem.ModSeq };
                if (!await pasta.StoreAsync(Uid(origem), adicionar, token).ConfigureAwait(false)) throw MensagemMudou();
                var marcada = await ObterAsync(cliente, pasta, origem, token).ConfigureAwait(false);
                if (Persistentes(marcada) != flags || !Preservou(antes, Converter(pasta, marcada), esperadas))
                    throw MensagemMudou();
            }

            ExigirMove(cliente);
            if (pasta.UidValidity != origem.UidValidity) throw MensagemMudou();
            token.ThrowIfCancellationRequested();
            var pendencia = (origem.Pasta, origem.UidValidity);
            await antesDeMover(token).ConfigureAwait(false);
            _movimentosIncertos.Add(pendencia);
            var uid = await pasta.MoveToAsync(Uid(origem), entrada, token).ConfigureAwait(false);
            AtualizarEntrada(entrada.FullName);
            if (uid is not { IsValid: true } novo || novo.Validity != validadeEntrada || novo.Id < proximo.Id ||
                pasta.UidValidity != origem.UidValidity)
                throw MovimentoIncerto();
            var restante = await pasta.SearchAsync(SearchQuery.Uids([Uid(origem)]), token).ConfigureAwait(false);
            if (restante.Count != 0 || pasta.UidValidity != origem.UidValidity) throw MovimentoIncerto();

            var destino = new Chave(Conta.Id, entrada.FullName, novo.Validity, novo.Id);
            entrada = await AbrirAsync(cliente, destino, false, token).ConfigureAwait(false);
            var recebida = await ObterAsync(cliente, entrada, destino, token).ConfigureAwait(false);
            if (Persistentes(recebida) != flags || recebida.InternalDate != mensagem.InternalDate ||
                !Preservou(antes, Converter(entrada, recebida), esperadas))
                throw MovimentoIncerto();
            _movimentosIncertos.Remove(pendencia);
            return destino;
        }, ct);
    }

    async Task<IMailFolder> ConfirmarVaziaAsync(ImapClient cliente, string nome, uint validade, CancellationToken ct,
        Reserva? reserva = null)
    {
        var atual = await PastaDeAnalistaAsync(cliente, nome, validade, ct, reserva, retirarInscricao: true)
            .ConfigureAwait(false);
        await ConferirPermissoesAsync(atual, ct, AccessRight.OpenFolder, AccessRight.DeleteFolder).ConfigureAwait(false);
        // Selecionar outra pasta dispensa CLOSE e o possível expurgo de \Deleted.
        if (atual.IsOpen) await AbrirAsync(cliente, "INBOX", false, ct).ConfigureAwait(false);
        atual = await AbrirAsync(cliente, nome, false, ct).ConfigureAwait(false);
        if (atual.UidValidity != validade) throw OrigemInsegura();
        if (atual.Count != 0)
            throw new InvalidOperationException("A pasta ainda contém mensagens. Atualize a lista.");
        var mensagens = await atual.SearchAsync(SearchQuery.All, ct).ConfigureAwait(false);
        if (mensagens.Count != 0 || atual.Count != 0 || atual.UidValidity != validade)
            throw new InvalidOperationException("A pasta não está vazia ou mudou no servidor. Atualize a lista.");

        await AbrirAsync(cliente, "INBOX", false, ct).ConfigureAwait(false);
        atual = await PastaDeAnalistaAsync(cliente, nome, validade, ct, reserva).ConfigureAwait(false);
        await atual.StatusAsync(StatusItems.Count | StatusItems.UidValidity, ct).ConfigureAwait(false);
        if (atual.Count != 0 || atual.UidValidity != validade)
            throw new InvalidOperationException("A pasta recebeu mensagens ou foi substituída. Atualize a lista.");
        return atual;
    }

    async Task<bool> RestaurarAsync(ImapClient cliente, IMailFolder pai, Reserva reserva, uint validade)
    {
        // Só restaurar a mesma geração e com o nome livre. O próprio RENAME
        // também recusa um destino que tenha sido recriado após o LIST.
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = prazo.Token;
        try
        {
            await AbrirAsync(cliente, "INBOX", false, ct).ConfigureAwait(false);
            var pasta = await PastaDeAnalistaAsync(cliente, reserva.Temporaria, validade, ct, reserva)
                .ConfigureAwait(false);
            await pasta.StatusAsync(StatusItems.UidValidity, ct).ConfigureAwait(false);
            if (pasta.UidValidity != validade) return false;
            var nome = reserva.Original[(reserva.Original.LastIndexOf(pai.DirectorySeparator) + 1)..];
            await pasta.RenameAsync(pai, nome, ct).ConfigureAwait(false);
            if (pasta.FullName != reserva.Original) return false;
            await pasta.SubscribeAsync(ct).ConfigureAwait(false);
            pasta = await PastaDeAnalistaAsync(cliente, reserva.Original, validade, ct).ConfigureAwait(false);
            await pasta.StatusAsync(StatusItems.UidValidity, ct).ConfigureAwait(false);
            return pasta.UidValidity == validade;
        }
        catch (Exception erro)
        {
            if (PerdaDeConexao(erro) || erro is OperationCanceledException) Invalidar();
            return false;
        }
    }

    async Task ConfirmarExclusaoAsync(FolderNamespace raiz, IMailFolder pai, Reserva reserva, uint validade, CancellationToken ct)
    {
        // DELETE recebeu OK. Repetir somente a leitura, inclusive após reconexão.
        // Só dois LIST concordantes sobre a mesma reserva permitem conferir sua
        // geração e restaurá-la quando o servidor ignorou a exclusão.
        bool presente = true;
        for (int tentativa = 0; tentativa < 2; tentativa++)
        {
            try
            {
                var cliente = await ConexaoAsync(ct).ConfigureAwait(false);
                var espaco = cliente.PersonalNamespaces.FirstOrDefault(e =>
                    e.Path == raiz.Path && e.DirectorySeparator == raiz.DirectorySeparator);
                if (espaco == null || !string.IsNullOrEmpty(reserva.Id) && !cliente.Capabilities.Contains(ImapCapability.ObjectID))
                    throw OrigemInsegura();
                var status = string.IsNullOrEmpty(reserva.Id) ? StatusItems.None : StatusItems.MailboxId;
                var lista = await cliente.GetFoldersAsync(espaco, status, false, ct).ConfigureAwait(false);
                var situacao = reserva.Conferir(lista.Select(p => (p.Exists, p.FullName, p.Id)));
                if (situacao == SituacaoReserva.Ausente) return;
                presente &= situacao == SituacaoReserva.Presente;
            }
            catch (Exception erro)
            {
                presente = false;
                if (PerdaDeConexao(erro) || erro is OperationCanceledException) Invalidar();
                ct.ThrowIfCancellationRequested();
            }
        }
        ct.ThrowIfCancellationRequested();
        if (presente && _cliente is { IsConnected: true } conectado &&
            await RestaurarAsync(conectado, pai, reserva, validade).ConfigureAwait(false))
            throw new InvalidOperationException("O servidor manteve a pasta. O nome e a inscrição originais foram restaurados.");
        throw new InvalidOperationException($"O servidor aceitou a exclusão, mas a verificação não foi conclusiva. Confira " +
            $"{reserva.Original} e {reserva.Temporaria} em todas as pastas, inclusive as não inscritas.");
    }

    public Task RemoverSeVaziaAsync(string pasta, uint uidValidity, CancellationToken ct) =>
        NaFilaAsync(async (cliente, token) =>
        {
            // IMAP não oferece DELETE condicional. Nunca usar DELETE com o nome
            // público, que pode ser destino de uma regra ou receber novas entregas.
            var atual = await ConfirmarVaziaAsync(cliente, pasta, uidValidity, token).ConfigureAwait(false);
            var pai = atual.ParentFolder ?? throw OrigemInsegura();
            var prefixo = pasta[..(pasta.LastIndexOf(atual.DirectorySeparator) + 1)];
            string nome = $"PMVNI-recuperar-{atual.Name}-{Guid.NewGuid():N}";
            ValidarNome(nome, pai.DirectorySeparator);
            if (pai.DirectorySeparator != atual.DirectorySeparator ||
                prefixo != (pai.FullName.Length == 0 ? "" : pai.FullName.TrimEnd(pai.DirectorySeparator) + pai.DirectorySeparator))
                throw OrigemInsegura();
            await ConferirPermissoesAsync(pai, token, AccessRight.CreateFolder).ConfigureAwait(false);
            var reserva = new Reserva(pasta, prefixo + nome, atual.Id);
            var raiz = cliente.PersonalNamespaces[0];
            token.ThrowIfCancellationRequested();
            bool renomeada = false;
            try
            {
                await atual.RenameAsync(pai, nome, token).ConfigureAwait(false);
                renomeada = true;
                _marcos.Remove(pasta);
                atual = await ConfirmarVaziaAsync(cliente, reserva.Temporaria, uidValidity, token, reserva)
                    .ConfigureAwait(false);
                if (atual.FullName != reserva.Temporaria || atual.FullName == pasta) throw OrigemInsegura();
                await atual.DeleteAsync(token).ConfigureAwait(false);
            }
            catch (Exception erro)
            {
                if (PerdaDeConexao(erro) || erro is OperationCanceledException) Invalidar();
                else if (renomeada && await RestaurarAsync(cliente, pai, reserva, uidValidity).ConfigureAwait(false))
                    throw new InvalidOperationException("A remoção foi interrompida. A pasta foi restaurada com o nome original e inscrita novamente.");
                else if (!renomeada && erro is ImapCommandException) throw;
                throw new InvalidOperationException($"Remoção não confirmada. Confira {pasta} e {reserva.Temporaria} em todas as pastas, " +
                    "inclusive as não inscritas. Se a temporária existir, inscreva-a e recupere as mensagens antes de continuar.");
            }
            await ConfirmarExclusaoAsync(raiz, pai, reserva, uidValidity, token).ConfigureAwait(false);
            return true;
        }, ct);
}
