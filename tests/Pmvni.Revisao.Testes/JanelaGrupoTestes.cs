using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>A lógica da janela flutuante do grupo (28/11/2026): digitar não aplica; o ✓ valida; o rodapé conta as pendências.</summary>
public class JanelaGrupoTestes
{
    [Fact]
    public void digitar_igual_ao_gravado_nao_fica_pendente()
    {
        var p = new EdicoesPendentes();
        p.Digitado("titulo", "Escada ", "Escada");   // só espaço sobrando: o mesmo texto
        Assert.False(p.Pendente("titulo"));
        Assert.Equal(0, p.Quantidade);
    }

    [Fact]
    public void digitar_diferente_fica_pendente_e_validar_limpa()
    {
        var p = new EdicoesPendentes();
        p.Digitado("verificacao", "Texto novo", "Texto antigo");
        Assert.True(p.Pendente("verificacao"));
        Assert.Equal("Texto novo", p.Texto("verificacao"));
        Assert.Equal(1, p.Quantidade);

        p.Digitado("verificacao", "Texto antigo", "Texto antigo");   // voltou ao gravado: sai das pendências
        Assert.False(p.Pendente("verificacao"));

        p.Digitado("verificacao", "Outro", "Texto antigo");
        p.Validado("verificacao");
        Assert.False(p.Pendente("verificacao"));
        Assert.Null(p.Texto("verificacao"));
    }

    [Fact]
    public void todas_saem_na_ordem_de_digitacao_e_limpar_esvazia()
    {
        var p = new EdicoesPendentes();
        p.Digitado("referencia", "R", "r0");
        p.Digitado("titulo", "T", "t0");
        p.Digitado("referencia", "R2", "r0");   // redigitar não muda a ordem
        Assert.Equal(new[] { ("referencia", "R2"), ("titulo", "T") }, p.Todas());
        p.Limpar();
        Assert.Empty(p.Todas());
    }

    [Fact]
    public void orientacao_dos_campos_conhecidos_e_padrao()
    {
        Assert.Equal("Indicar o assunto em poucas palavras, sem ponto final. Exemplo: “Largura da escada”.", OrientacaoDosCampos.Para("titulo"));
        Assert.StartsWith("Indicar o que corrigir ou apresentar", OrientacaoDosCampos.Para("providencia"));
        Assert.StartsWith("Indicar o elemento e o problema em uma linha", OrientacaoDosCampos.Para("marcacao/m1/elemento"));
        Assert.StartsWith("Indicar o que corrigir ou apresentar e citar o item entre parênteses", OrientacaoDosCampos.Para("marcacao/m1/texto"));
        Assert.Equal("Escrever o texto como deve aparecer no relatório.", OrientacaoDosCampos.Para("qualquer/coisa"));
    }

    [Fact]
    public void pendencias_de_um_grupo_que_saiu_sem_pergunta_ficam_guardadas_e_voltam()
    {
        // 6.1.0: Desfazer, Refazer ou a seleção que some não descartam mais em silêncio.
        var p = new EdicoesPendentes();
        p.Digitado("titulo", "Novo", "Antigo");
        p.Digitado("verificacao", "Igual", "Igual");   // não pendente: nada a guardar
        Assert.Equal(1, p.Guardar("it_01"));
        Assert.Equal(0, p.Quantidade);
        Assert.Equal(1, p.Guardadas("it_01"));
        Assert.Equal(0, p.Guardadas("it_02"));
        Assert.Equal("it_01", Assert.Single(p.GruposGuardados));
        // Volta comparando com o gravado de agora: se o gravado já é o texto digitado, não volta.
        Assert.Equal(1, p.Retomar("it_01", _ => "Antigo"));
        Assert.Equal("Novo", p.Texto("titulo"));
        Assert.Equal(0, p.Guardadas("it_01"));
        Assert.Empty(p.GruposGuardados);
        p.Guardar("it_01");
        Assert.Equal(0, p.Retomar("it_01", _ => "Novo"));
        p.Digitado("x", "y", "z");
        p.Guardar("g");
        p.EsquecerGuardadas();
        Assert.Equal(0, p.Guardadas("g"));
        Assert.Empty(p.GruposGuardados);
    }

