using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>O que "Testar" mostra no cartão do agente: a linha de situação e os avisos.</summary>
internal sealed record SituacaoProvedor(string Linha, IReadOnlyList<string> Avisos);

/// <summary>Ajustes › Inteligência artificial (Tarefa 19; desenho §12.8 e §12.9): um cartão por agente local (ChatGPT/Codex e Claude/Claude Code) com o
/// programa, o plugin da análise, a situação ("Testar" confere o plugin e a conta, nunca pede análise ao modelo), a chave de API guardada pelo Windows com
/// DPAPI (nunca no <c>ajustes.json</c>) e o aviso. O editor só inicia o agente do computador; nenhum botão "Analisar" mora aqui (Tarefa 20). Todo comando
/// entra na fila de comandos; ler as peças do disco e rodar os programas de diagnóstico não prende a thread da janela (<see cref="Task.Run(Func{Task})"/> e processos).</summary>
public sealed partial class MainWindow
{
    static readonly Pecas PecasNaoLidas = new(null, null);

    Pecas pecasAgentes = PecasNaoLidas;
    Task tarefaDosAgentes = Task.CompletedTask;
    readonly Dictionary<Provedor, string> situacaoDosAgentes = new();
    readonly Dictionary<Provedor, IReadOnlyList<string>> avisosDosAgentes = new();
    readonly Dictionary<Provedor, string> mensagensDosAgentes = new();
    readonly HashSet<Provedor> testandoAgentes = new();
    readonly Dictionary<Provedor, Task<SituacaoProvedor>> testesEmCurso = new();
    int sequenciaPecas, sequenciaPecasAplicada;
    InfoLocalAgentes infoLocal = InfoLocalAgentes.Vazia;
    readonly AcompanhamentoPlugins acompanhamentoPlugins = new();
    readonly Dictionary<Provedor, string> notasDasContas = new();
    readonly HashSet<Provedor> testarAoVoltar = new();

    /// <summary>O que a página de IA mostra além das peças (correções 2026-11-15): a conta lida neste computador (nunca o token).</summary>
    internal sealed record InfoLocalAgentes(ContaLocal ContaChatGpt, ContaLocal ContaClaude)
    {
        public static readonly InfoLocalAgentes Vazia = new(ContaLocal.Nenhuma, ContaLocal.Nenhuma);

        /// <summary>A conta lida do disco.</summary>
        public ContaLocal Conta(Provedor p) => p switch { Provedor.ChatGpt => ContaChatGpt, _ => ContaClaude };

        public static InfoLocalAgentes Ler(OpcoesLocalizacao o) => new(ContasLocais.Ler(Provedor.ChatGpt, o), ContasLocais.Ler(Provedor.Claude, o));
    }

    /// <summary>A conta que o cartão mostra: a lida do disco.</summary>
    ContaLocal ContaDoCartao(Provedor p) => infoLocal.Conta(p);

