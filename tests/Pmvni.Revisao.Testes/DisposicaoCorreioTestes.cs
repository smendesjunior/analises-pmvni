using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class DisposicaoCorreioTestes
{
    [Theory]
    [InlineData(862)]
    [InlineData(900)]
    [InlineData(929.5)]
    [InlineData(930)]
    [InlineData(1280)]
    public void PastasFixasSaoComunsAListaEALeituraSemSobreporAsAbas(double largura)
    {
        var aberta = DisposicaoCorreio.Calcular(largura, true, false, false, false, 188);
        var fechada = DisposicaoCorreio.Calcular(largura, true, false, true, false, 188);
        var lista = DisposicaoCorreio.Calcular(largura, false, false, false, false, 188);
        bool temporarias = false;
        Assert.False(aberta.AlternarTemporarias(ref temporarias));
        Assert.False(temporarias);
        Assert.False(aberta.PastasTemporarias);
        Assert.True(aberta.Pastas && !aberta.Lista && aberta.Leitura);
        Assert.True(lista.Pastas && lista.Lista && !lista.Leitura);
        Assert.Equal(lista.LarguraPastas, aberta.LarguraPastas);
        Assert.Equal(largura - 188 - DisposicaoCorreio.Divisor, lista.LarguraLista);
        Assert.False(fechada.PastasTemporarias);
        Assert.True(!fechada.Pastas && !fechada.Lista && fechada.Leitura);
    }

    [Theory]
    [InlineData(320)]
    [InlineData(539.5)]
    [InlineData(540)]
    [InlineData(683.5)]
    [InlineData(684)]
    [InlineData(861.5)]
    [InlineData(862)]
    [InlineData(1366)]
    public void PastasNaLeituraAmplaSaoTemporariasMesmoComPreferenciaAberta(double largura)
    {
        foreach (bool recolhidas in new[] { true, false })
        {
            DisposicaoCorreio Medir(bool abrir) =>
                DisposicaoCorreio.Calcular(largura, true, true, recolhidas, abrir, 388);
            bool abertas = false;
            var leitura = Medir(abertas);
            Assert.True(leitura.PastasTemporarias);
            Assert.True(!leitura.Pastas && !leitura.Lista && leitura.Leitura);
            Assert.True(leitura.AlternarTemporarias(ref abertas));
            var consulta = Medir(abertas);
            Assert.True(consulta.PastasTemporarias && consulta.Pastas && !consulta.Lista);
            Assert.Equal(largura < 540, consulta.SomentePastas);
            Assert.Equal(largura >= 540, consulta.Leitura);
            Assert.True(consulta.AlternarTemporarias(ref abertas));
            Assert.False(abertas);
            Assert.Equal(leitura, Medir(abertas));
        }
    }

    [Theory]
    [InlineData(539.5, false, false, false)]
    [InlineData(539.5, true, false, false)]
    [InlineData(540, false, true, false)]
    [InlineData(540, true, false, true)]
    [InlineData(683.5, true, false, true)]
    [InlineData(684, true, false, true)]
    [InlineData(861.5, true, false, true)]
    public void NavegacaoProgressivaReservaEspacoParaOPainelVizinho(double largura, bool lendo,
        bool lista, bool leitura)
    {
        var aberta = DisposicaoCorreio.Calcular(largura, lendo, false, true, true, 390);
        Assert.True(aberta.Pastas && aberta.PastasTemporarias);
        Assert.Equal(lista, aberta.Lista);
        Assert.Equal(leitura, aberta.Leitura);
        var volta = DisposicaoCorreio.Calcular(largura, lendo, false, true, false, 390);
        Assert.False(volta.Pastas);
        Assert.True(lendo ? volta.Leitura : volta.Lista);
    }

    [Fact]
    public void EscDuranteRedimensionamentoNaoInverteAPreferenciaSalva()
    {
        bool abertas = false;
        var pequena = DisposicaoCorreio.Calcular(650, true, false, true, abertas, 180);
        Assert.True(pequena.AlternarTemporarias(ref abertas));
        var larga = DisposicaoCorreio.Calcular(960, true, false, true, abertas, 180);
        Assert.False(larga.Pastas);
        Assert.True(larga.AlternarTemporarias(ref abertas));
        Assert.False(abertas);
        Assert.False(larga.AlternarTemporarias(ref abertas));
    }

    [Fact]
    public void ListaEPesquisaOcupamTudoAoVoltarDaAbaDeLeitura()
    {
        foreach (double largura in new[] { 320, 539, 540, 683, 684, 861, 862, 1024, 1440, 1920 })
        foreach (bool ampla in new[] { false, true })
        foreach (bool recolhidas in new[] { false, true })
        foreach (bool temporarias in new[] { false, true })
        {
            DisposicaoCorreio Medir(bool leitura) =>
                DisposicaoCorreio.Calcular(largura, leitura, ampla, recolhidas, temporarias, 365);
            var resultado = Medir(false);
            Assert.False(resultado.Leitura);
            Assert.Equal(DisposicaoCorreio.Calcular(largura, false, !ampla, recolhidas, temporarias, 365), resultado);
            Assert.True(resultado.Lista || resultado.SomentePastas);
            var divisor = resultado.Pastas && resultado.Lista ? DisposicaoCorreio.Divisor : 0;
            Assert.Equal(largura, resultado.LarguraLista + resultado.LarguraPastas + divisor);
            var aberta = Medir(true);
            Assert.False(aberta.Lista);
            Assert.Equal(0, aberta.LarguraLista);
            Assert.True(aberta.Leitura || aberta.SomentePastas);
            Assert.Equal(resultado, Medir(false));
        }
    }

    [Fact]
    public void NenhumaCombinacaoEsvaziaOuSobrepoeOsPaineis()
    {
        foreach (var largura in new[] { 320, 539.5, 540, 683.5, 684, 715, 861.5, 862, 900, 930, 1366, 1920 })
        foreach (var pastas in new[] { 170, 188, 390 })
        for (int i = 0; i < 16; i++)
        {
            var d = DisposicaoCorreio.Calcular(largura, (i & 1) != 0, (i & 2) != 0,
                (i & 4) != 0, (i & 8) != 0, pastas);
            int visiveis = (d.Pastas ? 1 : 0) + (d.Lista ? 1 : 0) + (d.Leitura ? 1 : 0);
            Assert.InRange(visiveis, 1, 2);
            Assert.False(d.Leitura && d.Lista);
            if (d.Pastas) Assert.True(d.LarguraPastas >= 170);
            if (d.Lista) Assert.True(d.LarguraLista >= 260);
            double livre = largura - d.LarguraPastas - d.LarguraLista - (visiveis - 1) * DisposicaoCorreio.Divisor;
            if (d.Leitura) Assert.True(livre >= Math.Min(largura, 360));
            else Assert.Equal(0, livre);
        }
    }
}
