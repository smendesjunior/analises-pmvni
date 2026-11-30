using System.Globalization;
using System.Text.Json.Nodes;
using Pmvni.Revisao;

namespace Pmvni.Agentes;

/// <summary>2026-11-29: o perfil escolhido para uma reauditoria (vale só para ela; os Ajustes não mudam): o provedor do coordenador e do auditor
/// (ChatGPT pelo Codex ou Claude pelo Claude Code), o modelo e o nível de inteligência do auditor.</summary>
public sealed record PerfilReauditoria(Provedor Provedor, string Modelo, string Esforco);

/// <summary>2026-11-29: refazer só a auditoria final de uma execução já gravada. <paramref name="Pasta"/>: a pasta da execução
/// (<c>pasta_de_trabalho</c> do <c>execucao.json</c>). <paramref name="Itens"/> vazio = o relatório inteiro; senão, só esses ids internos
/// (com o grupo de cada um). <paramref name="RelatorioOriginal"/>: o <c>.rpmvni</c> aberto quando a reauditoria foi pedida.</summary>
public sealed record PedidoReauditoria(string Pasta, PerfilReauditoria Perfil, IReadOnlyList<string> Itens, string? RelatorioOriginal);

public sealed partial class OrquestradorAnalise
{
    internal const string ArquivoAuditoriaFinal = "auditoria-final.json";

    /// <summary>O pedido curto ao coordenador: só a auditoria final (references/auditoria-final.md) pelo auditor, sem refazer os grupos, e a nova
    /// entrega pelo gerador do plugin. Com <paramref name="itens"/>, só esses itens (e o grupo deles), mantendo o registro dos demais.</summary>
    internal static string PedidoDeReauditoria(Provedor provedor, string skillMd, string idExecucao, string? copiaClaude,
        IReadOnlyList<string> itens, IReadOnlyDictionary<string, int> gruposDosItens, string? pendencia = null)
    {
        var claude = provedor == Provedor.Claude;
        var auditor = claude
            ? $"delegando ao auditor com a ferramenta Agent (subagent_type {copiaClaude ?? PerfisDoPlugin.NomeCopiaClaude}:auditor)"
            : "delegando ao auditor com spawn_agent (fork_turns=none), com o modelo e o esforço de references/perfil-auditoria.json desta cópia";
        string Item(string id) => gruposDosItens.TryGetValue(id, out var g) ? $"{id} (grupo {g:00})" : id;
        var alcance = itens.Count == 0
            ? "Audite todos os itens de dados.json, as 28 seções e os oito controles da seção 28."
            : $"Audite apenas os itens {string.Join(", ", itens.Select(Item))} e o que deles depende no grupo de cada um; "
              + $"em {ArquivoAuditoriaFinal} substitua só o registro desses itens e mantenha como estão os registros dos demais.";
        var texto = $"""
            Reauditoria da execução {idExecucao} do plugin {NomeDoPlugin(provedor)} ("{skillMd}") nesta pasta. Não refaça a análise dos grupos: os registros já gravados (matriz-evidencias.json, grupo-NN.json, itens-grupo-NN.json, dados.json) continuam valendo.
            Rode apenas a auditoria final conforme references/auditoria-final.md, {auditor}.
            {alcance}
            Use id_execucao="{idExecucao}". Atualize {ArquivoAuditoriaFinal} e conferencia.json e gere entrega-plugin.rpmvni no diretório de trabalho com o gerador do plugin.
            A entrega é sempre o relatório final: o que não puder ser confirmado vai para o campo conferir do item afetado, sem interromper a reauditoria.
            """;
        return pendencia is null ? texto : texto + "\nCorrija: " + pendencia;
    }

