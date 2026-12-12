using System.Text.Json;
using Xunit;

namespace Pmvni.Agentes.Testes;

[Collection("Ambiente")]
public sealed class HistoricoAnalisesTestes
{
    [Theory]
    [InlineData("interrompida", true)]
    [InlineData("cancelada", true)]
    [InlineData("falhou", true)]
    [InlineData("cota_esgotada", true)]
    [InlineData("sem_resultado", true)]
    [InlineData("pausada", true)]
    [InlineData("em_andamento", false)]
    [InlineData("aguardando_abertura", false)]
    [InlineData("concluida", false)]
    [InlineData("para_revisao", false)]
    [InlineData("descartada", false)]
    [InlineData("desconhecida", false)]
    public void So_analise_parada_sai_da_retomada_e_os_arquivos_permanecem(string estado, bool permitido)
    {
        using var pasta = Ambiente.PastaDeTeste("descarte");
        var processo = Ambiente.NovoProcesso(pasta);
        var item = Registrar(processo, estado);
        var outra = Registrar(processo, "interrompida");
        var anexo = Path.Combine(processo.Pasta, "projeto.pdf");
        File.WriteAllText(anexo, "original");

        Assert.Equal(permitido, item.PodeDescartar());
        Assert.Equal(permitido, item.TentarDescartar());
        Assert.Equal(permitido ? "descartada" : estado, AnaliseHistorica.Ler(processo, item.Registro)!.Situacao);
        Assert.Equal(outra, AnaliseHistorica.Ler(processo, outra.Registro));
        Assert.Equal("original", File.ReadAllText(anexo));
        Assert.Equal("Pedido de teste", File.ReadAllText(Path.Combine(item.Registro, "pedido.md")));
        Assert.False(item.TentarDescartar());
    }

    [Fact]
    public void Retomada_salva_antes_do_fechamento_exige_que_a_execucao_ja_tenha_parado()
    {
        using var pasta = Ambiente.PastaDeTeste("descarte-reabertura");
        var processo = Ambiente.NovoProcesso(pasta);
        var item = Registrar(processo, "em_andamento");
        using (var ativa = TravaExecucao.Tentar(processo.Pasta, Provedor.ChatGpt))
        {
            Assert.NotNull(ativa);
            Assert.False(item.PodeDescartar(retomadaSalva: true));
            Assert.False(item.TentarDescartar(retomadaSalva: true));
        }
        Assert.False(item.PodeDescartar());
        Assert.True(item.PodeDescartar(retomadaSalva: true));
        Assert.True(item.TentarDescartar(retomadaSalva: true));
        Assert.Equal("descartada", AnaliseHistorica.Ler(processo, item.Registro)!.Situacao);
    }

    [Fact]
    public void Uma_retomada_ou_entrega_durante_a_confirmacao_impede_o_descarte()
    {
        using var pasta = Ambiente.PastaDeTeste("descarte-obsoleto");
        var processo = Ambiente.NovoProcesso(pasta);
        var item = Registrar(processo, "interrompida");
        using (var ativa = TravaExecucao.Tentar(processo.Pasta, Provedor.ChatGpt))
        {
            Assert.NotNull(ativa);
            Assert.False(item.PodeDescartar());
            Assert.False(item.TentarDescartar());
        }
        var pacote = Path.Combine(processo.Pasta, "Relatorio.rpmvni");
        File.WriteAllText(pacote, "relatório entregue");
        using (var registro = RegistroExecucao.Abrir(item.Registro, processo.Pasta))
            registro.Atualizar(j => j["pmvrel"] = pacote);
        Assert.False(item.TentarDescartar());
        var entregue = AnaliseHistorica.Ler(processo, item.Registro)!;
        Assert.False(entregue.PodeDescartar());
        Assert.False(entregue.TentarDescartar());
        Assert.Equal("interrompida", entregue.Situacao);
        Assert.Equal("relatório entregue", File.ReadAllText(pacote));
    }

    static AnaliseHistorica Registrar(Pmvni.Revisao.Processo processo, string estado)
    {
        using var registro = RegistroExecucao.Criar(processo.Pasta, Provedor.ChatGpt, DateTime.Now);
        registro.GravarPedido("Pedido de teste");
        registro.Atualizar(j =>
        {
            j["provedor"] = "chatgpt";
            j["plugin"] = "analise-chatgpt";
            j["situacao"] = estado;
        });
        return AnaliseHistorica.Ler(processo, registro.Pasta)!;
    }

    [Fact]
    public void painel_mostra_conflitos_e_precisao_do_recibo_com_as_fontes()
    {
        using var t = Ambiente.PastaDeTeste("auditoria-local");
        var processo = Ambiente.NovoProcesso(t);
        using var registro = RegistroExecucao.Criar(processo.Pasta, Provedor.ChatGpt, DateTime.Now);
        var id = Path.GetFileName(registro.Pasta);
        var fonte = new[] { "DOC-02, p. 5" };
        var recibo = new
        {
            versao = 1, execucao = id, rota = "codex", fase = "montagem",
            linhas = new[] { "to", "ca", "tp" }.Select(indice => new { indice, situacao = "INSUFICIENTE" }),
            auditoria_local = new {
                DuckDB = new { estado = "executado", resultados = new[] { new { campo = "tp", valor = "15", fontes = fonte } } },
                Z3 = new { estado = "executado", resultados = new[] { new { indice = "ca", resultado = "compatível com a precisão impressa", fontes = fonte } } }
            }
        };
        File.WriteAllText(Path.Combine(registro.Pasta, ConferenciaNumerica.ArquivoHistorico), JsonSerializer.Serialize(recibo));
        var painel = Assert.IsType<ConferenciaNumerica>(ConferenciaNumerica.Ler(processo.Pasta, Provedor.ChatGpt, registro.Pasta));
        Assert.Contains("tp · 15 · DOC-02, p. 5", painel.Detalhes);
        Assert.Contains("ca · compatível com a precisão impressa · DOC-02, p. 5", painel.Detalhes);
    }

