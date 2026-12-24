using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Agentes;

namespace Pmvni.App;

/// <summary>Tarefa 21: a situação de um componente do kit no cartão "Plugins e ferramentas" (Ajustes › Kit PMVNI).</summary>
public enum SituacaoComponente { EmDia, AtualizacaoDisponivel, Ausente, ComErro, NaoVerificado }

/// <summary>De onde vem a versão instalada de um componente.</summary>
public enum OrigemComponente
{
    /// <summary>O plugin no cache do Codex (<c>plugins\cache\pmvni-kit\&lt;plugin&gt;\&lt;versão&gt;</c>).</summary>
    PluginNoCodex,
    /// <summary>O plugin no registro do Claude Code (<c>plugins\installed_plugins.json</c>).</summary>
    PluginNoClaude,
    Correio,
}

/// <summary>Um componente do kit no cartão. <paramref name="Parte"/>: a parte que o instalador do kit atualiza sozinha (null = só pelo "Atualizar todos").
/// <paramref name="Chave"/>: o nome do plugin.</summary>
public sealed record ComponenteDoKit(string Id, string Nome, string Ajuda, OrigemComponente Origem, string Chave, string? Parte);

/// <summary>Uma linha lida do cartão. <paramref name="SoPeloTodos"/>: o botão "Atualizar" desta linha roda o "Atualizar todos".</summary>
public sealed record LinhaComponente(ComponenteDoKit Componente, string? Instalada, string? Disponivel, SituacaoComponente Situacao, string Detalhe, bool SoPeloTodos)
{
    public string TextoSituacao => ComponentesDoKit.TextoSituacao(Situacao);
    public string TextoVersoes => ComponentesDoKit.TextoVersoes(this);
    public string TextoBotao => SoPeloTodos ? "Atualizar (kit completo)" : "Atualizar";
    /// <summary>A dica do botão: o que ele atualiza de fato.</summary>
    public string TextoDica => SoPeloTodos || Componente.Parte is null
        ? "Este componente só se atualiza junto com o kit: roda o Atualizar kit completo, fora do Editor."
        : "Atualiza " + ComponentesDoKit.NomeDaParte(Componente.Parte) + ", fora do Editor.";
}

/// <summary>Onde ler. <paramref name="PastaPmvni"/>: <c>Documentos\PMVNI</c> (o <c>estado.json</c> e o <c>instalacao.json</c> do instalador do kit);
/// <paramref name="PastaKitPadrao"/>: o kit dos Ajustes, quando o <c>pmvni-kit.json</c> não diz o <c>kit_root</c>. <paramref name="TarefaExiste"/>: confere se a
/// tarefa "PMVNI\Atualizar kit" existe (true/false; null = não deu para saber; ausente = não confere). <paramref name="TarefaAtiva"/>: se ela está
/// habilitada no Agendador (false = desativada; null = não se sabe).</summary>
public sealed record OrigensDoKit(string CodexHome, string? PastaClaude, string PastaPmvni, string PastaKitPadrao, Func<bool?>? TarefaExiste = null,
    Func<bool?>? TarefaAtiva = null);

/// <summary>O que o cartão mostra: as linhas, a fonte usada (null = não achada), o kit deste computador e a última execução do instalador do kit.</summary>
public sealed record LeituraDoKit(IReadOnlyList<LinhaComponente> Linhas, string? Fonte, bool FonteAcessivel, string KitLocal, string TextoTarefa)
{
    public string TextoFonte => Fonte is null ? "Fonte do kit não configurada neste computador (falta o pmvni-kit.json do instalador)."
        : FonteAcessivel ? "Versões disponíveis lidas de " + Fonte + "."
        : "Não foi possível verificar as versões disponíveis: a fonte do kit (" + Fonte + ") está fora do alcance agora (fora da rede da Prefeitura?).";
}

/// <summary>Tarefa 21: o cartão "Plugins e ferramentas" (Ajustes › Kit PMVNI), com uma linha por plugin da análise (<see cref="AnaliseChatGpt"/> e
/// <see cref="AnaliseClaude"/>). A leitura da fonte (<see cref="LerAsync"/>) e o início das atualizações (<see cref="IniciarAtualizacao"/>) são testáveis
/// sem WinUI: o lançador é injetado.
/// <para>O Editor exibe os eventos do instalador no próprio painel, sem abrir um console.</para></summary>
public static class ComponentesDoKit
{
    public const string InstaladorDoKit = "INSTALAR_KIT_PMVNI.exe";


    /// <summary>A espera máxima pela fonte do kit (pasta de rede fora do alcance não trava o cartão).</summary>
    public static readonly TimeSpan EsperaDaFonte = TimeSpan.FromSeconds(8);

