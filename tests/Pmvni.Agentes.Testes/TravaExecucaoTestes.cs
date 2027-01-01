using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>Uma execução por processo (desenho §12.7) e o registro da execução (§12.10).</summary>
public class TravaExecucaoTestes
{
    static string Lock(string pasta) => Path.Combine(ControlesDoProcesso.Diretorio(pasta, "editor"), "execucao.lock");

    sealed class TempoSimulado : TimeProvider
    {
        public long Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Ticks;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + TimeSpan.FromTicks(Ticks);
    }

    [Fact]
    public void Espera_e_retorno_no_mesmo_lote_usam_o_relogio_da_origem()
    {
        var tempo = new TempoSimulado();
        var relogio = new RelogioAnalise(TimeSpan.Zero, tempo);
        var lotes = new List<LoteProgresso>();
        var progresso = new ProgressoAgrupado(lotes.Add, TimeSpan.FromHours(1), relogio: relogio);
        void Informar(string codigo) => progresso.Report(new(null, new(codigo, null, null, null, null, null, null, [])));
        tempo.Ticks += TimeSpan.FromMinutes(2).Ticks;
        Informar("AGUARDANDO_CONTA");
        tempo.Ticks += TimeSpan.FromHours(2).Ticks;
        Informar("EM_ANDAMENTO");
        tempo.Ticks += TimeSpan.FromMinutes(1).Ticks;
        Assert.Empty(lotes);
        progresso.Dispose();
        tempo.Ticks += TimeSpan.FromMinutes(10).Ticks;
        Assert.Equal("EM_ANDAMENTO", Assert.Single(lotes).Situacao!.Codigo);
        Assert.Equal(TimeSpan.FromMinutes(3), relogio.TempoAtivo);
        Assert.Equal(TimeSpan.FromMinutes(123), relogio.TempoDecorrido);
    }

    [Fact]
    public void Gravacao_tardia_do_tempo_preserva_o_estado_da_tentativa_mais_nova()
    {
        using var teste = Ambiente.PastaDeTeste("tempo-tardio");
        var pasta = Ambiente.NovoProcesso(teste).Pasta;
        using var antiga = RegistroExecucao.Criar(pasta, Provedor.ChatGpt, DateTime.Now);
        antiga.Atualizar(o => o["situacao"] = "interrompida");
        antiga.GravarTempoAtivo(TimeSpan.FromMinutes(2));
        using var nova = RegistroExecucao.Abrir(antiga.Pasta, pasta);
        nova.Atualizar(o => o["situacao"] = "em_andamento");
        nova.GravarTempoAtivo(TimeSpan.FromMinutes(3));
        var arquivo = Path.Combine(nova.Pasta, "execucao.json");
        var esperado = File.ReadAllBytes(arquivo);
        antiga.GravarTempoAtivo(TimeSpan.FromHours(1));
        Assert.Equal(esperado, File.ReadAllBytes(arquivo));
        Assert.Equal(TimeSpan.FromMinutes(3), nova.TempoAtivoGravado);
    }

    [Fact]
    public void Confirmacao_de_um_relatorio_antigo_nao_conclui_a_tentativa_mais_nova()
    {
        using var teste = Ambiente.PastaDeTeste("entrega-tardia");
        var pasta = Ambiente.NovoProcesso(teste).Pasta;
        using var antiga = RegistroExecucao.Criar(pasta, Provedor.ChatGpt, DateTime.Now);
        var entrega = new EntregaDoDiario("a", "arquivo.rpmvni", new string('a', 64));
        antiga.Atualizar(o =>
        {
            o["situacao"] = "aguardando_abertura";
            o["diario_entrega"] = entrega.Tentativa;
            o["document"] = entrega.Documento;
            o["sha256_entrega"] = entrega.Sha256;
        });
        using var nova = RegistroExecucao.Abrir(antiga.Pasta, pasta);
        nova.Atualizar(o => o["diario_entrega"] = "b");
        Assert.False(antiga.ConfirmarEntrega(entrega, "concluida"));
        Assert.False(nova.ConfirmarEntrega(entrega, "concluida"));
        Assert.True(nova.ConfirmarEntrega(entrega with { Tentativa = "b" }, "concluida"));
        Assert.Equal("concluida", JsonNode.Parse(RegistroExecucao.LerTextoDaExecucao(nova.Pasta))!["situacao"]!.ToString());
    }

