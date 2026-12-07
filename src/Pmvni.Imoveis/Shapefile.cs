using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using NetTopologySuite.Geometries;

namespace Pmvni.Imoveis;

/// <summary>Uma feição lida: o número do registro (0-based, a ordem do .dbf), a geometria (null = forma nula) e os atributos como texto.</summary>
public sealed record Feicao(int Indice, Geometry? Geometria, IReadOnlyDictionary<string, string?> Atributos)
{
    public string? Atributo(string nome) => Atributos.TryGetValue(nome, out var v) ? v : null;
}

/// <summary>Leitor somente leitura de shapefile (.shp + .dbf + .prj + .cpg): pontos, linhas e polígonos, com Z/M ignorados. Coordenadas
/// geográficas (o .prj começa com GEOGCS) são convertidas para SIRGAS 2000 / UTM 24S, o sistema da base municipal. Nada é gravado.</summary>
public static partial class Shapefile
{
    internal static readonly GeometryFactory Fabrica = new(new PrecisionModel(), 31984);

    static Shapefile() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static IReadOnlyList<Feicao> Ler(string caminhoShp, CancellationToken ct = default)
    {
        var dbf = Path.ChangeExtension(caminhoShp, ".dbf");
        HashSet<int> excluidos = [];
        var atributos = File.Exists(dbf) ? LerDbf(dbf, Codificacao(caminhoShp), out excluidos) : [];
        var geografico = EhGeografico(caminhoShp);
        var geometrias = LerShp(caminhoShp, geografico, ct);
        var n = Math.Max(geometrias.Count, atributos.Count);
        var r = new List<Feicao>(n);
        // Registro excluído no .dbf (marca '*', 2026-11-28): fica no seu índice, com geometria nula e sem atributos.
        for (var i = 0; i < n; i++)
            r.Add(new Feicao(i, i < geometrias.Count && !excluidos.Contains(i) ? geometrias[i] : null,
                i < atributos.Count ? atributos[i] : new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)));
        return r;
    }

    /// <summary>O .prj diz que as coordenadas são graus (GEOGCS no topo, sem PROJCS).</summary>
    public static bool EhGeografico(string caminhoShp)
    {
        var prj = Path.ChangeExtension(caminhoShp, ".prj");
        if (!File.Exists(prj)) return false;
        return File.ReadAllText(prj).TrimStart().StartsWith("GEOGCS", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A codificação declarada no .cpg (null sem .cpg ou com nome desconhecido).</summary>
    static Encoding? Codificacao(string caminhoShp)
    {
        var cpg = Path.ChangeExtension(caminhoShp, ".cpg");
        if (File.Exists(cpg))
        {
            var nome = File.ReadAllText(cpg).Trim();
            if (nome.Contains("UTF", StringComparison.OrdinalIgnoreCase) && nome.Contains('8')) return new UTF8Encoding(false);
            if (int.TryParse(nome, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cp))
                try { return Encoding.GetEncoding(cp); } catch (ArgumentException) { } catch (NotSupportedException) { }
            if (nome.StartsWith("ISO", StringComparison.OrdinalIgnoreCase)) return Encoding.Latin1;
        }
        return null;
    }

    static readonly UTF8Encoding Utf8Estrito = new(false, true);

    /// <summary>A codificação do texto do .dbf (2026-11-17): o .cpg nem sempre diz a verdade e às vezes falta (o Logradouro.dbf da base é
    /// UTF-8 sem .cpg e saía "JOÃƒO"). Se todo texto com acento é UTF-8 válido, é UTF-8 (texto Windows-1252 com acento quase nunca forma
    /// UTF-8 válido); se algum não é, é o do .cpg, quando não for UTF-8, ou Windows-1252 (o padrão do ArcGIS/QGIS no Windows em português).
    /// Uma sequência UTF-8 cortada no fim do campo (largura fixa) não conta contra.</summary>
    internal static Encoding DetectarCodificacao(IEnumerable<byte[]> valores, Encoding? declarada)
    {
        int validos = 0, invalidos = 0;
        foreach (var v in valores)
        {
            if (!v.Any(x => x >= 0x80)) continue;
            if (Utf8Valido(v)) validos++; else invalidos++;
        }
        if (validos > 0 && invalidos == 0) return new UTF8Encoding(false);
        if (declarada is UTF8Encoding && invalidos > 0) return Encoding.GetEncoding(1252);
        return declarada ?? Encoding.GetEncoding(1252);
    }

    static bool Utf8Valido(byte[] v)
    {
        var n = v.Length;
        // tira uma sequência incompleta no fim (o campo de largura fixa pode cortar o caractere ao meio)
        for (var k = 1; k <= 3 && n - k >= 0; k++)
        {
            var b = v[n - k];
            if (b < 0x80) break;
            if (b >= 0xC0) { var precisa = b >= 0xF0 ? 4 : b >= 0xE0 ? 3 : 2; if (precisa > k) n -= k; break; }
        }
        try { Utf8Estrito.GetString(v, 0, n); return true; }
        catch (DecoderFallbackException) { return false; }
    }

    /// <summary>Conserta texto UTF-8 que já veio lido como Windows-1252/Latin-1 ("JOÃƒO" → "JOÃO", "ALTOÃ‰" → "ALTOÉ"): só quando há
    /// um "Ã"/"Â" seguido de um caractere de continuação e a volta dá UTF-8 válido; senão, o texto fica como está.</summary>
    public static string Reparar(string s)
    {
        s = RepararTil(s);
        if (s.Length < 2 || s.IndexOfAny(['Ã', 'Â']) < 0) return s;
        var cp1252 = Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        var achou = false;
        for (var i = 0; i + 1 < s.Length && !achou; i++)
            if (s[i] is 'Ã' or 'Â' && Byte1252(s[i + 1]) is >= 0x80 and <= 0xBF) achou = true;
        if (!achou) return s;
        try
        {
            var bytes = new byte[s.Length];
            for (var i = 0; i < s.Length; i++) bytes[i] = Byte1252(s[i]) ?? throw new DecoderFallbackException();
            return Utf8Estrito.GetString(bytes);
        }
        catch (Exception e) when (e is DecoderFallbackException or EncoderFallbackException) { return s; }

        byte? Byte1252(char c)
        {
            if (c < 0x80 || (c >= 0xA0 && c <= 0xFF)) return (byte)c;
            try { var b = cp1252.GetBytes([c]); return b.Length == 1 ? b[0] : null; }
            catch (EncoderFallbackException) { return c is >= '\u0080' and <= '\u009F' ? (byte)c : null; } // 0x81, 0x8D, 0x8F, 0x90, 0x9D
        }
    }

    /// <summary>2026-12-07: o Per_urb_2022.dbf da base guarda "S?O JO?O DE VIÇOSA" e "N?o Alterado" (o "ã"/"õ" virou "?" byte a byte
    /// numa exportação antiga; o "Ç" sobreviveu). A perda só se recupera onde não há dúvida: "?" entre uma letra e um "o" final de palavra
    /// ("ão") e "ç?es" ("ções"). Pontuação de verdade ("Existe? Sim", "php?id") fica como está.</summary>
    static string RepararTil(string s)
    {
        if (s.IndexOf('?') < 0) return s;
        s = TilAo().Replace(s, m => char.IsUpper(m.Groups["o"].Value[0]) ? "Ã" + m.Groups["o"].Value : "ã" + m.Groups["o"].Value);
        return TilOes().Replace(s, m => char.IsUpper(m.Groups["e"].Value[0]) ? "Õ" + m.Groups["e"].Value : "õ" + m.Groups["e"].Value);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<=\p{L})\?(?<o>[oO])(?!\p{L})")] private static partial System.Text.RegularExpressions.Regex TilAo();
    [System.Text.RegularExpressions.GeneratedRegex(@"(?<=[çÇ])\?(?<e>[eE][sS])(?!\p{L})")] private static partial System.Text.RegularExpressions.Regex TilOes();

    // ---------- .dbf ----------

    internal static List<Dictionary<string, string?>> LerDbf(string caminho, Encoding? declarada) => LerDbf(caminho, declarada, out _);

    /// <summary>Os atributos de cada registro, na ordem do arquivo; <paramref name="excluidos"/> são os registros com a marca de excluído
    /// ('*' no primeiro byte), que ficam no lugar com os atributos vazios (2026-11-28).</summary>
    internal static List<Dictionary<string, string?>> LerDbf(string caminho, Encoding? declarada, out HashSet<int> excluidos)
    {
        var b = File.ReadAllBytes(caminho);
        excluidos = [];
        if (b.Length < 32) throw new InvalidDataException("cabeçalho do .dbf incompleto");
        // 2026-11-28: os tamanhos do cabeçalho são sem sinal no formato; número de registros negativo ou registro vazio é arquivo danificado.
        var n = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(4));
        var tamCab = (int)BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(8));
        var tamReg = (int)BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(10));
        if (n < 0 || tamCab < 32 || tamReg < 1) throw new InvalidDataException("cabeçalho do .dbf inválido");
        n = (int)Math.Min(n, Math.Max(0, (b.Length - (long)tamCab) / tamReg));
        var campos = new List<(string Nome, char Tipo, int Tamanho)>();
        // 2026-12-05: cabeçalho declarado maior que o arquivo (cortado) não lê além do fim (IndexOutOfRange solto na carga da base).
        for (var p = 32; p + 32 <= Math.Min(tamCab, b.Length) && b[p] != 0x0D; p += 32)
        {
            var nome = Encoding.Latin1.GetString(b, p, 11).Split('\0')[0].Trim(); // Latin-1: a base tem campo com acento ("Perímetro", na AUC)
            campos.Add((nome, (char)b[p + 11], b[p + 16]));
        }
        var valoresTexto = new List<byte[]>();
        for (var i = 0; i < n; i++)
        {
            var o = tamCab + i * tamReg;
            if (o + tamReg > b.Length) break;
            if (b[o] == (byte)'*') continue; // excluído: não conta para a codificação
            var p = o + 1;
            foreach (var (_, tipo, tam) in campos)
            {
                if (tipo is 'C' or 'M') valoresTexto.Add(b.AsSpan(p, tam).TrimEnd((byte)' ').TrimEnd((byte)0).ToArray());
                p += tam;
            }
        }
        var cod = DetectarCodificacao(valoresTexto, declarada);
        var r = new List<Dictionary<string, string?>>(n);
        for (var i = 0; i < n; i++)
        {
            var o = tamCab + i * tamReg;
            if (o + tamReg > b.Length) break;
            var d = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            if (b[o] == (byte)'*') { excluidos.Add(i); r.Add(d); continue; } // o primeiro byte marca registro excluído
            var p = o + 1;
            foreach (var (nome, tipo, tam) in campos)
            {
                var s = Reparar(cod.GetString(b, p, tam).Trim().TrimEnd('\0').Trim().TrimEnd('\uFFFD'));
                p += tam;
                if (tipo is 'N' or 'F' && s.Length > 0 && s.All(c => c is '*' or ' ')) s = "";
                d[nome] = s.Length == 0 ? null : s;
            }
            r.Add(d);
        }
        return r;
    }

    // ---------- .shp ----------

    static List<Geometry?> LerShp(string caminho, bool geografico, CancellationToken ct)
    {
        var b = File.ReadAllBytes(caminho);
        var r = new List<Geometry?>();
        var p = 100;
        while (p + 8 <= b.Length)
        {
            ct.ThrowIfCancellationRequested();
            var tam = (long)BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(p + 4)) * 2;
            // 2026-11-28: tamanho negativo (arquivo danificado) voltava o cursor e prendia a leitura num laço sem fim: a leitura para ali.
            if (tam < 0) break;
            var conteudo = b.AsSpan(p + 8, (int)Math.Min(tam, b.Length - p - 8));
            if (p + 8 + tam > b.Length) p = b.Length;
            else p += 8 + (int)tam;
            try { r.Add(Forma(conteudo, geografico)); }
            catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException) { r.Add(null); }
        }
        return r;
    }

    static double D(ReadOnlySpan<byte> s, int o) => BinaryPrimitives.ReadDoubleLittleEndian(s[o..]);
    static int I(ReadOnlySpan<byte> s, int o) => BinaryPrimitives.ReadInt32LittleEndian(s[o..]);
    static Coordinate C(double x, double y, bool geo) => geo ? Utm.DeGraus(y, x) : new Coordinate(x, y);

    static Geometry? Forma(ReadOnlySpan<byte> s, bool geo)
    {
        if (s.Length < 4) return null;
        var tipo = I(s, 0);
        switch (tipo)
        {
            case 1 or 11 or 21:
                return Fabrica.CreatePoint(C(D(s, 4), D(s, 12), geo));
            case 8 or 18 or 28:
            {
                var n = Contagem(I(s, 36), 40, 16, s.Length);
                var pts = new Point[n];
                for (var i = 0; i < n; i++) pts[i] = Fabrica.CreatePoint(C(D(s, 40 + i * 16), D(s, 48 + i * 16), geo));
                return Fabrica.CreateMultiPoint(pts);
            }
            case 3 or 13 or 23 or 5 or 15 or 25:
            {
                var partes = Contagem(I(s, 36), 44, 4, s.Length);
                var n = Contagem(I(s, 40), 44 + partes * 4L, 16, s.Length);
                var inicios = new int[partes];
                for (var i = 0; i < partes; i++) inicios[i] = I(s, 44 + i * 4);
                var bp = 44 + partes * 4;
                var aneis = new List<Coordinate[]>(partes);
                for (var k = 0; k < partes; k++)
                {
                    var fim = k + 1 < partes ? inicios[k + 1] : n;
                    var c = new Coordinate[Math.Max(0, fim - inicios[k])];
                    for (var i = inicios[k]; i < fim; i++) c[i - inicios[k]] = C(D(s, bp + i * 16), D(s, bp + 8 + i * 16), geo);
                    aneis.Add(c);
                }
                return tipo is 3 or 13 or 23 ? Linhas(aneis) : Poligonos(aneis);
            }
            default: return null;
        }
    }

    /// <summary>Uma contagem do registro (pontos, partes) que cabe nos bytes dele; negativa ou maior que o registro (arquivo danificado) é
    /// ArgumentException, e a forma vira nula (2026-11-28; antes, OverflowException ou um vetor enorme).</summary>
    static int Contagem(int valor, long inicio, int bytesPorItem, int disponivel)
    {
        if (valor < 0 || inicio + (long)valor * bytesPorItem > disponivel) throw new ArgumentException("contagem inválida no registro do .shp");
        return valor;
    }

    static Geometry Linhas(List<Coordinate[]> partes)
    {
        var l = partes.Where(c => c.Length >= 2).Select(c => Fabrica.CreateLineString(c)).ToArray();
        return l.Length == 1 ? l[0] : Fabrica.CreateMultiLineString(l);
    }

    /// <summary>Anéis no sentido horário são cascas; anti-horários são furos da casca que os contém (regra do formato).</summary>
    static Geometry Poligonos(List<Coordinate[]> aneis)
    {
        var cascas = new List<(LinearRing Anel, List<LinearRing> Furos)>();
        var furos = new List<LinearRing>();
        foreach (var c in aneis)
        {
            if (c.Length < 3) continue;
            Coordinate[] fechado = c[0].Equals2D(c[^1]) ? c : [.. c, c[0].Copy()];
            if (fechado.Length < 4) continue;
            var anel = Fabrica.CreateLinearRing(fechado);
            if (NetTopologySuite.Algorithm.Orientation.IsCCW(anel.CoordinateSequence)) furos.Add(anel);
            else cascas.Add((anel, []));
        }
        if (cascas.Count == 0) { cascas.AddRange(furos.Select(f => (f, new List<LinearRing>()))); furos.Clear(); }
        foreach (var f in furos)
        {
            var dono = cascas.FirstOrDefault(c => Fabrica.CreatePolygon(c.Anel).Contains(Fabrica.CreatePoint(f.Coordinate)));
            if (dono.Anel is not null) dono.Furos.Add(f);
            else cascas.Add((f, []));
        }
        var pols = cascas.Select(c => Fabrica.CreatePolygon(c.Anel, c.Furos.ToArray())).ToArray();
        return pols.Length == 1 ? pols[0] : Fabrica.CreateMultiPolygon(pols);
    }
}

