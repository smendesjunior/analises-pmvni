using System.Text.Json.Nodes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class RevisaoDaFichaEContasTestes
{
    static JsonObject Dado(string nome, string valor, string grupo = "Identificação") =>
        new() { ["grupo"] = grupo, ["rotulo"] = nome, ["valor"] = valor };

    [Fact]
    public void AtualizarRemoveIncidenciaObsoletaEGuardaAInformacaoDocumental()
    {
        var antigos = new JsonArray(Dado("Faixa do DER", "Atinge o lote", "Zona e condicionantes"));
        var comPeca = MapaDoRelatorio.Mesclar(antigos, new JsonArray(Dado("Faixa do DER", "Conferir matrícula", "Zona e condicionantes")), true);
        var nova = MapaDoRelatorio.Mesclar([], comPeca);
        Assert.Equal("Conferir matrícula", Assert.Single(nova)!["valor"]!.ToString());
        Assert.Empty(MapaDoRelatorio.Mesclar([], antigos));
    }

    [Fact]
    public void OcultarSomenteUmaOrigemEAtualizarComAAreaEfetiva()
    {
        var dados = MapaDoRelatorio.Mesclar(new JsonArray(Dado("Endereço", "Da base"),
            Dado("Área declarada", "100,00 m² (projeto)")), new JsonArray(Dado("Endereço", "Da peça")), true);
        var p = new Projeto();
        p.Documento["localizacao"] = new JsonObject { ["dados"] = dados, ["texto"] = "Ok", ["situacao"] = "CONFIRMADO" };
        var s = new SessaoRevisao(p, [], Ambiente.Contexto());
        const string id = MapaDoRelatorio.Linha;
        s.Aplicar(new DefinirCampo(id, "dados/1/valor", "200,00 m² (matrícula)"));
        var op = MapaDaJanela.ParaGerar(p, MapaDaJanela.Opcoes(null));
        Assert.Equal(200d, op.AreaDeclarada);
        Assert.Equal("matrícula", op.AreaFonte);
        var chave = MapaDoRelatorio.VisibilidadeDoValor(p, "dados/0/valor");
        s.Aplicar(new DefinirVisibilidadeDoCampo(id, chave, false));
        var lido = ProjetoJson.Ler(ProjetoJson.Escrever(p));
        var ficha = JsonNode.Parse(DadosEfetivos.Gerar(lido).Json)!["localizacao"]!["dados"]!.AsArray();
        Assert.Equal("Da peça", Assert.Single(ficha, d => d!["rotulo"]!.ToString() == "Endereço")!["valor"]!.ToString());
        Assert.DoesNotContain("_dado_da_base", ficha.ToJsonString());
        s.Desfazer();
        s.Aplicar(new DefinirVisibilidadeDoCampo(id, "dados/Endereço", false));
        var migrado = ProjetoJson.Ler(ProjetoJson.Escrever(p));
        Assert.Equal(2, MapaDoRelatorio.Ocultos(migrado).Count);
    }

    [Fact]
    public void AreaDoLoteNaoPropagaParaDivisaoIndependenteComMesmoDenominador()
    {
        var p = new Projeto();
        p.Documento["indices"] = JsonNode.Parse("""
            {"linhas":[
              {"nome":"Área do lote","icone":"plot","projeto":"100 m²","limite":"≥ 90 m²","situacao":"CONTA_CONFERE"},
              {"nome":"Taxa de ocupação","icone":"to","calculo":"40 ÷ 100 × 100 = 40,0%","projeto":"40,0%","limite":"≤ 50%","situacao":"CONTA_CONFERE"},
              {"nome":"Área útil / área construída","icone":"to","calculo":"40 ÷ 100 × 100 = 40,0%","projeto":"40,0%","limite":"≥ 35%","situacao":"CONTA_CONFERE"}
            ]}
            """);
        var s = new SessaoRevisao(p, [], Ambiente.Contexto());
        s.Aplicar(RecalculoLinha.AoEditar(p, "indices/01", "projeto", "200 m²").Comando);
        Assert.Contains("200", TabelasRevisao.TextoEfetivo(p, "indices/02", "calculo"));
        Assert.False(p.Linhas.ContainsKey("indices/03"));
        s.Desfazer();
        Assert.Empty(p.Linhas);
        s.Aplicar(RecalculoLinha.AoEditar(p, "indices/03", "calculo", "40 ÷ 200 × 100 = 20,0%").Comando);
        Assert.False(p.Linhas.ContainsKey("indices/01"));
        Assert.False(p.Linhas.ContainsKey("indices/02"));
    }

    [Theory]
    [InlineData("16 + 8 ÷ 8 = 3,00 m²")]
    [InlineData("8 ÷ 8 = 1 m² ou 8 ÷ 4 = 2 m²")]
    [InlineData("-1,25 m²")]
    [InlineData("8 ÷ 8 = 1 m² + 2")]
    public void MinimoAmbiguoFicaPendente(string texto)
    {
        var minimo = Esquadrias.LerMinimo([texto]).Minimo;
        Assert.Null(minimo);
        Assert.Equal("PENDENTE", Esquadrias.SituacaoDoAmbiente(2m, minimo, 0));
        Assert.Null(Esquadrias.LerMinimo(["8 ÷ 8 = 1 m²", "3 m²"]).Minimo);
        Assert.Equal(1m, Esquadrias.LerMinimo(["8 ÷ 8 = 1 m²", "(art. 127)"]).Minimo);
    }

    [Fact]
    public void TrocaParaMultiplicacaoNaoCarregaPorcentagem()
    {
        const string original = "50 ÷ 100 × 100 = 50%";
        var multiplicacao = ContaEditavel.De(original)! with { Operador = OperadorConta.Multiplicacao };
        Assert.False(multiplicacao.Percentual);
        Assert.Equal("50 × 100 = 5.000,00", multiplicacao.Texto(original));
        var p = new Projeto();
        p.Documento["indices"] = JsonNode.Parse("""
            {"linhas":[{"nome":"Taxa de ocupação","icone":"to","calculo":"50 ÷ 100 × 100 = 50%","projeto":"50%","limite":"≥ 60%","situacao":"NAO_ATENDE"}]}
            """);
        var edicao = RecalculoLinha.AoEditar(p, "indices/01", "calculo", multiplicacao.Texto(original));
        Assert.True(edicao.NaoInterpretado);
        Assert.False(edicao.Recalculado);
        var s = new SessaoRevisao(p, [], Ambiente.Contexto());
        s.Aplicar(edicao.Comando);
        Assert.Equal("50%", TabelasRevisao.TextoEfetivo(p, "indices/01", "projeto"));
        Assert.Null(p.Linhas["indices/01"].Situacao);
    }
}
