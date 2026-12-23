#if PMVNI_DEEPSEEK_DEV
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pmvni.Imoveis;

namespace Pmvni.Agentes;

/// <summary>
/// Recorte determinístico local de legislação em JSON exclusivo para o fluxo isolado do DeepSeek Chat.
/// Lê os JSONs do kit em modo somente leitura, sem alterar nenhum outro plugin nem a base do kit.
/// </summary>
internal static partial class DeepSeekChatRecorteNormativo
{
    internal const int OrcamentoPadraoLeis = 22_000;

    internal sealed record ContextoTerritorial(string[] Zonas, string? PerimetroUrbano, string[] Incidencias)
    {
        internal static ContextoTerritorial Vazio { get; } = new([], null, []);

        internal static ContextoTerritorial DeAnalise(AnaliseImovel? analise)
        {
            if (analise is null) return Vazio;
            var zonas = analise.Zonas
                .Select(z => z.Zona?.Trim())
                .Where(z => !string.IsNullOrWhiteSpace(z))
                .Cast<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (zonas.Count == 0 && !string.IsNullOrWhiteSpace(analise.ZonaDaQuadra))
                zonas.Add(analise.ZonaDaQuadra.Trim());
            var incidencias = new List<string>();
            if (!string.IsNullOrWhiteSpace(analise.Auc)) incidencias.Add(analise.Auc.Trim());
            return new(zonas.ToArray(), string.IsNullOrWhiteSpace(analise.PerimetroUrbano) ? null : analise.PerimetroUrbano.Trim(), incidencias.ToArray());
        }
    }

    internal sealed record TrechoNorma(int Pagina, string[] Dispositivos, string Texto);
    internal sealed record NormaRecortada(
        string Id,
        string Titulo,
        string? Esfera,
        string? Vigencia,
        int? TotalPaginas,
        string MotivoSelecao,
        string[] Dispositivos,
        TrechoNorma[] Trechos);
    internal sealed record ResultadoRecorte(
        string Criterio,
        string[] ZonasFiltradas,
        string[] PalavrasChave,
        NormaRecortada[] Leis,
        int TotalCaracteres);

    static readonly Dictionary<int, string[]> PalavrasPorGrupo = new()
    {
        [1] = ["alvara", "licenca", "requerimento", "protocolo", "aprovacao", "projeto"],
        [2] = ["responsabilidade tecnica", "art", "rrt", "matricula", "titularidade", "registro"],
        [3] = ["terreno", "lote", "topografia", "nivel", "drenagem", "app", "curso d'agua", "arvore", "calcada", "passeio"],
        [4] = ["zoneamento", "zona", "macrozona", "uso", "permitido", "tolerado", "proibido", "impacto", "eiv", "anexo v"],
        [5] = ["planta", "corte", "fachada", "escala", "carimbo", "prancha", "cota", "situacao", "implantacao", "cobertura"],
        [6] = ["area", "projecao", "computavel", "permeavel", "ocupacao", "aproveitamento", "permeabilidade", "anexo vi"],
        [7] = ["afastamento", "recuo", "divisa", "beiral", "balanco", "abertura", "anexo vi"],
        [8] = ["altura", "gabarito", "pavimento", "pe-direito", "mezanino", "subsolo", "terraco", "barrilete", "anexo vi"],
        [9] = ["compartimento", "iluminacao", "ventilacao", "esquadria", "janela", "porta", "vao", "circulacao", "corredor", "escada", "espelho", "corrimao", "guarda-corpo"],
        [10] = ["acessibilidade", "rampa", "sanitario", "pcd", "sinalizacao", "tatil", "rota acessivel", "cadeira de rodas"],
        [11] = ["vaga", "estacionamento", "garagem", "manobra", "veiculo", "acesso", "anexo viii"],
        [12] = ["cobertura", "calha", "pluvial", "drenagem", "reservatorio", "esgoto", "fossa", "gordura", "gas", "lixo"],
        [13] = ["incendio", "panico", "saida de emergencia", "extintor", "hidrante", "carga de incendio", "cbmes"],
        [14] = ["reforma", "regularizacao", "ampliacao", "demolicao", "existente", "acrescimo", "modificacao"],
        [15] = ["compatibilizacao", "auditoria", "pendencia", "vistoria", "habite-se", "aprovacao"],
    };

