using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>2026-11-29: Reauditar (só a auditoria final de um relatório já gerado): a pasta da execução achada pelo relatório aberto, o pedido
/// curto ao coordenador e o perfil gravado só na cópia do plugin da execução.</summary>
[Collection("Ambiente")]
public sealed class ReauditoriaTestes
{
    static string NovaPastaDeExecucao(string raiz)
    {
        var pasta = Directory.CreateDirectory(Path.Combine(raiz, "dados", "analise-chatgpt", "ABC", "exec")).FullName;
        File.WriteAllText(Path.Combine(pasta, "id-execucao.txt"), "\"id-123\"");
        File.WriteAllText(Path.Combine(pasta, "dados.json"), "{}");
        return pasta;
    }

    static string Relatorio(Pmvni.Revisao.Processo processo, string nome)
    {
        var etapa = Directory.CreateDirectory(Path.Combine(processo.Pasta, "DESPACHO 01 - 2099-01-01")).FullName;
        var arquivo = Path.Combine(etapa, nome);
        GravarPublicado(arquivo);
        return arquivo;
    }

    internal static void GravarPublicado(string arquivo)
    {
        var exemplo = Ambiente.Corpus("curto.json");
        Pacote.Gravar(arquivo, Importador.Importar(File.ReadAllBytes(exemplo), exemplo, ModeloOficial.Carregar(), ContextoUsuario.Atual()), null);
    }

    internal static void Recibo(string pasta, string arquivo)
    {
        var a = Pacote.Ler(arquivo);
        File.WriteAllText(Path.Combine(pasta, "relatorio.rpmvni.publicacao.json"), new JsonObject
        {
            ["destino"] = arquivo, ["sha256"] = a.Disco.Sha256, ["concluida"] = true,
            ["original_sha256"] = a.Conteudo.Manifesto.Partes["original/recebido.json"]
        }.ToJsonString());
    }

    [Fact]
    public void original_recem_importado_tem_a_mesma_identidade_depois_de_salvar()
    {
        using var t = Ambiente.PastaDeTeste("reauditar-importado");
        var exemplo = Ambiente.Corpus("curto.json");
        var novo = Importador.Importar(File.ReadAllBytes(exemplo), exemplo, ModeloOficial.Carregar(), ContextoUsuario.Atual());
        var id = ExecucaoDoRelatorio.Identidade(novo);
        var arquivo = Path.Combine(t, "primeiro.rpmvni");
        Pacote.Gravar(arquivo, novo, null);
        Assert.Equal(id, ExecucaoDoRelatorio.Identidade(Pacote.Ler(arquivo).Conteudo));
    }

    [Fact]
    public void recibo_legado_apos_edicao_exige_copia_publicada_intacta()
    {
        using var t = Ambiente.PastaDeTeste("reauditar-legado");
        var processo = Ambiente.NovoProcesso(t);
        var pasta = NovaPastaDeExecucao(t);
        var arquivo = Relatorio(processo, "legado.rpmvni");
        using var registro = RegistroExecucao.Criar(processo.Pasta, Provedor.ChatGpt, DateTime.Now);
        registro.Atualizar(o => { o["plugin"] = "analise-chatgpt"; o["provedor"] = "chatgpt"; o["pasta_de_trabalho"] = pasta; });
        var aberto = Pacote.Ler(arquivo);
        File.WriteAllText(Path.Combine(pasta, "relatorio.rpmvni.publicacao.json"),
            new JsonObject { ["destino"] = arquivo, ["sha256"] = aberto.Disco.Sha256, ["concluida"] = true }.ToJsonString());
        Assert.NotNull(ExecucaoDoRelatorio.Localizar(arquivo));
        var copia = Path.Combine(pasta, "relatorio.rpmvni");
        File.Copy(arquivo, copia);
        aberto.Conteudo.Projeto.Documento["nota"] = "edição";
        Pacote.Gravar(arquivo, aberto.Conteudo, aberto.Disco);
        Assert.NotNull(ExecucaoDoRelatorio.Localizar(arquivo));
        File.Delete(copia);
        Assert.Null(ExecucaoDoRelatorio.Localizar(arquivo));
    }

