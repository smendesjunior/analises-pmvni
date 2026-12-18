using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>2026-11-30: o resultado da reauditoria e das vistas refeitas entra no relatório aberto como alteração com histórico (um Desfazer),
/// sem desfazer as edições do analista; os itens se casam pelo id interno da IA.</summary>
public class ResultadoDaIaTestes
{
    static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();

    static ConteudoPacote Importar(Action<JsonObject>? mudar = null)
    {
        var caminho = Ambiente.Corpus("longo.json");
        var dados = JsonFiel.Ler(File.ReadAllBytes(caminho));
        var itens = dados["itens"]!.AsArray();
        for (var i = 0; i < itens.Count; i++) itens[i]!["id"] = $"ia-{i + 1:00}";
        mudar?.Invoke(dados);
        return Importador.Importar(JsonFiel.Escrever(dados), caminho, Modelo, Ambiente.Contexto());
    }

    static SessaoRevisao Sessao(ConteudoPacote c) => new(c.Projeto, c.Historico, Ambiente.Contexto());

    static ItemRevisao DaIa(Projeto p, string id) => p.Itens.Single(i => i.Outros["id"]?.ToString() == id);

    static string Efetivo(Projeto p, string id, string campo) => DadosEfetivos.TextoEfetivo(p, DaIa(p, id), campo)!;

    static ItemRevisao Item(string id, string origem, string texto) => new()
    {
        Id = id,
        Outros = new JsonObject { ["id"] = origem },
        Campos = { ["verificacao"] = new CampoTexto { Original = texto } },
    };

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public void ReauditoriaIgnoraIdentificadorAmbiguoEmQualquerDosRelatorios(bool duplicadoNoAberto, int semPar)
    {
        var aberto = new Projeto { Itens = [Item("a", "x", "Anterior."), Item("b", "y", "Original.")] };
        var novo = new Projeto { Itens = [Item("c", "x", "Indeterminado."), Item("d", "y", "Novo.")] };
        (duplicadoNoAberto ? aberto : novo).Itens.Add(Item("e", "x", "Duplicado."));

        var mescla = ResultadoDaIa.Mesclar(aberto, novo);

        Assert.Equal(semPar, mescla.SemCorrespondencia);
        Assert.Equal(1, mescla.Alterados);
        var comando = Assert.Single(Assert.IsType<Lote>(mescla.Lote).Comandos);
        Assert.Equal(new DefinirCampo("b", "verificacao", "Novo."), comando);
    }

    [Fact]
    public void ReauditoriaNaoTransfereTokenSemAlvoMesmoQuandoFiltrada()
    {
        var aberto = new Projeto { Itens = [Item("a", "x", "Anterior.")] };
        var novo = new Projeto { Itens = [Item("b", "x", "Ver item {{ref:c:2}}."), Item("c", "y", "Outro.")] };

        var mescla = ResultadoDaIa.Mesclar(aberto, novo, ["x"]);

        Assert.Null(mescla.Lote);
        Assert.Equal(1, mescla.SemCorrespondencia);
        aberto.Itens.Add(Item("d", "y", "Outro."));
        var resolvida = ResultadoDaIa.Mesclar(aberto, novo, ["x"]);
        Assert.Equal(0, resolvida.SemCorrespondencia);
        var comando = Assert.Single(Assert.IsType<Lote>(resolvida.Lote).Comandos);
        Assert.Equal(new DefinirCampo("a", "verificacao", "Ver item 02."), comando);
    }

    [Fact]
    public void ReauditoriaContaCadaLinhaSemParPorTabelaNosDoisSentidos()
    {
        static Projeto Tabelas(int indices, int ambientes)
        {
            static JsonArray Linhas(int n) => new(Enumerable.Range(0, n).Select(_ => new JsonObject()).ToArray());
            return new Projeto
            {
                Documento = new JsonObject
                {
                    ["indices"] = new JsonObject { ["linhas"] = Linhas(indices) },
                    ["iluminacao"] = new JsonObject { ["ambientes"] = Linhas(ambientes) },
                }
            };
        }

        var aberto = Tabelas(3, 1);
        var novo = Tabelas(1, 3);
        var mescla = ResultadoDaIa.MesclarTabelas(aberto, novo, ResultadoDaIa.BlocosDaInstrucao);
        Assert.Null(mescla.Lote);
        Assert.Equal(4, mescla.SemCorrespondencia);
        Assert.Equal(2, ResultadoDaIa.MesclarTabelas(aberto, novo, [TabelasRevisao.Indices]).SemCorrespondencia);
    }