    static readonly HashSet<string> PalavrasIgnoradas = new(StringComparer.Ordinal)
    {
        "para", "com", "sem", "dos", "das", "nos", "nas", "pelo", "pela", "pelos", "pelas",
        "sobre", "entre", "quando", "onde", "como", "mais", "menos", "cada", "todo", "toda",
        "todos", "todas", "este", "esta", "esse", "essa", "isso", "aquele", "aquela", "ainda",
        "deve", "devem", "pode", "podem", "seja", "sejam", "sao", "nao", "uma", "uns", "umas",
        "projeto", "projetos", "processo", "processos", "secao", "grupo", "lote", "prancha",
    };

    internal static async Task<ResultadoRecorte> RecortarParaLoteAsync(
        string kit,
        IReadOnlyList<int> idsGrupos,
        IReadOnlyList<string> normasDoLote,
        JsonObject catalogo,
        IReadOnlyList<JsonObject> ocorrenciasLote,
        IReadOnlyList<JsonObject> gatilhosLote,
        ContextoTerritorial territorio,
        int orcamentoTotalCaracteres = OrcamentoPadraoLeis,
        CancellationToken ct = default)
    {
        var raizComBarra = Path.TrimEndingDirectorySeparator(Path.GetFullPath(kit)) + Path.DirectorySeparatorChar;
        var todasNormas = (catalogo["normas"] as JsonArray)?.OfType<JsonObject>().ToArray() ?? [];
        var idsSet = normasDoLote.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var regexZonas = territorio.Zonas.Select(CriarRegexZona).Where(r => r is not null).Cast<Regex>().ToArray();
        var palavrasChave = MontarPalavrasChave(idsGrupos, ocorrenciasLote, gatilhosLote, territorio);

        var candidatas = new List<(JsonObject Norma, bool EhPdm, bool EhAlteracaoPdm, int Peso, string Motivo)>();
        foreach (var norma in todasNormas)
        {
            var id = norma["id"]?.ToString() ?? "";
            if (!idsSet.Contains(id)) continue;
            var ehPdm = string.Equals(id, "pdm", StringComparison.OrdinalIgnoreCase);
            var peso = PesoNorma(id, ehPdm, temZona: regexZonas.Length > 0);
            var motivo = ehPdm && regexZonas.Length > 0
                ? $"PDM filtrado para {string.Join(", ", territorio.Zonas)}"
                : "norma vinculada aos grupos do lote";
            candidatas.Add((norma, ehPdm, false, peso, motivo));
        }

        // Quando o lote consulta o PDM e há zona identificada no QGIS, inclui automaticamente
        // leis de alteração do PDM do kit que mencionem essa zona (ex.: Lei 1.743/2025 na ZRC-1).
        if (idsSet.Contains("pdm") && regexZonas.Length > 0)
        {
            foreach (var norma in todasNormas)
            {
                var id = norma["id"]?.ToString() ?? "";
                if (idsSet.Contains(id)) continue;
                var rel = norma["json"]?.ToString() ?? "";
                if (!rel.Contains("PDM - LEIS DE ALTERACAO", StringComparison.OrdinalIgnoreCase)) continue;
                var caminho = ResolverCaminhoSeguro(raizComBarra, rel);
                if (caminho is null) continue;
                var conteudo = await LerJsonObjetoAsync(caminho, ct).ConfigureAwait(false);
                if (conteudo is null || !ContemAlgumaZona(conteudo, regexZonas)) continue;
                candidatas.Add((norma, true, true, 4, $"alteração do PDM aplicável a {string.Join(", ", territorio.Zonas)}"));
            }
        }

        // Prioriza PDM, alterações do PDM e Código de Obras para garantir espaço no orçamento.
        candidatas = candidatas
            .OrderByDescending(c => c.Peso)
            .ThenBy(c => c.EhAlteracaoPdm ? 0 : 1)
            .ThenBy(c => c.Norma["id"]?.ToString(), StringComparer.OrdinalIgnoreCase)
            .ToList();

        var somaPesos = Math.Max(1, candidatas.Sum(c => c.Peso));
        var leis = new List<NormaRecortada>();
        var usadosTotal = 0;

        foreach (var item in candidatas)
        {
            ct.ThrowIfCancellationRequested();
            var restante = orcamentoTotalCaracteres - usadosTotal;
            if (restante < 320) break;

            var id = item.Norma["id"]?.ToString() ?? "";
            var titulo = item.Norma["titulo"]?.ToString() ?? id;
            var esfera = item.Norma["esfera"]?.ToString();
            var vigencia = item.Norma["vigencia"]?["situacao"]?.ToString();
            var rel = item.Norma["json"]?.ToString();
            var caminho = ResolverCaminhoSeguro(raizComBarra, rel);
            if (caminho is null) continue;

            var conteudo = await LerJsonObjetoAsync(caminho, ct).ConfigureAwait(false);
            if (conteudo is null) continue;

            var cotaIdeal = (int)Math.Round(orcamentoTotalCaracteres * (double)item.Peso / somaPesos);
            var tetoNorma = Math.Min(9_500, restante);
            var cotaNorma = Math.Clamp(cotaIdeal, Math.Min(700, tetoNorma), tetoNorma);
            var totalPaginas = conteudo["total_paginas"]?.GetValue<int?>();

            var dispositivosPorPagina = AgruparDispositivosPorPagina(conteudo["dispositivos"] as JsonArray);
            var paginas = (conteudo["paginas"] as JsonArray)?.OfType<JsonObject>().ToArray() ?? [];

            var orcamentoTrechos = (int)(cotaNorma * 0.80);
            var orcamentoDispositivos = Math.Max(200, cotaNorma - orcamentoTrechos);

            var trechos = ExtrairTrechosRelevantes(
                paginas, dispositivosPorPagina, item.EhPdm, regexZonas, palavrasChave, territorio, orcamentoTrechos);
            var dispositivosResumo = SelecionarDispositivos(
                conteudo["dispositivos"] as JsonArray, trechos, palavrasChave, orcamentoDispositivos);

            var custoNorma = id.Length + titulo.Length + item.Motivo.Length + 80
                + dispositivosResumo.Sum(d => d.Length + 4)
                + trechos.Sum(t => t.Texto.Length + t.Dispositivos.Sum(d => d.Length + 4) + 40);
            usadosTotal += custoNorma;

            leis.Add(new(id, titulo, esfera, vigencia, totalPaginas, item.Motivo, dispositivosResumo, trechos));
        }

        var criterio = regexZonas.Length > 0
            ? $"Recorte local determinístico por zona ({string.Join(", ", territorio.Zonas)}) e palavras-chave dos grupos {string.Join(", ", idsGrupos)}."
            : $"Recorte local determinístico por palavras-chave dos grupos {string.Join(", ", idsGrupos)} (sem zona homologada no QGIS).";

        return new(criterio, territorio.Zonas, palavrasChave.Take(20).ToArray(), leis.ToArray(), usadosTotal);
    }