    [Fact]
    public void acha_a_execucao_pelo_relatorio_publicado_e_pelas_reauditorias_anteriores()
    {
        using var t = Ambiente.PastaDeTeste("reauditar-localizar");
        var processo = Ambiente.NovoProcesso(t);
        var pasta = NovaPastaDeExecucao(t);
        var original = Relatorio(processo, "original.rpmvni");
        var novo = Relatorio(processo, "reauditado.rpmvni");
        var outro = Relatorio(processo, "outro.rpmvni");
        using var registro = RegistroExecucao.Criar(processo.Pasta, Provedor.ChatGpt, DateTime.Now);
        registro.Atualizar(o =>
        {
            o["plugin"] = "analise-chatgpt";
            o["provedor"] = "chatgpt";
            o["pasta_de_trabalho"] = pasta;
            o["pmvrel"] = novo;
            o["reauditorias"] = new JsonArray(new JsonObject { ["relatorio_original"] = original, ["relatorio"] = novo });
        });

        Assert.Null(ExecucaoDoRelatorio.Localizar(novo)); // caminho sozinho não comprova a origem
        Recibo(pasta, original);
        var achada = Assert.IsType<ExecucaoDoRelatorio>(ExecucaoDoRelatorio.Localizar(novo));
        Assert.Equal(Path.GetFullPath(pasta), achada.Pasta);
        Assert.Equal(Provedor.ChatGpt, achada.Provedor);
        Assert.Equal(processo.Pasta, achada.Processo.Pasta, StringComparer.OrdinalIgnoreCase);
        Assert.NotNull(ExecucaoDoRelatorio.Localizar(original));
        Assert.Null(ExecucaoDoRelatorio.Localizar(outro));
        var aberto = Pacote.Ler(novo);
        aberto.Conteudo.Projeto.Documento["nota"] = "alteração do analista";
        var edicao = Pacote.Gravar(novo, aberto.Conteudo, aberto.Disco);
        Assert.NotNull(ExecucaoDoRelatorio.Localizar(novo));
        Pacote.Gravar(novo, aberto.Conteudo with { Recebido = [.. aberto.Conteudo.Recebido, 32] }, edicao);
        Assert.Null(ExecucaoDoRelatorio.Localizar(novo));
        Assert.NotNull(ExecucaoDoRelatorio.Localizar(original));
    }

    [Fact]
    public void acha_pelo_recibo_de_publicacao_e_recusa_pasta_que_sumiu()
    {
        using var t = Ambiente.PastaDeTeste("reauditar-recibo");
        var processo = Ambiente.NovoProcesso(t);
        var pasta = NovaPastaDeExecucao(t);
        var relatorio = Relatorio(processo, "publicado.rpmvni");
        File.WriteAllText(Path.Combine(pasta, "relatorio.rpmvni.publicacao.json"),
            new JsonObject { ["destino"] = relatorio, ["sha256"] = "00" }.ToJsonString());
        using var registro = RegistroExecucao.Criar(processo.Pasta, Provedor.Claude, DateTime.Now);
        registro.Atualizar(o => { o["plugin"] = "analise-claude"; o["provedor"] = "claude"; o["pasta_de_trabalho"] = pasta; });

        Assert.Null(ExecucaoDoRelatorio.Localizar(relatorio));
        Recibo(pasta, relatorio);
        Assert.Equal(Provedor.Claude, ExecucaoDoRelatorio.Localizar(relatorio)?.Provedor);
        File.Delete(Path.Combine(pasta, "dados.json"));
        Assert.NotNull(OrquestradorAnalise.MotivoSemReauditoria(pasta));
        Assert.Null(ExecucaoDoRelatorio.Localizar(relatorio));
        Assert.NotNull(OrquestradorAnalise.MotivoSemReauditoria(Path.Combine(t, "nao-existe")));
    }

