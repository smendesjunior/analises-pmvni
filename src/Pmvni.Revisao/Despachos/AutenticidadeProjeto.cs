using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using ZXing;

namespace Pmvni.Revisao;

public sealed record ViaConferida(string Id, string Url, int Assinaturas, string PrimeiroHash, string Hash)
{
    public DadosRegistroPrancha? Dados { get; init; }
}

/// <summary>A comprovação de integridade CMS não substitui a avaliação da cadeia ICP pelo ITI.</summary>
public static class AutenticidadeProjeto
{
    public const string Base = "HTTPS://VALIDADOR-OBRAS.ARQUITETURAVNI.WORKERS.DEV/";

    public static string Hmac(byte[] chave, string mensagem)
    {
        if (chave.Length != 32) throw new InvalidDataException("Chave de publicação inválida.");
        return Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.ASCII.GetBytes(Convert.ToHexStringLower(chave)),
            Encoding.UTF8.GetBytes(mensagem)));
    }

    public static string Url(byte[] chave, string id)
    {
        if (!Regex.IsMatch(id, @"\A[a-zA-Z0-9_-]{10,100}\z")) throw new InvalidDataException("Identificador do projeto inválido.");
        // Alfanumérico para reduzir a densidade do QR. O ID privado fica dentro da primeira revisão assinada.
        return Base + Hmac(chave, "qr:" + id)[..32].ToUpperInvariant();
    }

    public static ViaConferida Conferir(byte[] pdf, byte[] chave)
    {
        var fins = VerificarAssinaturas(pdf);
        using var doc = PdfReader.Open(new MemoryStream(pdf, 0, fins[0], false), PdfDocumentOpenMode.Import);
        if (fins.Length == 2)
        {
            using var final = PdfReader.Open(new MemoryStream(pdf, false), PdfDocumentOpenMode.Import);
            IntegridadeCoassinatura.Conferir(doc, final);
        }
        var id = doc.Info.Elements.GetString("/PMVNIProjeto");
        var url = Url(chave, id);
        var lidos = LerCodigos(doc).Distinct().Take(2).ToArray();
        if (lidos.Length != 1 || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(url), Encoding.UTF8.GetBytes(lidos[0])))
            throw new InvalidDataException("O QR não corresponde à emissão. Confira a via original e a chave desta estação.");
        var primeiro = Convert.ToHexStringLower(SHA256.HashData(pdf.AsSpan(0, fins[0])));
        return new(id, url, fins.Length, primeiro, fins.Length == 1 ? primeiro : Convert.ToHexStringLower(SHA256.HashData(pdf)))
        {
            Dados = DadosRegistroPrancha.Ler(doc)
        };
    }

    static IEnumerable<string> LerCodigos(PdfDocument doc)
    {
        // O PDFsharp armazena o PNG do carimbo como imagem indexada de um bit com linhas alinhadas a bytes.
        foreach (var imagem in doc.Internals.GetAllObjects().OfType<PdfDictionary>())
        {
            var e = imagem.Elements;
            if (e.GetName("/Subtype") != "/Image" || e.GetInteger("/BitsPerComponent") != 1) continue;
            int n = e.GetInteger("/Width");
            if (n is < 290 or > 970 || e.GetInteger("/Height") != n) continue;
            int passo = (n + 7) / 8;
            var bits = imagem.Stream.UnfilteredValue;
            if (bits.Length != passo * n) continue;
            var cinza = new byte[n*n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    cinza[y*n+x] = (bits[y*passo+x/8] & (128 >> (x%8))) == 0 ? (byte)0 : (byte)255;
            var leitor = new BarcodeReaderGeneric();
            leitor.Options.PossibleFormats = [BarcodeFormat.QR_CODE];
            leitor.Options.PureBarcode = true;
            var resultado = leitor.Decode(cinza, n, n, RGBLuminanceSource.BitmapFormat.Gray8);
            if (resultado?.Text.StartsWith(Base, StringComparison.OrdinalIgnoreCase) == true) yield return resultado.Text;
        }
    }

    internal static int[] VerificarAssinaturas(byte[] pdf)
    {
        using var doc = PdfReader.Open(new MemoryStream(pdf, false), PdfDocumentOpenMode.Import);
        var campos = doc.Internals.Catalog.Elements.GetDictionary("/AcroForm")?.Elements.GetArray("/Fields");
        var faixas = new List<(int inicio, int retorno, int fim)>();
        void Percorrer(PdfArray? lista, int nivel)
        {
            if (nivel > 16) throw new InvalidDataException("Campos do PDF inválidos.");
            for (int i = 0; i < (lista?.Elements.Count ?? 0); i++)
            {
                var campo = lista!.Elements.GetDictionary(i);
                if (campo == null) continue;
                Percorrer(campo.Elements.GetArray("/Kids"), nivel + 1);
                if (campo.Elements.GetName("/FT") != "/Sig" || campo.Elements.GetDictionary("/V") is not { } assinatura) continue;
                var f = assinatura.Elements.GetArray("/ByteRange");
                if (assinatura.Elements.GetName("/Type") != "/Sig" ||
                    assinatura.Elements.GetName("/SubFilter") is not ("/adbe.pkcs7.detached" or "/ETSI.CAdES.detached") ||
                    f?.Elements.Count != 4 || f.Elements.GetInteger(0) != 0)
                    throw new InvalidDataException("Formato de assinatura digital não reconhecido.");
                int inicio = f.Elements.GetInteger(1), retorno = f.Elements.GetInteger(2), tamanho = f.Elements.GetInteger(3);
                if (inicio < 1 || retorno <= inicio || retorno > pdf.Length || tamanho <= 0 || tamanho > pdf.Length - retorno ||
                    pdf[inicio] != '<' || pdf[retorno-1] != '>' || retorno - inicio > 4_194_304)
                    throw new InvalidDataException("Intervalos da assinatura inválidos.");
                faixas.Add((inicio, retorno, retorno+tamanho));
            }
        }
        Percorrer(campos, 0);
        faixas.Sort();
        if (faixas.Count is < 1 or > 2 || faixas[^1].fim != pdf.Length)
            throw new InvalidDataException("Selecione o PDF original com uma ou duas assinaturas e sem edições posteriores.");
        int anterior = 0;
        var certificados = new HashSet<string>();
        foreach (var (inicio, retorno, fim) in faixas)
        {
            if (inicio <= anterior) throw new InvalidDataException("A coassinatura deve ser incremental.");
            var conteudo = new byte[inicio + fim - retorno];
            pdf.AsSpan(0, inicio).CopyTo(conteudo);
            pdf.AsSpan(retorno, fim-retorno).CopyTo(conteudo.AsSpan(inicio));
            try
            {
                var cms = new SignedCms(new ContentInfo(conteudo), detached:true);
                var der = Convert.FromHexString(Encoding.ASCII.GetString(pdf, inicio+1, retorno-inicio-2));
                var leitor = new System.Formats.Asn1.AsnReader(der, System.Formats.Asn1.AsnEncodingRules.BER);
                var valor = leitor.ReadEncodedValue();
                if (der.AsSpan(valor.Length).ContainsAnyExcept((byte)0)) throw new InvalidDataException("Assinatura com dados extras.");
                cms.Decode(valor.Span);
                if (cms.SignerInfos.Count != 1 || cms.SignerInfos[0].Certificate is null)
                    throw new InvalidDataException("Falta o certificado da assinatura.");
                cms.CheckSignature(verifySignatureOnly:true);
                if (!certificados.Add(cms.SignerInfos[0].Certificate!.GetCertHashString(HashAlgorithmName.SHA256)))
                    throw new InvalidDataException("A coassinatura precisa de outro certificado.");
            }
            catch (Exception e) when (e is System.FormatException or CryptographicException or System.Formats.Asn1.AsnContentException)
            { throw new InvalidDataException("Assinatura inválida ou arquivo alterado. Nada foi enviado.", e); }
            anterior = fim;
        }
        return faixas.Select(f => f.fim).ToArray();
    }
}
