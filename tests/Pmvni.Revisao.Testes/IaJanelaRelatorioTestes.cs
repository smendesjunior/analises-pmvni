using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Agentes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

[Collection("Ambiente")]
public sealed class IaJanelaRelatorioTestes
{
    [Theory]
    [InlineData("""{"situacao":"ATENDE","titulo":null}""")]
    [InlineData("""{"situacao":"ATENDE","verificacao":42}""")]
    [InlineData("""{"situacao":"NAO_ATENDE","titulo":"  "}""")]
    [InlineData("""{"titulo":"Primeiro","titulo":"Último"}""")]
    public void Item_sem_texto_valido_nao_altera_a_situacao(string saida) =>
        Assert.Null(IaAjusteItem.Ler(saida));

    [Theory]
    [InlineData("""{"texto":"  "}""")]
    [InlineData("""{"texto":null}""")]
    [InlineData("""{"texto":"Título","outra":"base"}""")]
    [InlineData("""{"texto":"Primeiro","texto":"Último"}""")]
    public void Melhorar_nao_esvazia_o_campo_nem_aceita_mais_de_uma_resposta(string saida) =>
        Assert.Null(IaAjusteItem.LerCampo(saida));

    [Fact]
    public void Melhorar_aceita_acentos_e_chaves_no_texto_e_aplica_o_limite()
    {
        var limite = new string('ç', 12000);
        Assert.Equal(limite, IaAjusteItem.LerCampo(JsonSerializer.Serialize(new { texto = limite })));
        Assert.Null(IaAjusteItem.LerCampo(JsonSerializer.Serialize(new { texto = limite + "x" })));
        Assert.Equal("Área {m²}", IaAjusteItem.LerCampo("""{"texto":"Área {m²}"}"""));
    }

    [Theory]
    [InlineData("""{"indices/01":{}}""")]
    [InlineData("""{"indices/01":{"nome":5}}""")]
    [InlineData("""{"indices/01":{"projeto":"1","projeto":"2"}}""")]
    [InlineData("""{"indices/01":{"justificativa":"altera sem campo"}}""")]
    [InlineData("""{"indices/01":{"situacao":"SEM_DADOS"}}""")]
    [InlineData("""{"indices/01":{"novos_vaos":[{"medidas":"2 x 3"}]}}""")]
    [InlineData("""{"ambientes/01":{"novos_vaos":[{"codigo":"P1"}]}}""")]
    [InlineData("""{"ambientes/01":{"novos_vaos":[{"medidas":"2 x 3","medidas":"1 x 2"}]}}""")]
    public void Tabela_malformada_nao_vale_como_conferida(string saida)
    {
        string[] ids = ["indices/01", "ambientes/01"];
        Assert.Null(IaRecalculoIndices.Ler(saida, ids));
        Assert.Empty(IaRecalculoIndices.LerNovosVaos(saida, ids));
        Assert.Empty(IaRecalculoIndices.Ler("{}", ids)!);
    }

    [Fact]
    public void Reauditoria_mantem_o_catalogo_do_antigravity_e_o_nivel_escolhido()
    {
        var misto = CatalogoIa.ModelosAntigravity.Concat(new ModeloIa[]
        {
            new("claude-exemplo", "Exemplo", [], null), new("gpt-exemplo", "Exemplo", [], null)
        }).ToList();
        var modelos = FluxoReauditoria.Modelos(Provedor.Antigravity, misto);
        Assert.Equal(CatalogoIa.ModelosAntigravity, modelos);
        var ultimo = modelos[^1];
        Assert.Equal((ultimo.Id, ultimo.Niveis[^1]), FluxoReauditoria.Padrao(modelos, ultimo.Id, ultimo.Niveis[^1]));
    }

    [Fact]
    public async Task Consultas_curtas_passam_pelo_agente_local_sem_arquivos_e_preservam_o_pedido()
    {
        using var pasta = Ambiente.PastaDeTeste("ia-janela");
        var anterior = Environment.GetEnvironmentVariable("TMP");
        try
        {
            Environment.SetEnvironmentVariable("TMP", pasta.Caminho);
            var caminho = Path.Combine(pasta, "resposta.json");
            var bin = Path.GetRelativePath(Path.Combine(Ambiente.PastaTestes, "Pmvni.Revisao.Testes", "bin"), AppContext.BaseDirectory);
            var exe = Path.Combine(Ambiente.PastaTestes, "AgenteFalso", "bin", bin, "AgenteFalso.exe");
            var opcoes = new IaDespacho.OpcoesIa(SemArquivos: true, Ambiente: env =>
            {
                env["AGENTE_FALSO_CENARIO"] = caminho;
                foreach (var chave in Provedores.VariaveisRemovidas) env.Remove(chave);
            });
            async Task<string> Perguntar(string prompt, string resposta)
            {
                File.WriteAllText(caminho, JsonSerializer.Serialize(new { ultima_mensagem = resposta, delivery = "ausente" }));
                var saida = await IaDespacho.PerguntarAsync(null, exe, prompt, CancellationToken.None, pasta, [pasta.Caminho], opcoes);
                var json = Path.Combine(IaDespacho.PastaVazia(), ".pmvni-ai", "agente-falso", "recebido.json");
                var recebido = JsonNode.Parse(File.ReadAllText(json))!;
                Assert.Equal(prompt, recebido["entrada"]!.GetValue<string>());
                var args = recebido["argv"]!.AsArray().Select(v => v!.GetValue<string>()).ToList();
                Assert.Contains("--ephemeral", args);
                Assert.Contains("shell_tool", args);
                Assert.DoesNotContain("--add-dir", args);
                return saida;
            }
            var campos = Campos.Editaveis.ToDictionary(k => k, k => "Texto para " + k);
            var limites = IaAjusteItem.Limites(campos, campos);
            var prompt = IaAjusteItem.Prompt(null, "ATENDE", true, "Conferir área.", campos, limites);
            var item = IaAjusteItem.Ler(await Perguntar(prompt, """{"titulo":"Área no térreo"}"""));
            Assert.Equal("Área no térreo", item!["titulo"]);
            var linhas = new Dictionary<string, Dictionary<string, string>> { ["indices/01"] = new() { ["projeto"] = "20 m²" } };
            var tabela = IaRecalculoIndices.Prompt("indices", "indices/01", linhas, "Recalcular.", []);
            var alteradas = IaRecalculoIndices.Ler(await Perguntar(tabela, """{"indices/01":{"projeto":"24 m²"}}"""), linhas.Keys);
            Assert.Equal("24 m²", alteradas!["indices/01"]["projeto"]);
            Assert.Equal("Título", IaAjusteItem.LerCampo(await Perguntar("Melhorar o título.", """{"texto":"Título"}""")));
            var opcoesMapa = MapaDaJanela.Opcoes(null);
            var mapa = MapaDaJanela.InterpretarResposta(await Perguntar("Tirar as cotas.", """{"cotas":false}"""), opcoesMapa);
            Assert.False(mapa!.Novas!.Cotas);
            Assert.Equal(opcoesMapa.Quadro, mapa.Novas.Quadro);
            Assert.Empty(Directory.GetFiles(pasta, "pmvni-ia-*.txt"));
        }
        finally { Environment.SetEnvironmentVariable("TMP", anterior); }
    }
}