    [Fact]
    public void Retomada_exclui_pausa_mesmo_apos_reabrir_o_registro()
    {
        using var teste = Ambiente.PastaDeTeste("tempo-retomada");
        var pasta = Ambiente.NovoProcesso(teste).Pasta;
        var tempo = new TempoSimulado();
        string caminho;
        using (var registro = RegistroExecucao.Criar(pasta, Provedor.ChatGpt, DateTime.Now))
        {
            caminho = registro.Pasta;
            var relogio = new RelogioAnalise(registro.TempoAtivoGravado, tempo);
            tempo.Ticks += TimeSpan.FromMinutes(2).Ticks;
            relogio.Parar();
            tempo.Ticks += TimeSpan.FromHours(4).Ticks;
            registro.GravarTempoAtivo(relogio.TempoAtivo);
        }
        using var retomado = RegistroExecucao.Abrir(caminho, pasta);
        var segundo = new RelogioAnalise(retomado.TempoAtivoGravado, tempo, DateTimeOffset.UnixEpoch);
        tempo.Ticks += TimeSpan.FromMinutes(3).Ticks;
        Assert.Equal(TimeSpan.FromMinutes(5), segundo.TempoAtivo);
        Assert.Equal(TimeSpan.FromHours(4) + TimeSpan.FromMinutes(5), segundo.TempoDecorrido);
        segundo.Parar();
        retomado.GravarTempoAtivo(segundo.TempoAtivo);
        tempo.Ticks += TimeSpan.FromHours(1).Ticks;
        using var terceiraAbertura = RegistroExecucao.Abrir(caminho, pasta);
        var terceiro = new RelogioAnalise(terceiraAbertura.TempoAtivoGravado, tempo, DateTimeOffset.UnixEpoch);
        tempo.Ticks += TimeSpan.FromMinutes(2).Ticks;
        Assert.Equal(TimeSpan.FromMinutes(7), terceiro.TempoAtivo);
        Assert.Equal(TimeSpan.FromHours(5) + TimeSpan.FromMinutes(7), terceiro.TempoDecorrido);
        Assert.Equal(TimeSpan.FromHours(4) + TimeSpan.FromMinutes(5), segundo.TempoDecorrido);
        terceiro.EmEspera(true);
        tempo.Ticks += TimeSpan.FromMinutes(20).Ticks;
        terceiro.EmEspera(false);
        tempo.Ticks += TimeSpan.FromMinutes(1).Ticks;
        terceiro.Parar();
        Assert.Equal(TimeSpan.FromMinutes(8), terceiro.TempoAtivo);
        Assert.Equal(TimeSpan.FromHours(5) + TimeSpan.FromMinutes(28), terceiro.TempoDecorrido);
    }

    [Fact]
    public void uma_execucao_por_processo()
    {
        using var t = Ambiente.PastaDeTeste("trava");
        var pasta = Ambiente.NovoProcesso(t).Pasta;
        Assert.False(TravaExecucao.EmAndamento(pasta));

        var primeira = TravaExecucao.Tentar(pasta, Provedor.ChatGpt);
        Assert.NotNull(primeira);
        Assert.True(TravaExecucao.EmAndamento(pasta));
        Assert.Null(TravaExecucao.Tentar(pasta, Provedor.Claude));        // a segunda, de qualquer provedor, não passa
        Assert.Null(TravaExecucao.Tentar(pasta, Provedor.ChatGpt));

        // Outro processo é outro caso.
        var outro = Pmvni.Revisao.CriacaoProcesso.Criar(Path.Combine(t, "processos"), 2, 2099, "Beltrano").Processo.Pasta;   // a raiz já existe (do primeiro)
        using (TravaExecucao.Tentar(outro, Provedor.Claude)!) Assert.True(TravaExecucao.EmAndamento(outro));

        primeira!.Dispose();
        Assert.False(File.Exists(Lock(pasta)));
        Assert.False(TravaExecucao.EmAndamento(pasta));
        using var depois = TravaExecucao.Tentar(pasta, Provedor.Claude);       // livre de novo
        Assert.NotNull(depois);
        primeira.Dispose();                                                    // Dispose repetido não apaga a trava dos outros
        Assert.True(File.Exists(Lock(pasta)));
    }

