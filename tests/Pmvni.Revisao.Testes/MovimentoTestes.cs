using System.Diagnostics;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class MovimentoTestes
{
    static long Instante(int ms) => ms * Stopwatch.Frequency / 1000;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void barra_comeca_no_primeiro_quadro_mesmo_apos_carregamento_demorado(bool abrir)
    {
        var barra = new TransicaoDoTrilho();
        barra.Concluir(!abrir);
        barra.Iniciar(abrir);
        barra.Avancar(Instante(2000));
        Assert.Equal(abrir ? 0d : 1d, barra.Abertura);
        Assert.True(barra.EmCurso);
        for (var ms = 2016; ms <= 2400; ms += 16)
        {
            var antes = barra.Abertura;
            barra.Avancar(Instante(ms));
            var passo = abrir ? barra.Abertura - antes : antes - barra.Abertura;
            Assert.InRange(passo, 0, .13);
        }
        Assert.Equal(abrir ? 1d : 0d, barra.Abertura);
        Assert.False(barra.EmCurso);
    }

    [Fact]
    public void inverter_mantem_a_posicao_e_fixar_nao_reinicia_a_previa()
    {
        var barra = new TransicaoDoTrilho();
        barra.Iniciar(true);
        barra.Avancar(Instante(0));
        barra.Avancar(Instante(100));
        var parcial = barra.Abertura;
        Assert.InRange(parcial, .1, .8);
        barra.Iniciar(true);
        barra.Avancar(Instante(116));
        Assert.True(barra.Abertura > parcial);
        var origem = barra.Abertura;
        barra.Iniciar(false);
        barra.Avancar(Instante(160));
        Assert.Equal(origem, barra.Abertura);
        barra.Avancar(Instante(176));
        Assert.InRange(barra.Abertura, 0, origem);
        barra.Concluir(false);
        barra.Avancar(Instante(200));
        Assert.Equal(0, barra.Abertura);
        Assert.False(barra.EmCurso);
    }

    [Fact]
    public void a_troca_de_modulo_preserva_a_area_das_paginas_e_a_opacidade_dos_paineis()
    {
        var app = Path.Combine(Path.GetDirectoryName(Ambiente.PastaTestes)!, "src", "Pmvni.App");
        var janela = File.ReadAllText(Path.Combine(app, "MainWindow.xaml.cs"));
        Assert.DoesNotContain("Movimento.Pagina(AreaPaginas)", janela);
        Assert.Contains("Faixa.AnimarTrocaDeModulo()", janela);
        var movimento = File.ReadAllText(Path.Combine(app, "Controles", "Movimento.cs"));
        var entrada = movimento[movimento.IndexOf("static void Entrar(", StringComparison.Ordinal)..];
        Assert.DoesNotContain("Opacity", entrada);
        Assert.Contains("nameof(UIElement.Translation)", entrada);
    }
}
