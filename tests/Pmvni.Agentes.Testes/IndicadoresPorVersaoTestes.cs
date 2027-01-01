using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class IndicadoresPorVersaoTestes
{
    static readonly DateTimeOffset Dia = DateTimeOffset.UtcNow.AddDays(-5);
    static ConsumoDoPlugin Consumo(int entrada, int saida) => new("Nome privado", Dia)
    {
        ProvedorPlugin = Provedor.ChatGpt, Fim = Dia.AddMinutes(12), Estado = "concluida",
        Entrada = entrada, Saida = saida, Cache = 2, TurnosMedidos = 1, CotaFinal = true,
        Inicial = new(Dia, "conta", "plano", [new(300, 10, 50)]),
        Ultima = new(Dia.AddMinutes(12), "conta", "plano", [new(300, 11, 50)])
    };

    internal static void GravarCobertura(string dir, int n)
    {
        var id_execucao = "execucao-" + n;
        File.WriteAllText(Path.Combine(dir, "id-execucao.txt"), id_execucao);
        File.WriteAllText(Path.Combine(dir, "dados.json"), "{}");
        File.WriteAllText(Path.Combine(dir, "conferencia.json"), JsonSerializer.Serialize(new
        {
            id_execucao, grupos = Enumerable.Range(1, 15).Select(id => new { id, id_execucao }),
            auditoria = new { id_execucao, situacao = "concluida" },
            revisao_integral = new { id_execucao, situacao = "concluida",
                dados_sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("{}"u8)) }
        }));
    }

    static string Gravar(string raiz, int n, ConsumoDoPlugin diario, string versao = "1.2.0", bool concluida = true)
    {
        var p = diario.ProvedorEfetivo;
        var nome = OrquestradorAnalise.NomeDoPlugin(p);
        var dir = Path.Combine(raiz, nome, "processo", n + "-" + Provedores.Sufixo(p));
        var d = Directory.CreateDirectory(Path.Combine(dir, DiarioAnaliseChatGpt.Pasta)).FullName;
        var manifesto = Directory.CreateDirectory(Path.Combine(dir, PerfisDoPlugin.PastaDaCopia,
            p == Provedor.Claude ? ".claude-plugin" : p == Provedor.ChatGpt ? ".codex-plugin" : "")).FullName;
        File.WriteAllText(Path.Combine(manifesto, "plugin.json"), JsonSerializer.Serialize(new { name = nome, version = versao }));
        File.WriteAllText(Path.Combine(dir, "relatorio.rpmvni.publicacao.json"),
            JsonSerializer.Serialize(new { concluida, destino = "teste.rpmvni", sha256 = new string('a', 64) }));
        GravarCobertura(dir, n);
        var arquivo = Path.Combine(d, "unico" + DiarioAnaliseChatGpt.Sufixo);
        File.WriteAllText(arquivo, JsonSerializer.Serialize(diario));
        return arquivo;
    }

    [Fact]
    public void Usa_so_entregas_confirmadas_com_uma_tentativa_e_separa_janelas_de_cota_e_amostra_de_revisao()
    {
        using var raiz = Ambiente.PastaDeTeste("indicadores");
        Gravar(raiz, 1, Consumo(80, 20));
        Gravar(raiz, 2, Consumo(150, 50));
        Gravar(raiz, 3, Consumo(290, 10) with { CotaFinal = false });
        Gravar(raiz, 4, Consumo(690, 10) with { Estado = "Falhou" });
        Gravar(raiz, 5, Consumo(400, 10), concluida: false);
        Gravar(raiz, 6, Consumo(900, 10), "informação privada");
        var diario = Gravar(raiz, 7, Consumo(900, 10));
        File.Copy(diario, diario.Replace("unico.", "outro."));
        var rev = new VereditoDoRelatorio
        {
            Relatorio = new string('b', 64), Provedor = "chatgpt", VersaoDoPlugin = "1.2.0", Em = Dia,
            Itens = [new(), new() { Destino = ItemDoVeredito.Editado, Reclassificado = true }, new() { Destino = ItemDoVeredito.Removido }]
        };
        var resumo = Assert.Single(IndicadoresPorVersao.Ler(raiz, [rev, rev with { Em = Dia.AddDays(-1), Itens = [] }]));
        Assert.Equal(3, resumo.Entregas);
        Assert.Equal(3, resumo.Medicoes);
        Assert.Equal(200, resumo.MediaTokens);
        Assert.Equal(2, resumo.AmostrasCota);
        Assert.Null(resumo.MediaCota5h);
        Assert.Equal((1, 2, 1), (resumo.Revisoes, resumo.Mantidos, resumo.Reclassificados));
        Assert.DoesNotContain("privad", resumo.Texto, StringComparison.OrdinalIgnoreCase);
        Gravar(raiz, 8, Consumo(100, 100));
        Assert.Equal(1, Assert.Single(IndicadoresPorVersao.Ler(raiz, [])).MediaCota5h);
    }

    [Fact]
    public void Separa_provedores_cache_e_versoes_e_nao_cria_media_com_dados_faltantes()
    {
        using var raiz = Ambiente.PastaDeTeste("indicadores");
        for (int i = 0; i < 3; i++)
        {
            Gravar(raiz, i, Consumo(60, 5) with
            {
                ProvedorPlugin = Provedor.Claude, CacheGravado = 13, CoordenadoresClaude = ["a"],
                SessoesTecnicas = JsonNode.Parse("""[{"id":"a","agente":"coordenação","tokens":{"input_tokens":60,"output_tokens":5,"cache_read_input_tokens":2,"cache_creation_input_tokens":13}}]""")!.AsArray()
            });
            Gravar(raiz, i + 10, Consumo(600, 50) with { ProvedorPlugin = Provedor.Claude, CacheGravado = 13 });
            Gravar(raiz, i, Consumo(50, 10) with { ProvedorPlugin = Provedor.Antigravity });
            Gravar(raiz, i, Consumo(20, 10) with { Saida = i == 0 ? null : 10 });
            Gravar(raiz, i + 4, Consumo(20, 30), "1.1.9");
        }
        var indicadores = IndicadoresPorVersao.Ler(raiz, []);
        Assert.Equal(4, indicadores.Count);
        Assert.Equal(80, Assert.Single(indicadores, i => i.Provedor == Provedor.Claude).MediaTokens);
        Assert.Equal(60, Assert.Single(indicadores, i => i.Provedor == Provedor.Antigravity).MediaTokens);
        var chat = indicadores.Where(i => i.Provedor == Provedor.ChatGpt).ToList();
        Assert.Equal(50, chat[1].MediaTokens);
        Assert.Null(chat[0].MediaTokens);
        Assert.Equal(2, chat[0].Medicoes);
    }

    [Fact]
    public void Nao_reduz_a_media_com_grupos_faltantes_auditoria_pendente_ou_versao_obsoleta()
    {
        using var raiz = Ambiente.PastaDeTeste("indicadores-incompletos");
        for (int n = 1; n <= 6; n++)
        {
            var pasta = Directory.GetParent(Gravar(raiz, n, n <= 3 ? Consumo(80, 20) : Consumo(8, 2)))!.Parent!.FullName;
            var arquivo = Path.Combine(pasta, "conferencia.json");
            var c = JsonNode.Parse(File.ReadAllText(arquivo))!;
            if (n == 4) c["grupos"]!.AsArray().RemoveAt(1);
            if (n == 5) c["auditoria"]!["situacao"] = "pendente";
            if (n == 6) File.WriteAllText(Path.Combine(pasta, "dados.json"), "{ }");
            File.WriteAllText(arquivo, c.ToJsonString());
        }
        var v = Assert.Single(IndicadoresPorVersao.Ler(raiz, []));
        Assert.Equal(6, v.Entregas);
        Assert.Equal(3, v.Medicoes);
        Assert.Equal(3, v.AmostrasCota);
        Assert.Equal(100, v.MediaTokens);
        Assert.Contains("3 fora das médias", v.Texto);
    }

    [Fact]
    public void Janela_de_conta_nula_nao_interrompe_os_demais_indicadores()
    {
        using var raiz = Ambiente.PastaDeTeste("indicadores");
        Gravar(raiz, 1, Consumo(10, 8) with { Ultima = new(Dia.AddMinutes(12), "conta", "plano", null!) });
        Gravar(raiz, 2, Consumo(10, 8) with { JanelasInterrompidas = null! });
        var resumo = Assert.Single(IndicadoresPorVersao.Ler(raiz, []));
        Assert.Equal(2, resumo.Medicoes);
        Assert.Equal(0, resumo.AmostrasCota);
    }

    [Fact]
    public void Contagem_incompleta_ou_repetida_das_sessoes_e_descartada()
    {
        using var raiz = Ambiente.PastaDeTeste("indicadores");
        var a = JsonNode.Parse("""{"id":"uma","tokens":{"input_tokens":100,"output_tokens":50}}""")!;
        Gravar(raiz, 1, Consumo(50, 2) with { SessoesTecnicas = [a.DeepClone(), a.DeepClone()] });
        Gravar(raiz, 2, Consumo(50, 2) with { SessoesTecnicas = [a.DeepClone(), new JsonObject()] });
        Gravar(raiz, 3, Consumo(50, 2) with { SessoesTecnicas = [a.DeepClone()] });
        Gravar(raiz, 4, Consumo(50, 2) with { Inicial = new(Dia, "outra", "plano", [new(300, 0, 50)]) });
        var r = Assert.Single(IndicadoresPorVersao.Ler(raiz, []));
        Assert.Equal(4, r.Entregas);
        Assert.Equal(2, r.Medicoes);
        Assert.Equal(3, r.AmostrasCota);
        Assert.Null(r.MediaTokens);
    }

    static ConsumoDoPlugin ConsumoDaFila()
    {
        const string a = "00000000-0000-0000-0000-000000000001", b = "00000000-0000-0000-0000-000000000002";
        static JsonNode Tecnica(string id, int entrada, int saida) =>
            JsonSerializer.SerializeToNode(new { id, tokens = new { input_tokens = entrada, output_tokens = saida } })!;
        // A primeira sessão foi retomada e o evento seguinte informou o saldo acumulado.
        return Consumo(160, 19) with
        {
            TurnosMedidos = 3,
            SessoesTecnicas = [Tecnica(a, 90, 10), Tecnica(b, 30, 5)],
            FilaDireta = new()
            {
                LeituraAtual = true,
                Sessoes = new()
                {
                    [a] = new() { Inicios = 2, Turnos = 2, Entrada = 90, Saida = 10 },
                    [b] = new() { Inicios = 1, Turnos = 1, Entrada = 30, Saida = 5 }
                }
            }
        };
    }

    [Theory]
    [InlineData("sem_leitura")]
    [InlineData("lista_vazia")]
    [InlineData("anterior")]
    [InlineData("faltou_sessao")]
    [InlineData("outra_sessao")]
    [InlineData("entrada_menor")]
    [InlineData("saida_menor")]
    [InlineData("turno_ausente")]
    [InlineData("evento_incompleto")]
    [InlineData("sem_identidades")]
    public void Fila_nao_reduz_media_com_telemetria_parcial_e_preserva_cota_independente(string falha)
    {
        using var raiz = Ambiente.PastaDeTeste("indicadores-fila");
        for (var n = 1; n <= 3; n++) Gravar(raiz, n, ConsumoDaFila());
        var parcial = ConsumoDaFila();
        var fila = parcial.FilaDireta!;
        var tecnicas = parcial.SessoesTecnicas!;
        switch (falha)
        {
            case "sem_leitura": parcial.SessoesTecnicas = null; break;
            case "lista_vazia": tecnicas.Clear(); break;
            case "anterior": fila.LeituraAtual = false; break;
            case "faltou_sessao": tecnicas.RemoveAt(1); break;
            case "outra_sessao": tecnicas[0]!["id"] = Guid.NewGuid().ToString("D"); break;
            case "entrada_menor":
                tecnicas[0]!["tokens"]!["input_tokens"] = 89;
                tecnicas[1]!["tokens"]!["input_tokens"] = 200; // o total esconde a lacuna
                break;
            case "saida_menor": tecnicas[0]!["tokens"]!["output_tokens"] = 9; break;
            case "turno_ausente": fila.Sessoes.Values.First().Inicios++; break;
            case "evento_incompleto": fila.Incompleta = true; break;
            case "sem_identidades": fila.Sessoes.Clear(); break;
        }
        Gravar(raiz, 4, parcial);
        var v = Assert.Single(IndicadoresPorVersao.Ler(raiz, []));
        Assert.Equal(4, v.Entregas);
        Assert.Equal(4, v.AmostrasCota);
        Assert.Equal(1, v.MediaCota5h);
        Assert.Equal(3, v.Medicoes);
        Assert.Equal(135, v.MediaTokens);
        Assert.NotNull(parcial.UsoDaSessao().Entrada);
    }
}
