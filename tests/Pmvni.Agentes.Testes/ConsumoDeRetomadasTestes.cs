using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

[Collection("Ambiente")]
public sealed class ConsumoDeRetomadasTestes
{
    const string A = "00000000-0000-0000-0000-00000000000a";
    const string B = "00000000-0000-0000-0000-00000000000b";
    static ConsumoDoPlugin Diario(int ordem) =>
        new("ensaio", DateTimeOffset.UnixEpoch.AddMinutes(ordem)) { FilaDireta = new() };

    static JsonObject Tecnica(string id, long entrada, long saida, long? cache) =>
        new() { ["id"] = id, ["tokens"] = new JsonObject
        {
            ["input_tokens"] = entrada, ["output_tokens"] = saida, ["cached_input_tokens"] = cache,
            ["total_tokens"] = entrada + saida
        }};

    static void Registrar(ConsumoDoPlugin d, string id, long entrada, long saida)
    {
        d.FilaDireta!.Sessoes[id] = new() { Inicios = 1, Turnos = 1, Entrada = entrada, Saida = saida };
        d.TurnosMedidos++;
        d.Entrada = (d.Entrada ?? 0) + entrada;
        d.Saida = (d.Saida ?? 0) + saida;
    }

    static string Inicio(string id) => JsonSerializer.Serialize(new { type = "thread.started", thread_id = id });
    static string Turno(long entrada, long saida, long? cache) => JsonSerializer.Serialize(new
    {
        type = "turn.completed", usage = new { input_tokens = entrada, output_tokens = saida, cached_input_tokens = cache }
    });

    static string Gravar(string pasta, ConsumoDoPlugin d, params string[] eventos)
    {
        var arquivo = Path.Combine(pasta, d.Inicio.Minute + DiarioAnaliseChatGpt.Sufixo);
        File.WriteAllText(arquivo, JsonSerializer.Serialize(d));
        File.WriteAllLines(DiarioAnaliseChatGpt.LogDe(arquivo), eventos.Select(detalhe =>
            JsonSerializer.Serialize(new { Tipo = JsonNode.Parse(detalhe)!["type"], Detalhe = detalhe })));
        return arquivo;
    }

    [Fact]
    public void Retomada_de_uma_sessao_desconta_o_saldo_anterior_e_preserva_o_diario_bruto()
    {
        using var t = Ambiente.PastaDeTeste("retomada");
        var primeira = Diario(1);
        Registrar(primeira, A, 700000, 10936);
        primeira.SessoesTecnicas = [Tecnica(A, 700000, 10936, 650326)];
        primeira.FilaDireta!.LeituraAtual = true;
        var segunda = Diario(2);
        Registrar(segunda, A, 760000, 14323);
        var arquivo = Gravar(t, segunda, Inicio(A.ToUpperInvariant()), Turno(760000, 14323, 707105));
        var original = File.ReadAllText(arquivo);
        Gravar(t, primeira);
        var lista = DiarioAnaliseChatGpt.Listar(t);
        var atual = lista[0].Consumo;
        var uso = atual.UsoDaSessao();
        Assert.Equal(774323, uso.Entrada + uso.Saida);
        Assert.Equal(67218, uso.Entrada + uso.Saida - uso.CacheLido);
        Assert.Equal(63387, atual.AcrescimoMedido);
        Assert.Equal(710936, lista[1].Consumo.SaldoAcumulado!.Total);
        Assert.False(lista[1].Consumo.ContagemParcial);
        Assert.True(atual.ContagemParcial);
        Assert.Contains($"Acréscimo medido nesta tentativa · {63387:N0}", atual.Texto());
        Assert.Equal(650326, lista[1].Consumo.UsoDaSessao().CacheLido);
        Assert.False(atual.ContagemDaFilaConfirmada());
        Assert.Null(atual.SessoesTecnicas);
        Assert.Equal(original, File.ReadAllText(arquivo));
        Assert.Equal(original, JsonSerializer.Serialize(atual));
    }

