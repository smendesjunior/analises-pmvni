using System.Security.Cryptography;
using System.Text.Json;

namespace Pmvni.Composicao.Web;

/// <summary>O consentimento acompanha o destino e os conteúdos observados, inclusive a ausência de cada arquivo.</summary>
public sealed record VersaoExportacao(string Destino, string? Pdf, string? Recibo)
{
    public bool Existe => Pdf is not null || Recibo is not null;
    public Task<bool> AutorizarAsync(bool mudou, Func<Task<bool>> confirmar) =>
        Existe || mudou ? confirmar() : Task.FromResult(true);
    internal string CaminhoRecibo => ArquivoGerado.Caminho(Exportador.CaminhoReciboDe(Destino));
    internal string Diario => CaminhoRecibo + ".PUBLICACAO";
    internal FileStream Travar() => new(CaminhoRecibo + ".LOCK", FileMode.OpenOrCreate,
        FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);

    public static VersaoExportacao Ler(string caminho)
    {
        var alvo = new VersaoExportacao(ArquivoGerado.Caminho(Path.GetFullPath(caminho)), null, null);
        if (!Directory.Exists(Path.GetDirectoryName(alvo.Destino))) return alvo;
        using var trava = alvo.Travar();
        PublicacaoPdf.Recuperar(alvo);
        return alvo.Atual();
    }

    internal VersaoExportacao Atual() => this with { Pdf = Hash(Destino), Recibo = Hash(CaminhoRecibo) };

    internal static string? Hash(string caminho)
    {
        try
        {
            if (new FileInfo(caminho).LinkTarget is not null)
                throw new IOException($"Confira o vínculo de {Path.GetFileName(caminho)} antes de exportar.");
            using var arquivo = File.OpenRead(caminho);
            return Convert.ToHexStringLower(SHA256.HashData(arquivo));
        }
        catch (FileNotFoundException) { return null; }
    }
}

public sealed class DestinoExportacaoAlteradoException() : IOException(
    "O PDF ou o recibo mudou durante a exportação. Confira a versão atual antes de confirmar novamente.");

internal enum EtapaExportacao { Preparada, Pdf, Confirmada, Revertida }

/// <summary>A troca de dois arquivos não é atômica. O diário fica ao lado deles até a confirmação
/// e a limpeza. Só caminhos derivados do destino são aceitos durante a recuperação.</summary>
internal static class PublicacaoPdf
{
    sealed record Diario(Guid Id, EtapaExportacao Etapa, VersaoExportacao Antes, string Pdf, string Recibo)
    {
        public Item Documento => new(Antes.Destino, Id, Antes.Pdf, Pdf);
        public Item Comprovante => new(Antes.CaminhoRecibo, Id, Antes.Recibo, Recibo);

        public void Registrar()
        {
            var tmp = Antes.Diario + "." + Guid.NewGuid().ToString("N") + ".TMP";
            try
            {
                Escrever(tmp, JsonSerializer.SerializeToUtf8Bytes(this, new JsonSerializerOptions { IgnoreReadOnlyProperties = true }));
                File.Move(tmp, Antes.Diario, overwrite: Etapa != EtapaExportacao.Preparada);
            }
            catch
            {
                try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                throw;
            }
        }

        public void Encerrar()
        {
            // Mantenha o par aberto durante toda a limpeza. Uma emissão confirmada não
            // autoriza excluir as vias anteriores se a pasta mudou desde a confirmação.
            using var pdf = Etapa == EtapaExportacao.Confirmada ? File.OpenRead(Antes.Destino) : null;
            using var recibo = Etapa == EtapaExportacao.Confirmada ? File.OpenRead(Antes.CaminhoRecibo) : null;
            if (pdf is not null && recibo is not null && (Convert.ToHexStringLower(SHA256.HashData(pdf)) != Pdf ||
                Convert.ToHexStringLower(SHA256.HashData(recibo)) != Recibo))
                throw new IOException($"O PDF ou o recibo mudou após a confirmação. As cópias anteriores foram mantidas. Confira {Antes.Diario} antes de repetir.");
            if (Etapa is EtapaExportacao.Preparada or EtapaExportacao.Pdf)
            {
                Comprovante.Restaurar();
                Documento.Restaurar();
                (this with { Etapa = EtapaExportacao.Revertida }).Registrar();
            }
            Documento.Limpar();
            Comprovante.Limpar();
            File.Delete(Antes.Diario);
        }
    }

    sealed record Item(string Caminho, Guid Id, string? Antes, string Depois)
    {
        public string Temporario => Caminho + "." + Id.ToString("N") + ".TMP";
        string Copia => Caminho + "." + Id.ToString("N") + ".BAK";

        public void Publicar()
        {
            if (VersaoExportacao.Hash(Caminho) != Antes) throw new DestinoExportacaoAlteradoException();
            if (Antes is not null)
            {
                File.Move(Caminho, Copia);
                // Uma troca externa na última janela de tempo não pode ser apagada por nós.
                if (VersaoExportacao.Hash(Copia) != Antes)
                {
                    File.Move(Copia, Caminho);
                    throw new DestinoExportacaoAlteradoException();
                }
            }
            try { File.Move(Temporario, Caminho); }
            catch (IOException) when (File.Exists(Caminho)) { throw new DestinoExportacaoAlteradoException(); }
        }

