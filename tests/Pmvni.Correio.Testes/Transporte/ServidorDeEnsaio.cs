using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Testes.Transporte;

// PMVNI_TESTAR_TRANSPORTE=1 habilita os ensaios que exigem Python e cryptography.
// Não reutiliza contas, configurações nem processos da máquina ou de outros testes.
internal sealed class ComServidorAttribute : FactAttribute
{
    public ComServidorAttribute()
    {
        if (Environment.GetEnvironmentVariable("PMVNI_TESTAR_TRANSPORTE") != "1")
            Skip = "Use PMVNI_TESTAR_TRANSPORTE=1 para iniciar o laboratório Python isolado.";
    }
}

internal sealed class ServidorDeEnsaio : IAsyncDisposable
{
    readonly DirectoryInfo raiz = Directory.CreateTempSubdirectory("pmvni-transporte-");
    readonly Process processo = new();
    readonly SemaphoreSlim ordens = new(1, 1);
    bool iniciado;
    JsonElement config;
    public string Raiz => raiz.FullName;
    string Controle => config.GetProperty("controle").GetString()!;

    public static async Task<ServidorDeEnsaio> CriarAsync(string modo = "", int quantidade = 64,
        [CallerFilePath] string fonte = "")
    {
        var servidor = new ServidorDeEnsaio();
        try
        {
            var arquivo = Path.Combine(servidor.Raiz, "ensaio.json");
            var script = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(fonte)!,
                "..", "..", "..", "tools", "correio-laboratorio", "servidor.py"));
            Assert.True(File.Exists(script), "Script do laboratório não localizado.");
            var inicio = new ProcessStartInfo("python.exe")
            {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true,
                RedirectStandardOutput = true, WorkingDirectory = servidor.Raiz,
                ArgumentList = { "-B", script, "--arquivo", arquivo, "--mensagens", quantidade.ToString(), "--duracao", "300" }
            };
            if (modo != "") inicio.ArgumentList.Add(modo);
            servidor.processo.StartInfo = inicio;
            servidor.iniciado = servidor.processo.Start();
            if (!servidor.iniciado) throw new InvalidOperationException("Falha ao iniciar o laboratório.");
            // Drenar os dois canais sem divulgar saídas do processo nos diagnósticos.
            servidor.processo.BeginErrorReadLine();
            servidor.processo.BeginOutputReadLine();
            using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            while (!File.Exists(arquivo))
            {
                servidor.ExigirAtivo();
                await Task.Delay(50, prazo.Token);
            }
            servidor.config = await servidor.LerJsonAsync<JsonElement>(arquivo, prazo.Token);
            servidor.ExigirAtivo();
            Assert.Equal("127.0.0.1", servidor.config.GetProperty("host").GetString());
            return servidor;
        }
        catch
        {
            await servidor.DisposeAsync();
            throw;
        }
    }

    public CorreioMailKit Sessao(int indice = 0, long? limite = null, string? certificado = null)
    {
        var email = config.GetProperty("contas")[indice].GetString()!;
        var conta = new Conta(indice.ToString(), email, new("127.0.0.1", config.GetProperty("imap").GetInt32(), email),
            new("127.0.0.1", config.GetProperty("smtp").GetInt32(), email))
        {
            Copia = config.GetProperty("gmail").GetBoolean() ? CopiaEnviados.Servidor : CopiaEnviados.Editor,
            LimiteBytes = limite
        };
        return CorreioMailKit.CriarLaboratorio(conta, config.GetProperty("senha").GetString()!,
            certificado ?? config.GetProperty("sha256").GetString()!);
    }

    void ExigirAtivo()
    {
        if (processo.HasExited)
            throw new InvalidOperationException($"O laboratório encerrou inesperadamente (código {processo.ExitCode}).");
    }

    static bool BloqueioDeArquivo(Exception erro) => erro is IOException or UnauthorizedAccessException &&
        (erro.HResult & 0xffff) is 5 or 32 or 33;

    async Task ArquivoAsync(Func<Task> operar, CancellationToken ct)
    {
        for (int tentativa = 0; ; tentativa++)
        {
            ct.ThrowIfCancellationRequested();
            ExigirAtivo();
            try { await operar(); return; }
            catch (Exception erro) when (tentativa < 40 && BloqueioDeArquivo(erro))
            {
                await Task.Delay(25, ct);
            }
        }
    }

    async Task<T> LerJsonAsync<T>(string caminho, CancellationToken ct)
    {
        T? dados = default;
        await ArquivoAsync(async () =>
        {
            await using var arquivo = new FileStream(caminho, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            dados = await JsonSerializer.DeserializeAsync<T>(arquivo, cancellationToken: ct);
        }, ct);
        return dados ?? throw new InvalidDataException("O laboratório não publicou um JSON válido.");
    }

    public Task ControlarAsync(string acao, int segundos = 0, string pasta = "INBOX") =>
        SolicitarAsync(acao, segundos, pasta);

    public async Task<Dictionary<string, long>> EstatisticasAsync() =>
        (await SolicitarAsync("estatisticas", 0))!;

    async Task<Dictionary<string, long>?> SolicitarAsync(string acao, int segundos, string pasta = "INBOX")
    {
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var ct = prazo.Token;
        // O arquivo e sua confirmação pertencem a um único pedido de cada vez.
        await ordens.WaitAsync(ct);
        try
        {
            var temporario = Controle + ".novo";
            var json = JsonSerializer.Serialize(new { acao, segundos, pasta });
            await ArquivoAsync(() => File.WriteAllTextAsync(temporario, json, ct), ct);
            await ArquivoAsync(() =>
            {
                File.Move(temporario, Controle);
                return Task.CompletedTask;
            }, ct);

            // Depois da publicação, repetir somente a observação do pedido.
            while (true)
            {
                bool encerrou = processo.HasExited;
                try { _ = File.GetAttributes(Controle); }
                catch (FileNotFoundException) { break; }
                catch (Exception erro) when (BloqueioDeArquivo(erro)) { /* Acesso negado não é confirmação. */ }
                if (encerrou) ExigirAtivo();
                await Task.Delay(25, ct);
            }
            if (acao != "parar") ExigirAtivo();
            if (acao != "estatisticas") return null;
            return await LerJsonAsync<Dictionary<string, long>>(config.GetProperty("estatisticas").GetString()!, ct);
        }
        finally { ordens.Release(); }
    }

    async Task EncerrarAsync()
    {
        if (!iniciado || processo.HasExited) return;
        using var espera = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try { await processo.WaitForExitAsync(espera.Token); }
        catch (OperationCanceledException)
        {
            try { processo.Kill(); }
            catch (InvalidOperationException) when (processo.HasExited) { }
            await processo.WaitForExitAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            try
            {
                if (iniciado && !processo.HasExited && config.ValueKind == JsonValueKind.Object)
                    await ControlarAsync("parar");
            }
            finally { await EncerrarAsync(); }
        }
        finally
        {
            ordens.Dispose();
            processo.Dispose();
            if (raiz.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
                raiz.Name.StartsWith("pmvni-transporte-", StringComparison.Ordinal))
            {
                // A pasta de trabalho pode continuar ocupada por instantes após
                // o fim do processo. Reconfira a pasta e não oculte falha persistente.
                for (int tentativa = 0; ; tentativa++)
                {
                    raiz.Refresh();
                    if (raiz.LinkTarget is not null) break;
                    try { raiz.Delete(true); break; }
                    catch (DirectoryNotFoundException) { break; }
                    catch (Exception erro) when (tentativa < 20 && BloqueioDeArquivo(erro))
                    {
                        await Task.Delay(100);
                    }
                }
            }
        }
    }
}
