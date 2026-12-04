using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class SeloDePendentesTestes
{
    [Theory]
    [InlineData(null, null)]
    [InlineData(0, null)]
    [InlineData(-3, null)]
    [InlineData(1, "1")]
    [InlineData(9, "9")]
    [InlineData(10, "10")]
    [InlineData(99, "99")]
    [InlineData(100, "99+")]
    [InlineData(128, "99+")]
    public void texto_do_selo(int? quantidade, string? esperado) => Assert.Equal(esperado, SeloDePendentes.Texto(quantidade));

    [Fact]
    public void nome_acessivel_inclui_os_pendentes_so_com_selo_a_vista()
    {
        Assert.Equal("E-mail", SeloDePendentes.NomeAcessivel("E-mail", null, "3 não lidas"));
        Assert.Equal("E-mail", SeloDePendentes.NomeAcessivel("E-mail", 0, "0 não lidas"));
        Assert.Equal("E-mail, 3 não lidas", SeloDePendentes.NomeAcessivel("E-mail", 3, SeloDePendentes.NaoLidas(3)));
        Assert.Equal("E-mail, 1 não lida", SeloDePendentes.NomeAcessivel("E-mail", 1, SeloDePendentes.NaoLidas(1)));
        Assert.Equal("Essencial, 8 pendentes", SeloDePendentes.NomeAcessivel("Essencial", 8, null));
        Assert.Equal("Essencial, 1 pendente", SeloDePendentes.NomeAcessivel("Essencial", 1, " "));
        // O Narrador diz a quantidade inteira mesmo quando o selo mostra "99+".
        Assert.Equal("Acompanhamento, 128 processos há mais de 40 dias sem atualização",
            SeloDePendentes.NomeAcessivel("Acompanhamento", 128, SeloDePendentes.SemAtualizacao(128, 40)));
        Assert.Equal("8 encaminhados para meu grupo", SeloDePendentes.Encaminhados(8));
    }
}
