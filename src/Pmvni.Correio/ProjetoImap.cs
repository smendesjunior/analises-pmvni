using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MimeKit;
using Pmvni.Revisao;

namespace Pmvni.Correio;

/// <summary>Uma via do arquivo privado. O UID só identifica a mensagem na mesma validade da pasta.</summary>
public sealed record ProjetoImap(string Id, string Nome, int Assinaturas, string Hash, string PrimeiroHash,
    uint Uid, uint Validade, long Tamanho, DateTimeOffset Data)
{
    public string Pasta { get; init; } = "";
    public bool Despacho => Id.StartsWith("pmvni_desp_", StringComparison.Ordinal);
    public string Processo { get; init; } = "";
    public string Etapa { get; init; } = "";
    public int AnoProcesso { get; init; }

    public (string Numero, string Nome, int Ano, long Ordem, string? Chave) Identificar()
    {
        var ano = AnoProcesso > 0 ? AnoProcesso : Data.LocalDateTime.Year;
        var nome = Processo;
        var origem = Processo;
        if (string.IsNullOrWhiteSpace(Processo))
        {
            // Acervo antigo, gravado por NomePdfAprovado. A data do arquivo não identifica o ano do protocolo.
            var partes = Path.GetFileNameWithoutExtension(Nome).Split(" - ", 3, StringSplitOptions.TrimEntries);
            nome = partes[^1];
            if (partes.Length == 3)
            {
                origem = partes[0] + " - " + nome;
                if (DateOnly.TryParseExact(partes[1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var data))
                    ano = data.Year;
            }
        }
        if (Processos.IdentificarNomeEstruturado(origem) is not { } p ||
            AnoProcesso > 0 && p.Ano != AnoProcesso || p.Identificador.Equals("FINALIZADO", StringComparison.OrdinalIgnoreCase))
            return ("Sem número", string.IsNullOrWhiteSpace(nome) ? "Requerente não informado" : nome, ano, -1, null);
        var id = p.Identificador;
        var numero = Regex.Match(id, "^[0-9]+").Value;
        var ordem = long.TryParse(numero, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1;
        var protocolo = new ProtocoloProcesso(id, p.Ano);
        return ($"{id}/{p.Ano}", p.Requerente, p.Ano, protocolo.Numero ?? ordem, $"{p.Ano}:{protocolo.Identificador}");
    }
}

internal sealed record PastaArquivoImap(string Caminho, int Ano, string Processo, string Etapa)
{
    internal const string Anterior = "Projetos aprovados";
    internal const string Raiz = "PROCESSOS";
    static bool Igual(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // Preserve o número completo, inclusive quando o servidor usa o ponto para separar pastas.
    // As formas de largura cheia evitam que o serviço interprete os caracteres como níveis ou curingas.
    internal static string Segmento(string nome, char delimitador)
    {
        if (string.IsNullOrWhiteSpace(nome) || nome != nome.Trim() || nome is "." or ".." ||
            nome.Any(char.IsControl) || delimitador == '\0')
            throw new InvalidDataException("A estrutura do processo contém uma pasta inválida para o correio.");
        return nome.Replace(delimitador, delimitador == '.' ? '．' : delimitador == '/' ? '／' : '∕')
            .Replace('*', '＊').Replace('%', '％');
    }

    internal static PastaArquivoImap? Identificar(string caminho, string prefixo, char delim)
    {
        if (!caminho.StartsWith(prefixo, StringComparison.Ordinal)) return null;
        var local = caminho[prefixo.Length..];
        if (Igual(local, Anterior)) return new(caminho, 0, "", "");
        var partes = local.Split(delim);
        if (partes.Length != 5 || !Igual(partes[0], Raiz) || partes[1].Length != 4 ||
            !int.TryParse(partes[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ano) ||
            ano < 1000 || string.IsNullOrWhiteSpace(partes[2])) return null;
        var projeto = Igual(partes[3], "PROJETO") && Igual(partes[4], "PROJETO APROVADO");
        if (!projeto && !(Igual(partes[3], "DESPACHOS") && partes[4].StartsWith("DESPACHO", StringComparison.OrdinalIgnoreCase)))
            return null;
        string Exibir(string s) => s.Replace('．', '.').Replace('／', '/').Replace('∕', delim)
            .Replace('＊', '*').Replace('％', '%');
        return new(caminho, ano, Exibir(partes[2]), projeto ? "" : Exibir(partes[4]));
    }

    internal ProjetoImap Localizar(ProjetoImap item) => item with
        { Pasta = Caminho, Processo = Processo, Etapa = Etapa, AnoProcesso = Ano };

    internal static string[][] Validar(DestinoArquivoImap destino, bool despacho, char delim)
    {
        var arvore = destino.Estrutura.Append(destino.Pasta).Select(niveis => niveis.Select(n => Segmento(n, delim)).ToArray()).ToArray();
        var alvo = arvore[^1];
        var local = Identificar(string.Join(delim, alvo), "", delim);
        if (local == null || local.Ano == 0 || (local.Etapa.Length != 0) != despacho ||
            arvore.Any(n => n.Length == 0 || !n.Take(3).SequenceEqual(alvo.Take(Math.Min(n.Length, 3)), StringComparer.OrdinalIgnoreCase)))
            throw new InvalidDataException("O arquivamento deve permanecer na pasta do mesmo processo.");
        return arvore;
    }
}

internal static class MensagemProjetoImap
{
    internal static void ConferirTamanho(long bytes)
    {
        if (bytes <= 0 || bytes > 256L * 1024 * 1024)
            throw new InvalidDataException("O arquivo institucional aceita PDFs de até 256 MiB.");
    }

    internal const string Conta = "aprovacao.projetos@vendanova.es.gov.br";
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
        (item.Despacho ? item.Assinaturas is 0 or 1 : item.Assinaturas is 1 or 2) &&
        (item.Assinaturas < 2) == (item.Hash == item.PrimeiroHash) &&
        item.Tamanho > 0 && item.Tamanho <= Array.MaxLength &&
        item.Nome.Length is > 4 and <= 255 && item.Nome.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) &&
        !Regex.IsMatch(item.Nome, @"[<>:""/\\|?*\p{Cc}\p{Cf}]");

    internal static void ConferirPdf(ProjetoImap item, byte[] pdf)
    {
        if (pdf.LongLength != item.Tamanho || !pdf.AsSpan().StartsWith("%PDF-"u8) ||
            Convert.ToHexStringLower(SHA256.HashData(pdf)) != item.Hash)
            throw new InvalidDataException("O anexo não corresponde ao PDF arquivado no processo.");
    }

    internal static ProjetoImap Preparar(ViaConferida via, string nome, byte[] pdf)
    {
        ConferirTamanho(pdf.LongLength);
        ArgumentException.ThrowIfNullOrWhiteSpace(nome);
        if (!nome.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) nome += ".pdf";
        var item = new ProjetoImap(via.Id, nome, via.Assinaturas, via.Hash, via.PrimeiroHash,
            0, 0, pdf.LongLength, DateTimeOffset.Now);
        // As mensagens antigas continuam legíveis. O arquivo institucional só recebe a emissão original.
        if (!item.Despacho && item.Assinaturas != 1)
            throw new InvalidDataException("Selecione o PDF original emitido pelo Editor.");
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
            Subject = item.Despacho ? (item.Assinaturas == 0 ? "Despacho" : "Despacho assinado") :
                "Projeto aprovado",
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
        mensagem.From.Add(new MailboxAddress("Processos", Conta));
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
            cabecalhos[Assinaturas] is not ("0" or "1" or "2") || cabecalhos[Nome] is not { Length: <= 2048 } codificado)
            return null;
        string nome;
        try { nome = Utf8.GetString(Convert.FromBase64String(codificado)); }
        catch (Exception e) when (e is FormatException or DecoderFallbackException) { return null; }
        var item = new ProjetoImap(cabecalhos[Projeto]!, nome, cabecalhos[Assinaturas]![0] - '0',
            cabecalhos[Hash]!, cabecalhos[Primeiro]!, uid, validade, tamanho, data);
        return Valido(item) && cabecalhos[HeaderId.MessageId] == $"<{item.Hash}{Dominio}>" ? item : null;
    }

    // Repetir a mesma gravação apenas reconfere a cópia já existente. O nome pode ter mudado.
    internal static ProjetoImap? Existente(IEnumerable<ProjetoImap> arquivos, ProjetoImap nova, string? destino = null)
    {
        ProjetoImap? igual = null;
        foreach (var anterior in arquivos.Where(a => a.Id == nova.Id))
        {
            if (anterior.PrimeiroHash != nova.PrimeiroHash ||
                anterior.Assinaturas == nova.Assinaturas && anterior.Hash != nova.Hash ||
                anterior.Hash == nova.Hash && (anterior.Assinaturas != nova.Assinaturas || anterior.Tamanho != nova.Tamanho))
                throw new InvalidDataException("Há uma via incompatível com este documento na pasta do processo.");
            if (anterior.Assinaturas > nova.Assinaturas)
                throw new InvalidOperationException("A pasta do processo já contém uma via com mais assinaturas.");
            if (anterior.Hash != nova.Hash) continue;
            if (igual != null && (igual.Pasta, igual.Validade, igual.Uid) != (anterior.Pasta, anterior.Validade, anterior.Uid))
                throw new InvalidDataException($"Há cópias do mesmo documento em {igual.Pasta} (UID {igual.Uid}) e {anterior.Pasta} (UID {anterior.Uid}). Confira as duas vias antes de registrar.");
            igual = anterior;
        }
        if (igual != null && destino != null && !string.Equals(igual.Pasta, destino, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"O documento já está em outra pasta ({igual.Pasta}, UID {igual.Uid}). Confira o processo e a etapa antes de registrar.");
        return igual;
    }
}