    internal static ComponenteDoKit AnaliseChatGpt { get; } = new("analise-chatgpt", "Análise de projetos · ChatGPT",
        "O plugin analise-chatgpt confere as 28 seções em 15 grupos, consulta as fontes territoriais, audita as conclusões e gera o relatório editável (.rpmvni).", OrigemComponente.PluginNoCodex, "analise-chatgpt", "analise-chatgpt");
    // 2026-11-28: a página Kit PMVNI também mostra o plugin da rota Claude, instalado no Claude Code pelo modo plugins-claude do instalador do kit.
    internal static ComponenteDoKit AnaliseClaude { get; } = new("plugin-analise-claude", "Análise de projetos · Claude",
        "O plugin analise-claude faz a mesma análise no Claude Code, com a conta Claude: 28 seções em 15 grupos, auditoria e relatório editável (.rpmvni).", OrigemComponente.PluginNoClaude, "analise-claude", "analise-claude");
    // 2026-12-06: os plugins do Relatórios › Comparar projetos, instalados pelos mesmos modos do instalador do kit (plugins-chatgpt e plugins-claude).
    internal static ComponenteDoKit ComparativoChatGpt { get; } = new("comparativo-chatgpt", "Comparativo de projetos · ChatGPT",
        "O plugin comparativo-chatgpt compara dois projetos (desenho, textos e cotas), folha a folha, para o relatório comparativo do Editor.", OrigemComponente.PluginNoCodex, "comparativo-chatgpt", "comparativo-chatgpt");
    internal static ComponenteDoKit ComparativoClaude { get; } = new("plugin-comparativo-claude", "Comparativo de projetos · Claude",
        "O plugin comparativo-claude faz a mesma comparação no Claude Code, com a conta Claude.", OrigemComponente.PluginNoClaude, "comparativo-claude", "comparativo-claude");

    /// <summary>Os plugins do kit, cada um com a IA dona e se é da análise (false: do comparativo).</summary>
    internal static IReadOnlyList<(ComponenteDoKit Componente, Provedor Dono, bool Analise)> Plugins { get; } =
        [(AnaliseChatGpt, Provedor.ChatGpt, true), (AnaliseClaude, Provedor.Claude, true),
         (ComparativoChatGpt, Provedor.ChatGpt, false), (ComparativoClaude, Provedor.Claude, false)];

    // O cartão verifica o plugin. A instalação e o acesso ao aplicativo do provedor
    // são exigidos apenas quando a pessoa inicia a análise ou o comparativo.
    internal static string? ProblemaDoPlugin(Provedor dono, bool analise, Pecas pecas)
    {
        if (dono == Provedor.Claude && pecas.Claude is null || dono == Provedor.ChatGpt && pecas.Codex is null) return null;
        return analise ? OrquestradorAnalise.MotivoDoPlugin(dono, pecas)
            : OrquestradorComparativo.MotivoDoPlugin(dono, pecas);
    }

    // 2026-12-06: cada módulo do kit tem o próprio cartão e o próprio botão (Ajustes › Kit PMVNI).
    internal static ComponenteDoKit Modelos { get; } = new("modelos", "Modelos e legislação",
        "Modelos de despacho, normas, bases do município e geoprocessamento usados pela análise e pelos despachos.", OrigemComponente.Correio, "modelos", "modelos");
    internal static ComponenteDoKit Correio { get; } = new("correio", "E-mail",
        "Thunderbird incorporado ao Editor e os cartões de correio Fluent, que ligam mensagens, assinaturas e anexos aos processos.", OrigemComponente.Correio, "correio", "correio");
    internal static ComponenteDoKit Pdf { get; } = new("pdf", "PDF dos despachos",
        "Converte o despacho em PDF: pelo Microsoft Word quando o Office está instalado; senão, pelo LibreOffice.", OrigemComponente.Correio, "pdf", "pdf");
    internal static ComponenteDoKit Poppler { get; } = new("poppler", "Recorte das pranchas",
        "O Poppler recorta as páginas dos projetos em imagens para a análise ler as pranchas mais rápido.", OrigemComponente.Correio, "poppler", "poppler");

