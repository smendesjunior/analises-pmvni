using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class HistoricoDeLinhasTestes
{
    [Theory]
    [InlineData("dados/0/valor", "Dado 1 da ficha do imóvel")]
    [InlineData("quadros/0/cor", "Quadro 1 — cor")]
    [InlineData("quadros/1/titulo", "Quadro 2 — título")]
    [InlineData("quadros/2/destaque", "Quadro 3 — destaque")]
    [InlineData("quadros/3/apoio", "Quadro 4 — apoio")]
    [InlineData("detalhes/1", "Detalhe 2")]
    [InlineData("minimo/0/texto", "Mínimo exigido 1")]
    [InlineData("vaos/0/codigo", "Vão 1 — código")]
    [InlineData("vaos/0/sem_area", "Vão 1 — aviso sem área")]
    [InlineData("resultado/conta", "Conta do vão total")]
    [InlineData("resultado/comparacao", "Comparação do vão total")]
    [InlineData("resultado/outro", "Vão total — outro")]
    [InlineData("dados/4294967296/valor", "dados/4294967296/valor")]
    [InlineData("dados/2147483647/valor", "dados/2147483647/valor")]
    public void Campo_da_linha_e_legivel_ao_reabrir_o_historico(string caminho, string rotulo)
    {
        var p = RelatorioFicticio.Curto().Projeto;
        var r = new RegistroHistorico(1, DateTimeOffset.UnixEpoch, "Teste", nameof(DefinirCampo), "ambientes/01", caminho, null, "Editado", null);
        var aberto = Assert.Single(HistoricoJsonl.Ler(HistoricoJsonl.Escrever([r])));
        Assert.Equal("Ambiente 01 · " + rotulo + ": texto editado", DescricaoHistorico.Texto(aberto, p));
    }

    [Fact]
    public void desfazer_e_refazer_descrevem_a_mesma_acao_original_no_historico()
    {
        var p = RelatorioFicticio.Curto().Projeto;
        var s = new SessaoRevisao(p, [], Ambiente.Contexto());
        var id = p.Incluidos.First().Id;
        s.Aplicar(new DefinirJustificativa(id, "Motivo da alteração."));
        s.Desfazer();
        s.Refazer();

        var registros = HistoricoJsonl.Ler(HistoricoJsonl.Escrever(s.Pendentes));
        var acao = DescricaoHistorico.Texto(registros[0], p);
        Assert.Contains("definida", acao);
        Assert.Equal("Desfeito: " + acao, DescricaoHistorico.Texto(registros[1], p));
        Assert.Equal("Refeito: " + acao, DescricaoHistorico.Texto(registros[2], p));
    }

    [Fact]
    public void Historico_diferencia_retirada_e_reinclusao_de_esquadria_e_restauracao_da_linha()
    {
        var p = RelatorioFicticio.Curto().Projeto;
        var modelo = JsonNode.Parse("""{"modelo":{"codigo":"E2","medidas":"0,9 × 2,1"}}""")!;
        var r = new RegistroHistorico(1, DateTimeOffset.UnixEpoch, "Teste", MotorLinhas.TipoAcrescimo, "ambientes/02", "vaos/0", null, modelo, null);
        Assert.Equal("Ambiente 02 · esquadria acrescentada (E2 • 0,9 × 2,1)", DescricaoHistorico.Texto(r, p));
        Assert.Contains("esquadria removida", DescricaoHistorico.Texto(r with { Antes = modelo, Depois = null }, p));
        Assert.Contains("linha restaurada ao original", DescricaoHistorico.Texto(r with { Tipo = nameof(RestaurarItemOriginal) }, p));
        Assert.Contains("Justificativa removida", DescricaoHistorico.Texto(r with { Tipo = nameof(DefinirJustificativa), Antes = "Antiga", Depois = null }, p));
        Assert.Contains("texto restaurado ao original", DescricaoHistorico.Texto(r with { Tipo = nameof(RestaurarCampo) }, p));
    }
}
