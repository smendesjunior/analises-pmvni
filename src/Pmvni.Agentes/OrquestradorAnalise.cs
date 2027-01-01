using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Revisao;

namespace Pmvni.Agentes;

/// <summary>Tudo o que uma execução precisa: o provedor, o processo, as peças achadas, o modo de acesso, a pasta de dados do app, o texto
/// digitado, os anexos já arquivados e o registro criado no clique.</summary>
public sealed record PedidoExecucao(Provedor Provedor, Processo Processo, Pecas Pecas, ModoAcesso Modo, string RaizDados, string? Texto,
    IReadOnlyList<ArquivoArquivado> Anexos, RegistroExecucao Registro)
{
    /// <summary>ChatGPT, modo conta: a rota escolhida em Ajustes (<c>herdar</c>, <c>openai</c> ou <c>codex-lb</c>), resolvida antes da partida por
    /// <see cref="Agentes.RotaCodex.Resolver"/>.</summary>
    public string? RotaCodex { get; init; }
    public string? PastaQgis { get; init; }
    public string? NomeProfissional { get; init; }
    public string? CargoProfissional { get; init; }
    public string? PastaKit { get; init; }
    /// <summary>O kit que a sessão da IA usa (contrato C5): o dos Ajustes, já resolvido (escolhido ou o padrão). Vai em
    /// <see cref="AmbienteFilho.VariavelKit"/>. null = <see cref="PastaKit"/>.</summary>
    public string? PastaKitSessao { get; init; }

    /// <summary>Continua a execução gravada no mesmo registro (o mesmo plugin) em vez de começar do zero.</summary>
    public bool Retomar { get; init; }

    /// <summary>2026-11-29: roda só a auditoria final da execução já gravada (relatório inteiro ou alguns itens), sem refazer os grupos.
    /// <see cref="Provedor"/> é o da reauditoria (a CLI do coordenador), que pode ser outro que o da análise original.</summary>
    public PedidoReauditoria? Reauditoria { get; init; }
}

/// <summary>Uma linha de andamento para a tela e/ou a situação mais recente da execução.</summary>
public sealed record ProgressoAnalise(string? Linha, SituacaoKit? Situacao);

/// <summary><c>Situacao</c>: <c>concluida</c> | <c>falhou</c> | <c>cancelada</c> | <c>sem_resultado</c> | <c>interrompida</c>. Registros antigos podem
/// trazer outras situações (por exemplo <c>acompanhamento_interrompido</c> ou <c>cota_esgotada</c>); elas só são lidas.</summary>
public sealed record FimAnalise(string Situacao, string? Documento, string? Pdf, string? Mensagem, int? Codigo)
{
    internal string? AvisoCobertura { get; init; }
    internal string? ShaEntrega { get; init; }
    internal EntregaDoDiario? Entrega { get; init; }
    internal string? AvisoDiario { get; init; }
}

/// <summary>O intermediário (desenho §12.1): roda o plugin de análise do kit instalado neste computador (analise-chatgpt no Codex, analise-claude no
/// Claude Code ou analise-antigravity no Antigravity CLI), acompanha, guarda o registro e localiza o relatório que o plugin entrega. Não analisa nem interpreta o relatório.</summary>
public sealed partial class OrquestradorAnalise
{
    /// <summary>O argumento com que o controlador do fluxo antigo chamava o editor para salvar a retomada local. O fluxo saiu; o editor só reconhece o
    /// argumento para sair com o código 2, sem abrir a janela.</summary>
    internal const string ComandoCheckpoint = "--salvar-retomada-local";

    /// <summary>Só testes e roteiro (<c>AGENTE_FALSO_CENARIO</c>): variáveis a mais no ambiente do filho, postas ANTES de tirar as chaves herdadas.</summary>
    public IReadOnlyDictionary<string, string>? AmbienteExtra { get; init; }

