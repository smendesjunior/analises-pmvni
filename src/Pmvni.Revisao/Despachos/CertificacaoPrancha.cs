using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace Pmvni.Revisao;

public static class CertificacaoPrancha
{
    public const string Razao = "Gerado pela Prefeitura Municipal de Venda Nova do Imigrante";
    const string Recurso = "Pmvni.CertificadoEmissaoLocal.cer";

    public static X509Certificate2 CertificadoPublico()
    {
        using var fluxo = typeof(CertificacaoPrancha).Assembly.GetManifestResourceStream(Recurso)
            ?? throw new InvalidOperationException("Certificado público institucional ausente.");
        using var bytes = new MemoryStream();
        fluxo.CopyTo(bytes);
        return X509CertificateLoader.LoadCertificate(bytes.ToArray());
    }

    // 2026-12-05: as mesmas vias do instalador do kit. Z: pode estar mapeada para \pmvni\Obras (Z:\Engenharia\...) ou já para
    // \pmvni\Obras\Engenharia (Z:\KIT...), e o nome do servidor pode falhar quando o IP responde (O: e 172.16.100.210).
    internal static readonly string[] KitsNaRede =
    [
        @"Z:\Engenharia\KIT DE TREINAMENTO DE IA (PMVNI)",
        @"Z:\KIT DE TREINAMENTO DE IA (PMVNI)",
        @"\\srv-fileserver.PMVNI.PREF\pmvni\Obras\Engenharia\KIT DE TREINAMENTO DE IA (PMVNI)",
        @"O:\KIT DE TREINAMENTO DE IA (PMVNI)",
        @"\\172.16.100.210\pmvni\Obras\Engenharia\KIT DE TREINAMENTO DE IA (PMVNI)",
    ];

    static IEnumerable<string> PacotesNaRede() => KitsNaRede.SelectMany(raiz => new[]
    {
        Path.Combine(raiz, "09 - CERTIFICADO DE EMISSAO", "PMVNI-Emissao.pfx"),
        Path.Combine(raiz, "Certificado de emissão", "PMVNI-Emissao.pfx"),
    });

    /// <summary>O primeiro pacote de emissão achado na rede (o de Z: quando nenhum responde, para a mensagem).</summary>
    public static string PacoteRede => PacotesNaRede().FirstOrDefault(File.Exists) ?? PacotesNaRede().First();

    public static bool DisponivelNesteWindows()
    {
        using var publico = CertificadoPublico();
        try
        {
            using var instalado = CertificadoDigital.AbrirDoWindows(publico.Thumbprint);
            return instalado.Certificado.RawData.AsSpan().SequenceEqual(publico.RawData);
        }
        catch (AssinaturaDigitalException) { return false; }
    }

    /// <summary>Os pacotes de emissão que existem: o da rede (Z:) e o da cópia local do kit.</summary>
    public static IReadOnlyList<string> PacotesDisponiveis(string? kitLocal)
    {
        var lista = new List<string>();
        void Somar(string caminho) { try { if (File.Exists(caminho) && !lista.Contains(caminho, StringComparer.OrdinalIgnoreCase)) lista.Add(caminho); } catch (IOException) { } }
        // A cópia local primeiro (rápida e sem rede); depois a primeira via da rede que responder.
        if (!string.IsNullOrWhiteSpace(kitLocal)) Somar(Path.Combine(kitLocal, "09 - CERTIFICADO DE EMISSAO", "PMVNI-Emissao.pfx"));
        if (PacotesNaRede().FirstOrDefault(File.Exists) is { } rede) Somar(rede);
        return lista;
    }

    /// <summary>2026-12-05: instala o certificado de emissão sem perguntar nada quando a pasta do pacote tem a senha de inscrição em
    /// <c>PMVNI-Emissao.senha</c> (gravada pela Engenharia na pasta do kit; nunca no código, que é público). Devolve se ficou instalado.</summary>
    public static bool InstalarAutomatico(string? kitLocal)
    {
        foreach (var pacote in PacotesDisponiveis(kitLocal))
        {
            var arquivoSenha = Path.Combine(Path.GetDirectoryName(pacote)!, "PMVNI-Emissao.senha");
            try
            {
                if (!File.Exists(arquivoSenha)) continue;
                var senha = File.ReadAllText(arquivoSenha).Trim();
                if (senha.Length == 0) continue;
                InstalarNesteWindows(senha, pacote);
                if (DisponivelNesteWindows()) return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or AssinaturaDigitalException) { }
        }
        return false;
    }