    [Fact]
    public void Saldos_anteriores_e_turnos_concorrentes_tem_identidade_e_so_entram_uma_vez()
    {
        using var t = Ambiente.PastaDeTeste("retomada-concorrente");
        var antes = Diario(1);
        antes.FilaDireta = null;
        antes.SessoesTecnicas = [];
        var depois = Diario(2);
        depois.SessoesTecnicas = [Tecnica(B, 305, 10, 105)];
        Registrar(depois, B, 305, 10);
        var eventos = new List<string> { Inicio(B), Turno(305, 10, 105) };
        for (int i = 1; i <= 18; i++)
        {
            var id = Guid.NewGuid().ToString("D");
            antes.SessoesTecnicas.Add(Tecnica(id, i, 1, i));
            Registrar(depois, id, i + 100, 2);
            eventos.Insert(0, Inicio(id));
            eventos.Add(Turno(i + 100, 2, i + 80));
        }
        depois.FilaDireta!.LeituraAtual = true;
        Gravar(t, antes);
        Gravar(t, depois, eventos.ToArray());
        var atual = DiarioAnaliseChatGpt.Listar(t)[0].Consumo;
        var uso = atual.UsoDaSessao();
        Assert.Equal(305 + 1800 + 171, uso.Entrada);
        Assert.Equal(10 + 36, uso.Saida);
        Assert.Equal(105 + 1440 + 171, uso.CacheLido);
        Assert.Equal(19, atual.SaldoAcumulado!.Sessoes);
        Assert.Equal(19, atual.SaldoAcumulado.Medidas);
        Assert.False(atual.ContagemDaFilaConfirmada());
        Assert.Contains("Contagem parcial", atual.Texto());
    }

    [Theory]
    [InlineData("sem-inicio")]
    [InlineData("duas-filas")]
    [InlineData("dois-turnos")]
    [InlineData("cache-impossivel")]
    [InlineData("id-invalido")]
    [InlineData("outra-identidade")]
    [InlineData("turno-divergente")]
    public void Nao_atribui_saldo_sem_vinculo_inequivoco(string caso)
    {
        using var t = Ambiente.PastaDeTeste("retomada-ambigua");
        var d = Diario(1);
        var id = caso == "id-invalido" ? "x" : A;
        Registrar(d, id, 50, 5);
        var eventos = new List<string> { Inicio(caso == "sem-inicio" ? B : id),
            Turno(50, caso == "turno-divergente" ? 7 : 5, caso == "cache-impossivel" ? 51 : 10) };
        if (caso == "duas-filas") { Registrar(d, B, 50, 5); eventos.Add(Inicio(B)); }
        if (caso == "dois-turnos") eventos.Add(Turno(50, 5, 20));
        if (caso == "outra-identidade")
        {
            var turno = JsonNode.Parse(eventos[1])!;
            turno["thread_id"] = B;
            eventos[1] = turno.ToJsonString();
        }
        var arq = Gravar(t, d, eventos.ToArray());
        File.AppendAllText(DiarioAnaliseChatGpt.LogDe(arq), "{");
        var atual = Assert.Single(DiarioAnaliseChatGpt.Listar(t)).Consumo;
        Assert.Null(atual.UsoDaSessao().Entrada);
        Assert.Null(atual.UsoDaSessao().CacheLido);
        Assert.False(atual.ContagemDaFilaConfirmada());
    }

    [Fact]
    public void Turno_com_identidade_contraditoria_nao_entra_na_fila_do_outro_processo()
    {
        using var t = Ambiente.PastaDeTeste("retomada-contraditoria");
        using var diario = new DiarioAnaliseChatGpt(t, "ensaio", _ => { });
        diario.IniciarFilaDireta();
        diario.Linha(Inicio(A), false, A);
        var turno = JsonNode.Parse(Turno(50, 4, 25))!;
        turno["thread_id"] = B;
        diario.Linha(turno.ToJsonString(), false, A);
        var d = Assert.Single(DiarioAnaliseChatGpt.Listar(Path.Combine(t, DiarioAnaliseChatGpt.Pasta))).Consumo;
        Assert.Null(d.UsoDaSessao().Entrada);
        Assert.True(d.ContagemParcial);
    }

    [Fact]
    public void Fila_registra_saldo_com_identidade_mesmo_com_log_truncado_e_turnos_iguais()
    {
        using var t = Ambiente.PastaDeTeste("retomada-nova");
        using var diario = new DiarioAnaliseChatGpt(t, "ensaio", _ => { }) { LimiteLogBytes = 1 };
        diario.IniciarFilaDireta();
        diario.Linha(Inicio(A), false, A);
        diario.Linha(Inicio(B), false, B);
        diario.Linha(Turno(50, 4, 25), false, A);
        diario.Linha(Turno(100, 8, 90), false, B);
        diario.Linha(Inicio(A), false, A);
        diario.Linha(Turno(100, 8, 55), false, A);
        diario.Encerrar("concluida", null);
        var d = Assert.Single(DiarioAnaliseChatGpt.Listar(Path.Combine(t, DiarioAnaliseChatGpt.Pasta))).Consumo;
        var uso = d.UsoDaSessao();
        Assert.Equal(200, uso.Entrada);
        Assert.Equal(16, uso.Saida);
        Assert.Equal(145, uso.CacheLido);
        Assert.False(d.ContagemDaFilaConfirmada());
    }

