using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>A recuperação de itens locais é exercitada em Pmvni.Correio.Testes. Estes testes
/// impedem o retorno do instalador ou da ponte antiga no caminho de inicialização e recuperação.</summary>
public sealed class InstalacaoCorreioTestes
{
    [Theory]
    [InlineData("MainWindow.xaml.cs")]
    [InlineData("MainWindow.Correio.cs")]
    [InlineData("MainWindow.Ajustes.cs")]
    [InlineData("Logica/ComponentesDoKit.cs")]
    [InlineData("Logica/RegrasAtualizacao.cs")]
    [InlineData("MainWindow.Autotestes.cs")]
    public void Inicializacao_e_atualizacao_independem_do_pacote_de_correio(string relativo)
    {
        var fonte = File.ReadAllText(Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App", relativo));
        foreach (var proibido in new[] { "InstalacaoCorreio", "AplicarPacoteDoCorreioAsync", "CorreioSha256",
            "pmvni-ui-action.json", "pmvni-ui-status.json", "CorreioWin.", "thunderbird", "PrepararPerfilAnteriorAsync",
            "TentarArquivarAnterior", "sessaoDoPerfil", "correio-transferencia" })
            Assert.DoesNotContain(proibido, fonte, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Inicio_preserva_opcao_selo_e_destino_nativo()
    {
        Assert.True(new Ajustes().IniciarCorreio);
        Assert.Equal(Modulo.Correio, AvisoDoSistema.Destino(AssuntoAviso.Correio).Modulo);
        Assert.Equal(AssuntoAviso.Correio, AvisoDoSistema.Identificar("Correio"));
        Assert.Null(AvisoDoSistema.Identificar("Correio?executar=arquivo"));
        var fila = new AvisosRecentes();
        var aviso = AvisoDoSistema.Criar(AssuntoAviso.Correio, "E-mail", "Nova mensagem");
        Assert.True(fila.Aceitar(aviso, 50, "primeiro"));
        Assert.False(fila.Aceitar(aviso, 60, "primeiro"));
        Assert.True(fila.Aceitar(aviso, 70, "segundo"));
    }
}
