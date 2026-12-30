using System.Globalization;
using PdfSharp.Drawing;
using PdfSharp.Pdf.IO;
using PdfSharp.Pdf;
using System.Text;

namespace Pmvni.Revisao;

/// <summary>Marcações em pontos da folha visível. X e Y são o canto da caixa após o giro horário,
/// e LarguraCarimbo é a largura da arte antes de girar. A página começa em zero.</summary>
public sealed record MarcacaoAprovacao(int Pagina, bool TemCarimbo, double X, double Y, XRect? Bloco,
    IReadOnlyList<ObservacaoPrancha> Observacoes, double LarguraCarimbo = CarimboAprovado.LarguraPt, int RotacaoCarimbo = 0);

public sealed class MarcacaoInvalidaException(int pagina, ArgumentException erro) : ArgumentException(erro.Message, erro)
{
    public int Pagina { get; } = pagina;
}

public static class CarimboAprovado
{
    public const int LarguraArte = 1024, AlturaArte = 850;
    public const double LarguraPt = 92 * 0.8 * 72 / 25.4;
    public const double AlturaPt = LarguraPt * AlturaArte / LarguraArte;

    // A URL alfanumérica do validador usa 33 módulos mais quatro de margem em cada lado.
    // A última coluna preta coincide com o fim da faixa APROVADO e da linha do visto (x = 960).
    const double ModuloQr = 4.25;
    const int Modulos = 33, MargemQr = 4;
    public const double QrLado = (Modulos + 2 * MargemQr) * ModuloQr / LarguraArte;
    public const double QrX = (960 - (Modulos + MargemQr) * ModuloQr) / LarguraArte;
    public const double QrY = 415.5 / LarguraArte - QrLado / 2;

    public static byte[] GerarQr(string url) => QRCoder.PngByteQRCodeHelper.GetQRCode(
        url, 16, [0, 0, 0], [255, 255, 255], QRCoder.QRCodeGenerator.ECCLevel.M, drawQuietZones: true);

    /// <summary>Altura do carimbo de <paramref name="largura"/> pontos, na proporção da arte oficial.</summary>
    public static double AlturaPara(double largura) => largura * AlturaPt / LarguraPt;

    /// <summary>Caixa visível e posição do canto de origem da arte dentro dela, em DIP ou pontos.
    /// O giro do carimbo é independente da rotação da própria página.</summary>
    public static (double Largura, double Altura, double OrigemX, double OrigemY) Caixa(double largura, int rotacao)
    {
        var altura = AlturaPara(largura);
        return rotacao switch
        {
            0 => (largura, altura, 0, 0),
            90 => (altura, largura, altura, 0),
            180 => (largura, altura, largura, altura),
            270 => (altura, largura, 0, largura),
            _ => throw new ArgumentException("Rotação do carimbo inválida.", nameof(rotacao))
        };
    }

    public static (double Largura, double Altura)[] DimensoesVisiveis(byte[] prancha)
    {
        using var entrada = new MemoryStream(prancha, writable: false);
        using var documento = PdfReader.Open(entrada, PdfDocumentOpenMode.Import);
        return Enumerable.Range(0, documento.PageCount).Select(indice =>
        {
            var geometria = new GeometriaPrancha(documento.Pages[indice]);
            return (geometria.Largura, geometria.Altura);
        }).ToArray();
    }

    // Coordenadas em pontos, a partir do canto superior esquerdo da folha.
    public static PdfAssinado Aplicar(byte[] prancha, int pagina, double x, double y, string peticao,
        CertificadoAberto analista, DateTimeOffset emissao,
        IReadOnlyList<ObservacaoPrancha>? observacoes = null, XRect? areaObservacoes = null)
    {
        var desenhada = Desenhar(prancha, pagina, x, y, peticao, analista, emissao, observacoes, areaObservacoes);
        return Assinar(desenhada, pagina, analista, emissao);
    }

    public static PdfAssinado Assinar(byte[] desenhada, int pagina, CertificadoAberto analista, DateTimeOffset emissao)
    {
        var local = new LocalAssinatura(pagina, 0, 0, 0, 0);
        return AssinaturaPdf.AssinarNoLocal(desenhada, analista, emissao, null, local, "Visto do Analista Técnico", semAparencia: true);
    }

    internal static void ValidarPranchaSemAssinatura(PdfDocument doc)
    {
        if (doc.Internals.Catalog.Elements.ContainsKey("/Perms") ||
            doc.Internals.Catalog.Elements.GetDictionary("/AcroForm")?.Elements.GetInteger("/SigFlags") > 0)
            throw new ArgumentException("Esta entrada já contém assinatura digital. Selecione a prancha original sem assinatura.");
    }

