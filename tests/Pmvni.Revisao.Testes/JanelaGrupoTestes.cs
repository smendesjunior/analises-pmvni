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
        Assert.Equal("Assunto do item em poucas palavras, sem ponto final. Ex.: “Escada: largura e degraus”.", OrientacaoDosCampos.Para("titulo"));
        Assert.StartsWith("O que o requerente deve corrigir", OrientacaoDosCampos.Para("providencia"));
        Assert.StartsWith("Título da nota", OrientacaoDosCampos.Para("marcacao/m1/elemento"));
        Assert.StartsWith("Texto da nota", OrientacaoDosCampos.Para("marcacao/m1/texto"));
        Assert.Equal("Escreva como deve sair no relatório.", OrientacaoDosCampos.Para("qualquer/coisa"));
    }

    [Theory]
    [InlineData(0, "Sem edições pendentes")]
    [InlineData(1, "1 edição não validada")]
    [InlineData(3, "3 edições não validadas")]
    public void rodape_conjuga_o_plural(int n, string esperado) => Assert.Equal(esperado, OrientacaoDosCampos.RotuloDoRodape(n));
}