    [Fact]
    public void leitor_que_impediu_exclusao_nao_bloqueia_retomada_ate_reiniciar_editor()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var t = Ambiente.PastaDeTeste("trava-leitor");
        var pasta = Ambiente.NovoProcesso(t).Pasta;
        using var primeira = TravaExecucao.Tentar(pasta, Provedor.ChatGpt);
        Assert.NotNull(primeira);
        Assert.True(TravaExecucao.EmAndamento(pasta));
        using (File.OpenRead(Lock(pasta)))
        {
            primeira.Dispose();
            Assert.True(File.Exists(Lock(pasta)));
        }
        Assert.False(TravaExecucao.EmAndamento(pasta));
        using var segunda = TravaExecucao.Tentar(pasta, Provedor.Claude);
        Assert.NotNull(segunda);
        Assert.True(TravaExecucao.EmAndamento(pasta));
        Assert.Null(TravaExecucao.Tentar(pasta, Provedor.ChatGpt));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void preserva_trava_legada_ou_sem_guarda_com_pid_vivo(bool legada)
    {
        using var t = Ambiente.PastaDeTeste("trava-antiga-viva");
        var pasta = Ambiente.NovoProcesso(t).Pasta;
        var caminho = legada ? Path.Combine(ControlesDoProcesso.Legado(pasta, "editor"), "execucao.lock") : Lock(pasta);
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        var dados = new JsonObject { ["pid"] = Environment.ProcessId, ["maquina"] = Environment.MachineName };
        if (legada) dados["handle_compartilhado"] = true;
        File.WriteAllText(caminho, dados.ToJsonString());
        Assert.True(TravaExecucao.EmAndamento(pasta));
        Assert.Null(TravaExecucao.Tentar(pasta, Provedor.ChatGpt));
        Assert.True(File.Exists(caminho));
    }

    [Fact]
    public void pid_de_outra_estacao_nao_e_procurado_neste_pc()
    {
        using var t = Ambiente.PastaDeTeste("trava-estacao");
        var pasta = Ambiente.NovoProcesso(t).Pasta;
        Directory.CreateDirectory(Path.GetDirectoryName(Lock(pasta))!);
        var json = new JsonObject { ["maquina"] = Environment.MachineName + "-outra", ["pid"] = int.MaxValue, ["handle_compartilhado"] = true };
        File.WriteAllText(Lock(pasta), json.ToJsonString());
        Assert.True(TravaExecucao.EmAndamento(pasta));
        Assert.Null(TravaExecucao.Tentar(pasta, Provedor.Claude));
    }

    [Fact]
    public void conteudo_da_trava_tem_pid_provedor_e_inicio()
    {
        using var t = Ambiente.PastaDeTeste("trava-conteudo");
        var pasta = Ambiente.NovoProcesso(t).Pasta;
        using var trava = TravaExecucao.Tentar(pasta, Provedor.Claude)!;
        var json = JsonNode.Parse(File.ReadAllText(Lock(pasta)))!.AsObject();
        Assert.Equal(Environment.ProcessId, json["pid"]!.GetValue<int>());
        Assert.Equal("claude", json["provedor"]!.GetValue<string>());
        Assert.True(DateTimeOffset.TryParse(json["inicio"]!.GetValue<string>(), out _));
    }

    [Fact]
    public void trava_com_pid_morto_e_substituida()
    {
        using var t = Ambiente.PastaDeTeste("trava-morta");
        var pasta = Ambiente.NovoProcesso(t).Pasta;
        Directory.CreateDirectory(Path.GetDirectoryName(Lock(pasta))!);
        var morto = ProcessoMorto();
        File.WriteAllText(Lock(pasta), new JsonObject { ["pid"] = morto, ["provedor"] = "chatgpt", ["inicio"] = DateTimeOffset.UtcNow.ToString("o") }.ToJsonString());
        Assert.False(TravaExecucao.EmAndamento(pasta));
        using var nova = TravaExecucao.Tentar(pasta, Provedor.Claude);
        Assert.NotNull(nova);
        Assert.Equal(Environment.ProcessId, JsonNode.Parse(File.ReadAllText(Lock(pasta)))!["pid"]!.GetValue<int>());
    }

