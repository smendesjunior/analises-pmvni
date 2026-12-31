using System.Text.Json.Nodes;
using Pmvni.Revisao;
using Xunit;
using static Pmvni.Agentes.OrquestradorAnalise;

namespace Pmvni.Agentes.Testes;

public partial class OrquestradorTestes
{
    static string ClaudeSintetico(string kit, string versao, bool grupos)
    {
        var pacote = Path.Combine(kit, "01 - PLUGINS", "plugins", "analise-claude");
        var skill = Path.Combine(pacote, "skills", "analise-claude");
        void Criar(string pasta, string nome, string texto) =>
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(pasta).FullName, nome), texto);
        Criar(Path.Combine(pacote, ".claude-plugin"), "plugin.json", new JsonObject { ["version"] = versao }.ToJsonString());
        Criar(skill, "SKILL.md", "Teste");
        if (grupos) Criar(Path.Combine(skill, "references"), "grupos.json", "[]");
        Criar(Path.Combine(skill, "references"), "perfil-auditoria.json", """{"modelo":"claude-teste","esforco":"medium"}""");
        foreach (var nome in new[] { "grupo", "auditor" })
            Criar(Path.Combine(pacote, "agents"), nome + ".md", "---\nname: teste\nmodel: claude-teste\neffort: medium\n---\n");
        return skill;
    }

    [Fact]
    public void RetomadaDaAnalise_CopiaPreservadaERecriadaInformamVersoesEfetivas()
    {
        using var c = new Cena("origem-plugin", "ok", Provedor.Claude);
        var a = ClaudeSintetico(Path.Combine(c.Pasta, "antigo"), "1.0.5", true);
        var b = ClaudeSintetico(Path.Combine(c.Pasta, "atual"), "1.0.6", true);
        var pedido = c.Pedido(Provedor.Claude);
        var execucao = Path.Combine(c.Pasta, "execucao");
        void Iniciar(string skill, bool retomada, bool existente)
        {
            var efetiva = PerfisDoPlugin.PrepararExecucao(skill, execucao, c.RaizDados, retomada, Provedor.Claude);
            Iniciou(pedido with { Retomar = retomada, Pecas = c.Pecas with { AnaliseClaude = skill, VersaoAnaliseClaude = "1.0.6" } },
                DateTimeOffset.UtcNow, "falso", [], efetiva, existente);
        }
        Iniciar(a, false, false);
        Iniciar(b, true, true);
        Directory.Move(Path.Combine(execucao, "plugin-da-execucao"), Path.Combine(execucao, "copia-preservada"));
        Iniciar(b, true, false);
        var dados = c.Execucao();
        Assert.Equal("1.0.5", dados["versao_do_plugin"]!.ToString());
        Assert.Equal("1.0.5", dados["retomadas"]![0]!["versao_do_plugin"]!.ToString());
        Assert.Equal("1.0.6", dados["retomadas"]![1]!["versao_do_plugin"]!.ToString());
        Assert.Equal("copia_recriada", dados["retomadas"]![1]!["origem_do_plugin"]!.ToString());
    }

    [Fact]
    public void RetomadaDaAnalise_ClaudePrefereVersaoIntegraEIndicaRecursosAusentes()
    {
        using var t = Ambiente.PastaDeTeste("plugin-incompleto");
        var anterior = Path.Combine(t, "anterior");
        var atual = Path.Combine(t, "atual");
        var a = ClaudeSintetico(anterior, "1.0.5", true);
        ClaudeSintetico(atual, "1.0.6", false);
        File.WriteAllText(Path.Combine(t, "claude.exe"), "");
        var opcoes = new OpcoesLocalizacao(t, t, [t], atual, null) { PastaKitAnalise = atual, KitsAlternativos = [anterior] };
        Assert.Equal(a, Localizacao.Ler(opcoes).AnaliseClaude);
        File.Delete(Path.Combine(a, "references", "grupos.json"));
        var pecas = Localizacao.Ler(opcoes);
        Assert.Null(pecas.AnaliseClaude);
        Assert.Contains("references/grupos.json", MotivoDoPlugin(Provedor.Claude, pecas));
    }

    [Fact]
    public async Task RetomadaDaAnalise_ReservaExclusivaImpedeCopiaEIdOrfaoNaoRebaixaProtocolo()
    {
        using var c = new Cena("analise-reservada", "ok", Provedor.Claude);
        var skill = ClaudeSintetico(c.Pasta, "1.0.5", true);
        var pe = c.Pedido(Provedor.Claude) with
        {
            Pecas = c.Pecas with { AnaliseClaude = skill, VersaoAnaliseClaude = "1.0.5", Node = c.Pecas.Claude }
        };
        var trabalho = PastaAnaliseChatGpt(c.RaizDados, c.Processo.Pasta, c.Registro.Pasta);
        using (File.Open(c.TravaDoKit, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            var bloqueada = await c.Orq().ExecutarAsync(pe, c.Progresso, default);
            Assert.Contains("exclusivo", bloqueada.Mensagem);
            Assert.False(Directory.Exists(trabalho));
        }
        Directory.CreateDirectory(trabalho);
        var id = Path.Combine(trabalho, "id-execucao.txt");
        File.WriteAllText(id, "execucao-sem-manifesto");
        var retomada = await c.Orq().ExecutarAsync(pe with { Retomar = true }, c.Progresso, default);
        Assert.Contains("entrada-editor.json", retomada.Mensagem);
        Assert.Equal("execucao-sem-manifesto", File.ReadAllText(id));
        Assert.False(Directory.Exists(Path.Combine(trabalho, "plugin-da-execucao")));
    }

    [Fact]
    public async Task RetomadaDaAnalise_DescobertaIncompletaFicaRegistradaEPranchaAutomaticaPodeSerCopiada()
    {
        using var c = new Cena("pecas-inacessiveis", "ok", Provedor.Claude);
        var skill = ClaudeSintetico(c.Pasta, "1.0.5", true);
        var pe = c.Pedido(Provedor.Claude) with
        {
            Pecas = c.Pecas with { AnaliseClaude = skill, VersaoAnaliseClaude = "1.0.5", Node = c.Pecas.Claude }
        };
        var trabalho = PastaAnaliseChatGpt(c.RaizDados, c.Processo.Pasta, c.Registro.Pasta);
        var doc = Path.Combine(Directory.CreateDirectory(Path.Combine(c.Processo.Pasta, "DOCUMENTOS")).FullName, "documento.pdf");
        using (File.Open(doc, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            var fim = await c.Orq().ExecutarAsync(pe, c.Progresso, default);
            Assert.Equal("interrompida", fim.Situacao);
            var manifesto = JsonNode.Parse(File.ReadAllText(Path.Combine(trabalho, "entrada-editor.json")))!;
            var aviso = Assert.Single(manifesto["avisos_descoberta"]!.AsArray())!;
            Assert.Equal("inacessivel", aviso["tipo"]!.ToString());
            Assert.Equal(doc, aviso["caminho"]!.ToString());
            Assert.False(File.Exists(Path.Combine(trabalho, "id-execucao.txt")));
        }
        var avisos = new List<AvisoDescoberta>();
        var caminhos = EntradasDoProcesso(pe, default, avisos);
        Assert.Empty(avisos);
        var atual = JsonNode.Parse(EntradaChatGpt(pe, caminhos, "fontes.json", default))!;
        Assert.Equal(2, atual["pecas"]!.AsArray().Count);
        var prancha = atual["pecas"]!.AsArray().OfType<JsonObject>().Single(p => p["categoria"]!.ToString() == "projetos");
        var (raiz, sha) = OrigemDaPrancha(pe, prancha);
        var copia = PrepararFonteGrafica(raiz, prancha["relativo"]!.ToString(), sha, trabalho, default);
        Assert.Equal(sha, EstadoDisco.Ler(Path.Combine(trabalho, copia)).Sha256);
    }

    [Fact]
    public void RetomadaDaAnalise_PedidoEmRevisaoSobreviveAMudancaDePeca()
    {
        using var t = Ambiente.PastaDeTeste("pedido");
        var registro = Path.Combine(t, "pendente.json");
        var a = new JsonObject { ["pedido_para_ia"] = "A" };
        var b = new JsonObject { ["pedido_para_ia"] = "B" };
        var c = new JsonObject { ["pedido_para_ia"] = "B", ["pecas"] = new JsonArray("C") };
        var revisao = ManterRevisaoDoPedido(registro, "teste", a, b);
        Assert.NotNull(revisao);
        var atual = ManterRevisaoDoPedido(registro, "teste", b, c);
        Assert.Equal(revisao, atual);
        var sha = new string('a', 64);
        var recibo = new JsonObject { ["versao_pedido"] = revisao, ["grupo"] = 1, ["id_execucao"] = "teste", ["itens"] = sha, ["ficha"] = sha };
        Assert.True(ConferiuPedido(recibo, "teste", atual!, 1, sha, sha));
        Assert.False(ConferiuPedido(null, "teste", atual!, 2, sha, sha));
        Assert.False(ConferiuPedido(recibo, "teste", atual!, 1, sha, new string('b', 64)));
        Assert.NotEqual(revisao, ManterRevisaoDoPedido(registro, "teste", c, a));
    }

    [Fact]
    public void RetomadaDaAnalise_ReciboConcluidoPreservaVersaoEditada()
    {
        using var c = new Cena("entrega-editada", "ok", Provedor.ChatGpt);
        var pacote = RelatorioFicticio(c);
        var hoje = new DateOnly(2099, 3, 23);
        var publicado = PublicarPacoteChatGpt(c.Processo, pacote, hoje, true);
        var recibo = File.ReadAllText(pacote + ".publicacao.json");
        File.WriteAllText(publicado, "edição posterior");
        Assert.Throws<PublicacaoEditada>(() => PublicarPacoteChatGpt(c.Processo, pacote, hoje, true));
        Assert.Equal("edição posterior", File.ReadAllText(publicado));
        Assert.Equal(recibo, File.ReadAllText(pacote + ".publicacao.json"));
        Assert.Single(Directory.EnumerateFiles(c.Processo.Pasta, "*.rpmvni", SearchOption.AllDirectories));
    }
}
