using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Pmvni.Agentes;

internal sealed record EntregaDoDiario(string Tentativa, string Documento, string Sha256)
{
    internal bool Confere(string destino, string hash) =>
        string.Equals(Documento, destino, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Sha256, hash, StringComparison.OrdinalIgnoreCase);
}

internal sealed record LeituraDaSessao(DateTimeOffset Hora, double Usada, long? Reinicia);

internal sealed class MedicaoDaFilaDireta
{
    public Dictionary<string, SessaoDaFila> Sessoes { get; init; } = [];
    public bool LeituraAtual { get; set; }
    public bool Incompleta { get; set; }
    internal int Geracao { get; set; }
}

internal sealed class SessaoDaFila
{
    public int Inicios { get; set; }
    public int Turnos { get; set; }
    public long Entrada { get; set; }
    public long Saida { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Cache { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SaldoVinculado { get; set; }
}

internal sealed record ConsumoDoPlugin(string Processo, DateTimeOffset Inicio)
{
    public bool UsaClaude { get; init; }
    public Provedor? ProvedorPlugin { get; init; }
    public string? ModeloCoordenador { get; set; }
    internal Provedor ProvedorEfetivo => ProvedorPlugin ?? (UsaClaude ? Provedor.Claude : Provedor.ChatGpt);
    internal bool TemCotaCodex => ProvedorEfetivo == Provedor.ChatGpt;
    internal string NomeExecutor => TemCotaCodex ? "Codex" : Provedores.Nome(ProvedorEfetivo);
    public DateTimeOffset? Fim { get; set; }
    public string Estado { get; set; } = "Iniciada · aguardando registro de encerramento";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EntregaDoDiario? Entrega { get; set; }
    public long? Entrada { get; set; }
    public long? Cache { get; set; }
    public long? CacheGravado { get; set; }
    public long? Saida { get; set; }
    public int TurnosMedidos { get; set; }
    public LeituraDaSessao? Primeira5hSessao { get; set; }
    public LeituraDaSessao? Ultima5hSessao { get; set; }
    public LeituraDaSessao? Pico5hSessao { get; set; }
    public JsonArray? SessoesTecnicas { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HashSet<string>? CoordenadoresClaude { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TelemetriaParcial { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RoteiroCodex? Roteiro { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MedicaoDaFilaDireta? FilaDireta { get; set; }

    // Calculados apenas na leitura do histórico. A confirmação da fila e a média
    // continuam a depender da medição técnica original, sem preenchê-la com eventos.
    internal SaldoDeConsumo? SaldoAcumulado { get; set; }
    internal long? AcrescimoMedido { get; set; }
    internal bool ContagemParcial => ProvedorEfetivo == Provedor.Claude ? !CoberturaClaude() :
        TemCotaCodex && (TelemetriaParcial || FilaDireta is not null && !ContagemDaFilaConfirmada() ||
        SaldoAcumulado is { } saldo && saldo.Medidas < saldo.Sessoes);

    internal bool ContagemDaFilaConfirmada()
    {
        if (!TemCotaCodex || TelemetriaParcial || FilaDireta is not { LeituraAtual: true, Incompleta: false, Sessoes.Count: > 0 } fila ||
            SessoesTecnicas is not { } tecnicas || tecnicas.Count != fila.Sessoes.Count) return false;
        var ids = new HashSet<Guid>();
        long turnos = 0;
        long total = 0;
        foreach (var s in tecnicas)
        {
            if (s is not JsonObject item || item["id"] is not JsonValue id ||
                !id.TryGetValue<string>(out var codigo) || codigo is not { Length: 36 } ||
                !Guid.TryParseExact(codigo, "D", out var uuid) || uuid == Guid.Empty || !ids.Add(uuid) ||
                !fila.Sessoes.TryGetValue(uuid.ToString("D"), out var vista) || vista is null ||
                vista.Inicios < 1 || vista.Turnos < vista.Inicios || vista.Entrada <= 0 || vista.Saida <= 0 ||
                TokensDaSessao.Ler(item["tokens"] as JsonObject) is not { } saldo ||
                saldo.Entrada < vista.Entrada || saldo.Saida < vista.Saida || saldo.Total > TokensDaSessao.Maximo - total ||
                vista.SaldoVinculado && vista.Cache is { } cache && (cache < 0 || cache > vista.Entrada ||
                  saldo.Entrada == vista.Entrada && saldo.Saida == vista.Saida && saldo.Cache.HasValue && cache != saldo.Cache))
                return false;
            total += saldo.Total;
            turnos += vista.Turnos;
        }
        return turnos == TurnosMedidos;
    }

    static long? Contador(long? n) => n is >= 0 and <= TokensDaSessao.Maximo ? n : null;

    // O leitor do Claude inclui a própria coordenação. Não some as duas fontes
    // nem troque um resultado por um conjunto de agentes sem essa identidade.
    bool CoberturaClaude()
    {
        if (TelemetriaParcial || CoordenadoresClaude is not { Count: > 0 } esperados ||
            SessoesTecnicas is not { Count: > 0 } sessoes) return false;
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var coordenadores = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var campos = new[] { "input_tokens", "output_tokens", "cache_read_input_tokens", "cache_creation_input_tokens" };
        long[] totais = new long[campos.Length], coord = new long[campos.Length];
        foreach (var s in sessoes)
        {
            if (s is not JsonObject item || item["id"] is not JsonValue v || !v.TryGetValue<string>(out var id) ||
                string.IsNullOrWhiteSpace(id) || !ids.Add(id) || item["tokens"] is not JsonObject uso) return false;
            var principal = item["agente"]?.ToString() == "coordenação";
            if (principal) coordenadores.Add(id);
            for (var i = 0; i < campos.Length; i++)
            {
                if (uso[campos[i]] is not JsonValue valor || !valor.TryGetValue<long>(out var n) ||
                    n < 0 || n > TokensDaSessao.Maximo - totais[i]) return false;
                totais[i] += n;
                if (principal) coord[i] += n;
            }
        }
        return coordenadores.SetEquals(esperados) && coord[0] >= (Entrada ?? 0) && coord[1] >= (Saida ?? 0) &&
            coord[2] >= (Cache ?? 0) && coord[3] >= (CacheGravado ?? 0);
    }

    long? TotalSessoes(string campo, long? coordenador)
    {
        // A lista pode estar incompleta. Um campo negativo ou excessivo invalida apenas a medição desse campo.
        long? soma = null;
        HashSet<string>? vistos = ProvedorEfetivo == Provedor.Claude ? new(StringComparer.OrdinalIgnoreCase) : null;
        if (SessoesTecnicas is { } sessoes)
            foreach (var s in sessoes)
            {
                if (vistos != null && (s as JsonObject)?["id"]?.ToString() is { Length: > 0 } id && !vistos.Add(id)) continue;
                if (((s as JsonObject)?["tokens"] as JsonObject)?[campo] is not JsonValue v || !v.TryGetValue<long>(out var n)) continue;
                var atual = soma ?? 0;
                if (n < 0 || n > TokensDaSessao.Maximo - atual) return null;
                soma = atual + n;
            }
        var medido = Contador(coordenador);
        if (soma is null) return medido;
        return ProvedorEfetivo == Provedor.Antigravity && medido.HasValue ? Contador(soma + medido) : soma;
    }
    public AmostraDaConta? Inicial { get; set; }
    public AmostraDaConta? Ultima { get; set; }
    public bool CotaFinal { get; set; }
    public HashSet<int> JanelasInterrompidas { get; set; } = [];
    public string? FalhaCota { get; set; }
    public string? Origem { get; set; }

    // Diários parciais podem ter janelas nulas, sem invalidar a medição de tokens nem as demais cotas.
    static IEnumerable<JanelaDaConta> Janelas(AmostraDaConta? amostra) =>
        amostra?.Janelas?.Where(j => j is { Minutos: > 0, Usada: >= 0 and <= 100 }) ?? [];

    internal (double? Usada, DateTimeOffset? Hora) CotaMedida(int minutos)
    {
        if (!TemCotaCodex) return (null, null);
        if (Janelas(Ultima).FirstOrDefault(j => j.Minutos == minutos) is { } janela)
            return (janela.Usada, Ultima!.Hora);
        if (minutos == 300 && Ultima5hSessao is { Usada: >= 0 and <= 100 } sessao)
            return (sessao.Usada, sessao.Hora);
        return (null, null);
    }

    internal double? Variacao(int minutos)
    {
        if (!TemCotaCodex) return null;
        var antes = Janelas(Inicial).FirstOrDefault(j => j.Minutos == minutos);
        var depois = Janelas(Ultima).FirstOrDefault(j => j.Minutos == minutos);
        return antes is not null && depois is not null && Inicial!.Hora < Ultima!.Hora &&
            JanelasInterrompidas?.Contains(minutos) == false && Inicial.Conta is { } conta && conta == Ultima.Conta &&
            antes.Reinicia.HasValue && antes.Reinicia == depois.Reinicia && depois.Usada >= antes.Usada
            ? depois.Usada - antes.Usada : null;
    }

    // No agy, sessoes.mjs só lista os agentes delegados. Nos outros plugins já inclui o coordenador.
    long? Medido(string campo, long? coordenador, bool soCoordenador)
    {
        if (soCoordenador) return Contador(coordenador);
        if (TemCotaCodex && SaldoAcumulado is { } saldo)
            return campo switch
            {
                "input_tokens" => saldo.Entrada,
                "output_tokens" => saldo.Saida,
                "cached_input_tokens" => saldo.Cache,
                _ => null
            };
        return TotalSessoes(campo, coordenador);
    }

    internal UsoEtapa UsoDaSessao()
    {
        var soCoordenador = ProvedorEfetivo == Provedor.Claude && (Entrada.HasValue || Saida.HasValue) && !CoberturaClaude();
        return new("Sessão " + NomeExecutor, NomeExecutor, ModeloCoordenador,
            Medido("input_tokens", Entrada, soCoordenador), Medido("output_tokens", Saida, soCoordenador),
            Medido(TemCotaCodex ? "cached_input_tokens" : "cache_read_input_tokens", Cache, soCoordenador),
            Fim - Inicio, Variacao(300), Variacao(10080))
        {
            EntradaIncluiCache = TemCotaCodex,
            CacheGravado = ProvedorEfetivo == Provedor.Claude ? Medido("cache_creation_input_tokens", CacheGravado, soCoordenador) : null,
            Plano = TemCotaCodex ? Ultima?.Plano : null,
            Usada5h = CotaMedida(300).Usada,
            UsadaSemana = CotaMedida(10080).Usada
        };
    }

    internal string Texto()
    {
        static string Duracao(TimeSpan d) => d < TimeSpan.Zero ? "indisponível" : $"{(int)d.TotalHours:00}:{d.Minutes:00}:{d.Seconds:00}";
        var linhas = new List<string> { $"{Processo} · {NomeExecutor} · {Estado}", $"Início {Inicio.LocalDateTime:g}" +
            (Fim is { } fim ? $" · Fim {fim.LocalDateTime:g} · Duração {Duracao(fim - Inicio)}" : "") };
        if (!string.IsNullOrWhiteSpace(ModeloCoordenador)) linhas.Add($"Modelo do coordenador · {ModeloCoordenador}");
        if (TemCotaCodex && FilaDireta is not null)
        {
            var n = FilaDireta.Sessoes?.Count ?? 0;
            linhas.Add($"Fila do Editor · {TurnosMedidos:N0} {(TurnosMedidos == 1 ? "turno medido" : "turnos medidos")} em {n:N0} {(n == 1 ? "sessão" : "sessões")}.");
        }
        else if (TemCotaCodex && SaldoAcumulado is null) linhas.Add(Contador(Entrada) is { } entrada && Contador(Saida) is { } saida
            ? $"Tokens dos turnos informados pela sessão Codex · {entrada + saida:N0} no total · entrada {entrada:N0} (cache {Contador(Cache)?.ToString("N0") ?? "não informado"}) · saída {saida:N0} · {TurnosMedidos} turno(s) medido(s)"
            : "Tokens sem medição registrada pelo Codex.");
        static string Numero(long? n) => n?.ToString("N0") ?? "—";
        if (ContagemParcial)
            linhas.Add("Contagem parcial de tokens. Esta medição fica fora da média de consumo." +
                (ProvedorEfetivo == Provedor.Claude && (Entrada.HasValue || Saida.HasValue)
                    ? " Só o subtotal da coordenação está confirmado." : ""));
        if (SaldoAcumulado is { Sessoes: > 0 } saldo)
        {
            var unidade = saldo.Sessoes == 1 ? "sessão medida" : "sessões medidas";
            linhas.Add($"Acumulado da análise · {saldo.Medidas:N0} de {saldo.Sessoes:N0} {unidade} · " +
                $"{Numero(saldo.Total)} tokens · {Numero(saldo.ForaDoCache)} fora do cache.");
            if (AcrescimoMedido is { } acrescimo)
                linhas.Add($"Acréscimo medido nesta tentativa · {acrescimo:N0} tokens.");
        }
        if (!TemCotaCodex || FilaDireta is not null || SessoesTecnicas is { Count: > 0 })
        {
            var uso = UsoDaSessao();
            linhas.Add(uso.Entrada.HasValue || uso.Saida.HasValue
                ? $"Tokens medidos · entrada {Numero(uso.Entrada)} · cache lido {Numero(uso.CacheLido)}" +
                  (uso.CacheGravado.HasValue ? $" · cache gravado {Numero(uso.CacheGravado)}" : "") + $" · saída {Numero(uso.Saida)}."
                : $"Tokens sem medição registrada pelo {NomeExecutor}.");
        }
        if (SessoesTecnicas is { Count: > 0 } sessoes)
        {
            var modelos = sessoes.OfType<JsonObject>().Select(s => s["modelo"]?.ToString()).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct();
            var titulo = ProvedorEfetivo == Provedor.Antigravity ? "Sessões delegadas" :
                SaldoAcumulado is not null ? "Sessões técnicas desta tentativa" : "Sessões técnicas";
            linhas.Add($"{titulo} · {sessoes.Count}" + (string.Join(", ", modelos) is { Length: > 0 } nomes ? $" · {nomes}" : ""));
        }
        if (TemCotaCodex && Primeira5hSessao is { } primeira && Ultima5hSessao is { } ultima)
            linhas.Add($"Janela de 5 horas observada nas sessões · {primeira.Usada:0.##}% às {primeira.Hora.LocalDateTime:T} → {ultima.Usada:0.##}% às {ultima.Hora.LocalDateTime:T}. Maior leitura {Pico5hSessao?.Usada:0.##}%. A conta pode atender outras tarefas.");
        if (TemCotaCodex && Ultima is { } atual)
        {
            linhas.Add($"Cota da conta {atual.Plano} · leitura {atual.Hora.LocalDateTime:G}");
            foreach (var minutos in Janelas(atual).Select(j => j.Minutos).Append(300).Append(10080).Distinct().Order())
            {
                var nome = minutos switch { 300 => "5 horas", 10080 => "Semana", _ => $"{minutos} minutos" };
                var j = Janelas(atual).FirstOrDefault(x => x.Minutos == minutos);
                var antes = Janelas(Inicial).FirstOrDefault(x => x.Minutos == minutos);
                if (j is null && minutos == 300 && CotaMedida(300).Usada.HasValue) continue;
                if (j is null) { linhas.Add($"{nome} · janela não informada pela conta"); continue; }
                linhas.Add(Variacao(minutos) is { } delta ? $"{nome} · {antes!.Usada:0.##}% → {j.Usada:0.##}% · variação da conta {delta:0.##} p.p."
                    : $"{nome} · {j.Usada:0.##}% usados · sem amostras comparáveis para a variação");
            }
            if (Fim is not null && !CotaFinal) linhas.Add("A última leitura disponível é parcial.");
        }
        else if (TemCotaCodex)
        {
            var situacao = Fim.HasValue ? "sem leitura registrada" : "aguardando leitura da conta";
            if (Ultima5hSessao is null) linhas.Add($"5 horas · {situacao}");
            linhas.Add($"Semana · {situacao}");
        }
        if (TemCotaCodex && FalhaCota is { Length: > 0 }) linhas.Add(FalhaCota);
        if (Origem is { Length: > 0 }) linhas.Add(Origem);
        return string.Join(Environment.NewLine, linhas);
    }
}

internal sealed record EventoDoPlugin(DateTimeOffset Hora, string Tipo, string Titulo, string Detalhe);

internal sealed partial class DiarioAnaliseChatGpt : IDisposable
{
    internal const string Pasta = "monitor-editor";
    internal const string Sufixo = ".consumo.json";
    internal static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static readonly JsonSerializerOptions opcoesLeitura = new() { AllowDuplicateProperties = false };
    readonly object trava = new();
    readonly string arquivoConsumo;
    readonly StreamWriter? eventos;
    internal const string AvisoIndisponivel = "O diário desta tentativa está incompleto. Confira a pasta de registros do Editor.";
    internal bool FalhaDeGravacao { get; private set; }

    void AvisarFalha()
    {
        if (FalhaDeGravacao) return;
        FalhaDeGravacao = true;
        avisar(AvisoIndisponivel);
    }
    readonly ConsumoDoPlugin consumo;
    readonly HashSet<Guid> sessoesObservadas = [];
    readonly HashSet<string> politicas = [];
    readonly Action<string> avisar;
    readonly Dictionary<string,(DateTime Data,long Bytes)> versoes = new(StringComparer.OrdinalIgnoreCase);

    internal DiarioAnaliseChatGpt(string trabalho, string processo, Action<string> avisar, Provedor provedor = Provedor.ChatGpt)
    {
        this.avisar = avisar;
        consumo = new(processo, DateTimeOffset.UtcNow) { ProvedorPlugin = provedor, UsaClaude = provedor == Provedor.Claude };
        var pasta = Path.Combine(trabalho, Pasta);
        var nome = consumo.Inicio.ToString("yyyyMMddTHHmmssfffffff", System.Globalization.CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N");
        arquivoConsumo = Path.Combine(pasta, nome + Sufixo);
        try
        {
            Directory.CreateDirectory(pasta);
            eventos = new(new FileStream(LogDe(arquivoConsumo), FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false)) { AutoFlush = true };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AvisarFalha(); }
        Salvar();
    }

    internal static string LogDe(string arquivo) => arquivo[..^Sufixo.Length] + ".eventos.jsonl";

    internal static IReadOnlyList<(string Arquivo, ConsumoDoPlugin Consumo)> Listar(string pasta)
    {
        if (!Directory.Exists(pasta)) return [];
        var lista = new List<(string Arquivo, ConsumoDoPlugin Consumo)>();
        foreach (var arquivo in Directory.GetFiles(pasta, "*" + Sufixo))
        {
            if (LerConsumo(arquivo) is { } resumo) lista.Add((arquivo, resumo));
        }
        var ordenada = lista.OrderByDescending(x => x.Consumo.Inicio).ThenByDescending(x => x.Arquivo, StringComparer.Ordinal).ToList();
        ConciliarSaldos(ordenada);
        return ordenada;
    }

    internal static ConsumoDoPlugin? LerConsumo(string arquivo)
    {
        try
        {
            using var fs = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var registro = JsonSerializer.Deserialize<ConsumoDoPlugin>(fs, opcoesLeitura);
            if (registro?.ProvedorPlugin is { } provedor && !Enum.IsDefined(provedor)) return null;
            // Os diários anteriores gravavam UsaClaude também no Antigravity. A pasta identifica o plugin original.
            if (registro is { ProvedorPlugin: null, UsaClaude: true } &&
                arquivo.Split('/', '\\').Contains(OrquestradorAnalise.NomeDoPlugin(Provedor.Antigravity), StringComparer.OrdinalIgnoreCase))
                return registro with { ProvedorPlugin = Provedor.Antigravity, UsaClaude = false };
            return registro;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    void Salvar()
    {
        var tmp = arquivoConsumo + ".tmp";
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(consumo, Json));
            Trocar(tmp, arquivoConsumo);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AvisarFalha();
            try { File.Delete(tmp); }
            catch (Exception falha) when (falha is IOException or UnauthorizedAccessException) { }
        }
    }

    void GravarEvento(string linha)
    {
        try { eventos?.WriteLine(linha); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AvisarFalha(); }
    }

    /// <summary>2026-12-03: quem está lendo o resumo naquele instante (a tela, o OneDrive, um antivírus) pode segurar o destino por
    /// milissegundos; a troca insiste por até um segundo, como a do <c>execucao.json</c> (antes a recusa virava "falhou" na análise).</summary>
    internal static void Trocar(string tmp, string destino)
    {
        for (var tentativa = 1; ; tentativa++)
        {
            try { File.Move(tmp, destino, true); return; }
            catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && tentativa < 200) { Thread.Sleep(5); }
        }
    }

    /// <summary>2026-12-03: o máximo de caracteres do detalhe de um evento no log (uma saída de comando ou um registro inteiro da análise
    /// passavam de megabytes por linha).</summary>
    internal const int LimiteDetalhe = 8 * 1024;
    /// <summary>2026-12-03: o tamanho máximo do <c>*.eventos.jsonl</c> (50 MB, como o <see cref="RegistroExecucao.LimiteArquivoBytes"/>).
    /// Passou disso, grava um aviso e só as etapas, a entrega e o fim continuam entrando.</summary>
    internal long LimiteLogBytes { get; set; } = 50L * 1024 * 1024;
    long bytesDoLog;
    bool logCheio;

    public void Registrar(string tipo, string titulo, string detalhe = "")
    {
        // Também chegam diagnósticos e retornos diretos que não passam por Linha.
        tipo = Limpar(tipo);
        titulo = Limpar(titulo);
        lock (trava)
        {
            var hora = DateTimeOffset.UtcNow;
            if (!logCheio || tipo is "etapa" or "entrega" or "fim")
            {
                var linha = JsonSerializer.Serialize(new EventoDoPlugin(hora, tipo, titulo, DetalheLimitado(Limpar(detalhe))), Json);
                var bytes = Encoding.UTF8.GetByteCount(linha) + 2;
                if (!logCheio && bytesDoLog + bytes > LimiteLogBytes)
                {
                    logCheio = true;
                    GravarEvento(JsonSerializer.Serialize(new EventoDoPlugin(hora, "aviso", "Log truncado",
                        $"O log atingiu o limite de {LimiteLogBytes:N0} bytes. Só as etapas, a entrega e o fim continuam registrados."), Json));
                }
                if (!logCheio || tipo is "etapa" or "entrega" or "fim")
                {
                    GravarEvento(linha);
                    bytesDoLog += bytes;
                }
            }
            if (tipo is "etapa" or "arquivo" or "entrega" or "turn.completed") avisar($"[{hora.LocalDateTime:HH:mm:ss}] {titulo}");
        }
    }

    /// <summary>O detalhe que cabe no log. Um evento em JSON (a linha da CLI) continua um JSON válido, com os textos longos encurtados, para o
    /// leitor do log ainda achar o comando e a saída; o resto é cortado no limite, com a contagem do que saiu.</summary>
    internal static string DetalheLimitado(string detalhe, int limite = LimiteDetalhe)
    {
        if (detalhe.Length <= limite) return detalhe;
        if (detalhe.StartsWith('{'))
        {
            try
            {
                foreach (var porTexto in new[] { limite / 2, limite / 8 })
                {
                    if (JsonNode.Parse(detalhe) is not JsonObject json) break;
                    EncurtarTextos(json, porTexto);
                    var curto = json.ToJsonString(Json);
                    if (curto.Length <= limite) return curto;
                }
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException) { }
        }
        return Cortar(detalhe, limite);
    }

    static string Cortar(string texto, int limite)
    {
        var fim = limite > 0 && char.IsHighSurrogate(texto[limite - 1]) ? limite - 1 : limite;
        return texto[..fim] + $" […cortado: {texto.Length - fim:N0} caracteres]";
    }

    static void EncurtarTextos(JsonNode? no, int limite)
    {
        if (no is JsonObject o)
            foreach (var (chave, valor) in o.ToList())
            {
                if (valor is JsonValue v && v.TryGetValue<string>(out var texto)) { if (texto.Length > limite) o[chave] = Cortar(texto, limite); }
                else EncurtarTextos(valor, limite);
            }
        else if (no is JsonArray a)
            for (var i = 0; i < a.Count; i++)
            {
                if (a[i] is JsonValue v && v.TryGetValue<string>(out var texto)) { if (texto.Length > limite) a[i] = Cortar(texto, limite); }
                else EncurtarTextos(a[i], limite);
            }
    }

    // O registro técnico fica em AppData. Mascara credenciais que um comando poderia imprimir.
    static readonly Regex Segredos = new("""(?i)(Bearer\s+)[\w.~/+=-]+|(\b(?:access_token|refresh_token|id_token|api[_-]?key|authorization|password)\b["']?\s*[:=]\s*["']?(?:(?:Bearer|Basic)\s+)?)[^\s,"'\\}]+|\b(?:sk-(?:proj-)?|gh[pousr]_)[A-Za-z0-9_-]{16,}""",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    static string Limpar(string texto) => Segredos.Replace(texto, "$1$2***");

    internal bool CotaConfirmada { get; private set; }
    internal bool HostCodexAusente { get; private set; }
    /// <summary>A sessão do coordenador que a tentativa atual abriu ou continuou (B2): o <c>session_id</c> do stream-json do Claude Code ou o
    /// <c>thread_id</c> do <c>thread.started</c> do Codex; null até a CLI informar.</summary>
    internal string? SessaoDaTentativa { get; private set; }
    /// <summary>O maior contexto (tokens de entrada, com o cache lido e gravado) que um turno da tentativa atual levou: é o que um
    /// <c>--resume</c> recarregaria. Lido do <c>usage</c> dos eventos (Claude: <c>assistant.message.usage</c> e <c>result.usage</c>; Codex:
    /// <c>turn.completed.usage</c>).</summary>
    internal long ContextoDaTentativa { get; private set; }
    readonly HashSet<long> passosMedidos = [];
    bool resultadoMedido;
    long raciocinio;
    (long? Entrada, long? Saida, long? Cache, int Turnos) anteriores;

    internal void IniciarTentativa()
    {
        CotaConfirmada = false;
        HostCodexAusente = false;
        SessaoDaTentativa = null;
        ContextoDaTentativa = 0;
        passosMedidos.Clear();
        resultadoMedido = false;
        raciocinio = 0;
        anteriores = (consumo.Entrada, consumo.Saida, consumo.Cache, consumo.TurnosMedidos);
    }

    internal void RegistrarPoliticaCodex(string rota, IReadOnlyList<string> argumentos)
    {
        if (!consumo.TemCotaCodex) return;
        // Somente as opções efetivamente passadas à CLI. Não inferir uso,
        // presença de ferramentas ou configuração de outras rotas.
        var apoios = argumentos.Where(a => a.EndsWith(".enabled=false", StringComparison.Ordinal) &&
                (a.StartsWith("plugins.", StringComparison.Ordinal) || a.StartsWith("mcp_servers.", StringComparison.Ordinal)))
            .Select(a => a[..^".enabled=false".Length]).Distinct().Order().ToList();
        var politica = $"Rota {rota} · desativados nos argumentos desta sessão · " +
            (apoios.Count > 0 ? string.Join(", ", apoios) : "nenhum apoio identificado");
        lock (trava)
            if (politicas.Add(politica)) Registrar("politica", "Política de ferramentas do Codex", politica);
    }

    void MedirCoordenador(string tipo, JsonObject evento)
    {
        var agy = consumo.ProvedorEfetivo == Provedor.Antigravity;
        var inicio = agy ? tipo == "init" ? evento["init"] as JsonObject : null
            : tipo == "system" && evento["subtype"]?.ToString() == "init" ? evento : null;
        if (inicio?["model"] is JsonValue modelo && modelo.TryGetValue<string>(out var nome) && !string.IsNullOrWhiteSpace(nome))
        {
            lock (trava) { consumo.ModeloCoordenador = nome; Salvar(); }
            return;
        }

        // Claude informa o acumulado em result. O agy envia também medições parciais por passo.
        var fim = tipo == "result";
        if (resultadoMedido || (!fim && (!agy || tipo != "step_update"))) return;
        var dados = agy ? evento[fim ? "result" : "step_update"] as JsonObject : evento;
        if (dados?["usage"] is not JsonObject uso || Inteiro(uso, "input_tokens") is not { } entrada ||
            Inteiro(uso, "output_tokens") is not { } saida) return;
        if (!fim && (dados["state"]?.ToString() != "DONE" || Inteiro(dados, "step_index") is not { } passo || !passosMedidos.Add(passo))) return;

        lock (trava)
        {
            // O resultado substitui só os passos desta tentativa. Repetir o resultado não duplica tokens.
            if (fim)
            {
                resultadoMedido = true;
                (consumo.Entrada, consumo.Saida, consumo.Cache, consumo.TurnosMedidos) = anteriores;
            }
            if (agy)
            {
                var pensar = Inteiro(uso, "thinking_tokens");
                if (!fim) raciocinio += pensar ?? 0;
                saida += pensar ?? (fim ? raciocinio : 0);
            }
            consumo.Entrada = (consumo.Entrada ?? 0) + entrada;
            consumo.Saida = (consumo.Saida ?? 0) + saida;
            var cache = Inteiro(uso, agy ? "cache_read_tokens" : "cache_read_input_tokens");
            consumo.Cache = consumo.TurnosMedidos == 0 ? cache : consumo.Cache + cache;
            if (!agy)
            {
                var gravado = Inteiro(uso, "cache_creation_input_tokens");
                consumo.CacheGravado = consumo.TurnosMedidos == 0 ? gravado : consumo.CacheGravado + gravado;
            }
            consumo.TurnosMedidos += fim ? Math.Max(1, passosMedidos.Count) : 1;
            Salvar();
        }
    }

    internal static long ContextoDoEvento(JsonObject? evento)
    {
        // "message" é texto nos eventos de erro do Codex ({"type":"error","message":"…"}): indexar um JsonValue lança InvalidOperationException.
        // 2026-12-11: no agy o uso vem em step_update.usage e result.usage, com o cache lido em cache_read_tokens.
        var uso = evento?["usage"] as JsonObject ?? (evento?["message"] as JsonObject)?["usage"] as JsonObject
            ?? (evento?["step_update"] as JsonObject)?["usage"] as JsonObject ?? (evento?["result"] as JsonObject)?["usage"] as JsonObject;
        if (uso is null) return 0;
        long Ler(string nome) => uso[nome] is JsonValue v && v.TryGetValue<long>(out var n) && n > 0 ? n : 0;
        return Ler("input_tokens") + Ler("cache_read_input_tokens") + Ler("cache_creation_input_tokens") + Ler("cache_read_tokens");
    }

    internal static string? SessaoDoEvento(JsonObject? evento) =>
        evento?["type"]?.ToString() == "thread.started" && evento["thread_id"] is JsonValue t && t.TryGetValue<string>(out var thread) ? thread
        : evento?["session_id"] is JsonValue s && s.TryGetValue<string>(out var sessao) ? sessao
        : evento?["event"]?.ToString() == "init" && evento["conversation_id"] is JsonValue c && c.TryGetValue<string>(out var conversa) ? conversa : null;

    internal static bool RecusaCota(JsonObject? evento)
    {
        if (evento?["type"]?.ToString() == "assistant" && evento["error"]?.ToString() == "rate_limit") return true;
        if (evento?["type"]?.ToString() == "rate_limit_event" && (evento["rate_limit_info"] as JsonObject)?["status"]?.ToString() == "rejected") return true;
        // 2026-12-11: o agy encerra o turno com result.status "ERROR" e o motivo em result.error.
        if (evento?["event"]?.ToString() == "result" && evento["result"] is JsonObject fim && fim["status"]?.ToString() == "ERROR")
            return fim["error"]?.ToString() is { } motivo && (motivo.Contains("quota", StringComparison.OrdinalIgnoreCase)
                || motivo.Contains("RESOURCE_EXHAUSTED", StringComparison.OrdinalIgnoreCase) || motivo.Contains("exhausted", StringComparison.OrdinalIgnoreCase));
        if (evento?["type"]?.ToString() is not ("turn.failed" or "error")) return false;
        var erro = evento["error"] as JsonObject ?? evento;
        var codigo = erro["code"]?.ToString() ?? erro["type"]?.ToString();
        if (codigo is "usage_limit_reached" or "insufficient_quota") return true;
        var mensagem = erro["message"]?.ToString() ?? "";
        return mensagem.Contains("usage_limit_reached", StringComparison.OrdinalIgnoreCase) ||
            mensagem.Contains("you've hit your usage limit", StringComparison.OrdinalIgnoreCase) ||
            mensagem.Contains("you have reached your usage limit", StringComparison.OrdinalIgnoreCase);
    }

    internal void IniciarFilaDireta()
    {
        lock (trava)
        {
            if (!consumo.TemCotaCodex) return;
            consumo.FilaDireta ??= new();
            Salvar();
        }
    }

    // O fluxo da fila recebe os eventos de cada processo, inclusive da capa.
    // A retomada reutiliza o UUID e pode informar o saldo acumulado. Registre
    // entrada, saída e cache do mesmo turno, enquanto o processo identifica a sessão.
    void ObservarFila(string tipo, string? id, JsonObject? evento)
    {
        if (tipo is not ("thread.started" or "turn.completed")) return;
        lock (trava)
        {
            if (consumo.FilaDireta is not { } fila) return;
            fila.LeituraAtual = false;
            fila.Geracao++;
            void Incompleta()
            {
                fila.Incompleta = true;
                Salvar();
            }
            if (Identidade(id) is not { } uuid ||
                evento?.ContainsKey("thread_id") == true && Identidade(evento["thread_id"]?.ToString()) != uuid)
            {
                Incompleta();
                return;
            }
            var chave = uuid.ToString("D");
            if (tipo == "thread.started")
            {
                if (Identidade(SessaoDoEvento(evento)) != uuid)
                {
                    Incompleta();
                    return;
                }
                if (!fila.Sessoes.TryGetValue(chave, out var inicio)) fila.Sessoes[chave] = inicio = new();
                inicio.Inicios++;
                // O selo deve voltar a parcial antes mesmo da resposta deste processo.
                Salvar();
                return;
            }
            if (!fila.Sessoes.TryGetValue(chave, out var sessao) ||
                TokensDaSessao.Ler(evento?["usage"] as JsonObject) is not { } saldo)
            {
                Incompleta();
                return;
            }
            sessao.Turnos++;
            if (saldo.Entrada < sessao.Entrada || saldo.Saida < sessao.Saida)
            {
                if (saldo.Entrada > sessao.Entrada || saldo.Saida > sessao.Saida) fila.Incompleta = true;
                return;
            }
            if (saldo.Entrada != sessao.Entrada || saldo.Saida != sessao.Saida || sessao.Cache is null)
                sessao.Cache = saldo.Cache;
            sessao.Entrada = saldo.Entrada;
            sessao.Saida = saldo.Saida;
            sessao.SaldoVinculado = true;
        }
    }

    public void Linha(string linha, bool erro) => Linha(linha, erro, null);

    internal void Linha(string linha, bool erro, string? sessaoDaFila, bool reservado = false, string trabalho = RoteiroCodex.Coordenador)
    {
        if (erro)
        {
            if (linha.Contains("failed to spawn code-mode host", StringComparison.OrdinalIgnoreCase)
                && linha.Contains("host executable was not found", StringComparison.OrdinalIgnoreCase))
                HostCodexAusente = true;
            Registrar("stderr", "Diagnóstico do agente", reservado ? "Conteúdo reservado." : linha);
            return;
        }
        JsonObject? obj;
        try { obj = JsonNode.Parse(linha) as JsonObject; }
        catch (JsonException) { obj = null; }
        var tipo = obj?["type"]?.ToString() ?? obj?["event"]?.ToString() ?? "stdout";
        if (consumo.TemCotaCodex && obj is not null && PlanoCodex.Ler(obj, reservado) is { } plano)
        {
            lock (trava)
            {
                for (int i = 0; i < plano.Passos.Length; i++)
                    plano.Passos[i] = plano.Passos[i] with { Texto = Limpar(plano.Passos[i].Texto) };
                consumo.Roteiro ??= new(new());
                if (consumo.Roteiro.Atualizar(trabalho, plano))
                {
                    var feitos = plano.Passos.Count(p => p.Estado == "completed");
                    Registrar("roteiro", $"{trabalho} · {feitos} de {plano.Passos.Length} passos", JsonSerializer.Serialize(plano));
                    Salvar();
                }
            }
            return;
        }
        if (sessaoDaFila is not null || consumo.FilaDireta is not null) ObservarFila(tipo, sessaoDaFila, obj);
        if (consumo.TemCotaCodex && tipo == "thread.started" && Identidade(SessaoDoEvento(obj)) is { } identificador)
            lock (trava) sessoesObservadas.Add(identificador);
        // 2026-12-11: o agy manda cada trecho de texto num step_update ACTIVE; o log fica só com os passos concluídos e o resultado.
        if (obj?["step_update"] is JsonObject passo && passo["state"]?.ToString() == "ACTIVE" && passo["tool_name"] is null) return;
        if (RecusaCota(obj)) CotaConfirmada = true;
        if (SessaoDoEvento(obj) is { Length: > 0 } sessao) SessaoDaTentativa = sessao;
        if (consumo.ProvedorEfetivo == Provedor.Claude && tipo is ("system" or "result") && SessaoDaTentativa is { } coordenador)
            lock (trava) (consumo.CoordenadoresClaude ??= []).Add(coordenador);
        if (ContextoDoEvento(obj) is var contexto && contexto > ContextoDaTentativa) ContextoDaTentativa = contexto;
        if (!consumo.TemCotaCodex && obj is not null) MedirCoordenador(tipo, obj);
        if (consumo.TemCotaCodex && tipo == "turn.completed" && obj?["usage"] is JsonObject uso &&
            Inteiro(uso,"input_tokens") is { } entrada && Inteiro(uso,"output_tokens") is { } saida)
        {
            lock (trava)
            {
                consumo.Entrada = (consumo.Entrada ?? 0) + entrada;
                consumo.Saida = (consumo.Saida ?? 0) + saida;
                var cache = Inteiro(uso,"cached_input_tokens");
                if (consumo.TurnosMedidos == 0) consumo.Cache = cache;
                else consumo.Cache += cache;
                consumo.TurnosMedidos++;
                Registrar(tipo, $"Turno concluído · {entrada:N0} tokens de entrada · {saida:N0} de saída",
                    reservado ? new JsonObject { ["type"]=tipo, ["usage"]=uso.DeepClone() }.ToJsonString() : linha);
                Salvar();
            }
            return;
        }
        if (reservado)
        {
            if (tipo=="thread.started" && sessaoDaFila is not null)
                Registrar(tipo,"Início da sessão reservada",new JsonObject { ["type"]=tipo,["thread_id"]=sessaoDaFila }.ToJsonString());
            else if (tipo is "error" or "turn.failed") Registrar(tipo,"Falha na sessão reservada.");
            return;
        }
        var item = obj?["item"] as JsonObject;
        if (item?["type"]?.ToString() is "mcp_tool_call" or "file_change")
        {
            using var evento = JsonDocument.Parse(linha);
            if (EventosCodex.Recibo(evento.RootElement) is { } recibo) Registrar(tipo, recibo.Titulo, recibo.Detalhe);
            return;
        }
        var passoAgy = obj?["step_update"] as JsonObject;
        var descricao = EventosCodex.Linha(linha) ?? item?["command"]?.ToString() ?? item?["tool"]?.ToString() ?? item?["type"]?.ToString()
            ?? ((passoAgy?["tool_info"] as JsonObject)?["parameters"] as JsonObject)?["CommandLine"]?.ToString() ?? passoAgy?["tool_name"]?.ToString() ?? passoAgy?["step_type"]?.ToString();
        Registrar(tipo, descricao is null ? tipo : $"{tipo} · {descricao[..Math.Min(240,descricao.Length)]}", linha);
    }

    static long? Inteiro(JsonObject obj,string nome) => obj[nome] is JsonValue v && v.TryGetValue<long>(out var n) && n >= 0 ? n : null;

    public void Arquivos(string pasta)
    {
        string[] arquivos;
        try { arquivos = Directory.GetFiles(pasta, "*.json"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Registrar("aviso", "Leitura dos arquivos da análise indisponível", ex.GetType().Name);
            return;
        }
        foreach (var nome in arquivos.Select(Path.GetFileName).OfType<string>())
        {
            if (!(nome.StartsWith("grupo-", StringComparison.OrdinalIgnoreCase) ||
                nome.ToLowerInvariant() is "grupos.json" or "entrada-editor.json" or "fontes-kit.json" or "consulta-qgis.json" or "matriz-evidencias.json" or "auditoria-final.json" or "conferencia.json")) continue;
            try
            {
                var info = new FileInfo(Path.Combine(pasta,nome));
                var versao = (info.LastWriteTimeUtc, info.Length);
                if (versoes.TryGetValue(nome, out var anterior) && versao == anterior) continue;
                using var fs = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var doc = JsonDocument.Parse(fs);
                Registrar("arquivo", "Registro da análise · " + nome, doc.RootElement.GetRawText());
                versoes[nome] = versao;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        }
    }

    public async Task MedirAsync(string exe, string pasta, Action<IDictionary<string,string?>> ambiente, string fase, CancellationToken ct, string rota = "openai")
    {
        if (!consumo.TemCotaCodex) return;
        try
        {
            var amostra = await AmostraDaConta.ConsultarAsync(exe,pasta,ambiente,ct,rota).ConfigureAwait(false);
            lock (trava)
            {
                if (fase == "inicial") consumo.Inicial = amostra;
                if (consumo.Ultima is { } anterior)
                    foreach (var j in anterior.Janelas)
                    {
                        var nova = amostra.Janelas.FirstOrDefault(n => n.Minutos == j.Minutos);
                        if (anterior.Conta != amostra.Conta || nova is null || nova.Reinicia != j.Reinicia || nova.Usada < j.Usada)
                            consumo.JanelasInterrompidas.Add(j.Minutos);
                    }
                consumo.Ultima = amostra;
                consumo.CotaFinal = fase == "final";
                consumo.FalhaCota = null;
                Registrar("cota", $"Cota da conta · leitura {fase}", JsonSerializer.Serialize(amostra,Json));
                Salvar();
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or InvalidOperationException or OperationCanceledException or System.ComponentModel.Win32Exception or UnauthorizedAccessException or FormatException)
        {
            if (ct.IsCancellationRequested) return;
            lock (trava)
            {
                consumo.FalhaCota = $"Leitura {fase} de cota indisponível.";
                Registrar("cota", consumo.FalhaCota, ex.GetType().Name);
                Salvar();
            }
        }
    }

    internal int IniciarLeituraDeSessoes()
    {
        lock (trava)
        {
            if (consumo.TemCotaCodex && sessoesObservadas.Count > 0 || consumo.ProvedorEfetivo == Provedor.Claude)
                consumo.TelemetriaParcial = true;
            if (consumo.FilaDireta is not { } fila) return -1;
            // Em caso de falha, o último retrato continua visível, fora da média.
            fila.LeituraAtual = false;
            return fila.Geracao;
        }
    }

    internal void RegistrarLeituraDeSessoes(JsonNode? resumo, int geracao)
    {
        var opcoes = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var primeira = resumo?["primeira"]?.Deserialize<LeituraDaSessao>(opcoes);
        var ultima = resumo?["ultima"]?.Deserialize<LeituraDaSessao>(opcoes);
        var pico = resumo?["pico"]?.Deserialize<LeituraDaSessao>(opcoes);
        var sessoes = resumo?["sessoes"] as JsonArray;
        lock (trava)
        {
            var lidas = (sessoes ?? []).OfType<JsonObject>().Select(s => Identidade(s["id"]?.ToString()))
                .OfType<Guid>().ToHashSet();
            consumo.TelemetriaParcial = resumo?["parcial"]?.GetValue<bool>() == true ||
                consumo.TemCotaCodex && !sessoesObservadas.IsSubsetOf(lidas);
            if (consumo.FilaDireta is { } fila)
            {
                fila.LeituraAtual = geracao == fila.Geracao && sessoes is { Count: > 0 };
                if (sessoes is not { Count: > 0 }) return;
            }
            consumo.Primeira5hSessao = primeira;
            consumo.Ultima5hSessao = ultima;
            consumo.Pico5hSessao = pico;
            consumo.SessoesTecnicas = sessoes;
            Salvar();
        }
    }

    public async Task MedirSessoesAsync(string node, string script, string pasta, Action<IDictionary<string,string?>> ambiente, CancellationToken ct)
    {
        var geracao = IniciarLeituraDeSessoes();
        if (!File.Exists(script)) return;
        try
        {
            var estado = Path.ChangeExtension(arquivoConsumo, ".sessoes.json");
            void AmbienteDoDiario(IDictionary<string,string?> variaveis)
            {
                ambiente(variaveis);
                if (!consumo.TemCotaCodex) return;
                // O início de um rollout pode ser anterior ao diário. Só os UUIDs observados
                // nesta tentativa autorizam incluir uma sessão antiga da mesma pasta.
                lock (trava)
                    variaveis["PMVNI_SESSOES_DA_TENTATIVA"] = JsonSerializer.Serialize(new {
                        direta = consumo.FilaDireta != null,
                        ids = consumo.FilaDireta?.Sessoes.Keys.ToArray() ?? sessoesObservadas.Select(id => id.ToString("D")).ToArray()
                    });
            }
            var resultado = await ExecucaoProcesso.RodarSeparadoAsync(node, [script, "diario", estado, consumo.Inicio.ToString("O")],
                pasta, AmbienteDoDiario, TimeSpan.FromSeconds(25), ct).ConfigureAwait(false);
            if (resultado.Codigo != 0)
            {
                Registrar("diagnostico", "Telemetria parcial das sessões", (resultado.Erro + "\n" + resultado.Saida).Trim());
                return;
            }
            RegistrarLeituraDeSessoes(JsonNode.Parse(resultado.Saida), geracao);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException or OperationCanceledException or System.ComponentModel.Win32Exception)
        { if (!ct.IsCancellationRequested) Registrar("diagnostico", "Telemetria parcial das sessões", e.Message); }
    }

    public async Task AcompanharAsync(string exe,string pasta,Action<IDictionary<string,string?>> ambiente,CancellationToken ct, string rota = "openai", Func<CancellationToken,Task>? medirSessoes = null, bool medirCotaCodex = true)
    {
        var proximaSessao = DateTimeOffset.UtcNow.AddSeconds(8);
        var proxima = DateTimeOffset.UtcNow.AddMinutes(1);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                Arquivos(pasta);
                if (medirSessoes is not null && DateTimeOffset.UtcNow >= proximaSessao)
                {
                    await medirSessoes(ct).ConfigureAwait(false);
                    proximaSessao = DateTimeOffset.UtcNow.AddSeconds(15);
                }
                if (medirCotaCodex && DateTimeOffset.UtcNow >= proxima)
                {
                    await MedirAsync(exe,pasta,ambiente,"intermediária",ct,rota).ConfigureAwait(false);
                    proxima = DateTimeOffset.UtcNow.AddMinutes(1);
                }
                await Task.Delay(2000,ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    internal static bool ConfirmarAbertura(string trabalho, EntregaDoDiario? entrega, string documento, string shaAberto)
    {
        if (entrega?.Tentativa is null || !entrega.Confere(documento, shaAberto) ||
            !Regex.IsMatch(entrega.Tentativa, @"\A[0-9]{8}T[0-9]{13}-[0-9a-f]{32}\z")) return false;
        var arquivo = Path.Combine(trabalho, Pasta, entrega.Tentativa + Sufixo);
        using var guarda = new Mutex(false, @"Local\PMVNI.Abertura." + entrega.Tentativa);
        try { if (!guarda.WaitOne(TimeSpan.FromSeconds(2))) return false; }
        catch (AbandonedMutexException) { }
        try
        {
            if (LerConsumo(arquivo) is not { } registro || registro.Entrega != entrega) return false;
            if (registro.Estado == "concluida") return true;
            if (registro.Estado != "aguardando_abertura") return false;
            var agora = DateTimeOffset.UtcNow;
            registro.Estado = "concluida";
            registro.Fim = agora;
            var tmp = arquivo + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, JsonSerializer.Serialize(registro, Json));
                Trocar(tmp, arquivo);
            }
            finally { File.Delete(tmp); }
            File.AppendAllText(LogDe(arquivo), JsonSerializer.Serialize(new EventoDoPlugin(agora, "fim", "Relatório aberto no Editor", documento), Json) + Environment.NewLine);
            return true;
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException) { return false; }
        finally { guarda.ReleaseMutex(); }
    }

    public EntregaDoDiario? Encerrar(string situacao, string? detalhe, string? documento = null, string? sha = null)
    {
        lock (trava)
        {
            consumo.Estado = situacao;
            consumo.Fim = situacao == "aguardando_abertura" ? null : DateTimeOffset.UtcNow;
            if (situacao == "aguardando_abertura" && documento != null && sha is { Length: 64 } && sha.All(char.IsAsciiHexDigit))
                consumo.Entrega = new(Path.GetFileName(arquivoConsumo)[..^Sufixo.Length], documento, sha);
            Registrar(situacao == "aguardando_abertura" ? "entrega" : "fim", situacao, detalhe ?? "");
            Salvar();
            return consumo.Entrega;
        }
    }
    public void Dispose()
    {
        try { eventos?.Dispose(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AvisarFalha(); }
    }
}