    public static byte[] Desenhar(byte[] prancha, int pagina, double x, double y, string peticao,
        CertificadoAberto analista, DateTimeOffset emissao,
        IReadOnlyList<ObservacaoPrancha>? observacoes = null, XRect? areaObservacoes = null, bool incluirCarimbo = true, bool mostrarCertificado = true,
        string? matricula = null, double? largura = null, int rotacao = 0) =>
        DesenharLote(prancha, [new(pagina, incluirCarimbo, x, y, areaObservacoes, observacoes ?? [], largura ?? LarguraPt, rotacao)],
            peticao, analista, emissao, mostrarCertificado, matricula);

    /// <summary>Desenha o conjunto de uma vez sobre a base, sem assinar. Uma falha descarta a prévia inteira.</summary>
    public static byte[] DesenharLote(byte[] prancha, IReadOnlyList<MarcacaoAprovacao> marcas, string peticao,
        CertificadoAberto analista, DateTimeOffset emissao, bool mostrarCertificado = true, string? matricula = null,
        DateOnly? alvara = null, string? url = null, string? idDrive = null,
        string? profissional = null, string? requerente = null)
    {
        ArgumentNullException.ThrowIfNull(marcas);
        if (marcas.Count == 0) throw new ArgumentException("Selecione um carimbo ou observações.");
        peticao = peticao?.Trim() ?? "";
        ArgumentNullException.ThrowIfNull(analista);
        using var entrada = new MemoryStream(prancha, writable: false);
        using var doc = PdfReader.Open(entrada, PdfDocumentOpenMode.Modify);
        ValidarPranchaSemAssinatura(doc);
        AssinaturaPdf.PrepararFontes();
        using var arte = typeof(CarimboAprovado).Assembly.GetManifestResourceStream("Pmvni.CarimboAprovado.pdf")
            ?? throw new InvalidOperationException("Arte do carimbo ausente no aplicativo.");
        using var modelo = XPdfForm.FromStream(arte);
        if (idDrive != null)
        {
            doc.Info.Elements.SetString("/PMVNIProjeto", idDrive);
            DadosRegistroPrancha.Gravar(doc, peticao, profissional, requerente, emissao, analista.Info.Titular);
        }
        using var png = url is null ? null : new MemoryStream(GerarQr(url), writable: false);
        using var qr = png is null ? null : XImage.FromStream(png);
        if (qr != null) qr.Interpolate = false;
        var vistas = new HashSet<int>();
        foreach (var marca in marcas)
        {
            try
            {
                if ((uint)marca.Pagina >= (uint)doc.PageCount) throw new ArgumentException("Página inexistente nesta prancha.");
                if (!vistas.Add(marca.Pagina)) throw new ArgumentException("Página repetida no conjunto de marcações.");
                DesenharFolha(doc, modelo, marca, peticao, analista, emissao, mostrarCertificado, matricula, alvara, qr);
            }
            catch (ArgumentException erro) { throw new MarcacaoInvalidaException(marca.Pagina, erro); }
        }
        using var saida = new MemoryStream();
        doc.Save(saida);
        return saida.ToArray();
    }

