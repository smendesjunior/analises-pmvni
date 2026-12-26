using System.Text;
using Pmvni.Correio.Migracao;
using static Pmvni.Correio.FuncaoPasta;

namespace Pmvni.Correio.Testes.Migracao;

public sealed class RecuperacaoTestes
{
    static Conta Ficticia(string nome)
    {
        string autor = nome + "@example.invalid";
        return new Conta(nome, autor, new("imap.example.invalid", 993, autor), new("smtp.example.invalid", 465, autor))
        {
            Nome = nome, Ativa = false,
            Identidades = [new(nome, autor), new("Compartilhada", "duplo@example.invalid")],
            Pastas = new() { [Enviados] = "INBOX.Sent", [Rascunhos] = "INBOX.MeuRascunho" }
        };
    }

    // Casos do antigo correio-imap.cjs, agora sem mover, enviar ou apagar nada.
    [Fact]
    public void NomeDaPastaNuncaBastaParaVincularConta()
    {
        var primeira = Ficticia("primeira");
        var segunda = Ficticia("segunda");
        var autores = new[] { primeira.Endereco, segunda.Endereco, "externo@example.invalid",
            "", primeira.Endereco + ", " + segunda.Endereco };
        static IEnumerable<(string? Conta, FuncaoPasta Pasta)> Sugerir(Conta[] contas, string pasta, bool raiz,
            FuncaoPasta[] marcas, IEnumerable<string> autores) => autores
            .Select(autor => LeitorDePerfil.Sugerir(contas, pasta, raiz, marcas, autor))
            .Where(s => s.Conta != null).Select(s => (s.Conta, s.Funcao));
        var uma = new[] { primeira };
        Assert.Equal([("primeira", Enviados)], Sugerir(uma, "Sent", true, [Enviados], autores));
        Assert.Equal([("primeira", Rascunhos)], Sugerir(uma, "Rascunhos", true, [Rascunhos], autores));
        Assert.Equal([("primeira", Rascunhos)], Sugerir(uma, "MeuRascunho-primeira", true, [], autores));
        Assert.Equal([("primeira", Enviados)], Sugerir(uma, "Enviados-primeira", true, [], autores));
        Assert.Empty(Sugerir(uma, "Sent-arquivo-pessoal", true, [], autores));
        Assert.Empty(Sugerir(uma, "Arquivo", true, [], autores));
        Assert.Empty(Sugerir(uma, "Enviados-primeira", false, [], autores));
        Assert.Empty(Sugerir(uma, "Lixeira", true, [Lixeira, Enviados], autores));
        Assert.Empty(Sugerir(uma, "Ambígua", true, [Rascunhos, Enviados], autores));
        var ambas = new[] { primeira, segunda };
        string[] outros = [.. autores, "duplo@example.invalid"];
        Assert.Equal([("primeira", Enviados), ("segunda", Enviados)], Sugerir(ambas, "Sent", true, [Enviados], outros));
        Assert.Equal([("segunda", Enviados)], Sugerir(ambas, "Enviados-segunda", true, [], outros));
        Assert.Empty(Sugerir(ambas, "Enviados-outra-conta", true, [], outros));
        Assert.Empty(Sugerir([primeira, segunda with { Nome = "primeira" }], "Enviados-primeira", true, [], outros));
        Assert.Equal("INBOX.Sent", primeira.Pastas[Enviados]);
        Assert.Equal("INBOX.MeuRascunho", segunda.Pastas[Rascunhos]);
    }

    [Fact]
    public async Task MboxMaildirEEmLRecuperamSomenteOcorrenciaSelecionadaERecusamAlteracao()
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        const string marcador = "From - Sun Dec 20 11:10:00 2026\r\n";
        static string Dados(string id, string estado, string texto) =>
            $"X-Mozilla-Status: {estado}\r\nFrom: Ana <ana@exemplo.invalid>\r\nSubject: {id}\r\n" +
            $"Message-ID: <{id}@exemplo.invalid>\r\n\r\n{texto}\r\n";
        var um = Dados("primeira", "0001", ">From citado\r\n>>From outro");
        var dois = Dados("segunda", "0008", "fim");
        var tres = Dados("terceira", "0001", ">From intacto");
        const string pasta = "Mail/Local Folders/Enviados-Equipe";
        ensaio.Gravar(pasta, marcador + um + "\r\n" + marcador + dois);
        ensaio.Gravar("Mail/Local Folders/Templates/cur/123", Dados("modelo", "0001", "Texto"));
        ensaio.Gravar("manual.eml", tres);
        var originais = ensaio.Resumo(ensaio.Perfil);
        await using var central = ensaio.Abrir();
        var migrador = ensaio.Migrador;
        var relatorio = await migrador.ImportarAsync(central, null, default);
        Assert.Equal(4, relatorio.Pendentes.Length);
        var primeira = relatorio.Pendentes.Single(p => p.Assunto == "primeira");
        var segunda = relatorio.Pendentes.Single(p => p.Assunto == "segunda");
        var manual = relatorio.Pendentes.Single(p => p.Assunto == "terceira");
        Assert.Equal(Enviados, primeira.Funcao);
        Assert.Equal(Assert.Single(central.Opcoes.Contas).Id, primeira.ContaSugerida);
        Assert.Equal(Modelos, relatorio.Pendentes.Single(p => p.Assunto == "modelo").Funcao);
        Assert.Null(segunda.ContaSugerida);
        Assert.Null(manual.ContaSugerida);
        async Task<string> Texto(ItemLocal item)
        {
            using var destino = new MemoryStream();
            await migrador.SalvarLocalAsync(item, destino, default);
            return Encoding.UTF8.GetString(destino.ToArray());
        }
        Assert.Equal(um.Replace(">From ", "From ").TrimEnd(), (await Texto(primeira)).TrimEnd());
        Assert.Equal(dois.TrimEnd(), (await Texto(segunda)).TrimEnd());
        Assert.Equal(tres, await Texto(manual));
        await Assert.ThrowsAsync<InvalidDataException>(() => Texto(primeira with { Bytes = primeira.Bytes + 1 }));
        var caminho = Path.Combine(relatorio.Backup, "Perfil", pasta);
        using (var adulterar = File.OpenWrite(caminho)) adulterar.WriteByte(0);
        using var resultado = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(() => migrador.SalvarLocalAsync(primeira, resultado, default));
        Assert.Equal(0, resultado.Length);
        Assert.Equal(originais, ensaio.Resumo(ensaio.Perfil));
        Assert.Equal(0, ensaio.Sessoes);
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