    [Fact]
    public void reauditoria_muda_so_o_que_o_analista_nao_revisou_num_so_desfazer()
    {
        var s = Sessao(Importar());
        s.Aplicar(new DefinirCampo(DaIa(s.Projeto, "ia-01").Id, "verificacao", "Texto do analista."));
        var antes = DadosEfetivos.Gerar(s.Projeto).Json;
        var novo = Importar(d =>
        {
            var itens = d["itens"]!.AsArray();
            itens[0]!["verificacao"] = "Texto novo da auditoria para o primeiro item.";
            itens[1]!["providencia"] = "Providência refeita pela auditoria.";
            itens[1]!["situacao"] = "ATENDE";
            itens[2]!["conferir"] = "a cota da escada não foi confirmada";
        }).Projeto;

        var mescla = ResultadoDaIa.Mesclar(s.Projeto, novo);
        Assert.NotNull(mescla.Lote);
        Assert.Equal(2, mescla.Alterados);
        Assert.Contains(mescla.Preservados, x => x.Contains("verificacao", StringComparison.Ordinal));
        s.Aplicar(mescla.Lote!);

        Assert.Equal("Texto do analista.", Efetivo(s.Projeto, "ia-01", "verificacao"));
        Assert.Equal("Providência refeita pela auditoria.", Efetivo(s.Projeto, "ia-02", "providencia"));
        Assert.Equal("ATENDE", JsonFiel.Ler(DadosEfetivos.Gerar(s.Projeto).Json)["itens"]![1]!["situacao"]!.GetValue<string>());
        Assert.Equal("a cota da escada não foi confirmada", ObsAConferir.Texto(DaIa(s.Projeto, "ia-03")));
        // O que a revisão grava reabre igual; um Desfazer volta ao estado do analista.
        var lido = ProjetoJson.Ler(ProjetoJson.Escrever(s.Projeto));
        Assert.Equal("a cota da escada não foi confirmada", ObsAConferir.Texto(DaIa(lido, "ia-03")));
        s.Desfazer();
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);
        Assert.Null(ResultadoDaIa.Mesclar(s.Projeto, s.Projeto.Clonar()).Lote);
    }

    [Fact]
    public void ReauditoriaNaoMisturaIndicesInvertidosComTextoDoAnalista()
    {
        var s = Sessao(Importar());
        s.Aplicar(new DefinirCampo("indices/02", "texto", "Observação do analista."));
        var antes = DadosEfetivos.Gerar(s.Projeto).Json;
        var novo = Importar(d =>
        {
            var linhas = d["indices"]!["linhas"]!.AsArray();
            var primeira = linhas[0]!.DeepClone();
            linhas[0] = linhas[1]!.DeepClone();
            linhas[1] = primeira;
        }).Projeto;

        var mescla = ResultadoDaIa.MesclarTabelas(s.Projeto, novo, ResultadoDaIa.BlocosDaInstrucao);

        Assert.Equal(2, mescla.SemCorrespondencia);
        Assert.Null(mescla.Lote);
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReauditoriaRecusaTrocaIncompletaDeAreaSemDescartarLinhaCompativel(bool preencher)
    {
        var s = Sessao(Importar());
        var antes = JsonFiel.Ler(DadosEfetivos.Gerar(s.Projeto).Json)["iluminacao"]!["ambientes"]![0];
        var novo = Importar(d =>
        {
            var ambientes = d["iluminacao"]!["ambientes"]!;
            var vao = ambientes[0]!["vaos"]![preencher ? 0 : 1]!;
            vao["area"] = preencher ? "1,20 m²" : "";
            vao["sem_area"] = preencher ? "" : "VÃO LIVRE NÃO COTADO";
            ambientes[0]!["resultado"]!["total"] = "4,00 m²";
            ambientes[0]!["situacao"] = "DIVERGENCIA";
            ambientes[1]!["textos"]![0] = "Observação válida.";
        }).Projeto;

        var mescla = ResultadoDaIa.MesclarTabelas(s.Projeto, novo, ResultadoDaIa.BlocosDaInstrucao);

        Assert.Equal(1, mescla.SemCorrespondencia);
        Assert.Equal(1, mescla.Alterados);
        s.Aplicar(Assert.IsType<Lote>(mescla.Lote));
        var final = JsonFiel.Ler(DadosEfetivos.Gerar(s.Projeto).Json)["iluminacao"]!["ambientes"]!;
        Assert.True(JsonNode.DeepEquals(antes, final[0]));
        Assert.Equal("Observação válida.", final[1]!["textos"]![0]!.GetValue<string>());
    }

    [Fact]
    public void instrucao_atualiza_as_linhas_das_tabelas_sem_desfazer_o_analista()
    {
        const string Linha = "indices/02";
        var s = Sessao(Importar());
        var contaAntes = TabelasRevisao.TextoEfetivo(s.Projeto, Linha, "calculo");
        s.Aplicar(new DefinirCampo(Linha, "texto", "Texto do analista."));
        var novo = Importar(d =>
        {
            var linhas = d["indices"]!["linhas"]!.AsArray();
            linhas[1]!["calculo"] = "188,00 ÷ 300,00 × 100 = 63%";
            linhas[1]!["texto"] = "Texto refeito pela IA com a zona nova.";
            linhas[1]!["situacao"] = "CONTA_CONFERE";
        }).Projeto;

        var tabelas = ResultadoDaIa.MesclarTabelas(s.Projeto, novo, ResultadoDaIa.BlocosDaInstrucao);
        Assert.NotNull(tabelas.Lote);
        Assert.Equal(1, tabelas.Alterados);
        Assert.Single(tabelas.Preservados);
        Assert.Equal(0, tabelas.SemCorrespondencia);
        // Itens e tabelas num lote só: um Desfazer volta tudo.
        var juntos = ResultadoDaIa.Juntar(ResultadoDaIa.Mesclar(s.Projeto, novo), tabelas);
        s.Aplicar(juntos.Lote!);
        Assert.Equal("188,00 ÷ 300,00 × 100 = 63%", TabelasRevisao.TextoEfetivo(s.Projeto, Linha, "calculo"));
        Assert.Equal("Texto do analista.", TabelasRevisao.TextoEfetivo(s.Projeto, Linha, "texto"));
        Assert.Equal("CONTA_CONFERE", TabelasRevisao.SituacaoEfetiva(s.Projeto, Linha));
        s.Desfazer();
        Assert.Equal(contaAntes, TabelasRevisao.TextoEfetivo(s.Projeto, Linha, "calculo"));
        Assert.Equal("Texto do analista.", TabelasRevisao.TextoEfetivo(s.Projeto, Linha, "texto"));
        // Sem diferença, nada a aplicar.
        Assert.Null(ResultadoDaIa.MesclarTabelas(s.Projeto, s.Projeto.Clonar(), ResultadoDaIa.BlocosDaInstrucao).Lote);
    }

    [Fact]
    public void segunda_auditoria_pode_restabelecer_os_originais_de_item_e_tabela()
    {
        var s = Sessao(Importar());
        var original = Importar().Projeto;
        var anterior = Importar(d =>
        {
            d["itens"]![1]!["providencia"] = "Texto da primeira revisão.";
            d["itens"]![1]!["situacao"] = "ATENDE";
            d["indices"]!["linhas"]![1]!["calculo"] = "Cálculo da primeira revisão.";
            d["indices"]!["linhas"]![1]!["situacao"] = "CONTA_CONFERE";
        }).Projeto;
        ResultadoDaIa.Mescla Mesclar(Projeto novo)
        {
            var valores = ResultadoDaIa.ValoresDaIa(s.HistoricoCompleto);
            return ResultadoDaIa.Juntar(ResultadoDaIa.Mesclar(s.Projeto, novo, valoresDaIa: valores),
                ResultadoDaIa.MesclarTabelas(s.Projeto, novo, ResultadoDaIa.BlocosDaInstrucao, valores));
        }
        s.Aplicar(Assert.IsType<Lote>(Mesclar(anterior).Lote));
        Assert.Null(Mesclar(anterior).Lote);
        s.Aplicar(Assert.IsType<Lote>(Mesclar(original).Lote));
        Assert.Equal(DadosEfetivos.Gerar(original).Json, DadosEfetivos.Gerar(s.Projeto).Json);
        Assert.Null(Mesclar(original).Lote);
    }

    [Fact]
    public void reauditoria_de_um_item_nao_mexe_nos_outros()
    {
        var s = Sessao(Importar());
        var novo = Importar(d =>
        {
            var itens = d["itens"]!.AsArray();
            itens[0]!["providencia"] = "Mudou no primeiro.";
            itens[1]!["providencia"] = "Mudou no segundo.";
        }).Projeto;
        var mescla = ResultadoDaIa.Mesclar(s.Projeto, novo, ["ia-02"]);
        s.Aplicar(mescla.Lote!);
        Assert.Equal("Mudou no segundo.", Efetivo(s.Projeto, "ia-02", "providencia"));
        Assert.NotEqual("Mudou no primeiro.", Efetivo(s.Projeto, "ia-01", "providencia"));
    }
}
