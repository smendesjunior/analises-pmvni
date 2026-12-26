using System.Text;
using Pmvni.Correio.Instantaneas;

namespace Pmvni.Correio.Testes.Instantaneas;

public sealed class IrcTestes
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RegistroComSemSaslCanalPrivadoEInterrupcao(bool usarSenha)
    {
        using var lab = new ServidorInstantaneo();
        using var vida = CancellationTokenSource.CreateLinkedTokenSource(lab.Ct);
        var servidor = lab.AtenderAsync(async tcp =>
        {
            await using var tls = await lab.TlsAsync(tcp);
            if (usarSenha) Assert.Equal("CAP LS 302", await lab.AteAsync(tls));
            Assert.Equal("NICK ana", await lab.AteAsync(tls));
            Assert.Equal("USER ana 0 * :ana", await lab.AteAsync(tls));
            if (usarSenha)
            {
                await lab.EscreverAsync(tls, ":srv CAP * LS :multi-prefix sasl=PLAIN\r\n");
                Assert.Equal("CAP REQ :sasl", await lab.AteAsync(tls));
                await lab.EscreverAsync(tls, ":srv CAP * ACK :sasl\r\n");
                Assert.Equal("AUTHENTICATE PLAIN", await lab.AteAsync(tls));
                await lab.EscreverAsync(tls, "AUTHENTICATE +\r\n");
                string resposta = await lab.AteAsync(tls);
                Assert.StartsWith("AUTHENTICATE ", resposta);
                Assert.Equal("\0ana\0teste", Encoding.UTF8.GetString(Convert.FromBase64String(resposta[13..])));
                await lab.EscreverAsync(tls, ":srv 903 ana :OK\r\n");
                Assert.Equal("CAP END", await lab.AteAsync(tls));
            }
            await lab.EscreverAsync(tls, ":srv 001 ana :Olá\r\nPING :registro\r\n");
            var comandos = new[] { await lab.AteAsync(tls), await lab.AteAsync(tls) };
            Assert.Contains("PONG :registro", comandos);
            Assert.Contains("JOIN #teste", comandos);
            await lab.EscreverAsync(tls, ":ana!a@chat.invalid JOIN :#teste\r\n:bia!b@chat.invalid PRIVMSG #teste :Olá!\r\n");
            Assert.Equal("PRIVMSG #teste :Oi, Bia", await lab.AteAsync(tls));
            await lab.EscreverAsync(tls, "@time=agora :bia!b@chat.invalid PRIVMSG ana :Privada\r\n");
            Assert.Equal("PRIVMSG bia :Recebida", await lab.AteAsync(tls));
            Assert.Equal("PART #teste", await lab.AteAsync(tls));
            try { Assert.Equal(0, await tls.ReadAsync(new byte[1], lab.Ct)); }
            catch (IOException) { }
        });
        var perfil = lab.Perfil(ProtocoloConversa.Irc);
        await using var sessao = await SessaoInstantanea.LaboratorioAsync(perfil, usarSenha ? "teste" : "", lab.Sha256, vida.Token);
        await using var ler = sessao.ReceberAsync(vida.Token).GetAsyncEnumerator();
        await sessao.SalaAsync("#teste", true, lab.Ct);
        Assert.True(await ler.MoveNextAsync());
        Assert.Equal(TipoLinha.Presenca, ler.Current.Tipo);
        Assert.True(await ler.MoveNextAsync());
        Assert.Equal(("bia", "#teste", "Olá!", true), (ler.Current.Autor, ler.Current.Destino, ler.Current.Texto, ler.Current.Sala));
        await Assert.ThrowsAsync<ArgumentException>(() => sessao.EnviarAsync("#teste", "texto\r\nQUIT", true, lab.Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => sessao.EnviarAsync("#teste", new string('ç', 256), true, lab.Ct));
        await sessao.EnviarAsync("#teste", "Oi, Bia", true, lab.Ct);
        Assert.True(await ler.MoveNextAsync());
        Assert.Equal(("bia", "Privada", false), (ler.Current.Destino, ler.Current.Texto, ler.Current.Sala));
        await sessao.EnviarAsync("bia", "Recebida", false, lab.Ct);
        await sessao.SalaAsync("#teste", false, lab.Ct);
        vida.Cancel();
        await servidor;
    }

    [Fact]
    public async Task QuedaEncerraALeituraEReabrirNaoRepeteMensagemAnterior()
    {
        using var lab = new ServidorInstantaneo();
        var perfil = lab.Perfil(ProtocoloConversa.Irc);
        Task AtenderAsync(string esperado) => lab.AtenderAsync(async tcp =>
        {
            await using var tls = await lab.TlsAsync(tcp);
            Assert.Equal("NICK ana", await lab.AteAsync(tls));
            Assert.Equal("USER ana 0 * :ana", await lab.AteAsync(tls));
            await lab.EscreverAsync(tls, ":srv 001 ana :Olá\r\n");
            Assert.Equal("PRIVMSG bia :" + esperado, await lab.AteAsync(tls));
            // Simular queda após receber o texto, sem confirmação da entrega.
        });
        var primeira = AtenderAsync("Inicial");
        await using (var sessao = await SessaoInstantanea.LaboratorioAsync(perfil, "", lab.Sha256, lab.Ct))
        {
            await using var leitor = sessao.ReceberAsync(lab.Ct).GetAsyncEnumerator();
            await sessao.EnviarAsync("bia", "Inicial", false, lab.Ct);
            await primeira;
            await Assert.ThrowsAnyAsync<IOException>(() => leitor.MoveNextAsync().AsTask());
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                sessao.EnviarAsync("bia", "Após queda", false, lab.Ct));
        }
        var segunda = AtenderAsync("Novo texto");
        await using var reconexao = await SessaoInstantanea.LaboratorioAsync(perfil, "", lab.Sha256, lab.Ct);
        await reconexao.EnviarAsync("bia", "Novo texto", false, lab.Ct);
        await segunda;
    }

    [Fact]
    public async Task CertificadoInvalidoOuHostNaoLocalNaoAceitamExcecao()
    {
        using var lab = new ServidorInstantaneo();
        var perfil = lab.Perfil(ProtocoloConversa.Irc);
        await Assert.ThrowsAsync<ArgumentException>(() => SessaoInstantanea.LaboratorioAsync(
            perfil with { Servidor = perfil.Servidor with { Host = "fora.invalid" } }, "", lab.Sha256, lab.Ct));
        var servidor = lab.AtenderAsync(async tcp =>
        {
            try
            {
                await using var tls = await lab.TlsAsync(tcp);
                Assert.Equal(0, await tls.ReadAsync(new byte[1], lab.Ct));
            }
            catch (Exception ex) when (ex is System.Security.Authentication.AuthenticationException or IOException) { }
        });
        await Assert.ThrowsAsync<System.Security.Authentication.AuthenticationException>(() =>
            SessaoInstantanea.LaboratorioAsync(perfil, "", new string('0', 64), lab.Ct));
        await servidor;
    }
}
