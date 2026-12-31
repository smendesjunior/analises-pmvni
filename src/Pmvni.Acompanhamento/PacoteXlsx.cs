using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Pmvni.Acompanhamento;

/// <summary>Acesso às partes do .xlsx (um ZIP): pasta de trabalho, abas, textos compartilhados e estilos. Usado pela leitura e pela gravação.</summary>
internal sealed class PacoteXlsx
{
    internal static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    internal static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    internal static readonly XNamespace PR = "http://schemas.openxmlformats.org/package/2006/relationships";
    internal static readonly XNamespace X14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    internal static readonly XNamespace XM = "http://schemas.microsoft.com/office/excel/2006/main";

    readonly ZipArchive zip;
    // O serial zero da base de 1904 é 01/01/1904, dia 1462 na escala OLE Automation.
    internal int DeslocamentoData { get; }
    public IReadOnlyList<(string Nome, string Caminho)> Abas { get; }
    public IReadOnlyList<string> Compartilhados { get; }
    readonly XDocument? estilos;
    readonly List<(bool Data, string? Hora, bool Desbloqueado)> estilosDeCelula = [];
    readonly Dictionary<int, string> formatos = [];

    // Conversões de atributos XML, inclusive as feitas ao ler tabelas e células, podem falhar
    // antes de a aba ser exibida. A janela trata esses casos como arquivo inválido e mantém as edições pendentes.
    internal static T Processar<T>(ZipArchive zip, Func<PacoteXlsx, T> operacao)
    {
        try { return operacao(new PacoteXlsx(zip)); }
        catch (Exception e) when (e is FormatException or OverflowException)
        {
            throw new InvalidDataException("A planilha contém um valor ou uma referência inválida. Confira o arquivo no Excel.", e);
        }
    }

    public PacoteXlsx(ZipArchive zip)
    {
        this.zip = zip;
        var wb = Ler("xl/workbook.xml") ?? throw new InvalidDataException("O arquivo não é uma planilha do Excel (.xlsx): falta xl/workbook.xml.");
        DeslocamentoData = (bool?)wb.Root?.Element(S + "workbookPr")?.Attribute("date1904") == true ? 1462 : 0;
        var rels = Relacoes("xl/workbook.xml");
        Abas = wb.Root!.Element(S + "sheets")?.Elements(S + "sheet")
            .Select(s => ((string?)s.Attribute("name") ?? "", rels.TryGetValue((string?)s.Attribute(R + "id") ?? "", out var alvo) ? alvo.Caminho : ""))
            .Where(a => a.Item2.Length > 0).ToList() ?? [];
        if (Abas.Count == 0) throw new InvalidDataException("A planilha não tem nenhuma aba.");

        var sst = Ler("xl/sharedStrings.xml");
        Compartilhados = sst?.Root!.Elements(S + "si").Select(TextoRico).ToList() ?? [];

        estilos = Ler("xl/styles.xml");
        if (estilos is not null)
        {
            foreach (var f in estilos.Root!.Element(S + "numFmts")?.Elements(S + "numFmt") ?? [])
                formatos[(int?)f.Attribute("numFmtId") ?? -1] = (string?)f.Attribute("formatCode") ?? "";
            foreach (var x in estilos.Root!.Element(S + "cellXfs")?.Elements(S + "xf") ?? [])
            {
                var (data, hora) = FormatoTemporal((int?)x.Attribute("numFmtId") ?? 0);
                // Uma célula é bloqueada por padrão. Só uma liberação explícita no estilo permite editar em aba protegida.
                var desbloqueado = (bool?)x.Attribute("applyProtection") != false
                    && (bool?)x.Element(S + "protection")?.Attribute("locked") == false;
                estilosDeCelula.Add((data, hora, desbloqueado));
            }
        }
    }

    internal static string TextoRico(XElement si) =>
        si.Element(S + "t") is { } t ? t.Value : string.Concat(si.Elements(S + "r").Select(r => r.Element(S + "t")?.Value ?? ""));

    public XDocument? Ler(string caminho)
    {
        var e = zip.GetEntry(caminho);
        if (e is null) return null;
        using var s = e.Open();
        var doc = XDocument.Load(s, LoadOptions.PreserveWhitespace);
        if (doc.Root?.Element(S + "sheetData") is { } dados) CompletarReferencias(dados);
        return doc;
    }