    [Theory]
    [InlineData(Provedor.ChatGpt, "codex")]
    [InlineData(Provedor.Claude, "claude")]
    public void painel_numerico_segue_a_execucao_e_a_rota_mesmo_ao_reabrir_o_historico(Provedor p, string rota)
    {
        using var t = Ambiente.PastaDeTeste("historico-numerico");
        var processo = Ambiente.NovoProcesso(t);
        using var registro = RegistroExecucao.Criar(processo.Pasta, p, DateTime.Now);
        registro.Atualizar(j => { j["provedor"] = Provedores.Sufixo(p); j["situacao"] = "concluida"; });
        var nome = Path.GetFileName(registro.Pasta);
        var local = Directory.CreateDirectory(Path.Combine(processo.Pasta, ResultadoAnalise.PastaControle(p), "local"));
        var arquivo = Path.Combine(local.FullName, ConferenciaNumerica.ArquivoControle);
        string Recibo(string execucao, string rota) => JsonSerializer.Serialize(new
        {
            versao = 1, execucao, rota, fase = "preparo",
            linhas = new object[] { new { indice = "tp", situacao = "CONFERE", declarado = "11,05%", calculado = "11,05%", fontes = new[] {"QUADRO DE ÁREAS, p. 2"} },
                new { indice = "to", situacao = "INSUFICIENTE", declarado = "68,36%", calculado = "", motivo = "Falta área de projeção." },
                new { indice = "ca", situacao = "DIVERGENTE", declarado = "-1,25", calculado = "1,5",
                    fontes = new[] { "PRANCHA A-02, p. 3" }, motivo = "Confronto com o quadro de áreas." } },
        });
        ConferenciaNumerica? LerPainel() => ConferenciaNumerica.Ler(processo.Pasta, p, registro.Pasta);
        Assert.Null(LerPainel());
        File.WriteAllText(arquivo, Recibo("execucao-anterior", rota));
        Assert.Null(LerPainel());
        File.WriteAllText(arquivo, Recibo(nome, "outra-rota"));
        Assert.Null(LerPainel());
        File.WriteAllText(arquivo, Recibo(nome, rota));
        var painel = Assert.IsType<ConferenciaNumerica>(LerPainel());
        Assert.Equal("Conferidos: 1 · Divergentes: 1 · Com dados insuficientes: 1", painel.Resumo);
        Assert.Contains("CA · DIVERGENTE · declarado -1,25 · calculado 1,5", painel.Detalhes);
        Assert.Contains("PRANCHA A-02, p. 3", painel.Detalhes);
        Assert.Contains("TP · CONFERE · declarado 11,05% · calculado 11,05%", painel.Detalhes);
        Assert.Contains("QUADRO DE ÁREAS, p. 2", painel.Detalhes);
        Assert.Contains("TO · INSUFICIENTE · declarado 68,36% · calculado não disponível", painel.Detalhes);
        Assert.Contains("Falta área de projeção.", painel.Detalhes);
        File.Copy(arquivo, Path.Combine(registro.Pasta, ConferenciaNumerica.ArquivoHistorico));
        File.WriteAllText(arquivo, Recibo("novo-registro", rota));
        var historico = Assert.Single(AnaliseHistorica.Listar(Path.Combine(t, "processos")));
        Assert.Equal(painel, ConferenciaNumerica.Ler(historico.Processo.Pasta, historico.Provedor!.Value, historico.Registro));
        foreach (var indices in new[] { Array.Empty<string>(), ["to", "ca"], ["to", "ca", "ca"], ["to", "ca", "xyz"] })
        {
            var invalido = new { versao = 1, execucao = nome, rota, fase = "montagem",
                linhas = indices.Select(indice => new { indice, situacao = "CONFERE" }) };
            File.WriteAllText(arquivo, JsonSerializer.Serialize(invalido));
            Assert.Equal(painel, LerPainel());
        }
    }

    [Fact]
    public void HistoricoRecuperaExecucoesComESemRelatorioNoMesmoProcesso()
    {
        using var pasta = Ambiente.PastaDeTeste("historico-registros");
        var processo = Ambiente.NovoProcesso(pasta);
        var pacote = Path.Combine(processo.Pasta, "Relatorio.rpmvni");
        File.WriteAllText(pacote, "fictício");
        var estados = new[] { "concluida", "falhou", "sem_resultado", "cancelada", "interrompida", "em_andamento" };
        foreach (var estado in estados)
        {
            var registro = Directory.CreateDirectory(Path.Combine(processo.Pasta, ".pmvni-ai", "editor", estado));
            File.WriteAllText(Path.Combine(registro.FullName, "execucao.json"), JsonSerializer.Serialize(new
            {
                situacao = estado, provedor = "chatgpt", sessao_codex = "sessao-ficticia",
                pmvrel = estado == "concluida" ? pacote : null
            }));
        }
        var itens = AnaliseHistorica.Listar(Path.Combine(pasta, "processos"));
        Assert.Equal(estados.Order(), itens.Select(h => h.Situacao).Order());
        Assert.Equal(pacote, itens.Single(h => h.Situacao == "concluida").Pacote);
        Assert.All(itens, h => Assert.Equal("sessao-ficticia", h.Sessao));
    }
}
