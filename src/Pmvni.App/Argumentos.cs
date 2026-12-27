namespace Pmvni.App;

/// <summary>Linha de comando do app: <c>[arquivo]</c> — um <c>.rpmvni</c> abre; um <c>dados.json</c> é importado (pergunta onde gravar o
/// <c>.rpmvni</c> novo, como Arquivo › Importar); <c>--autoteste &lt;saida.json&gt;</c> é o autoteste
/// do executável único (Tarefa 1).</summary>
/// <c>--anexar-leis &lt;pasta&gt;</c> (2026-11-16, instalação): anexa à Legislação todos os PDFs da pasta (e subpastas), como "Anexar PDFs…";
/// os já anexados (mesmo conteúdo) não se repetem.
/// <c>--captura &lt;pasta&gt;</c> (2026-11-16, desenvolvimento): grava um PNG da janela em cada módulo e fecha, para conferir o visual.
internal sealed record Argumentos(string? Dados, string? AnexarLeis = null, string? Captura = null)
{
    public string? CanalEntrega { get; init; }
    public static Argumentos Atual { get; private set; } = new(Dados: null);

    // Um argumento vazio entre aspas é válido na linha de comando, mas não é um caminho.
    // A leitura ocorre antes de o Editor ter janela para exibir um erro.
    internal static string? Caminho(string valor) =>
        string.IsNullOrWhiteSpace(valor) || valor.Contains('\0') ? null : Path.GetFullPath(valor);

    internal static bool FaltaDestino(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
            if (args[i] is "--autoteste" or "--captura" or "--anexar-leis")
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal) || Caminho(args[i + 1]) is null)
                    return true;
        return false;
    }

    public static Argumentos Ler(string[] args)
    {
        string? dados = null, leis = null, captura = null, canal = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--autoteste") { i++; continue; } // tratado por Autoteste.Configurar
            if (args[i] == "--anexar-leis") { if (i + 1 < args.Length) leis = Caminho(args[++i]) ?? leis; continue; }
            if (args[i] == "--confirmar-entrega" && i + 1 < args.Length)
            {
                if (Guid.TryParseExact(args[++i], "N", out var id)) canal = id.ToString("N");
                continue;
            }
            if (args[i] == "--captura") { if (i + 1 < args.Length) captura = Caminho(args[++i]) ?? captura; continue; }
            if (args[i].Equals("-Embedding", StringComparison.OrdinalIgnoreCase)) continue; // ativação COM de notificações
            if (!args[i].StartsWith("--", StringComparison.Ordinal) && dados is null) dados = Caminho(args[i]);
        }
        return Atual = new Argumentos(dados, leis, captura) { CanalEntrega = canal };
    }
}
