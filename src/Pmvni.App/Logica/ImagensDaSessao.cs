using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Pmvni.Composicao;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Recortes e mapas novos precisam estar íntegros tanto na prévia como na recuperação do diário.</summary>
internal sealed class ImagensDaSessao(string raiz, string trabalho, IReadOnlyDictionary<string, byte[]> salvas, LimitesPacote? limites = null)
{
    readonly Dictionary<string, byte[]> novas = new(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, byte[]> Novas => novas;
    readonly LimitesPacote limitesPacote = limites ?? new();
    internal static readonly Regex Nome = new(@"[0-9a-f]{64}\.(?:png|jpg|webp|gif)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    string Pasta => Path.Combine(raiz, "recuperacao-imagens");

    string Chave(byte[] imagem)
    {
        ArgumentNullException.ThrowIfNull(imagem);
        if (imagem.LongLength > limitesPacote.PorEntrada) throw new InvalidOperationException("A imagem é grande demais para o relatório.");
        var ext = CaminhoImagem.ExtensaoPelaAssinatura(imagem) ?? throw new InvalidOperationException("O formato da imagem é inválido.");
        return "assets/" + Convert.ToHexStringLower(SHA256.HashData(imagem)) + "." + ext;
    }

    public string Adicionar(byte[] imagem)
    {
        var chave = Chave(imagem);
        if (salvas.ContainsKey(chave) || novas.ContainsKey(chave)) return chave;
        try
        {
            Directory.CreateDirectory(Pasta);
            var destino = ArquivoGerado.Caminho(Path.Combine(Pasta, Path.GetFileName(chave)));
            // A pasta é compartilhada por vários diários. Uma interrupção nunca trunca uma cópia anterior.
            var temporario = destino + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var f = new FileStream(temporario, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    f.Write(imagem);
                    f.Flush(true);
                }
                File.Move(temporario, destino, overwrite: true);
            }
            finally
            {
                try { File.Delete(temporario); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { System.Diagnostics.Debug.WriteLine(e); }
            }
            PrepararPrevia(chave, imagem);
            novas[chave] = imagem;
            return chave;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Não foi possível guardar a imagem para a prévia e a recuperação. " +
                "Confira o espaço disponível e o acesso à pasta de dados antes de tentar novamente.", e);
        }
    }

    void PrepararPrevia(string chave, byte[] imagem)
    {
        var destino = Path.Combine(trabalho, chave.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
        File.WriteAllBytes(ArquivoGerado.Caminho(destino), imagem);
    }

    public void Recuperar(Projeto projeto)
    {
        var imagens = (projeto.Figuras ?? []).Select(f => f.Imagem).Append(MapaDoRelatorio.Imagem(projeto))
            .OfType<string>().Where(i => !salvas.ContainsKey(i)).Distinct(StringComparer.Ordinal);
        var total = salvas.Values.Sum(b => b.LongLength);
        void Reservar(long bytes)
        {
            if (bytes > limitesPacote.PorEntrada || bytes > limitesPacote.Total - total)
                throw new InvalidOperationException("As imagens de recuperação excedem o limite do relatório. O original foi preservado.");
            total += bytes;
        }
        var conferidas = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        try
        {
            foreach (var chave in imagens)
            {
                if (novas.TryGetValue(chave, out var presente))
                {
                    Reservar(presente.LongLength);
                    continue;
                }
                var nome = Path.GetFileName(chave);
                if (chave != "assets/" + nome || !NomeValido(nome))
                    throw new InvalidOperationException("O diário contém um nome de imagem inválido.");
                using var arquivo = File.OpenRead(Path.Combine(Pasta, nome));
                Reservar(arquivo.Length);
                var bytes = GC.AllocateUninitializedArray<byte>(checked((int)arquivo.Length));
                arquivo.ReadExactly(bytes);
                if (Chave(bytes) != chave) throw new InvalidOperationException("Uma imagem de recuperação foi alterada ou está danificada.");
                conferidas.Add(chave, bytes);
            }
            foreach (var (chave, bytes) in conferidas) PrepararPrevia(chave, bytes);
            // Só disponibilize as imagens depois de preparar todas as prévias. Uma nova
            // tentativa após falha de disco precisa conferir novamente o lote inteiro.
            foreach (var (chave, bytes) in conferidas) novas[chave] = bytes;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Uma imagem do diário está ausente ou inacessível. O relatório original foi preservado.", e);
        }
    }

    internal static bool NomeValido(string nome) => Nome.Match(nome) is { Success: true } m && m.Length == nome.Length;
}
