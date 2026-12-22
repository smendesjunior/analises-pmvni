using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Legislacao;

public static class NormaDoKit
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    // O esquema 2 do recibo é entendido também pelo Editor anterior. Uma versão à parte identifica
    // o parser que reconhece as transcrições de artigos em leis alteradoras.
    // 3 (2026-12-21): a norma licenciada cujo PDF está no kit deixou de ser só referência; o índice antigo é refeito com o texto.
    const int VersaoDispositivos = 3;

    /// <summary>Aviso gravado no índice da norma licenciada (ABNT) cujo PDF o analista mantém no kit: o texto serve à consulta
    /// interna e o <c>consultar-norma.mjs</c> repassa o aviso em cada resposta.</summary>
    public const string NotaLicenca = "Norma licenciada (ABNT), cópia do acesso do analista: uso em consulta interna. " +
        "Cite o item e a página e parafraseie; não transcreva trechos longos nem redistribua.";

    static JsonArray Dispositivos(IReadOnlyList<string> paginas) =>
        JsonSerializer.SerializeToNode(LeituraPadronizada.Estruturar(paginas)
            .Where(b => b.Tipo is not (TipoBlocoLei.Texto or TipoBlocoLei.Figura))
            .Select(b => new { tipo = b.Tipo.ToString(), rotulo = b.Rotulo, pagina = b.Pagina }), Json)!.AsArray();

    /// <summary>O índice <c>pmvni.norma.v1</c> que o <c>consultar-norma.mjs</c> dos plugins lê: <paramref name="arquivo"/> é o nome do PDF ao lado
    /// do índice (o mesmo nome do JSON com <c>.pdf</c>) e <paramref name="hash"/>, o SHA-256 dele. Numa norma licenciada sem cópia no kit
    /// (<paramref name="pdfNoKit"/> falso), o índice só referencia a norma: sem páginas, <c>pdf_no_kit: false</c> e o nome do arquivo recebido em
    /// <c>arquivo_original</c>. Com <paramref name="licenca"/>, o índice tem o texto e leva o aviso de uso em <c>licenca</c>.</summary>
    public static byte[] Criar(string arquivo, string hash, IReadOnlyList<string> paginas, bool licenciada, string? titulo = null,
        bool pdfNoKit = true, string? arquivoOriginal = null, string? licenca = null)
    {
        var dispositivos = licenciada ? new JsonArray() : Dispositivos(paginas);
        var indice = JsonSerializer.SerializeToNode(new {
            esquema = "pmvni.norma.v1", arquivo, titulo = titulo ?? Path.GetFileNameWithoutExtension(arquivo), sha256 = hash, total_paginas = paginas.Count,
            modo = licenciada ? "referencia_licenciada" : "texto_por_pagina",
            paginas = licenciada ? [] : paginas.Select((texto, i) => new { pagina = i + 1, texto, sem_texto_pesquisavel = string.IsNullOrWhiteSpace(texto) }).ToArray(),
            dispositivos
        }, Json)!.AsObject();
        if (!licenciada && !string.IsNullOrWhiteSpace(licenca)) indice["licenca"] = licenca;
        if (!pdfNoKit) indice["pdf_no_kit"] = false;
        if (arquivoOriginal is not null && arquivoOriginal != arquivo) indice["arquivo_original"] = arquivoOriginal;
        return JsonSerializer.SerializeToUtf8Bytes(indice, Json);
    }

    static string Hash(string path)
    {
        using var f = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(f));
    }

    // Tanto o sublinhado como o número podem encostar na sigla (ABNT_NBR_9050, NBR9050, ABNTNBR9050).
    static bool NomeLicenciado(string nome) => Regex.IsMatch(nome,
        @"(?<!\p{L})(?:ABNT(?:NBR)?|NBR)(?:ISO(?:IEC)?|IEC|NM)?(?!\p{L})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static void Gravar(string path, byte[] bytes, bool sobrescrever = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(tmp, bytes);
            AcervoLegislacao.ComRepeticao(() => File.Move(tmp, path, overwrite: sobrescrever));
        }
        finally { File.Delete(tmp); }
    }

    // Um Editor antigo pode ter registrado bytes e data corretos de um índice que ainda omite artigos.
    // Confira uma vez usando o próprio texto do kit. Nas normas já completas, só o recibo local muda.
    static bool ConferirDispositivos(string path, JsonObject recibo, string caminhoRecibo)
    {
        if (recibo["versao_dispositivos"] is JsonValue v && v.TryGetValue<int>(out var versao) && versao >= VersaoDispositivos)
            return true;
        JsonObject indice;
        try
        {
            if (JsonNode.Parse(File.ReadAllBytes(path)) is not JsonObject objeto) return false;
            indice = objeto;
        }
        catch (JsonException) { return false; }
        // Só chega aqui a norma com PDF no kit: a que ainda é só referência foi gravada por um Editor anterior e é refeita com o texto.
        if (indice["modo"]?.ToString() == "referencia_licenciada") return false;
        if (indice["paginas"] is not JsonArray paginas ||
            !JsonNode.DeepEquals(indice["dispositivos"], Dispositivos(paginas.Select(p => p?["texto"]?.ToString() ?? "").ToArray())))
            return false;
        recibo["versao_dispositivos"] = VersaoDispositivos;
        Gravar(caminhoRecibo, JsonSerializer.SerializeToUtf8Bytes(recibo, Json));
        return true;
    }

    // O catálogo do Editor é a fila durável. O recibo local só é gravado depois da publicação no inventário.
    public static void Sincronizar(string kit, AcervoLegislacao acervo, Anexo anexo)
    {
        // A reindexação também passa por aqui, inclusive com anexos ainda presentes em sessões antigas.
        if (AcervoLegislacao.ExemploDeTeste(anexo.Sha256)) return;
        if (!Regex.IsMatch(anexo.Id, @"\A[A-Za-z0-9_-]{1,80}\z")) throw new InvalidDataException("Identificador de norma inválido.");
        kit = Path.GetFullPath(kit);
        var pasta = Path.Combine(kit, "03 - LEGISLACAO");
        var inventario = Path.Combine(kit, "00 - INDICE DO KIT", "indice_do_kit.json");
        var recibo = Path.Combine(acervo.Pasta, "indices-kit", anexo.Id + ".json");
        if (File.Exists(recibo))
        {
            JsonNode? r;
            try { r = JsonNode.Parse(File.ReadAllText(recibo)); } catch (JsonException) { r = null; }
            if (r is JsonObject dados && r["kit"]?.ToString() == kit && r["sha256"]?.ToString() == anexo.Sha256 &&
                r["esquema"]?.ToString() == "2" && r["titulo"]?.ToString() == anexo.Titulo && r["indice"]?.ToString() is { } path &&
                path.StartsWith(pasta + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                r["pdf_no_kit"] is JsonValue p && p.TryGetValue<bool>(out var comPdf) && (!comPdf || File.Exists(Path.ChangeExtension(path, ".pdf"))) &&
                r["bytes"] is JsonValue b && b.TryGetValue<long>(out var tamanho) && File.Exists(path) && new FileInfo(path).Length == tamanho &&
                r["gravado"] is JsonValue g && g.TryGetValue<long>(out var ticks) && File.GetLastWriteTimeUtc(path).Ticks == ticks &&
                (!comPdf || ConferirDispositivos(path, dados, recibo))) return;
        }
        var original = acervo.CaminhoPdf(anexo.Id);
        var paginas = acervo.TextoPorPagina(anexo.Id);
        if (original is null || paginas is null) return;
        var trava = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(kit.ToUpperInvariant())));
        using var mutex = new Mutex(false, @"Local\PMVNI-inventario-" + trava);
        try { if (!mutex.WaitOne(TimeSpan.FromSeconds(20))) throw new IOException("Inventário em uso."); }
        catch (AbandonedMutexException) { }
        try
        {
            if (!acervo.Listar().Any(a => a.Id == anexo.Id && a.Sha256 == anexo.Sha256 && a.Titulo == anexo.Titulo)) return;
            var indice = JsonNode.Parse(File.ReadAllText(inventario))!.AsObject();
            var arquivos = indice["arquivos"]!.AsArray();
            var fonte = arquivos.OfType<JsonObject>().FirstOrDefault(x =>
                x["caminho"]?.ToString().StartsWith("03 - LEGISLACAO/", StringComparison.OrdinalIgnoreCase) == true &&
                x["tipo"]?.ToString() == "pdf" && string.Equals(x["sha256"]?.ToString(), anexo.Sha256, StringComparison.OrdinalIgnoreCase));
            bool restrita = fonte?["situacao"]?.ToString().Contains("LICENCIAD", StringComparison.OrdinalIgnoreCase) == true ||
                NomeLicenciado(anexo.ArquivoOriginal) || NomeLicenciado(Path.GetFileName(fonte?["caminho"]?.ToString()) ?? "");
            var importada = Path.Combine(pasta, "IMPORTADAS PELO EDITOR", anexo.Id, "norma.pdf");
            string pdf = fonte is null ? (restrita ? Path.Combine(Path.GetDirectoryName(importada)!, "referencia.pdf") : importada) :
                Path.GetFullPath(Path.Combine(kit, fonte["caminho"]!.ToString()));
            if (!pdf.StartsWith(pasta + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Origem da norma fora do acervo.");
            var doEditor = string.Equals(pdf, importada, StringComparison.OrdinalIgnoreCase);
            var restaurar = fonte is not null && doEditor && !restrita && !File.Exists(pdf);
            if (fonte is not null && !restaurar)
            {
                if (Hash(pdf) != anexo.Sha256.ToLowerInvariant()) throw new IOException("O PDF do kit mudou.");
                if (doEditor && !restrita) fonte["o_que_e"] = anexo.Titulo;
            }
            else if (!restrita)
            {
                var bytes = File.ReadAllBytes(original);
                if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != anexo.Sha256.ToLowerInvariant()) throw new IOException("A cópia da lei mudou.");
                // Só a substituição de uma cópia previamente inventariada pode trocar um PDF existente.
                var hashAtual = !restaurar && File.Exists(pdf) ? Hash(pdf) : null;
                if (hashAtual is not null && hashAtual != anexo.Sha256)
                {
                    var rel = Path.GetRelativePath(kit, pdf).Replace('\\', '/');
                    if (!arquivos.OfType<JsonObject>().Any(x => x["tipo"]?.ToString() == "pdf" &&
                        string.Equals(x["caminho"]?.ToString(), rel, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(x["sha256"]?.ToString(), hashAtual, StringComparison.OrdinalIgnoreCase)))
                        throw new IOException("O PDF do kit mudou.");
                }
                if (hashAtual != anexo.Sha256) Gravar(pdf, bytes, sobrescrever: hashAtual is not null);
                Registrar(pdf, "pdf", anexo.Titulo);
            }
            var sidecar = Path.ChangeExtension(pdf, ".json");
            // 2026-11-29: o "arquivo" do índice é sempre o nome do PDF ao lado dele (o consultar-norma.mjs exige <nome do JSON>.pdf). A norma
            // licenciada importada pelo Editor não tem o PDF copiado no kit: o índice diz isso (pdf_no_kit) e guarda o nome original.
            // 2026-12-21: a licenciada cujo PDF o analista pôs no kit (está no inventário) ganha o texto, com o aviso de licença.
            var semPdf = fonte is null && restrita;
            Gravar(sidecar, Criar(Path.GetFileName(pdf), anexo.Sha256.ToLowerInvariant(), paginas, licenciada: semPdf, anexo.Titulo,
                pdfNoKit: !semPdf, arquivoOriginal: semPdf ? anexo.ArquivoOriginal : null, licenca: restrita && !semPdf ? NotaLicenca : null));
            Registrar(sidecar, "json", "Índice de consulta da norma " + anexo.Titulo);
            indice["total_arquivos"] = arquivos.Count;
            indice["gerado_em"] = DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            Gravar(inventario, JsonSerializer.SerializeToUtf8Bytes(indice, Json));
            Gravar(recibo, JsonSerializer.SerializeToUtf8Bytes(new { kit, sha256 = anexo.Sha256, esquema = 2,
                versao_dispositivos = VersaoDispositivos, titulo = anexo.Titulo, pdf_no_kit = !semPdf,
                indice = sidecar, bytes = new FileInfo(sidecar).Length, gravado = File.GetLastWriteTimeUtc(sidecar).Ticks }));

            void Registrar(string path, string tipo, string descricao)
            {
                var rel = Path.GetRelativePath(kit, path).Replace('\\', '/');
                var item = arquivos.OfType<JsonObject>().FirstOrDefault(x => string.Equals(x["caminho"]?.ToString(), rel, StringComparison.OrdinalIgnoreCase));
                if (item is null) { item = new JsonObject(); arquivos.Add(item); }
                var info = new FileInfo(path);
                item["caminho"] = rel;
                item["sha256"] = Hash(path);
                item["tipo"] = tipo;
                item["tamanho_kb"] = ((info.Length + 1023) / 1024).ToString();
                item["o_que_e"] = descricao;
                item["situacao"] = "MANTER";
                item["marca"] = $"{info.Length}:{new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeSeconds()}";
            }
        }
        finally { mutex.ReleaseMutex(); }
    }
}
