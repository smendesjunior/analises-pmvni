using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Pmvni.Revisao;

/// <summary>O Microsoft Word do computador (2026-12-06, a pedido: com Office instalado, o Word é o conversor principal e o LibreOffice fica
/// de reserva). Abre uma <b>cópia</b> do DOCX numa instância própria e invisível do Word (automação COM, <c>Word.Application</c>), sem
/// alertas, só leitura e fora da lista de recentes, e exporta com <c>ExportAsFixedFormat</c> (PDF, fontes embutidas). Roda numa thread STA
/// própria, com prazo; ao cancelar ou esgotar o tempo, encerra só os WINWORD.EXE que esta conversão abriu (nunca um Word do usuário).</summary>
public sealed class ConversorWord(TimeSpan? limite = null) : IConversorPdf
{
    const int TamanhoMinimoPdf = 1000;
    const int WdExportFormatPdf = 17, WdAlertsNone = 0, WdDoNotSaveChanges = 0, WdExportOptimizeForPrint = 0, WdExportAllDocument = 0,
        WdExportDocumentContent = 0, WdExportCreateNoBookmarks = 0, MsoAutomationSecurityForceDisable = 3;

    readonly TimeSpan _limite = limite ?? TimeSpan.FromMinutes(3);

    /// <summary>O Word está registrado para automação neste computador (sem abrir nada).</summary>
    public static bool Instalado => OperatingSystem.IsWindows() && Type.GetTypeFromProgID("Word.Application") is not null && Executavel() is not null;

    public bool Disponivel => Instalado;