    static void DesenharFolha(PdfDocument doc, XPdfForm modelo, MarcacaoAprovacao marca, string peticao,
        CertificadoAberto analista, DateTimeOffset emissao, bool mostrarCertificado, string? matricula, DateOnly? alvara, XImage? qr)
    {
        var (pagina, incluirCarimbo, x, y, areaObservacoes, observacoes, larguraCarimbo, rotacao) = marca;
        if (incluirCarimbo && (!double.IsFinite(larguraCarimbo) || larguraCarimbo <= 0))
            throw new ArgumentException("Tamanho do carimbo inválido.");
        if (!incluirCarimbo && observacoes is not { Count: > 0 }) throw new ArgumentException("Selecione um carimbo ou observações.");
        var caixa = Caixa(larguraCarimbo, rotacao);
        var fator = larguraCarimbo / LarguraPt;
        var folha = doc.Pages[pagina];
        var geometria = new GeometriaPrancha(folha);
        if (incluirCarimbo && (!double.IsFinite(x) || !double.IsFinite(y) || x < 0 || y < 0 ||
            x + caixa.Largura - geometria.Largura > 1e-8 || y + caixa.Altura - geometria.Altura > 1e-8))
            throw new ArgumentException("O carimbo deve caber por inteiro na prancha.");
        // Coordenadas do viewBox do SVG.
        var escala = larguraCarimbo / LarguraArte;
        XRect Area(double esquerda, double topo, double largura, double altura) =>
            new(x + esquerda * escala, y + topo * escala, largura * escala, altura * escala);
        var camada = doc.AddPage();
        camada.Width = XUnit.FromPoint(geometria.Largura);
        camada.Height = XUnit.FromPoint(geometria.Altura);
        using (var gfx = XGraphics.FromPdfPage(camada))
        {
            if (observacoes is { Count: > 0 })
            {
                if (areaObservacoes is not { } bloco || !double.IsFinite(bloco.X) || !double.IsFinite(bloco.Y)
                    || !double.IsFinite(bloco.Width) || !double.IsFinite(bloco.Height)
                    || bloco.X < 0 || bloco.Y < 0 || bloco.Width <= 0 || bloco.Height <= 0
                    || bloco.Right - geometria.Largura > 1e-8 || bloco.Bottom - geometria.Altura > 1e-8)
                    throw new ArgumentException("Escolha um espaço para as observações dentro da prancha.");
                // A altura disponível se estende até o pé da folha. Só o texto efetivamente ocupado pode cobrir o carimbo.
                var alturaTexto = ObservacaoPrancha.Desenhar(gfx, bloco, observacoes);
                if (incluirCarimbo && x < bloco.Right && x + caixa.Largura > bloco.X &&
                    y < bloco.Y + alturaTexto && y + caixa.Altura > bloco.Y)
                    throw new ArgumentException("O carimbo e as observações se sobrepõem. Mova uma das marcações.");
            }
            if (incluirCarimbo)
            {
                // Só a arte e os campos giram. O bloco de observações já foi desenhado na orientação da folha.
                if (rotacao != 0)
                {
                    gfx.TranslateTransform(x + caixa.OrigemX, y + caixa.OrigemY);
                    gfx.RotateTransform(rotacao);
                    x = y = 0;
                }
                gfx.DrawImage(modelo, x, y, larguraCarimbo, AlturaPara(larguraCarimbo));
                void Preencher(XRect area, string texto)
                {
                    var fonte = new XFont("Arial", 6.1 * fator, XFontStyleEx.Bold);
                    var medida = gfx.MeasureString(texto, fonte).Width;
                    if (medida > area.Width) fonte = new XFont("Arial", fonte.Size * area.Width / medida, fonte.Style);
                    gfx.DrawString(texto, fonte, XBrushes.Black, area, XStringFormats.Center);
                }
                if (peticao.Length > 0) Preencher(Area(449, 385, 329, 40), peticao);
                if (alvara is { } data)
                {
                    Preencher(Area(64, 385, 78, 40), data.ToString("dd", CultureInfo.InvariantCulture));
                    Preencher(Area(166, 385, 78, 40), data.ToString("MM", CultureInfo.InvariantCulture));
                    Preencher(Area(268, 385, 118, 40), data.ToString("yyyy", CultureInfo.InvariantCulture));
                }
                if (qr is not null)
                {
                    gfx.DrawImage(qr, x + larguraCarimbo * QrX, y + larguraCarimbo * QrY, larguraCarimbo * QrLado, larguraCarimbo * QrLado);
                }
                if (mostrarCertificado) DesenharVisto(gfx, Area(548, 510, 412, 148), analista.Info.Titular, emissao, matricula, fator);
            }
        }
        var forma = new PdfDictionary(doc);
        doc.Internals.AddObject(forma);
        forma.Elements.SetName("/Type", "/XObject");
        forma.Elements.SetName("/Subtype", "/Form");
        forma.Elements["/BBox"] = new PdfRectangle(new XRect(0, 0, geometria.Largura, geometria.Altura));
        forma.Elements["/Resources"] = camada.Resources;
        forma.CreateStream(camada.Contents.CreateSingleContent().Stream.UnfilteredValue);
        doc.Pages.RemoveAt(doc.PageCount - 1);
        var objetos = folha.Resources.Elements.GetDictionary("/XObject");
        if (objetos is null) folha.Resources.Elements["/XObject"] = objetos = new PdfDictionary(doc);
        var nome = "/Carimbo" + Guid.NewGuid().ToString("N");
        objetos.Elements[nome] = forma.Reference!;
        folha.Contents.AppendContent().CreateStream(Encoding.ASCII.GetBytes($"q {geometria.Matriz()} cm {nome} Do Q"));
    }

    static readonly XColor VerdeDaArte = XColor.FromArgb(20, 92, 59), CinzaDaArte = XColor.FromArgb(92, 107, 100);

