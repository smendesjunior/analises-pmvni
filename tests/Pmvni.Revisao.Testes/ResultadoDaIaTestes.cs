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
    public void ReauditoriaComQuebrasNaoPerdeTextoNemReaplicaOMesmoConteudo()
    {
        var s = Sessao(Importar());
        var antes = DadosEfetivos.Gerar(s.Projeto).Json;
        var novo = Importar(d =>
        {
            d["itens"]![1]!["verificacao"] = "Folha 01.\nÁrea 18,50 m².\nFrente 3,00 m.\nAltura 2,45 m.\nConferir a medida.";
            d["indices"]!["linhas"]![1]!["texto"] = "Conferir a medida.\r\nÁrea 18,50 m².";
        }).Projeto;
        ResultadoDaIa.Mescla Mesclar()
        {
            var valores = ResultadoDaIa.ValoresDaIa(s.HistoricoCompleto);
            return ResultadoDaIa.Juntar(ResultadoDaIa.Mesclar(s.Projeto, novo, valoresDaIa: valores),
                ResultadoDaIa.MesclarTabelas(s.Projeto, novo, ResultadoDaIa.BlocosDaInstrucao, valores));
        }
        var mescla = Mesclar();
        Assert.Equal(2, mescla.Alterados);
        s.Aplicar(Assert.IsType<Lote>(mescla.Lote));
        Assert.Equal("Folha 01. Área 18,50 m². Frente 3,00 m. Altura 2,45 m. Conferir a medida.", Efetivo(s.Projeto, "ia-02", "verificacao"));
        Assert.Equal("Conferir a medida. Área 18,50 m².", TabelasRevisao.TextoEfetivo(s.Projeto, "indices/02", "texto"));
        var depois = DadosEfetivos.Gerar(s.Projeto).Json;
        var deNovo = Mesclar();
        Assert.Equal(0, deNovo.Alterados);
        Assert.Null(deNovo.Lote);
        s.Desfazer();
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);
        s.Refazer();
        Assert.Equal(depois, DadosEfetivos.Gerar(ProjetoJson.Ler(ProjetoJson.Escrever(s.Projeto))).Json);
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
    public void LinhaComMudancaDeEstruturaIndicaAmbienteEVaoSemPerderEdicaoHumanaOuOutraCorrecao()
    {
        const string id = "ambientes/01";
        static JsonObject Ambiente(JsonObject d) => d["iluminacao"]!["ambientes"]![0]!.AsObject();
        static void Origem(JsonObject d)
        {
            var vao = Ambiente(d)["vaos"]![1]!.AsObject();
            vao.Remove("area");
            vao["sem_area"] = "Altura não indicada.";
        }
        var s = Sessao(Importar(Origem));
        s.Aplicar(new DefinirCampo(id, "vaos/1/medidas", "Medida revista pelo analista."));
        s.Aplicar(new DefinirCampo("indices/02", "texto", "Parecer do analista."));
        var antes = DadosEfetivos.Gerar(s.Projeto).Json;
        var novo = Importar(d =>
        {
            Origem(d);
            var linha = Ambiente(d);
            var vao = linha["vaos"]![1]!.AsObject();
            vao.Remove("sem_area");
            vao["area"] = "1,90 m²";
            vao["medidas"] = "1,00 × 1,90 m";
            linha["resultado"]!["total"] = "4,00 m²";
            linha["situacao"] = "DIVERGENCIA";
            d["indices"]!["linhas"]![1]!["texto"] = "Não substituir a decisão manual.";
            d["indices"]!["linhas"]![1]!["calculo"] = "Conta revista.";
            d["itens"]![1]!["verificacao"] = "Verificação revista.";
        }).Projeto;
        var tabelas = ResultadoDaIa.MesclarTabelas(s.Projeto, novo, ResultadoDaIa.BlocosDaInstrucao);
        var juntos = ResultadoDaIa.Juntar(ResultadoDaIa.Mesclar(s.Projeto, novo), tabelas);
        Assert.Equal(1, juntos.SemCorrespondencia);
        Assert.Single(juntos.Preservados);
        Assert.Equal(1, juntos.LinhasAlteradas);
        Assert.Equal(2, juntos.Alterados);
        var aviso = Assert.Single(juntos.LinhasIncompativeis);
        Assert.Contains("AMBIENTE 01, vão 2", aviso);
        Assert.Contains("1,90 m²", aviso);
        Assert.DoesNotContain("sem_area", aviso);
        s.Aplicar(Assert.IsType<Lote>(juntos.Lote));
        var depois = DadosEfetivos.Gerar(s.Projeto).Json;
        Assert.True(JsonNode.DeepEquals(Ambiente(JsonFiel.Ler(antes)), Ambiente(JsonFiel.Ler(depois))));
        Assert.Equal("Medida revista pelo analista.", TabelasRevisao.TextoEfetivo(s.Projeto, id, "vaos/1/medidas"));
        Assert.Equal("Parecer do analista.", TabelasRevisao.TextoEfetivo(s.Projeto, "indices/02", "texto"));
        Assert.Equal("Conta revista.", TabelasRevisao.TextoEfetivo(s.Projeto, "indices/02", "calculo"));
        Assert.Equal("Verificação revista.", Efetivo(s.Projeto, "ia-02", "verificacao"));
        s.Desfazer();
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);
        s.Refazer();
        Assert.Equal(depois, DadosEfetivos.Gerar(ProjetoJson.Ler(ProjetoJson.Escrever(s.Projeto))).Json);
    }

    [Theory]
    [InlineData(true, "valor desconhecido")]
    [InlineData(false, "1,99 m²")]
    public void AvisoDeIncompatibilidadeNaoReproduzTextoLivreNemAtribuiMedidaAVaoTrocado(bool mesmoVao, string medida)
    {
        var s = Sessao(Importar());
        var novo = Importar(d =>
        {
            var vao = d["iluminacao"]!["ambientes"]![0]!["vaos"]![0]!.AsObject();
            if (!mesmoVao) vao["codigo"] = "Outro vão";
            vao.Remove("sem_area");
            vao["area"] = medida;
        }).Projeto;
        var mescla = ResultadoDaIa.MesclarTabelas(s.Projeto, novo, ResultadoDaIa.BlocosDaInstrucao);
        Assert.Null(mescla.Lote);
        Assert.Equal(1, mescla.SemCorrespondencia);
        Assert.Empty(mescla.Preservados);
        var aviso = Assert.Single(mescla.LinhasIncompativeis);
        Assert.DoesNotContain(medida, aviso);
        Assert.Contains("AMBIENTE 01", aviso);
        Assert.Equal(mesmoVao, aviso.Contains("vão 1", StringComparison.Ordinal));
    }

    [Fact]
    public void CodigosRepetidosAvisamPosicoesSemAtribuirMedidasAUmVaoIncerto()
    {
        static void Repetir(JsonObject d)
        {
            var vaos = d["iluminacao"]!["ambientes"]![0]!["vaos"]!.AsArray();
            vaos[0]!["codigo"] = "J1";
            vaos[1]!["codigo"] = "J1";
        }
        var aberto = Importar(Repetir).Projeto;
        var novo = Importar(d =>
        {
            Repetir(d);
            var ambiente = d["iluminacao"]!["ambientes"]![0]!;
            var vaos = ambiente["vaos"]!;
            vaos[0]!["area"] = "7,68 m²";
            vaos[0]!["sem_area"] = "";
            vaos[1]!["sem_area"] = "Aviso da proposta";
            vaos[1]!["area"] = "";
            ambiente["detalhes"]!.AsArray().Add("Nova nota.");
        }).Projeto;
        var mescla = ResultadoDaIa.MesclarTabelas(aberto, novo, ResultadoDaIa.BlocosDaInstrucao);
        Assert.Null(mescla.Lote);
        Assert.Equal(1, mescla.SemCorrespondencia);
        var motivo = Assert.Single(mescla.LinhasIncompativeis);
        Assert.Contains("detalhes", motivo);
        Assert.Contains("posições 1, 2", motivo);
        Assert.Contains("repetido", motivo);
        Assert.DoesNotContain("7,68 m²", motivo);
        Assert.DoesNotContain("Aviso da proposta", motivo);
    }

    [Fact]
    public void RecusaUnicaPorLinhaDistingueTodosOsVaosEADiferencaDeDetalhes()
    {
        var aberto = Importar().Projeto;
        var novo = Importar(d =>
        {
            var ambientes = d["iluminacao"]!["ambientes"]!;
            var vaos = ambientes[0]!["vaos"]!;
            vaos[0]!["area"] = "3,20 m²";
            vaos[0]!["sem_area"] = "";
            vaos[2]!["sem_area"] = "Não indicado.";
            vaos[2]!["area"] = "";
            ambientes[1]!["detalhes"]!.AsArray().Add("Outra condição.");
        }).Projeto;
        var mescla = ResultadoDaIa.MesclarTabelas(aberto, novo, ResultadoDaIa.BlocosDaInstrucao);
        Assert.Equal(2, mescla.SemCorrespondencia);
        Assert.Null(mescla.Lote);
        Assert.Collection(mescla.LinhasIncompativeis,
            primeira =>
            {
                Assert.Contains("vão 1", primeira);
                Assert.Contains("3,20 m²", primeira);
                Assert.Contains("vão 3", primeira);
                Assert.Contains("retirar a área", primeira);
                Assert.DoesNotContain("vão 2", primeira);
            },
            segunda => Assert.Contains("detalhes", segunda));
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