    static int PesoNorma(string id, bool ehPdm, bool temZona) => id.ToLowerInvariant() switch
    {
        "pdm" => temZona ? 5 : 3,
        "codigo-obras" => 4,
        "nbr-9050" or "nbr-6492" or "nt-01-1" or "nt-02" or "nt-10-1" => 2,
        _ => ehPdm ? 4 : 1,
    };

    static string? ResolverCaminhoSeguro(string raizKitComBarra, string? relativo)
    {
        if (string.IsNullOrWhiteSpace(relativo)) return null;
        var caminho = Path.GetFullPath(Path.Combine(raizKitComBarra, relativo.Replace('/', Path.DirectorySeparatorChar)));
        return caminho.StartsWith(raizKitComBarra, StringComparison.OrdinalIgnoreCase) && File.Exists(caminho) ? caminho : null;
    }

    static async Task<JsonObject?> LerJsonObjetoAsync(string caminho, CancellationToken ct)
    {
        try { return JsonNode.Parse(await File.ReadAllTextAsync(caminho, ct).ConfigureAwait(false)) as JsonObject; }
        catch (JsonException) { return null; }
    }

    static bool ContemAlgumaZona(JsonObject conteudo, Regex[] regexZonas)
    {
        if (conteudo["paginas"] is not JsonArray paginas) return false;
        foreach (var p in paginas.OfType<JsonObject>())
        {
            var texto = p["texto"]?.ToString();
            if (!string.IsNullOrEmpty(texto) && regexZonas.Any(r => r.IsMatch(texto))) return true;
        }
        return false;
    }

