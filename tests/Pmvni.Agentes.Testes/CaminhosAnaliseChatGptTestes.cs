using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Pmvni.Agentes.Testes;

public partial class OrquestradorTestes
{
    static string TrabalhoOriginal(string dados, string processo, string registro, Provedor provedor)
    {
        var chave = SHA256.HashData(Encoding.UTF8.GetBytes(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(processo)).ToUpperInvariant()));
        return Path.Combine(dados, OrquestradorAnalise.NomeDoPlugin(provedor),
            Convert.ToHexString(chave)[..24], Path.GetFileName(registro));
    }

    static string DadosParaComprimento(Cena c, Provedor provedor, int comprimento)
    {
        // A base isolada dos controles da cena é curta mesmo se o checkout do Editor for longo.
        var raiz = PastaTeste.BaseDosControles(c.Processo.Pasta);
        var original = TrabalhoOriginal(raiz, c.Processo.Pasta, c.Registro.Pasta, provedor);
        var dados = Path.Combine(raiz, new string('d', comprimento - original.Length - 1));
        Assert.Equal(comprimento, TrabalhoOriginal(dados, c.Processo.Pasta, c.Registro.Pasta, provedor).Length);
        return dados;
    }

    static PedidoExecucao PedidoComCaminho(Cena c, string dados)
    {
        var skill = Path.Combine(c.Pasta, "analise-chatgpt");
        var refs = Directory.CreateDirectory(Path.Combine(skill, "references")).FullName;
        File.WriteAllText(Path.Combine(refs, "grupos.json"), "[]");
        File.WriteAllText(Path.Combine(skill, "SKILL.md"), "Teste local com agente falso");
        return c.Pedido(Provedor.ChatGpt) with
        {
            RotaCodex = "openai", RaizDados = dados,
            Pecas = c.Pecas with { AnaliseChatGpt = skill, VersaoAnaliseChatGpt = OrquestradorAnalise.VersaoMinimaAnaliseChatGpt, Node = c.Pecas.Codex }
        };
    }

    [Theory]
    [InlineData(Provedor.ChatGpt, 258)]
    [InlineData(Provedor.ChatGpt, 259)]
    [InlineData(Provedor.Claude, 266)]
    [InlineData(Provedor.Antigravity, 269)]
    public async Task CaminhoDaAnalise_IniciaProcessoNoLimiteDoWindowsEPreservaDescoberta(Provedor provedor, int comprimento)
    {
        using var c = new Cena("cwd", "ok", provedor);
        var dados = DadosParaComprimento(c, provedor, comprimento);
        var original = TrabalhoOriginal(dados, c.Processo.Pasta, c.Registro.Pasta, provedor);
        var pasta = OrquestradorAnalise.PastaAnaliseChatGpt(dados, c.Processo.Pasta, c.Registro.Pasta, provedor);
        if (comprimento <= 258) Assert.Equal(original, pasta);
        Assert.True(pasta.Length <= 258, $"O diretório de trabalho tem {pasta.Length} caracteres.");
        Directory.CreateDirectory(pasta);
        using var filho = ExecucaoProcesso.Iniciar(Ambiente.AgenteFalso, ["--version"], pasta, null,
            env => env.Remove("AGENTE_FALSO_CENARIO"), _ => { }, _ => { });
        Assert.Equal(0, await filho.Fim.WaitAsync(Limite));

        // A UI da retomada identifica o provedor pelo registro. Os indicadores usam dois níveis e o sufixo.
        Assert.Equal(pasta, OrquestradorAnalise.PastaAnaliseChatGpt(dados, c.Processo.Pasta, c.Registro.Pasta));
        var plugin = Path.Combine(dados, OrquestradorAnalise.NomeDoPlugin(provedor));
        Assert.Equal(pasta, Assert.Single(Directory.GetDirectories(Assert.Single(Directory.GetDirectories(plugin)),
            "*-" + Provedores.Sufixo(provedor))));
    }

    [Fact]
    public void CaminhoDaAnalise_IsolaProcessosERegistrosNoMesmoSegundoMesmoAposMudarARaiz()
    {
        using var c = new Cena("cwd", "ok", Provedor.ChatGpt);
        var dados = DadosParaComprimento(c, Provedor.ChatGpt, 265);
        var processo = c.Processo.Pasta;
        var registro = c.Registro.Pasta;
        var pasta = OrquestradorAnalise.PastaAnaliseChatGpt(dados, processo, registro);
        Assert.NotEqual(TrabalhoOriginal(dados, processo, registro, Provedor.ChatGpt), pasta);
        Assert.Equal(pasta, OrquestradorAnalise.PastaAnaliseChatGpt(dados, processo.ToUpperInvariant() + "\\", registro + "\\"));
        Assert.NotEqual(pasta, OrquestradorAnalise.PastaAnaliseChatGpt(dados, processo + "-outro", registro));
        Assert.NotEqual(pasta, OrquestradorAnalise.PastaAnaliseChatGpt(dados, processo, registro + "_2", Provedor.ChatGpt));
        Assert.NotEqual(pasta, OrquestradorAnalise.PastaAnaliseChatGpt(dados, processo, registro, Provedor.Claude));

        var copiada = Path.Combine(c.RaizDados, Path.GetRelativePath(dados, pasta));
        Directory.CreateDirectory(copiada);
        Assert.Equal(copiada, OrquestradorAnalise.PastaAnaliseChatGpt(c.RaizDados, processo, registro));
    }

    [Theory]
    [InlineData(258)]
    [InlineData(259)]
    public async Task CaminhoDaAnalise_RetomaMesmaEntregaSemOutraRodadaELocalizaAuditoria(int comprimento)
    {
        using var c = new Cena("cwd", "ok", Provedor.ChatGpt);
        var dados = DadosParaComprimento(c, Provedor.ChatGpt, comprimento);
        var pedido = PedidoComCaminho(c, dados);
        var rodadas = Path.Combine(c.Pasta, "rodadas.txt");
        var cenario = Path.Combine(c.Pasta, "cenario-plugin.json");
        File.WriteAllText(cenario, JsonSerializer.Serialize(new
        {
            analise_chatgpt = new { pacote = RelatorioFicticio(c), rodadas, pausa = "", montagem_invalida = "" }
        }));
        var orq = new OrquestradorAnalise
        {
            AmbienteExtra = new Dictionary<string, string> { ["AGENTE_FALSO_CENARIO"] = cenario },
            CaminhoTravaDoKit = c.TravaDoKit
        };
        using var prazo = new CancellationTokenSource(Limite);
        var pasta = OrquestradorAnalise.PastaAnaliseChatGpt(dados, c.Processo.Pasta, c.Registro.Pasta, Provedor.ChatGpt);
        var fim = await orq.ExecutarAsync(pedido, c.Progresso, prazo.Token);
        Assert.True(fim.Situacao == "aguardando_abertura", fim.Mensagem);
        var id = File.ReadAllText(Path.Combine(pasta, "id-execucao.txt"));
        var retomada = await orq.ExecutarAsync(pedido with { Retomar = true }, c.Progresso, prazo.Token);
        Assert.True(retomada.Situacao == "aguardando_abertura", retomada.Mensagem);
        Assert.Equal(fim.Documento, retomada.Documento);
        Assert.Single(File.ReadAllLines(rodadas));
        Assert.Equal(id, File.ReadAllText(Path.Combine(pasta, "id-execucao.txt")));
        Assert.Equal(2, DiarioAnaliseChatGpt.Listar(Path.Combine(pasta, DiarioAnaliseChatGpt.Pasta)).Count);
        File.WriteAllText(Path.Combine(pasta, "dados.json"), "{}"); // O agente falso não gera os itens para reauditoria.
        Assert.Equal(pasta, Assert.IsType<ExecucaoDoRelatorio>(ExecucaoDoRelatorio.Localizar(fim.Documento!)).Pasta);
    }

    [Theory]
    [InlineData(true, 259)]
    [InlineData(false, 310)]
    public async Task CaminhoDaAnalise_NaoAbandonaLegadoNemCriaSessaoQuandoARaizNaoCabe(bool legado, int comprimento)
    {
        using var c = new Cena("cwd", "ok", Provedor.ChatGpt);
        var dados = DadosParaComprimento(c, Provedor.ChatGpt, comprimento);
        var original = TrabalhoOriginal(dados, c.Processo.Pasta, c.Registro.Pasta, Provedor.ChatGpt);
        if (legado)
        {
            Directory.CreateDirectory(original);
            File.WriteAllText(Path.Combine(original, "id-execucao.txt"), "original");
            Assert.Equal(original, OrquestradorAnalise.PastaAnaliseChatGpt(dados, c.Processo.Pasta, c.Registro.Pasta));
        }
        var pedido = PedidoComCaminho(c, dados) with { Retomar = legado };
        var fim = await c.Orq().ExecutarAsync(pedido, c.Progresso, CancellationToken.None).WaitAsync(Limite);
        Assert.Equal("falhou", fim.Situacao);
        Assert.Contains("pasta de trabalho", fim.Mensagem, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("258", fim.Mensagem);
        if (legado)
        {
            Assert.Equal("original", File.ReadAllText(Path.Combine(original, "id-execucao.txt")));
            Assert.Single(Directory.EnumerateFileSystemEntries(original));
        }
        else Assert.False(Directory.Exists(dados));
    }
}
