using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Revisao;

namespace Pmvni.Agentes;

/// <summary>Uma análise do histórico. <paramref name="Provedor"/> null: análise antiga da rota Google/Gemini, que saiu do editor
/// (<see cref="Legada"/>); ela continua na lista com o rótulo <see cref="Provedores.NomeGeminiAntigo"/>, mas não roda nem é retomada.</summary>
public sealed record AnaliseHistorica(Processo Processo, string Registro, Provedor? Provedor, string Situacao,
    string? Pacote, string? Documento, string? Pdf, string? Sessao, string? Usuario, DateTime Alterada)
{
    public bool Legada => Provedor is null;

    // Uma saída inesperada pode deixar o estado inicial no registro. Só a retomada
    // guardada nesta estação, sem execução viva, permite tratar esse caso como interrupção.
    bool ParadaSemRelatorio(bool retomadaSalva) => Pacote is null && Documento is null && Pdf is null && !Legada
        && (Situacao is "interrompida" or "pausada" or "cancelada" or "cota_esgotada" or "falhou" or "sem_resultado"
            || (retomadaSalva && Situacao == "em_andamento"));

    internal bool PodeDescartar(bool retomadaSalva = false) => ParadaSemRelatorio(retomadaSalva) && OrquestradorAnalise.ProvedorDoRegistro(Registro) == Provedor
        && !TravaExecucao.EmAndamento(Processo.Pasta);

    /// <summary>Reconfere a escolha sob a mesma trava usada na retomada. Só muda a situação da análise, mantendo o registro e os arquivos.</summary>
    internal bool TentarDescartar(bool retomadaSalva = false)
    {
        if (!ParadaSemRelatorio(retomadaSalva) || Provedor is not { } provedor) return false;
        using var trava = TravaExecucao.Tentar(Processo.Pasta, provedor);
        if (trava is null || Ler(Processo, ControlesDoProcesso.RegistroAtual(Processo.Pasta, Registro)) != this ||
            OrquestradorAnalise.ProvedorDoRegistro(Registro) != provedor) return false;
        using var historico = RegistroExecucao.Abrir(Registro, Processo.Pasta);
        historico.Atualizar(o => o["situacao"] = "descartada");
        return true;
    }

    public string NomeDoProvedor => Provedor is { } p ? Provedores.Nome(p) : Provedores.NomeGeminiAntigo;

    public string Identificacao => $"{Processo.Protocolo ?? Processo.NomePasta} · {NomeDoProvedor} · {Situacao.Replace('_', ' ')} · {Alterada.ToLocalTime():dd/MM/yyyy HH:mm}";

    public static IReadOnlyList<AnaliseHistorica> Listar(string raiz)
    {
        var itens = new List<AnaliseHistorica>();
        foreach (var processo in Processos.Listar(raiz, CancellationToken.None).Itens)
        {
            try
            {
                foreach (var registro in ControlesDoProcesso.Registros(processo.Pasta))
                    if (Ler(processo, registro) is { } item) itens.Add(item);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return itens.OrderByDescending(a => a.Alterada).ToList();
    }

    public static AnaliseHistorica? Ler(Processo processo, string registro)
    {
        if (RegistroExecucao.MotivoInvalido(processo.Pasta, registro) is not null) return null;
        try
        {
            var arquivo = new FileInfo(Path.Combine(registro, "execucao.json"));
            if (!arquivo.Exists || arquivo.LinkTarget is not null) return null;
            var j = JsonNode.Parse(RegistroExecucao.LerTextoDaExecucao(registro));
            var gravado = j?["provedor"]?.GetValue<string>();
            var provedor = Provedores.DoSufixo(gravado);
            if (provedor is null && gravado != Provedores.SufixoGeminiAntigo) return null;      // a rota Gemini antiga entra como legada
            if (j?["situacao"]?.GetValue<string>() is not { } situacao) return null;
            string? Arquivo(string campo)
            {
                var declarado = j[campo]?.GetValue<string>();
                return ResultadoAnalise.PdfDentro(processo.Pasta, declarado) ?? ResultadoAnalise.ProdutoArquivado(processo.Pasta, declarado);
            }
            var documento = Arquivo("document");
            if (documento is null && j["document"]?.GetValue<string>() is { Length: > 0 } declarado)
            {
                var produtos = Path.Combine(ControlesDoProcesso.Diretorio(processo.Pasta, "entregas"), Path.GetFileName(registro), "produtos");
                AreaAnaliseLocal.ConferirCaminho(produtos, local: true);
                documento = ResultadoAnalise.PdfDentro(produtos, declarado);
            }
            return new(processo, registro, provedor, situacao, Arquivo("pmvrel"), documento, Arquivo("pdf"),
                j["sessao_codex"]?.GetValue<string>(), j["usuario"]?.GetValue<string>(), arquivo.LastWriteTimeUtc);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException) { return null; }
    }
}
