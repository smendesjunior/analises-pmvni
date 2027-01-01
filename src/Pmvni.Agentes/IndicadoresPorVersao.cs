using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Revisao;

namespace Pmvni.Agentes;

/// <summary>As amostras de execução e de revisão são independentes. A cota é uma leitura da conta inteira.</summary>
internal sealed record IndicadoresPorVersao(Provedor Provedor, Version Versao, int Entregas, int Medicoes, decimal? MediaTokens,
    int AmostrasCota, double? MediaCota5h, int Revisoes, int Mantidos, int Reclassificados, int ForaDasMedias = 0)
{
    public string Texto
    {
        get
        {
            var linhas = new List<string> { $"{Provedores.Nome(Provedor)} · v{Versao}" };
            if (Entregas > 0)
                linhas.Add((Entregas == 1 ? "1 entrega" : $"{Entregas} entregas") + " em tentativa única · " + (MediaTokens.HasValue
                    ? $"{MediaTokens:N0} tokens registrados em média ({Medicoes} medições)"
                    : $"{Medicoes} de 3 medições para a média de tokens"));
            if (ForaDasMedias > 0)
                linhas.Add($"{ForaDasMedias} fora das médias por falta de confirmação dos 15 grupos ou da revisão integral.");
            if (MediaCota5h.HasValue)
                linhas.Add($"Variação média da conta na janela de 5 h · {MediaCota5h:N2} pontos percentuais ({AmostrasCota} medições)");
            else if (Entregas > 0)
                linhas.Add($"{AmostrasCota} de 3 medições para a média de cota da conta em 5 h");
            if (Revisoes > 0)
                linhas.Add($"{RevisaoDoAprendizado.Vezes(Revisoes)} com revisão · " + (Mantidos == 0 ? "sem itens mantidos" :
                    $"Mudanças de situação em {Reclassificados} de " + (Mantidos == 1 ? "1 item mantido" : $"{Mantidos} itens mantidos")));
            return string.Join(Environment.NewLine, linhas);
        }
    }

    sealed class Amostra
    {
        internal int Entregas, Revisoes, Mantidos, Reclassificados, Fora;
        internal readonly List<decimal> Tokens = [];
        internal readonly List<double> Cotas = [];
    }

    // Só ao abrir os indicadores. Não consulta a conta, relê pranchas nem carrega o log de mensagens.
    internal static IReadOnlyList<IndicadoresPorVersao> Ler(string raiz, IReadOnlyList<VereditoDoRelatorio> vereditos)
    {
        var mapa = new Dictionary<(Provedor Provedor, Version Versao), Amostra>();
        Amostra Obter(Provedor p, Version versao)
        {
            if (!mapa.TryGetValue((p, versao), out var amostra)) mapa[(p, versao)] = amostra = new();
            return amostra;
        }
        foreach (var p in Provedores.DaAnalise)
        {
            var nome = OrquestradorAnalise.NomeDoPlugin(p);
            foreach (var processo in Pastas(Path.Combine(raiz, nome)))
            foreach (var execucao in Pastas(processo, "*-" + Provedores.Sufixo(p)))
            {
                try
                {
                    if (!HistoricoDoPlugin.PublicacaoConfirmada(new FileInfo(Path.Combine(execucao, "relatorio.rpmvni.publicacao.json")))) continue;
                    var caminho = Path.Combine(execucao, DiarioAnaliseChatGpt.Pasta);
                    if (!Directory.Exists(caminho) || (File.GetAttributes(caminho) & FileAttributes.ReparsePoint) != 0) continue;
                    var arquivos = Directory.EnumerateFiles(caminho, "*" + DiarioAnaliseChatGpt.Sufixo).Take(2).ToArray();
                    if (arquivos.Length != 1 || !ArquivoValido(arquivos[0], 4 * 1024 * 1024)) continue;
                    var d = DiarioAnaliseChatGpt.LerConsumo(arquivos[0]);
                    if (d is not { Estado: "concluida", Fim: { } fim } || fim <= d.Inicio || d.Inicio == default || d.ProvedorEfetivo != p) continue;
                    var pacote = Path.Combine(execucao, PerfisDoPlugin.PastaDaCopia);
                    var arquivo = Path.Combine(pacote, p switch
                    {
                        Provedor.ChatGpt => ".codex-plugin", Provedor.Claude => ".claude-plugin", _ => ""
                    }, "plugin.json");
                    if (!ArquivoValido(arquivo, 1024 * 1024)) continue;
                    using var manifesto = JsonDocument.Parse(File.ReadAllText(arquivo), new JsonDocumentOptions { AllowDuplicateProperties = false });
                    var plugin = manifesto.RootElement;
                    if (!plugin.TryGetProperty("name", out var id) || !(id.GetString() == nome ||
                        p == Provedor.Claude && id.GetString() == PerfisDoPlugin.NomeCopiaClaude) ||
                        !plugin.TryGetProperty("version", out var rev) || !Version.TryParse(rev.GetString(), out var v) || v.Build < 0) continue;
                    var amostra = Obter(p, v);
                    amostra.Entregas++;
                    if (!CoberturaComparavel(execucao)) { amostra.Fora++; continue; }
                    if (d.CotaFinal && d.Inicial is { Janelas: not null } ini && d.Ultima is { Janelas: not null } ult &&
                        d.JanelasInterrompidas is not null && JanelaValida(ini) && JanelaValida(ult) &&
                        d.Variacao(300) is { } delta && delta is >= 0 and <= 100) amostra.Cotas.Add(delta);
                    if (Tokens(d) is { } n) amostra.Tokens.Add(n);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or
                    ArgumentException or FormatException or OverflowException) { /* A execução ilegível não altera as demais. */ }
            }
        }
        foreach (var v in vereditos.GroupBy(v => v.Relatorio).Select(g => g.MaxBy(v => v.Em)!))
        {
            if (string.IsNullOrWhiteSpace(v.Relatorio) || !Version.TryParse(v.VersaoDoPlugin, out var versao) || versao.Build < 0) continue;
            foreach (var p in Provedores.DaAnalise)
            {
                if (v.Provedor != Provedores.Sufixo(p) || v.Plugin is not null && v.Plugin != OrquestradorAnalise.NomeDoPlugin(p)) continue;
                var a = Obter(p, versao);
                a.Revisoes++;
                a.Mantidos += v.Itens.Count(i => i.Destino != ItemDoVeredito.Removido);
                a.Reclassificados += v.Itens.Count(i => i.Destino == ItemDoVeredito.Editado && i.Reclassificado);
            }
        }
        return mapa.OrderBy(e => e.Key.Provedor).ThenByDescending(e => e.Key.Versao).Select(e =>
        {
            var a = e.Value;
            return new IndicadoresPorVersao(e.Key.Provedor, e.Key.Versao, a.Entregas, a.Tokens.Count,
                a.Tokens.Count >= 3 ? a.Tokens.Average() : null, a.Cotas.Count, a.Cotas.Count >= 3 ? a.Cotas.Average() : null,
                a.Revisoes, a.Mantidos, a.Reclassificados, a.Fora);
        }).ToList();
    }

    // O Editor aceita a entrega com observações. Não confundir uma emissão parcial com economia de cota.
    internal static bool CoberturaComparavel(string execucao)
    {
        try
        {
            var marca = Path.Combine(execucao, "id-execucao.txt");
            var conferencia = Path.Combine(execucao, "conferencia.json");
            var dados = Path.Combine(execucao, "dados.json");
            if (!ArquivoValido(marca, 4096) || !ArquivoValido(conferencia, 16 * 1024 * 1024) ||
                !ArquivoValido(dados, 64 * 1024 * 1024)) return false;
            var id = File.ReadAllText(marca).Trim();
            if (OrquestradorAnalise.LerConferenciaEditor(execucao, id, null).Exigida)
            {
                // O monitor confronta os mesmos bytes com a conferência, o selo e
                // o registro do Editor. Não releia os dados ou a conferência aqui.
                return ArquivoValido(Path.Combine(execucao, "grupos.json"), 1024 * 1024) &&
                    ArquivoValido(Path.Combine(execucao, "matriz-evidencias.json"), 64 * 1024 * 1024) &&
                    ArquivoValido(Path.Combine(execucao, "auditoria-final.json"), 16 * 1024 * 1024) &&
                    OrquestradorAnalise.CoberturaDaFilaComparavel(execucao, id);
            }
            if (JsonNode.Parse(File.ReadAllText(conferencia), documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false })
                    is not JsonObject c || OrquestradorAnalise.VersaoDaConferenciaIntegral(c, id) is not { } esperado)
                return false;
            using var arquivo = File.OpenRead(dados);
            return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(arquivo)) == esperado;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException or ArgumentException)
        { return false; }
    }

    static bool JanelaValida(AmostraDaConta a) => !string.IsNullOrWhiteSpace(a.Conta) &&
        a.Janelas.All(j => j is { Usada: >= 0 and <= 100 }) && a.Janelas.Count(j => j.Minutos == 300) == 1;

    static bool ArquivoValido(string arquivo, int limite)
    {
        var f = new FileInfo(arquivo);
        return f.Exists && (f.Attributes & FileAttributes.ReparsePoint) == 0 && f.Length > 0 && f.Length <= limite;
    }

    static string[] Pastas(string caminho, string filtro = "*")
    {
        try
        {
            return Directory.Exists(caminho) && (File.GetAttributes(caminho) & FileAttributes.ReparsePoint) == 0 ?
                Directory.GetDirectories(caminho, filtro, new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint }) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    static decimal? Tokens(ConsumoDoPlugin d)
    {
        if (d.TelemetriaParcial || d.ContagemParcial) return null;
        // Na fila direta o Editor viu todas as sessões em primeira mão. Uma
        // leitura de antes do último turno continua útil na tela, não na média.
        if (d.FilaDireta is not null)
        {
            if (!d.ContagemDaFilaConfirmada()) return null;
        }
        // TotalSessoes pode somar registros parciais para a tela ao vivo. Aqui só entram leituras coerentes.
        else if (d.SessoesTecnicas is { Count: > 0 } sessoes)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in sessoes)
            {
                if (s is not JsonObject item || item["id"] is not JsonValue id || !id.TryGetValue<string>(out var codigo)
                    || string.IsNullOrWhiteSpace(codigo) || !ids.Add(codigo) || item["tokens"] is not JsonObject t) return null;
                bool Valido(string campo) => t[campo] is JsonValue v && v.TryGetValue<long>(out var n) && n >= 0;
                if (!Valido("input_tokens") || !Valido("output_tokens") ||
                    d.ProvedorEfetivo == Provedor.Claude && (!Valido("cache_read_input_tokens") || !Valido("cache_creation_input_tokens"))) return null;
            }
            if (d.ProvedorEfetivo == Provedor.Antigravity && (d.Entrada is null || d.Saida is null)) return null;
        }
        // A leitura de tokens independe da cota, que pode estar ausente ou parcial.
        var uso = (d with { Inicial = null, Ultima = null }).UsoDaSessao();
        if (uso.Entrada is not > 0 || uso.Saida is not > 0) return null;
        decimal tokens = (decimal)uso.Entrada.Value + uso.Saida.Value;
        if (d.ProvedorEfetivo == Provedor.Claude)
        {
            if (uso.CacheLido is not >= 0 || uso.CacheGravado is not >= 0) return null;
            tokens += (decimal)uso.CacheLido.Value + uso.CacheGravado.Value;
        }
        return tokens;
    }
}
