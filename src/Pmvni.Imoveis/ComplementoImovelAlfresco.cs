using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Pmvni.Imoveis;

/// <summary>Transcrição local conferida nas páginas manuscritas. Só substitui o OCR do documento e da versão que foram revisados.</summary>
public sealed class ComplementoImovelAlfresco
{
    public const string NomeArquivo = "vinculos-imoveis-alfresco-v1.json";
    sealed record Revisao(string Relativo, string Sha256Texto, string[] Enderecos, string[] Inscricoes, string[] Loteamentos, string[]? TerrenosCandidatos);
    readonly Dictionary<string, Revisao> revisoes = new(StringComparer.OrdinalIgnoreCase);

    public static ComplementoImovelAlfresco Carregar(string raizAcervo)
    {
        var resultado = new ComplementoImovelAlfresco();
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
            if (hash.Equals(item.Sha256Texto, StringComparison.OrdinalIgnoreCase))
                return new(item.Enderecos, item.Inscricoes) { Loteamentos = item.Loteamentos, TerrenosCandidatos = item.TerrenosCandidatos ?? [] };
        }
        return DadosImovelAlfresco.Extrair(texto);
    }
}
