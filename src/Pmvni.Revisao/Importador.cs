using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Composicao;

namespace Pmvni.Revisao;

/// <summary>O dados.json foi recusado na importação; <see cref="Erros"/> traz os erros da conferência do kit (ou o motivo, se o arquivo
/// nem é um dados.json legível).</summary>
public sealed class ImportacaoRecusadaException(IReadOnlyList<string> erros) : Exception(string.Join("; ", erros))
{
    public IReadOnlyList<string> Erros { get; } = erros;
    public string? Sha256 { get; init; }
}

/// <summary>dados.json do kit → <see cref="ConteudoPacote"/> (um <see cref="ItemRevisao"/> por item, citações convertidas, imagens copiadas
/// para <c>assets/</c>). O dados.json recebido é guardado byte a byte e nunca muda.</summary>
public static class Importador
{
    public const string TipoHistorico = "ImportarCitacoes";

    public static ConteudoPacote Importar(byte[] dadosJson, string caminhoDados, ModeloCarregado m, ContextoUsuario u, bool entrega = false) =>
        Importar(dadosJson, caminhoDados, m, u, entrega, new LimitesPacote());

    /// <summary><see cref="Importar(byte[], string, ModeloCarregado, ContextoUsuario, bool)"/> com outros limites de tamanho (só os testes usam).</summary>
    internal static ConteudoPacote Importar(byte[] dadosJson, string caminhoDados, ModeloCarregado m, ContextoUsuario u, bool entrega, LimitesPacote limites)
    {
        ArgumentNullException.ThrowIfNull(dadosJson);
        ArgumentNullException.ThrowIfNull(caminhoDados);
        ArgumentNullException.ThrowIfNull(m);
        ArgumentNullException.ThrowIfNull(u);

        var shaRecebido = Sha(dadosJson);
        if (dadosJson.LongLength > limites.PorEntrada)
            throw new ImportacaoRecusadaException([$"original/recebido.json passa do limite de {limites.PorEntrada} bytes por entrada."]) { Sha256 = shaRecebido };
        if (Pacote.MotivoDoTotal(dadosJson.LongLength, limites) is { } excesso)
            throw new ImportacaoRecusadaException([excesso]) { Sha256 = shaRecebido };
        JsonObject dados;
        try { dados = JsonFiel.Ler(dadosJson); }
        catch (JsonException e) { throw new ImportacaoRecusadaException(new[] { "O arquivo não é um dados.json válido: " + e.Message }) { Sha256 = shaRecebido }; }

        if (dados["itens"] is not JsonArray itens || itens.Any(item => item is not JsonObject))
            throw new ImportacaoRecusadaException(["O relatório precisa de uma lista de itens em formato de objetos."]) { Sha256 = shaRecebido };
        CorrigirTroca(dados);

        IReadOnlyList<string> erros;
        try { erros = RelatorioRenderer.ConferirImportacao(dadosJson, caminhoDados, new OpcoesRender(false, !entrega, UsarProfissionalLocal: false), m, limites.PorEntrada); }
        catch (MoldeErro e) when (entrega) { erros = ["Confira os campos da seção recebida: " + e.Message]; }
        catch (MoldeErro e) { throw new ImportacaoRecusadaException(new[] { "Os dados não têm a estrutura do relatório: " + e.Message }) { Sha256 = shaRecebido }; }
        if (!entrega && erros.Count != 0) throw new ImportacaoRecusadaException(erros) { Sha256 = shaRecebido };

        var agora = u.Relogio();
        var origem = dados["itens"]!.AsArray();
        var ids = NovosIds(origem.Count, agora, u.Rng);
        var convertidas = new JsonArray();

        var projeto = new Projeto();
        for (var i = 0; i < origem.Count; i++)
            projeto.Itens.Add(ImportarItem(origem[i]!.AsObject(), ids[i], i + 1, ids, convertidas));

        foreach (var (chave, valor) in dados)
        {
            if (chave == "itens") projeto.Documento[chave] = new JsonArray();
            else if (chave == "conclusao" && valor is JsonValue v && v.TryGetValue<string>(out var texto))
                projeto.Documento[chave] = Converter(texto, ids, null, "conclusao", convertidas);
            else projeto.Documento[chave] = valor?.DeepClone();
        }

        var assets = CopiarImagens(projeto.Documento, Path.GetDirectoryName(Path.GetFullPath(caminhoDados))!, shaRecebido, limites, dadosJson.LongLength);

        var historico = new[]
        {
            new RegistroHistorico(1, agora, u.Usuario, TipoHistorico, null, null, null, convertidas, null),
        };

        var avisos = new List<AvisoDoManifesto>();
        if (entrega)
        {
            foreach (var erro in erros.Concat(IdsDeOrigemRepetidos(projeto)).Distinct())
                avisos.Add(new(erro, ObsAConferir.Acrescentar(projeto, null, erro)));
        }
        var bytesProjeto = ProjetoJson.Escrever(projeto);
        var bytesHistorico = HistoricoJsonl.Escrever(historico);
        var partes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["original/recebido.json"] = shaRecebido,
            ["projeto.json"] = Sha(bytesProjeto),
            ["historico.jsonl"] = Sha(bytesHistorico),
        };
        foreach (var (chave, bytes) in assets.OrderBy(a => a.Key, StringComparer.Ordinal)) partes[chave] = Sha(bytes);

