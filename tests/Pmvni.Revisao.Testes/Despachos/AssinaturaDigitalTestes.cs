using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

/// <summary>Certificados e PDFs fictícios da assinatura digital: tudo gerado no teste (nenhum certificado real, nenhum CPF real).</summary>
internal static class AssinaturaFicticia
{
    public const string Titular = "FULANO DE EXEMPLO (FICTICIO):00000000000";
    public const string Senha = "senha-ficticia-123";
    public const string Tracos = "___________________________________"; // 35, como no modelo

    /// <summary>Um certificado autoassinado de assinatura (RSA 2048), como PFX com senha.</summary>
    public static byte[] Pfx(string titular = Titular, string senha = Senha, DateTimeOffset? de = null, DateTimeOffset? ate = null, bool comChave = true,
        X509KeyUsageFlags uso = X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation)
    {
        using var rsa = RSA.Create(2048);
        var pedido = new CertificateRequest("CN=" + titular + ", O=Teste, C=BR", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        pedido.CertificateExtensions.Add(new X509KeyUsageExtension(uso, critical: true));
        using var c = pedido.CreateSelfSigned(de ?? DateTimeOffset.Now.AddDays(-1), ate ?? DateTimeOffset.Now.AddYears(1));
        if (comChave) return c.Export(X509ContentType.Pkcs12, senha);
        using var semChave = X509CertificateLoader.LoadCertificate(c.RawData);
        return semChave.Export(X509ContentType.Pkcs12, senha);
    }

    public static string GravarPfx(string pasta, byte[] pfx, string nome = "certificado-ficticio.pfx")
    {
        var caminho = Path.Combine(pasta, nome);
        File.WriteAllBytes(caminho, pfx);
        return caminho;
    }

    public sealed record PdfDeTeste(byte[] Bytes, int PaginaDaLinha, double EsquerdaPt, double LarguraPt, double BaseDaLinhaPt, double AlturaPaginaPt);

    /// <summary>Um "despacho" em PDF feito no teste (A4, Verdana): texto em todas as páginas e, na última, a data, a linha de assinatura
    /// (os 35 traços, centrada) e o nome. <paramref name="baseDaLinha"/>: a base da linha a partir do alto da página, em pontos.</summary>
    public static PdfDeTeste Pdf(int paginas = 2, double baseDaLinha = 300, bool comLinha = true)
    {
        AssinaturaPdf.PrepararFontes();
        using var doc = new PdfDocument();
        var fonte = new XFont("Verdana", 11, XFontStyleEx.Regular);
        var negrito = new XFont("Verdana", 11, XFontStyleEx.Bold);
        double esquerda = 0, largura = 0, altura = 0;
        for (var i = 0; i < paginas; i++)
        {
            var p = doc.AddPage();
            p.Width = XUnit.FromPoint(595.3);
            p.Height = XUnit.FromPoint(841.9);
            altura = p.Height.Point;
            using var g = XGraphics.FromPdfPage(p);
            g.DrawString("Texto fictício da página " + (i + 1).ToString(CultureInfo.InvariantCulture) + " com um_traço só no meio.", fonte, XBrushes.Black, new XPoint(85, 120));
            if (i != paginas - 1) continue;
            g.DrawString("Venda Nova do Imigrante/ES, 10 de março de 2099", fonte, XBrushes.Black, new XPoint(250, baseDaLinha - 90));
            if (comLinha)
            {
                largura = g.MeasureString(Tracos, fonte).Width;
                esquerda = (p.Width.Point - largura) / 2;
                g.DrawString(Tracos, fonte, XBrushes.Black, new XPoint(esquerda, baseDaLinha));
            }
            g.DrawString("FULANO DE EXEMPLO (FICTICIO)", negrito, XBrushes.Black, new XPoint(200, baseDaLinha + 22));
        }
        using var ms = new MemoryStream();
        doc.Save(ms);
        return new PdfDeTeste(ms.ToArray(), paginas - 1, esquerda, largura, baseDaLinha, altura);
    }

    /// <summary>O trecho assinado (tudo menos o <c>/Contents</c>) e a assinatura CMS (DER) de um PDF assinado.</summary>
    public static (byte[] Conteudo, byte[] Cms, long[] Faixas) Extrair(byte[] pdf)
    {
        var texto = Encoding.Latin1.GetString(pdf);
        var m = Regex.Match(texto, @"/ByteRange\s*\[\s*(\d+)\s+(\d+)\s+(\d+)\s+(\d+)\s*\]");
        Assert.True(m.Success, "o PDF não tem /ByteRange");
        var f = Enumerable.Range(1, 4).Select(i => long.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture)).ToArray();
        var conteudo = pdf.AsSpan((int)f[0], (int)f[1]).ToArray().Concat(pdf.AsSpan((int)f[2], (int)f[3]).ToArray()).ToArray();
        var hex = texto[(int)(f[0] + f[1])..(int)f[2]];
        Assert.StartsWith("<", hex);
        Assert.EndsWith(">", hex);
        var bytes = Convert.FromHexString(hex[1..^1]);
        // DER: 0x30, 0x82, comprimento em 2 bytes (uma assinatura tem sempre entre 256 e 65535 bytes); o resto do espaço reservado é zero.
        Assert.Equal(0x30, bytes[0]);
        Assert.Equal(0x82, bytes[1]);
        var total = 4 + (bytes[2] << 8 | bytes[3]);
        Assert.All(bytes.Skip(total), b => Assert.Equal(0, b));
        return (conteudo, bytes[..total], f);
    }

    /// <summary>O campo de assinatura do PDF: a página (a partir de 0) e o retângulo, na origem do PDF (de baixo para cima).</summary>
    public static (int Pagina, PdfRectangle Retangulo, PdfDictionary Campo) Campo(byte[] pdf)
    {
        using var doc = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);
        for (var i = 0; i < doc.PageCount; i++)
        {
            var anots = doc.Pages[i].Elements.GetArray("/Annots");
            if (anots is null) continue;
            foreach (var item in anots.Elements)
            {
                var d = item is PdfSharp.Pdf.Advanced.PdfReference r ? r.Value as PdfDictionary : item as PdfDictionary;
                if (d is not null && d.Elements.GetName("/FT") == "/Sig") return (i, d.Elements.GetRectangle("/Rect"), d);
            }
        }
        Assert.Fail("o PDF não tem campo de assinatura visível");
        return default;
    }
}

/// <summary>Assinatura digital do PDF do despacho (2026-11-16).</summary>
public sealed class AssinaturaDigitalTestes
{
    // A hora da assinatura vai num UTCTime (ASN.1), que só chega a 2049: a data fictícia fica antes disso.
    static readonly DateTimeOffset Quando = new(2031, 3, 10, 13, 38, 45, TimeSpan.FromHours(-3));

    static CertificadoAberto Abrir(PastaTeste pasta, byte[]? pfx = null, string senha = AssinaturaFicticia.Senha) =>
        CertificadoDigital.AbrirArquivo(AssinaturaFicticia.GravarPfx(pasta, pfx ?? AssinaturaFicticia.Pfx()), senha);

    [Fact]
    public void assinatura_permanece_no_conteudo_impresso_sem_anotacoes()
    {
        using var pasta = Ambiente.PastaDeTeste("assinatura-impressa");
        using var certificado = Abrir(pasta, AssinaturaFicticia.Pfx(de: Quando.AddDays(-1), ate: Quando.AddDays(1)));
        var entrada = AssinaturaFicticia.Pdf();
        var resultado = AssinaturaPdf.Assinar(entrada.Bytes, certificado, Quando, null);
        using var doc = UglyToad.PdfPig.PdfDocument.Open(resultado.Pdf);
        var pagina = doc.GetPage(resultado.Local.Pagina + 1);
        Assert.Contains("Assinado de forma digital", pagina.Text);
        Assert.Contains("FULANO", pagina.Text);
        Assert.DoesNotContain("Assinado de forma digital", doc.GetPage(1).Text);
        var campo = AssinaturaFicticia.Campo(resultado.Pdf).Campo;
        var sobreposicao = campo.Elements.GetDictionary("/AP")?.Elements.GetDictionary("/N")?.Stream
            ?? throw new InvalidOperationException("O campo clicável precisa de uma aparência transparente explícita.");
        Assert.DoesNotMatch(@"\b(?:Tj|TJ|Do)\b", Encoding.Latin1.GetString(sobreposicao.UnfilteredValue));
        var (bytes, assinatura, _) = AssinaturaFicticia.Extrair(resultado.Pdf);
        var cms = new SignedCms(new ContentInfo(bytes), detached: true);
        cms.Decode(assinatura);
        cms.CheckSignature(verifySignatureOnly: true);
    }

