using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using MimeKit;
using MimeKit.Utils;

namespace Pmvni.Correio;

public sealed record Pendencia(string ContaId, string Id, DateTimeOffset Data, Chave? Rascunho,
    AceiteSmtp Aceite, string[] Recusados, bool TentouAnexar = false, bool CopiaConfirmada = false,
    string? Pasta = null, string[]? Aceitos = null, bool ConfirmadoManualmente = false)
{
    // Não é necessário abrir o MIME protegido com anexos a cada conferência do servidor.
    public string? ResumoEnvelope { get; init; }
    public bool CopiaSolicitada { get; init; }
}

/// <summary>Diário por conta. O único caminho que chama SMTP é EnviarAsync, depois de gravar o
/// estado conservador Incerto. A retomada só lê Enviados ou completa uma cópia IMAP.</summary>
public sealed class Entrega(CofreCorreio cofre, Func<string, ICorreioRemoto> sessao,
    Action<Conta, string, FuncaoPasta>? conferirIdentidade = null)
{
    readonly ConcurrentDictionary<string, SemaphoreSlim> filas = new();
    readonly ConcurrentDictionary<string, (long Revisao, Chave Chave)> revisoes = new();
    SemaphoreSlim Fila(string contaId) => filas.GetOrAdd(contaId, _ => new(1, 1));
    static string Jornal(string contaId) => "envios/1/" + contaId;
    static string Copia(string contaId, string id) => "pendente/" + Conversas.ChaveLocal(contaId, id);
    static string Recuperacao(string contaId, string id) => "recuperar/" + Conversas.ChaveLocal(contaId, id);
    static string Concluido(string contaId, string id) => "aceito/" + Conversas.ChaveLocal(contaId, id);
    public event Action<string>? Aviso;
    public event Action<Resumo>? Arquivada;

    public Task ProtegerAsync(string contaId, string id, MimeMessage mensagem, CancellationToken ct) =>
        cofre.GravarMimeAsync(Recuperacao(contaId, id), mensagem, ct);
    public Task<MimeMessage?> RecuperarAsync(string contaId, string id, CancellationToken ct) =>
        cofre.LerMimeAsync(Recuperacao(contaId, id), ct);
    public Task ApagarAsync(string contaId, string id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        cofre.Apagar(Recuperacao(contaId, id));
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<Pendencia>> PendentesAsync(string contaId, CancellationToken ct) =>
        await cofre.LerAsync<Pendencia[]>(Jornal(contaId), ct).ConfigureAwait(false) ?? [];

    public async Task<bool> BloquearReenvioAsync(string contaId, string id, CancellationToken ct) =>
        cofre.Existe(Concluido(contaId, id)) || (await PendentesAsync(contaId, ct).ConfigureAwait(false)).Any(p => p.Id == id);

    public static async Task<string> PastaAsync(ICorreioRemoto remoto, FuncaoPasta funcao, CancellationToken ct)
    {
        var pastas = await remoto.PastasAsync(ct).ConfigureAwait(false);
        var alvos = pastas.Where(p => p.Selecionavel && (remoto.Conta.Pastas.TryGetValue(funcao, out var configurada)
            ? p.Nome == configurada : p.Funcao == funcao)).ToList();
        if (alvos.Count != 1) throw new InvalidOperationException($"Escolha a pasta IMAP de {funcao} nos ajustes da conta.");
        return alvos[0].Nome;
    }

    async Task RegistrarAsync(Pendencia estado, bool remover = false)
    {
        var lista = (await PendentesAsync(estado.ContaId, CancellationToken.None).ConfigureAwait(false))
            .Where(p => p.Id != estado.Id).ToList();
        if (!remover) lista.Add(estado);
        await cofre.GravarAsync(Jornal(estado.ContaId), lista).ConfigureAwait(false);
    }

    public Task<ResultadoEnvio> EnviarAsync(string contaId, MimeMessage mensagem, Chave? rascunho,
        IProgress<double>? progresso, CancellationToken ct) =>
        SubmeterAsync(contaId, mensagem, rascunho, progresso, false, ct);

    public Task<ResultadoEnvio> EnviarComCopiaAsync(string contaId, MimeMessage mensagem, Chave? rascunho,
        IProgress<double>? progresso, CancellationToken ct) =>
        SubmeterAsync(contaId, mensagem, rascunho, progresso, true, ct);

    async Task<ResultadoEnvio> SubmeterAsync(string contaId, MimeMessage mensagem, Chave? rascunho,
        IProgress<double>? progresso, bool solicitarCopia, CancellationToken ct)
    {
        var fila = Fila(contaId);
        await fila.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var remoto = sessao(contaId);
            if (remoto.Conta.Id != contaId || rascunho != null && rascunho.Value.ContaId != contaId ||
                mensagem.From.Mailboxes.Count() != 1 || !remoto.Conta.Minha(mensagem.From.Mailboxes.Single().Address))
                throw new InvalidOperationException("A identidade ou o rascunho não pertence à conta selecionada.");
            mensagem.MessageId ??= MimeUtils.GenerateMessageId();
            var id = mensagem.MessageId;
            conferirIdentidade?.Invoke(remoto.Conta, mensagem.From.Mailboxes.Single().Address, FuncaoPasta.Enviados);
            if (await BloquearReenvioAsync(contaId, id, ct).ConfigureAwait(false))
                return new(EstadoEnvio.AConfirmar, "Este envio já foi submetido. Confira Enviados e as pendências.", []);
            var pasta = await PastaAsync(remoto, FuncaoPasta.Enviados, ct).ConfigureAwait(false);
            if (await remoto.ProcurarMessageIdAsync(pasta, id, ct).ConfigureAwait(false) is not null)
                return new(EstadoEnvio.AConfirmar, "Já existe uma mensagem com o mesmo identificador em Enviados.", []);
            var estado = new Pendencia(contaId, id, mensagem.Date, rascunho, AceiteSmtp.Incerto, [], Pasta: pasta)
                {
                    ResumoEnvelope = Envelope(mensagem),
                    CopiaSolicitada = solicitarCopia && remoto.Conta.Copia == CopiaEnviados.Confirmar
                };
            await cofre.GravarMimeAsync(Copia(contaId, id), mensagem, ct).ConfigureAwait(false);
            try { await RegistrarAsync(estado).ConfigureAwait(false); }
            catch { cofre.Apagar(Copia(contaId, id)); throw; }
            ReciboSmtp recibo;
            try { recibo = await remoto.EnviarAsync(mensagem, progresso, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // O transporte só propaga cancelamento antes de iniciar DATA.
                await RemoverAsync(estado).ConfigureAwait(false);
                throw;
            }
            catch (Exception) { return Resultado(estado); }
            if (recibo.Estado == AceiteSmtp.Recusado)
            {
                await RemoverAsync(estado).ConfigureAwait(false);
                return new(EstadoEnvio.Recusado, recibo.Detalhe ?? "O servidor recusou o envio.", recibo.Recusados);
            }
            estado = estado with { Aceite = recibo.Estado, Recusados = recibo.Recusados, Aceitos = recibo.Aceitos };
            try
            {
                await RegistrarAsync(estado).ConfigureAwait(false);
                if (estado.Aceite != AceiteSmtp.Incerto)
                    return await ArquivarAsync(remoto, estado, mensagem, false, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception) { /* O recibo, ou pelo menos Incerto, já está no diário. */ }
            return Resultado(estado);
        }
        finally { fila.Release(); }
    }

    async Task RemoverAsync(Pendencia estado)
    {
        await RegistrarAsync(estado, remover: true).ConfigureAwait(false);
        cofre.Apagar(Copia(estado.ContaId, estado.Id));
    }

    /// <summary>A permissão explícita permite repetir somente o APPEND, nunca a submissão.</summary>
    public async Task<ResultadoEnvio> ReconciliarAsync(string contaId, string id, bool autorizarCopia, CancellationToken ct)
    {
        var fila = Fila(contaId);
        await fila.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var estado = (await PendentesAsync(contaId, ct).ConfigureAwait(false)).SingleOrDefault(p => p.Id == id);
            if (estado == null) throw new InvalidOperationException("A pendência já foi resolvida.");
            return await ArquivarAsync(sessao(contaId), estado, null, autorizarCopia, ct).ConfigureAwait(false);
        }
        finally { fila.Release(); }
    }

    // Um Message-ID repetido não comprova uma cópia. Compare os campos de autoria
    // e destino do envio lógico. O provedor pode omitir Cco, reordenar endereços,
    // trocar nomes de exibição, dobrar o assunto ou acrescentar cabeçalhos de trânsito.
    static string Envelope(string de, string? assunto, InternetAddressList para, InternetAddressList cc)
    {
        static string Endereco(string valor) => valor.Trim().Normalize().ToUpperInvariant();
        static string[] Destinos(InternetAddressList lista) => lista.Mailboxes.Select(m => Endereco(m.Address))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var dados = JsonSerializer.SerializeToUtf8Bytes(new
        {
            De = Endereco(de),
            Assunto = string.Join(' ', (assunto ?? "").Normalize().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)),
            Para = Destinos(para),
            Cc = Destinos(cc)
        });
        return Convert.ToHexString(SHA256.HashData(dados));
    }

    static string Envelope(MimeMessage mensagem) =>
        Envelope(mensagem.From.Mailboxes.Single().Address, mensagem.Subject, mensagem.To, mensagem.Cc);

    // A mesma revisão antiga pode compartilhar Message-ID, data e envelope. Só
    // comparar o conteúdo quando a ocorrência não veio do APPENDUID deste envio.
    // Partes binárias são lidas em fluxo. A troca de Base64 por quoted-printable,
    // os cabeçalhos de transporte e os limites do multipart não mudam o resultado.
    static async Task<bool> MesmasPartesAsync(MimeEntity? origem, MimeEntity? destino, CancellationToken ct, int nivel = 0)
    {
        ct.ThrowIfCancellationRequested();
        if (origem == null || destino == null || nivel > 32 ||
            !origem.ContentType.MimeType.Equals(destino.ContentType.MimeType, StringComparison.OrdinalIgnoreCase) ||
            origem.IsAttachment != destino.IsAttachment || origem.ContentId != destino.ContentId) return false;
        if (origem is Multipart grupo && destino is Multipart outro)
        {
            if (grupo.Count != outro.Count) return false;
            for (var i = 0; i < grupo.Count; i++)
                if (!await MesmasPartesAsync(grupo[i], outro[i], ct, nivel + 1).ConfigureAwait(false)) return false;
            return true;
        }
        if (origem is MessagePart { Message: { } a } && destino is MessagePart { Message: { } b })
            return a.MessageId == b.MessageId && a.Subject == b.Subject && a.From.ToString() == b.From.ToString() &&
                a.To.ToString() == b.To.ToString() && a.Cc.ToString() == b.Cc.ToString() &&
                await MesmasPartesAsync(a.Body, b.Body, ct, nivel + 1).ConfigureAwait(false);
        if (origem is not MimePart x || destino is not MimePart y || x.Content == null || y.Content == null ||
            x.FileName != y.FileName) return false;
        if (x is TextPart p && y is TextPart q && !x.IsAttachment && x.FileName == null)
        {
            // O terminador da última linha pode ser acrescentado pelo transporte.
            static string Texto(string valor) => valor.ReplaceLineEndings("\n");
            var primeiro = Texto(p.Text);
            var segundo = Texto(q.Text);
            return primeiro == segundo || primeiro.Length + 1 == segundo.Length && segundo.EndsWith('\n') &&
                segundo.AsSpan(0, primeiro.Length).SequenceEqual(primeiro) ||
                segundo.Length + 1 == primeiro.Length && primeiro.EndsWith('\n') &&
                primeiro.AsSpan(0, segundo.Length).SequenceEqual(segundo);
        }
        using var entrada = x.Content.Open();
        var local = await SHA256.HashDataAsync(entrada, ct).ConfigureAwait(false);
        using var saida = y.Content.Open();
        var remoto = await SHA256.HashDataAsync(saida, ct).ConfigureAwait(false);
        return local.AsSpan().SequenceEqual(remoto);
    }

    internal async Task<bool> ConferirConteudoAsync(ICorreioRemoto remoto, Chave chave, MimeMessage referencia,
        CancellationToken ct, bool conferirDestinatarios = false)
    {
        await using var original = cofre.Temporario();
        await remoto.OriginalAsync(chave, original, ct).ConfigureAwait(false);
        original.Position = 0;
        using var mensagem = await MimeMessage.LoadAsync(original, MimeContentStorage.Source, ct).ConfigureAwait(false);
        if (conferirDestinatarios && (mensagem.To.ToString() != referencia.To.ToString() ||
            mensagem.Cc.ToString() != referencia.Cc.ToString() || mensagem.Bcc.ToString() != referencia.Bcc.ToString())) return false;
        return Conversas.Id(mensagem.MessageId) == Conversas.Id(referencia.MessageId) &&
            await MesmasPartesAsync(referencia.Body, mensagem.Body, ct).ConfigureAwait(false);
    }

    async Task<Resumo?> ConferirCopiaAsync(ICorreioRemoto remoto, Pendencia estado, string pasta,
        Chave? chave, CancellationToken ct, MimeMessage? origem = null, bool uidIncluido = false)
    {
        static InvalidOperationException Ambigua() =>
            new("Há uma cópia ambígua com este identificador. Confira Enviados antes de continuar.");
        static InternetAddressList Ler(string texto) => string.IsNullOrWhiteSpace(texto) ? new() :
            InternetAddressList.TryParse(texto, out var lista) ? lista : throw Ambigua();

        if (pasta != estado.Pasta || remoto.Conta.Id != estado.ContaId) throw Ambigua();
        chave ??= await remoto.ProcurarMessageIdAsync(pasta, estado.Id, ct).ConfigureAwait(false);
        if (chave is not { } c) return null;
        if (c.ContaId != estado.ContaId || c.Pasta != pasta) throw new InvalidDataException();
        var r = await remoto.ResumoAsync(c, ct).ConfigureAwait(false);
        if (r.Chave != c || r.Rascunho || Conversas.Id(r.MessageId) != Conversas.Id(estado.Id) ||
            !MailboxAddress.TryParse(r.De, out var de) || !remoto.Conta.Minha(de.Address) ||
            (r.Data - estado.Data).Duration() >= TimeSpan.FromMinutes(10)) throw Ambigua();
        var observado = Envelope(de.Address, r.Assunto, Ler(r.Para), Ler(r.Cc));
        if (estado.ResumoEnvelope is { } esperado && esperado != observado) throw Ambigua();
        if (uidIncluido && estado.ResumoEnvelope != null) return r;
        using var recuperada = origem == null
            ? await LerPendenteAsync(estado.ContaId, estado.Id, ct).ConfigureAwait(false) : null;
        var referencia = origem ?? recuperada;
        if (referencia?.MessageId != estado.Id || referencia.From.Mailboxes.Count() != 1 ||
            Envelope(referencia) != observado) throw Ambigua();
        if (!uidIncluido && !await ConferirConteudoAsync(remoto, c, referencia, ct).ConfigureAwait(false)) throw Ambigua();
        return r;
    }

    async Task<ResultadoEnvio> ArquivarAsync(ICorreioRemoto remoto, Pendencia estado, MimeMessage? mensagem, bool autorizarCopia, CancellationToken ct)
    {
        var pasta = await PastaAsync(remoto, FuncaoPasta.Enviados, ct).ConfigureAwait(false);
        if (pasta != estado.Pasta || remoto.Conta.Id != estado.ContaId) return Resultado(estado);
        var encontrada = await ConferirCopiaAsync(remoto, estado, pasta, null, ct, mensagem).ConfigureAwait(false);
        if (encontrada is null && estado.CopiaConfirmada)
            throw new InvalidOperationException("A cópia não foi localizada novamente. Confira o servidor.");
        // A revisão permite somente o primeiro APPEND deste envio. Autorizar uma
        // nova tentativa depois de uma queda continua exigindo a tela de pendências.
        bool salvar = remoto.Conta.Copia == CopiaEnviados.Editor ||
            (remoto.Conta.Copia == CopiaEnviados.Confirmar && estado.CopiaSolicitada && estado.Aceite == AceiteSmtp.Aceito);
        if (encontrada is null && estado.Aceite != AceiteSmtp.Incerto &&
            (autorizarCopia || (!estado.TentouAnexar && salvar)))
        {
            // Gravar a tentativa ANTES do APPEND. Uma queda após o comando não autoriza um segundo.
            estado = estado with { TentouAnexar = true };
            await RegistrarAsync(estado).ConfigureAwait(false);
            using var recuperada = mensagem == null
                ? await cofre.LerMimeAsync(Copia(estado.ContaId, estado.Id), ct).ConfigureAwait(false) : null;
            var origem = mensagem ?? recuperada ?? throw new IOException("A cópia protegida não está disponível.");
            if (origem.MessageId != estado.Id || estado.ResumoEnvelope is { } esperado && Envelope(origem) != esperado)
                throw new InvalidDataException();
            var (gravada, uidIncluido) = remoto is Transporte.CorreioMailKit cliente
                ? await cliente.AnexarComOrigemAsync(pasta, origem, false, ct).ConfigureAwait(false)
                : (await remoto.AnexarAsync(pasta, origem, false, ct).ConfigureAwait(false), false);
            encontrada = await ConferirCopiaAsync(remoto, estado, pasta, gravada, ct, origem, uidIncluido).ConfigureAwait(false);
        }
        if (encontrada is null) return Resultado(estado);
        bool primeiraConfirmacao = !estado.CopiaConfirmada;
        estado = estado with { CopiaConfirmada = true };
        await RegistrarAsync(estado).ConfigureAwait(false);
        if (primeiraConfirmacao) Arquivada?.Invoke(encontrada);
        if (estado.Aceite != AceiteSmtp.Aceito)
            return Resultado(estado); // Uma cópia não é prova de entrega a todos os destinatários.
        await FinalizarAsync(estado, ct).ConfigureAwait(false);
        return Resultado(estado);
    }

    /// <summary>Exige confirmação de todos os destinatários não recusados. Nunca chama SMTP.</summary>
    public async Task<ResultadoEnvio> ConfirmarRecebimentoAsync(string contaId, string id, CancellationToken ct,
        bool confirmarNaoRecusados = false)
    {
        var fila = Fila(contaId);
        await fila.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var p = (await PendentesAsync(contaId, ct).ConfigureAwait(false)).SingleOrDefault(o => o.Id == id);
            if (p == null || p.Aceite != AceiteSmtp.Incerto || p.CopiaConfirmada ||
                confirmarNaoRecusados != (p.Recusados.Length != 0))
                throw new InvalidOperationException("A pendência mudou. Confira o envio novamente.");
            var confirmado = p with
            {
                Aceite = confirmarNaoRecusados ? AceiteSmtp.Parcial : AceiteSmtp.Aceito,
                ConfirmadoManualmente = true
            };
            await RegistrarAsync(confirmado).ConfigureAwait(false);
            return await ArquivarAsync(sessao(contaId), confirmado, null, true, ct).ConfigureAwait(false);
        }
        finally { fila.Release(); }
    }

    public async Task ResolverAposRevisaoAsync(string contaId, string id, CancellationToken ct)
    {
        var fila = Fila(contaId);
        await fila.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var p = (await PendentesAsync(contaId, ct).ConfigureAwait(false)).Single(o => o.Id == id);
            if (!p.CopiaConfirmada) throw new InvalidOperationException("A cópia em Enviados ainda não foi confirmada.");
            var remoto = sessao(contaId);
            var pasta = await PastaAsync(remoto, FuncaoPasta.Enviados, ct).ConfigureAwait(false);
            if (await ConferirCopiaAsync(remoto, p, pasta, null, ct).ConfigureAwait(false) is null)
                throw new InvalidOperationException("A cópia não foi localizada novamente. Confira o servidor.");
            await FinalizarAsync(p, ct).ConfigureAwait(false);
        }
        finally { fila.Release(); }
    }

    public Task<MimeMessage?> LerPendenteAsync(string contaId, string id, CancellationToken ct) =>
        cofre.LerMimeAsync(Copia(contaId, id), ct);

    async Task FinalizarAsync(Pendencia estado, CancellationToken ct)
    {
        await cofre.GravarAsync(Concluido(estado.ContaId, estado.Id), true, ct).ConfigureAwait(false);
        if (estado.Rascunho is { } chave)
        {
            try { await DescartarConfirmadoAsync(chave, estado.Id, ct).ConfigureAwait(false); }
            catch (Exception) { Aviso?.Invoke("O envio foi confirmado. Confira o rascunho anterior no servidor."); }
        }
        await RemoverAsync(estado).ConfigureAwait(false);
        revisoes.TryRemove(Recuperacao(estado.ContaId, estado.Id), out _);
    }

    static ResultadoEnvio Resultado(Pendencia estado) => estado.Aceite switch
    {
        AceiteSmtp.Incerto => new(EstadoEnvio.AConfirmar, "Envio a confirmar", estado.Recusados),
        AceiteSmtp.Parcial => new(EstadoEnvio.Parcial, "Aceite parcial. Confira os destinatários recusados." +
            (estado.CopiaConfirmada ? "" : " Cópia em Enviados pendente."), estado.Recusados),
        _ when estado.CopiaConfirmada => new(EstadoEnvio.Concluido, "Mensagem enviada.", []),
        _ => new(EstadoEnvio.CopiaPendente, "Enviado. Cópia em Enviados pendente.", [])
    };

    public async Task DescartarAsync(Chave rascunho, CancellationToken ct)
    {
        var fila = Fila(rascunho.ContaId);
        await fila.WaitAsync(ct).ConfigureAwait(false);
        try { await DescartarConfirmadoAsync(rascunho, null, ct).ConfigureAwait(false); }
        finally { fila.Release(); }
    }

    async Task DescartarConfirmadoAsync(Chave rascunho, string? id, CancellationToken ct)
    {
        var remoto = sessao(rascunho.ContaId);
        var antes = await remoto.ResumoAsync(rascunho, ct).ConfigureAwait(false);
        if (antes.Chave != rascunho || !antes.Rascunho ||
            (id != null && antes.MessageId.Length != 0 && id != antes.MessageId) ||
            rascunho.Pasta != await PastaAsync(remoto, FuncaoPasta.Rascunhos, ct).ConfigureAwait(false))
            throw new InvalidOperationException("Este item não é mais o rascunho selecionado.");
        if (id == null && await BloquearReenvioAsync(rascunho.ContaId, antes.MessageId, ct).ConfigureAwait(false))
            throw new InvalidOperationException("Confira o envio pendente antes de descartar este rascunho.");
        await remoto.ExcluirAsync(rascunho, ct).ConfigureAwait(false);
        var local = Recuperacao(rascunho.ContaId, antes.MessageId);
        if (revisoes.TryGetValue(local, out var revisao) && revisao.Chave == rascunho) revisoes.TryRemove(local, out _);
    }

    internal async Task<bool> RascunhoUnicoAsync(Chave chave, string id, CancellationToken ct)
    {
        var remoto = sessao(chave.ContaId);
        if (chave.Pasta != await PastaAsync(remoto, FuncaoPasta.Rascunhos, ct).ConfigureAwait(false)) return false;
        // A busca usada ao salvar sem UIDPLUS pode preferir o último UID. Aqui
        // precisamos confirmar a unicidade, inclusive se o UID antigo ainda existir.
        var pagina = await remoto.BuscarAsync(chave.Pasta, new(MessageId: id), null, 2, ct).ConfigureAwait(false);
        return !pagina.HaMais && pagina.UidValidity == chave.UidValidity && pagina.Itens is [var unica] &&
            unica.Chave == chave && unica.Rascunho && Conversas.Id(unica.MessageId) == Conversas.Id(id) &&
            ReferenceEquals(remoto, sessao(chave.ContaId));
    }

    public async Task<Chave> SalvarRascunhoAsync(string contaId, MimeMessage mensagem, Chave? anterior, long revisao, CancellationToken ct)
    {
        var fila = Fila(contaId);
        await fila.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            mensagem.MessageId ??= MimeUtils.GenerateMessageId();
            var id = Recuperacao(contaId, mensagem.MessageId);
            if (anterior is { } a && a.ContaId != contaId) throw new InvalidOperationException("O rascunho pertence a outra conta.");
            if (await BloquearReenvioAsync(contaId, mensagem.MessageId, ct).ConfigureAwait(false))
                throw new InvalidOperationException("Confira o envio desta mensagem antes de alterar o rascunho.");
            if (revisoes.TryGetValue(id, out var ultima))
            {
                if (anterior != ultima.Chave)
                    throw new InvalidOperationException("Outra revisão já está aberta. Retome o rascunho atual em Rascunhos.");
            }
            var atual = await GravarNaPastaAsync(sessao(contaId), mensagem, FuncaoPasta.Rascunhos, ct, anterior).ConfigureAwait(false);
            revisoes[id] = (revisao, atual);
            if (anterior is { } antiga && antiga != atual)
            {
                try { await DescartarConfirmadoAsync(antiga, mensagem.MessageId, ct).ConfigureAwait(false); }
                catch (Exception) { Aviso?.Invoke("Rascunho confirmado. A versão anterior continua no servidor."); }
            }
            return atual;
        }
        finally { fila.Release(); }
    }

    public Task<Chave> SalvarModeloAsync(string contaId, MimeMessage mensagem, CancellationToken ct) =>
        GravarNaPastaAsync(sessao(contaId), mensagem, FuncaoPasta.Modelos, ct);

    async Task<Chave> GravarNaPastaAsync(ICorreioRemoto remoto, MimeMessage mensagem, FuncaoPasta funcao, CancellationToken ct, Chave? anterior = null)
    {
        if (conferirIdentidade != null)
        {
            if (mensagem.From.Mailboxes.Count() != 1) throw new InvalidOperationException("Selecione um remetente para a mensagem.");
            conferirIdentidade(remoto.Conta, mensagem.From.Mailboxes.Single().Address, funcao);
        }
        string pasta = await PastaAsync(remoto, funcao, ct).ConfigureAwait(false);
        bool rascunho = funcao == FuncaoPasta.Rascunhos;
        mensagem.MessageId ??= MimeUtils.GenerateMessageId();
        var antes = await remoto.ProcurarMessageIdAsync(pasta, mensagem.MessageId, ct).ConfigureAwait(false);
        if (rascunho)
        {
            if (antes != null && antes != anterior)
                throw new InvalidOperationException("Existe outra revisão no servidor. Abra a versão atual em Rascunhos.");
            if (anterior is { } baseAnterior && antes == null)
            {
                // Rascunho importado sem Message-ID. Somente a ocorrência original pode ser substituída.
                var original = await remoto.ResumoAsync(baseAnterior, ct).ConfigureAwait(false);
                if (baseAnterior.Pasta != pasta || baseAnterior != original.Chave || !original.Rascunho || original.MessageId.Length > 0)
                    throw new InvalidOperationException("O rascunho foi alterado ou movido no servidor.");
            }
        }
        var chave = await remoto.AnexarAsync(pasta, mensagem, rascunho, ct).ConfigureAwait(false) ??
            await remoto.ProcurarMessageIdAsync(pasta, mensagem.MessageId, ct).ConfigureAwait(false);
        if (chave is not { } nova || nova == antes || nova.Pasta != pasta || nova.ContaId != remoto.Conta.Id)
            throw new IOException("O servidor não confirmou uma nova cópia.");
        var resumo = await remoto.ResumoAsync(nova, ct).ConfigureAwait(false);
        if (resumo.Chave != nova || resumo.MessageId != mensagem.MessageId || rascunho && !resumo.Rascunho)
            throw new IOException("A cópia no servidor não corresponde à revisão atual.");
        return nova;
    }
}