    /// <summary>Os modelos e a legislação: a data do índice do kit deste computador e a da fonte (<c>gerado_em</c> do <c>indice_do_kit.json</c>).</summary>
    internal static LinhaComponente LerModelos(string kitLocal, string? fonte, bool fonteAcessivel)
    {
        static DateTimeOffset? Data(string kit) => Texto(LerJson(Path.Combine(kit, "00 - INDICE DO KIT", "indice_do_kit.json")), "gerado_em") is { } g
            && DateTimeOffset.TryParse(g, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d) ? d : null;
        static string? Exibir(DateTimeOffset? data) => data?.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);
        var local = Data(kitLocal);
        var disponivel = fonteAcessivel && fonte is not null ? Data(fonte) : null;
        var situacao = local is null ? SituacaoComponente.Ausente : disponivel is null ? SituacaoComponente.NaoVerificado
            : local.Value >= disponivel.Value ? SituacaoComponente.EmDia : SituacaoComponente.AtualizacaoDisponivel;
        return new LinhaComponente(Modelos, Exibir(local), Exibir(disponivel), situacao, Modelos.Ajuda, false);
    }

    /// <summary>O e-mail num cartão só: o Thunderbird e a extensão Fluent vêm no mesmo pacote do kit e se atualizam juntos, pelo próprio Editor.</summary>
    internal static async Task<LinhaComponente> LerCorreioUnicoAsync(string raiz, string? fonte)
    {
        var (tb, fluent) = (await LerCorreioAsync(raiz, fonte)) switch { [var a, var b] => (a, b), _ => throw new InvalidOperationException() };
        static string? Junta(string? a, string? b) => a is null && b is null ? null : $"Thunderbird {a ?? "—"} · Fluent {b ?? "—"}";
        var situacao = tb.Situacao == SituacaoComponente.Ausente || fluent.Situacao == SituacaoComponente.Ausente ? SituacaoComponente.Ausente
            : tb.Situacao == SituacaoComponente.AtualizacaoDisponivel || fluent.Situacao == SituacaoComponente.AtualizacaoDisponivel ? SituacaoComponente.AtualizacaoDisponivel
            : tb.Situacao == SituacaoComponente.EmDia && fluent.Situacao == SituacaoComponente.EmDia ? SituacaoComponente.EmDia : SituacaoComponente.NaoVerificado;
        // A versão visível pode ser igual apesar de outra compilação, de um pacote
        // corrigido ou de o perfil exigir um Thunderbird posterior.
        if (situacao == SituacaoComponente.EmDia && fonte is not null)
        {
            try
            {
                var hash = await Task.Run(() => InstalacaoCorreio.HashDoPacote(fonte)).WaitAsync(EsperaDaFonte);
                if (hash is not null && !InstalacaoCorreio.EmDia(raiz, hash))
                    situacao = SituacaoComponente.AtualizacaoDisponivel;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or TimeoutException)
            {
                situacao = SituacaoComponente.NaoVerificado;
            }
        }
        return new LinhaComponente(Correio, Junta(tb.Instalada, fluent.Instalada), Junta(tb.Disponivel, fluent.Disponivel), situacao, Correio.Ajuda, false);
    }

    /// <summary>O gerador de PDF dos despachos deste computador: o Word (principal) ou o LibreOffice (reserva).</summary>
    internal static LinhaComponente LerPdf(string? soffice)
    {
        var word = new Pmvni.Revisao.ConversorWord();
        var lo = new Pmvni.Revisao.ConversorLibreOffice(Pmvni.Revisao.ConversorLibreOffice.Localizar(soffice));
        var em = word.Disponivel ? word.Versao + (lo.Disponivel ? " · reserva: " + (lo.Versao ?? "LibreOffice") : "")
            : lo.Disponivel ? lo.Versao ?? "LibreOffice" : null;
        return new LinhaComponente(Pdf, em, em, em is null ? SituacaoComponente.Ausente : SituacaoComponente.EmDia,
            em is null ? "Sem Word e sem LibreOffice: os despachos não podem ser gerados (o PDF é obrigatório). Instalar traz o LibreOffice." : Pdf.Ajuda, false);
    }

    /// <summary>O pdftoppm do Poppler que o instalador do kit põe em <c>%LOCALAPPDATA%\PMVNI\ferramentas\poppler</c>.</summary>
    internal static LinhaComponente LerPoppler(string dadosLocais)
    {
        var exe = Path.Combine(dadosLocais, "PMVNI", "ferramentas", "poppler", "Library", "bin", "pdftoppm.exe");
        string? versao = null;
        if (File.Exists(exe))
        {
            var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductVersion;
            versao = string.IsNullOrWhiteSpace(v) ? "instalado" : v.Trim();
        }
        return new LinhaComponente(Poppler, versao, versao, versao is null ? SituacaoComponente.Ausente : SituacaoComponente.EmDia,
            versao is null ? "Não instalado: a análise recorta as pranchas por outro meio, mais lento." : Poppler.Ajuda, false);
    }

    internal static async Task<LinhaComponente[]> LerCorreioAsync(string raiz, string? fonte)
    {
        var programa = new ComponenteDoKit("thunderbird", "E-mail · Thunderbird", "Aplicativo de correio incorporado ao Editor.", OrigemComponente.Correio, "thunderbird", null);
        var extensao = new ComponenteDoKit("cartoes-fluent", "E-mail · Cartões de correio Fluent", "Integra mensagens, assinaturas e anexos aos processos.", OrigemComponente.Correio, "cartoes-fluent", null);

        static string? VersaoPrograma(Stream? stream)
        {
            if (stream == null) return null;
            using var leitor = new StreamReader(stream);
            while (leitor.ReadLine() is string linha)
                if (linha.StartsWith("Version=", StringComparison.Ordinal)) return linha[8..].Trim();
            return null;
        }

        static string? VersaoExtensao(Stream stream)
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            using var manifesto = zip.GetEntry("manifest.json")?.Open();
            return manifesto == null ? null : JsonNode.Parse(manifesto)?["version"]?.GetValue<string>();
        }

        static (string?, string?) Disponiveis(string? fonte)
        {
            if (fonte == null) return default;
            var complemento = Path.Combine(fonte, "06 - COMPLEMENTOS", "Correio");
            if (!Directory.Exists(complemento)) complemento = Path.Combine(fonte, "Complementos", "Correio");
            using var pacote = ZipFile.OpenRead(Path.Combine(complemento, "Aplicativo.zip"));
            var tb = VersaoPrograma(pacote.GetEntry("Correio/application.ini")?.Open());
            var xpi = pacote.Entries.FirstOrDefault(e => e.FullName.StartsWith("Tema/cartoes-fluent-", StringComparison.OrdinalIgnoreCase) && e.Name.EndsWith(".xpi", StringComparison.OrdinalIgnoreCase));
            using var leitor = xpi?.Open();
            return (tb, leitor == null ? null : VersaoExtensao(leitor));
        }

        // InvalidOperationException: "version" do manifest.json que não é texto (GetValue<string>); ArgumentException: caminho inválido na fonte.
        static bool Falha(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or TimeoutException
            or InvalidOperationException or ArgumentException;
        string? tbLocal = null, xpiLocal = null;
        string? tbFonte = null, xpiFonte = null;
        var ini = Path.Combine(Path.GetDirectoryName(InstalacaoCorreio.Executavel(raiz))!, "application.ini");
        var xpi = Path.Combine(raiz, "Perfil", "extensions", "cartoes-fluent@local.invalid.xpi");
        try { tbLocal = await Task.Run(() => VersaoPrograma(File.OpenRead(ini))); } catch (Exception e) when (Falha(e)) { }
        try { xpiLocal = await Task.Run(() => { using var f = File.OpenRead(xpi); return VersaoExtensao(f); }); } catch (Exception e) when (Falha(e)) { }
        try { (tbFonte, xpiFonte) = await Task.Run(() => Disponiveis(fonte)).WaitAsync(EsperaDaFonte); } catch (Exception e) when (Falha(e)) { }
        return [new(programa, tbLocal, tbFonte, Comparar(tbLocal, tbFonte), programa.Ajuda, true),
                new(extensao, xpiLocal, xpiFonte, Comparar(xpiLocal, xpiFonte), extensao.Ajuda, true)];
    }

    /// <summary>O que a atualização de um plugin faz, para a dica e o resultado: "o plugin analise-chatgpt no Codex".</summary>
    public static string NomeDaParte(string parte) => parte switch
    {
        "analise-chatgpt" => "o plugin analise-chatgpt no Codex",
        "analise-claude" => "o plugin analise-claude no Claude Code",
        "comparativo-chatgpt" => "os plugins do Codex (analise-chatgpt e comparativo-chatgpt)",
        "comparativo-claude" => "os plugins do Claude Code (analise-claude e comparativo-claude)",
        "modelos" => "os modelos, a legislação e as bases do kit",
        "pdf" => "o gerador de PDF dos despachos",
        "poppler" => "o recorte das pranchas (Poppler)",
        "correio" => "o e-mail (Thunderbird e cartões Fluent)",
        _ => parte,
    };

    /// <summary>O resultado do instalador do kit (ou do <c>atualizar-kit.ps1</c>) pelo código de saída, na tabela comum (29/11/2026): 0 concluído,
    /// 1 falha, 2 uso incorreto, 3 cancelado, 4 adiado, 10 concluído com pendências, 41 sem fonte, 42 pacote inválido.</summary>
    public static string TextoDoCodigo(string codigo) => codigo.Trim() switch
    {
        "0" => "Atualização concluída.",
        "sem-confirmacao" => "O instalador fechou sem confirmar o término da atualização. Confira a última execução do instalador em Fontes e última execução.",
        "1" => "O instalador do kit falhou. Consulte a última execução do instalador.",
        "2" => "O instalador do kit recusou a chamada (uso incorreto). Atualize pelo INSTALAR_KIT_PMVNI.exe.",
        "3" => "A atualização foi cancelada.",
        "4" => "Atualização adiada. Há uma análise ou manutenção em andamento.",
        "10" => "Atualização concluída com pendências. Consulte a última execução do instalador.",
        "41" => "A fonte do kit está fora do alcance: o kit local continua em uso. A atualização pode ser repetida na rede da Prefeitura.",
        "42" => "O pacote do kit na fonte é inválido; nada foi trocado. Avise quem publica o kit.",
        var outro => $"O instalador terminou com código {outro}. Confira as pendências acima.",
    };

    public static string TextoSituacao(SituacaoComponente s) => s switch
    {
        SituacaoComponente.EmDia => "Em dia",
        SituacaoComponente.AtualizacaoDisponivel => "Atualização disponível",
        SituacaoComponente.Ausente => "Ausente",
        SituacaoComponente.ComErro => "Com erro",
        _ => "Não foi possível verificar",
    };

    public static string TextoVersoes(LinhaComponente l) =>
        "Instalada: " + (l.Instalada ?? "nenhuma") + " · disponível: " + (l.Disponivel ?? "não verificada");

    /// <summary>Instalada menor que a disponível → atualização disponível; igual (ou maior, no PC do kit mestre) → em dia; nenhuma instalada →
    /// ausente; disponível desconhecida (fonte fora do alcance) → não foi possível verificar. Versões que não são números comparam como texto.</summary>
    public static SituacaoComponente Comparar(string? instalada, string? disponivel, bool comErro = false)
    {
        if (comErro) return SituacaoComponente.ComErro;
        if (string.IsNullOrWhiteSpace(instalada)) return SituacaoComponente.Ausente;
        if (string.IsNullOrWhiteSpace(disponivel)) return SituacaoComponente.NaoVerificado;
        if (Version.TryParse(Numero(instalada), out var a) && Version.TryParse(Numero(disponivel), out var b))
            return a < b ? SituacaoComponente.AtualizacaoDisponivel : SituacaoComponente.EmDia;
        return string.Equals(instalada.Trim(), disponivel.Trim(), StringComparison.OrdinalIgnoreCase) ? SituacaoComponente.EmDia : SituacaoComponente.AtualizacaoDisponivel;
    }

    static string Numero(string v) => v.Trim().Split('-', '+')[0];

    /// <summary>A fonte do kit: no PC do kit mestre (<c>modo_kit</c> espelho ou local no <c>instalacao.json</c>), o próprio kit; nos outros, a
    /// <c>fonte</c> do <c>instalacao.json</c>. O arquivo do Codex pode estar desatualizado depois de uma mudança de pasta:
    /// só completa informações ausentes no registro do instalador da estação.</summary>
    public static (string? Fonte, string KitLocal) FonteDoKit(OrigensDoKit o)
    {
        var cfg = LerJson(Path.Combine(o.PastaPmvni, "instalacao.json"));
        var kit = LerJson(Path.Combine(o.CodexHome, "pmvni-kit.json"));
        var kitLocal = Texto(cfg, "kit_root") ?? Texto(kit, "kit_root") ?? o.PastaKitPadrao;
        var modo = Texto(cfg, "modo_kit");
        if (modo is "espelho" or "local") return (kitLocal, kitLocal);
        return (Texto(cfg, "fonte") ?? Texto(kit, "fonte"), kitLocal);
    }

    /// <summary>Lê a fonte do kit e a última execução do instalador (só leitura; nada falha: a fonte fora do alcance não é erro). As linhas dos plugins da
    /// análise são montadas pela página (<c>MainWindow.Ajustes</c>), com a versão instalada e a da fonte (<see cref="VersaoDoPlugin"/>).</summary>
    public static async Task<LeituraDoKit> LerAsync(OrigensDoKit o)
    {
        ArgumentNullException.ThrowIfNull(o);
        var (fonte, kitLocal) = FonteDoKit(o);
        var acessivel = false;
        if (fonte is not null)
        {
            try { acessivel = await Task.Run(() => Directory.Exists(fonte)).WaitAsync(EsperaDaFonte); }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException) { acessivel = false; }
        }
        bool? tarefaExiste = null, tarefaAtiva = null;
        if (o.TarefaExiste is { } conferir)
            try { tarefaExiste = await Task.Run(conferir).WaitAsync(EsperaDaFonte); } catch (TimeoutException) { }
        if (tarefaExiste == true && o.TarefaAtiva is { } ativa)
            try { tarefaAtiva = await Task.Run(ativa).WaitAsync(EsperaDaFonte); } catch (TimeoutException) { }
        var tarefa = await Task.Run(() => TextoDaTarefa(LerTexto(Path.Combine(o.PastaPmvni, "estado.json")), tarefaExiste, tarefaAtiva));
        return new LeituraDoKit([], fonte, fonte is not null && acessivel, kitLocal, tarefa);
    }

    /// <summary>"Última execução do instalador do kit: 21/11/2026 às 10:15 (atualizar) · concluída sem pendências", do <c>estado.json</c> que o
    /// <c>INSTALAR_KIT_PMVNI.exe</c> grava (também quando a tarefa "PMVNI\Atualizar kit" o roda sozinho).</summary>
    /// <paramref name="tarefaExiste"/>: true = a tarefa existe neste computador; false = não existe; null = não deu para conferir.
    /// <paramref name="tarefaAtiva"/>: false = a tarefa existe mas está desativada no Agendador. 2026-11-29: o cartão só diz que a tarefa mantém o kit
    /// atualizado quando ela está ativa e a última execução registrada no <c>estado.json</c> do kit terminou (concluída, com pendências ou adiada);
    /// o <c>estado.json</c> também pode dizer que a tarefa está desativada (<c>tarefa_ativa: false</c> ou <c>tarefa.ativa: false</c>).</summary>
    public static string TextoDaTarefa(string? estadoJson, bool? tarefaExiste, bool? tarefaAtiva = null)
    {
        JsonObject? e = null;
        try { e = estadoJson is null ? null : JsonNode.Parse(estadoJson) as JsonObject; }
        catch (JsonException) { }
        var desativada = tarefaAtiva == false || e?["tarefa_ativa"] is JsonValue ta && ta.TryGetValue<bool>(out var a1) && !a1
            || e?["tarefa"] is JsonObject tarefa && tarefa["ativa"] is JsonValue tb && tb.TryGetValue<bool>(out var a2) && !a2;
        var terminou = Texto(e, "situacao") is "CONCLUIDO" or "CONCLUIDO_COM_PENDENCIAS" or "ADIADO";
        var Rodape = tarefaExiste switch
        {
            true when desativada => " A tarefa \"PMVNI\\Atualizar kit\" existe, mas está desativada: o kit não se atualiza sozinho. Use Atualizar kit completo ou rode o INSTALAR_KIT_PMVNI.exe.",
            true when e is null => " A tarefa \"PMVNI\\Atualizar kit\" está configurada, mas ainda não registrou nenhuma execução: confira depois de conectar na rede.",
            true when !terminou => " A tarefa \"PMVNI\\Atualizar kit\" está configurada, mas a última execução não terminou bem: o kit pode estar desatualizado. Use Atualizar kit completo.",
            true => " A tarefa \"PMVNI\\Atualizar kit\" mantém o kit sempre atualizado: roda sozinha ao conectar na rede, a cada 15 minutos e ao entrar no Windows.",
            false => " A atualização automática não está configurada neste computador (não existe a tarefa \"PMVNI\\Atualizar kit\"): use Atualizar kit completo ou rode o INSTALAR_KIT_PMVNI.exe.",
            null => " Não foi possível conferir se a atualização automática (tarefa \"PMVNI\\Atualizar kit\") está configurada neste computador.",
        };
        if (e is null) return "O instalador do kit ainda não registrou nenhuma execução neste computador." + Rodape;
        var quando = Texto(e, "atualizado") is { } t && DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d)
            ? $"{d:dd/MM/yyyy} às {d:HH:mm}" : "data desconhecida";
        var modo = Texto(e, "modo");
        var resultado = Texto(e, "situacao") switch
        {
            "CONCLUIDO" => "concluída sem pendências",
            "CONCLUIDO_COM_PENDENCIAS" => "concluída com pendências",
            "FALHOU" => "falhou",
            "ADIADO" => "adiada: havia análise em andamento" + (Texto(e, "adiado_processo") is { } pr ? " em " + pr : "")
                + (Texto(e, "adiado_desde") is { } ds && DateTime.TryParse(ds, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var desde)
                    ? $", desde {desde:dd/MM/yyyy} às {desde:HH:mm}" : ""),
            "SEM_FONTE" => "a fonte do kit estava fora do alcance; nada mudou",
            "EM_ANDAMENTO" => "em andamento",
            "CANCELADO" => "cancelada",
            { } outra => outra.ToLowerInvariant(),
            null => "resultado desconhecido",
        };
        return "Última execução do instalador do kit: " + quando + (modo is null ? "" : " (" + modo + ")") + " · " + resultado + "." + Rodape;
    }

    /// <summary>O clique em Atualizar tudo abre o instalador WinUI. Só a atualização de
    /// um componente avulso roda em segundo plano com o progresso no cartão.</summary>
    public static string IniciarAtualizacao(string? parte, IReadOnlyList<string> analisesEmAndamento, string pastaScripts, string kitLocal,
        Action<System.Diagnostics.ProcessStartInfo> iniciar, string? eventos = null, string? pastaPmvni = null)
    {
        ArgumentNullException.ThrowIfNull(analisesEmAndamento);
        ArgumentNullException.ThrowIfNull(iniciar);
        if (analisesEmAndamento.Count > 0) return AtualizacaoKit.AvisoAnaliseEmAndamento(analisesEmAndamento);
        if (parte is null)
        {
            var exe = Path.Combine(kitLocal, InstaladorDoKit);
            if (!Path.IsPathFullyQualified(exe) || !File.Exists(exe))
                return "Não achei o instalador do kit em " + exe + ". Confira a pasta e o acesso à fonte do kit.";
            if (!File.Exists(Path.Combine(kitLocal, "00 - INDICE DO KIT", "instalador.ps1")))
                return "O instalador está incompleto em " + kitLocal + ". Falta o motor instalador.ps1.";
            var inicioKit = new System.Diagnostics.ProcessStartInfo(exe)
            {
                UseShellExecute = false, CreateNoWindow = false, WorkingDirectory = kitLocal,
                WindowStyle = System.Diagnostics.ProcessWindowStyle.Normal,
            };
            var cfg = pastaPmvni is null ? null : LerJson(Path.Combine(pastaPmvni, "instalacao.json"));
            var instalar = pastaPmvni is not null && (Texto(cfg, "kit_root") is null || Texto(cfg, "processos_root") is null);
            inicioKit.ArgumentList.Add(instalar ? "instalar" : "atualizar");
            // Apenas --eventos faz o instalador entrar no modo silencioso. O clique precisa de --janela.
            inicioKit.ArgumentList.Add("--janela");
            if (pastaPmvni is not null)
            {
                inicioKit.ArgumentList.Add("--pasta-local");
                inicioKit.ArgumentList.Add(pastaPmvni);
            }
            if (eventos is not null)
            {
                inicioKit.ArgumentList.Add("--eventos");
                inicioKit.ArgumentList.Add(eventos);
            }
            iniciar(inicioKit);
            return instalar ? "Conclua a configuração na janela do instalador." :
                "Acompanhe a atualização na janela do instalador. Feche-a ao terminar para o Editor conferir os componentes.";
        }
        var script = Path.Combine(pastaScripts, "atualizar-kit.ps1");
        if (!File.Exists(script)) return "O script de instalação dos plugins não foi extraído (" + script + "). Nada foi iniciado.";
        string[]? opcoes = parte switch
        {
            "analise-chatgpt" or "comparativo-chatgpt" => ["-SomentePlugin"],
            "analise-claude" or "comparativo-claude" => ["-SomentePlugin", "-Claude"],
            "modelos" or "poppler" or "pdf" => ["-Modulo", parte],
            _ => null,
        };
        if (opcoes is null) return "Este componente só se atualiza junto com o kit inteiro. Nada foi iniciado.";
        var inicio = Preparar(script, automatico: false);
        foreach (var opcao in opcoes) inicio.ArgumentList.Add(opcao);
        inicio.ArgumentList.Add("-KitLocal");
        inicio.ArgumentList.Add(kitLocal);
        if (eventos != null)
        {
            inicio.ArgumentList.Add("-Eventos");
            inicio.ArgumentList.Add(eventos);
        }
        if (pastaPmvni is not null)
        {
            inicio.ArgumentList.Add("-PastaPmvni");
            inicio.ArgumentList.Add(pastaPmvni);
        }
        iniciar(inicio);
        return "Atualização iniciada fora do Editor: " + NomeDaParte(parte) + ". O Editor confere os componentes ao terminar.";
    }

    /// <summary>30/11/2026: a verificação automática ao abrir o Editor. Devolve o programa a iniciar (o PowerShell do Windows rodando o
    /// <c>atualizar-kit.ps1 -Automatico</c>, que chama o motor <c>instalador.ps1 atualizar</c>: ele confere a fonte e só troca o kit e os plugins
    /// quando mudaram), sem janela nenhuma (<see cref="System.Diagnostics.ProcessStartInfo.CreateNoWindow"/>: o console oculto vale também para
    /// o instalador e para os programas que ele chama). Devolve null, com o motivo, quando não há o que iniciar: análise em andamento, kit ainda não
    /// instalado neste computador (sem o <c>instalacao.json</c>) ou script não extraído.</summary>
    public static System.Diagnostics.ProcessStartInfo? InicioAutomatico(IReadOnlyList<string> analisesEmAndamento, string pastaScripts, string kitLocal,
        string pastaPmvni, out string motivo)
    {
        ArgumentNullException.ThrowIfNull(analisesEmAndamento);
        if (analisesEmAndamento.Count > 0) { motivo = AtualizacaoKit.AvisoAnaliseEmAndamento(analisesEmAndamento); return null; }
        if (!File.Exists(Path.Combine(pastaPmvni, "instalacao.json")) && !File.Exists(Path.Combine(kitLocal, InstaladorDoKit))) { motivo = "O kit ainda não foi instalado neste computador."; return null; }
        var script = Path.Combine(pastaScripts, "atualizar-kit.ps1");
        if (!File.Exists(script)) { motivo = "O script de atualização do kit não foi extraído (" + script + ")."; return null; }
        var inicio = Preparar(script, automatico: true);
        foreach (var a in new[] { "-Automatico", "-KitLocal", kitLocal, "-PastaPmvni", pastaPmvni })
            inicio.ArgumentList.Add(a);
        motivo = "";
        return inicio;
    }

    static System.Diagnostics.ProcessStartInfo Preparar(string script, bool automatico)
    {
        var inicio = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(script)!,
        };
        if (automatico) inicio.ArgumentList.Add("-NonInteractive");
        foreach (var a in new[] { "-NoLogo", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script })
            inicio.ArgumentList.Add(a);
        return inicio;
    }

    /// <summary>O código de saída da verificação automática merece registro? 0 (concluído), 4 (adiado: análise em curso), 10 (com pendências; o
    /// cartão mostra) e 41 (fora da rede da Prefeitura) são o andamento normal; o resto vai para o registro de erros.</summary>
    public static bool CodigoAutomaticoNormal(int codigo) => codigo is 0 or 4 or 10 or 41;

    /// <summary>Prefira o instalador local (ele resolve as alternativas de rede). Uma estação sem cópia
    /// completa pode abrir o pacote da fonte configurada. A sondagem com prazo nunca inicia um processo:
    /// mesmo se o Windows responder tarde, há uma única abertura e só enquanto o pedido é válido.</summary>
    public static async Task<string> AtualizarAsync(LinhaComponente? linha, IReadOnlyList<string> analisesEmAndamento, string pastaScripts, string kitLocal,
        Action<System.Diagnostics.ProcessStartInfo> iniciar, string? eventos = null, string? pastaPmvni = null, string? fonte = null)
    {
        ArgumentNullException.ThrowIfNull(analisesEmAndamento);
        ArgumentNullException.ThrowIfNull(iniciar);
        if (analisesEmAndamento.Count > 0) return AtualizacaoKit.AvisoAnaliseEmAndamento(analisesEmAndamento);
        var parte = linha is null || linha.SoPeloTodos ? null : linha.Componente.Parte;
        var candidatos = new List<string> { kitLocal };
        if (parte is null && pastaPmvni is not null)
        {
            // O instalador em modo cópia usa Documentos\\PMVNI\\KIT mesmo após redirecionar Documentos.
            var cfg = await Task.Run(() => LerJson(Path.Combine(pastaPmvni, "instalacao.json"))).WaitAsync(EsperaDaFonte);
            if (Texto(cfg, "modo_kit") == "copia") candidatos.Insert(0, Path.Combine(pastaPmvni, "KIT"));
            else if (cfg is null) candidatos.Add(Path.Combine(pastaPmvni, "KIT"));
        }
        if (parte is null && !string.IsNullOrWhiteSpace(fonte)) candidatos.Add(fonte);
        var problemas = new List<string>();
        foreach (var pasta in candidatos.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            System.Diagnostics.ProcessStartInfo? inicio = null;
            string texto;
            try
            {
                texto = await Task.Run(() => IniciarAtualizacao(parte, analisesEmAndamento, pastaScripts, pasta,
                    p => inicio = p, eventos, pastaPmvni)).WaitAsync(EsperaDaFonte);
            }
            catch (TimeoutException) { problemas.Add("A pasta do kit (" + pasta + ") não respondeu a tempo."); continue; }
            if (inicio is null) { problemas.Add(texto); continue; }
            await Task.Run(() => iniciar(inicio));
            return texto;
        }
        return string.Join(Environment.NewLine, problemas.Distinct());
    }

    // O analise-claude e o comparativo-claude só têm o manifesto do Claude Code (.claude-plugin); os plugins do Codex têm o .codex-plugin.
    // Os do Antigravity (analise-antigravity e, desde 2026-12-21, comparativo-antigravity) trazem o plugin.json na raiz, como o agy lê.
    internal static string? VersaoDoPlugin(string kit, string plugin) =>
        Texto(LerJson(Path.Combine(kit, "01 - PLUGINS", "plugins", plugin, ".codex-plugin", "plugin.json")), "version")
        ?? Texto(LerJson(Path.Combine(kit, "01 - PLUGINS", "plugins", plugin, ".claude-plugin", "plugin.json")), "version")
        ?? (plugin is "analise-antigravity" or "comparativo-antigravity"
            ? Texto(LerJson(Path.Combine(kit, "01 - PLUGINS", "plugins", plugin, "plugin.json")), "version") : null);

    static string? LerTexto(string arquivo)
    {
        try { return File.Exists(arquivo) ? File.ReadAllText(arquivo) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    static JsonObject? LerJson(string arquivo)
    {
        try { return LerTexto(arquivo) is { } t ? JsonNode.Parse(t.TrimStart('﻿')) as JsonObject : null; }
        catch (JsonException) { return null; }
    }

    static string? Texto(JsonObject? o, string chave) =>
        o?[chave] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}

/// <summary>2026-12-06: o andamento do instalador do kit, lido do arquivo de eventos (<c>--eventos</c>: uma linha JSON por passo, etapa ou
/// mensagem). <see cref="Texto"/> é a frase do cartão: "Etapa 2 de 3 · Instalando no Codex · Codex/Work: concluído".</summary>
public sealed class AndamentoDoKit(string arquivo)
{
    long posicao;
    string? passo, etapa;

    public int? CodigoFinal { get; private set; }

    internal static string ConfirmarTermino(string arquivo)
    {
        var fim = new AndamentoDoKit(arquivo);
        fim.Ler();
        return fim.CodigoFinal?.ToString(CultureInfo.InvariantCulture) ?? "sem-confirmacao";
    }

    public string Texto => string.Join(" · ", new[] { passo, etapa }.Where(t => !string.IsNullOrWhiteSpace(t)));

    /// <summary>Lê o que chegou desde a última leitura; true se o texto mudou.</summary>
    public bool Ler()
    {
        string novo;
        try
        {
            using var f = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            // "Tentar novamente" na própria janela recria o arquivo de eventos.
            if (f.Length < posicao || CodigoFinal is not null && f.Length != posicao) posicao = 0;
            if (f.Length == posicao) return false;
            f.Seek(posicao, SeekOrigin.Begin);
            using var bytes = new MemoryStream();
            f.CopyTo(bytes);
            var lidos = bytes.GetBuffer().AsSpan(0, (int)bytes.Length);
            // Confirma só linhas inteiras: até um caractere UTF-8 pode estar dividido entre leituras.
            var fim = lidos.LastIndexOf((byte)'\n') + 1;
            if (fim == 0) return false;
            novo = System.Text.Encoding.UTF8.GetString(lidos[..fim]);
            posicao += fim;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        var antes = Texto;
        var codigoAnterior = CodigoFinal;
        foreach (var linha in novo.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            JsonObject? o;
            try { o = JsonNode.Parse(linha) as JsonObject; } catch (JsonException) { continue; }
            switch (o?["t"]?.ToString())
            {
                case "inicio":
                    CodigoFinal = null;
                    passo = etapa = null;
                    break;
                case "fim":
                    if (o["codigo"] is JsonValue v && int.TryParse(v.ToString(), out var codigo)) CodigoFinal = codigo;
                    break;
                case "passo":
                    if (!int.TryParse(o["n"]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var numero) || numero <= 0) continue;
                    int.TryParse(o["total"]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var total);
                    passo = $"Etapa {numero} de {Math.Max(total, numero)} · {o["titulo"]}";
                    etapa = null;
                    break;
                case "etapa":
                    var s = o["situacao"]?.ToString() switch { "OK" => "concluído", "FALHOU" => "falhou", "PENDENTE" => "pendente", "EM_ANDAMENTO" => "em andamento", "PULADO" => "pulado", var x => x?.ToLowerInvariant() };
                    etapa = o["nome"] + ": " + s;
                    break;
            }
        }
        return Texto != antes || CodigoFinal != codigoAnterior;
    }
}
