using System.Text.Json;
using Pmvni.Agentes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Tarefa 21: o cartão "Plugins e ferramentas" (Ajustes › Kit PMVNI), com uma linha por plugin da análise (analise-chatgpt e analise-claude).
/// As pastas e o instalador são fictícios. O teste de integração executa o script do Editor no Windows PowerShell.</summary>
public sealed class ComponentesDoKitTestes : IDisposable
{
    [Fact]
    public void falta_do_aplicativo_opcional_nao_e_erro_do_plugin()
    {
        var semAplicativos = new Pecas(null, null);
        var semPlugins = new Pecas("codex.exe", "claude.exe");
        foreach (var (_, dono, analise) in ComponentesDoKit.Plugins)
        {
            Assert.Null(ComponentesDoKit.ProblemaDoPlugin(dono, analise, semAplicativos));
            Assert.NotNull(ComponentesDoKit.ProblemaDoPlugin(dono, analise, semPlugins));
            Assert.NotNull(analise ? OrquestradorAnalise.MotivoDoPlugin(dono, semAplicativos)
                : OrquestradorComparativo.MotivoDoPlugin(dono, semAplicativos));
        }
    }

    readonly string raiz = Path.Combine(Path.GetTempPath(), "pmvni-componentes-" + Guid.NewGuid().ToString("N"));
    string CodexHome => Path.Combine(raiz, "codex");
    string Pmvni => Path.Combine(raiz, "PMVNI");
    string KitLocal => Path.Combine(raiz, "KIT");
    string Fonte => Path.Combine(raiz, "fonte");
    string Scripts => Path.Combine(raiz, "bootstrap");

