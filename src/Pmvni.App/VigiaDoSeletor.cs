using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Dispatching;

namespace Pmvni.App;

/// <summary>2026-12-17: o seletor de pasta da emissão de pranchas levou minutos para aparecer uma vez e, medido depois (16 aberturas, com
/// e sem consultas ao servidor em andamento), abriu sempre em menos de 2 s. Sem causa reproduzida, este vigia acompanha cada seletor do
/// Windows pedido pelo Editor e, quando a janela leva mais que <see cref="Limite"/> para aparecer, grava em <c>logs</c> o que separa as
/// causas possíveis: se a chamada prendeu a tela do Editor, se o processo do seletor (PickerHost) já existia, e quanto cada unidade leva
/// para responder (unidade de rede fora do ar custa de 17 a 37 s por consulta). Nunca altera nem atrasa o seletor.</summary>
internal static class VigiaDoSeletor
{
    internal static TimeSpan Limite = TimeSpan.FromSeconds(5);
    internal const string Origem = "seletor.demora";

    internal static async Task<T> AcompanharAsync<T>(string qual, DispatcherQueue fila, Func<Task<T>> pedir)
    {
        HashSet<nint> antes;
        try { antes = Abertos(); }
        catch (Exception) { return await pedir(); }
        var relogio = Stopwatch.StartNew();
        using var fim = new CancellationTokenSource();
        var sincrono = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
        var limite = Limite;
        _ = Task.Run(() => VigiarAsync(qual, fila, antes, relogio, limite, sincrono.Task, fim.Token));
        try
        {
            var tarefa = pedir();
            sincrono.TrySetResult(relogio.Elapsed);
            return await tarefa;
        }
        finally
        {
            sincrono.TrySetResult(relogio.Elapsed);
            fim.Cancel();
        }
    }

    static async Task VigiarAsync(string qual, DispatcherQueue fila, HashSet<nint> antes, Stopwatch relogio, TimeSpan limite,
        Task<TimeSpan> sincrono, CancellationToken fim)
    {
        try
        {
            string? noLimite = null;
            TimeSpan? apareceu = null;
            while (!fim.IsCancellationRequested)
            {
                if (Abertos().Except(antes).Any()) { apareceu = relogio.Elapsed; break; }
                if (noLimite is null && relogio.Elapsed >= limite) noLimite = await RetratoAsync(fila, relogio);
                try { await Task.Delay(200, fim); } catch (OperationCanceledException) { break; }
            }
            var total = apareceu ?? relogio.Elapsed;
            if (total < limite) return;
            noLimite ??= await RetratoAsync(fila, relogio);
            var texto = new StringBuilder()
                .Append("seletor: ").AppendLine(qual)
                .Append(apareceu is null ? "janela: não vista; chamada encerrada em " : "janela: visível em ").AppendLine(Segundos(total))
                .Append("parte síncrona da chamada: ").AppendLine(Segundos(await sincrono))
                .Append("aos ").Append(Segundos(limite)).Append(": ").AppendLine(noLimite)
                .Append("unidades: ").Append(await UnidadesAsync());
            RegistroErros.Gravar(Origem, null, texto.ToString());
        }
        catch (Exception e)
        {
            // Diagnóstico: uma falha aqui nunca pode chegar a quem pediu o seletor.
            Debug.WriteLine("[seletor] " + e.GetType().Name);
        }
    }

    static string Segundos(TimeSpan t) => t.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";

    /// <summary>O estado no momento em que a espera passou do limite: o processo do seletor e se a tela do Editor responde.</summary>
    static async Task<string> RetratoAsync(DispatcherQueue fila, Stopwatch relogio)
    {
        var hospedeiro = "PickerHost ausente";
        try
        {
            var processos = Process.GetProcessesByName("PickerHost");
            if (processos.Length > 0)
                hospedeiro = string.Join(", ", processos.Select(p =>
                {
                    using (p) return $"PickerHost aberto há {Segundos(DateTime.Now - p.StartTime)}, {p.Threads.Count} linhas de execução";
                }));
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            hospedeiro = "PickerHost: " + e.GetType().Name;
        }
        var espera = Stopwatch.StartNew();
        var resposta = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tela = !fila.TryEnqueue(() => resposta.TrySetResult()) ? "fila da tela recusou"
            : await Task.WhenAny(resposta.Task, Task.Delay(3000)) == resposta.Task ? "tela do Editor respondeu em " + Segundos(espera.Elapsed)
            : "tela do Editor presa há mais de 3 s";
        return $"{hospedeiro}; {tela} (medido aos {Segundos(relogio.Elapsed)})";
    }

    /// <summary>Cada unidade e quanto leva para dizer se está pronta (só letra e tipo; nenhum caminho). Para de esperar em 30 s.</summary>
    static async Task<string> UnidadesAsync()
    {
        var consultas = DriveInfo.GetDrives().Select(u => (u.Name, Tipo: u.DriveType, Consulta: Task.Run(() =>
        {
            var r = Stopwatch.StartNew();
            bool pronta;
            try { pronta = u.IsReady; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { pronta = false; }
            return $"{(pronta ? "pronta" : "fora")} em {Segundos(r.Elapsed)}";
        }))).ToArray();
        await Task.WhenAny(Task.WhenAll(consultas.Select(c => c.Consulta)), Task.Delay(30000));
        return string.Join("; ", consultas.Select(c => $"{c.Name} {c.Tipo} " + (c.Consulta.IsCompletedSuccessfully ? c.Consulta.Result : "sem resposta em 30 s")));
    }

    delegate bool Enumerador(nint h, nint estado);
    [DllImport("user32")] static extern bool EnumWindows(Enumerador f, nint estado);
    [DllImport("user32")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(nint h, StringBuilder classe, int tamanho);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h, out uint processo);
    [DllImport("user32")] static extern bool PostMessage(nint h, uint mensagem, nint w, nint l);

    /// <summary>As janelas de diálogo do Windows à vista, deste processo ou do PickerHost (que hospeda os seletores de arquivo e de pasta).</summary>
    internal static HashSet<nint> Abertos()
    {
        var achados = new HashSet<nint>();
        var hospedeiros = new HashSet<uint>();
        foreach (var p in Process.GetProcessesByName("PickerHost")) using (p) hospedeiros.Add((uint)p.Id);
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            var classe = new StringBuilder(64);
            GetClassName(h, classe, 64);
            if (classe.ToString() != "#32770") return true;
            GetWindowThreadProcessId(h, out var processo);
            if (processo == Environment.ProcessId || hospedeiros.Contains(processo)) achados.Add(h);
            return true;
        }, 0);
        return achados;
    }

    /// <summary>Desenvolvimento (captura): fecha um seletor aberto sem escolher nada.</summary>
    internal static void Fechar(nint h) => PostMessage(h, 0x0010 /* WM_CLOSE */, 0, 0);
}