    [Theory]
    [InlineData(Provedor.ChatGpt)]
    [InlineData(Provedor.Claude)]
    public void reauditoria_direta_destaca_so_a_prioridade_dos_itens_pedidos(Provedor provedor)
    {
        var p = new JsonObject { ["cotas"] = 1, ["area"] = 2, ["outro"] = 1 };
        var grupos = new Dictionary<string, int> { ["cotas"] = 5 };
        string Pedido(JsonObject? prioridade) => OrquestradorAnalise.PedidoDoAuditorDireto(
            provedor, "SKILL.md", "plugin", "exec", ["cotas", "area", "anterior"], grupos, prioridades: prioridade);
        var pedido = Pedido(p);
        Assert.Contains("cotas (grupo 05) [prioridade 1], area, anterior.", pedido);
        Assert.DoesNotContain("outro [prioridade 1]", pedido);
        Assert.Contains("decisivo ou de prioridade 1", pedido);
        Assert.DoesNotContain("[prioridade 1]", Pedido(null));
    }

    [Fact]
    public void pedido_do_relatorio_inteiro_roda_so_a_auditoria_pelo_auditor()
    {
        var pedido = OrquestradorAnalise.PedidoDeReauditoria(Provedor.ChatGpt, @"C:\exec\plugin-da-execucao\SKILL.md", "id-123", null,
            [], new Dictionary<string, int>());
        Assert.Contains("Rode apenas a auditoria final conforme references/auditoria-final.md", pedido);
        Assert.Contains("Não refaça a análise dos grupos", pedido);
        Assert.Contains("spawn_agent", pedido);
        Assert.Contains("references/perfil-auditoria.json", pedido);
        Assert.Contains("Audite todos os itens", pedido);
        Assert.Contains("lotes de até 15 itens", pedido);
        Assert.Contains("\"Auditoria em lotes\"", pedido);
        Assert.Contains("auditoria-final.json e conferencia.json", pedido);
        Assert.Contains("entrega-plugin.rpmvni", pedido);
        Assert.Contains("id_execucao=\"id-123\"", pedido);
        Assert.DoesNotContain("Corrija:", pedido);
    }

    [Fact]
    public void instrucao_do_analista_vai_no_pedido_e_prevalece_so_no_que_pedir()
    {
        var instrucao = OrquestradorAnalise.PedidoDaInstrucao("  Corrija os cálculos usando a zona ZR2 como base.  ");
        Assert.Contains("\"Corrija os cálculos usando a zona ZR2 como base.\"", instrucao);
        Assert.Contains("prevalece sobre a regra de não refazer a análise, só no que pedir", instrucao);
        Assert.Contains("índices urbanísticos e iluminação e ventilação", instrucao);
        Assert.Contains("ordem e a quantidade das linhas", instrucao);
        Assert.Contains("veio do pedido do analista", instrucao);
        Assert.Contains("não invente", instrucao);
        Assert.Contains("audite o relatório inteiro", instrucao);
    }

    [Fact]
    public void pedido_de_itens_cita_os_grupos_e_mantem_os_demais_registros()
    {
        var pedido = OrquestradorAnalise.PedidoDeReauditoria(Provedor.Claude, @"C:\exec\SKILL.md", "id-9", "analise-claude-exec",
            ["it_07", "it_08"], new Dictionary<string, int> { ["it_07"] = 4 }, pendencia: "faltou o item it_08");
        Assert.Contains("analise-claude-exec:auditor", pedido);
        Assert.Contains("O lote desta reauditoria são os itens it_07 (grupo 04), it_08", pedido);
        Assert.Contains("\"Auditoria em lotes\"", pedido);
        Assert.DoesNotContain("Audite todos os itens", pedido);
        Assert.EndsWith("Corrija: faltou o item it_08", pedido);
    }

    [Fact]
    public void copia_da_analise_anterior_ao_kit_nao_e_reaproveitada()
    {
        using var t = Ambiente.PastaDeTeste("reauditar-copia");
        string Skill(string nome, string regra)
        {
            var s = Directory.CreateDirectory(Path.Combine(t, nome)).FullName;
            Directory.CreateDirectory(Path.Combine(s, "references"));
            File.WriteAllText(Path.Combine(s, "references", "auditoria-final.md"), regra);
            return s;
        }
        var instalado = Skill("instalado", "## Auditoria em lotes\nUse analise-claude:auditor.");
        Assert.True(OrquestradorAnalise.CopiaAtual(Skill("igual", "## Auditoria em lotes\nUse analise-claude-exec:auditor."), instalado));
        Assert.False(OrquestradorAnalise.CopiaAtual(Skill("antiga", "Regra antiga."), instalado));
    }