    [Fact]
    public void trava_ilegivel_e_antiga_e_abandonada()
    {
        using var t = Ambiente.PastaDeTeste("trava-ilegivel");
        var pasta = Ambiente.NovoProcesso(t).Pasta;
        Directory.CreateDirectory(Path.GetDirectoryName(Lock(pasta))!);
        File.WriteAllText(Lock(pasta), "lixo");
        File.SetLastWriteTimeUtc(Lock(pasta), DateTime.UtcNow.AddMinutes(-5));
        using var nova = TravaExecucao.Tentar(pasta, Provedor.ChatGpt);
        Assert.NotNull(nova);
    }

    /// <summary>Pid que já existiu e morreu: o do agente falso depois de terminar.</summary>
    static int ProcessoMorto()
    {
        var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Ambiente.AgenteFalso, "--version") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return p.Id;
    }

    [Fact]
    public void registro_da_execucao()
    {
        using var t = Ambiente.PastaDeTeste("registro");
        var pasta = Ambiente.NovoProcesso(t).Pasta;
        var agora = new DateTime(2026, 11, 15, 14, 32, 5);
        var r = RegistroExecucao.Criar(pasta, Provedor.ChatGpt, agora);
        Assert.Equal(Path.Combine(ControlesDoProcesso.Diretorio(pasta, "editor"), "2026-11-15_143205-chatgpt"), r.Pasta);
        Assert.True(Directory.Exists(r.Pasta));

        // Repetida no mesmo segundo: _2, _3.
        Assert.EndsWith("2026-11-15_143205-chatgpt_2", RegistroExecucao.Criar(pasta, Provedor.ChatGpt, agora).Pasta);
        Assert.EndsWith("2026-11-15_143205-chatgpt_3", RegistroExecucao.Criar(pasta, Provedor.ChatGpt, agora).Pasta);
        Assert.EndsWith("2026-11-15_143205-claude", RegistroExecucao.Criar(pasta, Provedor.Claude, agora).Pasta);

        r.GravarPedido("Pedido com acentuação: ção\nsegunda linha");
        Assert.Equal("Pedido com acentuação: ção\nsegunda linha", File.ReadAllText(Path.Combine(r.Pasta, "pedido.md")));
        Assert.False(File.ReadAllBytes(Path.Combine(r.Pasta, "pedido.md")).Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }), "sem BOM");

        r.GravarAnexos(new[]
        {
            new Pmvni.Revisao.ArquivoArquivado(@"D:\a\planta.pdf", @"PROJETO\INICIAL\planta.pdf", "abc", 10, false),
            new Pmvni.Revisao.ArquivoArquivado(@"D:\a\req.pdf", @"DOCUMENTOS\req.pdf", "def", 20, true),
        });
        using (var retomado = RegistroExecucao.Abrir(r.Pasta, pasta))
        {
            retomado.GravarPedido("");
            retomado.GravarAnexos([]);
        }
        Assert.Equal("Pedido com acentuação: ção\nsegunda linha", File.ReadAllText(Path.Combine(r.Pasta, "pedido.md")));
        var anexos = JsonNode.Parse(File.ReadAllText(Path.Combine(r.Pasta, "anexos.json")))!.AsArray();
        Assert.Equal(2, anexos.Count);
        Assert.Equal(("planta.pdf", @"PROJETO\INICIAL\planta.pdf", "abc", 10L, "COPIADO"),
            (anexos[0]!["origem"]!.GetValue<string>(), anexos[0]!["destino"]!.GetValue<string>(), anexos[0]!["sha256"]!.GetValue<string>(), anexos[0]!["tamanho"]!.GetValue<long>(), anexos[0]!["situacao"]!.GetValue<string>()));
        Assert.Equal("JA_ARQUIVADO", anexos[1]!["situacao"]!.GetValue<string>());

        r.AcrescentarSaida("{\"a\":1}");
        r.AcrescentarSaida("segunda");
        r.AcrescentarErro("erro 1");
        r.AcrescentarSituacao("{\"situacao\":\"EM_ANDAMENTO\"}");
        r.Descarregar();
        Assert.Equal(new[] { "{\"a\":1}", "segunda" }, File.ReadAllLines(Path.Combine(r.Pasta, "saida.jsonl")));
        Assert.Equal(new[] { "erro 1" }, File.ReadAllLines(Path.Combine(r.Pasta, "erros.txt")));
        Assert.Equal(new[] { "{\"situacao\":\"EM_ANDAMENTO\"}" }, File.ReadAllLines(Path.Combine(r.Pasta, "situacoes.jsonl")));
        r.Dispose();
    }

    [Fact]
    public void retomada_com_registro_bloqueado_preserva_o_historico()
    {
        using var teste = Ambiente.PastaDeTeste("retomada-bloqueada");
        var alvo = Ambiente.NovoProcesso(teste);
        var processo = alvo.Pasta;
        using var registro = RegistroExecucao.Criar(processo, Provedor.Claude, DateTime.Now);
        registro.GravarTempoAtivo(TimeSpan.FromMinutes(7));
        var arquivo = Path.Combine(registro.Pasta, "execucao.json");
        var original = File.ReadAllBytes(arquivo);
        using (File.Open(arquivo, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var erro = Record.Exception(() => { using var tentativa = RegistroExecucao.Abrir(registro.Pasta, processo); });
            Assert.True(erro is IOException or UnauthorizedAccessException, "Registro bloqueado deve impedir a retomada.");
        }
        Assert.Equal(original, File.ReadAllBytes(arquivo));
        using var retomado = RegistroExecucao.Abrir(registro.Pasta, processo);
        Assert.Equal(TimeSpan.FromMinutes(7), retomado.TempoAtivoGravado);
    }

    [Fact]
    public async Task execucao_json_e_sempre_json_valido()
    {
        using var t = Ambiente.PastaDeTeste("registro-atomico");
        var pasta = Ambiente.NovoProcesso(t).Pasta;
        using var r = RegistroExecucao.Criar(pasta, Provedor.Claude, new DateTime(2026, 11, 15, 8, 0, 0));
        var caminho = Path.Combine(r.Pasta, "execucao.json");
        r.Atualizar(o => o["provedor"] = "claude");
        Assert.Equal("claude", JsonNode.Parse(File.ReadAllText(caminho))!["provedor"]!.GetValue<string>());

        using var parar = new CancellationTokenSource();
        var leituras = 0;
        // O pool pode estar ocupado com outras suítes. Sincronize pelo
        // conteúdo lido, inclusive durante a série de trocas atômicas.
        var inicio = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var naSerie = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var leitor = Task.Factory.StartNew(() =>
        {
            while (!parar.IsCancellationRequested)
            {
                try
                {
                    var texto = RegistroExecucao.LerTextoDaExecucao(r.Pasta);
                    var dados = JsonNode.Parse(texto)!.AsObject();
                    if (dados["contador"] is JsonValue contador)
                    {
                        var i = contador.GetValue<int>();
                        Assert.Equal(5000 + i, dados["texto"]!.GetValue<string>().Length);
                        if (i < 299) naSerie.TrySetResult();
                    }
                    inicio.TrySetResult();
                    leituras++;
                }
                catch (IOException) { /* o Windows pode negar a abertura no instante da troca; o conteúdo lido nunca é parcial */ }
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            await inicio.Task.WaitAsync(TimeSpan.FromSeconds(10));
            for (var i = 0; i < 300; i++)
            {
                r.Atualizar(o => { o["contador"] = i; o["texto"] = new string('x', 5000 + i); });
                if (i == 149) await naSerie.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }
        finally
        {
            parar.Cancel();
            await leitor;
        }
        Assert.True(leituras >= 2);
        var final = JsonNode.Parse(File.ReadAllText(caminho))!.AsObject();
        Assert.Equal(299, final["contador"]!.GetValue<int>());
        Assert.Equal("claude", final["provedor"]!.GetValue<string>());       // mudanças se acumulam
        Assert.DoesNotContain(Directory.GetFiles(r.Pasta), f => f.EndsWith(".tmp"));
    }
}