    [Theory]
    [InlineData(true, false, DesfechoDaValidacao.Aplicada, true)]
    [InlineData(false, true, DesfechoDaValidacao.RecusadaComAviso, false)]
    [InlineData(true, true, DesfechoDaValidacao.RecusadaComAviso, false)]
    [InlineData(false, false, DesfechoDaValidacao.NaoAplicadaSemAviso, false)]
    public void a_pendencia_so_sai_quando_a_edicao_entrou(bool aplicou, bool houveErro, DesfechoDaValidacao esperado, bool limpa)
    {
        // Defeito 6.1.0: "sem erro registrado" valia como sucesso e a digitação sumia quando a fila saía cedo (ocupado, sem relatório).
        var d = ValidacaoDaJanela.Decidir(aplicou, houveErro);
        Assert.Equal(esperado, d);
        Assert.Equal(limpa, ValidacaoDaJanela.LimparPendencia(d));
        Assert.StartsWith("Há outra operação em andamento. ", ValidacaoDaJanela.Aviso("Há outra operação em andamento."));
        Assert.Equal(ValidacaoDaJanela.AvisoSemAplicar, ValidacaoDaJanela.Aviso(null));
    }

    [Fact]
    public void a_janela_rola_ao_topo_ao_abrir_ou_trocar_de_grupo_e_fica_no_lugar_ao_remontar()
    {
        Assert.True(RolagemDaJanela.VoltarAoTopo("it_01", "it_02", abrindo: false));
        Assert.True(RolagemDaJanela.VoltarAoTopo("it_01", "it_01", abrindo: true));
        Assert.True(RolagemDaJanela.VoltarAoTopo(null, "it_01", abrindo: false));
        Assert.False(RolagemDaJanela.VoltarAoTopo("it_01", "it_01", abrindo: false));   // remontagem depois de um ✓
        Assert.True(RolagemDaJanela.FocarPrimeiroCampo(true, null));
        Assert.False(RolagemDaJanela.FocarPrimeiroCampo(true, "titulo"));   // um campo pedido tem prioridade
        Assert.False(RolagemDaJanela.FocarPrimeiroCampo(false, null));
    }

    [Fact]
    public void ordem_logica_da_primeira_secao()
    {
        // A capa: processo, requerente, protocolo, depois tipo e data.
        Assert.Equal(["processo", "requerente", "protocolo", "tipo-e-data"], FichaDoImovel.OrdemDaCapa);
        // A ficha "Dados do imóvel": identificação, zona, áreas, o resto na ordem do QGIS.
        Assert.Equal(["Identificação", "Zona e condicionantes", "Áreas e edificação", "Cadastro e entorno"],
            FichaDoImovel.OrdemDosGrupos(["Cadastro e entorno", "Áreas e edificação", "Identificação", "Zona e condicionantes", "Identificação"]));
        Assert.Equal("Dados do imóvel", FichaDoImovel.Titulo);
        Assert.Equal(FichaDoImovel.OrientacaoDoValor, OrientacaoDosCampos.Para("dados/3/valor", MapaDoRelatorio.Linha));
        Assert.Equal(OrientacaoDosCampos.Padrao, OrientacaoDosCampos.Para("dados/3/valor", "indices/01"));
    }

    [Theory]
    [InlineData(0, "Sem edições pendentes")]
    [InlineData(1, "1 edição não validada")]
    [InlineData(3, "3 edições não validadas")]
    public void rodape_conjuga_o_plural(int n, string esperado) => Assert.Equal(esperado, OrientacaoDosCampos.RotuloDoRodape(n));
}