    internal static Regex? CriarRegexZona(string? zona)
    {
        if (string.IsNullOrWhiteSpace(zona)) return null;
        var limpa = zona.Trim().ToUpperInvariant();
        var m = CodigoZonaComNumero().Match(limpa);
        var padrao = m.Success
            ? $@"\b{Regex.Escape(m.Groups[1].Value)}\s*-?\s*{Regex.Escape(m.Groups[2].Value)}\b"
            : $@"\b{Regex.Escape(limpa)}\b";
        return new Regex(padrao, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    static string[] MontarPalavrasChave(
        IReadOnlyList<int> idsGrupos,
        IReadOnlyList<JsonObject> ocorrencias,
        IReadOnlyList<JsonObject> gatilhos,
        ContextoTerritorial territorio)
    {
        var conjunto = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in idsGrupos)
            if (PalavrasPorGrupo.TryGetValue(id, out var termos))
                foreach (var termo in termos) conjunto.Add(Normalizar(termo));

        foreach (var inc in territorio.Incidencias)
            if (!string.IsNullOrWhiteSpace(inc)) conjunto.Add(Normalizar(inc));

        void ExtrairTermos(string? texto)
        {
            if (string.IsNullOrWhiteSpace(texto)) return;
            foreach (Match m in Palavra().Matches(Normalizar(texto)))
            {
                var w = m.Value;
                if (w.Length >= 4 && !PalavrasIgnoradas.Contains(w)) conjunto.Add(w);
            }
        }

        foreach (var o in ocorrencias) ExtrairTermos(o["titulo"]?.ToString());
        foreach (var g in gatilhos) ExtrairTermos(g["condicao"]?.ToString());

        return conjunto.Take(40).ToArray();
    }

    static Dictionary<int, List<string>> AgruparDispositivosPorPagina(JsonArray? dispositivos)
    {
        var mapa = new Dictionary<int, List<string>>();
        if (dispositivos is null) return mapa;
        foreach (var d in dispositivos.OfType<JsonObject>())
        {
            var rotulo = d["rotulo"]?.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(rotulo)) continue;
            if (d["pagina"]?.GetValue<int?>() is not int pag) continue;
            if (!mapa.TryGetValue(pag, out var lista)) mapa[pag] = lista = [];
            if (lista.Count < 8 && !lista.Contains(rotulo, StringComparer.OrdinalIgnoreCase))
                lista.Add(rotulo);
        }
        return mapa;
    }

