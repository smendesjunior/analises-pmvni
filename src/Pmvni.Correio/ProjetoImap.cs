using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MimeKit;
using Pmvni.Revisao;

namespace Pmvni.Correio;

/// <summary>Uma via do arquivo privado. O UID só identifica a mensagem na mesma validade da pasta.</summary>
public sealed record ProjetoImap(string Id, string Nome, int Assinaturas, string Hash, string PrimeiroHash,
    uint Uid, uint Validade, long Tamanho, DateTimeOffset Data);

internal static class MensagemProjetoImap
{
    internal const string Conta = "aprovacao.projetos@vendanova.es.gov.br";
    internal const string Pasta = "Projetos aprovados";
    internal const string Projeto = "X-PMVNI-Projeto";
    const string Hash = "X-PMVNI-Hash", Primeiro = "X-PMVNI-Primeiro-Hash", Assinaturas = "X-PMVNI-Assinaturas",
        Nome = "X-PMVNI-Nome", Tamanho = "X-PMVNI-Tamanho";
    static readonly string[] Obrigatorios = [Projeto, Hash, Primeiro, Assinaturas, Nome, Tamanho, "Message-Id"];
    static readonly string[] Entrega = ["Received", "Return-Path", "To", "Cc", "Bcc"];
    internal static readonly string[] Campos = [.. Obrigatorios, .. Entrega];
    const string Dominio = "@projetos.pmvni.invalid";
    static readonly UTF8Encoding Utf8 = new(false, true);

    static bool Valido(ProjetoImap item) =>
        RegistroProjeto.UsaImap(item.Id) &&
        Regex.IsMatch(item.Hash, @"\A[a-f0-9]{64}\z") && Regex.IsMatch(item.PrimeiroHash, @"\A[a-f0-9]{64}\z") &&
        item.Assinaturas is 1 or 2 && (item.Assinaturas == 1) == (item.Hash == item.PrimeiroHash) &&
        item.Tamanho > 0 && item.Tamanho <= Array.MaxLength &&
        item.Nome.Length is > 4 and <= 255 && item.Nome.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) &&
        !Regex.IsMatch(item.Nome, @"[<>:""/\\|?*\p{Cc}\p{Cf}]");

    internal static void ConferirPdf(ProjetoImap item, byte[] pdf)
    {
        if (pdf.LongLength != item.Tamanho || !pdf.AsSpan().StartsWith("%PDF-"u8) ||
            Convert.ToHexStringLower(SHA256.HashData(pdf)) != item.Hash)
            throw new InvalidDataException("O anexo não corresponde à via do projeto aprovado.");
    }

    internal static ProjetoImap Preparar(ViaConferida via, string nome, byte[] pdf)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nome);
        if (!nome.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) nome += ".pdf";
        var item = new ProjetoImap(via.Id, nome, via.Assinaturas, via.Hash, via.PrimeiroHash,
            0, 0, pdf.LongLength, DateTimeOffset.Now);
        if (!Valido(item)) throw new InvalidDataException("Confira o nome do PDF e os dados da aprovação.");
        ConferirPdf(item, pdf);
        return item;
    }

    // A mensagem existe somente para APPEND na pasta da própria conta. Não tem destinatários.
    internal static MimeMessage Criar(ProjetoImap item, byte[] pdf)
    {
        var mensagem = new MimeMessage
        {
            Date = item.Data,
            MessageId = item.Hash + Dominio,
            Subject = item.Assinaturas == 1 ? "Projeto aprovado · primeira via" : "Projeto aprovado · via coassinada",
            Body = new Multipart("mixed")
            {
                new TextPart("plain") { Text = "Cópia de arquivo do Editor de Relatórios PMVNI." },
                new MimePart("application", "pdf")
                {
                    Content = new MimeContent(new MemoryStream(pdf, writable: false)),
                    ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
                    ContentTransferEncoding = ContentEncoding.Base64,
                    FileName = item.Nome
                }
            }
        };
        mensagem.From.Add(new MailboxAddress("Projetos aprovados", Conta));
        mensagem.Headers.Add(Projeto, item.Id);
        mensagem.Headers.Add(Hash, item.Hash);
        mensagem.Headers.Add(Primeiro, item.PrimeiroHash);
        mensagem.Headers.Add(Assinaturas, item.Assinaturas.ToString(CultureInfo.InvariantCulture));
        mensagem.Headers.Add(Nome, Convert.ToBase64String(Utf8.GetBytes(item.Nome)));
        mensagem.Headers.Add(Tamanho, item.Tamanho.ToString(CultureInfo.InvariantCulture));
        return mensagem;
    }

    internal static ProjetoImap? Ler(HeaderList cabecalhos, uint uid, uint validade, DateTimeOffset data)
    {
        if (uid == 0 || validade == 0 || Entrega.Any(cabecalhos.Contains) ||
            Obrigatorios.Any(c => cabecalhos.Count(h =>
            h.Field.Equals(c, StringComparison.OrdinalIgnoreCase)) != 1)) return null;
        if (!long.TryParse(cabecalhos[Tamanho], NumberStyles.None, CultureInfo.InvariantCulture, out var tamanho) ||
            cabecalhos[Assinaturas] is not ("1" or "2") || cabecalhos[Nome] is not { Length: <= 2048 } codificado)
            return null;
        string nome;
        try { nome = Utf8.GetString(Convert.FromBase64String(codificado)); }
        catch (Exception e) when (e is FormatException or DecoderFallbackException) { return null; }
        var item = new ProjetoImap(cabecalhos[Projeto]!, nome, cabecalhos[Assinaturas] == "1" ? 1 : 2,
            cabecalhos[Hash]!, cabecalhos[Primeiro]!, uid, validade, tamanho, data);
        return Valido(item) && cabecalhos[HeaderId.MessageId] == $"<{item.Hash}{Dominio}>" ? item : null;
    }

    // Repetir a mesma gravação apenas reconfere a cópia já existente. O nome pode ter mudado.
    internal static ProjetoImap? Existente(IEnumerable<ProjetoImap> arquivos, ProjetoImap nova)
    {
        ProjetoImap? igual = null;
        foreach (var anterior in arquivos.Where(a => a.Id == nova.Id))
        {
            if (anterior.PrimeiroHash != nova.PrimeiroHash ||
                anterior.Assinaturas == nova.Assinaturas && anterior.Hash != nova.Hash)
                throw new InvalidDataException("Há outra via incompatível com este projeto na pasta Projetos aprovados.");
            if (anterior.Assinaturas > nova.Assinaturas)
                throw new InvalidOperationException("Este projeto já tem uma via coassinada na pasta Projetos aprovados.");
            if (anterior.Hash == nova.Hash) igual = anterior;
        }
        return igual;
    }
}
