using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Revisao;

namespace Pmvni.App;

// Os primeiros campos também permitem ler pendências locais de versões anteriores.
internal sealed record DespachoPendente(string Url, string Hash, string Nome, DateOnly Data,
    string Emitente, bool Assinado, string? Processo, string Pasta, string? Peticao, string? Requerente,
    DestinoArquivoImap? Destino = null, bool Arquivado = false)
{
    const string Dominio = "recibo-despacho-v1:";

    // Apenas o destino da via, sem caminhos locais ou nomes de subpastas vizinhas.
    sealed record Via(string Url, string Hash, string Nome, DateOnly Data, string Emitente, bool Assinado, string[] Pasta);

    internal static DateOnly DataEmissao(JsonObject recibo)
    {
        var etapa = recibo["etapa"];
        var texto = etapa?["data_emissao"]?.GetValue<string>();
        // Recibos antigos só tinham a data da etapa. Uma edição registrada impede essa inferência.
        if (texto is null && recibo["campos_editados"] is JsonArray campos && !campos.Any(c => (string?)c == "cabecalho:data"))
            texto = etapa?["data"]?.GetValue<string>();
        return DateOnly.TryParseExact(texto, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dia)
            ? dia : throw new InvalidDataException("O recibo não identifica a data impressa. Confira o despacho antes de emitir o PDF.");
    }

    internal void CompletarRecibo(JsonObject recibo, byte[] chave)
    {
        var via = new Via(Url, Hash, Nome, Data, Emitente, Assinado, Destino!.Pasta);
        var dados = JsonSerializer.SerializeToNode(via)!;
        recibo["pdf"]!["registro_qr"] = new JsonObject
        {
            ["dados"] = dados,
            ["prova"] = AutenticidadeProjeto.Hmac(chave, Dominio + dados.ToJsonString())
        };
    }

    internal static DespachoPendente DoRecibo(JsonObject recibo, string url, string hash, byte[] chave)
    {
        var pdf = recibo["pdf"];
        var registro = pdf?["registro_qr"];
        if (registro?["dados"] is not JsonObject dados || (string?)registro["prova"] is not { Length: 64 } prova)
            throw new InvalidDataException("Este recibo não permite recuperar o registro nesta estação. Use o computador e o usuário da emissão original.");
        var esperada = AutenticidadeProjeto.Hmac(chave, Dominio + dados.ToJsonString());
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(prova), Encoding.UTF8.GetBytes(esperada))
            || dados.Deserialize<Via>() is not { Pasta.Length: 5 } via || via.Hash != hash || via.Url != url
            || (string?)pdf!["sha256"] != hash || (string?)pdf["arquivo"] != via.Nome
            || via.Data != DataEmissao(recibo) || via.Assinado != (pdf["assinatura_digital"] is JsonObject))
            throw new InvalidDataException("O PDF, o recibo e a chave de publicação não conferem. Selecione os originais da mesma emissão.");
        return new(via.Url, via.Hash, via.Nome, via.Data, via.Emitente, via.Assinado, null, "", null, null, new(via.Pasta, []));
    }

    // Guarde o registro protegido antes de publicar o PDF. A troca nunca trunca uma pendência anterior.
    internal void Gravar(string arquivo, Func<byte[], byte[]> proteger)
    {
        var bytes = proteger(JsonSerializer.SerializeToUtf8Bytes(this));
        Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
        var tmp = arquivo + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var fluxo = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            try
            {
                fluxo.Write(bytes);
                fluxo.Flush(true);
            }
            catch
            {
                fluxo.Dispose();
                File.Delete(tmp);
                throw;
            }
        }
        try { File.Move(tmp, arquivo, overwrite: true); }
        catch { File.Delete(tmp); throw; }
    }
}
