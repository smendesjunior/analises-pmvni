using System.IO.Compression;
using System.Text.Json;
using Pmvni.Acompanhamento;
using Pmvni.Imoveis;

namespace Pmvni.App;

internal static class IndiceImoveisAlfresco
{
    internal static Dictionary<string, DadosImovelAlfresco> Ler(string raiz, IndiceAlfresco indice, CancellationToken token)
    {
        var resultado = new Dictionary<string, DadosImovelAlfresco>(StringComparer.OrdinalIgnoreCase);
        var pastaLocal = TextoPdfAlvara.PastaIndice;
        var complemento = ComplementoImovelAlfresco.Carregar(raiz);
        bool temCache = Directory.Exists(pastaLocal);
        var pendentes = new List<(string Caminho, string Chave, long Tamanho, long ModificadoUtc)>();
        foreach (var (caminho, marca) in indice.Arquivos)
        {
            token.ThrowIfCancellationRequested();
            var relativo = caminho.Replace('\\', '/');
            var chave = TextoPdfAlvara.NomeEntrada(relativo);
            var local = Path.Combine(pastaLocal, chave);
            var entrada = temCache && File.Exists(local) ? LerEntrada(() => File.OpenRead(local), relativo, marca) : null;
            if (entrada is not null) resultado[caminho] = complemento.Extrair(relativo, entrada.Texto);
            if (entrada is null || entrada.Incompleto) pendentes.Add((caminho, chave, marca.Tamanho, marca.ModificadoUtc));
        }
        var pacote = Path.Combine(raiz, "indice-texto-alfresco-v1.zip");
        if (pendentes.Count == 0 || !File.Exists(pacote)) return resultado;
        try
        {
            using var zip = ZipFile.OpenRead(pacote);
            foreach (var item in pendentes)
            {
                token.ThrowIfCancellationRequested();
                if (zip.GetEntry(item.Chave) is not { } json) continue;
                var entrada = LerEntrada(json.Open, item.Caminho.Replace('\\', '/'), (item.Tamanho, item.ModificadoUtc));
                if (entrada is not null && (!entrada.Incompleto || !resultado.ContainsKey(item.Caminho)))
                    resultado[item.Caminho] = complemento.Extrair(item.Caminho, entrada.Texto);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            RegistroErros.Gravar("alvaras.indiceCompartilhado", e);
        }
        return resultado;
    }

    static TextoPdfAlvara.Entrada? LerEntrada(Func<Stream> abrir, string relativo, (long Tamanho, long ModificadoUtc) marca)
    {
        try
        {
            using var fluxo = abrir();
            var entrada = JsonSerializer.Deserialize<TextoPdfAlvara.Entrada>(fluxo);
            return entrada?.Texto is { Length: > 0 } && string.Equals(entrada.Relativo, relativo, StringComparison.OrdinalIgnoreCase)
                && entrada.Tamanho == marca.Tamanho && entrada.ModificadoUtc == marca.ModificadoUtc ? entrada : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return null;
        }
    }
}