        var manifesto = new Manifesto(
            Manifesto.VersaoEsquemaAtual,
            VersaoDoApp(),
            int.Parse(m.Revisao, System.Globalization.CultureInfo.InvariantCulture),
            m.Sha256["relatorio.css"],
            agora,
            partes) { Avisos = avisos };

        // A revisão acrescenta campos e pode ultrapassar o limite por entrada mesmo que o original caiba.
        if (Pacote.MotivoDoTamanho(manifesto.Escrever(), dadosJson, bytesProjeto, bytesHistorico, assets, limites) is { } motivo)
            throw new ImportacaoRecusadaException([motivo]) { Sha256 = shaRecebido };

        return new ConteudoPacote(manifesto, dadosJson, projeto, historico, assets);
    }

    public static IEnumerable<string> IdsDeOrigemRepetidos(Projeto projeto) =>
        projeto.Itens.Select(i => i.Outros["id"]?.ToString()).Where(id => !string.IsNullOrWhiteSpace(id))
            .GroupBy(id => id, StringComparer.Ordinal).Where(g => g.Count() > 1)
            .Select(g => $"O identificador de origem {g.Key} aparece em mais de um item. Confira as referências.");

    private static ItemRevisao ImportarItem(JsonObject o, string id, int numero, IReadOnlyList<string> ids, JsonArray convertidas)
    {
        var item = new ItemRevisao { Id = id, Ordem = numero, NumeroOriginal = numero, Incluido = true };
        foreach (var (chave, valor) in o)
        {
            item.Chaves.Add(chave);
            if (chave == "situacao") item.Situacao.Original = valor?.DeepClone();
            else if (Campos.Editaveis.Contains(chave))
            {
                var no = valor is JsonValue v && v.TryGetValue<string>(out var texto)
                    ? Converter(texto, ids, id, chave, convertidas)
                    : valor?.DeepClone();
                item.Campos[chave] = new CampoTexto { Original = no, Ausente = false };
            }
            else item.Outros[chave] = valor?.DeepClone();
        }
        return item;
    }

    /// <summary>Converte as citações do texto e registra cada uma em <paramref name="convertidas"/>; devolve o texto (ou o valor original).</summary>
    private static JsonNode Converter(string texto, IReadOnlyList<string> ids, string? item, string campo, JsonArray convertidas)
    {
        var (novo, lista) = Citacoes.Converter(texto, ids);
        foreach (var c in lista)
            convertidas.Add(new JsonObject { ["item"] = item, ["campo"] = campo, ["trecho"] = c.Trecho, ["alvo"] = c.Alvo });
        return JsonValue.Create(novo)!;
    }

    private static List<string> NovosIds(int quantos, DateTimeOffset agora, RandomNumberGenerator rng)
    {
        var ids = new List<string>(quantos);
        var usados = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < quantos; i++)
        {
            string id;
            var tentativas = 0;
            do
            {
                if (++tentativas > 1000) throw new InvalidOperationException("Não foi possível sortear ids de itens distintos.");
                id = IdItem.Novo(agora, rng);
            } while (!usados.Add(id));
            ids.Add(id);
        }
        return ids;
    }

    /// <summary>Copia a imagem da localização e as das figuras para <c>assets/&lt;sha256&gt;.&lt;ext&gt;</c> e reescreve o caminho no documento.</summary>
    private static Dictionary<string, byte[]> CopiarImagens(JsonObject documento, string pastaDados, string shaRecebido, LimitesPacote limites, long total)
    {
        var limite = limites.PorEntrada;
        var assets = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var jaCopiadas = new Dictionary<string, string>(StringComparer.Ordinal);
        var erros = new List<string>();

        void Reescrever(JsonNode? dono)
        {
            if (dono is not JsonObject obj || obj["imagem"] is not JsonValue v || !v.TryGetValue<string>(out var rel)) return;
            if (!jaCopiadas.TryGetValue(rel, out var destino))
            {
                // A conferência do render já recusou caminho absoluto, de rede ou fora da pasta do processo; esta é a segunda barreira.
                if (CaminhoImagem.Resolver(pastaDados, rel, soNaPasta: false) is not { } arquivo)
                {
                    erros.Add("Caminho de imagem recusado (absoluto, de rede ou fora da pasta do processo): " + rel + ".");
                    return;
                }
                byte[] bytes;
                try
                {
                    // Verifica o tamanho e lê pelo mesmo arquivo aberto, antes que ele possa mudar.
                    using var imagem = File.OpenRead(arquivo);
                    if (imagem.Length > limite)
                    {
                        var tamanho = limite % 1_048_576 == 0 ? limite / 1_048_576 + " MB" : limite + " bytes";
                        erros.Add("Imagem maior que o limite de " + tamanho + ": " + rel + ".");
                        return;
                    }
                    if (Pacote.MotivoDoTotal(total + imagem.Length, limites) is { } excesso)
                    {
                        // Dois caminhos diferentes podem apontar para o mesmo conteúdo. Confirme
                        // por fluxo antes de reservar memória para uma cópia que já não caberia.
                        var prefixo = "assets/" + Convert.ToHexStringLower(SHA256.HashData(imagem)) + ".";
                        var repetida = assets.Keys.FirstOrDefault(k => k.StartsWith(prefixo, StringComparison.Ordinal));
                        if (repetida is null) throw new ImportacaoRecusadaException([excesso]) { Sha256 = shaRecebido };
                        obj["imagem"] = jaCopiadas[rel] = repetida;
                        return;
                    }
                    bytes = GC.AllocateUninitializedArray<byte>(checked((int)imagem.Length));
                    imagem.ReadExactly(bytes);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    erros.Add("Não foi possível ler a imagem " + rel + ". Confira se o arquivo existe e está acessível.");
                    return;
                }
                var ext = ExtensaoPelaAssinatura(bytes);
                if (ext is null || !CaminhoImagem.ExtensaoPermitida(rel) || !ImagemDoRelatorio.Valida(bytes))
                {
                    erros.Add("Imagem inválida, incompleta ou com dimensões excessivas: " + rel + " (só PNG, JPEG, WebP ou GIF).");
                    return;
                }
                destino = "assets/" + Sha(bytes) + "." + ext;
                if (assets.TryAdd(destino, bytes)) total += bytes.LongLength;
                jaCopiadas[rel] = destino;
            }
            obj["imagem"] = destino;
        }

        Reescrever(documento["localizacao"]);
        // 6.1.0: o DIAGRAMA DOS ÍNDICES saiu do relatório; um dados.json do kit que ainda o traga entra sem ele (as vistas não são copiadas).
        documento.Remove("diagrama");
        documento.Remove("vistas");
        if (documento["figuras"] is JsonArray figuras) foreach (var f in figuras) Reescrever(f);

        if (erros.Count > 0) throw new ImportacaoRecusadaException(erros) { Sha256 = shaRecebido };
        return assets;
    }

    // 2026-11-29: a análise escreveu "Licenºas" (º no lugar de ç). Em português, º entre duas letras nunca é válido:
    // vira ç na importação (o original/recebido.json fica como chegou). Não mexe em "nº", "1º" nem "2ª".
    static readonly System.Text.RegularExpressions.Regex OrdinalNaPalavra = new(@"(?<=\p{L})º(?=\p{L})", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    internal static void CorrigirTroca(JsonNode? no)
    {
        switch (no)
        {
            case JsonObject o:
                // 2026-11-30: só textos do relatório; caminhos, nomes de arquivo, ids e hashes ficam como vieram.
                foreach (var chave in o.Select(p => p.Key).Where(k => k is not ("imagem" or "arquivo" or "id" or "caminho" or "recorte" or "fonte_arquivo") && !k.StartsWith("sha", StringComparison.Ordinal)).ToList())
                    if (o[chave] is JsonValue v && v.TryGetValue<string>(out var t) && OrdinalNaPalavra.IsMatch(t)) o[chave] = OrdinalNaPalavra.Replace(t, "ç");
                    else CorrigirTroca(o[chave]);
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++)
                    if (a[i] is JsonValue v && v.TryGetValue<string>(out var t) && OrdinalNaPalavra.IsMatch(t)) a[i] = OrdinalNaPalavra.Replace(t, "ç");
                    else CorrigirTroca(a[i]);
                break;
        }
    }

    /// <summary>Extensão normalizada (<c>png</c>, <c>jpg</c>, <c>webp</c>, <c>gif</c>) pela assinatura dos bytes; null se for outro formato.</summary>
    internal static string? ExtensaoPelaAssinatura(ReadOnlySpan<byte> b) => CaminhoImagem.ExtensaoPelaAssinatura(b);

    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    private static string VersaoDoApp()
    {
        var v = typeof(Importador).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(v)) return typeof(Importador).Assembly.GetName().Version?.ToString() ?? "0";
        var mais = v.IndexOf('+');
        return mais >= 0 ? v[..mais] : v;
    }
}
