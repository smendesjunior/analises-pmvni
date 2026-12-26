using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class EdicaoMensagemEmailTestes
{
    [Theory]
    [InlineData(false, false, false, null)]
    [InlineData(true, false, false, "Rascunho")]
    [InlineData(false, true, false, "Rascunho")]
    [InlineData(true, true, false, "Rascunho")]
    [InlineData(false, false, true, "Modelo")]
    [InlineData(true, false, true, "Modelo")]
    public void IndicadorMenuERodapeUsamAMesmaOperacao(bool marca, bool rascunhos, bool modelos, string? rotulo)
    {
        var edicao = EdicaoMensagemEmail.Obter(marca, rascunhos, modelos);
        Assert.Equal(rotulo, edicao?.Rotulo);
        if (rotulo == null) { Assert.Null(edicao); return; }
        Assert.NotNull(edicao);
        if (modelos)
        {
            Assert.Same(EdicaoMensagemEmail.Modelo, edicao);
            Assert.Equal("Usar modelo", edicao.Menu);
            Assert.Equal("Usar modelo", edicao.Rodape);
        }
        else
        {
            Assert.Same(EdicaoMensagemEmail.Rascunho, edicao);
            Assert.Equal("Editar rascunho", edicao.Menu);
            Assert.Equal("Continuar rascunho", edicao.Rodape);
        }
    }
}