    /// <summary>Autoteste do executável (1.1.0): os provedores estão de fato na janela publicada — os botões "Analisar com o …" em Novo
    /// relatório, cada um ligado ao seu provedor, e os cartões em Ajustes › Inteligência artificial.
    /// Só olha a tela montada: não inicia análise, não roda programa e não fala com a rede.</summary>
    internal Dictionary<string, object?> AutotesteDosAgentes()
    {
        var d = new Dictionary<string, object?>();
        try
        {
            var botoes = Provedores.DaAnalise.ToDictionary(p => Provedores.Sufixo(p), p => BotaoDoProvedor(p));
            var rotulos = Provedores.DaAnalise.ToDictionary(p => Provedores.Sufixo(p), p =>
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(BotaoDoProvedor(p)));
            d["botoes"] = rotulos;
            var botoesOk = botoes.Values.Distinct().Count() == 3 && Provedores.DaAnalise.All(p =>
                rotulos[Provedores.Sufixo(p)] == "Analisar com " + Provedores.Nome(p)
                && BotaoDoProvedor(p).Content is Panel painel
                && painel.Children.OfType<StackPanel>().SelectMany(f => f.Children).OfType<TextBlock>().Any(t => t.Text == Provedores.Nome(p))
                && FluxoNovoRelatorio.CancelarTitulo(p) == $"Cancelar a análise com o {Provedores.Nome(p)}?");
            PaginaDeAjustes.PrepararCategoria(CategoriasAjustes.Ia);
            var cartoes = Provedores.Ativos.Select(CartaoDoAgente).ToList();
            d["cartoes"] = cartoes.Count;
            const string etapaAnalise = "analisar_grupos";
            var etapasMonitor = FluxoNovoRelatorio.Etapas(etapaAnalise, "EM_ANDAMENTO", OrquestradorAnalise.EtapasAnaliseChatGpt);
            bool TestarExecutor(Provedor provedor)
            {
                var nome = Provedores.Nome(provedor);
                var rota = provedor == Provedor.ChatGpt ? "codex" : Provedores.Sufixo(provedor);
                NR.MostrarResumo(true, null, etapasMonitor, nome);
                var amostra = new ConsumoAoVivo(rota, null, false, null, null, null, null, null, null, null)
                    { EtapaEmExecucao = etapaAnalise, ModelosEmExecucao = rota + "-um" };
                NR.MostrarConsumo([], leitura: amostra);
                var primeiro = NR.TextoExecutorExibido;
                NR.MostrarConsumo([], leitura: amostra with { ModelosEmExecucao = rota + "-dois" });
                var segundo = NR.TextoExecutorExibido;
                NR.MostrarResumo(false, null, [], nome);
                NR.MostrarConsumo([]);
                return primeiro == rota + "-um" && segundo == rota + "-dois" && NR.TextoExecutorExibido == nome;
            }
            var executores = Provedores.DaAnalise.ToDictionary(p => Provedores.Sufixo(p), TestarExecutor);
            var troca = executores.Count == 3 && executores.Values.All(ok => ok);
            d["mostradores_por_provedor"] = executores;
            d["troca_de_modelo_observada"] = troca;
            var rodada = new RodadaDoMonitorChatGpt(new(1, "gpt-6.1-terra", "low"), [new(1, "Instrução", [1, 2])], false);
            NR.MonitorChatGpt = new([rodada], null, null);
            var semPlano = NR.PercentualExibido == "0%";
            NR.MonitorChatGpt = new([rodada with { Plano = [new(1, "concluida"), new(2, "em_andamento")] }], null, null);
            // Duas seções, uma conferência de grupo, uma revisão, preparo e entrega.
            var parcial = NR.PercentualExibido == $"{100d / 6:0.#}%";
            NR.MonitorChatGpt = new([rodada with { Plano = [new(1, "concluida"), new(2, "concluida")] }], null, null);
            var completo = NR.PercentualExibido == $"{200d / 6:0.#}%";
            NR.MostrarResumo(false, null, etapasMonitor.Select(e => (e.Nome, EstadoEtapa.Feita)).ToArray(), "ChatGPT");
            var entregue = NR.PercentualExibido == "100%";
            NR.MostrarResumo(false, null, [], "ChatGPT");
            NR.MonitorChatGpt = null;
            d["progresso_plano_chatgpt"] = semPlano && parcial && completo && entregue;
            MostrarAvisoDeRetomada(new InfoBar { Severity = InfoBarSeverity.Warning, Title = "Análise interrompida", Message = "Teste de retomada" },
                new Pmvni.Revisao.Processo("teste", "teste", 1, 2099, null), "registro-teste");
            // O aviso leva dois botões (Retomar análise e Descartar) dentro do botão de ação.
            var acoesDoAviso = (AvisoDoModulo.ActionButton as Button)?.Content is StackPanel linhaDoAviso ? linhaDoAviso.Children.OfType<Button>().ToList() : [];
            var acaoVisivel = AvisoDoModulo.IsOpen
                && acoesDoAviso.Any(b => b is { Content: "Retomar análise", IsEnabled: true, Visibility: Visibility.Visible })
                && acoesDoAviso.Any(b => b is { Content: "Descartar", IsEnabled: true, Visibility: Visibility.Visible });
            d["retomar_no_aviso"] = acaoVisivel;
            var avisoOriginal = AvisoDoModulo.ActionButton;
            AvisoDoModulo.Severity = InfoBarSeverity.Error;
            MostrarImportacaoPendente(new(Provedor.ChatGpt, new Pmvni.Revisao.Processo("teste", "teste", 1, 2099, null), "registro-teste", null, null),
                "Importação de teste", InfoBarSeverity.Warning);
            var preservouAcao = ReferenceEquals(AvisoDoModulo.ActionButton, avisoOriginal);
            d["preservou_acao_do_erro"] = preservouAcao;
            NR.AvisoResultado.IsOpen = false;
            // O teste monta esta ação inclusive na faixa comum quando começa no Correio.
            // Não deixe a simulação alterar o espaço de trabalho dos cenários seguintes.
            AvisoDoModulo.IsOpen = false;
            AvisoDoModulo.ActionButton = null;
            AvisoDoModulo.Severity = InfoBarSeverity.Warning;
            var descarteNaFaixa = ReferenceEquals(Faixa.VagaExtra.Content, NR.AcoesRetomadaFormulario)
                && NR.AcoesRetomadaFormulario.Children.OfType<Button>().SequenceEqual([NR.BotaoContinuar, NR.BotaoDescartar])
                && NR.BotaoDescartar is { Content: "Descartar análise…", IsEnabled: true, Visibility: Visibility.Visible };
            d["descarte_na_faixa"] = descarteNaFaixa;
            d["ok"] = acaoVisivel && preservouAcao && descarteNaFaixa && botoesOk && cartoes.Distinct().Count() == 2 && troca && semPlano && parcial && completo && entregue;
            if (!(bool)d["ok"]!) d["erro"] = "Confira as rotas de análise disponíveis em Novo relatório e Ajustes.";
        }
        catch (Exception e)
        {
            d["ok"] = false;
            d["erro"] = e.GetType().Name + ": " + e.Message;
        }
        return d;
    }

