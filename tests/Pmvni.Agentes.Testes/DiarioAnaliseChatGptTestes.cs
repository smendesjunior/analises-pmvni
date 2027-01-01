using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>2026-12-03: o log de eventos da análise tem teto por linha e por arquivo.</summary>
[Collection("Ambiente")]
public sealed class DiarioAnaliseChatGptTestes
{
    [Theory]
    [InlineData("openai", false)]
    [InlineData("codex-lb", true)]
    public void Politica_registra_somente_apoios_realmente_desabilitados_na_rota(string rota, bool data)
    {
        using var t = Ambiente.PastaDeTeste("politica-codex");
        File.WriteAllText(Path.Combine(t, "config.toml"), "[mcp_servers.data]\n[mcp_servers.privado]\n");
        var argumentos = OrquestradorAnalise.DesativarApoio(rota, t).ToArray();
        using (var diario = new DiarioAnaliseChatGpt(t, "ensaio", _ => { }))
        {
            diario.RegistrarPoliticaCodex(rota, argumentos);
            diario.RegistrarPoliticaCodex(rota, argumentos);
        }
        var politica = Assert.Single(Ler(t));
        Assert.Contains("spreadsheets", politica.Detalhe);
        Assert.Contains("brilliant", politica.Detalhe);
        Assert.Equal(data, politica.Detalhe.Contains("mcp_servers.data"));
        Assert.DoesNotContain("privado", politica.Detalhe);
    }