    [Fact]
    public void grupos_dos_itens_vem_do_fechamento()
    {
        using var t = Ambiente.PastaDeTeste("reauditar-grupos");
        File.WriteAllText(Path.Combine(t, "conferencia.json"),
            """{"itens":[{"id":"a","grupo":3},{"id":"b","grupo":15},{"id":"c"}]}""");
        var grupos = OrquestradorAnalise.GruposDosItens(t, ["a", "c", "z"]);
        Assert.Equal(3, grupos["a"]);
        Assert.False(grupos.ContainsKey("b"));
        Assert.False(grupos.ContainsKey("c"));
    }

    [Fact]
    public void perfil_da_reauditoria_vai_so_para_a_copia_e_para_o_agente_claude()
    {
        using var t = Ambiente.PastaDeTeste("reauditar-perfil");
        var skill = Directory.CreateDirectory(Path.Combine(t, "copia", "skills", "analise-claude")).FullName;
        Directory.CreateDirectory(Path.Combine(skill, "references"));
        File.WriteAllText(Path.Combine(skill, "references", "perfil-auditoria.json"), """{"modelo":"claude-opus-5-5","esforco":"medium"}""");
        var agentes = Directory.CreateDirectory(Path.Combine(t, "copia", "agents")).FullName;
        File.WriteAllLines(Path.Combine(agentes, "auditor.md"), ["---", "name: auditor", "description: x", "model: claude-opus-5-5", "effort: medium", "---", "corpo"]);

        PerfisDoPlugin.DefinirAuditoria(skill, Provedor.Claude, new PerfilDoPlugin("claude-sonnet-5-5", "high"));

        var perfil = JsonNode.Parse(File.ReadAllText(Path.Combine(skill, "references", "perfil-auditoria.json")))!;
        Assert.Equal("claude-sonnet-5-5", perfil["modelo"]!.GetValue<string>());
        Assert.Equal("high", perfil["esforco"]!.GetValue<string>());
        var agente = File.ReadAllLines(Path.Combine(agentes, "auditor.md"));
        Assert.Contains("model: claude-sonnet-5-5", agente);
        Assert.Contains("effort: high", agente);
        Assert.Contains("corpo", agente);
        Assert.Throws<InvalidDataException>(() => PerfisDoPlugin.DefinirAuditoria(skill, Provedor.ChatGpt, new PerfilDoPlugin("x y", "high")));
    }

    [Theory]
    [InlineData("modelo-invalido", "---\nname: auditor\nmodel: claude-opus-5-5\neffort: medium\n---")]
    [InlineData("claude-sonnet-5-5", "---\nname: auditor\nmodel: claude-opus-5-5\n---")]
    [InlineData("claude-sonnet-5-5", "")]
    public void ReauditoriaClaudeRecusadaPreservaPerfilEAgente(string modelo, string cabecalho)
    {
        using var t = Ambiente.PastaDeTeste("reauditar-perfil-recusado");
        var skill = Path.Combine(t, "skills", "analise-claude");
        var perfil = Path.Combine(Directory.CreateDirectory(Path.Combine(skill, "references")).FullName, "perfil-auditoria.json");
        var agente = Path.Combine(Directory.CreateDirectory(Path.Combine(t, "agents")).FullName, "auditor.md");
        const string anterior = """{"modelo":"claude-opus-5-5","esforco":"medium"}""";
        File.WriteAllText(perfil, anterior);
        File.WriteAllText(agente, cabecalho);

        Assert.Throws<InvalidDataException>(() => PerfisDoPlugin.DefinirAuditoria(skill, Provedor.Claude, new(modelo, "high")));
        Assert.Equal(anterior, File.ReadAllText(perfil));
        Assert.Equal(cabecalho, File.ReadAllText(agente));
    }
}
