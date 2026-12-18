using System.Text.Json;

namespace Pmvni.App;

sealed class SessaoGedNecessariaException() : InvalidOperationException(
    "O Essencial pediu login. Entre pelo Essencial na barra lateral (ou guarde o login do Essencial em Ajustes › Pastas e fontes de dados) e clique de novo.") { }

internal static class EsperaGed
{
    static readonly TimeSpan EsperaLogin = TimeSpan.FromSeconds(15);

    internal static async Task<JsonElement> AguardarAsync(Func<Task<string>> ler, Func<CancellationToken, Task<bool>>? entrar, CancellationToken ct, TimeSpan? limite = null)
    {
        using var prazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        prazo.CancelAfter(limite ?? TimeSpan.FromSeconds(45));
        var token = prazo.Token;
        var relogio = System.Diagnostics.Stopwatch.StartNew();
        TimeSpan? pediuLogin = null;
        try
        {
            // O navegador pode parar de responder dentro de uma tentativa. O mesmo prazo cobre todas as esperas.
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var raw = await ler().WaitAsync(token);
                token.ThrowIfCancellationRequested();
                using var json = JsonDocument.Parse(raw);
                var r = json.RootElement;
                if (r.ValueKind == JsonValueKind.Null) { await Task.Delay(150, token); continue; }
                if (r.ValueKind != JsonValueKind.Object)
                    throw new InvalidOperationException("Não foi possível ler a tela de consulta do Essencial.");
                if (r.TryGetProperty("login", out _))
                {
                    pediuLogin ??= relogio.Elapsed;
                    var restante = EsperaLogin - (relogio.Elapsed - pediuLogin.Value);
                    if (restante <= TimeSpan.Zero) throw new SessaoGedNecessariaException();
                    if (entrar is not null)
                    {
                        using var login = CancellationTokenSource.CreateLinkedTokenSource(token);
                        login.CancelAfter(restante);
                        try { await entrar(login.Token).WaitAsync(login.Token); }
                        catch (OperationCanceledException) when (login.IsCancellationRequested && !token.IsCancellationRequested)
                        { throw new SessaoGedNecessariaException(); }
                    }
                    await Task.Delay(400, token);
                    continue;
                }
                pediuLogin = null;
                if (r.TryGetProperty("erro", out var erro)) throw new InvalidOperationException(erro.GetString());
                if (r.TryGetProperty("ok", out _)) return r.Clone();
                await Task.Delay(relogio.Elapsed < TimeSpan.FromSeconds(5) ? 60 : 150, token);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && prazo.IsCancellationRequested)
        {
            throw new TimeoutException("O Essencial não apresentou a tela esperada para este protocolo.");
        }
    }
}