    [Fact]
    public void certificado_local_reabre_e_assina_despacho_e_prancha_sem_aparencia()
    {
        if (!OperatingSystem.IsWindows()) return;
        var info = CertificadoDigital.CriarNoWindows("Teste PMVNI " + Guid.NewGuid().ToString("N"));
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        using var instalado = Assert.Single(store.Certificates.Find(X509FindType.FindByThumbprint, info.ImpressaoDigital, false));
        using var rsa = Assert.IsType<RSACng>(instalado.GetRSAPrivateKey());
        using var chave = rsa.Key;
        try
        {
            using var certificado = CertificadoDigital.AbrirDoWindows(info.ImpressaoDigital);
            var pdf = AssinaturaFicticia.Pdf(comLinha: false).Bytes;
            var agora = DateTimeOffset.Now;
            var despacho = AssinaturaPdf.Assinar(pdf, certificado, agora, null, visivel: false);
            var desenho = CarimboAprovado.Desenhar(pdf, 0, 12, 12, "PET-TESTE", certificado, agora, mostrarCertificado: false);
            var prancha = CarimboAprovado.Assinar(desenho, 0, certificado, agora);
            foreach (var resultado in new[] { despacho, prancha })
            {
                using var leitura = UglyToad.PdfPig.PdfDocument.Open(resultado.Pdf);
                Assert.DoesNotContain(info.Titular, leitura.GetPage(1).Text);
                Assert.Equal(0, AssinaturaFicticia.Campo(resultado.Pdf).Retangulo.Width);
                var (conteudo, der, _) = AssinaturaFicticia.Extrair(resultado.Pdf);
                var cms = new SignedCms(new ContentInfo(conteudo), true);
                cms.Decode(der);
                cms.CheckSignature(true);
                Assert.Equal(info.ImpressaoDigital, cms.SignerInfos[0].Certificate!.Thumbprint);
            }
        }
        finally
        {
            store.Remove(instalado);
            chave.Delete();
        }
    }

    // ---------- o certificado ----------

    [Fact]
    public void abre_o_pfx_com_a_senha_e_mostra_titular_e_validade()
    {
        using var pasta = Ambiente.PastaDeTeste("assinatura-abrir");
        var de = new DateTimeOffset(2098, 1, 2, 0, 0, 0, TimeSpan.Zero);
        var ate = new DateTimeOffset(2101, 1, 2, 0, 0, 0, TimeSpan.Zero);

        using var c = Abrir(pasta, AssinaturaFicticia.Pfx(de: de, ate: ate));

        Assert.Equal(AssinaturaFicticia.Titular, c.Info.Titular);
        Assert.Equal(ate.LocalDateTime, c.Info.ValidoAte);
        Assert.Equal(de.LocalDateTime, c.Info.ValidoDe);
        Assert.Equal(40, c.Info.ImpressaoDigital.Length);
        Assert.StartsWith(AssinaturaFicticia.Titular + " · válido até ", c.Info.Resumo);
        Assert.True(c.Certificado.HasPrivateKey);
        Assert.Null(CertificadoDigital.Problema(c.Certificado, new DateTimeOffset(2099, 6, 1, 0, 0, 0, TimeSpan.Zero)));
        Assert.Contains("venceu em", CertificadoDigital.Problema(c.Certificado, new DateTimeOffset(2102, 6, 1, 0, 0, 0, TimeSpan.Zero)), StringComparison.Ordinal);
        Assert.Contains("só vale a partir de", CertificadoDigital.Problema(c.Certificado, new DateTimeOffset(2097, 6, 1, 0, 0, 0, TimeSpan.Zero)), StringComparison.Ordinal);
    }

    [Fact]
    public void senha_errada_arquivo_invalido_ausente_ou_sem_chave_dizem_o_que_houve()
    {
        using var pasta = Ambiente.PastaDeTeste("assinatura-erros");
        var antes = Directory.GetFileSystemEntries(pasta, "*", SearchOption.AllDirectories).Length;

        var errada = Assert.Throws<AssinaturaDigitalException>(() => Abrir(pasta, senha: "outra-senha-456"));
        Assert.Equal(CertificadoDigital.SenhaIncorreta, errada.Message);
        Assert.Equal("A senha do certificado não confere. Nada foi assinado nem gravado.", errada.Message);
        Assert.DoesNotContain("outra-senha-456", errada.ToString(), StringComparison.Ordinal);
        Assert.Null(errada.InnerException);
        var vazia = Assert.Throws<AssinaturaDigitalException>(() => Abrir(pasta, senha: ""));
        Assert.Equal(CertificadoDigital.SenhaIncorreta, vazia.Message);

        var lixo = AssinaturaFicticia.GravarPfx(pasta, Encoding.UTF8.GetBytes("isto não é um certificado"), "lixo.pfx");
        Assert.Equal(CertificadoDigital.ArquivoInvalido, Assert.Throws<AssinaturaDigitalException>(() => CertificadoDigital.AbrirArquivo(lixo, AssinaturaFicticia.Senha)).Message);
        Assert.Equal(CertificadoDigital.ArquivoAusente,
            Assert.Throws<AssinaturaDigitalException>(() => CertificadoDigital.AbrirArquivo(Path.Combine(pasta, "nao-existe.pfx"), AssinaturaFicticia.Senha)).Message);
        Assert.Equal(CertificadoDigital.SemChavePrivada,
            Assert.Throws<AssinaturaDigitalException>(() => Abrir(pasta, AssinaturaFicticia.Pfx(comChave: false))).Message);

        // Nada além dos dois arquivos que o próprio teste gravou (o .pfx e o lixo): abrir o certificado não grava nada.
        Assert.Equal(antes + 2, Directory.GetFileSystemEntries(pasta, "*", SearchOption.AllDirectories).Length);
        Assert.Equal("AB12CD", CertificadoDigital.Limpar("ab 12:cd"));
    }