    [Fact]
    public void Falha_do_resumo_apos_publicacao_preserva_a_entrega()
    {
        using var t = Ambiente.PastaDeTeste("resumo-indisponivel");
        var avisos = new List<string>();
        using var diario = new DiarioAnaliseChatGpt(t, "ensaio", avisos.Add);
        var arquivo = Assert.Single(DiarioAnaliseChatGpt.Listar(Path.Combine(t, DiarioAnaliseChatGpt.Pasta))).Arquivo;
        var destino = Path.Combine(t, "publicado.rpmvni");
        File.WriteAllText(destino, "conteúdo original");
        using var bloqueio = File.Open(arquivo, FileMode.Open, FileAccess.Read, FileShare.None);
        var recibo = diario.Encerrar("aguardando_abertura", destino, destino, Pmvni.Revisao.EstadoDisco.Ler(destino).Sha256);
        Assert.Equal(destino, recibo!.Documento);
        diario.Dispose();
        Assert.Equal("conteúdo original", File.ReadAllText(destino));
        Assert.Contains(avisos, aviso => aviso.Contains("diário", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(Ler(t), e => e.Tipo == "entrega");
    }

    [Fact]
    public void Abertura_tardia_confirma_so_o_diario_da_entrega_correta_e_uma_vez()
    {
        using var t = Ambiente.PastaDeTeste("abertura-tardia");
        string Criar(string nome)
        {
            var arquivo = Path.Combine(t, nome + ".rpmvni");
            File.WriteAllText(arquivo, nome);
            using var diario = new DiarioAnaliseChatGpt(t, nome, _ => { });
            diario.Encerrar("aguardando_abertura", arquivo, arquivo, Pmvni.Revisao.EstadoDisco.Ler(arquivo).Sha256);
            return arquivo;
        }
        var a = Criar("a");
        var b = Criar("b");
        var pasta = Path.Combine(t, DiarioAnaliseChatGpt.Pasta);
        var x = DiarioAnaliseChatGpt.Listar(pasta).Single(l => l.Consumo.Processo == "a");
        var y = DiarioAnaliseChatGpt.Listar(pasta).Single(l => l.Consumo.Processo == "b");
        var sha = Pmvni.Revisao.EstadoDisco.Ler(a).Sha256;
        bool Confirmar() => DiarioAnaliseChatGpt.ConfirmarAbertura(t, x.Consumo.Entrega, a, sha);
        Assert.False(DiarioAnaliseChatGpt.ConfirmarAbertura(t, x.Consumo.Entrega, b, sha));
        Assert.False(DiarioAnaliseChatGpt.ConfirmarAbertura(t, x.Consumo.Entrega, a, new string('0', 64)));
        Assert.True(Confirmar());
        Assert.Equal("concluida", DiarioAnaliseChatGpt.LerConsumo(x.Arquivo)!.Estado);
        Assert.True(Confirmar());
        Assert.Equal("aguardando_abertura", DiarioAnaliseChatGpt.LerConsumo(y.Arquivo)!.Estado);
        Assert.Single(File.ReadLines(DiarioAnaliseChatGpt.LogDe(x.Arquivo)), l => l.Contains("Relatório aberto"));
    }

    [Fact]
    public void Recibo_de_ferramenta_nao_copia_argumentos_nem_conteudo_de_saida()
    {
        using var t = Ambiente.PastaDeTeste("recibo-mcp");
        using var diario = new DiarioAnaliseChatGpt(t, "ensaio", _ => { });
        diario.Linha("""{"type":"item.completed","item":{"type":"mcp_tool_call","status":"completed","tool":"buscar","server":"local","arguments":{"q":"SIGILO"},"result":{"content":[{"text":"SIGILO"}]}}}""", false);
        diario.Linha("""{"type":"item.completed","item":{"type":"file_change","status":"failed","error":"SIGILO","changes":[{"path":"SIGILO","kind":"add"}]}}""", false);
        diario.Dispose();
        var registros = Ler(t);
        Assert.Equal(2, registros.Count);
        Assert.All(registros, e => Assert.DoesNotContain("SIGILO", e.Titulo + e.Detalhe));
        Assert.Contains("concluída", registros[0].Titulo);
        Assert.Contains("Falha", registros[1].Titulo);
    }

    static List<EventoDoPlugin> Ler(string pasta) =>
        File.ReadAllLines(Directory.GetFiles(Path.Combine(pasta, DiarioAnaliseChatGpt.Pasta), "*.eventos.jsonl").Single())
            .Select(l => JsonSerializer.Deserialize<EventoDoPlugin>(l)!).ToList();

    [Theory]
    [InlineData("etapa")]
    [InlineData("entrega")]
    [InlineData("fim")]
    public void Evento_essencial_que_ultrapassa_o_limite_preserva_o_aviso_unico(string tipo)
    {
        using var t = Ambiente.PastaDeTeste("limite-diario");
        using var diario = new DiarioAnaliseChatGpt(t, "ensaio", _ => { }) { LimiteLogBytes = 1 };
        diario.Registrar(tipo, "essencial");
        diario.Registrar("arquivo", "descartável");
        diario.Registrar("fim", "fim");
        diario.Dispose();
        var linhas = Ler(t);
        Assert.Equal(new[] { "Log truncado", "essencial", "fim" }, linhas.Select(l => l.Titulo));
    }

    [Theory]
    [InlineData("atual")]
    [InlineData("anterior")]
    [InlineData("durante")]
    [InlineData("falhou")]
    [InlineData("vazia")]
    public async Task Fila_distingue_leitura_final_dos_turnos_em_paralelo_e_da_mesma_sessao_retomada(string situacao)
    {
        using var t = Ambiente.PastaDeTeste("diario-fila");
        using var diario = new DiarioAnaliseChatGpt(t, "ensaio", _ => { });
        diario.IniciarTentativa();
        diario.IniciarFilaDireta();
        var a = Guid.NewGuid().ToString("D");
        var b = Guid.NewGuid().ToString("D");
        void Inicio(string id) =>
            diario.Linha(JsonSerializer.Serialize(new { type = "thread.started", thread_id = id }), false, id);
        void Turno(string id, int entrada, int saida) => diario.Linha(JsonSerializer.Serialize(new
            { type = "turn.completed", usage = new { input_tokens = entrada, output_tokens = saida } }), false, id);
        JsonNode Resumo() => JsonSerializer.SerializeToNode(new { sessoes = new[]
        {
            new { id = a, tokens = new { input_tokens = 90, output_tokens = 10 } },
            new { id = b, tokens = new { input_tokens = 30, output_tokens = 5 } }
        } })!;
        Inicio(a);
        Inicio(b);
        Turno(b, 30, 5);
        Turno(a, 40, 4);
        diario.RegistrarLeituraDeSessoes(Resumo(), diario.IniciarLeituraDeSessoes());
        Inicio(a);
        var antes = diario.IniciarLeituraDeSessoes();
        Turno(a, 90, 10);
        if (situacao == "durante") diario.RegistrarLeituraDeSessoes(Resumo(), antes);
        if (situacao is "atual" or "falhou" or "vazia")
            diario.RegistrarLeituraDeSessoes(Resumo(), diario.IniciarLeituraDeSessoes());
        if (situacao == "falhou")
            await diario.MedirSessoesAsync("indisponivel", Path.Combine(t, "nao-existe.mjs"), t, _ => { }, default);
        if (situacao == "vazia")
            diario.RegistrarLeituraDeSessoes(new JsonObject { ["sessoes"] = new JsonArray() }, diario.IniciarLeituraDeSessoes());
        diario.Encerrar("concluida", null);
        var consumo = Assert.Single(DiarioAnaliseChatGpt.Listar(Path.Combine(t, DiarioAnaliseChatGpt.Pasta))).Consumo;
        var fila = Assert.IsType<MedicaoDaFilaDireta>(consumo.FilaDireta);
        Assert.Equal(situacao == "atual", fila.LeituraAtual);
        Assert.False(fila.Incompleta);
        Assert.Equal(2, fila.Sessoes.Count);
        Assert.Equal(2, fila.Sessoes[a].Inicios);
        Assert.Equal(2, fila.Sessoes[a].Turnos);
        Assert.Equal(90, fila.Sessoes[a].Entrada);
        Assert.Equal(10, fila.Sessoes[a].Saida);
        Assert.Equal(30, fila.Sessoes[b].Entrada);
        Assert.Equal(3, consumo.TurnosMedidos);
        Assert.Equal(2, consumo.SessoesTecnicas!.Count);
        Assert.Equal(120, consumo.UsoDaSessao().Entrada);
        Assert.Equal(situacao == "atual", consumo.ContagemDaFilaConfirmada());
        Assert.Equal(situacao != "atual", consumo.Texto().Contains("Contagem parcial de tokens"));
        Assert.DoesNotContain("179 no total", consumo.Texto());
    }

    [Fact]
    public async Task Fila_confere_leitura_do_processo_e_recusa_turno_sem_medicao()
    {
        using var t = Ambiente.PastaDeTeste("diario-fila-processo");
        using var diario = new DiarioAnaliseChatGpt(t, "ensaio", _ => { });
        var id = Guid.NewGuid().ToString("D");
        var pasta = Path.Combine(t, DiarioAnaliseChatGpt.Pasta);
        var script = Path.Combine(t, "sessoes.mjs");
        var cenario = Path.Combine(t, "cenario.json");
        File.WriteAllText(script, "");
        File.WriteAllText(cenario, JsonSerializer.Serialize(new
        {
            telemetria_sessoes = new { sessoes = new[] { new { id, tokens = new { input_tokens = 35, output_tokens = 6 } } } }
        }));
        Task Medir() => diario.MedirSessoesAsync(Ambiente.AgenteFalso, script, t,
            env => env["AGENTE_FALSO_CENARIO"] = cenario, default);
        diario.IniciarTentativa();
        diario.IniciarFilaDireta();
        diario.Linha(JsonSerializer.Serialize(new { type = "thread.started", thread_id = id }), false, id);
        diario.Linha("""{"type":"turn.completed","usage":{"input_tokens":35,"output_tokens":6}}""", false, id);
        await Medir();
        Assert.True(Assert.Single(DiarioAnaliseChatGpt.Listar(pasta)).Consumo.ContagemDaFilaConfirmada());
        diario.Linha("""{"type":"turn.completed","usage":{"input_tokens":12}}""", false, id);
        await Medir();
        diario.Encerrar("concluida", null);
        var consumo = Assert.Single(DiarioAnaliseChatGpt.Listar(pasta)).Consumo;
        Assert.False(consumo.ContagemDaFilaConfirmada());
        Assert.Equal(35, consumo.UsoDaSessao().Entrada);
        Assert.Contains("Contagem parcial", consumo.Texto());
    }

    [Fact]
    public void Diario_mascara_o_valor_completo_do_cabecalho_em_texto_json_e_diagnosticos()
    {
        using var t = Ambiente.PastaDeTeste("diario-mascara");
        using (var diario = new DiarioAnaliseChatGpt(t, "0001-2099", _ => { }))
        {
            diario.Linha("Authorization: Bearer VALOR_TESTE_1", true);
            diario.Linha("""{"type":"item.completed","item":{"command":"Authorization: Bearer VALOR_TESTE_2"},"Authorization":"Basic VALOR_TESTE_3"}""", false);
            diario.Registrar("diagnostico", "Authorization: Basic VALOR_TESTE_4", "api_key=VALOR_TESTE_5");
        }
        var log = Ler(t);
        Assert.Equal(3, log.Count);
        Assert.All(log, evento => Assert.DoesNotContain("VALOR_TESTE", evento.Titulo + evento.Detalhe));
        Assert.Equal("Authorization: Bearer ***", log[0].Detalhe);
        Assert.Equal("Basic ***", JsonNode.Parse(log[1].Detalhe)!["Authorization"]!.ToString());
        Assert.Equal("api_key=***", log[2].Detalhe);
    }

    [Fact]
    public void detalhe_longo_e_cortado_e_o_evento_em_json_continua_valido()
    {
        Assert.Equal("curto", DiarioAnaliseChatGpt.DetalheLimitado("curto"));
        var texto = DiarioAnaliseChatGpt.DetalheLimitado(new string('x', 100_000));
        Assert.StartsWith(new string('x', DiarioAnaliseChatGpt.LimiteDetalhe), texto);
        Assert.Contains("cortado", texto);
        Assert.True(texto.Length < DiarioAnaliseChatGpt.LimiteDetalhe + 80);

        var evento = JsonSerializer.Serialize(new { type = "item.completed", item = new { command = "node x.mjs", aggregated_output = new string('s', 500_000), exit_code = 0 } });
        var curto = JsonNode.Parse(DiarioAnaliseChatGpt.DetalheLimitado(evento))!;
        Assert.Equal("node x.mjs", curto["item"]!["command"]!.GetValue<string>());
        Assert.Equal(0, curto["item"]!["exit_code"]!.GetValue<int>());
        Assert.Contains("cortado", curto["item"]!["aggregated_output"]!.GetValue<string>());
        Assert.True(curto.ToJsonString().Length <= DiarioAnaliseChatGpt.LimiteDetalhe + 200);
    }

    [Fact]
    public async Task Diario_soma_turnos_e_recupera_telemetria_das_sessoes_tecnicas()
    {
        using var t = Ambiente.PastaDeTeste("diario-telemetria");
        var pasta = Path.Combine(t, DiarioAnaliseChatGpt.Pasta);
        var script = Path.Combine(t, "sessoes.mjs");
        var cenario = Path.Combine(t, "cenario.json");
        File.WriteAllText(script, "");
        var hora = DateTimeOffset.UtcNow;
        var primeira = new { hora, usada = 5, reinicia = 999 };
        var ultima = new { hora = hora.AddMinutes(1), usada = 9, reinicia = 999 };
        File.WriteAllText(cenario, JsonSerializer.Serialize(new
        {
            telemetria_sessoes = new { primeira, ultima, pico = ultima,
                sessoes = new[] { new { tokens = new { input_tokens = 60, cached_input_tokens = 20, output_tokens = 8 } } } }
        }));
        using var diario = new DiarioAnaliseChatGpt(t, "processo", _ => { });
        Assert.Contains("aguardando leitura", Assert.Single(DiarioAnaliseChatGpt.Listar(pasta)).Consumo.Texto());
        diario.Linha("mensagem simples", false);
        for (var i = 0; i < 2; i++)
            diario.Linha("""{"type":"turn.completed","usage":{"input_tokens":15,"cached_input_tokens":3,"output_tokens":2}}""", false);
        await diario.MedirSessoesAsync(Ambiente.AgenteFalso, script, t, env => env["AGENTE_FALSO_CENARIO"] = cenario, default);
        diario.Encerrar("concluida", null);
        var consumo = Assert.Single(DiarioAnaliseChatGpt.Listar(pasta)).Consumo;
        Assert.Equal(2, consumo.TurnosMedidos);
        Assert.Equal(6, consumo.Cache);
        Assert.Equal(9, consumo.UsoDaSessao().Usada5h);
        Assert.Equal(60, consumo.UsoDaSessao().Entrada);
        Assert.Equal(20, consumo.UsoDaSessao().CacheLido);
        Assert.Equal(8, consumo.UsoDaSessao().Saida);
        Assert.Contains("Maior leitura 9%", consumo.Texto());
        Assert.Contains("Semana · sem leitura registrada", consumo.Texto());
    }

    [Fact]
    public void linha_gigante_da_sessao_entra_no_log_dentro_do_limite()
    {
        using var t = Ambiente.PastaDeTeste("diario-limite-linha");
        using (var diario = new DiarioAnaliseChatGpt(t, "0001-2099", _ => { }))
        {
            diario.Linha(JsonSerializer.Serialize(new { type = "item.completed", item = new { command = "type matriz.json", aggregated_output = new string('m', 2_000_000) } }), false);
            diario.Linha(new string('e', 300_000), true);
        }
        var log = Ler(t);
        Assert.Equal(2, log.Count);
        Assert.All(log, l => Assert.True(l.Detalhe.Length <= DiarioAnaliseChatGpt.LimiteDetalhe + 200));
        Assert.Contains("type matriz.json", log[0].Detalhe);
    }

    [Fact]
    public void log_cheio_guarda_o_aviso_as_etapas_e_o_fim()
    {
        using var t = Ambiente.PastaDeTeste("diario-limite-arquivo");
        using (var diario = new DiarioAnaliseChatGpt(t, "0001-2099", _ => { }) { LimiteLogBytes = 4_000 })
        {
            for (var i = 0; i < 200; i++) diario.Registrar("stdout", "linha " + i, new string('d', 100));
            diario.Registrar("etapa", "Conferindo o relatório.", "salvar_relatorio");
            diario.Encerrar("concluida", null);
        }
        var log = Ler(t);
        Assert.Single(log, l => l.Titulo == "Log truncado");
        Assert.True(log.Count(l => l.Tipo == "stdout") < 40);
        Assert.Equal("etapa", log[^2].Tipo);
        Assert.Equal("fim", log[^1].Tipo);
        Assert.True(new FileInfo(Directory.GetFiles(Path.Combine(t, DiarioAnaliseChatGpt.Pasta), "*.eventos.jsonl").Single()).Length < 6_000);
    }
}
