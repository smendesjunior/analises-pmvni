using System.Text;
using MailKit;
using MimeKit.IO;
using MimeKit.IO.Filters;

namespace Pmvni.Correio.Transporte;

public sealed partial class CorreioMailKit
{
    internal const int LimitePrevia = 1536;

    // A seção vem da estrutura MIME que já acompanhou este UID. Não é uma string
    // fornecida pela interface, nem se mantém o grafo de BodyPart no cache.
    static OrigemPrevia? OrigemDoTexto(IMessageSummary m, Chave chave)
    {
        var parte = Permitida(m.TextBody) ? m.TextBody : Permitida(m.HtmlBody) ? m.HtmlBody : null;
        if (parte is null) return null;
        var secao = Secao(parte);
        if (secao != "TEXT" && (secao.Length is 0 or > 128 ||
            secao.Split('.').Any(s => s.Length == 0 || !s.All(char.IsAsciiDigit)))) return null;
        return new(chave, secao, parte.ContentTransferEncoding ?? "7bit", parte.ContentType.Charset, parte.IsHtml);

        static bool Permitida(BodyPartText? p) => p is { IsAttachment: false, Octets: > 0 } &&
            string.IsNullOrWhiteSpace(p.FileName) && (p.IsPlain || p.IsHtml);
    }

    internal static string NormalizarPrevia(string? original)
    {
        if (string.IsNullOrWhiteSpace(original)) return "";
        const int limite = 180;
        var saida = new StringBuilder(limite);
        bool espaco = false;
        foreach (var r in original.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(r) || Rune.IsControl(r)) { espaco = saida.Length > 0; continue; }
            // Remova controles direcionais que poderiam disfarçar a ordem das palavras.
            if (r.Value is 0xfeff or 0x200b or 0x200e or 0x200f or >= 0x202a and <= 0x202e or >= 0x2066 and <= 0x2069)
                continue;
            if (saida.Length + r.Utf16SequenceLength + (espaco ? 1 : 0) > limite) break;
            if (espaco) saida.Append(' ');
            espaco = false;
            if (r.IsBmp) saida.Append((char)r.Value);
            else saida.Append(r.ToString());
        }
        return saida.ToString().TrimEnd('\uFFFD');
    }

    sealed class LimiteDoTrecho : ITransferProgress
    {
        public static readonly LimiteDoTrecho Instancia = new();
        public void Report(long bytesTransferred) => Report(bytesTransferred, 0);
        public void Report(long bytesTransferred, long totalSize)
        {
            if (bytesTransferred > LimitePrevia || totalSize > LimitePrevia)
                throw new InvalidDataException("O servidor não respeitou o tamanho da prévia.");
        }
    }

    public Task<string> PreviaAsync(Resumo resumo, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var chave = resumo.Chave;
        ValidarChave(chave);
        if (resumo.Previa.Length > 0 || resumo.OrigemPrevia is not { } origem)
            return Task.FromResult(resumo.Previa);
        if (origem.Chave != chave) throw MensagemMudou();
        return NaFilaAsync(async (cliente, token) =>
        {
            var pasta = await AbrirAsync(cliente, chave, false, token).ConfigureAwait(false);
            using var trecho = await pasta.GetStreamAsync(Uid(chave), origem.Secao, 0L, LimitePrevia, token,
                LimiteDoTrecho.Instancia).ConfigureAwait(false);
            if (pasta.UidValidity != chave.UidValidity) throw MensagemMudou();
            LimiteDoTrecho.Instancia.Report(trecho.Length);
            using var bytes = new MemoryStream(LimitePrevia);
            using (var saida = new FilteredStream(bytes))
            {
                saida.Add(DecoderFilter.Create(origem.Transferencia));
                await trecho.CopyToAsync(saida, LimitePrevia, token).ConfigureAwait(false);
                await saida.FlushAsync(token).ConfigureAwait(false);
            }
            var texto = Codificacao(origem.Charset).GetString(bytes.GetBuffer(), 0, (int)bytes.Length).TrimEnd('\uFFFD');
            return NormalizarPrevia(origem.Html ? HtmlSeguro.Texto(texto) : texto);
        }, ct, leitura: true);
    }
}