    // O Excel aceita linhas e células sem r. Leitor e gravador devem localizar o mesmo elemento,
    // inclusive quando há uma lacuna antes dele ou fórmulas compartilhadas sem endereço explícito.
    static void CompletarReferencias(XElement dados)
    {
        var anterior = 0;
        foreach (var row in dados.Elements(S + "row"))
        {
            if ((int?)row.Attribute("r") is { } r) anterior = r;
            else
            {
                anterior = row.Elements(S + "c").Attributes("r").Select(a => Planilha.Referencia(a.Value).Linha)
                    .FirstOrDefault(n => n > 0, anterior + 1);
                row.SetAttributeValue("r", anterior);
            }
            XAttribute? ultima = null;
            foreach (var celula in row.Elements(S + "c"))
            {
                if (celula.Attribute("r") is not { } referencia)
                {
                    var coluna = ultima is null ? 0 : Planilha.Referencia(ultima.Value).Coluna + 1;
                    referencia = new XAttribute("r", Planilha.Letra(coluna) + anterior.ToString(CultureInfo.InvariantCulture));
                    celula.Add(referencia);
                }
                ultima = referencia;
            }
        }
    }

    public bool Existe(string caminho) => zip.GetEntry(caminho) is not null;

    public void Gravar(string caminho, XDocument doc)
    {
        zip.GetEntry(caminho)?.Delete();
        var e = zip.CreateEntry(caminho, CompressionLevel.Optimal);
        using var s = e.Open();
        doc.Save(s, SaveOptions.DisableFormatting);
    }

    public void Apagar(string caminho) => zip.GetEntry(caminho)?.Delete();

    /// <summary>As relações de uma parte: id → (tipo, caminho absoluto no pacote).</summary>
    public Dictionary<string, (string Tipo, string Caminho)> Relacoes(string parte)
    {
        var dir = parte.Contains('/') ? parte[..parte.LastIndexOf('/')] : "";
        var nomeRels = (dir.Length > 0 ? dir + "/" : "") + "_rels/" + parte[(parte.LastIndexOf('/') + 1)..] + ".rels";
        var doc = Ler(nomeRels);
        var r = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        foreach (var rel in doc?.Root!.Elements(PR + "Relationship") ?? [])
        {
            var alvo = (string?)rel.Attribute("Target") ?? "";
            if (((string?)rel.Attribute("TargetMode")) == "External") continue;
            r[(string?)rel.Attribute("Id") ?? ""] = ((string?)rel.Attribute("Type") ?? "", Resolver(dir, alvo));
        }
        return r;
    }

    internal static string NomeRels(string parte)
    {
        var dir = parte.Contains('/') ? parte[..parte.LastIndexOf('/')] : "";
        return (dir.Length > 0 ? dir + "/" : "") + "_rels/" + parte[(parte.LastIndexOf('/') + 1)..] + ".rels";
    }

    static string Resolver(string dir, string alvo)
    {
        if (alvo.StartsWith('/')) return alvo[1..];
        var partes = (dir.Length > 0 ? dir.Split('/') : []).ToList();
        foreach (var p in alvo.Split('/'))
        {
            if (p == "..") { if (partes.Count > 0) partes.RemoveAt(partes.Count - 1); }
            else if (p != ".") partes.Add(p);
        }
        return string.Join('/', partes);
    }

    public bool EstiloDeData(int estilo) => estilo >= 0 && estilo < estilosDeCelula.Count && estilosDeCelula[estilo].Data;
    public bool EstiloDesbloqueado(int estilo) => estilo >= 0 && estilo < estilosDeCelula.Count && estilosDeCelula[estilo].Desbloqueado;

