using System.Text;
using AngleSharp.Html.Parser;
using Pmvni.Correio.Composicao;

namespace Pmvni.Correio.Migracao;

internal static class AssinaturasAnteriores
{
    const int MaximoImagem = 2 * 1024 * 1024, MaximoArquivo = 8 * 1024 * 1024;
    internal sealed record Resultado(string Conteudo, bool Html, bool Incompleta = false);
    internal static string Estado(Identidade i) =>
        Conversas.ChaveLocal(i.Endereco, $"{i.AssinaturaHtml}\0{i.Assinatura}");

    static string? TipoImagem(string arquivo) => Path.GetExtension(arquivo).ToLowerInvariant() switch
    {
        ".gif" => "image/gif",
        ".jpeg" or ".jpg" => "image/jpeg",
        ".png" => "image/png",
        _ => null
    };

    static async Task<byte[]> LerAsync(Stream entrada, int maximo, CancellationToken ct)
    {
        if (!entrada.CanRead || entrada.CanSeek && entrada.Length - entrada.Position > maximo)
            throw new InvalidDataException("A assinatura excede o limite de tamanho permitido.");
        using var memoria = new MemoryStream();
        var bloco = new byte[32 * 1024];
        int n;
        while ((n = await entrada.ReadAsync(bloco, ct).ConfigureAwait(false)) > 0)
        {
            if (memoria.Length + n > maximo) throw new InvalidDataException("Assinatura muito grande.");
            memoria.Write(bloco, 0, n);
        }
        if (memoria.Length == 0) throw new InvalidDataException("O arquivo de assinatura está vazio.");
        return memoria.ToArray();
    }

    internal static async Task<Resultado> ArquivoAsync(string nome, Stream entrada,
        Func<string, string?>? localizarImagem, CancellationToken ct)
    {
        if (TipoImagem(nome) is { } tipo)
        {
            var imagem = await LerAsync(entrada, MaximoImagem, ct).ConfigureAwait(false);
            return new(AssinaturasDaIdentidade.PrepararHtml(
                $"<img alt=\"Assinatura\" src=\"data:{tipo};base64,{Convert.ToBase64String(imagem)}\">"), true);
        }
        var extensao = Path.GetExtension(nome).ToLowerInvariant();
        if (extensao is not (".txt" or ".htm" or ".html"))
            throw new InvalidDataException("Selecione assinatura TXT, HTM, HTML, PNG, JPG, JPEG ou GIF.");
        byte[] dados = await LerAsync(entrada, MaximoArquivo, ct).ConfigureAwait(false);
        string texto;
        try
        {
            using var leitor = new StreamReader(new MemoryStream(dados, false), new UTF8Encoding(false, true), true);
            texto = await leitor.ReadToEndAsync(ct).ConfigureAwait(false);
        }
        catch (DecoderFallbackException)
        {
            texto = (CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1).GetString(dados);
        }
        if (texto.Contains('\0')) throw new InvalidDataException("O arquivo de assinatura contém dados binários.");
        return await TextoAsync(texto, extensao != ".txt", localizarImagem, ct).ConfigureAwait(false);
    }