    [Fact]
    public void diario_com_sessao_retomada_ausente_permanece_parcial_mesmo_fora_da_fila_direta()
    {
        using var t = Ambiente.PastaDeTeste("retomada-faltante");
        using var diario = new DiarioAnaliseChatGpt(t, "ensaio", _ => { });
        diario.Linha(Inicio(A), false);
        diario.Linha(Inicio(B), false);
        diario.RegistrarLeituraDeSessoes(new JsonObject {
            ["sessoes"] = new JsonArray(Tecnica(B, 900, 100, 50))
        }, diario.IniciarLeituraDeSessoes());
        var atual = Assert.Single(DiarioAnaliseChatGpt.Listar(Path.Combine(t, DiarioAnaliseChatGpt.Pasta))).Consumo;
        Assert.True(atual.TelemetriaParcial);
        Assert.True(atual.ContagemParcial);
    }

    [Fact]
    public void saldo_anterior_ao_diario_recupera_delta_inclusive_zero_sem_somar_duas_vezes()
    {
        using var t = Ambiente.PastaDeTeste("retomada-base");
        var d = Diario(1);
        Registrar(d, A, 1000, 200);
        Registrar(d, B, 900, 100);
        d.FilaDireta!.LeituraAtual = true;
        d.SessoesTecnicas = [Tecnica(A, 1000, 200, 100), Tecnica(B, 900, 100, 50)];
        d.SessoesTecnicas[0]!["tokens_tentativa"] = Tecnica(A, 0, 0, 0)["tokens"]!.DeepClone();
        d.SessoesTecnicas[1]!["tokens_tentativa"] = Tecnica(B, 900, 100, 50)["tokens"]!.DeepClone();
        Gravar(t, d);
        var atual = Assert.Single(DiarioAnaliseChatGpt.Listar(t)).Consumo;
        Assert.Equal(2200, atual.SaldoAcumulado!.Total);
        Assert.Equal(1000, atual.AcrescimoMedido);
    }

    [Fact]
    public void resumo_parcial_do_plugin_nao_confirma_medicao_mesmo_com_os_saldos_da_fila()
    {
        using var t = Ambiente.PastaDeTeste("retomada-parcial");
        using var diario = new DiarioAnaliseChatGpt(t, "ensaio", _ => { });
        diario.IniciarFilaDireta();
        diario.Linha(Inicio(A), false, A);
        diario.Linha(Turno(80, 10, 70), false, A);
        diario.RegistrarLeituraDeSessoes(new JsonObject {
            ["sessoes"] = new JsonArray(Tecnica(A, 80, 10, 70)), ["parcial"] = true
        }, diario.IniciarLeituraDeSessoes());
        var atual = Assert.Single(DiarioAnaliseChatGpt.Listar(Path.Combine(t, DiarioAnaliseChatGpt.Pasta))).Consumo;
        Assert.Equal(90, atual.SaldoAcumulado!.Total);
        Assert.True(atual.ContagemParcial);
        Assert.False(atual.ContagemDaFilaConfirmada());
    }

    [Fact]
    public void Repeticao_ou_retrato_mais_antigo_nao_reduz_o_saldo_nem_soma_duas_vezes()
    {
        using var t = Ambiente.PastaDeTeste("retomada-repetida");
        var a = Diario(1);
        a.SessoesTecnicas = [Tecnica(A, 80, 10, 70), Tecnica(A.ToUpperInvariant(), 80, 10, null)];
        var b = Diario(2);
        b.SessoesTecnicas = [Tecnica(A, 50, 4, 10)];
        var c = Diario(3);
        c.SessoesTecnicas = [Tecnica(A, 80, 10, 70)];
        Gravar(t, c);
        Gravar(t, a);
        Gravar(t, b);
        var lista = DiarioAnaliseChatGpt.Listar(t);
        Assert.All(lista, item =>
        {
            Assert.Equal(1, item.Consumo.SaldoAcumulado!.Sessoes);
            Assert.Equal(90, item.Consumo.SaldoAcumulado.Total);
            Assert.Equal(20, item.Consumo.SaldoAcumulado.ForaDoCache);
        });
        Assert.Equal(0, lista[0].Consumo.AcrescimoMedido);
        Assert.Equal(0, lista[1].Consumo.AcrescimoMedido);
    }