    /// <summary>O visto do analista no campo "Analista Técnico": "ASSINADO DIGITALMENTE POR", o nome em verde negrito (o maior que couber,
    /// em até três linhas), a matrícula do analista (dos Ajustes, quando preenchida) e a data e a hora, tudo centralizado na largura e na
    /// altura do campo. O nome vem sem o CPF que o ICP-Brasil acrescenta ao titular ("NOME:00000000000"): no lugar dele vai a matrícula;
    /// o CPF continua no certificado da assinatura digital. As medidas são as do carimbo no tamanho padrão, multiplicadas por
    /// <paramref name="fator"/> quando o carimbo foi redimensionado.</summary>
    internal static void DesenharVisto(XGraphics gfx, XRect area, string titular, DateTimeOffset quando, string? matricula = null, double fator = 1)
    {
        var nome = NomeDoVisto(titular);
        var linhaMatricula = MatriculaDoVisto(matricula);
        var espacoMatricula = 0.8 * fator;
        var alturaMatricula = linhaMatricula is null ? 0 : 4.2 * fator + espacoMatricula;
        double rotulo = 4.2 * fator, vao = 1.7 * fator;
        const double entrelinha = 1.12;
        var fonteRotulo = new XFont("Arial", rotulo, XFontStyleEx.Bold);
        var fonteData = new XFont("Arial", rotulo, XFontStyleEx.Regular);
        var data = quando.ToString("dd/MM/yyyy 'às' HH:mm", CultureInfo.InvariantCulture) + " · UTC" +
                   (quando.Offset < TimeSpan.Zero ? "−" : "+") + quando.Offset.ToString("hh\\:mm", CultureInfo.InvariantCulture);
        var largura = area.Width * 0.94;
        XFont fonteNome;
        List<string> linhas;
        // Reserve a altura da matrícula e da data antes de escolher o tamanho do nome. Com três linhas
        // e matrícula, o antigo mínimo de 4,5 pt empurrava a data para fora do campo.
        var alturaNome = area.Height - 2 * (rotulo + vao) - alturaMatricula - .6 * fator;
        for (var passoNome = 6.5; ; passoNome -= 0.25)
        {
            var tamanho = passoNome * fator;
            fonteNome = new XFont("Arial", tamanho, XFontStyleEx.Bold);
            linhas = Quebrar(gfx, fonteNome, nome, largura);
            if ((linhas.Count <= 3 && linhas.Count * tamanho * entrelinha <= alturaNome) || passoNome <= .25) break;
        }
        var passo = fonteNome.Size * entrelinha;
        var total = rotulo + vao + linhas.Count * passo + vao + alturaMatricula + rotulo;
        var y = area.Y + Math.Max(0, (area.Height - total) / 2);
        void Linha(string texto, XFont fonte, XColor cor, double altura)
        {
            // Uma matrícula ou um sobrenome sem espaços não pode invadir o quadro vizinho.
            var medida = gfx.MeasureString(texto, fonte).Width;
            if (medida > largura)
                fonte = new XFont("Arial", fonte.Size * largura / medida, fonte.Style);
            gfx.DrawString(texto, fonte, new XSolidBrush(cor), new XRect(area.X, y, area.Width, altura), XStringFormats.Center);
            y += altura;
        }
        Linha("ASSINADO DIGITALMENTE POR", fonteRotulo, CinzaDaArte, rotulo);
        y += vao;
        foreach (var l in linhas) Linha(l, fonteNome, VerdeDaArte, passo);
        y += vao;
        if (linhaMatricula is not null)
        {
            Linha(linhaMatricula, fonteRotulo, CinzaDaArte, rotulo);
            y += espacoMatricula;
        }
        Linha(data, fonteData, CinzaDaArte, rotulo);
    }

    internal static string NomeDoVisto(string titular) =>
        System.Text.RegularExpressions.Regex.Replace(titular.Trim(), @"\s*:\s*\d{11,14}$", "");

    /// <summary>"MATRÍCULA 969744" (o rótulo entra se veio só o número, como no fecho dos despachos); nulo quando não há matrícula.</summary>
    internal static string? MatriculaDoVisto(string? matricula)
    {
        var m = matricula?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(m)) return null;
        return m.StartsWith("MATR", StringComparison.Ordinal) ? m : "MATRÍCULA " + m;
    }

    static List<string> Quebrar(XGraphics gfx, XFont fonte, string texto, double largura)
    {
        var linhas = new List<string>();
        var atual = "";
        foreach (var palavra in texto.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var tentativa = atual.Length == 0 ? palavra : atual + " " + palavra;
            if (atual.Length > 0 && gfx.MeasureString(tentativa, fonte).Width > largura) { linhas.Add(atual); atual = palavra; }
            else atual = tentativa;
        }
        if (atual.Length > 0) linhas.Add(atual);
        return linhas;
    }
}