    static TrechoNorma[] ExtrairTrechosRelevantes(
        JsonObject[] paginas,
        Dictionary<int, List<string>> dispositivosPorPagina,
        bool ehPdm,
        Regex[] regexZonas,
        string[] palavrasChave,
        ContextoTerritorial territorio,
        int orcamentoCaracteres)
    {
        if (paginas.Length == 0 || orcamentoCaracteres < 250) return [];

        var pontuadas = new List<(int Pagina, int Pontos, bool BateuZona, string TextoOriginal, string TextoNormalizado)>();
        var incidenciasNorm = territorio.Incidencias.Select(Normalizar).Where(s => s.Length >= 3).ToArray();
        var perimetroNorm = string.IsNullOrWhiteSpace(territorio.PerimetroUrbano) ? null : Normalizar(territorio.PerimetroUrbano);

        foreach (var p in paginas)
        {
            var texto = p["texto"]?.ToString();
            if (string.IsNullOrWhiteSpace(texto)) continue;
            var num = p["pagina"]?.GetValue<int?>() ?? 0;
            if (num <= 0) continue;

            var norm = Normalizar(texto);
            int pontos = 0;
            bool bateuZona = false;

            if (ehPdm && regexZonas.Length > 0)
            {
                foreach (var rz in regexZonas)
                {
                    if (rz.IsMatch(texto))
                    {
                        pontos += 120;
                        bateuZona = true;
                    }
                }
                if (norm.Contains("anexo v") || norm.Contains("anexo vi") || norm.Contains("anexo viii"))
                    pontos += 65;
                foreach (var inc in incidenciasNorm)
                    if (norm.Contains(inc)) pontos += 35;
                if (perimetroNorm is not null && norm.Contains(perimetroNorm)) pontos += 25;
            }

            int hitsPalavra = 0;
            foreach (var kw in palavrasChave)
            {
                if (norm.Contains(kw))
                {
                    hitsPalavra++;
                    if (hitsPalavra >= 8) break;
                }
            }
            pontos += hitsPalavra * (ehPdm && regexZonas.Length > 0 ? 6 : 10);
            if (norm.Contains("art.") || norm.Contains("tabela") || norm.Contains("anexo")) pontos += 4;

            if (pontos > 4) pontuadas.Add((num, pontos, bateuZona, texto, norm));
        }

        var porNumero = paginas
            .Select(p => (Num: p["pagina"]?.GetValue<int?>() ?? 0, Texto: p["texto"]?.ToString() ?? ""))
            .Where(x => x.Num > 0 && !string.IsNullOrWhiteSpace(x.Texto))
            .ToDictionary(x => x.Num, x => x.Texto);

        // Em PDM com zona identificada, pareia páginas adjacentes do Anexo VI:
        // - se a página da zona contém ANEXO VI ou notas *1..*5, traz a página seguinte (onde ficam as notas *1..*5);
        // - se a página da zona começa no meio da tabela (ex.: ZRN-2 na pág. 73), traz a página anterior (pág. 72).
        var selecionadas = pontuadas
            .OrderByDescending(x => x.BateuZona)
            .ThenByDescending(x => x.Pontos)
            .ThenBy(x => x.Pagina)
            .Take(5)
            .ToList();

        if (ehPdm && regexZonas.Length > 0)
        {
            var extras = new List<(int Pagina, int Pontos, bool BateuZona, string TextoOriginal, string TextoNormalizado)>();
            var jaInclusas = selecionadas.Select(s => s.Pagina).ToHashSet();
            void GarantirPagina(int pag, int bonus)
            {
                if (!jaInclusas.Add(pag) || !porNumero.TryGetValue(pag, out var txt)) return;
                extras.Add((pag, bonus, true, txt, Normalizar(txt)));
            }
            foreach (var s in selecionadas.Where(x => x.BateuZona).ToArray())
            {
                if (s.TextoNormalizado.Contains("anexo vi") || Regex.IsMatch(s.TextoOriginal, @"\*[1-5]|6\*"))
                    GarantirPagina(s.Pagina + 1, s.Pontos - 1);
                if (!s.TextoNormalizado.Contains("anexo vi") && porNumero.TryGetValue(s.Pagina - 1, out var ant) &&
                    Normalizar(ant).Contains("anexo vi"))
                    GarantirPagina(s.Pagina - 1, s.Pontos - 1);
            }
            if (extras.Count > 0)
                selecionadas = selecionadas.Concat(extras)
                    .OrderByDescending(x => x.BateuZona)
                    .ThenByDescending(x => x.Pontos)
                    .ThenBy(x => x.Pagina)
                    .Take(6)
                    .ToList();
        }

        var saida = new List<TrechoNorma>();
        var usados = 0;
        var tetoPagina = Math.Min(ehPdm && regexZonas.Length > 0 ? 2_800 : 2_200, orcamentoCaracteres);
        var pisoPagina = Math.Min(450, tetoPagina);
        var limitePorPagina = Math.Clamp(orcamentoCaracteres / Math.Max(1, Math.Min(selecionadas.Count, 3)), pisoPagina, tetoPagina);

        foreach (var item in selecionadas)
        {
            var restante = orcamentoCaracteres - usados;
            if (restante < 240) break;
            var teto = Math.Min(limitePorPagina, restante);
            var incluirRodapeTabela = ehPdm && regexZonas.Length > 0
                && item.TextoNormalizado.Contains("anexo vi")
                && selecionadas.Any(s => s.Pagina == item.Pagina + 1 && s.BateuZona);
            var extrato = RecortarTextoPagina(item.TextoOriginal, ehPdm ? regexZonas : [], palavrasChave, teto, incluirRodapeTabela);
            if (string.IsNullOrWhiteSpace(extrato)) continue;
            var disps = dispositivosPorPagina.TryGetValue(item.Pagina, out var lista) ? lista.ToArray() : [];
            saida.Add(new(item.Pagina, disps, extrato));
            usados += extrato.Length + 40;
        }

        return saida.OrderBy(t => t.Pagina).ToArray();
    }