    public static void InstalarNesteWindows(string senha, string? caminhoPacote = null)
    {
        using var publico = CertificadoPublico();
        var pacote = File.ReadAllBytes(caminhoPacote ?? PacoteRede);
        using var teste = X509CertificateLoader.LoadPkcs12(pacote, senha, X509KeyStorageFlags.EphemeralKeySet);
        if (!teste.RawData.AsSpan().SequenceEqual(publico.RawData) || CertificadoDigital.Problema(teste, DateTimeOffset.Now) is not null)
            throw new AssinaturaDigitalException("O pacote do kit não corresponde ao certificado de emissão válido do aplicativo.");
        using var certificado = X509CertificateLoader.LoadPkcs12(pacote, senha,
            X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.UserKeySet);
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        store.Add(certificado);
    }

    /// <summary>Imprime o rodapé institucional nas páginas da via que ainda vai receber a primeira assinatura.</summary>
    public static byte[] AplicarRodapeInstitucional(byte[] pdf, DateTimeOffset quando)
    {
        const double ptPorMm = 72 / 25.4;
        using var entrada = new MemoryStream(pdf, writable: false);
        using var doc = PdfReader.Open(entrada, PdfDocumentOpenMode.Modify);
        CarimboAprovado.ValidarPranchaSemAssinatura(doc);
        // Alguns geradores de pranchas gravam /Producer como referência indireta,
        // número ou null. O PDFsharp exige texto direto ao preparar a gravação.
        // Normalize somente os metadados lidos por ele, na cópia em memória.
        foreach (var chave in new[] { "/Producer", "/Creator" })
        {
            var dados = doc.Info.Elements;
            var item = dados[chave];
            if (item is null or PdfString) continue;
            if (item is PdfSharp.Pdf.Advanced.PdfReference referencia) item = referencia.Value;
            if (item is PdfStringObject texto) dados.SetString(chave, texto.Value);
            else dados.Remove(chave);
        }
        var logo = CarregarLogo(doc);
        for (var i = 0; i < doc.PageCount; i++)
            AparenciaNoCanto(doc, doc.Pages[i], quando, logo, alturaFixa: 9 * ptPorMm, recuoInferior: 0.5 * ptPorMm, numeroPagina: i + 1);
        using var saida = new MemoryStream();
        doc.Save(saida);
        return saida.ToArray();
    }