/// <summary>Graus (WGS 84 ≈ SIRGAS 2000) para UTM fuso 24 Sul (meridiano central -39°), pela série usual (erro milimétrico no fuso).</summary>
public static class Utm
{
    public static Coordinate DeGraus(double lat, double lon, double meridiano = -39)
    {
        const double a = 6378137.0, f = 1 / 298.257222101, k0 = 0.9996;
        var e2 = f * (2 - f);
        var ep2 = e2 / (1 - e2);
        var fi = lat * Math.PI / 180;
        var dl = (lon - meridiano) * Math.PI / 180;
        var n = a / Math.Sqrt(1 - e2 * Math.Sin(fi) * Math.Sin(fi));
        var t = Math.Tan(fi) * Math.Tan(fi);
        var c = ep2 * Math.Cos(fi) * Math.Cos(fi);
        var aa = Math.Cos(fi) * dl;
        var m = a * ((1 - e2 / 4 - 3 * e2 * e2 / 64 - 5 * e2 * e2 * e2 / 256) * fi
            - (3 * e2 / 8 + 3 * e2 * e2 / 32 + 45 * e2 * e2 * e2 / 1024) * Math.Sin(2 * fi)
            + (15 * e2 * e2 / 256 + 45 * e2 * e2 * e2 / 1024) * Math.Sin(4 * fi)
            - (35 * e2 * e2 * e2 / 3072) * Math.Sin(6 * fi));
        var x = k0 * n * (aa + (1 - t + c) * Math.Pow(aa, 3) / 6 + (5 - 18 * t + t * t + 72 * c - 58 * ep2) * Math.Pow(aa, 5) / 120) + 500000;
        var y = k0 * (m + n * Math.Tan(fi) * (aa * aa / 2 + (5 - t + 9 * c + 4 * c * c) * Math.Pow(aa, 4) / 24
            + (61 - 58 * t + t * t + 600 * c - 330 * ep2) * Math.Pow(aa, 6) / 720)) + 10000000;
        return new Coordinate(x, y);
    }