    static string RecortarTextoPagina(string texto, Regex[] regexZonas, string[] palavrasChave, int limite, bool incluirRodapeTabela = false)
    {
        var linhas = texto.Split('\n')
            .Select(l => EspacosMultiplos().Replace(l.Trim(), " "))
            .Where(l => l.Length > 0)
            .ToArray();
        if (linhas.Length == 0) return "";

        var inteiro = string.Join("\n", linhas);
        if (inteiro.Length <= limite) return inteiro;

        // Se houver múltiplas âncoras importantes na mesma página (ex.: Anexo V + Anexo VI na pág. 72,
        // ou linha de zona + notas *1..*5 na pág. 73, ou continuação de tabela no rodapé da pág. 72),
        // coleta janelas focadas ao redor de TODAS as âncoras distintas.
        if (regexZonas.Length > 0)
        {
            var ancoras = new List<(int Indice, int Antes, int Depois)>();
            for (int i = 0; i < linhas.Length; i++)
            {
                if (regexZonas.Any(r => r.IsMatch(linhas[i])))
                    ancoras.Add((i, 3, 14));
                else if (Regex.IsMatch(linhas[i], @"^\*1\b"))
                    ancoras.Add((i, 0, 22));
            }
            if (incluirRodapeTabela && linhas.Length > 8)
                ancoras.Add((linhas.Length - 1, 8, 0));

            if (ancoras.Count > 1)
            {
                var blocos = new List<(int Inicio, int Fim)>();
                foreach (var (idx, antes, depois) in ancoras.OrderBy(a => a.Indice))
                {
                    var ini = Math.Max(0, idx - antes);
                    var fim = Math.Min(linhas.Length - 1, idx + depois);
                    if (blocos.Count > 0 && ini <= blocos[^1].Fim + 1)
                        blocos[^1] = (blocos[^1].Inicio, Math.Max(blocos[^1].Fim, fim));
                    else
                        blocos.Add((ini, fim));
                }
                var sbMulti = new StringBuilder(limite + 32);
                var cotaBloco = Math.Max(220, (limite - blocos.Count * 8) / blocos.Count);
                foreach (var (ini, fim) in blocos)
                {
                    var parte = new StringBuilder(cotaBloco);
                    for (int i = ini; i <= fim; i++)
                    {
                        if (parte.Length > 0 && parte.Length + linhas[i].Length + 1 > cotaBloco) break;
                        if (parte.Length > 0) parte.Append('\n');
                        parte.Append(linhas[i]);
                    }
                    if (parte.Length == 0) continue;
                    if (sbMulti.Length > 0) sbMulti.Append("\n[…]\n");
                    if (sbMulti.Length + parte.Length > limite) break;
                    sbMulti.Append(parte);
                }
                if (sbMulti.Length > 0)
                    return sbMulti.Length < inteiro.Length ? sbMulti.ToString() + " […]" : sbMulti.ToString();
            }
        }

        // Localiza a linha âncora (prioridade: código da zona > nota *1 > notas *2..*6 > anexos > palavras-chave).
        int ancora = 0;
        int melhorScore = -1;
        for (int i = 0; i < linhas.Length; i++)
        {
            int score = 0;
            if (regexZonas.Length > 0 && regexZonas.Any(r => r.IsMatch(linhas[i]))) score += 300;
            if (regexZonas.Length > 0 && Regex.IsMatch(linhas[i], @"^\*1\b")) score += 150;
            else if (Regex.IsMatch(linhas[i], @"^\*[2-6]\b")) score += 60;
            var ln = Normalizar(linhas[i]);
            if (ln.Contains("anexo v") || ln.Contains("anexo vi") || ln.Contains("anexo viii")) score += 40;
            foreach (var kw in palavrasChave)
                if (ln.Contains(kw)) score += 10;
            if (score > melhorScore) { melhorScore = score; ancora = i; }
        }

        var inicio = Math.Max(0, ancora - 2);
        var sb = new StringBuilder(limite + 32);
        for (int i = inicio; i < linhas.Length; i++)
        {
            if (sb.Length > 0 && sb.Length + linhas[i].Length + 1 > limite) break;
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(linhas[i]);
        }
        if (sb.Length == 0) return inteiro[..Math.Min(limite, inteiro.Length)].TrimEnd();
        return sb.Length < inteiro.Length ? sb.ToString() + " […]" : sb.ToString();
    }

