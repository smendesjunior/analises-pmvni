using System.Globalization;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao.Testes.DespachosTestes;

// Revisão incremental sintética para o PDF criado pelo PDFsharp no teste.
// Os bytes de entrada permanecem como prefixo. Nenhum certificado da estação é usado.
internal static class CoassinaturaFicticia
{
    public static byte[] Acrescentar(byte[] original)
    {
        var texto = Encoding.Latin1.GetString(original);
        int Numero(string padrao) => int.Parse(Regex.Match(texto, padrao).Groups[1].Value, CultureInfo.InvariantCulture);
        int raiz = Numero(@"/Root\s*(\d+)"), proximo = Numero(@"/Size\s*(\d+)>>%"),
            pagina = Numero(@"/Pages\s*(\d+)\s+0 R"), campo = Numero(@"/Fields\s*\[\s*(\d+)"),
            xref = Numero(@"startxref\s*(\d+)\s*%%EOF\s*$");
        var trecho = new StringBuilder();
        int Posicao() => original.Length + trecho.Length;
        int catalogo = Posicao();
        trecho.Append($"{raiz} 0 obj\n<</Type/Catalog/Pages {pagina} 0 R/AcroForm<</SigFlags 3/Fields[{campo} 0 R {proximo} 0 R]>>>>\nendobj\n");
        int campoNovo = Posicao();
        trecho.Append($"{proximo} 0 obj\n<</FT/Sig/T(Segunda)/V {proximo+1} 0 R>>\nendobj\n");
        int assinatura = Posicao();
        const string faixa = "[0 1111111111 2222222222 3333333333]";
        trecho.Append($"{proximo+1} 0 obj\n<</Type/Sig/Filter/Adobe.PPKLite/SubFilter/adbe.pkcs7.detached/ByteRange{faixa}/Contents ");
        int inicio = Posicao();
        trecho.Append('<').Append('0', 16384).Append('>');
        int fim = Posicao();
        trecho.Append(">>\nendobj\n");
        int tabela = Posicao();
        trecho.Append($"xref\n{raiz} 1\n{catalogo:D10} 00000 n \n{proximo} 2\n{campoNovo:D10} 00000 n \n{assinatura:D10} 00000 n \n");
        trecho.Append($"trailer\n<</Size {proximo+2}/Root {raiz} 0 R/Info 1 0 R/Prev {xref}>>\nstartxref\n{tabela}\n%%EOF\n");
        trecho.Replace(faixa, $"[0 {inicio:D10} {fim:D10} {Posicao()-fim:D10}]");
        byte[] pdf = [..original, ..Encoding.ASCII.GetBytes(trecho.ToString())];
        using var cert = X509CertificateLoader.LoadPkcs12(AssinaturaFicticia.Pfx("SEGUNDO TESTE"), AssinaturaFicticia.Senha,
            X509KeyStorageFlags.EphemeralKeySet);
        var cms = new SignedCms(new ContentInfo([..pdf[..inicio], ..pdf[fim..]]), detached:true);
        cms.ComputeSignature(new CmsSigner(cert) { IncludeOption = X509IncludeOption.EndCertOnly });
        Encoding.ASCII.GetBytes(Convert.ToHexString(cms.Encode())).CopyTo(pdf, inicio+1);
        return pdf;
    }
}