    // ---------- acessores ----------

    /// <summary>De onde ler as peças (Codex, Claude Code, Node.js, plugins do kit). O padrão é o computador de verdade; o roteiro troca pelo agente falso.</summary>
    internal Func<OpcoesLocalizacao> OpcoesAgentes { get; set; } = null!;

    /// <summary>A página de IA está à vista (Ajustes aberto nessa categoria): ler as peças ali também testa sozinho e registra as versões dos plugins.</summary>
    bool IaVisivel => ajustesCriados is { Visibility: Visibility.Visible, CategoriaAtual: CategoriasAjustes.Ia };

    internal CartaoAgente CartaoDoAgente(Provedor p) =>
        p switch { Provedor.ChatGpt => PaginaDeAjustes.CartaoChatGpt, _ => PaginaDeAjustes.CartaoClaude };

    /// <summary>A linha de situação do cartão (a do último "Testar", ou "Ainda não testado…").</summary>
    internal string LinhaSituacaoAgente(Provedor p) => situacaoDosAgentes.TryGetValue(p, out var s) ? s : TextosAgentes.NaoTestado;

    internal IReadOnlyList<string> AvisosDoAgente(Provedor p) => avisosDosAgentes.TryGetValue(p, out var a) ? a : [];

    /// <summary>A última recusa mostrada no cartão (programa inválido, chave vazia, API do Claude…); null se não há.</summary>
    internal string? MensagemDoAgente(Provedor p) => mensagensDosAgentes.TryGetValue(p, out var m) ? m : null;

    /// <summary>Entrar/Sair (correções 2026-11-15): abre o login (ou o logout) do programa numa janela de console própria (o login é interativo e abre o
    /// navegador). Ao voltar ao editor, o cartão relê a conta e testa de novo.</summary>
    static async Task AguardarConsoleAsync(ProcessoInterno console)
    {
        using (console) await console.Processo.WaitForExitAsync();
    }

