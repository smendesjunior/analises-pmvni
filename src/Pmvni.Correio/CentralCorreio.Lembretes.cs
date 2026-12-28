using System.Threading.Channels;

namespace Pmvni.Correio;

public sealed record LembreteConversa(Chave Destino, bool Prazo, string Token, bool Silenciosa)
{
    public bool Automatico { get; init; }
}

public sealed partial class CentralCorreio
{
    public event Action<LembreteConversa>? Lembrete;
    readonly Channel<bool> reagendar = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        { SingleReader = true, FullMode = BoundedChannelFullMode.DropWrite });
    Task? lembretes;

    void IniciarLembretes()
    {
        var ct = vida.Token;
        lembretes ??= Task.Run(() => AcompanharPrazosAsync(ct));
    }

    // A fila permanece adormecida se não houver prazo. O estado no cofre também evita
    // repetir o aviso após reabrir o aplicativo. Um prazo cumprido continua na vista Acompanhar.
    internal static DateTimeOffset? ProximoLembrete(PreferenciaConversa p)
    {
        // O prazo automático exige confirmação remota antes do aviso.
        var prazo = p.Prazo == p.PrazoAvisado ? null : p.Prazo;
        return prazo == null ? p.Adiada : p.Adiada == null || prazo <= p.Adiada ? prazo : p.Adiada;
    }

    async Task AcompanharPrazosAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                while (reagendar.Reader.TryRead(out _)) { }
                var config = Opcoes;
                var proximo = config.Conversas.Where(p => p.Referencia is { } c &&
                        config.Contas.Any(conta => conta.Id == c.ContaId && conta.Ativa))
                    .Select(p => (Preferencia: p, Hora: ProximoLembrete(p))).Where(t => t.Hora != null)
                    .OrderBy(t => t.Hora).FirstOrDefault();
                if (proximo.Hora is not { } hora)
                {
                    await reagendar.Reader.ReadAsync(ct).ConfigureAwait(false);
                    continue;
                }
                var atraso = hora - DateTimeOffset.Now;
                if (atraso > TimeSpan.Zero)
                {
                    // Também reavaliar o relógio ao retomar de suspensão, sem polling de rede.
                    using var espera = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    espera.CancelAfter(atraso < TimeSpan.FromMinutes(1) ? atraso : TimeSpan.FromMinutes(1));
                    try { await reagendar.Reader.ReadAsync(espera.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
                    continue;
                }
                try { await LembrarAsync(proximo.Preferencia, ct).ConfigureAwait(false); }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    Informar("Confira os prazos na vista Acompanhar. O lembrete será tentado novamente.");
                    await Task.Delay(TimeSpan.FromMinutes(1), ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    async Task LembrarAsync(PreferenciaConversa anterior, CancellationToken ct, DateTimeOffset? conferencia = null)
    {
        if (anterior.Referencia is not { } destino) return;
        var agora = conferencia ?? DateTimeOffset.Now;
        bool automatico = conferencia.HasValue;
        if (automatico && anterior.Prazo != null) return;
        var vencimento = automatico ? anterior.PrazoAutomatico : anterior.Prazo;
        bool prazo = vencimento <= agora && vencimento != anterior.PrazoAvisado;
        if (automatico && !prazo) return;
        if (!prazo && !(anterior.Adiada <= agora)) return;
        string token = Opcoes.Notificar && !anterior.Silenciada
            ? await RegistrarDestinoAsync(destino, ct).ConfigureAwait(false) : "";
        bool vigente = false;
        await AlterarAsync(p =>
        {
            if (!p.Conversas.Any(c => ReferenceEquals(c, anterior)) ||
                !p.Contas.Any(c => c.Id == destino.ContaId && c.Ativa)) return p;
            vigente = true;
            var atual = anterior with
            {
                PrazoAvisado = prazo ? vencimento : anterior.PrazoAvisado,
                Adiada = anterior.Adiada <= agora ? null : anterior.Adiada
            };
            return p with { Conversas = p.Conversas.Select(c => ReferenceEquals(c, anterior) ? atual : c)
                .Where(c => c.Manter).ToArray() };
        }, ct).ConfigureAwait(false);
        if (vigente && !ct.IsCancellationRequested)
            Lembrete?.Invoke(new(destino, prazo, Opcoes.Notificar ? token : "", Opcoes.Silenciosa) { Automatico = automatico });
    }
}
