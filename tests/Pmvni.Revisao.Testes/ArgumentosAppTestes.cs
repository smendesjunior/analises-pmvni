using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class ArgumentosAppTestes
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("x\0y")]
    public void ignora_caminhos_vazios_sem_interromper_a_inicializacao(string vazio)
    {
        Assert.Null(Argumentos.Caminho(vazio));
        Assert.Null(Argumentos.Ler([vazio]).Dados);
        var args = Argumentos.Ler(["--captura", vazio, "--anexar-leis", vazio, "--autoteste", vazio, vazio, "a.rpmvni"]);
        Assert.Null(args.Captura);
        Assert.Null(args.AnexarLeis);
        Assert.Equal(Path.GetFullPath("a.rpmvni"), args.Dados);
    }

    [Fact]
    public void recusa_operacao_sem_destino_antes_de_criar_a_janela()
    {
        foreach (var opcao in new[] { "--autoteste", "--captura", "--anexar-leis" })
        {
            Assert.True(Argumentos.FaltaDestino([opcao]));
            Assert.True(Argumentos.FaltaDestino([opcao, ""]));
            Assert.True(Argumentos.FaltaDestino([opcao, "   "]));
            Assert.True(Argumentos.FaltaDestino([opcao, "--captura", "saida"]));
            Assert.False(Argumentos.FaltaDestino([opcao, "destino com espaços"]));
        }
        Assert.False(Argumentos.FaltaDestino([]));
        Assert.False(Argumentos.FaltaDestino(["", "argumento.rpmvni"]));
    }

    [Fact]
    public void preserva_caminhos_validos_com_espacos_e_canal_de_entrega()
    {
        var canal = Guid.NewGuid().ToString("N");
        var args = Argumentos.Ler(["-Embedding", "--captura", "pasta A", "--anexar-leis", "pasta B",
            "--confirmar-entrega", canal, "a b.rpmvni", "outro.rpmvni"]);
        Assert.Equal(Path.GetFullPath("pasta A"), args.Captura);
        Assert.Equal(Path.GetFullPath("pasta B"), args.AnexarLeis);
        Assert.Equal(canal, args.CanalEntrega);
        Assert.Equal(Path.GetFullPath("a b.rpmvni"), args.Dados);
    }
}
