using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Pmvni.Agentes;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>As listas de modelos de Ajustes › Inteligência artificial › Modelos de IA (2026-11-17), lidas como o seletor do WinStatusBar:
/// <list type="bullet">
/// <item>Codex: o catálogo que o próprio app ChatGPT mantém (<c>%USERPROFILE%\.codex\models_cache.json</c>, ou o <c>model_catalog_json</c> do
/// <c>config.toml</c>); "Atualizar lista" roda <c>codex debug models</c>, que busca de novo na conta. O modelo e o nível "do app" vêm do <c>config.toml</c>.</item>
/// <item>Claude Code: o pedido <c>initialize</c> do modo stream-json (<c>claude -p --input-format stream-json</c>), que devolve os modelos da conta e os
/// níveis de cada um sem chamar modelo nenhum.</item>
/// <item>APIs: <c>GET /v1/models</c> com a chave guardada pelo Windows (DPAPI, cartões de "Suas IAs"), só na memória do pedido.</item>
/// </list>
/// A última leitura fica em <c>&lt;dados&gt;\cache\modelos-ia.json</c> (só nomes e níveis); sem rede ou sem programa, vale a guardada e, sem ela,
/// a lista conhecida (<see cref="CatalogoIa.Reserva"/>).</summary>
internal sealed class CatalogoModelosIa
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    readonly string raizDados;
    readonly Func<string> codexHome;
    readonly Func<string?> rotaCodex;
    readonly System.Collections.Concurrent.ConcurrentDictionary<FonteIa, ListaModelos> listas = new();
    readonly SemaphoreSlim atualizando = new(1, 1);
    long geracaoCodex;
    internal void RotaAlterada() => Interlocked.Increment(ref geracaoCodex);
    bool carregado;

    /// <param name="rotaCodex">2026-11-30: o provedor da rota da análise ("openai" ou "codex-lb"). A lista do Codex é lida por ela, não pelo
    /// provedor do config.toml: com o Codex-LB no config.toml, o models_cache.json só tinha os 5.x, e a análise roda pela OpenAI direta (6.x).</param>
    internal CatalogoModelosIa(string raizDados, Func<string> codexHome, Func<string?>? rotaCodex = null)
    {
        this.raizDados = raizDados;
        this.codexHome = codexHome;
        this.rotaCodex = rotaCodex ?? (() => null);
    }

    string ArquivoCache => Path.Combine(raizDados, "cache", "modelos-ia.json");

    internal bool Atualizando => atualizando.CurrentCount == 0;

    /// <summary>A lista de uma fonte, sem esperar nada: a guardada (ou, no Codex, o catálogo do app), senão a conhecida. No Codex, o modelo e o
    /// nível do app são relidos do config.toml a cada vez (arquivo pequeno).</summary>
    internal ListaModelos Lista(FonteIa f)
    {
        Carregar();
        listas.TryGetValue(f, out var guardada);
        var rota = f == FonteIa.Codex ? rotaCodex() : null;
        if (f == FonteIa.Codex && guardada?.Rota != (rota ?? "")) guardada = null;
        // 2026-11-30: a lista guardada (lida pela rota da análise) vale antes do models_cache.json, que é do provedor do config.toml.
        // O models_cache.json é do provedor do config.toml: só serve quando não há rota definida para a análise.
        var local = f == FonteIa.Codex && guardada is null && rota is null ? LerCatalogoDoCodex() : null;
        var lista = guardada ?? local ?? CatalogoIa.Reserva(f);
        lista = lista with { Modelos = CatalogoIa.ComoNoApp(f, lista.Modelos) };
        if (f != FonteIa.Codex) return lista;
        var (modelo, nivel, _) = LerConfigCodex();
        return lista with { ModeloDoApp = modelo ?? lista.ModeloDoApp, NivelDoApp = nivel ?? lista.NivelDoApp };
    }

    void Carregar()
    {
        lock (listas)
        {
            if (carregado) return;
            carregado = true;
            try
            {
                if (File.Exists(ArquivoCache))
                    foreach (var (f, l) in CatalogoIa.LerCache(File.ReadAllText(ArquivoCache, Encoding.UTF8))) listas[f] = l;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    (string? Modelo, string? Nivel, string? Catalogo) LerConfigCodex()
    {
        try
        {
            var cfg = Path.Combine(codexHome(), "config.toml");
            return File.Exists(cfg) ? CatalogoIa.LerConfigCodex(File.ReadAllText(cfg, Encoding.UTF8)) : (null, null, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (null, null, null); }
    }

    /// <summary>O catálogo que o app ChatGPT/Codex guarda no computador (atualizado por ele mesmo).</summary>
    ListaModelos? LerCatalogoDoCodex()
    {
        try
        {
            var (_, _, proprio) = LerConfigCodex();
            foreach (var arquivo in new[] { Path.Combine(codexHome(), "models_cache.json"), proprio })
            {
                if (string.IsNullOrWhiteSpace(arquivo) || !File.Exists(arquivo)) continue;
                var modelos = CatalogoIa.LerCodex(File.ReadAllText(arquivo, Encoding.UTF8));
                if (modelos.Count > 0) return new ListaModelos(modelos, "app", File.GetLastWriteTimeUtc(arquivo));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>"Atualizar lista": lê de novo cada fonte disponível (programa ou API) e guarda o que veio. Devolve, por fonte, o problema de quem
    /// não respondeu (a lista anterior continua valendo).</summary>
    internal async Task<Dictionary<FonteIa, string>> AtualizarAsync(Pecas pecas, IReadOnlyCollection<FonteIa> fontes, CancellationToken ct,
        Func<string?, Task<ListaModelos?>>? consultarCodex = null)
    {
        Carregar();
        var falhas = new Dictionary<FonteIa, string>();
        await atualizando.WaitAsync(ct);
        try
        {
            var tarefas = fontes.Select(async f =>
            {
                try
                {
                    var geracao = Volatile.Read(ref geracaoCodex);
                    var rota = f == FonteIa.Codex ? rotaCodex() : null;
                    var lida = f == FonteIa.Codex && consultarCodex != null
                        ? await consultarCodex(rota) : await LerAgoraAsync(f, pecas, ct, rota);
                    ct.ThrowIfCancellationRequested();
                    if (f == FonteIa.Codex && (rota != rotaCodex() || geracao != Volatile.Read(ref geracaoCodex)))
                    {
                        lock (falhas) falhas[f] = "a rota mudou durante a consulta. Atualize a lista novamente";
                        return;
                    }
                    if (lida is { Modelos.Count: > 0 })
                        listas[f] = f == FonteIa.Codex ? lida with { Rota = rota ?? "" } : lida;
                    else lock (falhas) falhas[f] = "a lista veio vazia ou não pôde ser confirmada";
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { lock (falhas) falhas[f] = "não respondeu a tempo"; }
                // 2026-11-28: as mesmas falhas que a consulta da decisão já tratava (chave ilegível, resposta inválida, tempo esgotado).
                catch (Exception e) when (e is InvalidOperationException or IOException or HttpRequestException or System.ComponentModel.Win32Exception or UnauthorizedAccessException
                    or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException or TimeoutException)
                {
                    lock (falhas) falhas[f] = e.Message;
                }
            }).ToList();
            await Task.WhenAll(tarefas);
            Salvar();
        }
        finally { atualizando.Release(); }
        return falhas;
    }

    void Salvar()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ArquivoCache)!);
            var tmp = ArquivoGerado.Caminho(ArquivoCache + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(tmp, CatalogoIa.SerializarCache(listas), new UTF8Encoding(false));
                File.Move(tmp, ArquivoGerado.Caminho(ArquivoCache), overwrite: true);
            }
            finally { File.Delete(tmp); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    async Task<ListaModelos?> LerAgoraAsync(FonteIa f, Pecas pecas, CancellationToken ct, string? rota)
    {
        var agora = DateTimeOffset.UtcNow;
        switch (f)
        {
            case FonteIa.Codex:
            {
                if (pecas.Codex is null) throw new InvalidOperationException("Codex não encontrado");
                string[] args = rota is null ? ["debug", "models"] : [.. RotaCodex.ArgumentosConta(rota), "debug", "models"];
                // 2026-11-30: a resposta da conta já veio incompleta (às 07:28, sem os 6.2). Duas leituras ao mesmo tempo, unidas: uma resposta
                // falha isolada não derruba modelos, e nada antigo é mantido (modelo retirado da conta sai da lista na leitura seguinte).
                var leituras = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
                {
                    try { return CatalogoIa.LerCodex(await RodarAsync(pecas.Codex, args, null, TimeSpan.FromSeconds(40), ct)); }
                    catch (Exception e) when (e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception) { return []; }
                }));
                var modelos = CatalogoIa.Unir(leituras[0], leituras[1]);
                return modelos.Count > 0 ? new ListaModelos(modelos, "app", agora) : rota is null ? LerCatalogoDoCodex() : null;
            }
            case FonteIa.ClaudeCode:
            {
                if (pecas.Claude is null) throw new InvalidOperationException("Claude Code não encontrado");
                return await LerClaudeAsync(pecas.Claude, agora, ct);
            }
            case FonteIa.OpenAiApi:
            {
                var chave = CofreChaves.Ler(PastaDados.Raiz, Provedor.ChatGpt) ?? throw new InvalidOperationException("nenhuma chave da OpenAI guardada");
                using var pedido = new HttpRequestMessage(HttpMethod.Get, "https://api.openai.com/v1/models");
                pedido.Headers.Authorization = new AuthenticationHeaderValue("Bearer", chave);
                var corpo = await PedirAsync(pedido, ct);
                return new ListaModelos(CatalogoIa.LerOpenAiApi(corpo, Lista(FonteIa.Codex).Modelos), "api", agora);
            }
            default:
            {
                var chave = CofreChaves.Ler(PastaDados.Raiz, Provedor.Claude) ?? throw new InvalidOperationException("nenhuma chave da Anthropic guardada");
                using var pedido = new HttpRequestMessage(HttpMethod.Get, "https://api.anthropic.com/v1/models?limit=1000");
                pedido.Headers.Add("x-api-key", chave);
                pedido.Headers.Add("anthropic-version", "2023-06-01");
                var corpo = await PedirAsync(pedido, ct);
                return new ListaModelos(CatalogoIa.LerAnthropicApi(corpo), "api", agora);
            }
        }
    }

    static async Task<string> PedirAsync(HttpRequestMessage pedido, CancellationToken ct)
    {
        if (TravaDeProgramas.Permitidos is not null)
            throw new InvalidOperationException("A consulta à API está desabilitada durante a conferência.");
        using var resposta = await Http.SendAsync(pedido, ct);
        var corpo = await resposta.Content.ReadAsStringAsync(ct);
        if (!resposta.IsSuccessStatusCode)
            throw new InvalidOperationException((int)resposta.StatusCode == 401 ? "a chave foi recusada (HTTP 401)" : $"a API respondeu HTTP {(int)resposta.StatusCode}");
        return corpo;
    }

    /// <summary>Roda o programa sem janela (no job do editor, com as chaves herdadas fora do ambiente) e devolve a saída. Tempo esgotado ou
    /// cancelado: o processo e os filhos são encerrados.</summary>
    static async Task<string> RodarAsync(string exe, IReadOnlyList<string> argumentos, string? entrada, TimeSpan limite, CancellationToken ct,
        Func<string, bool>? basta = null)
    {
        var viaCmd = exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || exe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);
        var si = new ProcessStartInfo(viaCmd ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : exe)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        if (viaCmd) { si.ArgumentList.Add("/d"); si.ArgumentList.Add("/c"); si.ArgumentList.Add(exe); }
        foreach (var a in argumentos) si.ArgumentList.Add(a);
        AmbienteFilho.Aplicar(si.Environment, Provedor.ChatGpt, ModoAcesso.Conta, null);
        using var tempo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        tempo.CancelAfter(limite);
        using var p = ProcessoInterno.Iniciar(si);
        try
        {
            _ = p.StandardError.ReadToEndAsync(tempo.Token);
            if (entrada is not null)
            {
                await p.StandardInput.WriteLineAsync(entrada.AsMemory(), tempo.Token);
                await p.StandardInput.FlushAsync(tempo.Token);
            }
            else p.StandardInput.Close();
            if (basta is null)
            {
                var tudo = p.StandardOutput.ReadToEndAsync(tempo.Token);
                await p.Processo.WaitForExitAsync(tempo.Token);
                return await tudo;
            }
            // Modo conversa (Claude Code): lê linha a linha até a resposta que interessa e encerra o programa.
            while (await p.StandardOutput.ReadLineAsync(tempo.Token) is { } linha)
                if (basta(linha)) return linha;
            return "";
        }
        finally
        {
            try { if (!p.Processo.HasExited) p.Processo.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    static async Task<ListaModelos?> LerClaudeAsync(string exe, DateTimeOffset agora, CancellationToken ct)
    {
        // Sem sessão salva, sem MCPs e sem hooks: a leitura não vira conversa nem roda nada do usuário.
        string[] args = ["-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
            "--no-session-persistence", "--strict-mcp-config", "--settings", "{\"disableAllHooks\":true}"];
        const string pedido = "{\"type\":\"control_request\",\"request_id\":\"pmvni-modelos\",\"request\":{\"subtype\":\"initialize\"}}";
        var linha = await RodarAsync(exe, args, pedido, TimeSpan.FromSeconds(45), ct, l => l.Contains("control_response", StringComparison.Ordinal));
        return linha.Length == 0 ? null : CatalogoIa.LerClaudeInitialize(linha, agora);
    }
}
