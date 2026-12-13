using Microsoft.UI.Xaml;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Pmvni.Kit;

public sealed partial class App : Application
{
    Janela? janela;
    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var pedido = new Pedido(Environment.GetCommandLineArgs().Skip(1).ToArray());
        if (pedido.Silencioso)
        {
            try { Environment.ExitCode = Task.Run(() => Motor.Rodar(pedido.Args, null, null)).GetAwaiter().GetResult().Codigo; }
            catch { Environment.ExitCode = 1; }
            Exit();
            return;
        }
        Environment.ExitCode = 3;
        janela = new Janela(pedido);
        janela.Activate();
    }
}

internal sealed class Pedido(string[] args)
{
    public string[] Args => args;
    public bool Tem(string chave) => args.Contains("--" + chave, StringComparer.OrdinalIgnoreCase);
    public string? Valor(string chave)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--" + chave + "=", StringComparison.OrdinalIgnoreCase)) return args[i][(chave.Length + 3)..];
            if (args[i].Equals("--" + chave, StringComparison.OrdinalIgnoreCase)) return args.ElementAtOrDefault(i + 1);
        }
        return null;
    }
    public bool Silencioso => Tem("nao-interativo") || Tem("sem-janela") ||
        (!Tem("janela") && (Tem("sim") || Valor("eventos") != null || Valor("saida") != null || Valor("teste-raiz") != null));
    public string Modo => args.FirstOrDefault(a => a.ToLowerInvariant() is "instalar" or "atualizar" or "auditar" or "manter"
        or "espelhar" or "detectar" or "plugins-chatgpt" or "plugins-claude" or "pdf" or "poppler" or "modelos" or "ajuda" or "--help")?.ToLowerInvariant() ?? "";
    public string Configuracao => Path.Combine(Valor("pasta-local") ?? (Valor("teste-raiz") is string teste
        ? Path.Combine(teste, "home", "Documentos", "PMVNI")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PMVNI")), "instalacao.json");
}

internal static class Motor
{
    public static readonly string Raiz = Path.GetDirectoryName(Environment.ProcessPath!)!;
    public static async Task<(int Codigo, string Diagnostico)> Rodar(IEnumerable<string> args, string? eventos, Action<JsonElement>? receber)
    {
        var motor = Path.Combine(Raiz, "00 - INDICE DO KIT", "instalador.ps1");
        if (!File.Exists(motor)) throw new FileNotFoundException("Abra o instalador na pasta completa do kit. Falta o arquivo " + motor);
        var inicio = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Raiz,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var a in new[] { "-NoLogo", "-NoProfile", "-ExecutionPolicy", "Bypass" }) inicio.ArgumentList.Add(a);
        if (receber == null) inicio.ArgumentList.Add("-NonInteractive");
        inicio.ArgumentList.Add("-File");
        inicio.ArgumentList.Add(motor);
        foreach (var a in args) inicio.ArgumentList.Add(a);
        if (eventos != null)
        {
            File.WriteAllText(eventos, "");
            inicio.ArgumentList.Add("--eventos");
            inicio.ArgumentList.Add(eventos);
        }
        using var processo = Process.Start(inicio) ?? throw new IOException("O Windows não iniciou o instalador.");
        var saida = processo.StandardOutput.ReadToEndAsync();
        var erro = processo.StandardError.ReadToEndAsync();
        var fim = processo.WaitForExitAsync();
        if (eventos != null && receber != null)
        {
            // O motor só anexa linhas UTF-8 completas. Releia a cauda parcial no próximo ciclo.
            long posicao = 0;
            void Ler()
            {
                try
                {
                    using var fluxo = new FileStream(eventos, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    fluxo.Position = posicao;
                    using var leitor = new StreamReader(fluxo, Encoding.UTF8);
                    var linhas = leitor.ReadToEnd().Split('\n');
                    foreach (var linha in linhas.SkipLast(1))
                    {
                        posicao += Encoding.UTF8.GetByteCount(linha) + 1;
                        try { receber(JsonSerializer.Deserialize<JsonElement>(linha)); }
                        catch (JsonException) { }
                    }
                }
                catch (IOException) { }
            }
            while (!fim.IsCompleted) { Ler(); await Task.WhenAny(fim, Task.Delay(220)); }
            Ler();
        }
        await fim;
        return (processo.ExitCode, (await erro + "\n" + await saida).Trim());
    }
}
