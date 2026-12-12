using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class ProtecaoDoTextoRicoTestes
{
    [Theory]
    [InlineData(TipoDespacho.Correcao)]
    [InlineData(TipoDespacho.Aprovacao)]
    [InlineData(TipoDespacho.Entrega)]
    [InlineData(TipoDespacho.Devolucao)]
    [InlineData(TipoDespacho.Generico)]
    public void formatacao_sem_mudar_texto_impede_substituicao_automatica_inclusive_apos_reabrir(TipoDespacho tipo)
    {
        const string chave = "cabecalho:requerente";
        var modelo = new InfoModelo(tipo, "Assunto", "Itens", 1, []);
        RascunhoDespacho Novo() => ConteudoDespacho.MontarEmBranco(tipo, modelo, new DateOnly(2099, 1, 1), "001", "Teste");
        var r = Novo();
        Assert.False(FluxoNovoDespacho.TemEdicoes(r));
        var rico = new TextoRico([new ParagrafoRico([new TrechoRico(r.Requerente, Negrito: true, Cor: "174C9B")])]);
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(r, chave, rico));
        Assert.Equal("Teste", r.Requerente);
        Assert.True(FluxoNovoDespacho.TemEdicoes(r));
        var recuperado = Novo();
        recuperado.Restaurar(RascunhoDespacho.Estado.DeJson(r.Salvar().ParaJson()));
        var novo = Novo();
        FluxoNovoDespacho.TransferirEdicoes(recuperado, novo);
        Assert.True(FluxoNovoDespacho.TemEdicoes(novo));
        Assert.Equal(rico.ToString(), novo.Rico(chave, novo.Requerente)?.ToString());
        novo.RestaurarCampo(chave);
        Assert.False(FluxoNovoDespacho.TemEdicoes(novo));
    }
}
