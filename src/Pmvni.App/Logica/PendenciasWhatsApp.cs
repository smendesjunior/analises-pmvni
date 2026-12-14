using System.Text.RegularExpressions;

namespace Pmvni.App;

/// <summary>Só usa o total do título do WhatsApp Web. A lista de conversas é virtualizada e pode estar filtrada.</summary>
internal sealed partial class PendenciasWhatsApp
{
    static readonly Uri Origem = new(Modulos.Endereco(Modulo.WhatsApp));

    internal static bool EhWhatsApp(string endereco) =>
        Uri.TryCreate(endereco, UriKind.Absolute, out var uri) &&
        uri.Scheme == Origem.Scheme && uri.Host == Origem.Host && uri.Port == Origem.Port;

    [GeneratedRegex(@"^\s*(?:\(([0-9]+)(\+?)\)\s*)?WhatsApp(?: Web)?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Titulo();

    internal static int? LerTotal(string titulo)
    {
        var m = Titulo().Match(titulo);
        if (!m.Success) return null;
        if (!m.Groups[1].Success) return 0;
        if (!int.TryParse(m.Groups[1].Value, out var n)) return null;
        return n == 99 && m.Groups[2].Success ? 100 : n;
    }

    internal int? Total { get; private set; }
    internal bool RecebeAvisosDaPagina { get; set; }
    long inicio;

    internal void Reiniciar(long agora)
    {
        inicio = agora;
        Total = null;
        RecebeAvisosDaPagina = false;
    }

    // Alguns perfis só atualizam o título. Aguarde a sincronização inicial e prefira
    // os avisos do próprio WhatsApp assim que ele começar a enviá-los.
    internal bool Atualizar(string titulo, long agora)
    {
        var anterior = Total;
        Total = LerTotal(titulo);
        return !RecebeAvisosDaPagina && agora - inicio >= 15000 && Total > anterior;
    }
}