    [Fact]
    public void certificado_que_nao_e_de_assinatura_ou_esta_vencido_nao_assina()
    {
        using var pasta = Ambiente.PastaDeTeste("assinatura-uso");
        var pdf = AssinaturaFicticia.Pdf();

        using var cifra = Abrir(pasta, AssinaturaFicticia.Pfx(de: Quando.AddDays(-1), ate: Quando.AddYears(1), uso: X509KeyUsageFlags.KeyEncipherment));
        Assert.Contains("não é de assinatura digital", Assert.Throws<AssinaturaDigitalException>(() => AssinaturaPdf.Assinar(pdf.Bytes, cifra, Quando, null)).Message, StringComparison.Ordinal);

        using var vencido = Abrir(pasta, AssinaturaFicticia.Pfx(de: new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), ate: new DateTimeOffset(2021, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        Assert.Contains("venceu em", Assert.Throws<AssinaturaDigitalException>(() => AssinaturaPdf.Assinar(pdf.Bytes, vencido, Quando, null)).Message, StringComparison.Ordinal);
    }

    // ---------- a assinatura ----------

    [Fact]
    public void o_pdf_sai_com_assinatura_pkcs7_que_confere_com_o_conteudo()
    {
        using var pasta = Ambiente.PastaDeTeste("assinatura-cms");
        using var c = Abrir(pasta, AssinaturaFicticia.Pfx(de: Quando.AddDays(-1), ate: Quando.AddYears(1)));
        var pdf = AssinaturaFicticia.Pdf();

        var a = AssinaturaPdf.Assinar(pdf.Bytes, c, Quando, null);

        Assert.Equal(AssinaturaFicticia.Titular, a.Certificado.Titular);
        Assert.Equal(Quando, a.Quando);
        var texto = Encoding.Latin1.GetString(a.Pdf);
        Assert.Contains("/Type/Sig", texto.Replace(" ", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("/adbe.pkcs7.detached", texto, StringComparison.Ordinal);
        Assert.Contains("/Adobe.PPKLite", texto, StringComparison.Ordinal);

        // As faixas assinadas cobrem o arquivo inteiro, menos a própria assinatura.
        var (conteudo, der, faixas) = AssinaturaFicticia.Extrair(a.Pdf);
        Assert.Equal(0, faixas[0]);
        Assert.Equal(a.Pdf.Length, faixas[2] + faixas[3]);
        Assert.True(faixas[1] > 0 && faixas[2] > faixas[1]);

        // A assinatura confere com o conteúdo, é do certificado do titular e leva a hora da assinatura.
        var cms = new SignedCms(new ContentInfo(conteudo), detached: true);
        cms.Decode(der);
        cms.CheckSignature(verifySignatureOnly: true);
        var assinante = Assert.Single(cms.SignerInfos.Cast<SignerInfo>());
        Assert.Equal(c.Certificado.Thumbprint, assinante.Certificate!.Thumbprint);
        Assert.Equal("2.16.840.1.101.3.4.2.1", assinante.DigestAlgorithm.Value); // SHA-256
        var atributos = assinante.SignedAttributes.Cast<CryptographicAttributeObject>().ToDictionary(x => x.Oid.Value!, x => x.Values[0]);
        Assert.Equal(Quando.UtcDateTime, Assert.IsType<Pkcs9SigningTime>(atributos["1.2.840.113549.1.9.5"]).SigningTime);
        // signing-certificate-v2: o SHA-256 do certificado do titular.
        Assert.EndsWith(Convert.ToHexString(SHA256.HashData(c.Certificado.RawData)), Convert.ToHexString(atributos["1.2.840.113549.1.9.16.2.47"].RawData));

        // Um byte do documento mudado depois de assinar: a assinatura deixa de conferir.
        var mexido = (byte[])conteudo.Clone();
        mexido[100] ^= 0x01;
        var outro = new SignedCms(new ContentInfo(mexido), detached: true);
        outro.Decode(der);
        Assert.ThrowsAny<CryptographicException>(() => outro.CheckSignature(verifySignatureOnly: true));

        // O PDF continua um PDF que o editor lê: mesmas páginas, mesma fonte.
        Assert.Equal(InfoPdf.Ler(pdf.Bytes).Paginas, InfoPdf.Ler(a.Pdf).Paginas);
        Assert.Contains(InfoPdf.Fontes(a.Pdf), f => f.StartsWith("Verdana", StringComparison.Ordinal));
    }

    [Fact]
    public void Via_de_impressao_incorpora_widget_antigo_sem_modificar_o_arquivo()
    {
        using var pasta = Ambiente.PastaDeTeste("impressao-legado");
        using var c = Abrir(pasta, AssinaturaFicticia.Pfx(de: Quando.AddDays(-1), ate: Quando.AddYears(1)));
        var novo = AssinaturaPdf.Assinar(AssinaturaFicticia.Pdf().Bytes, c, Quando, null);
        Assert.Null(ImpressaoDespacho.PrepararCopia(novo.Pdf));
        // Os PDFs antigos desenhavam o selo só no campo da assinatura.
        using var documento = PdfReader.Open(new MemoryStream(novo.Pdf), PdfDocumentOpenMode.Modify);
        var pagina = documento.Pages[novo.Local.Pagina];
        var conteudos = pagina.Contents.Elements;
        var camadaDoSelo = conteudos.GetDictionary(conteudos.Count - 1)!.Stream!.UnfilteredValue;
        conteudos.RemoveAt(conteudos.Count - 1);
        var campo = pagina.Elements.GetArray("/Annots")!.Elements.GetDictionary(0)!;
        var ap = campo.Elements.GetDictionary("/AP")!.Elements.GetDictionary("/N")!;
        var retangulo = campo.Elements.GetRectangle("/Rect");
        ap.Elements["/Resources"] = pagina.Resources;
        ap.Elements.Remove("/Filter");
        ap.Stream!.Value = Encoding.ASCII.GetBytes(FormattableString.Invariant($"q 1 0 0 1 {-retangulo.X1} {-retangulo.Y1} cm\n"))
            .Concat(camadaDoSelo).Concat("\nQ"u8.ToArray()).ToArray();
        using var memoria = new MemoryStream();
        documento.Save(memoria);
        var antigo = memoria.ToArray();
        var sha = SHA256.HashData(antigo);
        var via = ImpressaoDespacho.PrepararCopia(antigo);
        Assert.NotNull(via);
        Assert.Equal(sha, SHA256.HashData(antigo));
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(via);
        Assert.Contains("Assinado de forma digital", string.Join(" ", pdf.GetPage(novo.Local.Pagina + 1).GetWords().Select(p => p.Text)));
        Assert.Null(ImpressaoDespacho.PrepararCopia(via));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void Certificacao_no_limite_da_folha_mantem_integridade(int giro)
    {
        using var pasta = Ambiente.PastaDeTeste("certificacao-prancha");
        using var c = Abrir(pasta, AssinaturaFicticia.Pfx(de: Quando.AddDays(-1), ate: Quando.AddYears(1)));
        var basePdf = AssinaturaFicticia.Pdf(2, comLinha: false).Bytes;
        using var entrada = PdfSharp.Pdf.IO.PdfReader.Open(new MemoryStream(basePdf), PdfSharp.Pdf.IO.PdfDocumentOpenMode.Modify);
        var ultima = entrada.Pages[1];
        ultima.Rotate = giro;
        ultima.CropBox = new PdfSharp.Pdf.PdfRectangle(new PdfSharp.Drawing.XRect(15, 25, 500, 700));
        ultima.Elements.SetReal("/UserUnit", 2);
        using var memoria = new MemoryStream();
        entrada.Save(memoria);
        var visto = CarimboAprovado.Aplicar(memoria.ToArray(), 1, 10, 10, "TESTE", c, Quando);
        var bytes = CertificacaoPrancha.Certificar(visto, Quando, c, c.Certificado);
        using var leitura = UglyToad.PdfPig.PdfDocument.Open(bytes);
        Assert.All(leitura.GetPages(), p =>
        {
            Assert.Contains($"ASSINATURA DIGITAL, {Quando:dd/MM/yyyy HH:mm:ss}", p.Text);
            Assert.Contains($"PROJETO APROVADO EM {Quando:dd/MM/yyyy}.", p.Text);
            Assert.Contains("NÃO DEVE SER DESCARACTERIZADO", p.Text);
            Assert.Contains("OU ADULTERADO APÓS APROVADO.", p.Text);
            Assert.Contains(p.GetImages(), imagem => imagem.WidthInSamples == 1771 && imagem.HeightInSamples == 578);
        });
        using var resultado = PdfSharp.Pdf.IO.PdfReader.Open(new MemoryStream(bytes), PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
        var sig = resultado.Internals.Catalog.Elements.GetDictionary("/Perms")!.Elements.GetDictionary("/DocMDP")!;
        Assert.Equal("/ETSI.CAdES.detached", sig.Elements.GetName("/SubFilter"));
        Assert.Equal(1, sig.Elements.GetArray("/Reference")!.Elements.GetDictionary(0)!.Elements.GetDictionary("/TransformParams")!.Elements.GetInteger("/P"));
        var campo = resultado.Pages[1].Elements.GetArray("/Annots")!.Elements.GetDictionary(0)!;
        var rect = campo.Elements.GetRectangle("/Rect");
        var esperado = giro switch { 0 => (335,25,515,39), 90 => (501,545,515,725), 180 => (15,711,195,725), _ => (15,25,29,205) };
        Assert.Equal(esperado, ((int)rect.X1,(int)rect.Y1,(int)rect.X2,(int)rect.Y2));
        var range = sig.Elements.GetArray("/ByteRange")!.Elements;
        var primeiro = range.GetInteger(1);
        var segundo = range.GetInteger(2);
        Assert.Equal(bytes.Length, segundo + range.GetInteger(3));
        var conteudo = bytes[..primeiro].Concat(bytes[segundo..]).ToArray();
        var der = Convert.FromHexString(System.Text.Encoding.ASCII.GetString(bytes[(primeiro + 1)..(segundo - 1)]));
        var cms = new SignedCms(new ContentInfo(conteudo), true);
        cms.Decode(der);
        cms.CheckSignature(true);
        conteudo[10] ^= 1;
        var adulterado = new SignedCms(new ContentInfo(conteudo), true);
        adulterado.Decode(der);
        Assert.ThrowsAny<CryptographicException>(() => adulterado.CheckSignature(true));
        if (Environment.GetEnvironmentVariable("PMVNI_TESTES_GUARDAR_PDF") is { Length: > 0 } dest && Directory.Exists(dest))
            File.WriteAllBytes(Path.Combine(dest, $"certificado-ficticio-{giro}.pdf"), bytes);
    }
    [Fact]
    public void Prancha_revisada_na_vespera_recebe_a_data_da_assinatura_e_mantem_as_marcacoes_confirmadas()
    {
        using var pasta = Ambiente.PastaDeTeste("hora-da-prancha");
        using var certificado = Abrir(pasta, AssinaturaFicticia.Pfx("TEC FICTICIO", de: Quando.AddDays(-2), ate: Quando.AddDays(1)));
        var caminho = Path.Combine(pasta, "Planta.pdf");
        File.WriteAllBytes(caminho, AssinaturaFicticia.Pdf(2, comLinha: false).Bytes);
        var antes = Quando.AddDays(-1);
        var entrada = App.PranchaAprovacao.Abrir(caminho, antes);
        entrada.Peticao = "PET-ORIGINAL";
        entrada.Folhas[0].Alterar(() => entrada.Folhas[0].TemCarimbo = true);
        entrada.Folhas[0].GirarCarimbo();
        var previa = CarimboAprovado.DesenharLote(entrada.Original, entrada.Marcacoes(), entrada.Peticao, certificado, antes);
        var lote = new App.LoteAprovacao([entrada]).PrepararEmissao(pasta,
            new Dictionary<App.PranchaAprovacao, byte[]> { [entrada] = previa });
        entrada.Peticao = "PET-ALTERADA";
        entrada.Folhas[0].Desfazer();
        var item = Assert.Single(lote.Itens);
        Assert.Equal(0, entrada.Folhas[0].RotacaoSelo);
        Assert.Equal(90, Assert.Single(item.Marcas).RotacaoCarimbo);
        var bytes = item.Assinar(certificado, Quando, true, null);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
        foreach (var pagina in pdf.GetPages())
        {
            Assert.Single(Regex.Matches(pagina.Text, "ASSINATURA DIGITAL, "));
            Assert.Contains($"ASSINATURA DIGITAL, {Quando:dd/MM/yyyy HH:mm:ss}.", pagina.Text);
            Assert.DoesNotContain($"{antes:dd/MM/yyyy}", pagina.Text);
        }
        Assert.Contains("PET-ORIGINAL", pdf.GetPage(1).Text);
        var letra = pdf.GetPage(1).Letters[pdf.GetPage(1).Text.IndexOf("PET-ORIGINAL", StringComparison.Ordinal)];
        Assert.True(letra.EndBaseLine.Y < letra.StartBaseLine.Y);
        Assert.Contains($"{Quando:dd/MM/yyyy} às {Quando:HH:mm}", pdf.GetPage(1).Text);
        File.WriteAllBytes(caminho, [42]);
        Assert.ThrowsAny<IOException>(() => item.Assinar(certificado, Quando, true, null));
    }

    [Fact]
    public void Rodape_abre_prancha_com_metadado_de_produtor_fora_do_padrao()
    {
        var bytes = AssinaturaFicticia.Pdf(2, comLinha: false).Bytes;
        var origem = Encoding.Latin1.GetString(bytes);
        // Troca apenas o tipo de /Producer sem deslocar a tabela xref do PDF.
        var produtor = Regex.Match(origem, @"/Producer\s*\((?:\\.|[^)])*\)");
        Assert.True(produtor.Success, "O PDF de teste deve conter /Producer.");
        var diferente = Encoding.Latin1.GetBytes(origem.Replace(produtor.Value,
            "/Producer 42".PadRight(produtor.Length), StringComparison.Ordinal));
        var preparada = CertificacaoPrancha.AplicarRodapeInstitucional(diferente, Quando);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(preparada);
        Assert.Equal(2, pdf.NumberOfPages);
        Assert.All(pdf.GetPages(), p => Assert.Contains("PROJETO APROVADO EM", p.Text));
        Assert.Contains("/Producer 42", Encoding.Latin1.GetString(diferente));
    }

    [Fact]
    public void Rodape_institucional_cabe_na_margem_de_todas_as_paginas_e_a_assinatura_admite_coassinatura()
    {
        using var pasta = Ambiente.PastaDeTeste("rodape-coassinatura");
        using var setor = Abrir(pasta, AssinaturaFicticia.Pfx("SETOR FICTICIO", de: Quando.AddDays(-1), ate: Quando.AddYears(1)));
        var basePdf = AssinaturaFicticia.Pdf(4, comLinha: false).Bytes;
        using var entrada = PdfReader.Open(new MemoryStream(basePdf), PdfDocumentOpenMode.Modify);
        for (var i = 0; i < entrada.PageCount; i++)
        {
            var folha = entrada.Pages[i];
            folha.CropBox = new PdfRectangle(new XRect(15, 25, 500, 700));
            folha.Rotate = 90 * i;
            folha.Elements.SetReal("/UserUnit", i % 2 + 1);
        }
        using var original = new MemoryStream();
        entrada.Save(original);
        var preparada = CertificacaoPrancha.AplicarRodapeInstitucional(original.ToArray(), Quando);
        var marcada = CarimboAprovado.Desenhar(preparada, 0, 20, 60, "TESTE", setor, Quando);
        var assinada = CarimboAprovado.Assinar(marcada, 0, setor, Quando).Pdf;
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(assinada);
        foreach (var pagina in pdf.GetPages())
        {
            Assert.Single(Regex.Matches(pagina.Text, "ASSINATURA DIGITAL, "));
            Assert.Contains($"PROJETO APROVADO EM {Quando:dd/MM/yyyy}.", pagina.Text);
            Assert.Contains("OU ADULTERADO APÓS APROVADO.", pagina.Text);
            var logo = Assert.Single(pagina.GetImages(), imagem => imagem.WidthInSamples == 1771 && imagem.HeightInSamples == 578);
            // O rodapé é transparente. Medir pela marca, já na orientação visível da página.
            var unidade = (pagina.Number - 1) % 2 + 1;
            var larguraVisivel = (unidade == 1 ? 500 : 700) * unidade;
            var mmPorUnidade = larguraVisivel / pagina.Width * 25.4 / 72;
            var fundos = pagina.Paths.Where(p => p.IsFilled).Select(p => p.GetBoundingRectangle());
            Assert.DoesNotContain(fundos, r => r.HasValue && r.Value.Width > r.Value.Height * 10
                && Math.Abs(r.Value.Right - pagina.Width) * mmPorUnidade < 0.01);
            var altura = logo.BoundingBox.Height * mmPorUnidade * 28 / 21.21;
            var margem = logo.BoundingBox.Bottom * mmPorUnidade - 3.395 * altura / 28;
            Assert.Equal(9, altura, 2);
            Assert.Equal(0.5, margem, 2);
            Assert.Equal(9.5, margem + altura, 2);
        }
        using var estrutura = PdfReader.Open(new MemoryStream(assinada), PdfDocumentOpenMode.Import);
        var marca = Assert.Single(estrutura.Internals.GetAllObjects().OfType<PdfDictionary>(),
            obj => obj.Elements.GetName("/Subtype") == "/Image" && obj.Elements.GetInteger("/Width") == 1771);
        var mascara = marca.Elements.GetArray("/Mask")!;
        Assert.Equal(new[] { 244, 255, 244, 255, 244, 255 }, Enumerable.Range(0, 6).Select(i => mascara.Elements.GetInteger(i)));
        var catalogo = estrutura.Internals.Catalog;
        Assert.False(catalogo.Elements.ContainsKey("/Perms"));
        var campos = catalogo.Elements.GetDictionary("/AcroForm")!.Elements.GetArray("/Fields")!;
        Assert.Single(campos.Elements);
        var campo = campos.Elements.GetDictionary(0)!;
        Assert.False(campo.Elements.ContainsKey("/Lock"));
        Assert.False(campo.Elements.GetDictionary("/V")!.Elements.ContainsKey("/Reference"));
        var (conteudo, der, _) = AssinaturaFicticia.Extrair(assinada);
        var cms = new SignedCms(new ContentInfo(conteudo), detached: true);
        cms.Decode(der);
        cms.CheckSignature(verifySignatureOnly: true);
        Assert.Equal(setor.Certificado.Thumbprint, cms.SignerInfos[0].Certificate!.Thumbprint);
    }

    [Fact]
    public void Lote_de_pranchas_mantem_cada_marca_na_sua_folha_e_assina_uma_vez()
    {
        using var pasta = Ambiente.PastaDeTeste("lote-pranchas");
        using var c = Abrir(pasta, AssinaturaFicticia.Pfx(de: Quando.AddDays(-1), ate: Quando.AddYears(1)));
        using var original = PdfReader.Open(new MemoryStream(AssinaturaFicticia.Pdf(4, comLinha: false).Bytes), PdfDocumentOpenMode.Modify);
        original.Pages[1].Rotate = 90;
        original.Pages[1].CropBox = new PdfRectangle(new XRect(15, 25, 500, 700));
        using var memoria = new MemoryStream();
        original.Save(memoria);
        var bytes = memoria.ToArray();
        var hash = SHA256.HashData(bytes);
        var desenhada = CarimboAprovado.DesenharLote(bytes, [
            // O bloco vai até o pé da folha, mas só as primeiras linhas estão ocupadas.
            new(0, true, 20, 380, new XRect(20, 220, 320, 600), [new("NotaA", "")]),
            // Só cabe com a rotação e o tamanho escolhido nesta folha.
            new(1, true, 560, 15, new XRect(80, 210, 250, 180), [new("NotaB", "")], 108),
            new(3, false, 0, 0, new XRect(80, 160, 200, 160), [new("NotaD", "")])
        ], "LOTE-42", c, Quando);
        Assert.Equal(hash, SHA256.HashData(bytes));
        var assinada = CarimboAprovado.Assinar(desenhada, 1, c, Quando).Pdf;
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(assinada);
        Assert.Equal(4, pdf.NumberOfPages);
        foreach (var pagina in pdf.GetPages())
        {
            Assert.Equal(pagina.Number <= 2 ? 1 : 0, Regex.Matches(pagina.Text, "LOTE-42").Count);
            var notas = pagina.GetWords().Where(p => p.Text.StartsWith("Nota", StringComparison.Ordinal)).ToArray();
            if (pagina.Number == 3) Assert.Empty(notas);
            else Assert.Equal("Nota" + "ABCD"[pagina.Number - 1], Assert.Single(notas).Text);
        }
        Assert.Single(Regex.Matches(Encoding.Latin1.GetString(assinada), "/ByteRange"));
        var (conteudo, der, _) = AssinaturaFicticia.Extrair(assinada);
        var cms = new SignedCms(new ContentInfo(conteudo), detached: true);
        cms.Decode(der);
        cms.CheckSignature(verifySignatureOnly: true);
        Assert.Throws<ArgumentException>(() => CarimboAprovado.DesenharLote(assinada, [new(0, true, 30, 40, null, [])], "LOTE-42", c, Quando));
    }

    [Fact]
    public void Cada_carimbo_gira_com_peticao_e_visto_sem_girar_as_observacoes_ou_a_folha()
    {
        using var pasta = Ambiente.PastaDeTeste("giro-carimbos");
        using var c = Abrir(pasta, AssinaturaFicticia.Pfx(de: Quando.AddDays(-1), ate: Quando.AddYears(1)));
        using var original = new PdfSharp.Pdf.PdfDocument();
        var marcas = new List<MarcacaoAprovacao>();
        foreach (var giroFolha in new[] { 0, 90, 180, 270 })
        foreach (var giroSelo in new[] { 0, 90, 180, 270 })
        {
            var folha = original.AddPage();
            folha.CropBox = new PdfRectangle(new XRect(15, 25, 500, 700));
            folha.Rotate = giroFolha;
            marcas.Add(new(marcas.Count, true, 60, 80, new XRect(50, 310, 250, 150), [new("NotaFixa", "")], 180, giroSelo));
        }
        using var memoria = new MemoryStream();
        original.Save(memoria);
        var previa = CarimboAprovado.DesenharLote(memoria.ToArray(), marcas, "GIRO42", c, Quando);
        var assinada = CarimboAprovado.Assinar(previa, 0, c, Quando).Pdf;
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(assinada);
        Assert.Equal(16, pdf.NumberOfPages);
        foreach (var pagina in pdf.GetPages())
        {
            var marca = marcas[pagina.Number - 1];
            var palavras = pagina.GetWords().ToArray();
            var nota = Assert.Single(palavras, p => p.Text == "NotaFixa").Letters[0];
            Assert.True(nota.EndBaseLine.X > nota.StartBaseLine.X);
            Assert.Equal(nota.StartBaseLine.Y, nota.EndBaseLine.Y, 3);
            // Volte à orientação da arte para medir os campos em todas as combinações de giros.
            (double X, double Y) NaArte(double x, double y)
            {
                x -= marca.X;
                y = pagina.Height - y - marca.Y;
                var altura = CarimboAprovado.AlturaPara(marca.LarguraCarimbo);
                return marca.RotacaoCarimbo switch
                {
                    0 => (x, y),
                    90 => (y, altura - x),
                    180 => (marca.LarguraCarimbo - x, altura - y),
                    _ => (marca.LarguraCarimbo - y, x)
                };
            }
            // A faixa vetorial permanece no mesmo lugar, independentemente do giro da folha ou do carimbo.
            var aprovado = pagina.Letters.SkipWhile(l => l.Value != "A" || l.FontSize != 54).Take(8).ToList();
            Assert.Equal("APROVADO", string.Concat(aprovado.Select(l => l.Value)));
            var inicioFaixa = NaArte(aprovado[0].StartBaseLine.X, aprovado[0].StartBaseLine.Y);
            var fator = marca.LarguraCarimbo / CarimboAprovado.LarguraArte;
            Assert.Equal(382 * fator, inicioFaixa.X, tolerance: 0.05);
            Assert.Equal(289 * fator, inicioFaixa.Y, tolerance: 0.05);
            foreach (var (texto, topo, baseY) in new[] { ("GIRO42", 385, 425), ("ASSINADO", 510, 658) })
            {
                // GetWords separa letras nas linhas verticais. Leia os glifos na ordem do fluxo do PDF.
                var letras = pagina.Letters.Select((_, i) => pagina.Letters.Skip(i).Take(texto.Length).ToArray())
                    .First(grupo => string.Concat(grupo.Select(l => l.Value)) == texto);
                Assert.Equal(texto, string.Concat(letras.Select(l => l.Value)));
                var inicio = NaArte(letras[0].StartBaseLine.X, letras[0].StartBaseLine.Y);
                var fim = NaArte(letras[^1].EndBaseLine.X, letras[^1].EndBaseLine.Y);
                var escala = marca.LarguraCarimbo / 1024;
                Assert.InRange(inicio.X, 449 * escala, 960 * escala);
                Assert.InRange(inicio.Y, topo * escala, baseY * escala);
                Assert.True(fim.X > inicio.X);
                Assert.Equal(inicio.Y, fim.Y, 3);
            }
        }
    }

    [Fact]
    public void Lote_de_pranchas_indica_a_folha_com_pendencia_e_permite_corrigir()
    {
        using var pasta = Ambiente.PastaDeTeste("lote-pendencias");
        using var c = Abrir(pasta, AssinaturaFicticia.Pfx(de: Quando.AddDays(-1), ate: Quando.AddYears(1)));
        var original = AssinaturaFicticia.Pdf(2, comLinha: false).Bytes;
        var primeira = new MarcacaoAprovacao(0, true, 20, 20, null, []);
        var segunda = new MarcacaoAprovacao(1, true, 20, 20, new XRect(20, 210, 250, 200), [new("Nota", "")]);
        byte[] Desenhar(params MarcacaoAprovacao[] marcas) => CarimboAprovado.DesenharLote(original, marcas, "LOTE-42", c, Quando);
        void Falha(MarcacaoAprovacao invalida, string trecho)
        {
            var erro = Assert.Throws<MarcacaoInvalidaException>(() => Desenhar(primeira, invalida));
            Assert.Equal(invalida.Pagina, erro.Pagina);
            Assert.Contains(trecho, erro.Message, StringComparison.OrdinalIgnoreCase);
        }
        Falha(segunda with { Bloco = new XRect(200, 160, 250, 200) }, "sobrep");
        Falha(segunda with { RotacaoCarimbo = 90 }, "sobrep");
        Falha(segunda with { RotacaoCarimbo = 45 }, "rotação");
        Falha(segunda with { RotacaoCarimbo = 270, Y = 650 }, "caber");
        // A lateral direita fica livre após o giro do carimbo.
        Desenhar(primeira, segunda with { RotacaoCarimbo = 270, Bloco = new XRect(200, 160, 250, 200) });
        Falha(segunda with { Bloco = new XRect(20, 210, 250, 8) }, "altura");
        Falha(segunda with { X = 570 }, "caber");
        Falha(segunda with { Bloco = null }, "espaço");
        Falha(segunda with { Pagina = 2 }, "página");
        Falha(primeira, "repetida");
        Assert.Throws<ArgumentException>(() => Desenhar());
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(Desenhar(primeira, segunda));
        Assert.All(pdf.GetPages(), p => Assert.Single(Regex.Matches(p.Text, "LOTE-42")));
    }

    [Fact]
    public void Assinatura_preserva_as_marcas_de_duas_paginas()
    {
        using var pasta = Ambiente.PastaDeTeste("carimbo-multiplo");
        using var c = Abrir(pasta, AssinaturaFicticia.Pfx(de: Quando.AddDays(-1), ate: Quando.AddYears(1)));
        var bytes = AssinaturaFicticia.Pdf(2, comLinha: false).Bytes;
        for (int pagina = 0; pagina < 2; pagina++)
            bytes = CarimboAprovado.Desenhar(bytes, pagina, 12, 12, "TESTE-42", c, Quando);
        for (int pagina = 0; pagina < 2; pagina++)
        {
            var folha = CarimboAprovado.DimensoesVisiveis(bytes)[pagina];
            bytes = CarimboAprovado.Desenhar(bytes, pagina, 0, 0, "TESTE-42", c, Quando,
                [new ObservacaoPrancha($"Nota individual {pagina + 1}", "")],
                new PdfSharp.Drawing.XRect(20, 240, folha.Largura - 20, folha.Altura - 240), incluirCarimbo: false);
        }
        var assinado = CarimboAprovado.Assinar(bytes, 1, c, Quando);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(assinado.Pdf);
        foreach (var pagina in pdf.GetPages())
        {
            Assert.Equal(2, pagina.Text.Split("TESTE-42").Length);
            Assert.Contains($"Nota individual {pagina.Number}", string.Join(" ", pagina.GetWords().Select(p => p.Text)));
        }
        var (conteudo, der, _) = AssinaturaFicticia.Extrair(assinado.Pdf);
        var cms = new SignedCms(new ContentInfo(conteudo), detached: true);
        cms.Decode(der);
        cms.CheckSignature(verifySignatureOnly: true);
    }

    [Theory]
    [InlineData("001AB", false)]
    [InlineData("00042", false)]
    [InlineData("9876", true)]
    public void Identificador_da_criacao_ou_pasta_legada_ate_o_pdf_emitido(string id, bool legado)
    {
        using var pasta = Ambiente.PastaDeTeste("id-ate-emissao");
        if (legado) Directory.CreateDirectory(Path.Combine(pasta, "2026", id + "-2026 - TESTE"));
        var (processo, criado) = CriacaoProcesso.Criar(pasta, id, 2026, "Teste");
        Assert.Equal(!legado, criado);
        var reaberto = Assert.Single(Processos.Listar(pasta, CancellationToken.None).Itens);
        Assert.Equal(processo.Pasta, reaberto.Pasta);
        Assert.True(Processos.Filtrar(reaberto, id));
        var original = Path.Combine(reaberto.Pasta, "Prancha.pdf");
        File.WriteAllBytes(original, AssinaturaFicticia.Pdf(1, comLinha: false).Bytes);
        var peticao = PeticaoDaPrancha.Identificar(original);
        Assert.Equal(id + "/2026", peticao);
        using var c = Abrir(pasta, AssinaturaFicticia.Pfx(de: Quando.AddDays(-1), ate: Quando.AddYears(1)));
        var visto = CarimboAprovado.Aplicar(File.ReadAllBytes(original), 0, 10, 10, peticao!, c, Quando);
        var destino = Path.Combine(reaberto.Pasta, "PRANCHA - APROVADO.PDF");
        File.WriteAllBytes(destino, visto.Pdf);
        using var estrutura = PdfReader.Open(destino, PdfDocumentOpenMode.Import);
        var catalogo = estrutura.Internals.Catalog;
        Assert.False(catalogo.Elements.ContainsKey("/Perms"));
        var campos = catalogo.Elements.GetDictionary("/AcroForm")!.Elements.GetArray("/Fields")!;
        Assert.Single(campos.Elements);
        Assert.Equal("Visto do Analista Técnico", campos.Elements.GetDictionary(0)!.Elements.GetDictionary("/V")!.Elements.GetString("/Reason"));
        var (conteudo, der, _) = AssinaturaFicticia.Extrair(visto.Pdf);
        var assinatura = new SignedCms(new ContentInfo(conteudo), detached: true);
        assinatura.Decode(der);
        assinatura.CheckSignature(verifySignatureOnly: true);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(destino);
        Assert.Contains(id + "/2026", pdf.GetPage(1).Text);
    }

    [Fact]
    public void Carimbo_deixa_a_data_da_arte_em_branco_e_preserva_peticao_e_observacoes()
    {
        using var pasta = Ambiente.PastaDeTeste("carimbo-aprovado");
        using var c = Abrir(pasta, AssinaturaFicticia.Pfx(de: Quando.AddDays(-1), ate: Quando.AddYears(1)));
        var original = AssinaturaFicticia.Pdf(1, comLinha: false);
        var selecionadas = new[] { ObservacaoPrancha.Predefinidas[1], ObservacaoPrancha.Predefinidas[6],
            new ObservacaoPrancha("Exemplo de observação.", "Referência fictícia.") };
        var tamanho = Assert.Single(CarimboAprovado.DimensoesVisiveis(original.Bytes));
        var a = CarimboAprovado.Aplicar(original.Bytes, 0, 12, 12, "TESTE-42", c, Quando,
            selecionadas, new PdfSharp.Drawing.XRect(15, 230, tamanho.Largura - 15, Math.BitIncrement(tamanho.Altura) - 230));
        using var certificado = new MemoryStream(CertificacaoPrancha.Certificar(a, Quando, c, c.Certificado));
        using var conferido = PdfSharp.Pdf.IO.PdfReader.Open(certificado, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
        Assert.False(conferido.Pages[0].CropBox.IsZero);
        Assert.Equal("001AB/2099", PeticaoDaPrancha.Identificar(Path.Combine(pasta, "Peticao 001AB-2099 - ENSAIO.pdf")));
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(a.Pdf);
        var texto = string.Join(" ", pdf.GetPage(1).GetWords().Select(p => p.Text));
        Assert.Contains("TESTE-42", texto);
        // 2026-12-07: os campos dd/MM/aaaa da arte ficam em branco (a data só aparece no visto, junta: "dd/MM/aaaa").
        Assert.DoesNotContain(Quando.ToString("dd MM yyyy", CultureInfo.InvariantCulture), texto);
        Assert.Contains("OBSERVAÇÕES:", texto);
        Assert.Contains("cisterna", ObservacaoPrancha.Predefinidas[3].Texto);
        Assert.DoesNotContain("cisterna", texto);
        Assert.Contains("Exemplo", texto);
        var (conteudo, der, _) = AssinaturaFicticia.Extrair(a.Pdf);
        var cms = new SignedCms(new ContentInfo(conteudo), detached: true);
        cms.Decode(der);
        cms.CheckSignature(verifySignatureOnly: true);
    }
    [Theory]
    [InlineData(1, 300)]
    [InlineData(2, 180)]
    [InlineData(3, 640)]
    public void a_aparencia_fica_logo_acima_da_linha_de_assinatura_na_pagina_em_que_ela_cai(int paginas, double baseDaLinha)
    {
        using var pasta = Ambiente.PastaDeTeste("assinatura-aparencia");
        using var c = Abrir(pasta, AssinaturaFicticia.Pfx(de: Quando.AddDays(-1), ate: Quando.AddYears(1)));
        var pdf = AssinaturaFicticia.Pdf(paginas, baseDaLinha);
        var logo = AssinaturaPdf.LogoDoDespacho(PreenchimentoDocxTestes.Modelo(TipoDespacho.Correcao));
        Assert.NotNull(logo);

        var a = AssinaturaPdf.Assinar(pdf.Bytes, c, Quando, logo);

        // O retângulo esperado: a largura da linha, a altura na proporção fixa, a base logo acima dos traços.
        var (pagina, r, campo) = AssinaturaFicticia.Campo(a.Pdf);
        Assert.Equal(pdf.PaginaDaLinha, pagina);
        Assert.Equal(pdf.PaginaDaLinha, a.Local.Pagina);
        Assert.InRange(r.X1, pdf.EsquerdaPt - 1.5, pdf.EsquerdaPt + 1.5);
        Assert.InRange(r.Width, pdf.LarguraPt - 3, pdf.LarguraPt + 0.5);
        Assert.Equal(r.Width * AssinaturaPdf.AlturaPorLargura, r.Height, 1);
        var baseNoPdf = pdf.AlturaPaginaPt - pdf.BaseDaLinhaPt; // a base da linha, na origem do PDF
        // O traço fica um pouco abaixo da base do texto; a aparência começa 1,5 pt acima do alto do traço: nunca por cima do nome (abaixo).
        Assert.InRange(r.Y1, baseNoPdf - 2.5, baseNoPdf + 2);
        Assert.Equal(a.Local.XPt, r.X1, 2);
        Assert.Equal(a.Local.YPt, r.Y1, 2);
        Assert.Equal(a.Local.LarguraPt, r.Width, 2);
        Assert.Equal(a.Local.AlturaPt, r.Height, 2);

        // O selo, com o texto e a logomarca, fica dentro do campo sem ser desenhado por ele.
        using var doc = UglyToad.PdfPig.PdfDocument.Open(a.Pdf);
        var folha = doc.GetPage(pagina + 1);
        Assert.Single(folha.GetImages());
        var selo = folha.GetWords().Where(palavra => palavra.BoundingBox.Left >= r.X1 - 0.5
            && palavra.BoundingBox.Right <= r.X2 + 0.5 && palavra.BoundingBox.Bottom >= r.Y1 - 0.5
            && palavra.BoundingBox.Top <= r.Y2 + 0.5);
        Assert.Equal("Assinado de forma digital por " + AssinaturaFicticia.Titular + " Dados: 2031.03.10 13:38:45 -03'00'",
            string.Join(" ", selo.Select(palavra => palavra.Text)));
        var ap = campo.Elements.GetDictionary("/AP")!.Elements.GetDictionary("/N")!;
        Assert.DoesNotMatch(@"\b(?:Tj|TJ|Do)\b", Encoding.Latin1.GetString(ap.Stream!.UnfilteredValue));
    }

    [Fact]
    public void as_frases_da_aparencia_sao_as_da_assinatura_visivel_padrao()
    {
        Assert.Equal(new[] { "Assinado de forma digital por " + AssinaturaFicticia.Titular, "Dados: 2031.03.10 13:38:45 -03'00'" },
            AssinaturaPdf.Frases(AssinaturaFicticia.Titular, Quando));
        Assert.Equal("Dados: 2031.03.10 16:38:45 +00'00'", AssinaturaPdf.Frases("X", Quando.ToUniversalTime())[1]);
        Assert.Equal("Dados: 2031.03.10 22:08:45 +05'30'", AssinaturaPdf.Frases("X", Quando.ToOffset(new TimeSpan(5, 30, 0)))[1]);
    }

    [Fact]
    public void pdf_sem_linha_de_assinatura_nao_e_assinado()
    {
        using var pasta = Ambiente.PastaDeTeste("assinatura-sem-linha");
        using var c = Abrir(pasta, AssinaturaFicticia.Pfx(de: Quando.AddDays(-1), ate: Quando.AddYears(1)));

        var e = Assert.Throws<AssinaturaDigitalException>(() => AssinaturaPdf.Assinar(AssinaturaFicticia.Pdf(comLinha: false).Bytes, c, Quando, null));
        Assert.Equal(AssinaturaPdf.SemLinha, e.Message);
        Assert.Throws<AssinaturaDigitalException>(() => AssinaturaPdf.Localizar([1, 2, 3]));
    }

    [Fact]
    public void a_logomarca_e_a_faixa_do_cabecalho_do_despacho_recortada()
    {
        foreach (var t in new[] { TipoDespacho.Correcao, TipoDespacho.Aprovacao })
        {
            var docx = PreenchimentoDocx.Preencher(PreenchimentoDocxTestes.Modelo(t), PreenchimentoDocxTestes.Final(t));
            var logo = AssinaturaPdf.LogoDoDespacho(docx);
            Assert.NotNull(logo);
            Assert.Equal(0x89, logo!.Imagem[0]); // PNG
            // O recorte fica no meio da faixa (o brasão com o nome), sem as faixas coloridas das pontas.
            Assert.InRange(logo.CorteEsquerdo, 0.36, 0.3872);
            Assert.InRange(1 - logo.CorteDireito, 0.6266, 0.6474);
            Assert.InRange(logo.CorteTopo, 0.25, 0.3333);
            Assert.Equal(0, logo.CorteBaixo);
        }
        Assert.Null(AssinaturaPdf.LogoDoDespacho([1, 2, 3]));
    }

    // ---------- na emissão ----------

    static AssinadorComCertificado Assinador(CertificadoAberto c) => new(c, () => Quando);

    [Fact]
    public void a_emissao_assina_o_pdf_e_o_recibo_registra_a_assinatura()
    {
        using var cena = new EmissaoDespachoTestes.Cena("assinatura-emissao");
        using var c = Abrir(cena.Pasta, AssinaturaFicticia.Pfx(de: Quando.AddDays(-1), ate: Quando.AddYears(1)));
        var pdf = AssinaturaFicticia.Pdf(2);

        var p = EmissaoDespacho.Preparar(cena.Final, cena.Modelo, cena.Trabalho, ConversorFalso.Com(pdf.Bytes), Assinador(c), CancellationToken.None);

        Assert.Empty(p.Erros);
        Assert.NotNull(p.Assinatura);
        Assert.Equal(AssinaturaFicticia.Titular, p.Assinatura!.Certificado.Titular);
        Assert.Equal(1, p.Assinatura.Local.Pagina);
        Assert.Equal(2, p.Paginas);
        Assert.NotEqual(pdf.Bytes, p.Pdf); // o PDF que se confere e que se grava é o assinado
        AssinaturaFicticia.Extrair(p.Pdf!);
        // A aparência leva a logomarca do cabeçalho do próprio despacho.
        using (var pdfAssinado = UglyToad.PdfPig.PdfDocument.Open(p.Pdf!))
            Assert.Single(pdfAssinado.GetPage(p.Assinatura.Local.Pagina + 1).GetImages());

        var e = cena.Gravar(p, new[] { 1, 2 });
        Assert.Equal(p.Pdf, File.ReadAllBytes(e.Pdf!));
        var r = ReciboDespacho.Ler(e.Recibo);
        Assert.Equal(DocxFicticio.Sha(p.Pdf!), (string?)r["pdf"]!["sha256"]);
        var a = r["pdf"]!["assinatura_digital"]!;
        Assert.Equal("2031-03-10T16:38:45Z", (string?)a["assinado_em"]);
        Assert.Equal(c.Certificado.Thumbprint, (string?)a["certificado_sha1"]);
        Assert.Equal(2, (int)a["pagina"]!);
        // Nada do titular nem da senha no recibo.
        var recibo = File.ReadAllText(e.Recibo);
        Assert.DoesNotContain("00000000000", recibo, StringComparison.Ordinal);
        Assert.DoesNotContain(AssinaturaFicticia.Senha, recibo, StringComparison.Ordinal);
    }

    [Fact]
    public void sem_assinador_o_despacho_sai_como_antes()
    {
        using var cena = new EmissaoDespachoTestes.Cena("assinatura-sem");
        var pdf = AssinaturaFicticia.Pdf(2);

        var p = cena.Preparar(ConversorFalso.Com(pdf.Bytes));

        Assert.Empty(p.Erros);
        Assert.Null(p.Assinatura);
        Assert.Equal(pdf.Bytes, p.Pdf);
        var e = cena.Gravar(p, new[] { 1, 2 });
        Assert.Null(ReciboDespacho.Ler(e.Recibo)["pdf"]!["assinatura_digital"]);
    }

    [Fact]
    public void assinatura_que_falha_nao_deixa_gravar_nada()
    {
        using var cena = new EmissaoDespachoTestes.Cena("assinatura-falha");
        // Certificado vencido na hora da assinatura; e um PDF sem a linha de assinatura.
        using var vencido = Abrir(cena.Pasta, AssinaturaFicticia.Pfx(de: new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), ate: new DateTimeOffset(2021, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        using var valido = Abrir(cena.Pasta, AssinaturaFicticia.Pfx(de: Quando.AddDays(-1), ate: Quando.AddYears(1)));
        var antes = RelatorioFicticio.Retrato(cena.Arvore.Raiz);

        var p1 = EmissaoDespacho.Preparar(cena.Final, cena.Modelo, cena.Trabalho, ConversorFalso.Com(AssinaturaFicticia.Pdf(2).Bytes), Assinador(vencido), CancellationToken.None);
        var p2 = EmissaoDespacho.Preparar(cena.Final, cena.Modelo, cena.Trabalho + "-2", ConversorFalso.Com(AssinaturaFicticia.Pdf(2, comLinha: false).Bytes), Assinador(valido), CancellationToken.None);

        Assert.Contains("venceu em", Assert.Single(p1.Erros), StringComparison.Ordinal);
        Assert.Equal(AssinaturaPdf.SemLinha, Assert.Single(p2.Erros));
        foreach (var p in new[] { p1, p2 })
        {
            Assert.Null(p.Pdf);
            Assert.Null(p.Assinatura);
            Assert.False(Pmvni.App.FluxoNovoDespacho.PodeGravar(p, Array.Empty<int>()));
            Assert.Throws<InvalidOperationException>(() => cena.Gravar(p, null));
        }
        // Nada na pasta do processo: nem DOCX, nem PDF, nem recibo, nem a pasta da etapa.
        Assert.Equal(antes, RelatorioFicticio.Retrato(cena.Arvore.Raiz));
        Assert.False(Directory.Exists(cena.Etapa.Pasta));
    }

    [Fact]
    public void senha_errada_para_antes_de_gerar_e_nada_e_gravado()
    {
        using var cena = new EmissaoDespachoTestes.Cena("assinatura-senha-errada");
        var pfx = AssinaturaFicticia.GravarPfx(cena.Pasta, AssinaturaFicticia.Pfx());
        var antes = RelatorioFicticio.Retrato(cena.Arvore.Raiz);
        var conv = ConversorFalso.Com(AssinaturaFicticia.Pdf(2).Bytes);

        // É assim que o app faz: o certificado é aberto (e a senha conferida) antes de gerar; com a senha errada, nem o DOCX é preparado.
        var e = Assert.Throws<AssinaturaDigitalException>(() =>
        {
            using var c = CertificadoDigital.AbrirArquivo(pfx, "senha-errada");
            EmissaoDespacho.Preparar(cena.Final, cena.Modelo, cena.Trabalho, conv, Assinador(c), CancellationToken.None);
        });

        Assert.Equal("A senha do certificado não confere. Nada foi assinado nem gravado.", e.Message);
        Assert.Equal(0, conv.Chamadas);
        Assert.False(Directory.Exists(cena.Trabalho));
        Assert.Equal(antes, RelatorioFicticio.Retrato(cena.Arvore.Raiz));
        Assert.False(Directory.Exists(cena.Etapa.Pasta));
    }

    /// <summary>No PDF do LibreOffice real (só com <c>PMVNI_TESTES_LIBREOFFICE=1</c>): a assinatura visível fica acima da linha,
    /// abaixo da data ou do cabeçalho da folha seguinte, sem cobrir texto. Com <c>PMVNI_TESTES_GUARDAR_PDF</c> (uma
    /// pasta), o PDF assinado fica lá para ser aberto no leitor.</summary>
    [FatoComLibreOffice]
    public void no_pdf_do_libreoffice_a_assinatura_fica_entre_a_data_e_a_linha()
    {
        var kit = Ambiente.ExigirKit();
        var modelos = RegistroModelos.Ler(kit).Modelos;
        var raiz = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".pmvni-fid", "as-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(raiz);
        try
        {
            var conv = new ConversorLibreOffice(ConversorLibreOffice.Localizar(), TimeSpan.FromMinutes(4), Path.Combine(raiz, "lo"));
            var agora = DateTimeOffset.Now;
            using var c = CertificadoDigital.AbrirArquivo(AssinaturaFicticia.GravarPfx(raiz, AssinaturaFicticia.Pfx()), AssinaturaFicticia.Senha);
            var n = 0;
            foreach (var (tipo, exigencias) in new[] { (TipoDespacho.Correcao, 2), (TipoDespacho.Correcao, 4), (TipoDespacho.Correcao, 60), (TipoDespacho.Aprovacao, 0) })
            {
                var p = EmissaoDespacho.Preparar(PreenchimentoDocxTestes.Final(tipo, exigencias), modelos.Single(m => m.Tipo == tipo),
                    Path.Combine(raiz, "t" + (++n).ToString(CultureInfo.InvariantCulture)), conv, new AssinadorComCertificado(c, () => agora), CancellationToken.None);
                Assert.Empty(p.Erros);
                Assert.True(p.Pdf is not null, p.MensagemSemPdf);
                var local = p.Assinatura!.Local;
                Assert.Equal(p.Paginas!.Value - 1, local.Pagina); // o fecho está sempre na última página

                var (conteudo, der, _) = AssinaturaFicticia.Extrair(p.Pdf!);
                var cms = new SignedCms(new ContentInfo(conteudo), detached: true);
                cms.Decode(der);
                cms.CheckSignature(verifySignatureOnly: true);

                using var doc = UglyToad.PdfPig.PdfDocument.Open(p.Pdf!);
                var pagina = doc.GetPage(local.Pagina + 1);
                var palavras = pagina.GetWords().Where(w => w.Text.Trim().Length > 0).ToList();
                var linha = palavras.Single(w => w.Text.StartsWith("__________", StringComparison.Ordinal)).BoundingBox;
                // Com a largura da linha, logo acima dela. O fecho pode passar à folha seguinte.
                Assert.InRange(local.XPt, linha.Left - 1, linha.Left + 1);
                Assert.InRange(local.LarguraPt, linha.Width - 2, linha.Width + 1);
                Assert.InRange(local.LarguraPt, 235, 255);
                Assert.Equal(local.LarguraPt * AssinaturaPdf.AlturaPorLargura, local.AlturaPt, 3);
                Assert.InRange(local.YPt - linha.Top, 0.5, 3);
                var topo = local.YPt + local.AlturaPt;
                var data = palavras.Where(w => w.Text == "Imigrante/ES,").MinBy(w => w.BoundingBox.Bottom);
                if (data is not null)
                    Assert.True(topo < data.BoundingBox.Bottom - 2, "a assinatura visível encosta na data");
                else
                {
                    Assert.True(pagina.Number > 1, "falta a data do fecho na primeira folha");
                    Assert.Contains(doc.GetPage(pagina.Number - 1).GetWords(), w => w.Text == "Imigrante/ES,");
                    var folga = pagina.Height - topo - LayoutDespacho.Ler(p.Docx).FimDoCabecalhoPt;
                    Assert.True(folga >= LayoutDespacho.FolgaCabecalhoPt, $"folga de {folga:F2} pt abaixo do cabeçalho");
                }
                // Nenhum texto da página fica debaixo da assinatura visível.
                var original = EmissaoDespacho.Preparar(PreenchimentoDocxTestes.Final(tipo, exigencias), modelos.Single(m => m.Tipo == tipo),
                    Path.Combine(raiz, "original" + n), conv, CancellationToken.None);
                Assert.Empty(original.Erros);
                using var semAssinatura = UglyToad.PdfPig.PdfDocument.Open(original.Pdf!);
                Assert.DoesNotContain(semAssinatura.GetPage(local.Pagina + 1).GetWords(), w => w.BoundingBox.Right > local.XPt && w.BoundingBox.Left < local.XPt + local.LarguraPt
                    && w.BoundingBox.Top > local.YPt && w.BoundingBox.Bottom < local.YPt + local.AlturaPt);
                // O nome continua logo abaixo da linha.
                Assert.Contains(palavras, w => w.Text == "SIDNEY" && w.BoundingBox.Top < linha.Bottom);

                if (Environment.GetEnvironmentVariable("PMVNI_TESTES_GUARDAR_PDF") is { Length: > 0 } guardar && Directory.Exists(guardar))
                    File.WriteAllBytes(Path.Combine(guardar, "assinado-" + tipo + "-" + exigencias.ToString(CultureInfo.InvariantCulture) + ".pdf"), p.Pdf!);
            }
        }
        finally
        {
            try { Directory.Delete(raiz, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            try { Directory.Delete(Path.GetDirectoryName(raiz)!); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
