using System.Buffers;
using MimeKit;
using MimeKit.Utils;

namespace Pmvni.Correio.Composicao;

/// <summary>
/// Uma cópia estável do arquivo escolhido, inclusive se o original for editado depois.
/// O cofre cria o temporário com acesso exclusivo e DeleteOnClose em pasta privada.
/// Cada gravação MIME usa um cursor próprio. Remover um anexo não interrompe uma gravação anterior.
/// </summary>
internal sealed class ArquivoDaMensagem : IDisposable
{
    readonly FileStream arquivo;
    readonly Lock trava = new();
    (string Nome, string Valor)[]? parametros;
    bool retirado;
    int leitores;

    ArquivoDaMensagem(FileStream arquivo, string nome, string tipo, string? cid)
    {
        this.arquivo = arquivo;
        Nome = NomeSeguro(nome);
        Tipo = tipo;
        Cid = cid;
        Tamanho = arquivo.Length;
    }

    internal string Nome { get; }
    internal string Tipo { get; }
    internal string? Cid { get; }
    internal long Tamanho { get; }
    internal bool Imagem => Tipo is "image/png" or "image/jpeg" or "image/gif" or "image/bmp" or "image/webp";
    internal long EstimativaMime => 4 * ((Tamanho + 2) / 3) + 2 * ((Tamanho + 56) / 57) + 320;

    internal static string NomeSeguro(string nome)
    {
        var restante = nome[(Math.Max(nome.LastIndexOf('/'), nome.LastIndexOf('\\')) + 1)..];
        var limpo = new string([.. restante.Where(c => !char.IsControl(c) &&
            c is not ('\u202a' or '\u202b' or '\u202c' or '\u202d' or '\u202e' or '\u2066' or '\u2067' or '\u2068' or '\u2069'))]);
        return string.IsNullOrWhiteSpace(limpo.Trim('.', ' ')) ? "anexo" : limpo;
    }

    internal static async Task<ArquivoDaMensagem> AbrirAsync(CofreCorreio cofre, string caminho, bool incorporar,
        long? limite, IProgress<double>? progresso, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var nome = Path.GetFileName(caminho);
        var tipo = MimeTypes.GetMimeType(nome);
        if (incorporar && tipo is not ("image/png" or "image/jpeg" or "image/gif" or "image/bmp" or "image/webp"))
            throw new AvisoComposicao("Escolha uma imagem PNG, JPEG, GIF, BMP ou WebP.");
        await using var origem = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (limite is { } maximo && origem.Length > maximo)
            throw new AvisoComposicao("O arquivo excede o limite da conta. Escolha um arquivo menor.");
        return await CopiarAsync(cofre, origem, nome, tipo, incorporar ? NovoCid() : null, progresso, ct).ConfigureAwait(false);
    }

    internal static string NovoCid() => MimeUtils.GenerateMessageId("editor.invalid");

    // O sanitizador e o editor sempre escrevem atributos normalizados com aspas duplas.
    // Não tratar um identificador curto como prefixo de outra imagem ou como texto avulso.
    internal static bool Referido(string? html, string? cid) =>
        cid != null && html?.Contains("src=\"cid:" + System.Net.WebUtility.HtmlEncode(cid) + "\"",
            StringComparison.OrdinalIgnoreCase) == true;

    internal static Task<ArquivoDaMensagem> CopiarAsync(CofreCorreio cofre, Stream origem, string nome, string tipo,
        string? cid, IProgress<double>? progresso, CancellationToken ct) =>
        CriarAsync(cofre, nome, tipo, cid, async (destino, token) =>
        {
            var buffer = ArrayPool<byte>.Shared.Rent(65536);
            try
            {
                long total = origem.CanSeek ? origem.Length - origem.Position : 0;
                long copiado = 0;
                var ultima = Environment.TickCount64;
                while (true)
                {
                    int n = await origem.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false);
                    if (n == 0) break;
                    await destino.WriteAsync(buffer.AsMemory(0, n), token).ConfigureAwait(false);
                    copiado += n;
                    if (total > 0 && Environment.TickCount64 - ultima >= 80)
                    {
                        progresso?.Report((double)copiado / total);
                        ultima = Environment.TickCount64;
                    }
                }
                if (total > 0 && copiado != total) throw new IOException("O arquivo mudou durante a leitura.");
                progresso?.Report(1);
            }
            finally { ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
        }, ct);

