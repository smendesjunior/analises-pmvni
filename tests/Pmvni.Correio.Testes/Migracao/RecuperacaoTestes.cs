using System.Text;
using Pmvni.Correio.Migracao;

namespace Pmvni.Correio.Testes.Migracao;

public sealed class RecuperacaoTestes
{
    [Fact]
    public async Task RecuperaSomenteItensDoCofreSemExaminarOuCopiarPerfilExterno()
    {
        using var dados = new PerfilSintetico();
        var externo = Directory.CreateDirectory(Path.Combine(dados.Raiz, "Perfil"));
        File.WriteAllText(Path.Combine(externo.FullName, "outro.eml"), "Não importar");
        await using var central = dados.Abrir();
        await central.IniciarAsync(default);
        Assert.Null(await dados.Migrador.UltimoAsync(central, default));
        Assert.Empty(Directory.EnumerateDirectories(dados.Raiz, "Migracao-*"));

        dados.Gravar("item.eml", "Original");
        var item = Assert.Single((await dados.RegistrarAsync(central)).Pendentes);
        using var destino = new MemoryStream();
        await dados.Migrador.SalvarLocalAsync(item, destino, default);
        Assert.Equal("Original", Encoding.UTF8.GetString(destino.ToArray()));
        dados.Gravar("item.eml", "Alterado");
        await Assert.ThrowsAsync<InvalidDataException>(() => dados.Migrador.SalvarLocalAsync(item, destino, default));
        Assert.Equal("Original", Encoding.UTF8.GetString(destino.ToArray()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(6)]
    public async Task DecodificaMboxrdEntreBlocosSemReescreverLinhasParecidas(int deslocamento)
    {
        string inicio = new string('x', 131071 - deslocamento) + "\n";
        const string dados = ">>>From dois\r\n>Fro\r\ntexto >From intacto\n>From \r\n>From";
        string esperado = inicio + ">>From dois\r\n>Fro\r\ntexto >From intacto\nFrom \r\n>From";
        using var entrada = new MemoryStream(Encoding.ASCII.GetBytes(inicio + dados));
        using var destino = new MemoryStream();
        await MigradorCorreio.CopiarMboxAsync(entrada, entrada.Length, destino, default);
        Assert.Equal(esperado, Encoding.ASCII.GetString(destino.ToArray()));
    }
}