    /// <summary>A trava "análise em curso" do kit (<see cref="TravaDoKit"/>); null = <see cref="TravaDoKit.CaminhoPadrao"/>. Os testes usam uma
    /// pasta própria.</summary>
    public string? CaminhoTravaDoKit { get; init; }

    /// <summary>O job em que o Codex entra (encerrado quando o editor termina, até numa queda). Padrão: o do editor; sem job (Windows recusou), segue sem.</summary>
    public TarefaDoEditor? TarefaCodex { get; init; } = TarefaPadrao();

    static TarefaDoEditor? TarefaPadrao()
    {
        try { return TarefaDoEditor.Padrao; }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    // ------------------------------------------------------------------ comum

    static FimAnalise Falha(string mensagem, int? codigo = null) => new("falhou", null, null, mensagem, codigo);

    /// <summary>A recusa de retomar uma execução gravada pelo fluxo antigo de análise (o plugin "analise" do kit anterior, sem um plugin atual no
    /// <c>execucao.json</c>). O registro não é alterado: continua no histórico e, se tiver relatório, ele abre.</summary>
    public const string RetomadaDoFluxoAntigo = "Esta execução pertence a um fluxo aposentado. O registro continua no histórico. Para analisar as peças atuais, abra Novo relatório.";

    /// <param name="travaPega">A trava do processo que quem chama já pegou (a página pega antes de copiar os anexos e a entrega aqui, sem soltar no meio);
    /// passa a ser deste método, que a solta no fim. null = o método pega a sua.</param>
    public async Task<FimAnalise> ExecutarAsync(PedidoExecucao pe, IProgress<ProgressoAnalise> progresso, CancellationToken ct, TravaExecucao? travaPega = null)
    {
        if (pe.Retomar && ProvedorDoRegistro(pe.Registro.Pasta) is null)
        {
            // Retomar um registro do fluxo antigo: nada roda e nada é gravado nele.
            travaPega?.Dispose();
            return Falha(RetomadaDoFluxoAntigo);
        }
        if (pe.Provedor is not (Provedor.ChatGpt or Provedor.Claude or Provedor.Antigravity))
        {
            travaPega?.Dispose();
            return Falha("Escolha o plugin ChatGPT, Claude ou Antigravity para iniciar uma análise.");
        }
        pe = pe with { Modo = ModoAcesso.Conta };
        if (pe.Reauditoria is { } nova && !nova.Iniciar())
        {
            travaPega?.Dispose();
            return Falha("Esta tentativa de reauditoria já foi iniciada.");
        }
        if (MotivoDoPlugin(pe.Provedor, pe.Pecas) is { } motivo)
        {
            travaPega?.Dispose();
            var impedimento = Falha(motivo);
            Encerrar(pe, impedimento, DateTimeOffset.UtcNow);
            return impedimento;
        }

        using var trava = travaPega ?? TravaExecucao.Tentar(pe.Processo.Pasta, pe.Provedor);
        if (trava is null)
        {
            var recusa = Falha("Já há uma análise em andamento neste processo.");
            Encerrar(pe, recusa, DateTimeOffset.UtcNow);
            return recusa;
        }

        var inicio = DateTimeOffset.UtcNow;
        FimAnalise fim;
        // C4: o instalador do kit não troca os plugins enquanto esta trava existir; ela sai em qualquer fim (using).
        try
        {
            ct.ThrowIfCancellationRequested();
            using var travaDoKit = TravaDoKit.Pegar(CaminhoTravaDoKit, out var impedimento);
            fim = travaDoKit is null ? Falha(impedimento!) :
                await Task.Run(() => ExecutarAnaliseChatGptAsync(pe, inicio, progresso, ct), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            fim = new FimAnalise("cancelada", null, null, "A análise foi cancelada.", null);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or JsonException or InvalidDataException or KeyNotFoundException or PacoteInvalidoException)
        {
            Registrar(e);
            // 2026-12-03: cancelada, a falha que o cancelamento provocou não vira "falhou".
            fim = ct.IsCancellationRequested ? new FimAnalise("cancelada", null, null, "A análise foi cancelada.", null)
                : Falha("A análise não pôde ser executada: " + e.Message.TrimEnd('.') + ". Veja o registro: " + pe.Registro.Pasta + ".");
        }
        catch (Exception e) when (ct.IsCancellationRequested && e is not (OutOfMemoryException or AccessViolationException or StackOverflowException))
        {
            // 2026-12-03: ao cancelar, um erro fora da lista acima saía sem gravar o fim e o registro ficava em "em_andamento".
            Registrar(e);
            fim = new FimAnalise("cancelada", null, null, "A análise foi cancelada.", null);
        }
        catch (Exception e)
        {
            // Erro inesperado: o registro recebe o fim antes de o erro subir para quem chamou.
            Encerrar(pe, Falha("A análise não pôde ser executada: " + e.Message.TrimEnd('.') + "."), inicio);
            throw;
        }
        Encerrar(pe, fim, inicio);
        return fim;
    }

    static string Usuario()
    {
        try { return Environment.UserName; }
        catch (InvalidOperationException) { return ""; }
    }

    static string VersaoEditor() =>
        Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? typeof(OrquestradorAnalise).Assembly.GetName().Version?.ToString() ?? "";

    internal static void Iniciou(PedidoExecucao pe, DateTimeOffset inicio, string programa, IReadOnlyList<string> linha,
        string skill, bool tinhaCopia)
    {
        // 2026-11-30: a reauditoria registra só a própria entrada em reauditorias[]; a situação, o provedor e o início da análise ficam como estavam
        // (antes ela virava "em_andamento"/"falhou" e a reabertura do Editor retomava a análise inteira).
        if (pe.Reauditoria is not null) return;
        var instalada = string.Equals(skill, pe.Pecas.SkillDoPlugin(pe.Provedor), StringComparison.OrdinalIgnoreCase);
        var versao = Localizacao.VersaoDaSkill(skill, pe.Provedor) ?? (tinhaCopia ? null : pe.Pecas.VersaoDoPluginAtual(pe.Provedor));
        pe.Registro.Atualizar(o =>
        {
            var efetiva = versao ?? o["versao_do_plugin"]?.ToString() ?? "não encontrada";
            o["provedor_origem"] ??= o["provedor"]?.DeepClone() ?? JsonValue.Create(Provedores.Sufixo(pe.Provedor));
            o["provedor"] = Provedores.Sufixo(pe.Provedor);
            o["modo"] = pe.Modo == ModoAcesso.Chave ? "chave" : "conta";    // nunca a chave
            o["programa"] = programa;
            var comando = new JsonArray(linha.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray());
            if (pe.Retomar && o["inicio"] is not null)
            {
                var retomadas = o["retomadas"] as JsonArray;
                if (retomadas is null) o["retomadas"] = retomadas = new JsonArray();
                retomadas.Add(new JsonObject { ["inicio"] = inicio.ToString("o", CultureInfo.InvariantCulture),
                    ["pausa_desde"] = o["fim"]?.DeepClone(),
                    ["versao_do_plugin"] = efetiva,
                    ["origem_do_plugin"] = instalada ? "instalado" : tinhaCopia ? "copia_preservada" : "copia_recriada",
                    ["provedor"] = Provedores.Sufixo(pe.Provedor), ["modo"] = o["modo"]?.DeepClone(), ["linha_de_comando"] = comando.DeepClone() });
            }
            o["linha_de_comando"] ??= comando;
            o["processo"] = pe.Processo.Pasta;
            o["inicio"] ??= inicio.ToString("o", CultureInfo.InvariantCulture);
            o["usuario"] = Usuario();
            o["versao_do_editor"] = VersaoEditor();
            // A execução conserva a versão inicial. Cada retomada informa sua própria origem e versão.
            o["plugin"] = NomeDoPlugin(pe.Provedor);
            o["versao_do_plugin"] ??= efetiva;
            if (pe.Provedor == Provedor.Claude) o["autenticacao"] = "conta_claude";    // nunca a chave
            if (pe.Provedor == Provedor.Antigravity) o["autenticacao"] = "conta_google";    // login do agy pelo navegador
            o["situacao"] = "em_andamento";
        });
    }

    /// <summary>Grava o fim no execucao.json (a chave não entra) e esvazia o que estava na memória do registro.</summary>
    static void Encerrar(PedidoExecucao pe, FimAnalise fim, DateTimeOffset inicio)
    {
        try
        {
            pe.Registro.Descarregar();      // não lança; o que não pôde ser gravado vira o aviso abaixo
            var aviso = pe.Registro.Aviso;
            pe.Registro.Atualizar(o =>
            {
                if (aviso is not null) o["aviso_registro"] = aviso;
                if (fim.AvisoDiario != null) o["aviso_diario"] = fim.AvisoDiario;
                if (pe.Reauditoria is { } r)
                {
                    // 2026-12-03: só a entrada desta execução é encerrada. Se ela parou antes de se registrar (plugin ausente, trava, pasta
                    // sem os registros, perfil inválido), ganha uma entrada própria; antes o fim caía na reauditoria anterior.
                    var agora = DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                    var entrada = EntradaDaReauditoria(o, r);
                    if (entrada is null)
                    {
                        if (o["reauditorias"] is not JsonArray lista) o["reauditorias"] = lista = new JsonArray();
                        lista.Add(entrada = new JsonObject
                        {
                            ["inicio"] = inicio.ToString("o", CultureInfo.InvariantCulture),
                            ["etapa"] = "auditoria",
                            ["provedor"] = Provedores.Sufixo(pe.Provedor),
                            ["modelo"] = r.Perfil.Modelo,
                            ["esforco"] = r.Perfil.Esforco,
                            ["itens"] = new JsonArray(r.Itens.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray()),
                            ["relatorio_original"] = r.RelatorioOriginal,
                        });
                    }
                    entrada["situacao"] = fim.Situacao;
                    entrada["mensagem"] = fim.Mensagem;
                    entrada["fim"] ??= agora;
                    return;
                }
                o["provedor"] ??= Provedores.Sufixo(pe.Provedor);
                o["modo"] ??= pe.Modo == ModoAcesso.Chave ? "chave" : "conta";
                o["inicio"] ??= inicio.ToString("o", CultureInfo.InvariantCulture);
                o["fim"] = fim.Situacao == "aguardando_abertura" ? null : DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                o["situacao"] = fim.Situacao;
                o["codigo"] = fim.Codigo;
                o["mensagem"] = fim.Mensagem;
                // 2026-11-30: a reauditoria não troca o relatório da análise (o pacote dela é aplicado ao relatório aberto).
                if (pe.Reauditoria is null)
                {
                    o["document"] = fim.Documento;
                    if (fim.Entrega is { } entrega)
                    {
                        o["diario_entrega"] = entrega.Tentativa;
                        o["sha256_entrega"] = entrega.Sha256;
                    }
                    o["pdf"] = fim.Pdf;
                }
            });
            pe.Registro.Descarregar();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* o registro não pode derrubar o resultado */ }
    }

    /// <summary>A entrada que esta execução criou em <c>reauditorias[]</c> (achada pelo identificador gravado em
    /// <see cref="PedidoReauditoria.EntradaNoRegistro"/>); null enquanto ela não foi criada.</summary>
    static JsonObject? EntradaDaReauditoria(JsonObject registro, PedidoReauditoria r) =>
        r.EntradaNoRegistro is { } marca && registro["reauditorias"] is JsonArray lista
            ? lista.OfType<JsonObject>().LastOrDefault(x => x["tentativa"]?.ToString() == marca) : null;

    static void Registrar(Exception e)
    {
        try { MensagensDeErro.Registrar?.Invoke(e); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }

    static void Anunciar(IProgress<ProgressoAnalise> progresso, ProgressoAnalise p)
    {
        try { progresso.Report(p); }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { /* a tela já foi embora */ }
    }

    /// <summary>A situação que a tela mostra para a rota ChatGPT, no mesmo formato da que o análise pro informa.</summary>
    static SituacaoKit SituacaoDoControlador(string codigo, string rotulo, string? etapa) => new(codigo, rotulo, etapa, null, null, null, null, Array.Empty<string>());

    /// <summary>As peças originais do processo para o <c>--inputs</c>: os anexos desta análise (já copiados no processo) e os arquivos de PROJETO e DOCUMENTOS,
    /// sem repetir e sem nada das pastas de controle (<c>.pmvni-ai</c>). A escolha das peças vigentes é do kit (por regra; o empate vem como decisão).</summary>
    internal static IReadOnlyList<string> EntradasDoProcesso(PedidoExecucao pe, CancellationToken ct, List<AvisoDescoberta> avisos)
    {
        var raiz = Path.GetFullPath(pe.Processo.Pasta).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var lista = new List<string>();
        var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pastaAnexos = RaizDosAnexos(pe);
        void Por(string caminho, string permitida)
        {
            try
            {
                var f = Path.GetFullPath(caminho);
                if (!f.StartsWith(permitida, StringComparison.OrdinalIgnoreCase) || f[permitida.Length..].Split(Path.DirectorySeparatorChar).Contains(".pmvni-ai", StringComparer.OrdinalIgnoreCase)) return;
                if (vistos.Add(f) && !ArquivoTransitorio(f, File.GetAttributes(f))) lista.Add(f);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
            { avisos.Add(AvisoDescoberta.DaFalha(caminho, e)); }
        }
        var prefixoAnexos = Path.TrimEndingDirectorySeparator(pastaAnexos) + Path.DirectorySeparatorChar;
        foreach (var a in pe.Anexos)
        {
            ct.ThrowIfCancellationRequested();
            Por(Path.Combine(pastaAnexos, a.Relativo), prefixoAnexos);
        }
        var atendidas = Processos.CategoriasAtendidas(pe.Anexos);
        foreach (var a in Processos.PecasParaAnalise(pe.Processo, atendidas, ct, avisos.Add)) Por(a.Caminho, raiz);
        return lista;
    }

    static readonly string[] NomesDoSistema = ["desktop.ini", "thumbs.db", "ehthumbs.db", ".ds_store", "icon\r"];
    static readonly string[] ExtensoesTransitorias = [".tmp", ".temp", ".crdownload", ".partial", ".part", ".download", ".swp", ".swo", ".lock", ".~tmp"];

    /// <summary>Arquivo que não é peça do processo e pode sumir ou mudar sozinho (o kit grava o sha256 de cada entrada e recusa a etapa se mudou): oculto ou de
    /// sistema, trava do Office (<c>~$…</c>) e do LibreOffice (<c>.~lock.…#</c>), <c>desktop.ini</c>/<c>Thumbs.db</c>, temporários e downloads pela metade.</summary>
    internal static bool ArquivoTransitorio(string caminho, FileAttributes? atributos = null)
    {
        var nome = Path.GetFileName(caminho);
        if (nome.Length == 0 || nome.StartsWith("~$", StringComparison.Ordinal) || nome.StartsWith(".~lock.", StringComparison.OrdinalIgnoreCase)
            || (nome.StartsWith('~') && nome.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            || NomesDoSistema.Contains(nome.ToLowerInvariant()) || ExtensoesTransitorias.Contains(Path.GetExtension(nome).ToLowerInvariant()))
            return true;
        try { return ((atributos ?? File.GetAttributes(caminho)) & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.Temporary)) != 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return true; }
    }
}
