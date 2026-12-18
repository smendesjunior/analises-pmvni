using Pmvni.App;
using Pmvni.Composicao.Web;
using Xunit;

namespace Pmvni.Web.Testes;

public class RegistroErrosTestes : IDisposable
{
    readonly string? anterior = Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente);
    readonly string raiz = Directory.CreateTempSubdirectory("pmvni-log-").FullName;

    public RegistroErrosTestes() => Environment.SetEnvironmentVariable(PastaDados.VariavelAmbiente, raiz);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(PastaDados.VariavelAmbiente, anterior);
        Directory.Delete(raiz, recursive: true);
    }

    [Fact]
    public void falhas_da_mesma_rajada_tem_registros_distintos_sem_mensagens()
    {
        Parallel.For(0, 16, i => RegistroErros.Gravar("teste." + i, new Exception("texto confidencial")));
        var registros = Directory.GetFiles(RegistroErros.Pasta).Select(File.ReadAllText).ToList();
        Assert.Equal(16, registros.Count);
        for (int i = 0; i < 16; i++)
            Assert.Single(registros, texto => texto.Contains("origem: teste." + i + Environment.NewLine));
        Assert.All(registros, texto => Assert.DoesNotContain("confidencial", texto));
    }

    [Fact]
    public void rotacao_limita_so_os_registros_gerados_pelo_editor()
    {
        Directory.CreateDirectory(RegistroErros.Pasta);
        var outro = Path.Combine(RegistroErros.Pasta, "erro-0-anotacao.txt");
        File.WriteAllText(outro, "manter");
        for (int i = 1; i <= 22; i++)
            File.WriteAllText(Path.Combine(RegistroErros.Pasta, $"erro-202401{i:00}-101530-996-9876.txt"), "gerado");
        RegistroErros.Gravar("teste", new Exception());
        Assert.True(File.Exists(outro));
        Assert.Equal(21, Directory.GetFiles(RegistroErros.Pasta).Length);
        Assert.False(File.Exists(Path.Combine(RegistroErros.Pasta, "erro-20240101-101530-996-9876.txt")));
    }
}
