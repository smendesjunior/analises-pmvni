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

    /// <summary>O Word está registrado para automação neste computador (sem abrir nada). 2026-12-07: basta o registro COM com um WINWORD.EXE
    /// que exista, achado pelo App Paths (vista de 64 e de 32 bits) ou pelo próprio registro COM (Office de 32 bits, instalação por usuário).</summary>
    public static bool Instalado => OperatingSystem.IsWindows() && Type.GetTypeFromProgID("Word.Application") is not null && Executavel() is not null;

    public bool Disponivel => Instalado;

    /// <summary>O WINWORD.EXE registrado (App Paths nas vistas de 64/32 bits, depois o LocalServer32 do Word.Application), ou null.</summary>
    public static string? Executavel()
    {
        if (!OperatingSystem.IsWindows()) return null;
        foreach (var (colmeia, vista) in new[]
                 {
                     (Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64),
                     (Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry32),
                     (Microsoft.Win32.RegistryHive.CurrentUser, Microsoft.Win32.RegistryView.Default),
                 })
            if (Ler(colmeia, vista, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\Winword.exe") is { } p) return p;
        foreach (var vista in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
        {
            string? clsid = null;
            try
            {
                using var raiz = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.ClassesRoot, vista);
                using var k = raiz.OpenSubKey(@"Word.Application\CLSID");
                clsid = k?.GetValue(null) as string;
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
            if (clsid is not null && Ler(Microsoft.Win32.RegistryHive.ClassesRoot, vista, @"CLSID\" + clsid + @"\LocalServer32") is { } p) return p;
        }
        return null;
    }

    /// <summary>O caminho de um .exe existente no valor padrão da chave (aspas e argumentos como <c>/Automation</c> removidos), ou null.</summary>
    static string? Ler(Microsoft.Win32.RegistryHive colmeia, Microsoft.Win32.RegistryView vista, string chave)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var raiz = Microsoft.Win32.RegistryKey.OpenBaseKey(colmeia, vista);
            using var k = raiz.OpenSubKey(chave);
            if (k?.GetValue(null) is not string v) return null;
            v = v.Trim();
            var caminho = v.StartsWith('"') ? v[1..].Split('"')[0] : v[..(v.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) is var i and >= 0 ? i + 4 : v.Length)];
            return File.Exists(caminho) ? caminho : null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException or ArgumentException) { return null; }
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

    static readonly object trava = new();
    static Thread? conversao;
    static Process? wordDaCopia;

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(nint janela, out int pid);

    internal static bool DaConversao(int pidJanela, int pid, string nome, IReadOnlySet<int> antes) =>
        pidJanela > 0 && pidJanela == pid && !antes.Contains(pid) && nome.Equals("WINWORD", StringComparison.OrdinalIgnoreCase);

    // Outro Word pode ser aberto pelo usuário durante a ativação COM. Só a janela da cópia
    // identifica o nosso processo. Sem essa confirmação, fica apenas o Quit normal da automação.
    static void RegistrarWord(object documento, HashSet<int> antes)
    {
        if (!OperatingSystem.IsWindows()) return;
        Process? processo = null;
        object? janelaWord = null;
        try
        {
            janelaWord = ((dynamic)documento).ActiveWindow;
            if (janelaWord is null) return;
            var janela = (nint)(int)((dynamic)janelaWord).Hwnd;
            if (GetWindowThreadProcessId(janela, out var pid) == 0) return;
            processo = Process.GetProcessById(pid);
            _ = processo.Handle; // mantém a identidade mesmo se o Word sair e o PID for reutilizado
            if (GetWindowThreadProcessId(janela, out var dono) == 0 || !DaConversao(dono, processo.Id, processo.ProcessName, antes)) return;
            lock (trava)
            {
                if (conversao != Thread.CurrentThread) return;
                wordDaCopia = processo;
                processo = null;
            }
        }
        catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException
            or InvalidCastException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        finally
        {
            processo?.Dispose();
            if (janelaWord is not null)
                try { Marshal.ReleaseComObject(janelaWord); } catch (Exception) { }
        }
    }

    static HashSet<int> PidsDoWord()
    {
        var s = new HashSet<int>();
        foreach (var p in Process.GetProcessesByName("WINWORD")) { s.Add(p.Id); p.Dispose(); }
        return s;
    }

    /// <summary>Encerra apenas o processo identificado pela janela da cópia em conversão.</summary>
    public static void EncerrarEmCurso() => EncerrarEmCurso(null);

    static void EncerrarEmCurso(Thread? solicitante)
    {
        lock (trava)
        {
            if (solicitante is not null && conversao != solicitante) return;
            if (wordDaCopia is not { } p) return;
            try
            {
                if (p.HasExited) return;
                p.Kill();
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
        ct.ThrowIfCancellationRequested();
        if (!Disponivel) return new ResultadoConversao(null, "SEM_LIBREOFFICE", "Word não encontrado");
        return ConverterEmSta(docx, pastaTrabalho, ct, (copia, pdf, token) => Exportar(copia, pdf, PidsDoWord(), token), TimeSpan.FromSeconds(5));
    }

    // O mutex pertence à STA, assim como a cópia do arquivo e a referência ao Word.
    // Se Open bloquear antes de identificarmos a janela, o chamador pode desistir
    // sem liberar outra automação nem apagar os arquivos em uso.
    internal ResultadoConversao ConverterEmSta(string docx, string pastaTrabalho, CancellationToken ct,
        Func<string, string, CancellationToken, string?> exportar, TimeSpan esperaEncerramento)
    {
        using var parar = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = parar.Token;
        ResultadoConversao? resultado = null;
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? falha = null;
        long inicio = 0;
        var t = new Thread(() =>
        {
            try
            {
                using var mutex = new Mutex(false, NomeMutex);
                var espera = Stopwatch.StartNew();
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    try { if (mutex.WaitOne(250)) break; }
                    catch (AbandonedMutexException) { break; }
                    if (espera.Elapsed >= _limite)
                    {
                        resultado = new ResultadoConversao(null, "TEMPO_ESGOTADO", "outra conversão do Word não terminou");
                        return;
                    }
                }
                try
                {
                    token.ThrowIfCancellationRequested();
                    lock (trava) conversao = Thread.CurrentThread;
                    Volatile.Write(ref inicio, Stopwatch.GetTimestamp());
                    using var trabalho = new PastaDeConversao(pastaTrabalho);
                    var copia = Path.Combine(trabalho.Caminho, "copia.docx");
                    var pdf = Path.Combine(trabalho.Caminho, "copia.pdf");
                    File.Copy(docx, ArquivoGerado.Caminho(copia));
                    token.ThrowIfCancellationRequested();
                    var erro = exportar(copia, pdf, token);
                    token.ThrowIfCancellationRequested();
                    var bytes = File.Exists(pdf) ? File.ReadAllBytes(pdf) : Array.Empty<byte>();
                    resultado = bytes.Length >= TamanhoMinimoPdf && bytes.AsSpan(0, 5).SequenceEqual("%PDF-"u8)
                        ? new ResultadoConversao(bytes, null, null)
                        : new ResultadoConversao(null, "CONVERSAO_FALHOU", "Word: " + (erro ?? "o PDF não foi gerado"));
                }
                finally
                {
                    lock (trava)
                    {
                        conversao = null;
                        wordDaCopia?.Dispose();
                        wordDaCopia = null;
                    }
                    mutex.ReleaseMutex();
                }
            }
            catch (Exception e) { falha = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e); }
        }) { IsBackground = true, Name = "PMVNI Word PDF" };
        if (OperatingSystem.IsWindows()) t.SetApartmentState(ApartmentState.STA);
        t.Start();
        while (!t.Join(250))
        {
            var marca = Volatile.Read(ref inicio);
            if (!ct.IsCancellationRequested && (marca == 0 || Stopwatch.GetElapsedTime(marca) < _limite)) continue;
            parar.Cancel();
            EncerrarEmCurso(t);
            var terminou = t.Join(esperaEncerramento);
            ct.ThrowIfCancellationRequested();
            return new ResultadoConversao(null, "TEMPO_ESGOTADO", terminou ? "tempo esgotado no Word"
                : "tempo esgotado no Word, aguardando o encerramento da conversão anterior");
        }
        ct.ThrowIfCancellationRequested();
        falha?.Throw();
        return resultado!;
    }

    /// <summary>Roda na thread STA: abre o Word invisível, exporta e fecha tudo. Devolve a mensagem de erro, ou null.</summary>
    static string? Exportar(string copia, string pdf, HashSet<int> antes, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) return "o Word só existe no Windows";
        dynamic? app = null;
        dynamic? doc = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            var tipo = Type.GetTypeFromProgID("Word.Application") ?? throw new InvalidOperationException("Word não registrado");
            app = Activator.CreateInstance(tipo)!;
            ct.ThrowIfCancellationRequested();
            app.Visible = false;
            app.DisplayAlerts = WdAlertsNone;
            try { app.AutomationSecurity = MsoAutomationSecurityForceDisable; } catch (COMException) { }
            // O fechamento já informa wdDoNotSaveChanges. A preferência de salvar o modelo Normal pertence ao usuário.
            // Open(FileName, ConfirmConversions, ReadOnly, AddToRecentFiles, PasswordDocument, PasswordTemplate, Revert,
            //      WritePasswordDocument, WritePasswordTemplate, Format, Encoding, Visible)
            ct.ThrowIfCancellationRequested();
            doc = app.Documents.Open(copia, false, true, false, Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing,
                Type.Missing, Type.Missing, false);
            RegistrarWord((object)doc, antes);
            ct.ThrowIfCancellationRequested();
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

/// <summary>O conversor que o app usa: detecta o que o computador tem, com prioridade para o Word; se o Word faltar, falhar, esgotar o
/// tempo ou gerar um PDF que não vale (ilegível ou sem a Verdana), o LibreOffice (quando instalado). As duas opções são sempre consideradas.</summary>
public sealed class ConversorPreferido(IConversorPdf principal, IConversorPdf reserva) : IConversorPdf
{
    public IConversorPdf Principal { get; } = principal;

    public IConversorPdf Reserva { get; } = reserva;

    /// <summary>Quem gerou o último PDF (null antes da primeira conversão ou quando nenhum gerou).</summary>
    public IConversorPdf? Usado { get; private set; }

    public bool Disponivel => Principal.Disponivel || Reserva.Disponivel;

    /// <summary>A versão de quem gerou o último PDF; antes disso, a de quem será tentado primeiro.</summary>
    public string? Versao => Usado?.Versao ?? (Principal.Disponivel ? Principal.Versao : Reserva.Disponivel ? Reserva.Versao : null);

    /// <summary>Os dois conversores e se cada um foi encontrado neste computador (para o log de quem fica sem PDF).</summary>
    public string Deteccao =>
        (Principal.Disponivel ? Principal.Versao ?? "Word" : "sem Word") + "; " + (Reserva.Disponivel ? Reserva.Versao ?? "LibreOffice" : "sem LibreOffice");

    public ResultadoConversao Converter(string docx, string pastaTrabalho, CancellationToken ct)
    {
        Usado = null;
        ct.ThrowIfCancellationRequested();
        ResultadoConversao? primeiro = null;
        if (Principal.Disponivel)
        {
            ct.ThrowIfCancellationRequested();
            try { primeiro = Principal.Converter(docx, pastaTrabalho, ct); }
            catch (Exception e) when (e is not OperationCanceledException) { primeiro = new ResultadoConversao(null, "CONVERSAO_FALHOU", "Word: " + e.Message); }
            ct.ThrowIfCancellationRequested();
            if (primeiro.Pdf is not null)
            {
                var problema = ProblemaDoPdf(primeiro.Pdf);
                ct.ThrowIfCancellationRequested();
                if (problema is null || !Reserva.Disponivel) { Usado = Principal; return primeiro; }
                // O Word gerou um PDF que não vale: o LibreOffice tenta; se ele também não der, fica o do Word (a emissão explica o porquê).
                var alternativo = TentarReserva(docx, pastaTrabalho, ct);
                if (alternativo.Pdf is not null) { Usado = Reserva; return alternativo; }
                Usado = Principal;
                return primeiro;
            }
            if (!Reserva.Disponivel) return primeiro with { Detalhe = (primeiro.Detalhe ?? primeiro.Motivo) + "; LibreOffice não instalado neste computador" };
        }
        if (!Reserva.Disponivel) return new ResultadoConversao(null, "SEM_LIBREOFFICE", null);
        var r = TentarReserva(docx, pastaTrabalho, ct);
        if (r.Pdf is not null) { Usado = Reserva; return r; }
        // As duas falharam: a mensagem conta as duas.
        return primeiro is not null ? r with { Detalhe = (primeiro.Detalhe ?? primeiro.Motivo) + "; LibreOffice: " + (r.Detalhe ?? r.Motivo) } : r;
    }

    ResultadoConversao TentarReserva(string docx, string pastaTrabalho, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ResultadoConversao r;
        try { r = Reserva.Converter(docx, pastaTrabalho, ct); }
        catch (Exception e) when (e is not OperationCanceledException) { r = new ResultadoConversao(null, "CONVERSAO_FALHOU", "LibreOffice: " + e.Message); }
        ct.ThrowIfCancellationRequested();
        return r;
    }

    /// <summary>O mesmo critério da emissão: o PDF abre e usa a Verdana. Null se vale.</summary>
    static string? ProblemaDoPdf(byte[] pdf)
    {
        try { Pmvni.Composicao.InfoPdf.Ler(pdf); }
        catch (InvalidDataException e) { return e.Message; }
        return Pmvni.Composicao.InfoPdf.Fontes(pdf).Any(EmissaoDespacho.EhVerdana) ? null : "sem Verdana";
    }
}