    internal static byte[] Certificar(PdfAssinado visto, DateTimeOffset agora, CertificadoAberto titular, X509Certificate2 publico)
    {
        if (!titular.Certificado.RawData.AsSpan().SequenceEqual(publico.RawData))
            throw new AssinaturaDigitalException("A identidade do emissor diverge do certificado institucional.");
        if (CertificadoDigital.Problema(titular.Certificado, agora) is { } motivo) throw new AssinaturaDigitalException(motivo);
        using var cadeia = new X509Chain();
        cadeia.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        cadeia.ChainPolicy.CustomTrustStore.Add(publico);
        cadeia.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        cadeia.ChainPolicy.VerificationTime = agora.LocalDateTime;
        if (!cadeia.Build(titular.Certificado)) throw new AssinaturaDigitalException("A cadeia do emissor local é inválida.");

        using var entrada = new MemoryStream(visto.Pdf, writable: false);
        using var doc = PdfReader.Open(entrada, PdfDocumentOpenMode.Modify);
        var catalogo = doc.Internals.Catalog;
        var campos = catalogo.Elements.GetDictionary("/AcroForm")?.Elements.GetArray("/Fields");
        if (catalogo.Elements.ContainsKey("/Perms") || campos?.Elements.Count != 1)
            throw new AssinaturaDigitalException("A prancha precisa conter apenas o visto do analista antes da certificação.");
        var campoVisto = campos.Elements.GetDictionary(0);
        if (campoVisto?.Elements.GetDictionary("/V")?.Elements.GetString("/Reason") != "Visto do Analista Técnico")
            throw new AssinaturaDigitalException("O visto do analista não foi encontrado na prancha.");
        if (visto.Local.Pagina < 0 || visto.Local.Pagina >= doc.PageCount)
            throw new AssinaturaDigitalException("O visto do analista não foi encontrado na prancha.");
        var anotacoesVisto = doc.Pages[visto.Local.Pagina].Elements.GetArray("/Annots");
        var indices = Enumerable.Range(0, anotacoesVisto?.Elements.Count ?? 0)
            .Where(i => ReferenceEquals(anotacoesVisto!.Elements.GetDictionary(i), campoVisto)).ToList();
        if (indices.Count != 1) throw new AssinaturaDigitalException("O visto do analista não foi encontrado na prancha.");
        anotacoesVisto!.Elements.RemoveAt(indices[0]);
        campos.Elements.Clear();
        // A assinatura de certificação deve ser a primeira do PDF externo. A via exata
        // assinada pelo analista permanece verificável no anexo e a aparência na página.
        doc.AddEmbeddedFile("Prancha com visto digital do analista.pdf", new MemoryStream(visto.Pdf, writable: false));

        var sig = new PdfDictionary(doc);
        doc.Internals.AddObject(sig);
        sig.Elements.SetName("/Type", "/Sig");
        sig.Elements.SetName("/Filter", "/Adobe.PPKLite");
        sig.Elements.SetName("/SubFilter", "/ETSI.CAdES.detached");
        sig.Elements.SetString("/Reason", Razao);
        sig.Elements.SetString("/Name", titular.Info.Titular);
        sig.Elements.SetString("/M", "D:" + agora.UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "Z");
        var parametros = new PdfDictionary(doc);
        parametros.Elements.SetName("/Type", "/TransformParams");
        parametros.Elements.SetName("/V", "/1.2");
        parametros.Elements.SetInteger("/P", 1);
        var referencia = new PdfDictionary(doc);
        referencia.Elements.SetName("/Type", "/SigRef");
        referencia.Elements.SetName("/TransformMethod", "/DocMDP");
        referencia.Elements["/TransformParams"] = parametros;
        referencia.Elements["/Data"] = catalogo.Reference!;
        sig.Elements["/Reference"] = new PdfArray(doc, [referencia]);
        var permissoes = new PdfDictionary(doc);
        permissoes.Elements["/DocMDP"] = sig.Reference!;
        catalogo.Elements["/Perms"] = permissoes;

        // Marcadores únicos de comprimento fixo mantêm intactas as posições do xref.
        var marcador = "<" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16384)) + ">";
        const string faixa = "[0 1999999991 1999999992 1999999993]";
        sig.Elements["/Contents"] = new PdfLiteral(marcador);
        sig.Elements["/ByteRange"] = new PdfLiteral(faixa);
        var logo = CarregarLogo(doc);
        for (var i = 0; i < doc.PageCount - 1; i++)
            AparenciaNoCanto(doc, doc.Pages[i], agora, logo);
        var pagina = doc.Pages[doc.PageCount - 1];
        var rect = AparenciaNoCanto(doc, pagina, agora, logo);
        var widget = new PdfDictionary(doc);
        doc.Internals.AddObject(widget);
        widget.Elements.SetName("/Type", "/Annot");
        widget.Elements.SetName("/Subtype", "/Widget");
        widget.Elements.SetName("/FT", "/Sig");
        widget.Elements.SetString("/T", "CertificacaoInstitucional");
        widget.Elements.SetInteger("/F", 4);
        widget.Elements["/V"] = sig.Reference!;
        widget.Elements["/P"] = pagina.Reference!;
        widget.Elements["/Rect"] = rect;
        campos.Elements.Add(widget.Reference!);
        var anotacoes = pagina.Elements.GetArray("/Annots");
        if (anotacoes is null) pagina.Elements["/Annots"] = anotacoes = new PdfArray(doc);
        anotacoes.Elements.Add(widget.Reference!);
        using var saida = new MemoryStream();
        doc.Save(saida);
        var pdf = saida.ToArray();
        var pos = Unico(pdf, marcador);
        var fim = pos + marcador.Length;
        var byteRange = FormattableString.Invariant($"[0 {pos,10} {fim,10} {pdf.Length - fim,10}]");
        Encoding.ASCII.GetBytes(byteRange).CopyTo(pdf, Unico(pdf, faixa));
        var protegido = new byte[pdf.Length - marcador.Length];
        Array.Copy(pdf, protegido, pos);
        Array.Copy(pdf, fim, protegido, pos, pdf.Length - fim);
        var cms = new SignedCms(new ContentInfo(protegido), detached: true);
        var signatario = new CmsSigner(titular.Certificado) { DigestAlgorithm = new Oid("2.16.840.1.101.3.4.2.1"), IncludeOption = X509IncludeOption.EndCertOnly };
        signatario.SignedAttributes.Add(new AsnEncodedData(new Oid("1.2.840.113549.1.9.16.2.47"), AssinaturaPdf.CertificadoAssinanteV2(publico)));
        cms.ComputeSignature(signatario);
        var der = cms.Encode();
        if (der.Length * 2 > marcador.Length - 2) throw new AssinaturaDigitalException("Espaço insuficiente para a assinatura institucional.");
        pdf.AsSpan(pos + 1, marcador.Length - 2).Fill((byte)'0');
        Encoding.ASCII.GetBytes(Convert.ToHexString(der)).CopyTo(pdf, pos + 1);
        var verificacao = new SignedCms(new ContentInfo(protegido), detached: true);
        verificacao.Decode(der);
        verificacao.CheckSignature(true);
        return pdf;
    }

    static int Unico(byte[] pdf, string marcador)
    {
        var padrao = Encoding.ASCII.GetBytes(marcador);
        int pos = pdf.AsSpan().IndexOf(padrao);
        if (pos < 0 || pdf.AsSpan(pos + padrao.Length).IndexOf(padrao) >= 0)
            throw new AssinaturaDigitalException("Marcador de assinatura ambíguo no PDF.");
        return pos;
    }

    static PdfDictionary CarregarLogo(PdfDocument doc)
    {
        using var recurso = typeof(CertificacaoPrancha).Assembly.GetManifestResourceStream("Pmvni.LogoAssinatura.jpg")
            ?? throw new InvalidOperationException("Logo da assinatura institucional ausente.");
        using var dados = new MemoryStream();
        recurso.CopyTo(dados);
        var logo = new PdfDictionary(doc);
        doc.Internals.AddObject(logo);
        logo.Elements.SetName("/Type", "/XObject");
        logo.Elements.SetName("/Subtype", "/Image");
        logo.Elements.SetName("/Filter", "/DCTDecode");
        logo.Elements.SetName("/ColorSpace", "/DeviceRGB");
        logo.Elements.SetInteger("/BitsPerComponent", 8);
        logo.Elements.SetInteger("/Width", 1771);
        logo.Elements.SetInteger("/Height", 578);
        // Descartar o papel branco do JPEG, inclusive as pequenas variações da compressão.
        // A máscara vale apenas para o logotipo do rodapé, sem afetar a prancha ou o QR.
        logo.Elements["/Mask"] = new PdfArray(doc, [
            new PdfInteger(244), new PdfInteger(255), new PdfInteger(244),
            new PdfInteger(255), new PdfInteger(244), new PdfInteger(255)]);
        logo.CreateStream(dados.ToArray());
        return logo;
    }

    static PdfRectangle AparenciaNoCanto(PdfDocument doc, PdfPage pagina, DateTimeOffset agora, PdfDictionary logo,
        double? alturaFixa = null, double recuoInferior = 0, int numeroPagina = 0)
    {
        var geometria = new GeometriaPrancha(pagina);
        var maxX = geometria.Largura / 360;
        var maxY = (geometria.Altura - recuoInferior) / 28;
        var escalaY = alturaFixa.HasValue ? alturaFixa.Value / 28 : Math.Min(1, Math.Min(maxX, maxY));
        if (escalaY - maxY > 1e-8)
            throw new AssinaturaDigitalException($"A página {numeroPagina} é baixa demais para o rodapé institucional de 9 mm.");
        var escalaX = Math.Min(escalaY, maxX);
        var esquerda = geometria.Largura - 360 * escalaX;
        var origem = geometria.ParaPdf(esquerda, recuoInferior);
        var eixoX = geometria.ParaPdf(esquerda + escalaX, recuoInferior);
        var eixoY = geometria.ParaPdf(esquerda, recuoInferior + escalaY);
        var oposto = geometria.ParaPdf(geometria.Largura, recuoInferior + 28 * escalaY);
        var fonte = new PdfDictionary(doc);
        fonte.Elements.SetName("/Type", "/Font");
        fonte.Elements.SetName("/Subtype", "/Type1");
        fonte.Elements.SetName("/BaseFont", "/Helvetica");
        fonte.Elements.SetName("/Encoding", "/WinAnsiEncoding");
        var fontes = pagina.Resources.Elements.GetDictionary("/Font");
        if (fontes is null) pagina.Resources.Elements["/Font"] = fontes = new PdfDictionary(doc);
        string id = "/PMVNI" + Guid.NewGuid().ToString("N");
        fontes.Elements[id] = fonte;
        var objetos = pagina.Resources.Elements.GetDictionary("/XObject");
        if (objetos is null) pagina.Resources.Elements["/XObject"] = objetos = new PdfDictionary(doc);
        objetos.Elements[id] = logo.Reference!;
        var desenho = FormattableString.Invariant($"q {eixoX.X - origem.X:0.########} {eixoX.Y - origem.Y:0.########} {eixoY.X - origem.X:0.########} {eixoY.Y - origem.Y:0.########} {origem.X:0.########} {origem.Y:0.########} cm q 65 0 0 21.21 2 3.395 cm {id} Do Q 0 g BT {id} 7 Tf 72 16 Td (ASSINATURA DIGITAL, {agora:dd/MM/yyyy HH:mm:ss}. PROJETO APROVADO EM {agora:dd/MM/yyyy}.) Tj 0 -8 Td (NÃO DEVE SER DESCARACTERIZADO OU ADULTERADO APÓS APROVADO.) Tj ET Q");
        pagina.Contents.AppendContent().CreateStream(Encoding.Latin1.GetBytes(desenho));
        return new PdfRectangle(new PdfSharp.Drawing.XRect(Math.Min(origem.X, oposto.X), Math.Min(origem.Y, oposto.Y),
            Math.Abs(oposto.X - origem.X), Math.Abs(oposto.Y - origem.Y)));
    }
}