    public ComponentesDoKitTestes()
    {
        foreach (var d in new[] { CodexHome, Pmvni, KitLocal, Fonte, Scripts }) Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(Scripts, "atualizar-kit.ps1"), "# fictício");
    }

    public void Dispose() { try { Directory.Delete(raiz, true); } catch (IOException) { } }

    OrigensDoKit Origens() => new(CodexHome, null, Pmvni, KitLocal);

    void PluginNoKit(string kit, string plugin, string versao)
    {
        var d = Path.Combine(kit, "01 - PLUGINS", "plugins", plugin, ".codex-plugin");
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "plugin.json"), "{\"name\":\"" + plugin + "\",\"version\":\"" + versao + "\"}");
    }

    [Fact]
    public void Antigravity_le_o_manifesto_na_raiz_do_plugin()
    {
        var pasta = Directory.CreateDirectory(Path.Combine(KitLocal, "01 - PLUGINS", "plugins", "analise-antigravity"));
        File.WriteAllText(Path.Combine(pasta.FullName, "plugin.json"), """{"version":"1.0.3"}""");
        Assert.Equal("1.0.3", ComponentesDoKit.VersaoDoPlugin(KitLocal, "analise-antigravity"));
        // 2026-12-21: o comparativo-antigravity também; os plugins dos outros programas continuam sem o manifesto da raiz.
        foreach (var plugin in new[] { "comparativo-antigravity", "comparativo-claude" })
        {
            var raiz = Directory.CreateDirectory(Path.Combine(KitLocal, "01 - PLUGINS", "plugins", plugin));
            File.WriteAllText(Path.Combine(raiz.FullName, "plugin.json"), """{"version":"1.0.0"}""");
        }
        Assert.Equal("1.0.0", ComponentesDoKit.VersaoDoPlugin(KitLocal, "comparativo-antigravity"));
        Assert.Null(ComponentesDoKit.VersaoDoPlugin(KitLocal, "comparativo-claude"));
    }

    void PmvniKitJson(string fonte) =>
        File.WriteAllText(Path.Combine(CodexHome, "pmvni-kit.json"),
            System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string> { ["kit_root"] = KitLocal, ["fonte"] = fonte }));

    [Fact]
    public void Situacao_pela_versao_instalada_e_disponivel()
    {
        Assert.Equal(SituacaoComponente.AtualizacaoDisponivel, ComponentesDoKit.Comparar("1.1.4", "1.1.5"));
        Assert.Equal(SituacaoComponente.EmDia, ComponentesDoKit.Comparar("1.1.5", "1.1.5"));
        Assert.Equal(SituacaoComponente.EmDia, ComponentesDoKit.Comparar("1.2.0", "1.1.5")); // PC do kit mestre: o instalado pode estar à frente
        Assert.Equal(SituacaoComponente.Ausente, ComponentesDoKit.Comparar(null, "1.1.5"));
        Assert.Equal(SituacaoComponente.NaoVerificado, ComponentesDoKit.Comparar("1.1.5", null));
        Assert.Equal(SituacaoComponente.ComErro, ComponentesDoKit.Comparar("1.1.5", "1.1.5", comErro: true));
        Assert.Equal("Atualização disponível", ComponentesDoKit.TextoSituacao(SituacaoComponente.AtualizacaoDisponivel));
        Assert.Equal("Em dia", ComponentesDoKit.TextoSituacao(SituacaoComponente.EmDia));
        Assert.Equal("Ausente", ComponentesDoKit.TextoSituacao(SituacaoComponente.Ausente));
        Assert.Equal("Não foi possível verificar", ComponentesDoKit.TextoSituacao(SituacaoComponente.NaoVerificado));
    }

    [Fact]
    public async Task Leitura_da_fonte_e_das_versoes_dos_plugins_atuais()
    {
        PmvniKitJson(Fonte);
        PluginNoKit(Fonte, "analise-chatgpt", "1.2.0");
        PluginNoKit(Fonte, "analise", "9.0.0");                                  // o plugin antigo, se ainda estiver na fonte, não conta
        var l = await ComponentesDoKit.LerAsync(Origens());
        Assert.Equal(Fonte, l.Fonte);
        Assert.True(l.FonteAcessivel);
        Assert.Equal(KitLocal, l.KitLocal);
        Assert.Empty(l.Linhas);                                                  // as linhas dos plugins são montadas pela página
        Assert.Equal("1.2.0", ComponentesDoKit.VersaoDoPlugin(Fonte, "analise-chatgpt"));
        Assert.Null(ComponentesDoKit.VersaoDoPlugin(Fonte, "analise-claude"));
        Assert.Equal(new[] { "analise-chatgpt", "analise-claude" }, new[] { ComponentesDoKit.AnaliseChatGpt, ComponentesDoKit.AnaliseClaude }.Select(c => c.Chave));

        var linha = new LinhaComponente(ComponentesDoKit.AnaliseChatGpt, "1.1.5", "1.2.0", ComponentesDoKit.Comparar("1.1.5", "1.2.0"), "", false);
        Assert.Equal("Instalada: 1.1.5 · disponível: 1.2.0", linha.TextoVersoes);
        Assert.Equal("Atualiza o plugin analise-chatgpt no Codex, fora do Editor.", linha.TextoDica);
    }

    [Fact]
    public async Task Fonte_fora_do_alcance_nao_e_erro()
    {
        PmvniKitJson(@"\\servidor-que-nao-existe.invalid\pmvni\KIT");
        var l = await ComponentesDoKit.LerAsync(Origens());
        Assert.False(l.FonteAcessivel);
        Assert.Contains("fora do alcance", l.TextoFonte);
    }

    [Fact]
    public async Task Kit_mestre_usa_o_proprio_kit_como_fonte()
    {
        PmvniKitJson(@"\\servidor-que-nao-existe.invalid\pmvni\KIT");
        File.WriteAllText(Path.Combine(Pmvni, "instalacao.json"), "{\"modo_kit\":\"espelho\",\"kit_root\":\"" + KitLocal.Replace("\\", "\\\\") + "\"}");
        var l = await ComponentesDoKit.LerAsync(Origens());
        Assert.Equal(KitLocal, l.Fonte);
        Assert.True(l.FonteAcessivel);
    }

    [Fact]
    public void Atualizar_o_kit_ou_um_plugin_nao_abre_terminal()
    {
        var chamadas = new List<System.Diagnostics.ProcessStartInfo>();
        var eventos = Path.Combine(Scripts, "progresso & ações.jsonl");
        var texto = ComponentesDoKit.IniciarAtualizacao("analise-chatgpt", [], Scripts, KitLocal, chamadas.Add, eventos);
        var inicio = Assert.Single(chamadas);
        Assert.True(inicio.CreateNoWindow);
        Assert.False(inicio.UseShellExecute);
        Assert.EndsWith("powershell.exe", inicio.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(new[] { "-File", Path.Combine(Scripts, "atualizar-kit.ps1"), "-SomentePlugin", "-KitLocal", KitLocal, "-Eventos", eventos },
            inicio.ArgumentList.TakeLast(7));
        Assert.Contains("analise-chatgpt", texto);

        chamadas.Clear();
        ComponentesDoKit.IniciarAtualizacao("analise-claude", [], Scripts, KitLocal, chamadas.Add);
        Assert.Contains("-Claude", Assert.Single(chamadas).ArgumentList);
        chamadas.Clear();
        Assert.StartsWith("Não achei o instalador do kit", ComponentesDoKit.IniciarAtualizacao(null, [], Scripts, KitLocal, chamadas.Add));
        Assert.Empty(chamadas);
        File.WriteAllText(Path.Combine(KitLocal, ComponentesDoKit.InstaladorDoKit), "fictício");
        Assert.Contains("instalador.ps1", ComponentesDoKit.IniciarAtualizacao(null, [], Scripts, KitLocal, chamadas.Add));
        Assert.Empty(chamadas);
        CriarInstalador(KitLocal);
        ComponentesDoKit.IniciarAtualizacao(null, [], Scripts, KitLocal, chamadas.Add);
        var nativo = Assert.Single(chamadas);
        Assert.Equal(Path.Combine(KitLocal, ComponentesDoKit.InstaladorDoKit), nativo.FileName);
        Assert.Equal(new[] { "atualizar", "--janela" }, nativo.ArgumentList);
        Assert.Empty(Directory.GetFiles(Scripts, "*.cmd"));
    }

    static void CriarInstalador(string pasta)
    {
        var indice = Directory.CreateDirectory(Path.Combine(pasta, "00 - INDICE DO KIT")).FullName;
        File.WriteAllText(Path.Combine(pasta, ComponentesDoKit.InstaladorDoKit), "executável fictício");
        File.WriteAllText(Path.Combine(indice, "instalador.ps1"), "# motor fictício");
    }

    [Theory]
    [InlineData("copia", true)]
    [InlineData("copia", false)]
    [InlineData("local", true)]
    [InlineData("espelho", true)]
    public async Task Atualizar_tudo_abre_uma_janela_com_os_eventos_e_o_registro_da_estacao(string modo, bool copiaCompleta)
    {
        var kit = Path.Combine(raiz, "pasta com espaços & acentos", "Instalação");
        var eventos = Path.Combine(Scripts, "ações & dados.jsonl");
        var cfg = new { modo_kit = modo, kit_root = kit, processos_root = "Processos", fonte = Fonte };
        File.WriteAllText(Path.Combine(Pmvni, "instalacao.json"), System.Text.Json.JsonSerializer.Serialize(cfg));
        PmvniKitJson(Path.Combine(raiz, "origem antiga"));
        if (copiaCompleta) CriarInstalador(kit);
        else CriarInstalador(Fonte);
        var (fonte, local) = ComponentesDoKit.FonteDoKit(Origens());
        Assert.Equal(kit, local);
        Assert.Equal(modo == "copia" ? Fonte : kit, fonte);
        File.Delete(Path.Combine(Scripts, "atualizar-kit.ps1")); // clique completo não depende do PowerShell embutido no Editor
        var chamadas = new List<System.Diagnostics.ProcessStartInfo>();
        var resumo = await ComponentesDoKit.AtualizarAsync(null, [], Scripts, local, chamadas.Add, eventos, Pmvni, fonte);
        var inicio = Assert.Single(chamadas);
        Assert.Contains("janela do instalador", resumo);
        Assert.Equal(Path.Combine(copiaCompleta ? kit : Fonte, ComponentesDoKit.InstaladorDoKit), inicio.FileName);
        Assert.Equal(Path.GetDirectoryName(inicio.FileName), inicio.WorkingDirectory);
        Assert.False(inicio.UseShellExecute);
        Assert.False(inicio.CreateNoWindow);
        Assert.Equal(System.Diagnostics.ProcessWindowStyle.Normal, inicio.WindowStyle);
        Assert.Empty(inicio.Verb);
        var pedido = new Pmvni.Kit.Pedido(inicio.ArgumentList.ToArray());
        Assert.False(pedido.Silencioso);
        Assert.Equal("atualizar", pedido.Modo);
        Assert.Equal(eventos, pedido.Valor("eventos"));
        Assert.Equal(Path.Combine(Pmvni, "instalacao.json"), pedido.Configuracao);
        Assert.Null(pedido.Valor("kit-local"));
        Assert.False(pedido.Tem("sim"));
    }

    [Fact]
    public async Task Copia_com_documentos_redirecionados_prioriza_kit_da_estacao()
    {
        var atual = Path.Combine(Pmvni, "KIT");
        CriarInstalador(atual);
        CriarInstalador(Fonte);
        var cfg = new { modo_kit = "copia", kit_root = KitLocal, processos_root = "Processos", fonte = Fonte };
        File.WriteAllText(Path.Combine(Pmvni, "instalacao.json"), System.Text.Json.JsonSerializer.Serialize(cfg));
        var chamadas = new List<System.Diagnostics.ProcessStartInfo>();
        await ComponentesDoKit.AtualizarAsync(null, [], Scripts, KitLocal, chamadas.Add, pastaPmvni: Pmvni, fonte: Fonte);
        Assert.Equal(atual, Assert.Single(chamadas).WorkingDirectory);
    }

    [Fact]
    public async Task Sem_configuracao_abre_assistente_sem_confirmar_a_instalacao()
    {
        CriarInstalador(Fonte);
        var chamadas = new List<System.Diagnostics.ProcessStartInfo>();
        await ComponentesDoKit.AtualizarAsync(null, [], Scripts, KitLocal, chamadas.Add, pastaPmvni: Pmvni, fonte: Fonte);
        var pedido = new Pmvni.Kit.Pedido(Assert.Single(chamadas).ArgumentList.ToArray());
        Assert.False(pedido.Silencioso);
        Assert.Equal("instalar", pedido.Modo);
        Assert.False(pedido.Tem("sim"));
    }

    [Fact]
    public async Task Nao_inicia_pacote_incompleto_nem_repete_ao_windows_bloquear()
    {
        var chamadas = new List<System.Diagnostics.ProcessStartInfo>();
        var msg = await ComponentesDoKit.AtualizarAsync(null, [], Scripts, KitLocal, chamadas.Add, pastaPmvni: Pmvni, fonte: Fonte);
        Assert.Empty(chamadas);
        Assert.Contains(KitLocal, msg);
        Assert.Contains(Fonte, msg);
        CriarInstalador(KitLocal);
        CriarInstalador(Fonte);
        await Assert.ThrowsAsync<System.ComponentModel.Win32Exception>(() => ComponentesDoKit.AtualizarAsync(null, [], Scripts, KitLocal,
            p => { chamadas.Add(p); throw new System.ComponentModel.Win32Exception(5); }, pastaPmvni: Pmvni, fonte: Fonte));
        Assert.Single(chamadas);
    }

    [Fact]
    public void Fim_do_instalador_e_nova_tentativa_na_mesma_janela()
    {
        var arquivo = Path.Combine(Scripts, "eventos.jsonl");
        var leitor = new AndamentoDoKit(arquivo);
        File.WriteAllText(arquivo, "{\"t\":\"inicio\"}\n{\"t\":\"fim\",\"codigo\":41}\n");
        Assert.True(leitor.Ler());
        Assert.Equal(41, leitor.CodigoFinal);
        File.WriteAllText(arquivo, "{\"t\":\"inicio\"}\n");
        Assert.True(leitor.Ler());
        Assert.Null(leitor.CodigoFinal);
        File.AppendAllText(arquivo, "{\"t\":\"fim\",\"codigo\":0}\n");
        Assert.True(leitor.Ler());
        Assert.Equal(0, leitor.CodigoFinal);
        Assert.Equal("0", AndamentoDoKit.ConfirmarTermino(arquivo));
        File.WriteAllText(arquivo, "{\"t\":\"inicio\"}\n{\"t\":\"fim\",\"codigo\":4}\n");
        Assert.Equal("4", AndamentoDoKit.ConfirmarTermino(arquivo));
        File.WriteAllText(arquivo, "{\"t\":\"inicio\"}\n");
        Assert.Equal("sem-confirmacao", AndamentoDoKit.ConfirmarTermino(arquivo));
    }

    /// <summary>2026-12-06: os plugins do comparativo têm o próprio cartão e atualizam pelo mesmo modo do instalador da IA dona
    /// (plugins-chatgpt ou plugins-claude, que reinstala todos os plugins daquela IA).</summary>
    [Fact]
    public void Plugins_do_comparativo_atualizam_pelo_modo_da_ia()
    {
        Assert.Equal(new[] { "analise-chatgpt", "analise-claude", "comparativo-chatgpt", "comparativo-claude" },
            ComponentesDoKit.Plugins.Select(p => p.Componente.Chave));
        Assert.Equal(new[] { true, true, false, false }, ComponentesDoKit.Plugins.Select(p => p.Analise));
        Assert.Equal(OrigemComponente.PluginNoCodex, ComponentesDoKit.ComparativoChatGpt.Origem);
        Assert.Equal(OrigemComponente.PluginNoClaude, ComponentesDoKit.ComparativoClaude.Origem);
        Assert.Equal(ComponentesDoKit.Plugins.Count, ComponentesDoKit.Plugins.Select(p => p.Componente.Id).Distinct().Count());

        var chamadas = new List<System.Diagnostics.ProcessStartInfo>();
        var texto = ComponentesDoKit.IniciarAtualizacao("comparativo-chatgpt", [], Scripts, KitLocal, chamadas.Add);
        var args = Assert.Single(chamadas).ArgumentList;
        Assert.Contains("-SomentePlugin", args);
        Assert.DoesNotContain("-Claude", args);
        Assert.Contains("comparativo-chatgpt", texto);
        chamadas.Clear();
        ComponentesDoKit.IniciarAtualizacao("comparativo-claude", [], Scripts, KitLocal, chamadas.Add);
        Assert.Contains("-Claude", Assert.Single(chamadas).ArgumentList);

        var linha = new LinhaComponente(ComponentesDoKit.ComparativoClaude, "1.0.0", "1.0.0", ComponentesDoKit.Comparar("1.0.0", "1.0.0"), "", false);
        Assert.Equal(SituacaoComponente.EmDia, linha.Situacao);
        Assert.Equal("Atualiza os plugins do Claude Code (analise-claude e comparativo-claude), fora do Editor.", linha.TextoDica);
    }

    [Fact]
    public async Task Com_analise_em_andamento_nada_e_iniciado()
    {
        var chamadas = 0;
        foreach (var parte in new[] { "analise-chatgpt", "analise-claude", "comparativo-chatgpt", "comparativo-claude", null })
        {
            var texto = ComponentesDoKit.IniciarAtualizacao(parte, ["2026-00123"], Scripts, KitLocal, _ => chamadas++);
            Assert.Equal(AtualizacaoKit.AvisoAnaliseEmAndamento(["2026-00123"]), texto);
        }
        Assert.Equal(AtualizacaoKit.AvisoAnaliseEmAndamento(["2026-00123"]),
            await ComponentesDoKit.AtualizarAsync(null, ["2026-00123"], Scripts, KitLocal, _ => chamadas++));
        Assert.Equal(0, chamadas);
        Assert.Empty(Directory.GetFiles(Scripts, "*.cmd"));
    }

    [Fact]
    public void Verificacao_automatica_ao_abrir_roda_sem_janela_e_sem_publicar()
    {
        Assert.Null(ComponentesDoKit.InicioAutomatico([], Scripts, KitLocal, Pmvni, out var semKit));
        Assert.Contains("ainda não foi instalado", semKit);

        File.WriteAllText(Path.Combine(Pmvni, "instalacao.json"), "{}");
        Assert.Null(ComponentesDoKit.InicioAutomatico(["2026-00123"], Scripts, KitLocal, Pmvni, out var comAnalise));
        Assert.NotEmpty(comAnalise);

        var inicio = ComponentesDoKit.InicioAutomatico([], Scripts, KitLocal, Pmvni, out _);
        Assert.NotNull(inicio);
        Assert.True(inicio.CreateNoWindow);
        Assert.False(inicio.UseShellExecute);
        Assert.EndsWith("powershell.exe", inicio.FileName, StringComparison.OrdinalIgnoreCase);
        var args = inicio.ArgumentList.ToList();
        Assert.Contains("-Automatico", args);
        Assert.Contains("-NonInteractive", args);
        Assert.Equal(Path.Combine(Scripts, "atualizar-kit.ps1"), args[args.IndexOf("-File") + 1]);
        Assert.Equal(KitLocal, args[args.IndexOf("-KitLocal") + 1]);
        Assert.Equal(Pmvni, args[args.IndexOf("-PastaPmvni") + 1]);

        foreach (var normal in new[] { 0, 4, 10, 41 }) Assert.True(ComponentesDoKit.CodigoAutomaticoNormal(normal));
        foreach (var erro in new[] { 1, 2, 42, -1 }) Assert.False(ComponentesDoKit.CodigoAutomaticoNormal(erro));
    }

    [Fact]
    public void Script_automatico_passa_nao_interativo_e_sem_espelho_ao_instalador()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "Pmvni.App"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var texto = File.ReadAllText(Path.Combine(dir, "src", "Pmvni.App", "Recursos", "atualizar-kit.ps1"));
        Assert.Contains("[switch]$Automatico", texto);
        Assert.Contains("@('--nao-interativo', '--sem-espelho')", texto);
        Assert.Contains("atualizar --sem-pausa --pasta-local $PastaPmvni @extras", texto);
    }

    [Fact]
    public async Task PowerShell_51_sem_eventos_recebe_so_os_seis_argumentos_da_atualizacao_automatica()
    {
        if (!OperatingSystem.IsWindows()) return;
        File.WriteAllText(Path.Combine(Pmvni, "instalacao.json"),
            JsonSerializer.Serialize(new { modo_kit = "copia", fonte = Fonte, kit_root = KitLocal }));
        var motor = Directory.CreateDirectory(Path.Combine(Fonte, "00 - INDICE DO KIT"));
        // Registre a lista inteira, inclusive um eventual argumento nulo após --sem-espelho.
        File.WriteAllText(Path.Combine(motor.FullName, "instalador.ps1"), """
            $estado = Join-Path $PSScriptRoot '..\..\PMVNI\estado.json'
            @{ modo = $args[0]; situacao = 'CONCLUIDO'; argumentos = $args; versao = $PSVersionTable.PSVersion.ToString(2) } |
                ConvertTo-Json | Set-Content -LiteralPath $estado -Encoding UTF8
            exit 0
            """);

        var recursos = Path.Combine(Path.GetDirectoryName(Ambiente.PastaTestes)!, "src", "Pmvni.App", "Recursos");
        var inicio = ComponentesDoKit.InicioAutomatico([], recursos, KitLocal, Pmvni, out var motivo);
        Assert.True(inicio is not null, motivo);
        Assert.False(inicio.Environment.ContainsKey("PSModulePath"));
        inicio.RedirectStandardError = true;
        using var processo = ProcessoInterno.Iniciar(inicio);
        var erro = processo.StandardError.ReadToEndAsync();
        await processo.Processo.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(processo.Processo.ExitCode == 0, await erro);
        using var resultado = JsonDocument.Parse(File.ReadAllText(Path.Combine(Pmvni, "estado.json")));
        var estado = resultado.RootElement;
        Assert.Equal("5.1", estado.GetProperty("versao").GetString());
        Assert.Equal("atualizar", estado.GetProperty("modo").GetString());
        Assert.Equal("CONCLUIDO", estado.GetProperty("situacao").GetString());
        Assert.Equal(new[] { "atualizar", "--sem-pausa", "--pasta-local", Pmvni, "--nao-interativo", "--sem-espelho" },
            estado.GetProperty("argumentos").EnumerateArray().Select(a => a.GetString()));
    }

    [Fact]
    public void Ultima_execucao_da_tarefa_pelo_estado_json()
    {
        var t = ComponentesDoKit.TextoDaTarefa("{\"modo\":\"atualizar\",\"atualizado\":\"2026-11-21T10:15:00\",\"situacao\":\"CONCLUIDO\"}", true);
        Assert.StartsWith("Última execução do instalador do kit: 21/11/2026 às 10:15 (atualizar) · concluída sem pendências.", t);
        Assert.Contains("mantém o kit sempre atualizado", t);
        // Sem a tarefa (ou sem como conferir), o cartão não afirma que ela roda sozinha.
        Assert.Contains("A atualização automática não está configurada neste computador", ComponentesDoKit.TextoDaTarefa(null, false));
        Assert.DoesNotContain("roda sozinha", ComponentesDoKit.TextoDaTarefa(null, false));
        Assert.DoesNotContain("roda sozinha", ComponentesDoKit.TextoDaTarefa(null, null));
        Assert.Contains("fonte do kit estava fora do alcance", ComponentesDoKit.TextoDaTarefa("{\"situacao\":\"SEM_FONTE\"}", true));
        // O instalador grava situacao ADIADO, adiado_processo e adiado_desde (Adiar-Se-Analise, código 4).
        Assert.Contains("adiada: havia análise em andamento em 2026-00123, desde 21/11/2026 às 09:40",
            ComponentesDoKit.TextoDaTarefa("{\"situacao\":\"ADIADO\",\"adiado_processo\":\"2026-00123\",\"adiado_desde\":\"2026-11-21T09:40:00\"}", true));
        Assert.StartsWith("O instalador do kit ainda não registrou", ComponentesDoKit.TextoDaTarefa(null, true));
        Assert.StartsWith("O instalador do kit ainda não registrou", ComponentesDoKit.TextoDaTarefa("não é json", true));
        // 2026-11-29: tarefa desativada (no Agendador ou no estado.json) ou última execução que não terminou: o cartão não diz que ela mantém o kit em dia.
        const string concluido = "{\"modo\":\"atualizar\",\"atualizado\":\"2026-11-21T10:15:00\",\"situacao\":\"CONCLUIDO\"}";
        Assert.Contains("está desativada", ComponentesDoKit.TextoDaTarefa(concluido, true, tarefaAtiva: false));
        Assert.DoesNotContain("mantém o kit", ComponentesDoKit.TextoDaTarefa(concluido, true, tarefaAtiva: false));
        Assert.Contains("está desativada", ComponentesDoKit.TextoDaTarefa("{\"situacao\":\"CONCLUIDO\",\"tarefa_ativa\":false}", true));
        Assert.Contains("está desativada", ComponentesDoKit.TextoDaTarefa("{\"situacao\":\"CONCLUIDO\",\"tarefa\":{\"ativa\":false}}", true));
        Assert.DoesNotContain("mantém o kit", ComponentesDoKit.TextoDaTarefa("{\"situacao\":\"FALHOU\"}", true, tarefaAtiva: true));
        Assert.DoesNotContain("mantém o kit", ComponentesDoKit.TextoDaTarefa(null, true));
        Assert.Contains("mantém o kit", ComponentesDoKit.TextoDaTarefa(concluido, true, tarefaAtiva: true));
    }

    [Fact]
    public void Codigos_de_saida_seguem_a_tabela_do_instalador_do_kit()
    {
        Assert.Contains("concluída com pendências", ComponentesDoKit.TextoDoCodigo("10"));
        Assert.Contains("fora do alcance", ComponentesDoKit.TextoDoCodigo("41"));
        Assert.Contains("inválido", ComponentesDoKit.TextoDoCodigo("42"));
        Assert.Contains("adiada", ComponentesDoKit.TextoDoCodigo("4"));
        Assert.Contains("falhou", ComponentesDoKit.TextoDoCodigo("1"));
        Assert.Contains("cancelada", ComponentesDoKit.TextoDoCodigo("3"));
        Assert.Contains("código 77", ComponentesDoKit.TextoDoCodigo("77"));
        // O script do Editor usa a mesma tabela e nada mais (o antigo 43 virou 1; pendências, 10).
        var script = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Ambiente.PastaTestes)!, "src", "Pmvni.App", "Recursos", "atualizar-kit.ps1"));
        Assert.DoesNotContain("exit 43", script);
        Assert.DoesNotContain("esta??o", script);
        Assert.Contains("PENDENCIAS = 10", script);
        Assert.Contains("SEM_FONTE = 41", script);
    }

    [Fact]
    public void Componente_que_o_script_nao_conhece_nao_gera_cmd()
    {
        var chamadas = 0;
        Assert.Contains("junto com o kit inteiro", ComponentesDoKit.IniciarAtualizacao("outro-componente", [], Scripts, KitLocal, _ => chamadas++));
        Assert.Equal(0, chamadas);
        Assert.DoesNotContain(Directory.GetFiles(Scripts, "*.cmd"), f => File.ReadAllText(f).Contains("-Componente"));
    }

    /// <summary>Nenhum texto do Editor (literais de texto do C# e atributos do XAML do App e dos Agentes) usa mais os nomes antigos dos plugins:
    /// "análise pro"/"análise Google" ou "analise-pro"/"analise-google" só valem como nome de pasta de controle (<c>.pmvni-ai\analise-pro</c>, a
    /// constante da pasta e a lista das pastas).</summary>
    [Fact]
    public void Nenhum_texto_com_os_nomes_antigos_dos_plugins()
    {
        var raizRepo = new DirectoryInfo(AppContext.BaseDirectory);
        while (raizRepo is not null && !File.Exists(Path.Combine(raizRepo.FullName, "EditorRelatoriosPMVNI.sln"))) raizRepo = raizRepo.Parent;
        Assert.NotNull(raizRepo);
        var antigo = new System.Text.RegularExpressions.Regex(@"an[aá]lise[ -](pro|google)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var literal = new System.Text.RegularExpressions.Regex(@"""(?:[^""\\\r\n]|\\.)*""");
        var sobras = new List<string>();
        foreach (var projeto in new[] { "Pmvni.App", "Pmvni.Agentes" })
            foreach (var arquivo in Directory.EnumerateFiles(Path.Combine(raizRepo!.FullName, "src", projeto), "*.*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(raizRepo.FullName, arquivo);
                var ext = Path.GetExtension(arquivo);
                if (ext is not (".cs" or ".xaml") || rel.Contains(@"\obj\") || rel.Contains(@"\bin\")) continue;
                var texto = File.ReadAllText(arquivo);
                if (ext == ".xaml") texto = System.Text.RegularExpressions.Regex.Replace(texto, "<!--.*?-->", "", System.Text.RegularExpressions.RegexOptions.Singleline);
                var n = 0;
                foreach (var linha in texto.Split('\n'))
                {
                    n++;
                    if (linha.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                    foreach (System.Text.RegularExpressions.Match m in literal.Matches(linha))
                    {
                        var v = m.Value.Trim('"');
                        if (!antigo.IsMatch(v)) continue;
                        // Nome de pasta de controle: o nome sozinho ou dentro de um caminho .pmvni-ai.
                        if (v is "analise-pro" or "analise-google" || v.Contains(".pmvni-ai", StringComparison.Ordinal)) continue;
                        sobras.Add(rel + ":" + n + ": " + v);
                    }
                }
            }
        Assert.True(sobras.Count == 0, "Textos com os nomes antigos dos plugins:\n" + string.Join("\n", sobras));
    }

    [Fact]
    public void Titulos_dos_cartoes_com_os_plugins_atuais()
    {
        foreach (var p in Provedores.Ativos)
        {
            Assert.DoesNotContain("análise pro", TextosAgentes.Titulo(p));
            Assert.DoesNotContain("análise Google", TextosAgentes.Titulo(p));
        }
        Assert.Contains("analise-chatgpt", TextosAgentes.Titulo(Provedor.ChatGpt));
        Assert.Contains("analise-claude", TextosAgentes.Titulo(Provedor.Claude));
    }
}