    /// <summary>O WINWORD.EXE registrado (App Paths), ou null.</summary>
    public static string? Executavel()
    {
        if (!OperatingSystem.IsWindows()) return null;
        foreach (var raiz in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
        {
            try
            {
                using var k = raiz.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\Winword.exe");
                if (k?.GetValue(null) is string p && File.Exists(p.Trim('"'))) return p.Trim('"');
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        }
        return null;
    }

    /// <summary><c>"Microsoft Word " + versão</c> do WINWORD.EXE (sem abrir o Word); null se não houver.</summary>
    public string? Versao
    {
        get
        {
            var exe = Executavel();
            if (exe is null) return null;
            var v = FileVersionInfo.GetVersionInfo(exe).ProductVersion;
            return string.IsNullOrWhiteSpace(v) ? "Microsoft Word" : "Microsoft Word " + v.Trim();
        }
    }

    /// <summary>Os WINWORD.EXE abertos pela conversão em curso (para <see cref="EncerrarEmCurso"/>).</summary>
    static readonly HashSet<int> abertos = [];

    static HashSet<int> PidsDoWord()
    {
        var s = new HashSet<int>();
        foreach (var p in Process.GetProcessesByName("WINWORD")) { s.Add(p.Id); p.Dispose(); }
        return s;
    }

    /// <summary>Encerra já os WINWORD.EXE que a conversão em curso abriu (o app fechando). Sem conversão, nada.</summary>
    public static void EncerrarEmCurso()
    {
        int[] pids;
        lock (abertos) pids = [.. abertos];
        foreach (var pid in pids)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                p.Kill(entireProcessTree: true);
                p.WaitForExit(5_000);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    /// <summary>Uma conversão do Word por vez neste computador (também entre duas janelas do app).</summary>
    const string NomeMutex = @"Local\PMVNI-Editor-Word-conversao";

    public ResultadoConversao Converter(string docx, string pastaTrabalho, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(docx);
        ArgumentNullException.ThrowIfNull(pastaTrabalho);
        if (!Disponivel) return new ResultadoConversao(null, "SEM_LIBREOFFICE", "Word não encontrado");
        var conv = Path.Combine(pastaTrabalho, "conv-word");
        if (Directory.Exists(conv)) Directory.Delete(conv, true);
        Directory.CreateDirectory(conv);
        var copia = Path.Combine(conv, "copia.docx");
        var pdf = Path.Combine(conv, "copia.pdf");
        File.Copy(docx, ArquivoGerado.Caminho(copia));

        using var mutex = new Mutex(false, NomeMutex);
        var comMutex = false;
        try
        {
            var espera = Stopwatch.StartNew();
            while (!comMutex)
            {
                ct.ThrowIfCancellationRequested();
                if (espera.Elapsed > _limite) return new ResultadoConversao(null, "TEMPO_ESGOTADO", "outra conversão do Word não terminou");
                try { comMutex = mutex.WaitOne(250); }
                catch (AbandonedMutexException) { comMutex = true; }
            }
            return Executar(copia, pdf, ct);
        }
        finally
        {
            if (comMutex) mutex.ReleaseMutex();
        }
    }

    ResultadoConversao Executar(string copia, string pdf, CancellationToken ct)
    {
        string? erro = null;
        var antes = PidsDoWord();
        var t = new Thread(() => erro = Exportar(copia, pdf, antes)) { IsBackground = true, Name = "PMVNI Word PDF" };
        if (OperatingSystem.IsWindows()) t.SetApartmentState(ApartmentState.STA);
        t.Start();
        var relogio = Stopwatch.StartNew();
        try
        {
            while (!t.Join(250))
            {
                if (ct.IsCancellationRequested || relogio.Elapsed > _limite)
                {
                    EncerrarEmCurso();
                    t.Join(5_000);
                    ct.ThrowIfCancellationRequested();
                    return new ResultadoConversao(null, "TEMPO_ESGOTADO", "tempo esgotado no Word");
                }
            }
        }
        finally
        {
            lock (abertos) abertos.Clear();
        }
        var bytes = File.Exists(pdf) ? File.ReadAllBytes(pdf) : Array.Empty<byte>();
        if (bytes.Length >= TamanhoMinimoPdf && bytes.AsSpan(0, 5).SequenceEqual("%PDF-"u8)) return new ResultadoConversao(bytes, null, null);
        return new ResultadoConversao(null, "CONVERSAO_FALHOU", "Word: " + (erro ?? "o PDF não foi gerado"));
    }

    /// <summary>Roda na thread STA: abre o Word invisível, exporta e fecha tudo. Devolve a mensagem de erro, ou null.</summary>
    static string? Exportar(string copia, string pdf, HashSet<int> antes)
    {
        if (!OperatingSystem.IsWindows()) return "o Word só existe no Windows";
        dynamic? app = null;
        dynamic? doc = null;
        try
        {
            var tipo = Type.GetTypeFromProgID("Word.Application") ?? throw new InvalidOperationException("Word não registrado");
            app = Activator.CreateInstance(tipo)!;
            // Os WINWORD.EXE novos são desta conversão: só eles podem ser encerrados à força.
            lock (abertos) foreach (var pid in PidsDoWord()) if (!antes.Contains(pid)) abertos.Add(pid);
            app.Visible = false;
            app.DisplayAlerts = WdAlertsNone;
            try { app.AutomationSecurity = MsoAutomationSecurityForceDisable; } catch (COMException) { }
            try { app.Options.SaveNormalPrompt = false; } catch (COMException) { }
            // Open(FileName, ConfirmConversions, ReadOnly, AddToRecentFiles, PasswordDocument, PasswordTemplate, Revert,
            //      WritePasswordDocument, WritePasswordTemplate, Format, Encoding, Visible)
            doc = app.Documents.Open(copia, false, true, false, Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing,
                Type.Missing, Type.Missing, false);
            // ExportAsFixedFormat(OutputFileName, ExportFormat, OpenAfterExport, OptimizeFor, Range, From, To, Item, IncludeDocProps,
            //      KeepIRM, CreateBookmarks, DocStructureTags, BitmapMissingFonts, UseISO19005_1)
            doc.ExportAsFixedFormat(pdf, WdExportFormatPdf, false, WdExportOptimizeForPrint, WdExportAllDocument, 1, 1,
                WdExportDocumentContent, true, true, WdExportCreateNoBookmarks, true, true, false);
            return null;
        }
        catch (Exception e)
        {
            return e is COMException c ? c.Message.Trim() + " (0x" + c.HResult.ToString("X8", CultureInfo.InvariantCulture) + ")" : e.Message;
        }
        finally
        {
            if (doc is not null) { try { doc.Close(WdDoNotSaveChanges); } catch (Exception) { } try { Marshal.FinalReleaseComObject(doc); } catch (Exception) { } }
            if (app is not null) { try { app.Quit(WdDoNotSaveChanges); } catch (Exception) { } try { Marshal.FinalReleaseComObject(app); } catch (Exception) { } }
        }
    }
}

/// <summary>O conversor que o app usa: o Word primeiro (quando instalado); se ele faltar ou falhar, o LibreOffice (quando instalado).</summary>
public sealed class ConversorPreferido(IConversorPdf principal, IConversorPdf reserva) : IConversorPdf
{
    public IConversorPdf Principal { get; } = principal;

    public IConversorPdf Reserva { get; } = reserva;

    public bool Disponivel => Principal.Disponivel || Reserva.Disponivel;

    public string? Versao => Principal.Disponivel ? Principal.Versao : Reserva.Disponivel ? Reserva.Versao : null;

    public ResultadoConversao Converter(string docx, string pastaTrabalho, CancellationToken ct)
    {
        ResultadoConversao? primeiro = null;
        if (Principal.Disponivel)
        {
            try { primeiro = Principal.Converter(docx, pastaTrabalho, ct); }
            catch (Exception e) when (e is not OperationCanceledException) { primeiro = new ResultadoConversao(null, "CONVERSAO_FALHOU", e.Message); }
            if (primeiro.Pdf is not null || !Reserva.Disponivel) return primeiro;
        }
        if (!Reserva.Disponivel) return new ResultadoConversao(null, "SEM_LIBREOFFICE", null);
        var r = Reserva.Converter(docx, pastaTrabalho, ct);
        // As duas falharam: a mensagem conta as duas.
        return r.Pdf is null && primeiro is not null ? r with { Detalhe = primeiro.Detalhe + "; LibreOffice: " + (r.Detalhe ?? r.Motivo) } : r;
    }
}
