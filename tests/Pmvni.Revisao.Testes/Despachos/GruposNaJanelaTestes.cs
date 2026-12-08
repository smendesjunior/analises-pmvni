using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

/// <summary>As contas da janela flutuante do grupo do despacho e o espaço antes da data na prévia (2026-12-06).</summary>
public sealed class GruposNaJanelaTestes
{
    [Fact]
    public void linha_mudou_ignora_quebras_e_pontas()
    {
        Assert.False(GruposNaJanela.LinhaMudou(" 1234/2099\n", "1234/2099"));
        Assert.True(GruposNaJanela.LinhaMudou("1234/2098", "1234/2099"));
    }

    [Fact]
    public void rico_mudou_ve_texto_e_formatacao()
    {
        var a = TextoRico.DeTexto("Texto");
        Assert.False(GruposNaJanela.RicoMudou(TextoRico.DeTexto("Texto"), a));
        Assert.True(GruposNaJanela.RicoMudou(new TextoRico([new ParagrafoRico([new("Texto", Negrito: true)])]), a));
        Assert.True(GruposNaJanela.RicoMudou(TextoRico.DeTexto("Outro"), a));
    }

    /// <summary>Auditoria 2026-12-07 (a): o editor completo lido antes de carregar está vazio; isso não é edição pendente (aplicada no
    /// "Concluir" ou mantida ao remontar a janela, ela apagava o texto da exigência). Depois de carregado, vale a comparação de sempre.</summary>
    [Fact]
    public void editor_nao_carregado_nao_tem_edicao_pendente()
    {
        var aberto = TextoRico.DeTexto("Apresentar a cota do recuo.");
        var vazio = TextoRico.DeTexto("");
        Assert.False(GruposNaJanela.RicoPendente(carregado: false, vazio, aberto));
        Assert.True(GruposNaJanela.RicoPendente(carregado: true, vazio, aberto));
        Assert.False(GruposNaJanela.RicoPendente(carregado: true, TextoRico.DeTexto("Apresentar a cota do recuo."), aberto));
    }

    /// <summary>Auditoria 2026-12-07 (b): a janela com os mesmos campos (chave e tipo, na ordem) é atualizada no lugar, não remontada
    /// (remontar perdia o foco e o cursor e cancelava a IA pedida em outro campo); campo a mais, a menos, de outro tipo ou outro grupo remonta.</summary>
    [Fact]
    public void janela_com_os_mesmos_campos_e_atualizada_no_lugar()
    {
        CampoGrupo Linha(string chave, string valor) => new(chave, chave, TipoCampoGrupo.Linha, valor, null, null, false);
        CampoGrupo Rico(string chave, string valor) => new(chave, chave, TipoCampoGrupo.Rico, valor, null, null, false);
        var atual = new GrupoDespacho("exigencia:a", "Exigência", "Título", true, "NAO_ATENDE", [Linha("exigencia:a:grupo", "GERAL"), Rico("exigencia:a:texto", "Texto"), Linha("exigencia:a:fundamento", "")]);
        // Valores, título, visibilidade e "Alterado" diferentes: a mesma estrutura.
        var editado = atual with
        {
            Titulo = "Outro", Visivel = false,
            Campos = [Linha("exigencia:a:grupo", "PRANCHA 01") with { Alterado = true }, Rico("exigencia:a:texto", "Texto novo"), Linha("exigencia:a:fundamento", "LC 70/1990")],
        };
        Assert.True(GruposNaJanela.MesmaEstrutura(atual, editado));
        Assert.False(GruposNaJanela.MesmaEstrutura(atual, atual with { Id = "exigencia:b" }));
        Assert.False(GruposNaJanela.MesmaEstrutura(atual, atual with { Campos = atual.Campos.Take(2).ToList() }));
        Assert.False(GruposNaJanela.MesmaEstrutura(atual, atual with { Campos = [atual.Campos[1], atual.Campos[0], atual.Campos[2]] }));
        Assert.False(GruposNaJanela.MesmaEstrutura(atual, atual with { Campos = [atual.Campos[0], Linha("exigencia:a:texto", "Texto"), atual.Campos[2]] }));
    }

    [Fact]
    public void intervencao_ida_e_volta()
    {
        var (marcadas, outro) = GruposNaJanela.LerIntervencao("obra nova, ampliação de obra e regularização");
        Assert.Equal(["obra nova", "ampliação de obra"], marcadas);
        Assert.Equal("regularização", outro);
        Assert.Equal("obra nova, ampliação de obra e regularização", GruposNaJanela.Intervencao(marcadas, outro));
        Assert.Equal("obra nova", GruposNaJanela.Intervencao(["obra nova"], "  "));
    }

    [Theory]
    [InlineData("obra nova, ampliação de obra e reforma e demolição", "reforma e demolição")]
    [InlineData("reforma, regularização e demolição", "reforma, regularização e demolição")]
    public void reabrir_intervencao_preserva_o_texto_manual_sem_criar_pendencia(string gravado, string esperado)
    {
        var (marcadas, outro) = GruposNaJanela.LerIntervencao(gravado);
        Assert.Equal(esperado, outro);
        Assert.False(GruposNaJanela.LinhaMudou(GruposNaJanela.Intervencao(marcadas, outro), gravado));
    }

    [Theory]
    [InlineData(0, "Sem edições pendentes")]
    [InlineData(1, "1 edição não aplicada")]
    [InlineData(3, "3 edições não aplicadas")]
    public void rodape_conta_as_pendentes(int n, string esperado) => Assert.Equal(esperado, GruposNaJanela.Rodape(n));

    /// <summary>"a data colada no parágrafo anterior": o espaço antes da data é o maior entre o "depois" do último parágrafo e o "antes"
    /// da data, como no Word.</summary>
    [Theory]
    [InlineData(16, 18, 18)]
    [InlineData(24, 18, 24)]
    [InlineData(double.NaN, 18, 18)]
    [InlineData(-3, 12, 12)]
    public void espaco_antes_da_data_e_o_maior(double depois, double antes, double esperado) =>
        Assert.Equal(esperado, FechoDaPrevia.Espaco(depois, antes));
}