    /// <summary>Os grupos dos itens pelo fechamento (<c>conferencia.itens[] = {id, grupo}</c>); item sem grupo registrado fica de fora.</summary>
    internal static IReadOnlyDictionary<string, int> GruposDosItens(string pasta, IEnumerable<string> ids)
    {
        var mapa = new Dictionary<string, int>(StringComparer.Ordinal);
        if (LerRegistroParcial(Path.Combine(pasta, "conferencia.json"))?["itens"] is not JsonArray itens) return mapa;
        var procurados = ids.ToHashSet(StringComparer.Ordinal);
        foreach (var item in itens.OfType<JsonObject>())
            if (item["id"]?.ToString() is { } id && procurados.Contains(id) && item["grupo"] is JsonValue v && v.TryGetValue<int>(out var grupo))
                mapa[id] = grupo;
        return mapa;
    }

    /// <summary>Por que a pasta não serve para reauditar (null = serve): precisa do ID da execução e dos dados dos itens.</summary>
    public static string? MotivoSemReauditoria(string? pasta)
    {
        if (string.IsNullOrWhiteSpace(pasta) || !Directory.Exists(pasta)) return "A pasta desta análise não existe mais neste computador.";
        if (!File.Exists(Path.Combine(pasta, "id-execucao.txt")) || !File.Exists(Path.Combine(pasta, "dados.json")))
            return "A pasta desta análise não tem os registros necessários para refazer a auditoria.";
        return null;
    }

    /// <summary>A cópia do plugin que a reauditoria usa: a da execução, quando o provedor é o original; senão uma cópia própria do plugin
    /// instalado do outro provedor (a da análise fica intacta). O perfil escolhido vai só para essa cópia.</summary>
    static string PrepararPluginDaReauditoria(PedidoExecucao pe, string pasta, Action<string> aviso)
    {
        var r = pe.Reauditoria!;
        var instalado = pe.Pecas.SkillDoPlugin(pe.Provedor) ?? throw new InvalidOperationException(SemPluginAtual(NomeDoPlugin(pe.Provedor), "atual"));
        var original = ProvedorDoRegistro(pe.Registro.Pasta);
        var nome = original == pe.Provedor ? PerfisDoPlugin.PastaDaCopia : PerfisDoPlugin.PastaDaCopiaDaReauditoria(pe.Provedor);
        var skill = PerfisDoPlugin.PrepararExecucao(instalado, pasta, pe.RaizDados, retomadaAntiga: false, pe.Provedor, aviso,
            pe.Provedor == Provedor.ChatGpt ? ModelosInstalados.Codex(pe.Pecas.CodexHome) : null, nome);
        PerfisDoPlugin.DefinirAuditoria(skill, pe.Provedor, new PerfilDoPlugin(r.Perfil.Modelo, r.Perfil.Esforco));
        return skill;
    }

    async Task<FimAnalise> ExecutarReauditoriaAsync(PedidoExecucao pe, IProgress<ProgressoAnalise> progresso, CancellationToken ct,
        string pasta, DiarioAnaliseChatGpt diario)
    {
        var r = pe.Reauditoria!;
        if (MotivoSemReauditoria(pasta) is { } motivo) return Falha(motivo);
        var claude = pe.Provedor == Provedor.Claude;
        var servico = claude ? "Claude Code" : "Codex";
        var conexao = claude ? new RotaResolvida("claude", servico, null) : RotaCodex.Resolver(ModoAcesso.Conta, pe.RotaCodex, pe.Pecas.CodexHome);
        if (conexao.Rota is not { } rota) throw new InvalidOperationException(conexao.Recusa);
        var executavel = (claude ? pe.Pecas.Claude : pe.Pecas.Codex)!;
        void Informar(string etapa, string texto, PerfilRodadaChatGpt? rodada = null)
        {
            diario.Registrar("etapa", texto, etapa);
            Anunciar(progresso, new(null, SituacaoDoControlador("EM_ANDAMENTO", texto, etapa) with { RodadaChatGpt = rodada }));
        }
        void Ambiente(IDictionary<string, string?> env)
        {
            if (AmbienteExtra is not null)
                foreach (var (chave, valor) in AmbienteExtra) env[chave] = valor;
            if (claude) LimparAmbienteClaude(env);
            else LimparAmbienteChatGpt(env, pe.Pecas.CodexHome);
            AmbienteFilho.AplicarKit(env, pe.PastaKitSessao ?? pe.PastaKit);
        }

        string plugin;
        try { plugin = PrepararPluginDaReauditoria(pe, pasta, aviso => diario.Registrar("recuperacao", "Cópia do plugin preparada para a reauditoria", aviso)); }
        catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException)
        { return Falha("Não foi possível preparar o perfil da reauditoria. " + e.Message); }
        var idExecucao = File.ReadAllText(Path.Combine(pasta, "id-execucao.txt")).Trim().Trim('"');
        var skillMd = Path.Combine(plugin, "SKILL.md");
        var gruposDosItens = GruposDosItens(pasta, r.Itens);
        var entrega = Path.Combine(pasta, "entrega-plugin.rpmvni");
        var pacote = Path.Combine(pasta, NomePacoteChatGpt);
        var resposta = Path.Combine(pasta, "ultima-mensagem.md");
        var auditoria = Path.Combine(pasta, ArquivoAuditoriaFinal);
        var inicio = DateTime.UtcNow;
        bool AuditoriaRefeita() => File.Exists(auditoria) && File.GetLastWriteTimeUtc(auditoria) >= inicio;

