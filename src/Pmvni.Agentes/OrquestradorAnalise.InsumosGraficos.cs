using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    /// <summary>Decide se ainda vale a conferência das vistas. Não atesta a auditoria nem a publicação.</summary>
    internal static bool GraficaAtual(string pasta, string idExecucao) => ConferirInsumosGraficos(pasta, idExecucao, gravar: false);

    /// <summary>Somente depois da sessão gráfica e da anotação do UUID pelo gerador.</summary>
    internal static bool RegistrarInsumosGraficos(string pasta, string idExecucao) => ConferirInsumosGraficos(pasta, idExecucao, gravar: true);

    static bool ConferirInsumosGraficos(string pasta, string idExecucao, bool gravar)
    {
        try
        {
            if (!Path.IsPathFullyQualified(pasta) || string.IsNullOrWhiteSpace(idExecucao)) return false;
            pasta = Path.TrimEndingDirectorySeparator(Path.GetFullPath(pasta));
            if (!Directory.Exists(pasta) || new DirectoryInfo(pasta).LinkTarget is not null) return false;
            string Caminho(string nome)
            {
                var arquivo = new FileInfo(Path.Combine(pasta, nome));
                if (arquivo.LinkTarget is not null || Directory.Exists(arquivo.FullName)) throw new InvalidDataException();
                return arquivo.FullName;
            }
            var marca = Caminho("id-execucao.txt");
            if (File.Exists(marca) && File.ReadAllText(marca).Trim() != idExecucao) return false;
            var controle = Caminho("insumos-graficos.json");
            var legado = !gravar && !File.Exists(controle);
            var arquivoGrafico = Caminho("grafica.json");
            var bruto = File.ReadAllBytes(arquivoGrafico);
            var json = bruto.AsSpan();
            if (json.StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) json = json[3..];
            if (JsonNode.Parse(json, documentOptions: LeituraSemRepeticao) is not JsonObject grafica ||
                TextoProva(grafica["id_execucao"]) != idExecucao ||
                TextoProva(grafica["situacao"]) is "pendente" or "erro" or "falha") return false;
            var sessao = TextoProva(grafica["sessao_agente"]);
            if (!legado && (!Guid.TryParseExact(sessao, "D", out var id) || id == Guid.Empty)) return false;
            if (grafica["perfil_efetivo"] is JsonObject perfil &&
                (perfil["situacao"]?.ToString() == "nao_confirmado" ||
                perfil["sessao"] is not null && perfil["sessao"]?.ToString() != sessao)) return false;
            var recibo = Caminho("sessoes-editor.json");
            if (!legado && File.Exists(recibo))
            {
                var registro = LerRegistroParcial(recibo);
                if (registro?["id_execucao"]?.ToString() != idExecucao || registro["sessoes"] is not JsonArray sessoes)
                    return false;
                var recibos = sessoes.OfType<JsonObject>().Where(s =>
                    string.Equals(TextoProva(s["id"]), sessao, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (recibos.Length != 1 || TextoProva(recibos[0]["funcao"]) != "grafica") return false;
            }

            // O arquivo de controle jamais substitui as provas originais. Confira de novo cada hash.
            var conferidaEm = File.GetLastWriteTimeUtc(arquivoGrafico);
            foreach (var nome in new[] { "planta", "volumetria" })
            {
                if (grafica[nome] is not JsonObject vista) return false;
                if (TextoProva(vista["situacao"]) == "indisponivel")
                {
                    if (legado || !LimitacaoGraficaDocumentada(vista) ||
                        vista["fontes"] is { } f && (f is not JsonArray a || a.Any(p => !ProvaGraficaValida(pasta, p, null))))
                        return false;
                    continue;
                }
                if (TextoProva(vista["situacao"]) != "conferida" || TextoProva(vista["origem"]) != "terra_vetorial" ||
                    TextoProva(vista["arquivo_png"]) is not { } png || !png.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                    TextoProva(vista["sha256_png"]) is not { } hash || vista["geometria"] is not JsonObject geometria ||
                    vista["fontes"] is not JsonArray { Count: > 0 } fontes || vista["conferencia_visual"] is not JsonObject visual ||
                    TextoProva(visual["comparacao_fontes"]) is null || TextoProva(visual["legibilidade"]) is null ||
                    visual["largura_mm"] is not JsonValue medida || !medida.TryGetValue<double>(out var largura) ||
                    !double.IsFinite(largura) || largura <= 0) return false;

                if (!ArquivoGraficoValido(pasta, vista["arquivo_png"], hash)) return false;
                var data = File.GetLastWriteTimeUtc(Path.Combine(pasta, png));
                if (data < conferidaEm) conferidaEm = data;
                if (fontes.Prepend(geometria).Any(fonte => !ProvaGraficaValida(pasta, fonte, hash))) return false;
            }

            var (insumos, alteradosEm) = LerInsumosGraficos(Caminho, idExecucao);
            // Uma ficha anterior à criação do controle só pode ser reaproveitada com as duas
            // imagens verificadas. Um controle inválido nunca volta ao critério de data.
            if (legado) return conferidaEm > alteradosEm;
            var estado = new JsonObject
            {
                ["versao"] = 1, ["id_execucao"] = idExecucao, ["sessao_agente"] = sessao,
                ["grafica_sha256"] = Convert.ToHexStringLower(SHA256.HashData(bruto)),
                ["insumos_sha256"] = ResumoTecnicoDasVistas(insumos)
            };
            if (!gravar) return JsonNode.DeepEquals(estado, LerRegistroParcial(controle));
            GravarJsonChatGpt(controle, estado.ToJsonString());
            return true;
        }
        catch (Exception e) when (FalhaNaLeituraDoMonitor(e) || e is InvalidDataException or NotSupportedException or FormatException)
        {
            return false;
        }
    }

    static bool ProvaGraficaValida(string pasta, JsonNode? no, string? hashPng) =>
        no is JsonObject origem && TextoProva(origem["sha256"]) is { } hash && hash != hashPng &&
        ArquivoGraficoValido(pasta, origem["arquivo"], hash);

    static bool ArquivoGraficoValido(string pasta, JsonNode? nome, string hash)
    {
        // Mesmas restrições de nome e tamanho da leitura gráfica no gerador.
        if (TextoProva(nome) is not { } relativo || relativo.IndexOfAny([':', '\0']) >= 0 ||
            relativo.Split('/', '\\').Any(p => p.Length == 0 || p.EndsWith('.') || p.EndsWith(' ') ||
                Regex.IsMatch(p, @"^(?:con|prn|aux|nul|com[0-9]|lpt[0-9])(?:\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
            return false;
        ConferirArquivoDaVista(pasta, nome, hash);
        return new FileInfo(Path.Combine(pasta, relativo)).Length is > 0 and <= 50 * 1024 * 1024;
    }

    static bool LimitacaoGraficaDocumentada(JsonObject vista)
    {
        if (TextoProva(vista["motivo"]) is not { } motivo || TextoProva(vista["evidencia"]) is not { } prova ||
            vista["arquivo_png"] is not null || vista["sha256_png"] is not null || vista["geometria"] is not null) return false;
        const RegexOptions opcoes = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
        // Não perpetuar problemas recuperáveis do serviço ou do rasterizador como ausência documental.
        if (Regex.IsMatch(motivo + " " + prova,
            @"\b(erro|falh\w*|pendente|timeout|rasteriza\w*|cancelad\w*|interrompid\w*|tempo limite|sem (tempo|retorno)|cota esgotada|servi[çc]o indispon[ií]vel|agente|ia|sess[aã]o)\b", opcoes))
            return false;
        // Sem alegar que a fonte resolve o mérito, exija que a limitação localize
        // ao menos a peça, a página, o registro ou a busca realmente efetuada.
        if (Regex.IsMatch(motivo.Trim(), @"^(n[aã]o (foi |[eé] )?poss[ií]vel|sem (imagem|resultado)|n[aã]o consta)\.?$", opcoes))
            return false;
        return Regex.IsMatch(motivo, @"\b(sem|falt\w*|aus[eê]n\w*|n[aã]o|ileg[ií]ve\w*|inexist\w*|insuficient\w*|incomplet\w*|incompat[ií]ve\w*)\b", opcoes) &&
            Regex.IsMatch(prova, @"[\p{L}\p{N}]{2,}") &&
            Regex.IsMatch(prova, @"\d|\.(pdf|dxf|dwg|png|jpg|json)\b|\b(anex|arquiv|pe[çc]a|invent[aá]rio|transcri|prancha|folha|p[aá]gina|projeto|planta|corte|fachada|document|matriz|busca|consulta|levantamento|manifesto|vista)", opcoes);
    }

    static (JsonObject Insumos, DateTime AlteradosEm) LerInsumosGraficos(Func<string,string> caminho, string execucao)
    {
        var baseDoDesenho = new JsonObject();
        var ultima = DateTime.MinValue;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        void Incluir(string nome, JsonNode? dados, string arquivo)
        {
            if (dados is null) return;
            baseDoDesenho.Add(nome, dados.DeepClone());
            var data = File.GetLastWriteTimeUtc(arquivo);
            if (data > ultima) ultima = data;
            if (dados is JsonObject obj && obj["evidencias_usadas"] is JsonArray usadas)
                foreach (var no in usadas) if (TextoProva(no) is { } id) ids.Add(id);
        }
        JsonNode? Ler(string arquivo, bool aceitaLista = false)
        {
            if (!File.Exists(arquivo)) return null;
            var no = JsonNode.Parse(File.ReadAllText(arquivo), documentOptions: LeituraSemRepeticao);
            if (aceitaLista && no is JsonArray) return no;
            if (no is not JsonObject obj || obj["id_execucao"] is not null && TextoProva(obj["id_execucao"]) != execucao)
                throw new InvalidDataException();
            return obj;
        }

        foreach (var nome in new[] { "inventario-pecas.json", "transcricao-pranchas.json",
                     "grupo-06.json", "itens-grupo-06.json", "grupo-07.json", "itens-grupo-07.json" })
        {
            var arquivo = caminho(nome);
            Incluir(nome, Ler(arquivo, nome == "inventario-pecas.json"), arquivo);
        }
        // Uma prancha que passou a existir pode resolver uma indisponibilidade.
        // O endereço da cópia local não muda o desenho. Um PDF de outros documentos
        // pode conter a planta anterior indicada nas folhas do projeto atual.
        var manifesto = caminho("entrada-editor.json");
        if (Ler(manifesto) is JsonObject entrada)
        {
            var insumos = new JsonObject();
            if (TextoProva(entrada["pedido_para_ia"]) is { } pedido) insumos["pedido"] = pedido.Trim();
            if (entrada["pecas"] is JsonArray anexos)
                foreach (var p in anexos.OfType<JsonObject>().Where(p => TextoProva(p["categoria"]) == "projetos" ||
                    TextoProva(p["categoria"]) == "outros_documentos" &&
                    TextoProva(p["relativo"])?.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase) == true))
                    if (TextoProva(p["relativo"]) is { } nome) insumos["peca:" + nome] = TextoProva(p["sha256"]);
            if (insumos.Count > 0) Incluir("entrada", insumos, manifesto);
        }
        // Referências indiretas também importam. Uma alteração da matriz em outro assunto
        // (ou a simples entrada de um novo grupo) não invalida as medidas do desenho.
        var arqMatriz = caminho("matriz-evidencias.json");
        if (Ler(arqMatriz) is JsonObject matriz)
        {
            if (matriz["grupos"] is JsonArray grupos)
                foreach (var g in grupos.OfType<JsonObject>().Where(o => o["id"]?.ToString() is "6" or "7"))
                    Incluir("matriz-grupo-" + g["id"], g, arqMatriz);
            if (matriz["evidencias"] is JsonObject evidencias)
            {
                foreach (var (id, e) in evidencias)
                    if (e is JsonObject obj && obj["grupo"]?.ToString() is "6" or "7") ids.Add(id);
                var fila = new Queue<string>(ids);
                var provas = new JsonObject();
                while (fila.TryDequeue(out var id))
                {
                    if (evidencias[id] is not JsonObject e) continue;
                    provas.Add(id, e.DeepClone());
                    if (e["depende_de"] is JsonArray dependencias)
                        foreach (var d in dependencias)
                            if (TextoProva(d) is { } outro && ids.Add(outro)) fila.Enqueue(outro);
                }
                if (provas.Count > 0) Incluir("provas", provas, arqMatriz);
            }
        }
        return (baseDoDesenho, ultima);
    }

    static string ResumoTecnicoDasVistas(JsonObject insumos)
    {
        using var memoria = new MemoryStream();
        using (var json = new Utf8JsonWriter(memoria))
        {
            void Escrever(JsonNode? no, string? campo = null)
            {
                if (no is JsonObject objeto)
                {
                    json.WriteStartObject();
                    foreach (var (chave, valor) in objeto.OrderBy(p => p.Key, StringComparer.Ordinal))
                    {
                        if (campo != "provas" && chave is "id_execucao" or "auditoria" or "revisao_registro" or
                            "modelo" or "esforco" or "sessao_agente" or "perfil_efetivo" or "gerado_em" or "atualizado_em" or
                            "prioridade" or "base_legal" or "conferir" or "providencia") continue;
                        json.WritePropertyName(chave);
                        Escrever(valor, chave);
                    }
                    json.WriteEndObject();
                }
                else if (no is JsonArray lista)
                {
                    json.WriteStartArray();
                    var itens = campo is "evidencias_usadas" or "pecas_usadas"
                        ? lista.OrderBy(n => n?.ToString(), StringComparer.Ordinal) : lista.AsEnumerable();
                    foreach (var item in itens) Escrever(item);
                    json.WriteEndArray();
                }
                else if (no is JsonValue v && v.TryGetValue<decimal>(out var numero))
                    json.WriteRawValue(numero.ToString("G29",CultureInfo.InvariantCulture));
                else if (no is not null) no.WriteTo(json);
                else json.WriteNullValue();
            }
            Escrever(insumos);
        }
        return Convert.ToHexStringLower(SHA256.HashData(memoria.GetBuffer().AsSpan(0,(int)memoria.Length)));
    }
}
