using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Pmvni.Imoveis;

/// <summary>Transcrição local conferida nas páginas manuscritas. Só substitui o OCR do documento e da versão que foram revisados.</summary>
public sealed class ComplementoImovelAlfresco
{
    public const string NomeArquivo = "vinculos-imoveis-alfresco-v1.json";
    readonly string raizAcervo;
    ComplementoImovelAlfresco(string raizAcervo) => this.raizAcervo = raizAcervo;

    sealed record Revisao(string Relativo, string Sha256Texto, string[] Enderecos, string[] Inscricoes, string[] Loteamentos, string[]? TerrenosCandidatos, string? Sha256Pdf);
    readonly Dictionary<string, Revisao> revisoes = new(StringComparer.OrdinalIgnoreCase);

    public static ComplementoImovelAlfresco Carregar(string raizAcervo)
    {
        var resultado = new ComplementoImovelAlfresco(raizAcervo);
        var caminho = Path.Combine(raizAcervo, NomeArquivo);
        try
        {
            if (File.Exists(caminho))
            {
                using var arquivo = File.OpenRead(caminho);
                foreach (var item in JsonSerializer.Deserialize<Revisao[]>(arquivo) ?? [])
                    if (!string.IsNullOrWhiteSpace(item?.Relativo) && item.Sha256Texto is { Length: 64 } &&
                        item.Enderecos is not null && item.Inscricoes is not null && item.Loteamentos is not null &&
                        !item.Enderecos.Concat(item.Inscricoes).Concat(item.Loteamentos).Concat(item.TerrenosCandidatos ?? []).Any(string.IsNullOrWhiteSpace))
                        resultado.revisoes[item.Relativo.Replace('\\', '/')] = item;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Trace.TraceWarning("Complemento do Alfresco indisponível: {0}", ex.GetType().Name);
        }
        return resultado;
    }

    public DadosImovelAlfresco Extrair(string relativo, string texto)
    {
        if (revisoes.TryGetValue(relativo.Replace('\\', '/'), out var item))
        {
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(texto.Replace("\r\n", "\n"))));
            if (hash.Equals(item.Sha256Texto, StringComparison.OrdinalIgnoreCase) || MesmoPdf(item))
                return new(item.Enderecos, item.Inscricoes) { Loteamentos = item.Loteamentos, TerrenosCandidatos = item.TerrenosCandidatos ?? [] };
        }
        return DadosImovelAlfresco.Extrair(texto);
    }

    bool MesmoPdf(Revisao item)
    {
        if (item.Sha256Pdf is not { Length: 64 } || Path.IsPathRooted(item.Relativo) ||
            item.Relativo.Replace('\\', '/').Split('/').Any(p => p is ".." or "." or "")) return false;
        try
        {
            using var pdf = File.OpenRead(Path.Combine(raizAcervo, item.Relativo));
            return Convert.ToHexString(SHA256.HashData(pdf)).Equals(item.Sha256Pdf, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