        var args = ArgumentosDoCoordenador(claude, plugin, rota, pe.Pecas, resposta);
        var alcance = r.Itens.Count == 0 ? "do relatório inteiro" : r.Itens.Count == 1 ? "de 1 item" : $"de {r.Itens.Count} itens";
        pe.Registro.Atualizar(o =>
        {
            if (o["reauditorias"] is not JsonArray lista) o["reauditorias"] = lista = new JsonArray();
            lista.Add(new JsonObject
            {
                ["inicio"] = DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                ["provedor"] = Provedores.Sufixo(pe.Provedor),
                ["modelo"] = r.Perfil.Modelo,
                ["esforco"] = r.Perfil.Esforco,
                ["itens"] = new JsonArray(r.Itens.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray()),
                ["relatorio_original"] = r.RelatorioOriginal,
                ["linha_de_comando"] = new JsonArray(new[] { executavel }.Concat(args).Select(a => (JsonNode?)JsonValue.Create(a)).ToArray()),
            });
            o["situacao"] = "em_andamento";
            o["fim"] = null;
        });

        await AguardarContaAsync(claude, executavel, pe.Pecas, pasta, Ambiente, rota, diario, ct, Informar, conexao).ConfigureAwait(false);
        Informar("auditar_relatorio", $"Reauditoria {alcance} no {servico} ({r.Perfil.Modelo}, {r.Perfil.Esforco}).");
        using var acompanhamento = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var leitorSessoes = Path.Combine(plugin, "scripts", "sessoes.mjs");
        Task MedirSessoes(CancellationToken token) => diario.MedirSessoesAsync(pe.Pecas.Node!, leitorSessoes, pasta, Ambiente, token);
        var observar = diario.AcompanharAsync(executavel, pasta, Ambiente, acompanhamento.Token, rota, MedirSessoes, medirCotaCodex: !claude);
        string? pendencia = null;
        var tentativas = 0;
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                File.Delete(resposta);
                if (File.Exists(entrega)) File.Move(entrega, entrega + ".anterior", overwrite: true);
                var pedido = PedidoDeReauditoria(pe.Provedor, skillMd, idExecucao, claude ? PerfisDoPlugin.NomeDaCopiaClaude(plugin) : null,
                    r.Itens, gruposDosItens, pendencia);
                diario.Registrar("pedido", $"Reauditoria enviada ao {servico}", pedido);
                diario.IniciarTentativa();
                int codigo;
                using (var sessao = ExecucaoProcesso.Iniciar(executavel, args, pasta, pedido, Ambiente,
                    linha => diario.Linha(linha, false), linha => diario.Linha(linha, true), TarefaCodex, limiteLinha: int.MaxValue,
                    aoInterromperLeitura: () => diario.Registrar("aviso", $"Registro parcial de saída do {servico}",
                        "A leitura de um canal não terminou ou houve uma falha ao registrar sua saída.")))
                using (ct.Register(sessao.Cancelar))
                    codigo = await sessao.Fim.ConfigureAwait(false);
                diario.Registrar(servico, $"{servico} encerrou com código {codigo}.");
                ct.ThrowIfCancellationRequested();
                tentativas++;
                // Sem entrega, mas com a auditoria refeita e a revisão integral fechada: o gerador do plugin remonta aqui.
                if (!File.Exists(entrega) && AuditoriaRefeita())
                {
                    var (_, saida) = await RemontarAuditadoChatGptAsync(pe, pasta, plugin, idExecucao, Ambiente, diario, ct).ConfigureAwait(false);
                    if (saida is not null) pendencia = "Corrija a montagem: " + saida;
                }
                if (File.Exists(entrega))
                {
                    if (!AuditoriaRefeita())
                        pendencia = $"{ArquivoAuditoriaFinal} não foi regravado nesta reauditoria. Rode a auditoria final pelo auditor antes de gerar a entrega.";
                    else
                        try
                        {
                            Informar("salvar_relatorio", "Conferindo o relatório reauditado.");
                            ValidarEntregaChatGpt(pe, pasta, plugin, claude, idExecucao, diario, ct);
                            break;
                        }
                        catch (Exception erro) when (erro is InvalidDataException or PacoteInvalidoException)
                        {
                            pendencia = erro.Message;
                            diario.Registrar("aviso", "Corrigindo pendência da entrega", erro.Message);
                        }
                }
                if (diario.CotaConfirmada)
                    return new("cota_esgotada", null, null, "O serviço confirmou o esgotamento da cota. A reauditoria pode ser pedida de novo depois.", codigo);
                if (File.Exists(resposta) && new FileInfo(resposta).Length > 0 && !File.Exists(entrega))
                {
                    var mensagem = File.ReadAllText(resposta).Trim();
                    diario.Registrar("diagnostico", "Retorno da reauditoria", mensagem);
                    pendencia ??= mensagem[..Math.Min(mensagem.Length, 1600)];
                }
                pendencia ??= "Conclua a auditoria final e gere entrega-plugin.rpmvni.";
                // C1: a reauditoria não é interrompida; depois de LimiteDeTentativas sessões sem entrega, espera e tenta de novo.
                if (tentativas >= LimiteDeTentativas)
                {
                    diario.Registrar("recuperacao", "Pausa antes de novas tentativas",
                        $"O {servico} não entregou em {tentativas} tentativas seguidas; nova rodada em {EsperaAposLimite.TotalMinutes:0} min.");
                    await Task.Delay(EsperaAposLimite, ct).ConfigureAwait(false);
                    tentativas = 0;
                    continue;
                }
                diario.Registrar("recuperacao", "Nova tentativa da reauditoria", $"Saída {codigo}; tentativa {tentativas} de {LimiteDeTentativas}.");
                if (codigo != 0) await Task.Delay(TimeSpan.FromSeconds(Math.Min(120, 2 << Math.Min(tentativas, 6))), ct).ConfigureAwait(false);
            }
        }
        finally
        {
            acompanhamento.Cancel();
            await observar.ConfigureAwait(false);
            diario.Arquivos(pasta);
            await MedirSessoes(CancellationToken.None).ConfigureAwait(false);
        }

        ct.ThrowIfCancellationRequested();
        Informar("salvar_relatorio", "Salvando o relatório reauditado na etapa de despacho.");
        var destino = PublicarPacoteChatGpt(pe.Processo, pacote, DateOnly.FromDateTime(DateTime.Now));
        pe.Registro.Atualizar(o =>
        {
            o["pmvrel"] = destino;
            if (o["reauditorias"] is JsonArray lista && lista.LastOrDefault() is JsonObject ultima)
            {
                ultima["fim"] = DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                ultima["relatorio"] = destino;
            }
        });
        return new("aguardando_abertura", destino, null, null, 0);
    }
}