    /// <summary>O inverso de <see cref="DeGraus"/>: UTM fuso 24 Sul para latitude e longitude em graus (WGS 84 ≈ SIRGAS 2000), pela série
    /// usual (erro milimétrico no fuso). Usado pelo Visualizador QGIS para abrir o ponto no Google Maps.</summary>
    public static (double Lat, double Lon) ParaGraus(double x, double y, double meridiano = -39)
    {
        const double a = 6378137.0, f = 1 / 298.257222101, k0 = 0.9996;
        var e2 = f * (2 - f);
        var ep2 = e2 / (1 - e2);
        var e1 = (1 - Math.Sqrt(1 - e2)) / (1 + Math.Sqrt(1 - e2));
        var m = (y - 10000000) / k0;
        var mu = m / (a * (1 - e2 / 4 - 3 * e2 * e2 / 64 - 5 * e2 * e2 * e2 / 256));
        var fi1 = mu + (3 * e1 / 2 - 27 * Math.Pow(e1, 3) / 32) * Math.Sin(2 * mu)
            + (21 * e1 * e1 / 16 - 55 * Math.Pow(e1, 4) / 32) * Math.Sin(4 * mu)
            + (151 * Math.Pow(e1, 3) / 96) * Math.Sin(6 * mu)
            + (1097 * Math.Pow(e1, 4) / 512) * Math.Sin(8 * mu);
        var sen = Math.Sin(fi1);
        var cos = Math.Cos(fi1);
        var n1 = a / Math.Sqrt(1 - e2 * sen * sen);
        var t1 = Math.Tan(fi1) * Math.Tan(fi1);
        var c1 = ep2 * cos * cos;
        var r1 = a * (1 - e2) / Math.Pow(1 - e2 * sen * sen, 1.5);
        var d = (x - 500000) / (n1 * k0);
        var lat = fi1 - n1 * Math.Tan(fi1) / r1 * (d * d / 2 - (5 + 3 * t1 + 10 * c1 - 4 * c1 * c1 - 9 * ep2) * Math.Pow(d, 4) / 24
            + (61 + 90 * t1 + 298 * c1 + 45 * t1 * t1 - 252 * ep2 - 3 * c1 * c1) * Math.Pow(d, 6) / 720);
        var lon = (d - (1 + 2 * t1 + c1) * Math.Pow(d, 3) / 6 + (5 - 2 * c1 + 28 * t1 - 3 * c1 * c1 + 8 * ep2 + 24 * t1 * t1) * Math.Pow(d, 5) / 120) / cos;
        return (lat * 180 / Math.PI, meridiano + lon * 180 / Math.PI);
    }
}
