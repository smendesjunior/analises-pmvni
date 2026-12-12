using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class IntegridadeTravaTestes
{
    [Fact]
    public void Encerrar_um_editor_preserva_a_trava_do_kit_usada_por_outro()
    {
        using var teste = Ambiente.PastaDeTeste("kit-em-uso");
        var caminho = Path.Combine(teste, "kit.lock");
        using var trava = TravaDoKit.Pegar(caminho);
        Assert.NotNull(trava);
        using var outroEditor = new FileStream(caminho, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        trava.Dispose();
        using var leitor = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Assert.True(leitor.Length > 0);
    }

    [Theory]
    [InlineData("""{"pid":"123"}""")]
    [InlineData("""{"pid":null}""")]
    [InlineData("""{"pid":-1}""")]
    public void Trava_com_pid_invalido_respeita_carencia_de_arquivo_ilegivel(string conteudo)
    {
        using var teste = Ambiente.PastaDeTeste("pid-invalido");
        var pasta = Ambiente.NovoProcesso(teste).Pasta;
        var diretorio = ControlesDoProcesso.Diretorio(pasta, "editor");
        Directory.CreateDirectory(diretorio);
        var caminho = Path.Combine(diretorio, "execucao.lock");
        File.WriteAllText(caminho, conteudo);
        Assert.True(TravaExecucao.EmAndamento(pasta));
        Assert.Null(TravaExecucao.Tentar(pasta, Provedor.ChatGpt));
        File.SetLastWriteTimeUtc(caminho, DateTime.UtcNow.AddMinutes(-5));
        using var nova = TravaExecucao.Tentar(pasta, Provedor.ChatGpt);
        Assert.NotNull(nova);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"selo":42}""")]
    public void Liberar_nao_remove_arquivo_alterado_por_outro_programa(string conteudo)
    {
        using var teste = Ambiente.PastaDeTeste("selo-invalido");
        var pasta = Ambiente.NovoProcesso(teste).Pasta;
        var caminho = Path.Combine(ControlesDoProcesso.Diretorio(pasta, "editor"), "execucao.lock");
        using (var trava = TravaExecucao.Tentar(pasta, Provedor.ChatGpt))
        {
            Assert.NotNull(trava);
            File.WriteAllText(caminho, conteudo);
        }
        Assert.Equal(conteudo, File.ReadAllText(caminho));
    }
}
