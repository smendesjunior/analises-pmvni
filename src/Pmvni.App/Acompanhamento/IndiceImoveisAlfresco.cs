using System.IO.Compression;
using System.Text.Json;
using Pmvni.Acompanhamento;
using Pmvni.Imoveis;

namespace Pmvni.App;

internal static class IndiceImoveisAlfresco
{
    sealed record Banco(int Versao, Documento[] Documentos);
    sealed record Documento(string Relativo, long Tamanho, long ModificadoUtc, bool Incompleto,
        bool MarcaConferida, DadosImovelAlfresco Dados, string? Sha256 = null);

    static Dictionary<string, Documento> LerBanco(string raiz)
    {
        var resultado = new Dictionary<string, Documento>(StringComparer.OrdinalIgnoreCase);
        var caminho = Path.Combine(raiz, "BANCO DE DADOS JSON", "indice.json");
        try
        {
            if (!File.Exists(caminho)) return resultado;
            using var arquivo = File.OpenRead(caminho);
            if (JsonSerializer.Deserialize<Banco>(arquivo) is not { Versao: 1, Documentos: { } documentos })
                return resultado;
            foreach (var item in documentos)
            {
                if (item is { MarcaConferida: true, Incompleto: false, Relativo: { Length: > 0 }, Dados: { } dados } &&
                    dados.Enderecos is not null && dados.Inscricoes is not null &&
                    dados.Loteamentos is not null && dados.TerrenosCandidatos is not null)
                    resultado[item.Relativo.Replace('\\', '/')] = item;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            RegistroErros.Gravar("alvaras.bancoJson", e);
        }
        return resultado;
    }

    internal static Dictionary<string, DadosImovelAlfresco> Ler(string raiz, IndiceAlfresco indice, CancellationToken token)
    {
        var resultado = new Dictionary<string, DadosImovelAlfresco>(StringComparer.OrdinalIgnoreCase);
        var banco = LerBanco(raiz);
        var pastaLocal = TextoPdfAlvara.PastaIndice(raiz);
        var complemento = ComplementoImovelAlfresco.Carregar(raiz);
        bool temCache = Directory.Exists(pastaLocal);
        var pendentes = new List<(string Caminho, string Chave, long Tamanho, long ModificadoUtc)>();
        foreach (var (caminho, marca) in indice.Arquivos)
        {
            token.ThrowIfCancellationRequested();
            var relativo = caminho.Replace('\\', '/');
            var arquivo = Path.Combine(raiz, caminho);
            try
            {
                if (banco.TryGetValue(relativo, out var documento) && documento.Tamanho == marca.Tamanho &&
                    documento.ModificadoUtc == marca.ModificadoUtc && IdentidadePdfAlfresco.Confere(documento.Sha256, arquivo, token))
                {
                    resultado[caminho] = documento.Dados;
                    continue;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            var chave = TextoPdfAlvara.NomeEntrada(relativo);
            var local = Path.Combine(pastaLocal, chave);
            var entrada = temCache && File.Exists(local) ? LerEntrada(() => File.OpenRead(local), relativo, marca, arquivo, token) : null;
            if (entrada is not null) resultado[caminho] = complemento.Extrair(relativo, entrada.Texto);
            else pendentes.Add((caminho, chave, marca.Tamanho, marca.ModificadoUtc));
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
                var entrada = LerEntrada(json.Open, item.Caminho.Replace('\\', '/'), (item.Tamanho, item.ModificadoUtc),
                    Path.Combine(raiz, item.Caminho), token);
                if (entrada is not null)
                    resultado[item.Caminho] = complemento.Extrair(item.Caminho, entrada.Texto);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            RegistroErros.Gravar("alvaras.indiceCompartilhado", e);
        }
        return resultado;
    }

    static TextoPdfAlvara.Entrada? LerEntrada(Func<Stream> abrir, string relativo, (long Tamanho, long ModificadoUtc) marca,
        string arquivo, CancellationToken token)
    {
        try
        {
            using var fluxo = abrir();
            var entrada = JsonSerializer.Deserialize<TextoPdfAlvara.Entrada>(fluxo);
            return entrada is { Sha256.Length: 64 } && entrada.ValidaPara(relativo, marca.Tamanho, marca.ModificadoUtc,
                IdentidadePdfAlfresco.Conteudo(arquivo, token)) ? entrada : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return null;
        }
    }
}
