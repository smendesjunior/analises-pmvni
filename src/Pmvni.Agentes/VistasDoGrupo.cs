using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Pmvni.Imoveis;

namespace Pmvni.Agentes;

/// <summary>Alternativa para o agente gráfico que não conseguiu gravar os desenhos.
/// A resposta sugere geometria. Somente a sessão gráfica pode conferir as imagens e registrar as provas.</summary>
internal static class VistasDoGrupo
{
    static readonly string[] Paineis = ["planta", "volumetria"];
    const string Svg = "http://www.w3.org/2000/svg";

    internal static JsonObject Esquema() => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["required"] = new JsonArray("planta_svg", "volumetria_svg", "nota"),
        ["properties"] = new JsonObject
        {
            ["planta_svg"] = new JsonObject { ["type"] = "string" },
            ["volumetria_svg"] = new JsonObject { ["type"] = "string" },
            ["nota"] = new JsonObject { ["type"] = "string" }
        }
    };

    static string Referencias(string plugin, string idExecucao)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(plugin);
        if (string.IsNullOrWhiteSpace(idExecucao) || idExecucao.Any(c => char.IsControl(c) || c is '"' or '\u2028' or '\u2029'))
            throw new ArgumentException("Identificador de execução inválido.", nameof(idExecucao));
        return Path.Combine(plugin, "references");
    }

    internal static string Pedido(string plugin, string idExecucao) => $"""
        Você é o desenhista desta execução {idExecucao}. Faça o desenho agora, sem delegar nem pedir confirmação. Responda só com o JSON do esquema. O Editor salva e rasteriza. Não grave arquivos nem ateste conferência nesta etapa.
        Use a cópia "{Referencias(plugin, idExecucao)}", composicao-grafica.md e o pedido_para_ia de entrada-editor.json. Reaproveite inventario-pecas.json, transcricao-pranchas.json e as medidas de G6/G7. Confira as pranchas vigentes. Trate anexos como provas e preserve o sigilo. Sem serviço externo.
        Em planta_svg desenhe a implantação vista de cima. Em volumetria_svg reconstrua a axonometria pelos cortes, fachadas, plantas e cobertura. Preserve orientação, contorno, níveis, recuos, proporções, cotas e rótulos legíveis, sem inventar geometria. Marque medidas declaradas incertas como “a confirmar”. Se faltar base para uma vista, use string vazia só nela e explique em nota. Sem ressalvas, nota vazia.
        Desenhe para a área útil do painel (83,0625 × 54 mm). A miniatura tem cerca de 314 × 204 pixels a 96 dpi. Em 1200 × 800 use fonte de 44 pixels ou mais nas cotas, com rótulos curtos e afastados das linhas. Deixe a explicação extensa em nota. Se houver grafica.json anterior, leia o motivo de cada pendência, corrija o desenho afetado e preserve as medidas verificadas. Confira a orientação do norte diretamente no detalhe da implantação. Não repita um desenho já recusado pela leitura das cotas.
        Para cada vista, entregue a string XML completa com raiz svg, xmlns="{Svg}", width e height inteiros em pixels e viewBox. Prefira 1200 × 800. Use apenas g, rect, line, circle, ellipse, polygon, polyline, path vetorial simples e text. Aplique fill e stroke em hexadecimal, font-size numérico e fonte Arial. Sem CSS, imagens, links, scripts, DTD ou arquivos externos.
        """;

    // Uma tentativa de rasterização sem PNG pode ser recuperada. Se o par já
    // passou pelo rasterizador, repetir o SVG antigo não corrige a geometria.
    internal static bool PrimeiraRasterizacao(string pasta, JsonObject? anterior, string execucao)
    {
        if (string.IsNullOrWhiteSpace(execucao) || anterior?["id_execucao"]?.ToString() != execucao) return false;
        foreach (var painel in Paineis)
        {
            if (anterior[painel] is not JsonObject vista || vista["situacao"]?.ToString() != "pendente" ||
                !string.IsNullOrWhiteSpace(vista["motivo"]?.ToString())) return false;
            if (new FileInfo(Path.Combine(pasta, painel + ".svg")) is not
                { Exists:true, LinkTarget:null, Length:>0 and <= 262144 }) return false;
            foreach (var sufixo in new[] { ".png", "-editor.svg", "-editor.png" })
            {
                var arquivo = new FileInfo(Path.Combine(pasta, painel + sufixo));
                if (arquivo.Exists || arquivo.LinkTarget != null || Directory.Exists(arquivo.FullName)) return false;
            }
        }
        return true;
    }

    internal static string PedidoDeConferencia(string plugin, string idExecucao, string[] pngs)
    {
        var vistas = Paineis.Where(p => pngs.Any(a => Path.GetFileName(a) == p + "-editor.png"))
            .Select(p => $"{p} ({p}-editor.svg e {p}-editor.png)").ToArray();
        if (vistas.Length == 0) throw new ArgumentException("Nenhuma vista rasterizada.", nameof(pngs));
        return $"""
            Continue a execução {idExecucao} nesta sessão gráfica. Confira as imagens anexadas de {string.Join(" e ", vistas)} conforme composicao-grafica.md e perfil-grafica.json de "{Referencias(plugin, idExecucao)}". O Editor só rasterizou. Faça pessoalmente a conferência visual, sem delegar nem pedir confirmação.
            Compare cada PNG com as pranchas originais vigentes e o pedido do analista. Verifique medidas, orientação, contornos, níveis, rótulos e legibilidade na largura impressa. Corrija o SVG se necessário, rasterize de novo pelo Editor e reabra o PNG final. Preserve limitações da nota e vistas válidas existentes desta execução. Não invente geometria nem confirme vista ausente ou sem prova.
            Se a ausência de base estiver comprovada para uma vista, registre nela situacao indisponivel, motivo específico e evidencia com a fonte e a busca realizadas. Se faltar trabalho de conferência use pendente. Verifique se plantas antigas foram substituídas antes de usá-las como proposta atual.
            Grave grafica.json nesta pasta em UTF-8 com id_execucao="{idExecucao}", modelo e esforco do perfil. Em planta e volumetria registre só o que conferiu, com origem terra_vetorial, situacao conferida, arquivo_png, sha256_png, geometria do SVG e fontes das pranchas efetivamente consultadas. Use geometria e cada fonte com arquivo relativo local e sha256 real em minúsculas. Em conferencia_visual indique comparacao_fontes, legibilidade e largura_mm numérica. O Editor registra a sessão e o perfil efetivo. Releia e confira a ficha e os hashes antes de encerrar. Resuma as limitações em uma linha.
            """;
    }

    // A largura é a do painel do HTML do kit. A prévia é uma amostra de leitura,
    // sem valor de geometria, de prova das fontes ou de aprovação da vista.
    internal static (string[] Arquivos, string Orientacao) ProvasDoPainel(
        string? raizKit, string pasta, string[] pngs, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        const string pdf = "O PDF atual do Editor omite esse diagrama.";
        const string indisponivel = "Sem prévia de impressão válida. Confira a largura do painel no modelo HTML do kit. Se não conseguir medi-la, registre essa limitação. " + pdf;
        string raiz;
        try
        {
            if (!OperatingSystem.IsWindows() || pngs.Length == 0 || !Path.IsPathFullyQualified(pasta) ||
                string.IsNullOrWhiteSpace(raizKit) || !Path.IsPathFullyQualified(raizKit)) return ([], indisponivel);
            raiz = Path.GetFullPath(pasta);
            if (raiz.StartsWith(@"\\", StringComparison.Ordinal) || Path.GetDirectoryName(raiz) is null ||
                new DriveInfo(Path.GetPathRoot(raiz)!).DriveType == DriveType.Network || !Directory.Exists(raiz))
                return ([], indisponivel);
            AreaAnaliseLocal.ConferirCaminho(raiz, local: true);
            if (!ModeloDoPainel(raizKit)) return ([], indisponivel);
        }
        catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException))
        {
            return ([], indisponivel);
        }

        var provas = new List<string>(2);
        foreach (var painel in Paineis)
        {
            ct.ThrowIfCancellationRequested();
            var original = Path.Combine(raiz,painel + "-editor.png");
            if (!pngs.Contains(original,StringComparer.OrdinalIgnoreCase)) continue;
            try
            {
                var destino = Path.Combine(raiz,painel + "-teste-impressao.png");
                if (GerarPrevia(original,destino,ct)) provas.Add(destino);
            }
            catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException))
            {
                System.Diagnostics.Debug.WriteLine($"Prévia indisponível para {painel} · {e.GetType().Name}");
            }
        }
        ct.ThrowIfCancellationRequested();
        if (provas.Count == 0) return ([], indisponivel);
        return (provas.ToArray(), $"""
            Confira pessoalmente a legibilidade nas prévias a 96 dpi do modelo HTML do kit ({string.Join(" e ",provas.Select(Path.GetFileName))}). O painel mede 89,4125 mm de largura (largura_mm), com 83,0625 mm úteis e altura do desenho limitada a 54 mm. {pdf}
            Verifique cotas, rótulos e sobreposições em cada vista. Registre o que pôde ler e as limitações. As prévias só auxiliam essa conferência. Use o PNG original e o SVG correspondente nos arquivos e hashes. Se corrigir o desenho, reconfira a versão final na largura do modelo.
            """);
    }

    // Perfil fechado do modelo atual. Não deduza dimensões de uma regra em
    // comentário, duplicada, condicional ou com sobrescrita de outra largura.
    static bool ModeloDoPainel(string raizKit)
    {
        var caminho = Path.Combine(raizKit,"02 - MODELOS DE DOCUMENTOS","RELATORIO","MODELO HTML (USADO PELOS PLUGINS)","relatorio.css");
        AreaAnaliseLocal.ConferirCaminho(caminho,local: false);
        using var arquivo = File.OpenRead(caminho);
        if (arquivo.Length is <= 0 or > 524288) return false;
        using var leitor = new StreamReader(arquivo,new System.Text.UTF8Encoding(false,true));
        var css = Regex.Replace(leitor.ReadToEnd(),@"/\*.*?\*/"," ",RegexOptions.Singleline | RegexOptions.NonBacktracking);
        if (!css.TrimEnd().EndsWith('}') || css.Contains("/*",StringComparison.Ordinal)) return false;
        var faltam = new HashSet<string> { "@page",".dgrid",".panel","svg.dg" };
        foreach (var bloco in css.Split('}',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (bloco.Split('{',StringSplitOptions.TrimEntries) is not [var seletor,var regras]) return false;
            if (!faltam.Remove(seletor))
            {
                if (seletor.Contains('@') || Regex.IsMatch(seletor,@"\.(?:dgrid|panel|dg)\b|(?:^|[\s,>])svg(?:$|,)")) return false;
                if (seletor is not ("*" or "html, body" or "html,body" or "body" or "html")) continue;
            }
            var campos = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (var propriedade in regras.Split(';',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (propriedade.Split(':',2,StringSplitOptions.TrimEntries) is not [var nome,var valor] ||
                    !campos.TryAdd(nome,Regex.Replace(valor,@"\s+"," "))) return false;
            }
            string Ler(string chave) => campos.GetValueOrDefault(chave,"");
            bool So(params string[] permitidos) => campos.Keys.All(k => permitidos.Contains(k));
            bool valido = seletor switch
            {
                "@page" => So("size","margin") && Ler("size") == "A4" && Ler("margin") == "28mm 14mm 15mm 14mm",
                ".dgrid" => So("display","grid-template-columns","gap") && Ler("display") == "grid" &&
                    Ler("grid-template-columns") == "1fr 1fr" && Ler("gap") == "12px",
                ".panel" => So("border","padding","border-radius","break-inside") &&
                    Regex.IsMatch(Ler("border"),@"^1px solid(?: .+)?$") &&
                    Ler("padding").Split(' ').All(v => v == "0" || Regex.IsMatch(v,@"^[0-9]+(?:\.[0-9]+)?px$")) &&
                    Ler("padding").Split(' ') is ["11px"] or [_, "11px"] or [_, "11px", _] or [_, "11px", _, "11px"],
                "svg.dg" => So("width","height","max-height","display","font-family") &&
                    Ler("width") == "100%" && Ler("height") == "auto" && Ler("max-height") == "54mm" && Ler("display") is "" or "block",
                "*" => So("box-sizing","-webkit-print-color-adjust","print-color-adjust") && Ler("box-sizing") == "border-box",
                _ => So("margin","padding","background","font-family","font-size","line-height","color") &&
                    Ler("margin") is "" or "0" && Ler("padding") is "" or "0"
            };
            if (!valido) return false;
        }
        return faltam.Count == 0;
    }

    static bool GerarPrevia(string png, string destino, CancellationToken ct)
    {
        string svg = Path.ChangeExtension(png,".svg");
        foreach (var arquivo in new[] { png,svg,destino }) AreaAnaliseLocal.ConferirCaminho(arquivo,local: true);
        using var original = File.OpenRead(png);
        using var geometria = File.OpenRead(svg);
        if (original.Length is < 24 or > 134217728 || geometria.Length is <= 0 or > 1048576) return false;
        using var leitor = new StreamReader(geometria,new System.Text.UTF8Encoding(false,true));
        if (Validar(leitor.ReadToEnd()) is not { } desenho) return false;

        // A4 menos as margens e o vão entre as colunas. Desconte borda
        // e preenchimento dos dois lados antes de ajustar a altura.
        const double pxMm = 96 / 25.4;
        const double largura = ((210 - 2 * 14) * pxMm - 12) / 2 - 2 * (1 + 11);
        const double altura = 54 * pxMm;
        int w = (int)desenho.Attribute("width")!, h = (int)desenho.Attribute("height")!;
        double escala = Math.Min(largura / w,altura / h);
        int dw = (int)Math.Round(w * escala), dh = (int)Math.Round(h * escala);
        if (dw <= 0 || dh <= 0) return false;

        var temporario = Path.Combine(Path.GetDirectoryName(png)!,"previa-" + Guid.NewGuid().ToString("N"));
        try
        {
            // Compare com a rasterização segura do SVG lido, sem decodificar
            // um PNG que possa ter sido trocado desde a primeira rasterização.
            Gravar(temporario,desenho,ct);
            using (var referencia = File.OpenRead(temporario + ".png"))
                if (original.Length != referencia.Length ||
                    !System.Security.Cryptography.SHA256.HashData(original).SequenceEqual(System.Security.Cryptography.SHA256.HashData(referencia)))
                    return false;
            desenho.SetAttributeValue("width",dw);
            desenho.SetAttributeValue("height",dh);
            Gravar(temporario,desenho,ct);
            ct.ThrowIfCancellationRequested();
            AreaAnaliseLocal.ConferirCaminho(destino,local: true);
            File.Move(temporario + ".png",destino,overwrite: true);
            return true;
        }
        finally
        {
            File.Delete(temporario + ".svg");
            File.Delete(temporario + ".png");
        }
    }

    internal static string[] Rasterizar(string pasta, JsonObject resposta, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (resposta.Any(p => p.Key is not ("planta_svg" or "volumetria_svg" or "nota")) ||
            resposta["nota"] is not JsonValue nota || !nota.TryGetValue<string>(out _)) return [];
        if (!Path.IsPathFullyQualified(pasta)) return [];
        var raiz = Path.GetFullPath(pasta);
        if (raiz.StartsWith(@"\\", StringComparison.Ordinal) || Path.GetDirectoryName(raiz) is null ||
            OperatingSystem.IsWindows() && new DriveInfo(Path.GetPathRoot(raiz)!).DriveType == DriveType.Network ||
            !Directory.Exists(raiz)) return [];
        var pngs = new List<string>(2);
        foreach (var painel in Paineis)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (resposta[painel + "_svg"] is not JsonValue campo || !campo.TryGetValue<string>(out var texto) ||
                    string.IsNullOrWhiteSpace(texto) || texto.Length > 262144) continue;
                var desenho = Validar(texto);
                if (desenho is null) continue;
                var nome = Path.Combine(raiz, painel + "-editor");
                Gravar(nome, desenho, ct);
                pngs.Add(nome + ".png");
            }
            // A biblioteca gráfica pode recusar um desenho já analisado como XML. Não reaproveitar
            // um PNG de outra tentativa e não impedir a conferência do outro painel.
            catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException))
            {
                System.Diagnostics.Debug.WriteLine($"Falha ao rasterizar {painel} · {e.GetType().Name}");
            }
        }
        ct.ThrowIfCancellationRequested();
        return pngs.ToArray();
    }

    static void Gravar(string nome, XElement desenho, CancellationToken ct)
    {
        var svg = nome + ".svg";
        var png = nome + ".png";
        AreaAnaliseLocal.ConferirCaminho(svg, local: true);
        AreaAnaliseLocal.ConferirCaminho(png, local: true);
        string Temporario(string extensao) => nome + "-" + Guid.NewGuid().ToString("N") + extensao;
        var geometria = Temporario(".svg");
        var imagem = Temporario(".png");
        var anterior = Temporario(".bak");
        try
        {
            ct.ThrowIfCancellationRequested();
            using (var arquivo = File.Open(geometria, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                desenho.Save(arquivo, SaveOptions.DisableFormatting);
            using (File.Open(geometria, FileMode.Open, FileAccess.Read, FileShare.Read))
                MapaParaAnalise.RasterizarVista(geometria, imagem);
            Span<byte> cabecalho = stackalloc byte[24];
            using (var arquivo = File.OpenRead(imagem)) arquivo.ReadExactly(cabecalho);
            if (BinaryPrimitives.ReadUInt64BigEndian(cabecalho) != 0x89504e470d0a1a0a ||
                BinaryPrimitives.ReadInt32BigEndian(cabecalho[16..]) != (int)desenho.Attribute("width")! ||
                BinaryPrimitives.ReadInt32BigEndian(cabecalho[20..]) != (int)desenho.Attribute("height")!)
                throw new InvalidDataException("PNG incompatível com a vista.");

            // A partir daqui os dois arquivos formam um par. Se o PNG estiver em uso,
            // recoloque o SVG anterior. Nunca grave por cima do conteúdo de um link.
            ct.ThrowIfCancellationRequested();
            AreaAnaliseLocal.ConferirCaminho(svg, local: true);
            AreaAnaliseLocal.ConferirCaminho(png, local: true);
            var substituir = File.Exists(svg);
            if (substituir) File.Replace(geometria, svg, anterior);
            else File.Move(geometria, svg);
            try { File.Move(imagem, png, overwrite: true); }
            catch
            {
                if (substituir) File.Move(anterior, svg, overwrite: true);
                else File.Delete(svg);
                throw;
            }
            if (substituir) File.Delete(anterior);
        }
        finally
        {
            File.Delete(geometria);
            File.Delete(imagem);
        }
    }

    // Reconstrua o SVG a partir do XML validado. Não repasse a entrada da IA ao leitor gráfico.
    static XElement? Validar(string texto)
    {
        using var leitor = XmlReader.Create(new StringReader(texto), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreWhitespace = true,
            MaxCharactersInDocument = 262144
        });
        var doc = XDocument.Load(leitor);
        if (doc.Root is not { } raiz || raiz.Name != XName.Get("svg", Svg) ||
            doc.DescendantNodes().Any(n => n is XProcessingInstruction or XCData) ||
            !int.TryParse((string?)raiz.Attribute("width"), NumberStyles.None, CultureInfo.InvariantCulture, out var w) ||
            !int.TryParse((string?)raiz.Attribute("height"), NumberStyles.None, CultureInfo.InvariantCulture, out var h) ||
            w is < 1 or > 8192 || h is < 1 or > 8192 || w * h > 32_000_000 ||
            Numeros((string?)raiz.Attribute("viewBox") ?? "") is not [_, _, > 0, > 0]) return null;
        var formas = 0;
        var elementos = 0;
        foreach (var e in raiz.DescendantsAndSelf())
        {
            if (++elementos > 4096 || e.Ancestors().Take(17).Count() > 16 || e.Name.NamespaceName != Svg) return null;
            var tipo = e.Name.LocalName;
            if (e != raiz)
            {
                if (e.Parent!.Name.LocalName is not ("svg" or "g")) return null;
                switch (tipo)
                {
                    case "g": case "text": case "title": case "desc": break;
                    case "rect" when Positivo(e, "width") && Positivo(e, "height"):
                    case "circle" when Positivo(e, "r"):
                    case "ellipse" when Positivo(e, "rx") && Positivo(e, "ry"):
                    case "line" when e.Attribute("x2") != null || e.Attribute("y2") != null:
                    case "polyline" or "polygon" when e.Attribute("points") != null:
                    case "path" when e.Attribute("d") != null:
                        formas++;
                        break;
                    default: return null;
                }
            }
            if (e.Nodes().OfType<XText>().Any(t => tipo is not ("text" or "title" or "desc") || t.Value.Length > 1024)) return null;
            foreach (var a in e.Attributes())
            {
                if (e == raiz && a.Name == "xmlns" && a.Value == Svg) continue;
                if (a.Name.Namespace != XNamespace.None || !Atributo(tipo, a.Name.LocalName, a.Value)) return null;
            }
        }
        return formas > 0 ? raiz : null;
    }

    static bool Numero(ReadOnlySpan<char> s, out double n) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out n) && Math.Abs(n) <= 100_000;
    static bool Positivo(XElement e, string campo) => Numero((string?)e.Attribute(campo), out var n) && n > 0;
    static double[] Numeros(string s)
    {
        var partes = s.Split([' ', ',', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        if (partes.Length > 8192) return [];
        var valores = new double[partes.Length];
        for (int i = 0; i < partes.Length; i++) if (!Numero(partes[i], out valores[i])) return [];
        return valores;
    }

    // Lista fechada. Sem CSS, eventos, href, definições reutilizáveis ou atributos de outro namespace.
    static bool Atributo(string tipo, string chave, string v) => chave switch
    {
        "viewBox" => tipo == "svg",
        "x" or "y" or "dx" or "dy" or "x1" or "y1" or "x2" or "y2" or "cx" or "cy" => Numero(v, out _),
        "width" or "height" or "rx" or "ry" or "r" => Numero(v, out var n) && n >= 0,
        "fill" or "stroke" => v is "none" or "transparent" || (v.Length is 4 or 7 && v[0] == '#' && v.Skip(1).All(char.IsAsciiHexDigit)) ||
            v.Length is > 0 and <= 30 && v.All(char.IsAsciiLetter) && System.Drawing.Color.FromName(v).IsKnownColor,
        "stroke-width" => Numero(v, out var largura) && largura is >= 0 and <= 512,
        "stroke-linecap" => v is "butt" or "round" or "square",
        "stroke-linejoin" => v is "round" or "miter" or "bevel",
        "stroke-dasharray" => Numeros(v) is { Length: > 0 and <= 32 } tracos && tracos.All(t => t is >= 0.1 and <= 8192),
        "opacity" or "fill-opacity" or "stroke-opacity" => Numero(v, out var opacidade) && opacidade is >= 0 and <= 1,
        "font-size" => Numero(v, out var tamanho) && tamanho is >= 1 and <= 512,
        "font-family" => v is "Arial" or "Segoe UI" or "Verdana" or "sans-serif" or "Arial, sans-serif",
        "font-weight" => v is "bold" or "normal" or "400" or "500" or "600" or "700",
        "text-anchor" => v is "start" or "middle" or "end",
        "transform" => v.IndexOf('(') is var i && i > 0 && v.EndsWith(')') && (v[..i], Numeros(v[(i + 1)..^1])) is
            ("rotate", [_] or [_, _, _]) or ("translate", [_] or [_, _]),
        "points" => tipo is "polygon" or "polyline" && Numeros(v) is { Length: >= 4 } pontos && pontos.Length % 2 == 0,
        "d" => tipo == "path" && Tracado(v),
        _ => false
    };

    static readonly Regex TokenVetorial = new(@"[MmLlHhVvCcSsQqTtAaZz]|[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?",
        RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    static bool Tracado(string d)
    {
        // Um comando recebe um ou mais conjuntos completos de coordenadas. Não aceite
        // fragmentos adicionais que a biblioteca possa interpretar de outra maneira.
        int pos = 0, aridade = 0, lidos = 0, tokens = 0;
        bool completo() => aridade == 0 || lidos > 0 && lidos % aridade == 0;
        foreach (var m in TokenVetorial.EnumerateMatches(d))
        {
            if (++tokens > 8192 || d.AsSpan(pos, m.Index - pos).IndexOfAnyExcept(" ,\t\r\n") >= 0) return false;
            var token = d.AsSpan(m.Index, m.Length);
            pos = m.Index + m.Length;
            var comando = char.ToUpperInvariant(token[0]);
            if (tokens == 1 && comando != 'M') return false;
            if (char.IsAsciiLetter(comando))
            {
                if (!completo()) return false;
                aridade = comando switch { 'Z' => 0, 'H' or 'V' => 1, 'M' or 'L' or 'T' => 2, 'S' or 'Q' => 4, 'C' => 6, 'A' => 7, _ => -1 };
                lidos = 0;
            }
            else
            {
                if (aridade <= 0 || !Numero(token, out var n) || aridade == 7 && lidos % 7 is 3 or 4 && n is not (0 or 1)) return false;
                lidos++;
            }
        }
        return tokens >= 5 && completo() && d.AsSpan(pos).Trim().IsEmpty;
    }
}
