using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text.RegularExpressions;

namespace Pmvni.App;

/// <summary>A folha valida também a versão, o ponto do pedido e a palavra antes de oferecer a troca.</summary>
internal sealed record SugestoesDaFolha(string Tipo, int Versao, double X, double Y, string? Trecho, IReadOnlyList<string> Itens);

internal static partial class OrtografiaDespacho
{
    [GeneratedRegex(@"\A\p{L}[\p{L}\p{M}]*(?:[’'\-]\p{L}[\p{L}\p{M}]*)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex Palavra();

    // No menu do sistema há também ações. Uma palavra legítima como "adicional" contém "dicion".
    static readonly HashSet<string> Acoes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Adicionar ao dicionário", "Adicionar ao dic.", "Verificar ortografia", "Verificação ortográfica",
        "Corretor ortográfico", "Configurações de ortografia", "Opções de ortografia", "Ortografia e gramática",
        "Sem sugestões", "Nenhuma sugestão", "Ignorar tudo", "Ignorar todas", "Idioma de verificação",
        "Add to dictionary", "Check spelling", "Spell check", "Spellcheck", "Spelling options", "Spelling settings",
        "Spelling and grammar", "No suggestions", "Ignore all", "Language settings"
    };

    // Algumas versões do WebView2 enviam comandos spellcheck habilitados com Label vazio.
    // Consulte só a palavra que o navegador marcou. Não envie o campo ou o despacho ao provedor.
    internal static async Task<SugestoesDaFolha?> DoMenuAsync(int versao, bool editavel, bool selecionado,
        string? trecho, double x, double y, string?[] rotulos, Func<string, string[]>? consultar = null)
    {
        var resposta = Responder(versao, editavel, selecionado, trecho, x, y, rotulos);
        if (resposta is not null || rotulos.Length == 0 || !rotulos.All(string.IsNullOrWhiteSpace) ||
            !editavel || !selecionado || trecho is not { Length: > 0 and <= 80 } || !Palavra().IsMatch(trecho) ||
            !double.IsFinite(x) || !double.IsFinite(y)) return resposta;
        try
        {
            var alternativas = await Task.Run(() => (consultar ?? DicionarioDoWindows)(trecho)).ConfigureAwait(false);
            return Responder(versao, true, true, trecho, x, y, alternativas);
        }
        catch (Exception erro) when (erro is COMException or InvalidCastException or NotSupportedException
            or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return null; }
    }

    // spellcheck.h. As duas interfaces seguem a ordem dos métodos de IUnknown até a última função usada.
    [ComImport, Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC")]
    sealed class Fabrica { }

    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFabrica
    {
        void Idiomas(out IEnumString idiomas);
        void Suporta([MarshalAs(UnmanagedType.LPWStr)] string idioma, [MarshalAs(UnmanagedType.Bool)] out bool suporta);
        void Criar([MarshalAs(UnmanagedType.LPWStr)] string idioma, out ICorretor corretor);
    }

    [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICorretor
    {
        void Idioma([MarshalAs(UnmanagedType.LPWStr)] out string idioma);
        void Verificar([MarshalAs(UnmanagedType.LPWStr)] string texto, out IntPtr erros);
        void Sugerir([MarshalAs(UnmanagedType.LPWStr)] string palavra, out IEnumString sugestoes);
    }

    static string[] DicionarioDoWindows(string palavra)
    {
        if (!OperatingSystem.IsWindows()) return [];
        const string idioma = "pt-BR";
        var fabrica = (IFabrica)(object)new Fabrica();
        ICorretor? corretor = null;
        IEnumString? sugestoes = null;
        try
        {
            fabrica.Suporta(idioma, out var disponivel);
            if (!disponivel) return [];
            fabrica.Criar(idioma, out corretor);
            corretor.Sugerir(palavra, out sugestoes);
            var itens = new List<string>();
            var buffer = new string[1];
            while (itens.Count < 12 && sugestoes is not null && sugestoes.Next(1, buffer, IntPtr.Zero) == 0)
                itens.Add(buffer[0]);
            return itens.ToArray();
        }
        finally
        {
            if (sugestoes is not null) Marshal.ReleaseComObject(sugestoes);
            if (corretor is not null) Marshal.ReleaseComObject(corretor);
            Marshal.ReleaseComObject(fabrica);
        }
    }

    internal static SugestoesDaFolha? Responder(int versao, bool editavel, bool selecionado, string? trecho,
        double x, double y, IEnumerable<string?> rotulos)
    {
        if (!editavel || !double.IsFinite(x) || !double.IsFinite(y)) return null;
        if (!selecionado) trecho = null;
        else if (trecho is not { Length: > 0 and <= 80 } || !Palavra().IsMatch(trecho)) return null;

        var itens = new List<string>(6);
        foreach (var rotulo in rotulos)
        {
            if (rotulo is not { Length: > 0 and <= 41 } || rotulo.Any(char.IsControl)) continue;
            var texto = rotulo.Trim();
            int atalho = texto.IndexOf('&');
            if (atalho >= 0)
            {
                if (atalho == texto.Length - 1 || texto.LastIndexOf('&') != atalho || (atalho > 0 && texto.Length <= 3)) continue;
                texto = texto.Remove(atalho, 1);
            }
            if (texto.Length is 0 or > 40 || texto == trecho || Acoes.Contains(texto) || itens.Contains(texto)) continue;
            var partes = texto.Split(' ');
            if (partes.Length > 3 || partes.Any(p => !Palavra().IsMatch(p))) continue;
            itens.Add(texto);
            if (itens.Count == 6) break;
        }
        return itens.Count == 0 ? null : new("sugestoes", versao, x, y, trecho, itens);
    }
}