    internal static async Task<ArquivoDaMensagem?> DoMimeAsync(CofreCorreio cofre, MimeEntity parte,
        CancellationToken ct, string html = "")
    {
        if (parte is MessagePart { Message: { } aninhada })
            return await CriarAsync(cofre, parte.ContentDisposition?.FileName ?? "mensagem.eml", "message/rfc822",
                null, (destino, token) => aninhada.WriteToAsync(destino, token), ct).ConfigureAwait(false);
        if (parte is not MimePart item || item.Content is null ||
            (item is TextPart { IsAttachment: false } texto && (texto.IsPlain || texto.IsHtml) &&
             string.IsNullOrEmpty(item.FileName))) return null;
        var nome = item.FileName ?? (item.ContentType.MimeType == "text/calendar" ? "convite.ics" : "anexo");
        // Alguns clientes atribuem Content-ID a todos os arquivos. Sem uma referência no corpo
        // é um anexo comum, inclusive no caso de convites text/calendar.
        var cid = item.ContentId;
        bool embutir = !item.IsAttachment && Referido(html, cid);
        var resultado = await CriarAsync(cofre, nome, item.ContentType.MimeType.ToLowerInvariant(), embutir ? cid : null,
            (destino, token) => item.Content.DecodeToAsync(destino, token), ct).ConfigureAwait(false);
        resultado.parametros = [.. item.ContentType.Parameters
            .Where(p => !p.Name.Equals("name", StringComparison.OrdinalIgnoreCase))
            .Select(p => (p.Name, p.Value))];
        return resultado;
    }

    static async Task<ArquivoDaMensagem> CriarAsync(CofreCorreio cofre, string nome, string tipo, string? cid,
        Func<Stream, CancellationToken, Task> escrever, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var temporario = cofre.Temporario();
        try
        {
            await escrever(temporario, ct).ConfigureAwait(false);
            await temporario.FlushAsync(ct).ConfigureAwait(false);
            return new(temporario, nome, tipo, cid);
        }
        catch { await temporario.DisposeAsync().ConfigureAwait(false); throw; }
    }

    internal Stream AbrirLeitura()
    {
        lock (trava)
        {
            ObjectDisposedException.ThrowIf(retirado, this);
            leitores++;
            return new Leitura(this);
        }
    }

    internal MimePart CriarParte(bool embutir)
    {
        var tipo = ContentType.TryParse(Tipo, out var tipoValido) ? tipoValido : new ContentType("application", "octet-stream");
        if (parametros != null)
            foreach (var (nome, valor) in parametros) tipo.Parameters[nome] = valor;
        return new MimePart(tipo)
        {
            ContentDisposition = new ContentDisposition(embutir ? ContentDisposition.Inline : ContentDisposition.Attachment),
            FileName = Nome,
            ContentId = embutir ? Cid : null,
            ContentTransferEncoding = ContentEncoding.Base64,
            Content = new MimeContent(AbrirLeitura(), ContentEncoding.Unspecified)
        };
    }

    public void Dispose()
    {
        lock (trava)
        {
            if (retirado) return;
            retirado = true;
            if (leitores == 0) arquivo.Dispose();
        }
    }

    sealed class Leitura(ArquivoDaMensagem dono) : Stream
    {
        long posicao;
        bool encerrada;
        public override bool CanRead => !encerrada;
        public override bool CanSeek => !encerrada;
        public override bool CanWrite => false;
        public override long Length => dono.Tamanho;
        public override long Position
        {
            get => posicao;
            set { ArgumentOutOfRangeException.ThrowIfNegative(value); posicao = value; }
        }

        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => checked(posicao + offset),
            SeekOrigin.End => checked(Length + offset),
            _ => throw new ArgumentOutOfRangeException(nameof(origin))
        };

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(encerrada, this);
            int n = RandomAccess.Read(dono.arquivo.SafeFileHandle, buffer, posicao);
            posicao += n;
            return n;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(encerrada, this);
            int n = await RandomAccess.ReadAsync(dono.arquivo.SafeFileHandle, buffer, posicao, cancellationToken).ConfigureAwait(false);
            posicao += n;
            return n;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                lock (dono.trava)
                {
                    if (encerrada) return;
                    encerrada = true;
                    if (--dono.leitores == 0 && dono.retirado) dono.arquivo.Dispose();
                }
            base.Dispose(disposing);
        }
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
