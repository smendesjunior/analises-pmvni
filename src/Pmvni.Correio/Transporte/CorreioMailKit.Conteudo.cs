using System.Text;
using MailKit;
using MimeKit.IO;
using MimeKit.IO.Filters;

namespace Pmvni.Correio.Transporte;

public sealed partial class CorreioMailKit
{
    internal const int Bloco = 256 * 1024;
    internal const int LimiteParte = 2 * 1024 * 1024;
    internal const int LimiteCabecalho = 128 * 1024;

    static async Task<bool> CopiarSecaoAsync(IMailFolder pasta, Chave chave, string secao,
        Stream destino, long? esperado, int? limite, CancellationToken ct)
    {
        // GetStreamAsync de uma parte inteira a materializaria no heap do MailKit.
        // BODY.PEEK[parte]<offset.count> limita o trabalho por comando sem marcar a mensagem como lida.
        long posicao = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (pasta.UidValidity != chave.UidValidity) throw MensagemMudou();
            var quantidade = limite is { } maximo ? Math.Min(Bloco, maximo - posicao) : Bloco;
            if (quantidade < 1) return esperado is null || posicao < esperado;
            using var trecho = await pasta.GetStreamAsync(Uid(chave), secao, posicao, quantidade, ct).ConfigureAwait(false);
            if (pasta.UidValidity != chave.UidValidity) throw MensagemMudou();
            if (trecho.Length > quantidade)
                throw new InvalidDataException("O servidor ignorou o limite de transferência da mensagem.");
            await trecho.CopyToAsync(destino, 64 * 1024, ct).ConfigureAwait(false);
            posicao += trecho.Length;
            if (trecho.Length < quantidade || posicao == esperado) break;
        }
        if (esperado is { } bytes && posicao != bytes &&
            !await IncluiuCabecalhoAsync(pasta, chave, secao, posicao, bytes, ct).ConfigureAwait(false))
        {
            if (limite is not null) return true;
            throw new InvalidDataException("O servidor não entregou todos os bytes previstos. A cópia não foi concluída.");
        }
        return false;
    }

    // Alguns servidores somam a seção MIME à contagem de BODYSTRUCTURE. A exceção só é
    // aplicável a partes numeradas, quando não há mais dados e o desvio confere exatamente
    // com o cabeçalho inteiro. Nunca aceitar essa hipótese para a íntegra RFC822.
    static async Task<bool> IncluiuCabecalhoAsync(IMailFolder pasta, Chave chave, string secao, long lidos,
        long esperado, CancellationToken ct)
    {
        long diferenca = esperado - lidos;
        if (diferenca is < 4 or > LimiteCabecalho || secao.Length == 0 || !char.IsAsciiDigit(secao[0]) ||
            secao.Any(c => !char.IsAsciiDigit(c) && c != '.')) return false;
        if (pasta.UidValidity != chave.UidValidity) throw MensagemMudou();
        using var fim = await pasta.GetStreamAsync(Uid(chave), secao, lidos, 1, ct).ConfigureAwait(false);
        if (fim.Length != 0 || pasta.UidValidity != chave.UidValidity) return false;
        using var mime = await pasta.GetStreamAsync(Uid(chave), secao + ".MIME", 0, diferenca + 1, ct)
            .ConfigureAwait(false);
        if (mime.Length != diferenca || pasta.UidValidity != chave.UidValidity) return false;
        mime.Position = mime.Length - 4;
        var terminador = new byte[4];
        await mime.ReadExactlyAsync(terminador, ct).ConfigureAwait(false);
        return terminador.AsSpan().SequenceEqual("\r\n\r\n"u8);
    }

    static async Task<bool> DecodificarAsync(IMailFolder pasta, Chave chave, BodyPartBasic parte,
        Stream destino, int? limite, CancellationToken ct)
    {
        // Um único decodificador preserva quartetos Base64 e escapes atravessando o limite dos blocos.
        // FilteredStream não fecha o fluxo do chamador.
        using var saida = new FilteredStream(destino);
        saida.Add(DecoderFilter.Create(parte.ContentTransferEncoding ?? "7bit"));
        var truncado = await CopiarSecaoAsync(pasta, chave, Secao(parte), saida, parte.Octets, limite, ct)
            .ConfigureAwait(false);
        await saida.FlushAsync(ct).ConfigureAwait(false);
        return truncado;
    }

    internal static Encoding Codificacao(string? nome)
    {
        if (string.IsNullOrWhiteSpace(nome)) return Encoding.UTF8;
        try { return Encoding.GetEncoding(nome); }
        catch (ArgumentException) { return CodePagesEncodingProvider.Instance.GetEncoding(nome) ?? Encoding.UTF8; }
    }

    static async Task<(string? Texto, bool Truncado)> LerTextoAsync(IMailFolder pasta, Chave chave,
        BodyPartText? parte, CancellationToken ct)
    {
        if (parte is null || parte.IsAttachment) return (null, false);
        using var bytes = new MemoryStream((int)Math.Min(64 * 1024, parte.Octets));
        var truncado = await DecodificarAsync(pasta, chave, parte, bytes, LimiteParte, ct).ConfigureAwait(false);
        var codificacao = Codificacao(parte.ContentType.Charset);
        return (codificacao.GetString(bytes.GetBuffer(), 0, (int)bytes.Length), truncado);
    }

    public Task<CorpoMensagem> CorpoAsync(Chave chave, CancellationToken ct)
    {
        ValidarChave(chave);
        return NaFilaAsync(async (cliente, token) =>
        {
            var pasta = await AbrirAsync(cliente, chave, false, token).ConfigureAwait(false);
            var mensagem = await ObterAsync(cliente, pasta, chave, token).ConfigureAwait(false);
            using var topo = new MemoryStream();
            var truncado = await CopiarSecaoAsync(pasta, chave, "HEADER", topo, null, LimiteCabecalho, token)
                .ConfigureAwait(false);
            var cabecalhos = Encoding.UTF8.GetString(topo.GetBuffer(), 0, (int)topo.Length);
            var simples = await LerTextoAsync(pasta, chave, mensagem.TextBody, token).ConfigureAwait(false);
            var html = await LerTextoAsync(pasta, chave, mensagem.HtmlBody, token).ConfigureAwait(false);
            // Html permanece dado não confiável. O leitor usa a lista de permissões ao renderizá-lo.
            var texto = CorpoMensagem.ExtrairTexto(simples.Texto, html.Texto);
            return new CorpoMensagem(texto, html.Texto, cabecalhos, truncado || simples.Truncado || html.Truncado);
        }, ct, leitura: true);
    }

    public Task SalvarAnexoAsync(Chave chave, string parte, Stream destino, CancellationToken ct) =>
        TransferirAnexoAsync(chave, parte, destino, null, ct);

    public Task<bool> ObterParaMiniaturaAsync(Chave chave, string parte, Stream destino, CancellationToken ct) =>
        TransferirAnexoAsync(chave, parte, destino, ICorreioRemoto.LimiteMiniatura, ct);

    Task<bool> TransferirAnexoAsync(Chave chave, string parte, Stream destino, int? limite, CancellationToken ct)
    {
        ValidarChave(chave);
        if (!destino.CanWrite) throw new ArgumentException("O destino do anexo precisa permitir gravação.");
        return NaFilaAsync(async (cliente, token) =>
        {
            var pasta = await AbrirAsync(cliente, chave, false, token).ConfigureAwait(false);
            var mensagem = await ObterAsync(cliente, pasta, chave, token).ConfigureAwait(false);
            // Nunca concatenar o argumento recebido da interface em um comando IMAP.
            var anexo = PartesDeArquivo(mensagem).SingleOrDefault(a => Secao(a) == parte)
                ?? throw new InvalidOperationException("O anexo não existe nesta mensagem. Atualize a lista.");
            if (limite is { } maximo && (anexo.Octets == 0 || anexo.Octets > maximo)) return false;
            return !await DecodificarAsync(pasta, chave, anexo, destino, limite, token).ConfigureAwait(false);
        }, ct, transferencia: true);
    }

    public Task OriginalAsync(Chave chave, Stream destino, CancellationToken ct)
    {
        ValidarChave(chave);
        if (!destino.CanWrite) throw new ArgumentException("O destino do original precisa permitir gravação.");
        return NaFilaAsync(async (cliente, token) =>
        {
            var pasta = await AbrirAsync(cliente, chave, false, token).ConfigureAwait(false);
            var mensagem = await ObterAsync(cliente, pasta, chave, token).ConfigureAwait(false);
            return await CopiarSecaoAsync(pasta, chave, "", destino, mensagem.Size, null, token).ConfigureAwait(false);
        }, ct, transferencia: true);
    }
}
