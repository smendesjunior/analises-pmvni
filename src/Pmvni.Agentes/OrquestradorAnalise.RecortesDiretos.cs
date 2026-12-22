using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pmvni.Revisao;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    internal sealed record RecorteDireto(int Peca, string Sha, int Pagina, string Tipo)
    {
        internal int Ordem { get; init; }
    }

    // Localiza uma possível vista. A data, a função da prancha e sua relação
    // com a proposta atual ainda precisam ser conferidas pelo responsável.
    static bool IndicioDePrancha(string s)
    {
        bool Tem(string padrao) => Regex.IsMatch(s,padrao,RegexOptions.CultureInvariant);
        var escala = Tem(@"\b(?:ESC(?:ALA)?\.?\s*[:=]?\s*)?1\s*[:/]\s*(?:[1-9]\d{1,3})\b");
        var planta = Tem(@"\bPLANTA(?:S)?\b");
        var titulo = Tem(@"(?:^|[\n|])\s*(?:(?:(?:FOLHA|PRANCHA)\s*)?[0-9]{1,3}(?:/[0-9]{1,3})?[. :–-]+)?" +
            @"(?:PLANTAS?\b|PAVIMENTO\b|FACHADA\b|CORTE [A-Z]\b)");
        var vistas = Tem(@"\b(?:SITUACAO|IMPLANTACAO|LOCALIZACAO|COBERTURA|CORTES?|FACHADAS?|PAVIMENTO|TERREO)\b");
        var ambientes = Tem(@"\b(?:SALA|DORMITORIO|QUARTO|COZINHA|GARAGEM|BANHEIRO|VARANDA|CIRCULACAO)\b") &&
            Tem(@"\d\s*M(?:2\b|²)");
        return planta && (titulo && (escala || vistas || ambientes) || escala && ambientes) ||
            escala && (titulo && vistas || ambientes);
    }

    static string AssuntoDaVista(int grupo) => grupo switch
    {
        3 => "TOPOGRAFIA|PERFIL|PASSEIO|CALCADA|SITUACAO|NIVEL",
        4 => "ZONEAMENTO|ZONA|USO|SITUACAO",
        6 => "AREAS|INDICES|PERMEAVEL|OCUPACAO",
        7 => "AFASTAMENTO|DIVISA|CORTE|FACHADA|IMPLANTACAO",
        8 => "PLANTA BAIXA|ILUMINACAO|VENTILACAO|ESQUADRIAS",
        9 => "ESCADA|CIRCULACAO|CORRIMAO",
        10 => "ACESSIVEL|ACESSIBILIDADE|RAMPA|PCD",
        11 => "VAGAS?|MANOBRA|ESTACIONAMENTO|GARAGEM",
        12 => "COBERTURA|DRENAGEM|RESERVATORIO|ESGOTO",
        13 => "INCENDIO|CBMES|SAIDA DE EMERGENCIA",
        14 => "REFORMA|EXISTENTE|DEMOLIR|REGULARIZACAO",
        _ => "PLANTA|CORTE|FACHADA|SITUACAO"
    };

    internal static IEnumerable<RecorteDireto> SelecionarRecortes(int grupo, int numero, string sha, string? categoria, string texto)
    {
        if (grupo is < 1 or > 14 || numero < 1 || sha is not { Length: 64 } || !sha.All(char.IsAsciiHexDigit) ||
            string.IsNullOrWhiteSpace(texto)) yield break;
        // A saída compacta do extrator preserva inclusive páginas sem camada de texto.
        var partes = Regex.Split(texto, @"(?m)^--- página ([1-9][0-9]*) ---\r?$");
        for (int i = 1; i + 1 < partes.Length; i += 2)
        {
            if (!int.TryParse(partes[i], out var pagina)) continue;
            var trecho = Regex.Replace(partes[i+1].Trim().Normalize(NormalizationForm.FormD),@"\p{Mn}","").ToUpperInvariant();
            var escaneada = trecho.Length <= 320;
            var desenho = categoria is "projetos" or "outros_documentos" && IndicioDePrancha(trecho);
            var assunto = Regex.IsMatch(trecho,@"\b(?:" + AssuntoDaVista(grupo) + @")\b");
            string? tipo = (grupo, categoria) switch
            {
                (1 or 2, "projetos") when pagina <= 2 || desenho => "carimbo",
                (2, "outros_documentos") when desenho => "carimbo",
                (2, "outros_documentos") when escaneada && trecho.Contains("REQUERIMENTO") => "requerimento",
                (2, "outros_documentos") when escaneada && Regex.IsMatch(trecho,@"\b(CERTIDAO|MATRICULA|REGISTRO DE IMOVEIS)\b") => "registro",
                (>=3, "outros_documentos") when desenho => "prancha_historica",
                (>=3, "projetos") when desenho || assunto || pagina <= 2 &&
                    (grupo is 5 or 8 || trecho.Length == 0 || Regex.IsMatch(trecho,@"\b(PLANTA|PROJETO|PRANCHA|FACHADA|CORTE)\b")) => "prancha",
                (1 or 2, "escritura_certidao") when escaneada => "registro",
                (2, "outros_documentos") when escaneada => "documento",
                (1, "outros_documentos" or "art_rrt") when escaneada => "documento",
                _ => null
            };
            if (tipo is not null) yield return new(numero, sha, pagina, tipo)
            {
                Ordem = grupo <= 2 ? 0 : assunto ? 0 : desenho ? 1 : 2
            };
        }
    }

    internal static RecorteDireto[] OrdenarRecortes(int grupo, IEnumerable<RecorteDireto> candidatos, int teto)
    {
        if (teto <= 1 || grupo is < 1 or > 14) return [];
        int limite = Math.Min(grupo is 1 or 5 ? 6 : grupo == 2 ? 5 : 4, teto - (teto >= 8 ? 2 : 1));
        string[] tipos = grupo switch
        {
            1 => ["carimbo","registro","documento"],
            2 => ["requerimento","registro","carimbo","documento"],
            _ => ["prancha","prancha_historica"]
        };
        // Alterne tipos e peças antes de repetir páginas do mesmo documento.
        var vistas = candidatos.Where(r => r.Peca > 0 && r.Pagina > 0 && tipos.Contains(r.Tipo) &&
            r.Sha is { Length: 64 } && r.Sha.All(char.IsAsciiHexDigit))
            .OrderBy(r => Array.IndexOf(tipos,r.Tipo))
            .DistinctBy(r => (r.Sha.ToLowerInvariant(),r.Pagina)).ToLookup(r => r.Tipo);
        return tipos.SelectMany(tipo => vistas[tipo].GroupBy(r => r.Peca)
            .SelectMany(g => g.OrderBy(r=>r.Ordem).ThenBy(r=>r.Pagina).Select((r,i)=>(r,i)))
            .OrderBy(v=>v.i).ThenBy(v=>v.r.Ordem).ThenBy(v=>v.r.Peca)
            .Select((v,vez)=>(v.r,vez)))
            .OrderBy(v=>v.vez).Take(limite).Select(v=>v.r).ToArray();
    }

    // A folha completa só localiza a vista. Em folhas grandes, reduza a
    // resolução da visão geral em vez de deixar a página sem imagem.
    internal static int DpiDeOrientacao(int largura, int altura, long bytes)
    {
        if (largura < 1 || altura < 1 || bytes <= 0) throw new InvalidDataException("Vista sem dimensões válidas.");
        if (Math.Max(largura,altura) <= 2048 && (long)largura*altura <= 4000000 && bytes <= 4000000) return 55;
        double fator = Math.Min(1824.0 / Math.Max(largura,altura), Math.Sqrt(3400000.0 / bytes));
        fator = Math.Min(fator, Math.Sqrt(3000000.0 / ((long)largura*altura)));
        return Math.Clamp((int)Math.Floor(55*fator / 5)*5, 1, 50);
    }

    internal static int[] AreaDoRecorte(string tipo, int largura, int altura)
    {
        // Vista de orientação a 55 dpi. Somente o carimbo ou o corpo de um documento
        // sem texto são recortados a 165 dpi. Sem mosaico ou ampliação da página toda.
        if (tipo is "prancha" or "prancha_historica" || largura < 240 || altura < 240 || largura > 8000 || altura > 8000) return [];
        int w = largura * 3, h = altura * 3;
        if (tipo == "carimbo")
        {
            if (largura < 800 || altura < 540) return [];
            int dx = Math.Min(w / 2, 1480), dy = Math.Min(h / 2, 1140);
            return [w - dx, h - dy, dx, dy];
        }
        if (tipo is not ("documento" or "registro" or "requerimento") || largura > 680 || altura > 850) return [];
        int x = Math.Min(w * 9 / 10, 1500), y = Math.Min(h * 9 / 10, 1580);
        return [(w-x)/2, (h-y)/2, x, y];
    }

    // Uma instância por execução. A primeira preparação cabe ao plugin, que
    // valida a origem e a versão do extrator. As demais compartilham a tarefa.
    internal sealed partial class CacheDeVistas(string pasta, Func<string,string[],Task<JsonObject>> script,
        Func<string[],CancellationToken,Task<JsonObject>>? renderizar = null,CancellationToken cancelamento = default)
    {
        readonly ConcurrentDictionary<string,Lazy<Task<(string Arquivo,string Hash)>>> vistas = new();

        static string[] Argumentos(RecorteDireto alvo,int dpi,int[] area)
        {
            if (alvo.Peca < 1 || alvo.Pagina < 1 || alvo.Sha is not { Length: 64 } || !alvo.Sha.All(char.IsAsciiHexDigit)
                || dpi is < 1 or > 600 || area.Length is not (0 or 4) ||
                area.Length == 4 && (area[0] < 0 || area[1] < 0 || area[2] < 1 || area[3] < 1))
                throw new InvalidDataException("Parâmetros do recorte inválidos.");
            static string Numero(int n) => n.ToString(CultureInfo.InvariantCulture);
            return [alvo.Sha.ToLowerInvariant(),"pagina",Numero(alvo.Pagina),Numero(dpi),..area.Select(Numero)];
        }

        string? CaminhoDaFonte(RecorteDireto alvo) =>
            LerRegistroParcial(Path.Combine(pasta,"entrada-editor.json"))?["pecas"] is JsonArray pecas &&
            alvo.Peca<=pecas.Count && pecas[alvo.Peca-1] is JsonObject fonte &&
            alvo.Sha.Equals(fonte["sha256"]?.ToString(),StringComparison.OrdinalIgnoreCase) &&
            fonte["caminho"]?.ToString() is string caminho && Path.IsPathFullyQualified(caminho) ? caminho : null;

        static bool MesmoPdf(RecorteDireto alvo,string caminho,CancellationToken ct) =>
            alvo.Sha.Equals(EstadoDisco.Ler(caminho,ct).Sha256,StringComparison.OrdinalIgnoreCase);

        internal async Task<string> ObterAsync(RecorteDireto alvo,int dpi,int[]? area = null,CancellationToken ct = default)
        {
            if (!ct.CanBeCanceled) ct=cancelamento;
            ct.ThrowIfCancellationRequested();
            var args=Argumentos(alvo,dpi,area??[]);
            var chave = string.Join(' ',args);
            var nova = new Lazy<Task<(string Arquivo,string Hash)>>(async () =>
            {
                var preparado = await script("preparar-peca.mjs",args).ConfigureAwait(false);
                var arquivo = preparado["arquivo"]?.ToString() ?? "";
                return (arquivo,ConferirVista(arquivo,pasta,dpi == 55,ct));
            });
            var tarefa = vistas.GetOrAdd(chave,nova);
            (string Arquivo,string Hash) vista;
            try { vista = await tarefa.Value.ConfigureAwait(false); }
            catch { vistas.TryRemove(new(chave,tarefa)); throw; }
            ct.ThrowIfCancellationRequested();
            if (tarefa != nova)
            {
                // Uma troca não é falha de renderização. Conserve o hash confirmado
                // para que um PNG e um comprovante adulterados não sejam aceitos
                // numa nova tentativa. Um bloqueio temporário admite nova leitura.
                if (CaminhoDaFonte(alvo) is not { } caminho || !MesmoPdf(alvo,caminho,ct))
                    throw new InvalidDataException("A origem da vista mudou depois da primeira leitura.");
                if (vista.Hash != ConferirVista(vista.Arquivo,pasta,dpi == 55,ct))
                    throw new InvalidDataException("O recorte não corresponde ao hash confirmado na primeira leitura.");
            }
            return vista.Arquivo;
        }
    }

    static string ConferirVista(string arquivo,string pasta,bool orientacao = false,CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var (w,h) = TamanhoDaVista(arquivo,pasta);
        var esperado = Path.Combine(Path.GetDirectoryName(arquivo)!,"sha256");
        if (w < 1 || h < 1 || (long)w*h > 6000000 && (!orientacao || w > 8000 || h > 8000) ||
            new FileInfo(esperado) is not { Exists:true, LinkTarget:null, Length:64 })
            throw new InvalidDataException("Recorte sem dimensões ou identificação válida.");
        var hash = EstadoDisco.Ler(arquivo,ct).Sha256;
        if (!hash.Equals(File.ReadAllText(esperado),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Integridade do recorte não confirmada.");
        return hash;
    }

    internal static JsonArray AnexarRecortesDaAuditoria(
        JsonArray itens, string pasta, List<string> imagens)
    {
        var ordem = new JsonArray();
        foreach (var i in itens.OfType<JsonObject>())
        {
            // A seleção do recorte foi feita pelo responsável na peça. Na ausência
            // do vínculo válido, o auditor identifica a região no original.
            var fontes = (i["fontes"] as JsonArray ?? [])
                .OfType<JsonObject>().Select(f => f["recorte"]?.ToString())
                .Append(i["recorte"]?.ToString()).Append((i["prova"] as JsonObject)?["recorte"]?.ToString());
            foreach (var arquivo in fontes.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(arquivo)) continue;
                try
                {
                    _ = ConferirVista(arquivo,pasta);
                    var pos = imagens.FindIndex(a => a.Equals(arquivo,StringComparison.OrdinalIgnoreCase));
                    if (pos < 0)
                    {
                        if (imagens.Count >= 6) continue;
                        pos = imagens.Count;
                        imagens.Add(arquivo);
                    }
                    ordem.Add(new JsonObject { ["id"] = i["id"]?.ToString(), ["imagem"] = pos+1, ["arquivo"] = arquivo });
                    break;
                }
                catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException) { }
            }
        }
        return ordem;
    }

    internal static (int X, int Y) TamanhoDaVista(string arquivo, string pasta)
    {
        if (string.IsNullOrWhiteSpace(arquivo) || !Path.IsPathFullyQualified(arquivo))
            throw new InvalidDataException("Caminho da imagem ausente ou relativo.");
        var raiz = Path.Combine(Path.GetDirectoryName(pasta)!, "cache-pecas") + Path.DirectorySeparatorChar;
        string caminho;
        try { caminho = Path.GetFullPath(arquivo); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        { throw new InvalidDataException("Caminho da imagem inválido.", e); }
        if (!caminho.StartsWith(raiz, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetDirectoryName(Path.GetDirectoryName(caminho)), Path.TrimEndingDirectorySeparator(raiz), StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(Path.GetDirectoryName(caminho)) is not { Length: 64 } chave || !chave.All(char.IsAsciiHexDigit) ||
            Path.GetFileName(caminho) != "pagina.png" || new FileInfo(caminho).LinkTarget is not null ||
            new DirectoryInfo(Path.GetDirectoryName(caminho)!).LinkTarget is not null ||
            new DirectoryInfo(raiz).LinkTarget is not null)
            throw new InvalidDataException("Vista fora do cache da execução.");
        using var fp = File.OpenRead(caminho);
        Span<byte> cabecalho = stackalloc byte[24];
        fp.ReadExactly(cabecalho);
        if (!cabecalho[..8].SequenceEqual(new byte[] { 137,80,78,71,13,10,26,10 }) || !cabecalho[12..16].SequenceEqual("IHDR"u8))
            throw new InvalidDataException("A vista não é uma imagem PNG válida.");
        return (BinaryPrimitives.ReadInt32BigEndian(cabecalho[16..]), BinaryPrimitives.ReadInt32BigEndian(cabecalho[20..]));
    }
}
