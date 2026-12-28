using System.Net;
using System.Net.Sockets;
using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Testes;

public sealed class RetornoGoogleTestes
{
    const string Estado = "estado-ficticio-unico";
    static HttpClient Navegador() => new(new HttpClientHandler
        { UseProxy = false, AllowAutoRedirect = false, UseCookies = false });

    [Fact]
    public async Task ApenasRetornoLocalUnicoComEstadoCorretoConcluiAAutorizacao()
    {
        using var retorno = new RetornoGoogle();
        var url = new Uri(retorno.Endereco);
        Assert.Equal("http", url.Scheme);
        Assert.Equal("127.0.0.1", url.Host);
        Assert.True(url.Port > 0);
        Assert.Equal("/", url.AbsolutePath);
        using var tempo = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = tempo.Token;
        var recebimento = retorno.ReceberAsync(Estado, ct);
        using var navegador = Navegador();
        var consulta = $"?state={Estado}&code=teste%2Fcodigo%2B123%3D&scope=exemplo";
        foreach (var (metodo, sufixo, host) in new (HttpMethod, string, string?)[]
        {
            (HttpMethod.Get, "favicon.ico", null),
            (HttpMethod.Post, consulta, null),
            (HttpMethod.Get, consulta, "host.invalid"),
            (HttpMethod.Get, "outra-rota" + consulta, null),
            (HttpMethod.Get, "?state=outra&code=teste", null),
            (HttpMethod.Get, "?code=teste", null),
            (HttpMethod.Get, $"?state={Estado}&code=", null),
            (HttpMethod.Get, $"?state={Estado}&code=teste%0A", null),
            (HttpMethod.Get, consulta + "&state=" + Estado, null),
            (HttpMethod.Get, consulta + "&%63ode=outro", null),
            (HttpMethod.Get, consulta + "&error=recusa", null),
            (HttpMethod.Get, "?error=recusa&state=outra", null)
        })
        {
            using var pedido = new HttpRequestMessage(metodo, retorno.Endereco + sufixo);
            if (host != null) pedido.Headers.Host = host;
            using var resposta = await navegador.SendAsync(pedido, ct);
            Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
            Assert.False(recebimento.IsCompleted);
        }
        using var aceita = await navegador.GetAsync(retorno.Endereco + consulta, ct);
        Assert.Equal(HttpStatusCode.OK, aceita.StatusCode);
        Assert.True(aceita.Headers.CacheControl?.NoStore);
        var texto = await aceita.Content.ReadAsStringAsync(ct);
        Assert.DoesNotContain(Estado, texto);
        Assert.DoesNotContain("teste", texto);
        Assert.Equal("teste/codigo+123=", await recebimento);
    }

    [Fact]
    public async Task RecusaComEstadoValidoNaoExpoeOsParametros()
    {
        using var retorno = new RetornoGoogle();
        using var navegador = Navegador();
        using var tempo = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var tarefa = retorno.ReceberAsync(Estado, tempo.Token);
        string texto = await navegador.GetStringAsync(retorno.Endereco + $"?state={Estado}&error=recusa-ficticia", tempo.Token);
        var erro = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => tarefa);
        Assert.DoesNotContain("recusa-ficticia", texto + erro.Message);
        Assert.DoesNotContain(Estado, texto + erro.Message);
    }

    [Fact]
    public async Task CancelamentoInterrompeTambemUmaConexaoSemResposta()
    {
        using var retorno = new RetornoGoogle();
        using var tempo = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var tarefa = retorno.ReceberAsync(Estado, tempo.Token);
        using var conexao = new TcpClient();
        await conexao.ConnectAsync(IPAddress.Loopback, new Uri(retorno.Endereco).Port, tempo.Token);
        await tempo.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tarefa.WaitAsync(TimeSpan.FromSeconds(2)));
    }
}