    // Em h:mm o m é minuto. Só os formatos com calendário devem passar por ComoData.
    (bool Data, string? Hora) FormatoTemporal(int id)
    {
        if (id is >= 14 and <= 17 or 22) return (true, null);
        var codigo = id switch
        {
            18 => "h:mm am/pm", 19 => "h:mm:ss am/pm", 20 => "h:mm", 21 => "h:mm:ss",
            45 => "mm:ss", 46 => "[h]:mm:ss", 47 => "mmss.0",
            _ => formatos.GetValueOrDefault(id, "").ToLowerInvariant()
        };
        var limpo = Regex.Replace(codigo, @"""[^""]*""|\\.|_.|\*.|\[(?![hms]+\])[^\]]*\]",
            m => m.Value is @"\:" or @"\." ? m.Value[1..] : "").Split(';')[0];
        if (limpo.IndexOfAny(['d', 'y']) >= 0) return (true, null);
        if (limpo.IndexOfAny(['h', 's']) >= 0 || limpo.Contains("[m")) return (false, limpo);
        return (limpo.Contains('m'), null);
    }

    static string Horario(double serial, string formato)
    {
        if (!double.IsFinite(serial) || Math.Abs(serial) > 10_000_000) return serial.ToString(CultureInfo.InvariantCulture);
        var segundos = Math.Abs(serial) * 86400;
        var decimais = Math.Min(7, Regex.Match(formato, @"[.,](0+)").Groups[1].Length);
        var unidade = formato.Contains('s') ? 1d : formato.Contains('m') ? 60d : 3600d;
        var tempo = TimeSpan.FromSeconds(Math.Round(segundos / unidade, decimais, MidpointRounding.AwayFromZero) * unidade);
        var hora = formato.Contains("am/pm") ? (tempo.Hours + 11) % 12 + 1 : tempo.Hours;
        var texto = Regex.Replace(formato, @"am/pm|\[[hms]+\]|h+|m+|s+|[.,]0+", m =>
        {
            if (m.Value == "am/pm") return tempo.Hours < 12 ? "AM" : "PM";
            if (m.Value[0] is '.' or ',') return m.Value[0] + tempo.ToString(@"fffffff", CultureInfo.InvariantCulture)[..decimais];
            var total = m.Value[0] == '[';
            var token = m.Value.Trim('[', ']');
            var n = token[0] switch
            {
                'h' => total ? tempo.Ticks / TimeSpan.TicksPerHour : hora,
                'm' => total ? tempo.Ticks / TimeSpan.TicksPerMinute : tempo.Minutes,
                _ => total ? tempo.Ticks / TimeSpan.TicksPerSecond : tempo.Seconds,
            };
            return n.ToString(token.Length > 1 ? "00" : "0", CultureInfo.InvariantCulture);
        });
        return serial < 0 ? "-" + texto : texto;
    }

    /// <summary>As cores dos estilos diferenciais (dxf), usados pela formatação condicional.</summary>
    public Cor? CorDxf(int id)
    {
        var dxf = estilos?.Root!.Element(S + "dxfs")?.Elements(S + "dxf").ElementAtOrDefault(id);
        if (dxf is null) return null;
        var texto = Rgb(dxf.Element(S + "font")?.Element(S + "color"));
        var pf = dxf.Element(S + "fill")?.Element(S + "patternFill");
        var fundo = Rgb(pf?.Element(S + "bgColor")) ?? Rgb(pf?.Element(S + "fgColor"));
        return texto is null && fundo is null ? null : new Cor(fundo, texto);
    }

    static string? Rgb(XElement? cor)
    {
        var v = (string?)cor?.Attribute("rgb");
        if (v is null || v.Length < 6) return null;
        var hex = v[^6..];
        // "00000000" é o "sem cor" que o Excel grava em fgColor de dxf.
        if (v.Length == 8 && v.StartsWith("00", StringComparison.Ordinal) && hex == "000000") return null;
        return "#" + hex.ToUpperInvariant();
    }

    /// <summary>O valor da célula como (texto, número, fórmula).</summary>
    public Celula Valor(XElement c)
    {
        var t = (string?)c.Attribute("t");
        var v = c.Element(S + "v")?.Value;
        var f = c.Element(S + "f");
        string? formula = f is null ? null : f.Value.Length > 0 ? f.Value : "(compartilhada)";
        switch (t)
        {
            case "s":
                return new Celula(int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < Compartilhados.Count ? Compartilhados[i] : "", null, formula);
            case "inlineStr":
                return new Celula(c.Element(S + "is") is { } isEl ? TextoRico(isEl) : "", null, formula);
            case "str":
            case "e":
                return new Celula(v ?? "", null, formula);
            case "b":
                return new Celula(v == "1" ? "VERDADEIRO" : "FALSO", null, formula);
            default:
                if (v is null || v.Length == 0) return new Celula("", null, formula);
                if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return new Celula(v, null, formula);
                var estilo = (int?)c.Attribute("s") ?? 0;
                var hora = estilo >= 0 && estilo < estilosDeCelula.Count ? estilosDeCelula[estilo].Hora : null;
                return new Celula(hora is null ? "" : Horario(n, hora), n, formula)
                    { DeslocamentoData = DeslocamentoData, Horario = hora is not null };
        }
    }
}