    bool AbrirLogin(string? exe, string nome, string argumento)
    {
        try
        {
            // 2026-11-28: um .exe abre direto, com os argumentos em lista; um .cmd (ou o nome no PATH) passa pelo cmd com /d /s /c,
            // e um caminho com aspas ou % é recusado (o cmd os interpretaria).
            System.Diagnostics.ProcessStartInfo inicio;
            if (!string.IsNullOrEmpty(exe) && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                inicio = new System.Diagnostics.ProcessStartInfo(exe);
                inicio.ArgumentList.Add(argumento);
            }
            else
            {
                var programa = string.IsNullOrEmpty(exe) ? nome : exe;
                if (programa.Contains('"') || programa.Contains('%'))
                    throw new InvalidOperationException("o caminho do programa tem aspas ou %, que o prompt de comando não aceita com segurança.");
                inicio = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                    "/d /s /c \"\"" + programa + "\" " + argumento + "\"");
            }
            var console = ProcessoInterno.Iniciar(inicio, consoleInterativo: true);
            _ = AguardarConsoleAsync(console);
            return true;
        }
        catch (Exception ex)
        {
            MostrarMensagem(InfoBarSeverity.Error, "Entrar", "Não foi possível abrir o login: " + ex.Message);
            return false;
        }
    }

    /// <summary>O link Entrar/Sair do alto do cartão: sem sessão, abre o login; com sessão, pergunta e abre o logout oficial do programa.</summary>
    async Task EntrarOuSairAsync(Provedor p)
    {
        if (TravaDeProgramas.Permitidos is not null) return;
        if (p == Provedor.Claude)
        {
            bool abriu = await Windows.System.Launcher.LaunchUriAsync(new Uri("claude://"),
                new Windows.System.LauncherOptions { TargetApplicationPackageFamilyName = "AnthropicPBC.Claude_fnn82j28hfe8t" });
            notasDasContas[p] = abriu ? "Gerencie sua conta no aplicativo Claude." : "O Windows não encontrou o aplicativo Claude.";
            if (abriu) testarAoVoltar.Add(p);
            MostrarAgentes();
            return;
        }
        var sair = infoLocal.Conta(p).Conectado;
        if (sair && !await Perguntas.Atual.ConfirmarAsync(TextosAgentes.PerguntaSair(p), TextosAgentes.ExplicacaoSair, "Sair", "Cancelar")) return;
        if (!AbrirLogin(pecasAgentes.Codex, "codex", sair ? "logout" : "login")) return;
        notasDasContas[p] = TextosAgentes.LoginAberto;
        testarAoVoltar.Add(p);
        MostrarAgentes();
    }

    void IniciarAgentes()
    {
        OpcoesAgentes = () =>
            OpcoesLocalizacao.DoAmbiente(ajustes.PastaKitEfetiva, ajustes.Agentes[Provedor.ChatGpt].Executavel) with { PastaKitAnalise = ajustes.PastaKit };
    }

    void IniciarAgentesNosAjustes()
    {
        // A página de IA se consulta sozinha ao ser vista (sem clicar em Testar); ao voltar de um Entrar/Sair, relê a conta e testa aquele agente de novo.
        PaginaDeAjustes.CategoriaMostrada += tag => { if (tag == CategoriasAjustes.Ia && PaginaAjustesVisivel) AtualizarAgentes(); };
        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated || !IaVisivel || testarAoVoltar.Count == 0) return;
            foreach (var p in testarAoVoltar) { situacaoDosAgentes.Remove(p); avisosDosAgentes.Remove(p); notasDasContas.Remove(p); }
            testarAoVoltar.Clear();
            AtualizarAgentes();
        };
        foreach (var provedor in Provedores.Ativos)
        {
            var p = provedor;
            var c = CartaoDoAgente(p);
            c.Configurar(p);
            c.BotaoTestar.Click += async (_, _) => await TestarAgenteAsync(p);
            c.BotaoConta.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(() => EntrarOuSairAsync(p)));
            c.BotaoEscolherPrograma.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(async () =>
            {
                if (await Perguntas.Atual.AbrirArquivoAsync(".exe") is { } caminho) await EscolherProgramaAsync(p, caminho);
            }));
            c.BotaoProgramaPadrao.Click += async (_, _) => await EscolherProgramaAsync(p, null);
            c.OpcaoConta.Click += async (_, _) => await DefinirModoAsync(p, ModoAcesso.Conta);
            c.OpcaoChave.Click += async (_, _) => await DefinirModoAsync(p, ModoAcesso.Chave);
            c.BotaoGuardarChave.Click += async (_, _) => await GuardarChaveAsync(p, c.CaixaChave.Password);
            c.BotaoRemoverChave.Click += async (_, _) => await RemoverChaveAsync(p);
            c.BotaoReverAviso.Click += async (_, _) => await ReverAvisoAsync(p);
        }
        MostrarAgentes();
    }

    /// <summary>Lê de novo as peças, a conta e os plugins do disco (fora da thread da janela) e atualiza os cartões. Ao abrir Ajustes, ao mostrar a página
    /// de IA e ao trocar a pasta do kit. Com a página de IA à vista, também registra as versões dos plugins vistas e testa sozinho o agente que ainda não foi
    /// testado nesta sessão (só comandos locais; Testar continua para conferir de novo).</summary>
    void AtualizarAgentes() => tarefaDosAgentes = RelerAgentesAsync(IaVisivel);

    async Task RelerAgentesAsync(bool consultarSozinho)
    {
        try
        {
            await LerPecasAsync();
            if (consultarSozinho) RegistrarPluginsVistos();
            MostrarAgentes();
            if (!consultarSozinho) return;
            var testes = Provedores.Ativos.Where(p => !situacaoDosAgentes.ContainsKey(p) || testesEmCurso.ContainsKey(p)).Select(TestarAgenteAsync).ToList();
            await Task.WhenAll(testes);
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine("[agentes] " + e.Message); }
    }

    /// <summary>Compara as versões instaladas dos plugins com as da última vez (ajustes.json) e guarda as de agora; a mudança fica avisada no cartão até fechar.</summary>
    void RegistrarPluginsVistos()
    {
        if (acompanhamentoPlugins.Registrar(ajustes.PluginsVistos,
            AcompanhamentoPlugins.Chave(Provedor.ChatGpt, OrquestradorAnalise.NomeAnaliseChatGpt), pecasAgentes.VersaoAnaliseChatGpt))
            SalvarAjustes();
    }

    /// <summary>Lê as peças fora da thread da janela. Leituras que terminam fora de ordem não se sobrepõem: só vale a mais nova (número de sequência);
    /// quem chamou recebe sempre a sua.</summary>
    async Task<Pecas> LerPecasAsync()
    {
        var minha = ++sequenciaPecas;
        var opcoes = OpcoesAgentes();
        var (pecas, info) = await Task.Run(() => (Localizacao.Ler(opcoes), InfoLocalAgentes.Ler(opcoes)));
        if (minha > sequenciaPecasAplicada)
        {
            sequenciaPecasAplicada = minha;
            pecasAgentes = pecas;
            infoLocal = info;
        }
        return pecas;
    }

    // ---------- comandos ----------

    /// <summary>"Testar": confere o plugin da análise, o Node.js e a conta do programa (sem pedir análise ao modelo). O resultado vira a linha de situação
    /// do cartão. É só leitura e NÃO entra na fila de comandos (um programa que não responde não prende Salvar nem
    /// Exportar): um teste por provedor de cada vez (chamar de novo enquanto roda devolve o mesmo teste) e o botão desabilita já no clique.</summary>
    internal Task<SituacaoProvedor> TestarAgenteAsync(Provedor p)
    {
        if (testesEmCurso.TryGetValue(p, out var emCurso)) return emCurso;
        var tarefa = ExecutarTesteAsync(p);   // roda até o primeiro await aqui mesmo: já marca "Testando…" e desabilita o botão
        if (!tarefa.IsCompleted) testesEmCurso[p] = tarefa;
        return tarefa;
    }

    async Task<SituacaoProvedor> ExecutarTesteAsync(Provedor p)
    {
        testandoAgentes.Add(p);
        mensagensDosAgentes.Remove(p);
        situacaoDosAgentes[p] = TextosAgentes.Testando;
        avisosDosAgentes[p] = [];
        MostrarAgentes();
        SituacaoProvedor resultado;
        try
        {
            var pecas = await LerPecasAsync();
            if (p == Provedor.ChatGpt)
            {
                var conexao = RotaCodex.Resolver(ModoAcesso.Conta, ajustes.RotaCodex, pecas.CodexHome);
                var motivo = conexao.Recusa ?? OrquestradorAnalise.MotivoAnaliseChatGpt(pecas);
                resultado = new SituacaoProvedor(motivo ?? (await OrquestradorAnalise.ContaChatGptConfirmadaAsync(
                    pecas, PastaDados.Raiz, CancellationToken.None, rota: conexao.Rota!) ? "Conta ChatGPT confirmada para esta análise." : OrquestradorAnalise.SemContaChatGpt), []);
            }
            else
            {
                // 2026-11-28: o mesmo critério da análise (plugin, Node.js e conta Claude), não só a presença do Claude Code.
                var motivo = OrquestradorAnalise.MotivoDoPlugin(Provedor.Claude, pecas);
                resultado = new SituacaoProvedor(motivo ?? (await OrquestradorAnalise.ContaClaudeConfirmadaAsync(pecas, PastaDados.Raiz, CancellationToken.None)
                    ? "Conta Claude confirmada para esta análise." : OrquestradorAnalise.SemContaClaude), []);
            }
        }
        catch (Exception e) { resultado = new SituacaoProvedor("Não foi possível testar: " + Erro(e), []); }
        finally
        {
            testandoAgentes.Remove(p);
            testesEmCurso.Remove(p);
        }
        situacaoDosAgentes[p] = resultado.Linha;
        avisosDosAgentes[p] = resultado.Avisos;
        MostrarAgentes();
        return resultado;
    }

    /// <summary>Guarda a chave de API protegida pelo Windows (DPAPI, só para este usuário) e limpa a caixa. Nunca vai para <c>ajustes.json</c>, log ou registro.</summary>
    internal Task GuardarChaveAsync(Provedor p, string chave) => NaFilaAsync(() => TentarAsync(() =>
    {
        var caixa = CartaoDoAgente(p).CaixaChave;
        if (chave.Length == 0 && CofreChaves.Existe(PastaDados.Raiz, p)) return Task.CompletedTask;
        try
        {
            if (string.IsNullOrWhiteSpace(chave)) mensagensDosAgentes[p] = TextosAgentes.ChaveVazia;
            else
            {
                try
                {
                    CofreChaves.Guardar(PastaDados.Raiz, p, chave);
                    mensagensDosAgentes.Remove(p);
                }
                catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or IOException or UnauthorizedAccessException)
                {
                    mensagensDosAgentes[p] = "Não foi possível guardar a chave: " + Erro(e);
                }
            }
        }
        finally { caixa.Password = ""; }    // a chave nunca fica na caixa, qualquer que seja a falha
        MostrarAgentes();
        AtualizarBotoesNR();     // a chave guardada habilita (ou explica) o botão Analisar do provedor
        return Task.CompletedTask;
    }));

    /// <summary>Remove a chave guardada, depois de perguntar.</summary>
    internal Task RemoverChaveAsync(Provedor p) => NaFilaAsync(() => TentarAsync(async () =>
    {
        if (!CofreChaves.Existe(PastaDados.Raiz, p)) return;
        if (await Perguntas.Atual.ConfirmarAsync(TextosAgentes.PerguntaRemover(p), TextosAgentes.ExplicacaoRemover, "Remover", "Cancelar"))
        {
            CofreChaves.Remover(PastaDados.Raiz, p);
            mensagensDosAgentes.Remove(p);
        }
        MostrarAgentes();
        AtualizarBotoesNR();
    }));

    /// <summary>Usar a conta do programa ou a chave de API (a chave vale para os Modelos de IA da revisão e dos ajustes).</summary>
    internal Task DefinirModoAsync(Provedor p, ModoAcesso m) => NaFilaAsync(() => TentarAsync(async () =>
    {
        await Task.CompletedTask;
        mensagensDosAgentes.Remove(p);
        if (ajustes.Agentes[p].Modo != m)
        {
            ajustes.Agentes[p].Modo = m;
            SalvarAjustes();
        }
        MostrarAgentes();
        AtualizarBotoesNR();     // o modo muda o motivo do botão Analisar (chave guardada)
    }));

    /// <summary>"Escolher programa…" (o <c>codex.exe</c> do ChatGPT) ou, com null, "Usar o padrão". Um caminho que não termina em
    /// <c>.exe</c> ou não existe é recusado e nada muda.</summary>
    internal Task EscolherProgramaAsync(Provedor p, string? caminho) => NaFilaAsync(() => TentarAsync(async () =>
    {
        if (caminho is not null && !(caminho.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(caminho)))
        {
            mensagensDosAgentes[p] = TextosAgentes.ProgramaInvalido;
            MostrarAgentes();
            return;
        }
        mensagensDosAgentes.Remove(p);
        ajustes.Agentes[p].Executavel = caminho is null ? null : Path.GetFullPath(caminho);
        SalvarAjustes();
        situacaoDosAgentes.Remove(p);   // era do programa de antes
        avisosDosAgentes.Remove(p);
        await LerPecasAsync();
        MostrarAgentes();
    }));

    /// <summary>"Rever aviso": mostra o aviso do provedor; ao concordar, guarda a versão e a data (UTC) do aceite. true = concordou.</summary>
    internal async Task<bool> ReverAvisoAsync(Provedor p)
    {
        var concordou = false;
        await NaFilaAsync(() => TentarAsync(async () =>
        {
            concordou = await Perguntas.Atual.ConfirmarAsync($"Analisar com o {Provedores.Nome(p)}", TextosAgentes.Aviso(p), "Concordar", "Cancelar", destrutiva: false);
            if (!concordou) return;
            var a = ajustes.Agentes[p];
            a.AvisoVersao = Ajustes.VersaoAviso;
            a.AvisoEm = DateTimeOffset.UtcNow;
            SalvarAjustes();
            MostrarAgentes();
        }));
        return concordou;
    }

    // ---------- a tela ----------

    void MostrarAgentes()
    {
        // Uma análise pode ter atualizado a conta antes de o usuário abrir Ajustes.
        // Os cartões lerão o estado mais recente em IniciarAgentesNosAjustes.
        if (fechada || ajustesCriados?.CategoriaPronta(CategoriasAjustes.Ia) != true) return;
        foreach (var p in Provedores.Ativos) MostrarCartao(p);
        MostrarModelosIa();   // a chave guardada ou o programa achado mudam as fontes de Modelos de IA
    }

    void MostrarCartao(Provedor p)
    {
        var c = CartaoDoAgente(p);
        var a = ajustes.Agentes[p];
        var pecas = pecasAgentes;

        var conta = ContaDoCartao(p);

        // Conta (lida neste computador) e Assinatura.
        var servico = TextosAgentes.NomeDoServico(p);
        var acao = p == Provedor.Claude ? "Abrir Claude" : TextosAgentes.AcaoDaConta(conta);
        c.TextoServico.Text = servico;
        c.BotaoConta.Content = acao;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(c.BotaoConta, acao + " no " + servico);
        Dicas.Aplicar(c.BotaoConta, acao, p == Provedor.Claude ? "Abre o aplicativo Claude para gerenciar sua conta." : conta.Conectado
            ? "Sai da conta do " + TextosAgentes.NomeDoServico(p) + " neste computador."
            : "Entra na sua conta do " + TextosAgentes.NomeDoServico(p) + " para o app poder usar a IA.");
        c.TextoNomeConta.Text = p == Provedor.Claude && !conta.Conectado ? "Conta gerenciada no Claude" : TextosAgentes.NomeDaConta(conta);
        c.FotoConta.DisplayName = conta.Conectado ? conta.Nome ?? conta.Email ?? "" : "";
        var email = TextosAgentes.EmailDaConta(conta);
        c.TextoEmailConta.Text = email;
        c.TextoEmailConta.Visibility = email.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var nota = notasDasContas.TryGetValue(p, out var n) ? n : conta.Conectado ? ""
            : p == Provedor.Claude ? "Consulte a sessão no aplicativo Claude."
            : TextosAgentes.SemSessao;
        c.TextoNotaConta.Text = nota;
        c.TextoNotaConta.Visibility = nota.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        c.TextoAssinatura.Text = TextosAgentes.Assinatura(conta);

        // O plugin da análise: a versão achada.
        c.LinhaPluginAnalise.Visibility = Visibility.Visible;
        c.TituloPluginAnalise.Text = OrquestradorAnalise.NomeDoPlugin(p);
        c.TextoPluginAnalise.Text = pecas.VersaoDoPluginAtual(p) is { } versao ? "Versão " + versao + " · análise e auditoria" : "Plugin indisponível";
        c.SeloPluginAnalise.Definir(pecas.SkillDoPlugin(p) is not null, pecas.SkillDoPlugin(p) is null ? "Indisponível" : "Encontrado");
        c.TextoPluginAnaliseNovo.Visibility = Visibility.Collapsed;
        c.PainelBotoesPrograma.Visibility = p == Provedor.ChatGpt ? Visibility.Visible : Visibility.Collapsed;
        c.OpcaoConta.Visibility = c.OpcaoChave.Visibility = Visibility.Collapsed;

        var achado = p switch
        {
            Provedor.ChatGpt => pecas.Codex is not null,
            _ => pecas.Claude is not null,
        };
        c.SeloPrograma.Definir(achado, achado ? TextosAgentes.Encontrado : TextosAgentes.NaoEncontrado);
        c.TextoPrograma.Text = p == Provedor.ChatGpt
            ? TextosAgentes.LinhaDoPrograma("Codex", pecas.Codex, a.Executavel)
            : TextosAgentes.LinhaDoPrograma("Claude Code", pecas.Claude, null);
        AtualizarDicaDeDisponibilidade(c.BotaoProgramaPadrao, DicasComandos.Livre("Usar padrão",
            "Volta a usar o programa da IA detectado neste computador.",
            motivo: string.IsNullOrWhiteSpace(a.Executavel) ? "O programa padrão já está selecionado." : null));

        var mensagem = MensagemDoAgente(p);
        c.TextoMensagem.Text = mensagem ?? "";
        c.TextoMensagem.Visibility = mensagem is null ? Visibility.Collapsed : Visibility.Visible;

        c.TextoSituacao.Text = LinhaSituacaoAgente(p);
        var avisos = AvisosDoAgente(p);
        c.TextoAvisosDoTeste.Text = string.Join(Environment.NewLine, avisos);
        c.TextoAvisosDoTeste.Visibility = avisos.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        AtualizarDicaDeDisponibilidade(c.BotaoTestar, DicasComandos.Livre("Testar",
            "Confere se o programa e a conta da IA estão prontos, sem enviar dados.",
            motivo: testandoAgentes.Contains(p) ? "O teste está em andamento." : null));

        c.OpcaoConta.IsChecked = a.Modo == ModoAcesso.Conta;
        c.OpcaoChave.IsChecked = a.Modo == ModoAcesso.Chave;
        c.OpcaoChave.IsEnabled = true;
        c.TextoDicaChave.Text = "Chave usada quando a API é selecionada em Modelos de IA para revisão e ajustes.";
        c.TextoDicaChave.Visibility = Visibility.Visible;
        c.PainelChave.Visibility = Visibility.Visible;
        var guardada = CofreChaves.Existe(PastaDados.Raiz, p);
        c.CaixaChave.PlaceholderText = guardada ? "••••••••" : "Cole a chave de API aqui";
        c.TextoChave.Text = guardada ? TextosAgentes.ChaveGuardada : TextosAgentes.SemChave;
        c.SeloChave.Definir(guardada, guardada ? TextosAgentes.Configurada : TextosAgentes.NaoConfigurada);
        AtualizarDicaDeDisponibilidade(c.BotaoRemoverChave, DicasComandos.Livre("Remover chave",
            "Apaga a chave de API guardada neste computador.", motivo: guardada ? null : "Nenhuma chave está guardada."));

        c.TextoAviso.Text = TextosAgentes.SituacaoDoAviso(a);
    }

    static void AtualizarDicaDeDisponibilidade(Button botao, TextoDica dica)
    {
        bool habilitado = dica.Motivo is null;
        botao.IsEnabled = habilitado;
        if (Dicas.De(botao) == dica) return;
        Dicas.Aplicar(botao, dica);
        // O WinUI não aciona a dica no próprio botão desabilitado.
        if (botao.Parent is FrameworkElement grupo)
            ToolTipService.SetToolTip(grupo, habilitado ? null : Dicas.Criar(dica));
    }
}