    internal static async Task<Resultado> TextoAsync(string texto, bool html,
        Func<string, string?>? localizarImagem, CancellationToken ct)
    {
        if (!html || texto.Length == 0) return new(texto, html);
        if (texto.Length > MaximoArquivo) throw new InvalidDataException("A assinatura excede 8 MiB.");
        bool incompleta = false;
        if (texto.Contains("<img", StringComparison.OrdinalIgnoreCase))
        {
            using var documento = new HtmlParser().ParseDocument(texto);
            int total = 0, quantidade = 0;
            foreach (var img in documento.QuerySelectorAll("img"))
            {
                ct.ThrowIfCancellationRequested();
                if (++quantidade > 8) throw new InvalidDataException("Há mais de oito imagens na assinatura.");
                string src = img.GetAttribute("src")?.Trim() ?? "";
                if (src.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
                var local = localizarImagem?.Invoke(src);
                if (local == null || TipoImagem(local) is not { } tipo || !File.Exists(local))
                {
                    incompleta = true;
                    continue;
                }
                await using var arquivo = File.OpenRead(local);
                var bytes = await LerAsync(arquivo, MaximoImagem, ct).ConfigureAwait(false);
                total += bytes.Length;
                if (total > MaximoImagem * 2) throw new InvalidDataException("As imagens da assinatura excedem 4 MiB.");
                img.SetAttribute("src", $"data:{tipo};base64,{Convert.ToBase64String(bytes)}");
            }
            texto = documento.Body?.InnerHtml ?? "";
        }
        return new(AssinaturasDaIdentidade.PrepararHtml(texto), true, incompleta);
    }
}

internal sealed partial class LeitorDePerfil
{
    string? LocalDaAssinatura(string valor, string? pasta = null)
    {
        if (string.IsNullOrWhiteSpace(valor) || valor.Any(char.IsControl) || valor.StartsWith(@"\\") ||
            valor.StartsWith("//")) return null;
        try
        {
            if (Uri.TryCreate(valor, UriKind.Absolute, out var uri))
            {
                if (!uri.IsFile || uri.IsUnc || uri.Host.Length != 0 || uri.Query.Length + uri.Fragment.Length > 0)
                    return null;
                valor = uri.LocalPath;
            }
            else if (pasta != null && !valor.StartsWith("[ProfD]", StringComparison.Ordinal))
            {
                valor = Uri.UnescapeDataString(valor);
                if (Path.IsPathRooted(valor) || valor.Contains(':')) return null;
                valor = Path.GetRelativePath(Raiz, Path.GetFullPath(valor, pasta));
            }
            return Relativo(valor);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    async Task<Identidade> AssinaturaAsync(string prefixo, string contaId, Identidade identidade,
        HashSet<string> problemas, CancellationToken ct)
    {
        string? motivo = null;
        string arquivo = "";
        AssinaturasAnteriores.Resultado? resultado = null;
        if (Ativa(prefixo + "attach_signature"))
        {
            string relativo = Valor(prefixo + "sig_file-rel");
            string absoluto = Valor(prefixo + "sig_file");
            arquivo = Path.GetFileName(relativo.Length > 0 ? relativo : absoluto);
            var caminho = LocalDaAssinatura(relativo);
            if ((caminho == null || !File.Exists(caminho)) && relativo.Contains('%') &&
                relativo.StartsWith("[ProfD]", StringComparison.Ordinal))
                caminho = LocalDaAssinatura(Uri.UnescapeDataString(relativo));
            if (caminho == null || !File.Exists(caminho)) caminho = LocalDaAssinatura(absoluto);
            if (caminho == null || !File.Exists(caminho))
                motivo = "Selecione o arquivo de assinatura que não está na cópia do perfil.";
            else
            {
                try
                {
                    await using var entrada = File.OpenRead(caminho);
                    resultado = await AssinaturasAnteriores.ArquivoAsync(caminho, entrada,
                        src => LocalDaAssinatura(src, Path.GetDirectoryName(caminho)), ct).ConfigureAwait(false);
                }
                catch (InvalidDataException) { motivo = "Confira o arquivo de assinatura antes de utilizá-lo."; }
            }
        }
        if (resultado == null)
        {
            string texto = prefs.GetValueOrDefault(prefixo + "htmlSigText", "");
            bool html = Ativa(prefixo + "htmlSigFormat");
            try
            {
                resultado = await AssinaturasAnteriores.TextoAsync(texto, html, src => LocalDaAssinatura(src, Raiz), ct)
                    .ConfigureAwait(false);
            }
            catch (InvalidDataException)
            {
                motivo = "Revise o HTML e as imagens da assinatura.";
                resultado = new("", html);
            }
        }
        var nova = identidade with { Assinatura = resultado.Conteudo, AssinaturaHtml = resultado.Html };
        if (resultado.Incompleta)
            motivo = "A assinatura usa imagens externas. Selecione uma versão com as imagens incorporadas.";
        if (motivo != null)
        {
            if (string.IsNullOrWhiteSpace(arquivo) || arquivo.Any(char.IsControl)) arquivo = "Assinatura";
            pendencias.Add(new(contaId, identidade.Endereco, arquivo, motivo) { EstadoOriginal = AssinaturasAnteriores.Estado(nova) });
            problemas.Add("Há assinatura para recuperação assistida. Confira os arquivos e as imagens da identidade.");
        }
        return nova;
    }
}
