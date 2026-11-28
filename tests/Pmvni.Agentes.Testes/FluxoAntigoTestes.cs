using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>Compatibilidade com o que o fluxo antigo de análise (o plugin "analise" do kit anterior) deixou no disco, com as fixtures de
/// <c>tests/corpus/fluxo-antigo</c>: as execuções continuam no histórico, o relatório já gravado abre, nada lança exceção e retomar é recusado com a
/// mensagem clara, sem alterar o registro.</summary>
[Collection("Ambiente")]
public sealed class FluxoAntigoTestes
{
    static string Fixture(string nome) => Path.Combine(Ambiente.Corpus("fluxo-antigo"), nome);

    /// <summary>Um registro do Editor com o <c>execucao.json</c> da fixture (o que o fluxo antigo gravava); <paramref name="ajustar"/> muda o JSON antes.</summary>
    static string RegistroAntigo(Revisao.Processo processo, string fixture, DateTime quando, Action<JsonObject>? ajustar = null)
    {
        string pasta;
        using (var r = RegistroExecucao.Criar(processo.Pasta, Provedor.ChatGpt, quando)) pasta = r.Pasta;
        var json = JsonNode.Parse(File.ReadAllText(Fixture(fixture)))!.AsObject();
        ajustar?.Invoke(json);
        File.WriteAllText(Path.Combine(pasta, "execucao.json"), json.ToJsonString());
        return pasta;
    }

    [Fact]
    public void execucoes_do_fluxo_antigo_continuam_no_historico_e_o_relatorio_gravado_abre()
    {
        using var t = Ambiente.PastaDeTeste("fluxo-antigo-historico");
        var processo = Ambiente.NovoProcesso(t);
        var pacote = Path.Combine(processo.Pasta, "RELATORIO_ANTIGO.rpmvni");
        File.WriteAllText(pacote, "relatório gravado pelo fluxo antigo (fictício)");
        var interrompida = RegistroAntigo(processo, "execucao-chatgpt-interrompida.json", new DateTime(2026, 11, 20, 10, 0, 0));
        var concluida = RegistroAntigo(processo, "execucao-claude-concluida.json", new DateTime(2026, 11, 19, 7, 0, 0), j => j["pmvrel"] = pacote);
        var estranha = RegistroAntigo(processo, "execucao-campos-estranhos.json", new DateTime(2026, 11, 18, 7, 0, 0));

        var itens = AnaliseHistorica.Listar(Path.Combine(t, "processos"));
        Assert.Equal(3, itens.Count);
        var i = Assert.Single(itens, h => h.Registro == interrompida);
        Assert.Equal((Provedor.ChatGpt, "interrompida"), (i.Provedor, i.Situacao));
        var c = Assert.Single(itens, h => h.Registro == concluida);
        Assert.Equal((Provedor.Claude, "concluida", pacote), (c.Provedor, c.Situacao, c.Pacote));
        Assert.Equal(pacote, AnaliseHistorica.Ler(processo, concluida)!.Pacote);   // o histórico abre o relatório já gravado
        Assert.Single(itens, h => h.Registro == estranha);

        // Nenhum deles é de um plugin atual: não entram na retomada automática nem na lista "Retomar análise".
        foreach (var registro in new[] { interrompida, concluida, estranha })
        {
            Assert.Null(OrquestradorAnalise.ProvedorDoRegistro(registro));
            Assert.False(OrquestradorAnalise.RegistroAnaliseChatGpt(registro));
        }
    }

    [Theory]
    [InlineData(Provedor.ChatGpt, "execucao-chatgpt-interrompida.json")]
    [InlineData(Provedor.Claude, "execucao-claude-concluida.json")]
    [InlineData(Provedor.Claude, "execucao-campos-estranhos.json")]
    public async Task retomar_uma_execucao_do_fluxo_antigo_e_recusado_sem_alterar_o_registro(Provedor p, string fixture)
    {
        using var t = Ambiente.PastaDeTeste("fluxo-antigo-retomada");
        var processo = Ambiente.NovoProcesso(t);
        var pasta = RegistroAntigo(processo, fixture, new DateTime(2026, 11, 20, 10, 0, 0));
        var antes = File.ReadAllBytes(Path.Combine(pasta, "execucao.json"));
        using var registro = RegistroExecucao.Abrir(pasta, processo.Pasta);
        var pedido = new PedidoExecucao(p, processo, Ambiente.PecasFalsas(t), ModoAcesso.Conta, Path.Combine(t, "dados"), null, [], registro) { Retomar = true };

        var fim = await Ambiente.Com(new OrquestradorAnalise().ExecutarAsync(pedido, new Coletor(), CancellationToken.None), TimeSpan.FromSeconds(30));

        Assert.Equal("falhou", fim.Situacao);
        Assert.Equal(OrquestradorAnalise.RetomadaDoFluxoAntigo, fim.Mensagem);
        Assert.Equal(antes, File.ReadAllBytes(Path.Combine(pasta, "execucao.json")));
        Assert.False(TravaExecucao.EmAndamento(processo.Pasta));
        Assert.False(Directory.Exists(Path.Combine(t, "dados")));                       // nenhuma pasta de execução do plugin foi criada
    }
}
