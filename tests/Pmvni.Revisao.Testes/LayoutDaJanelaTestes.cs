using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class LayoutDaJanelaTestes
{
    [Fact]
    public void Arrastar_e_mudar_de_monitor_agrupa_notificacoes_sem_perder_a_ultima_medida()
    {
        var agendamentos = 0;
        var fila = new FilaDeLayout(() => { agendamentos++; return true; });
        for (int i = 0; i < 100; i++)
        {
            fila.Solicitar(AjusteDeLayout.Margens | AjusteDeLayout.Regioes);
            fila.Solicitar(AjusteDeLayout.Largura | AjusteDeLayout.Regioes);
        }
        fila.Solicitar(AjusteDeLayout.Pesquisa);
        Assert.Equal(1, agendamentos);
        Assert.Equal(AjusteDeLayout.Margens | AjusteDeLayout.Regioes | AjusteDeLayout.Largura | AjusteDeLayout.Pesquisa, fila.Retirar());
        fila.Solicitar(AjusteDeLayout.Dica);
        Assert.Equal(2, agendamentos);
        Assert.Equal(AjusteDeLayout.Dica, fila.Retirar());
        Assert.Equal(AjusteDeLayout.Nenhum, fila.Retirar());
    }

    [Fact]
    public void Fila_recusada_nao_bloqueia_a_proxima_atualizacao()
    {
        var tentativas = 0;
        var fila = new FilaDeLayout(() => ++tentativas > 1);
        fila.Solicitar(AjusteDeLayout.Nenhum);
        fila.Solicitar(AjusteDeLayout.Lista);
        fila.Solicitar(AjusteDeLayout.Atalho);
        Assert.Equal(2, tentativas);
        Assert.Equal(AjusteDeLayout.Atalho, fila.Retirar());
    }

    [Theory]
    [InlineData(-1, 207, 1.5)]
    [InlineData(12, -1, 1.5)]
    [InlineData(0, 138, 0)]
    [InlineData(0, 138, -1)]
    [InlineData(0, 138, double.NaN)]
    [InlineData(0, 138, double.PositiveInfinity)]
    [InlineData(0, 138, double.Epsilon)]
    public void medida_invalida_impede_atualizar_as_duas_margens_do_titulo(int esquerda, int direita, double escala)
    {
        Assert.Null(LayoutDaJanela.MargensDoTitulo(esquerda, direita, escala));
    }

    [Theory]
    [InlineData(0, 207, 1.5, 0, 138)]
    [InlineData(12, 171, 1.25, 9.6, 136.8)]
    [InlineData(138, 0, 1, 138, 0)]
    [InlineData(0, 0, 2, 0, 0)]
    public void margens_do_titulo_respeitam_escala_e_lado_dos_botoes(int esquerda, int direita, double escala,
        double esperadaEsquerda, double esperadaDireita)
    {
        Assert.Equal((esperadaEsquerda, esperadaDireita), LayoutDaJanela.MargensDoTitulo(esquerda, direita, escala));
    }

    [Theory]
    [InlineData(1350, 120, 1150, 1050, 0, 0, 1366, 768, 216, 0, 1150, 768)]
    [InlineData(-2200, -190, 960, 750, -1920, 0, 1920, 1080, -1920, 0, 960, 750)]
    [InlineData(100, 75, 1600, 980, 0, 40, 1920, 1040, 100, 75, 1600, 980)]
    [InlineData(80, 60, 3200, 1800, 40, 20, 1200, 900, 40, 20, 1200, 900)]
    public void restaurar_na_area_util_preserva_maximizacao(int x, int y, int l, int a, int esquerda, int topo,
        int largura, int altura, int novoX, int novoY, int novaL, int novaA)
    {
        foreach (var maximizada in new[] { true, false })
        {
            var salva = new JanelaGuardada(x, y, l, a, maximizada);
            var ajustada = LayoutDaJanela.Restaurar(salva, esquerda, topo, largura, altura);
            Assert.Equal(new JanelaGuardada(novoX, novoY, novaL, novaA, maximizada), ajustada);
            Assert.Equal(ajustada, LayoutDaJanela.Restaurar(ajustada, esquerda, topo, largura, altura));
        }
    }

    [Fact]
    public void mensagem_longa_no_cabecalho_deixa_espaco_para_digitar()
    {
        for (var largura = 140; largura <= 640; largura++)
        {
            var resultado = LayoutDaJanela.LimiteResultado(largura);
            Assert.InRange(resultado, 24d, 200d);
            Assert.True(largura - 22 - resultado >= (largura < 166 ? 94 : 120));
        }
    }

    [Theory]
    [InlineData(980, "automatico", true)]
    [InlineData(1000, "automatico", false)]
    [InlineData(1600, "icones", true)]
    [InlineData(800, "sempre", false)]
    public void recolher_e_expandir_a_faixa_pdf_partem_do_estado_que_o_usuario_ve(int largura, string rotulos, bool inicial)
    {
        Assert.Single(CatalogoPdf.Acoes, par => par.Value.Nome == "Recolher faixa");
        var atual = LayoutDaJanela.FaixaCompacta(largura, rotulos, Modulo.Pdf, null);
        Assert.Equal(inicial, atual);
        var aposClique = LayoutDaJanela.FaixaCompacta(largura, rotulos, Modulo.Pdf, !atual);
        Assert.NotEqual(inicial, aposClique);
        Assert.Equal(inicial, LayoutDaJanela.FaixaCompacta(largura, rotulos, Modulo.Pdf, !aposClique));
        Assert.Equal(inicial, LayoutDaJanela.FaixaCompacta(largura, rotulos, Modulo.Cad, aposClique));
    }
}
