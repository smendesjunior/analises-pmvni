using System.Text.Json.Nodes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

[Collection("Ambiente")]
public sealed class IaDespachoExecucaoTestes : IDisposable
{
    readonly PastaTeste pasta = Ambiente.PastaDeTeste("execucao-ia");
    readonly string? antes = Environment.GetEnvironmentVariable("TMP");

    public IaDespachoExecucaoTestes() => Environment.SetEnvironmentVariable("TMP", pasta.Caminho);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("TMP", antes);
        pasta.Dispose();
    }

    Task<string> Perguntar(string cenario, TimeSpan? limite = null, CancellationToken ct = default)
    {
        var caminho = Path.Combine(pasta, "cenario.json");
        File.WriteAllText(caminho, cenario);
        var saida = Path.GetRelativePath(Path.Combine(Ambiente.PastaTestes, "Pmvni.Revisao.Testes", "bin"), AppContext.BaseDirectory);
        var exe = Path.Combine(Ambiente.PastaTestes, "AgenteFalso", "bin", saida, "AgenteFalso.exe");
        var extras = Directory.CreateDirectory(Path.Combine(pasta, "referencias"));
        var op = new IaDespacho.OpcoesIa(Limite: limite, Ambiente: env =>
        {
            env["AGENTE_FALSO_CENARIO"] = caminho;
            foreach (var chave in new[] { "OPENAI_API_KEY", "CODEX_API_KEY", "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN" })
                env.Remove(chave);
        });
        return IaDespacho.PerguntarAsync(null, exe, "Medida de 5 m².", ct, pasta, [extras.FullName], op);
    }

    [Fact]
    public async Task Aviso_de_diagnostico_nao_contamina_o_catalogo_mcp()
    {
        var resposta = await Perguntar("""{"aviso_mcp":"Aviso fictício","ultima_mensagem":"Conferido.","delivery":"ausente"}""");
        Assert.Equal("Conferido.", resposta);
    }

    [Fact]
    public async Task Entrega_mensagem_final_em_utf8_com_pasta_extra_e_remove_temporario()
    {
        var resposta = await Perguntar("""{"ultima_mensagem":"Confirme a área.","eventos":["diagnóstico"],"delivery":"ausente"}""");
        Assert.Equal("Confirme a área.", resposta);
        var recebido = JsonNode.Parse(File.ReadAllText(Path.Combine(pasta, ".pmvni-ai", "agente-falso", "recebido.json")))!;
        var entrada = recebido["entrada"]!.GetValue<string>();
        Assert.Contains("Medida de 5 m².", entrada);
        Assert.Contains(Path.Combine(pasta, "referencias"), entrada);
        var args = recebido["argv"]!.AsArray().Select(a => a!.GetValue<string>()).ToList();
        var arquivo = args[args.IndexOf("--output-last-message") + 1];
        Assert.Equal(pasta.Caminho, Path.GetDirectoryName(arquivo));
        Assert.False(File.Exists(arquivo));
    }

    [Fact]
    public async Task Sem_mensagem_final_usa_saida_padrao_e_informa_erros_do_programa()
    {
        Assert.Equal("sem arquivo", (await Perguntar("""{"eventos":["sem arquivo"],"delivery":"ausente"}""")).Trim());
        var erro = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Perguntar("""{"codigo":3,"erro":["Erro fictício"],"eventos":["rascunho"],"delivery":"ausente"}"""));
        Assert.Contains("Erro fictício", erro.Message);
        var semTexto = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Perguntar("""{"codigo":5,"delivery":"ausente"}"""));
        Assert.Contains("código 5", semTexto.Message);
        var login = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Perguntar("""{"codigo":1,"eventos":["Please login"],"delivery":"ausente"}"""));
        Assert.Contains("venceu", login.Message);
    }

    [Fact]
    public async Task Processo_interrompido_distingue_cancelamento_e_limite()
    {
        const string lento = """{"dormir_ms":30000,"delivery":"ausente"}""";
        var limite = await Assert.ThrowsAsync<InvalidOperationException>(() => Perguntar(lento, TimeSpan.FromMilliseconds(250)));
        Assert.Contains("interrompida", limite.Message);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Perguntar(lento, ct: cts.Token));
        Assert.Empty(Directory.GetFiles(pasta, "pmvni-ia-*.txt"));
    }

    [Fact]
    public void Edicao_livre_preserva_paragrafos_e_lista_da_resposta()
    {
        var pedido = IaAjusteTexto.PromptLivre("  Separe os itens. ", "**Medidas**", TipoDespacho.Correcao, " térreo ", " item 12 ", " seção 8 ");
        Assert.Contains("\"Separe os itens.\"", pedido);
        foreach (var campo in new[] { "térreo", "item 12", "seção 8", "**Medidas**" })
            Assert.Contains("\"" + campo + "\"", pedido);
        Assert.Equal("**Medidas**\n- Área", IaAjusteTexto.LerMarkdown("```markdown\nTexto ajustado: “**Medidas**\n- Área”\n```"));
        Assert.Null(IaAjusteTexto.LerMarkdown("Texto ajustado: \"\""));
    }
    [Theory]
    [InlineData(TipoDespacho.Correcao)]
    [InlineData(TipoDespacho.Aprovacao)]
    [InlineData(TipoDespacho.Entrega)]
    [InlineData(TipoDespacho.Devolucao)]
    [InlineData(TipoDespacho.Generico)]
    public void Instrucao_da_previa_edita_o_paragrafo_pela_chave_e_preserva_os_demais(TipoDespacho tipo)
    {
        var r = new RascunhoDespacho(tipo, "1/2099", "Exemplo", "Teste", new DateOnly(2099, 1, 1), []);
        var paragrafos = new[]
        {
            new ParagrafoPrevia("Texto recebido", EstiloPrevia.Corpo, null, "texto:3", "Texto recebido") { Grupo = "bloco:1" },
            new ParagrafoPrevia("Texto oculto", EstiloPrevia.Corpo, null, "texto:4", "Texto oculto") { Oculto = true }
        };
        var campos = IaDespacho.CamposDaPrevia(paragrafos);
        var prompt = IaDespacho.Prompt(r, "Escreva Revisado", campos);
        Assert.Contains("Texto recebido", prompt);
        Assert.DoesNotContain("Texto oculto", prompt);
        Assert.Null(IaDespacho.LerEdicao("""{"campos":{"texto:4":"Outra edição"}}""", tipo, campos));
        var edicao = IaDespacho.LerEdicao("""{"campos":{"texto:3":"**Revisado**"}}""", tipo, campos);
        Assert.NotNull(edicao);
        IaDespacho.AplicarEdicao(r, edicao, campos);
        Assert.Equal("Revisado", r.TextoDoModelo(3));
        Assert.True(r.Rico("texto:3", "Revisado")!.Paragrafos.Single().Trechos.Single().Negrito);
        Assert.Equal("Teste", r.Assunto);
    }

}
