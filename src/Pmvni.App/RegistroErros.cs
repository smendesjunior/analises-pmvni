using System.Globalization;
using System.Text;
using Pmvni.Composicao.Web;

namespace Pmvni.App;

/// <summary>Erros não tratados em <c>&lt;dados&gt;\logs\erro-*.txt</c> (dentro e fora do autoteste). Só tipo, HRESULT e pilha de
/// cada exceção da cadeia e, em falha nativa sem pilha, contexto técnico sem mensagens nem dados do relatório. Ficam os
/// <see cref="MaxArquivos"/> mais recentes.</summary>
internal static class RegistroErros
{
    const int MaxArquivos = 20;
    static readonly object gravacao = new();
    static long sequencia;

    internal static bool NomeDeRegistro(string nome)
    {
        // Compatível com os nomes antigos, sem o contador. Uma anotação chamada erro-*.txt deve permanecer na pasta.
        if (!nome.StartsWith("erro-", StringComparison.OrdinalIgnoreCase) || !nome.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            return false;
        var partes = nome[5..^4].Split('-');
        return partes.Length is 4 or 5 && partes[0].Length == 8 && partes[1].Length == 6 && partes[2].Length == 3 &&
            partes[3].Length is > 0 and <= 10 && (partes.Length == 4 || partes[4].Length == 10) &&
            partes.All(p => p.All(char.IsAsciiDigit)) &&
            DateTime.TryParseExact(partes[0] + partes[1], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }

    public static string Pasta => Path.Combine(PastaDados.Raiz, "logs");

    internal static string ArquivoAvisos => ArquivoGerado.Caminho(Path.Combine(Pasta, "avisos.log"));

    // Não deixar os avisos frequentes expulsarem as pilhas das últimas exceções. Somente
    // classificações técnicas fixas e a origem no código, sem texto da tela, nomes ou caminhos.
    internal static void Aviso(string categoria, [System.Runtime.CompilerServices.CallerMemberName] string operacao = "",
        [System.Runtime.CompilerServices.CallerLineNumber] int linha = 0)
    {
        try
        {
            var entrada = FormattableString.Invariant($"{DateTimeOffset.UtcNow:O} {typeof(RegistroErros).Assembly.GetName().Version} {Environment.ProcessId} {categoria} {operacao}:{linha}");
            lock (gravacao)
            {
                Directory.CreateDirectory(Pasta);
                var arquivo = new FileInfo(ArquivoAvisos);
                if (arquivo.Exists && arquivo.Length >= 1024 * 1024)
                    File.Move(arquivo.FullName, ArquivoGerado.Caminho(Path.Combine(Pasta, "avisos-anterior.log")), overwrite: true);
                File.AppendAllText(arquivo.FullName, entrada + Environment.NewLine);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine("[avisos] " + ex.GetType().Name);
        }
    }

    public static void Gravar(string origem, Exception? e) => Gravar(origem, e, null);

    internal static void Gravar(string origem, Exception? e, string? contextoNativo)
    {
        try
        {
            Directory.CreateDirectory(Pasta);
            var agora = DateTimeOffset.UtcNow;
            var texto = new StringBuilder()
                .Append("quando: ").AppendLine(agora.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture))
                .Append("origem: ").AppendLine(origem)
                .Append("versao: ").AppendLine(typeof(RegistroErros).Assembly.GetName().Version?.ToString() ?? "?");
            for (var (x, n) = (e, 0); x is not null && n < 10; x = x.InnerException, n++)
            {
                texto.AppendLine("---")
                    .Append("tipo: ").AppendLine(x.GetType().FullName)
                    .Append("hresult: 0x").AppendLine(x.HResult.ToString("X8", CultureInfo.InvariantCulture))
                    .AppendLine("pilha:").AppendLine(x.StackTrace ?? "(sem pilha)");
            }
            if (contextoNativo is not null) texto.AppendLine(contextoNativo);
            lock (gravacao)
            {
                var nome = FormattableString.Invariant($"erro-{agora:yyyyMMdd-HHmmss-fff}-{Environment.ProcessId}-{++sequencia:D10}.txt");
                var arquivo = ArquivoGerado.Caminho(Path.Combine(Pasta, nome));
                using (var fluxo = new FileStream(arquivo, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                using (var gravador = new StreamWriter(fluxo, new UTF8Encoding(false)))
                    gravador.Write(texto);
                var registros = new DirectoryInfo(Pasta).EnumerateFiles("erro-*.txt").Where(f => NomeDeRegistro(f.Name))
                    .OrderByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase);
                foreach (var velho in registros.Skip(MaxArquivos))
                {
                    try { velho.Delete(); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine("[log] " + ex.GetType().Name);
        }
    }
}