        public void Restaurar()
        {
            var copia = VersaoExportacao.Hash(Copia);
            if (copia is null && (Antes is not null || VersaoExportacao.Hash(Temporario) is not null)) return;
            var atual = VersaoExportacao.Hash(Caminho);
            if (copia != Antes || atual != Antes && atual is not null && atual != Depois)
                throw new IOException($"O arquivo {Caminho} mudou. Preserve a versão externa em outro local e repita a exportação para recuperar a anterior.");
            if (atual == Antes) return;
            if (atual is not null)
            {
                File.Move(Caminho, Temporario);
                if (VersaoExportacao.Hash(Temporario) != Depois)
                {
                    File.Move(Temporario, Caminho);
                    throw new DestinoExportacaoAlteradoException();
                }
            }
            if (copia is not null) File.Move(Copia, Caminho);
        }

        public void Limpar()
        {
            if (VersaoExportacao.Hash(Copia) is { } copia && copia == Antes) File.Delete(Copia);
            if (VersaoExportacao.Hash(Temporario) == Depois) File.Delete(Temporario);
            if (File.Exists(Copia) || File.Exists(Temporario))
                throw new IOException($"Confira a cópia de segurança de {Path.GetFileName(Caminho)}.");
        }
    }

    static void Escrever(string caminho, byte[] bytes)
    {
        using var arquivo = new FileStream(caminho, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        arquivo.Write(bytes);
        arquivo.Flush(true);
    }

    internal static void Recuperar(VersaoExportacao alvo)
    {
        static bool Hash(string? texto) => texto is { Length: 64 } && texto.All(char.IsAsciiHexDigitLower);
        var info = new FileInfo(alvo.Diario);
        if (!info.Exists) return;
        if (info.LinkTarget is not null || info.Length > 512 * 1024) throw new InvalidDataException("Diário de exportação inválido.");
        Diario? diario;
        try { diario = JsonSerializer.Deserialize<Diario>(File.ReadAllBytes(alvo.Diario)); }
        catch (JsonException erro) { throw new InvalidDataException($"Confira o diário de exportação {alvo.Diario}.", erro); }
        if (diario is null || diario.Antes?.Destino != alvo.Destino || diario.Id == Guid.Empty ||
            !Enum.IsDefined(diario.Etapa) || !Hash(diario.Pdf) || !Hash(diario.Recibo) ||
            diario.Antes.Pdf != null && !Hash(diario.Antes.Pdf) || diario.Antes.Recibo != null && !Hash(diario.Antes.Recibo))
            throw new InvalidDataException($"Confira o diário de exportação {alvo.Diario}.");
        diario.Encerrar();
    }

    internal static string? Gravar(VersaoExportacao alvo, byte[] pdf, byte[] recibo, Action<EtapaExportacao>? aoRegistrar = null)
    {
        using var trava = alvo.Travar();
        Recuperar(alvo);
        if (alvo.Atual() != alvo) throw new DestinoExportacaoAlteradoException();
        var diario = new Diario(Guid.NewGuid(), EtapaExportacao.Preparada, alvo,
            Convert.ToHexStringLower(SHA256.HashData(pdf)), Convert.ToHexStringLower(SHA256.HashData(recibo)));
        using var json = JsonDocument.Parse(recibo);
        if (json.RootElement.GetProperty("sha256_pdf").GetString() != diario.Pdf)
            throw new InvalidDataException("O recibo não corresponde ao PDF.");
        try
        {
            Escrever(diario.Documento.Temporario, pdf);
            Escrever(diario.Comprovante.Temporario, recibo);
            diario.Registrar();
            aoRegistrar?.Invoke(diario.Etapa);
            diario.Documento.Publicar();
            diario = diario with { Etapa = EtapaExportacao.Pdf };
            diario.Registrar();
            aoRegistrar?.Invoke(diario.Etapa);
            diario.Comprovante.Publicar();
            using var documento = File.OpenRead(alvo.Destino);
            using var comprovante = File.OpenRead(alvo.CaminhoRecibo);
            if (alvo.Atual() != new VersaoExportacao(alvo.Destino, diario.Pdf, diario.Recibo))
                throw new DestinoExportacaoAlteradoException();
            diario = diario with { Etapa = EtapaExportacao.Confirmada };
            diario.Registrar();
        }
        catch
        {
            if (File.Exists(alvo.Diario)) Recuperar(alvo);
            else
            {
                diario.Documento.Limpar();
                diario.Comprovante.Limpar();
            }
            throw;
        }
        try
        {
            aoRegistrar?.Invoke(diario.Etapa);
            diario.Encerrar();
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "PDF e recibo confirmados. A limpeza das cópias ficou pendente. " + e.Message;
        }
    }
}