    [Fact]
    public void Cache_ausente_em_uma_sessao_deixa_o_valor_fora_do_cache_desconhecido()
    {
        using var t = Ambiente.PastaDeTeste("retomada-cache");
        var d = Diario(1);
        d.SessoesTecnicas = [Tecnica(A, 80, 10, 70), Tecnica(B, 20, 5, null)];
        d.Cache = 70;
        Registrar(d, A, 80, 10);
        Registrar(d, B, 20, 5);
        d.FilaDireta!.LeituraAtual = true;
        Gravar(t, d);
        var atual = Assert.Single(DiarioAnaliseChatGpt.Listar(t)).Consumo;
        Assert.Equal(115, atual.SaldoAcumulado!.Total);
        Assert.Null(atual.SaldoAcumulado.ForaDoCache);
        Assert.Null(atual.UsoDaSessao().CacheLido);
        Assert.True(atual.ContagemDaFilaConfirmada());
        Assert.False(atual.ContagemParcial);
    }

    [Theory]
    [InlineData("cached_input_tokens", -1L)]
    [InlineData("cached_input_tokens", 81L)]
    [InlineData("total_tokens", 50L)]
    [InlineData("input_tokens", long.MaxValue)]
    public void Leitura_tecnica_incoerente_nao_entra_na_media(string campo, long valor)
    {
        using var t = Ambiente.PastaDeTeste("retomada-invalida");
        var d = Diario(1);
        d.SessoesTecnicas = [Tecnica(A, 80, 10, 70)];
        d.SessoesTecnicas[0]!["tokens"]![campo] = valor;
        Registrar(d, A, 80, 10);
        d.FilaDireta!.LeituraAtual = true;
        Gravar(t, d);
        var atual = Assert.Single(DiarioAnaliseChatGpt.Listar(t)).Consumo;
        Assert.False(atual.ContagemDaFilaConfirmada());
        Assert.True(atual.ContagemParcial);
        Assert.Equal(1, atual.SaldoAcumulado!.Sessoes);
        Assert.Equal(0, atual.SaldoAcumulado.Medidas);
        Assert.Null(atual.SaldoAcumulado.Total);
    }

    [Fact]
    public void Selo_fica_parcial_assim_que_outra_sessao_inicia_antes_da_proxima_medicao()
    {
        using var t = Ambiente.PastaDeTeste("retomada-selo");
        using var diario = new DiarioAnaliseChatGpt(t, "ensaio", _ => { });
        ConsumoDoPlugin Ler() => Assert.Single(DiarioAnaliseChatGpt.Listar(Path.Combine(t, DiarioAnaliseChatGpt.Pasta))).Consumo;
        diario.IniciarFilaDireta();
        diario.Linha(Inicio(A), false, A);
        diario.Linha(Turno(80, 10, 70), false, A);
        diario.RegistrarLeituraDeSessoes(new JsonObject { ["sessoes"] = new JsonArray(Tecnica(A, 80, 10, 70)) },
            diario.IniciarLeituraDeSessoes());
        Assert.False(Ler().ContagemParcial);
        diario.Linha(Inicio(B), false, B);
        var parcial = Ler();
        Assert.True(parcial.ContagemParcial);
        Assert.Equal(90, parcial.SaldoAcumulado!.Total);
        Assert.Equal(2, parcial.SaldoAcumulado.Sessoes);
        Assert.Equal(1, parcial.SaldoAcumulado.Medidas);
        Assert.Contains("1 de 2 sessões medidas", parcial.Texto());
        diario.Linha(Turno(10, 3, 5), false, B);
        Assert.True(Ler().ContagemParcial);
        diario.RegistrarLeituraDeSessoes(new JsonObject { ["sessoes"] = new JsonArray(Tecnica(A, 80, 10, 70), Tecnica(B, 10, 3, 5)) },
            diario.IniciarLeituraDeSessoes());
        Assert.False(Ler().ContagemParcial);
    }

    [Fact]
    public void Evento_de_inicio_sem_saldo_aparece_e_novo_turno_invalida_a_leitura_em_memoria()
    {
        using var t = Ambiente.PastaDeTeste("retomada-log");
        var d = Diario(1);
        Registrar(d, A, 50, 5);
        var f = Gravar(t, d, Inicio(A), Inicio(B));
        var parcial = Assert.Single(DiarioAnaliseChatGpt.Listar(t)).Consumo;
        Assert.Equal(2, parcial.SaldoAcumulado!.Sessoes);
        Assert.Equal(0, parcial.SaldoAcumulado.Medidas);
        File.AppendAllText(DiarioAnaliseChatGpt.LogDe(f), JsonSerializer.Serialize(new
            { Tipo = "turn.completed", Detalhe = Turno(50, 5, 15) }) + Environment.NewLine);
        var depois = Assert.Single(DiarioAnaliseChatGpt.Listar(t)).Consumo;
        Assert.Equal(1, depois.SaldoAcumulado!.Medidas);
        Assert.Equal(55, depois.SaldoAcumulado.Total);
        Assert.Equal(40, depois.SaldoAcumulado.ForaDoCache);
        Assert.True(depois.ContagemParcial);
    }
}