    static string[] SelecionarDispositivos(JsonArray? dispositivos, TrechoNorma[] trechos, string[] palavrasChave, int limiteCaracteres)
    {
        var saida = new List<string>();
        if (dispositivos is null || limiteCaracteres < 40) return [];
        var paginasEscolhidas = trechos.Select(t => t.Pagina).ToHashSet();
        int usados = 0;

        IEnumerable<JsonObject> ordenados = dispositivos.OfType<JsonObject>()
            .OrderByDescending(d => d["pagina"]?.GetValue<int?>() is int pg && paginasEscolhidas.Contains(pg))
            .ThenByDescending(d =>
            {
                var r = Normalizar(d["rotulo"]?.ToString() ?? "");
                return palavrasChave.Any(k => r.Contains(k));
            });

        foreach (var item in ordenados)
        {
            var rotulo = item["rotulo"]?.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(rotulo)) continue;
            var pagina = item["pagina"]?.ToString();
            var entrada = string.IsNullOrWhiteSpace(pagina) ? rotulo : $"{rotulo} (p. {pagina})";
            if (saida.Contains(entrada, StringComparer.OrdinalIgnoreCase)) continue;
            if (usados + entrada.Length + 4 > limiteCaracteres) break;
            saida.Add(entrada);
            usados += entrada.Length + 4;
        }
        return saida.ToArray();
    }

    static string Normalizar(string texto)
    {
        var decomp = texto.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomp.Length);
        foreach (var c in decomp)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    [GeneratedRegex(@"\A([A-Z]{2,5})\s*-?\s*(\d+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex CodigoZonaComNumero();

    [GeneratedRegex(@"[a-z0-9]{4,}", RegexOptions.CultureInvariant)]
    private static partial Regex Palavra();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex EspacosMultiplos();
}
#endif
