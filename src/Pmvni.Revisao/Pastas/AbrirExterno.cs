namespace Pmvni.Revisao;

/// <summary>Lista de permissão para abrir um arquivo fora do editor (pelo shell): só documentos e imagens conhecidos, arquivos comuns.
/// O resto (scripts, atalhos, executáveis, pastas, links, fluxos alternativos) é recusado, com motivo em pt-BR.</summary>
public static class AbrirExterno
{
    public static IReadOnlySet<string> Extensoes { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".docx", ".doc", ".xlsx", ".xls", ".png", ".jpg", ".jpeg", ".dwg", ".dxf", ".txt",
    };

    // O verbo "print" tem uma lista própria. Permitir imprimir não libera o comando Abrir arquivo.
    static readonly HashSet<string> ExtensoesImpressaoWindows = new(StringComparer.OrdinalIgnoreCase)
    {
        ".doc", ".docx", ".rtf", ".odt", ".xls", ".xlsx", ".ods", ".ppt", ".pptx", ".odp", ".tif", ".tiff",
    };

    public static bool ExtensaoDeImpressaoWindows(string extensao) => ExtensoesImpressaoWindows.Contains(extensao);

    public static bool Permitido(string caminho, out string? motivo) =>
        Validar(caminho, paraImpressao: false, out motivo);

    public static bool PermitidoParaImpressaoWindows(string caminho, out string? motivo) =>
        Validar(caminho, paraImpressao: true, out motivo);

    static bool Validar(string caminho, bool paraImpressao, out string? motivo)
    {
        motivo = null;
        if (string.IsNullOrWhiteSpace(caminho)) { motivo = "Nenhum arquivo informado."; return false; }

        // ':' só pode aparecer na unidade ("C:\"); depois dela indicaria fluxo alternativo (NTFS) ou nome inválido.
        var raiz = Path.GetPathRoot(caminho) ?? "";
        if (caminho.AsSpan(raiz.Length).Contains(':'))
        {
            motivo = "O nome do arquivo tem caracteres não permitidos. Use Mostrar no Explorador.";
            return false;
        }

        var ext = Path.GetExtension(caminho);
        if (!(paraImpressao ? ExtensaoDeImpressaoWindows(ext) : Extensoes.Contains(ext)))
        {
            var acao = paraImpressao ? "impresso pelo programa do Windows" : "aberto pelo editor";
            motivo = $"Este tipo de arquivo não é {acao} ({(ext.Length == 0 ? "sem extensão" : ext)}). Use Mostrar no Explorador.";
            return false;
        }

        try
        {
            FileAttributes atributos = File.GetAttributes(caminho);
            if ((atributos & FileAttributes.Directory) != 0)
            {
                motivo = "Pastas não são abertas pelo editor. Use Mostrar no Explorador.";
                return false;
            }
            if (Processos.EhLink(caminho))
            {
                motivo = "Links e atalhos não são abertos pelo editor. Use Mostrar no Explorador.";
                return false;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            motivo = "O arquivo não foi encontrado ou não pode ser lido.";
            return false;
        }
        return true;
    }
}
