using System.Net;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pmvni.Correio.Instantaneas;
using Pmvni.Correio.Testes.Instantaneas;
using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Testes;

public sealed class OAuthCorreioTestes
{
    const string Aplicativo = "11111111-2222-3333-4444-555555555555";
    const string Microsoft = "https://login.microsoftonline.com/common/oauth2/v2.0/";
    const string Google = "https://oauth2.googleapis.com/token";
    const string ClienteGoogle = "111111111111-editor-ficticio.apps.googleusercontent.com";
    const string Escopo = "https://outlook.office.com/IMAP.AccessAsUser.All https://outlook.office.com/SMTP.Send offline_access";
    const string Codigo = """
        {"device_code":"dispositivo-ficticio","user_code":"ABCD-1234","verification_uri":"https://microsoft.com/devicelogin","expires_in":900,"interval":7}
        """;
    const string Sucesso = """
        {"access_token":"novo-acesso","expires_in":3600,"refresh_token":"nova-chave","token_type":"Bearer"}
        """;
    static Conta Conta(bool microsoft = true)
    {
        const string identidade = "ana@teste.invalid";
        return new Conta("ensaio", identidade,
            new(microsoft ? "outlook.office365.com" : "imap.gmail.com", 993, identidade, Tls.Direto, Autenticacao.OAuth2),
            new(microsoft ? "smtp-mail.outlook.com" : "smtp.gmail.com", 587, identidade, Tls.StartTls, Autenticacao.OAuth2));
    }

    // Substitui o manipulador final do HttpClient. Nenhuma consulta DNS ou conexão externa é possível.
    sealed class Provedor(Func<int, string, Dictionary<string, string>, (HttpStatusCode Status, string Dados)> responder)
        : HttpMessageHandler
    {
        int chamadas;
        internal int Chamadas => chamadas;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage requisicao, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Assert.Equal(HttpMethod.Post, requisicao.Method);
            Assert.Equal("application/x-www-form-urlencoded", requisicao.Content?.Headers.ContentType?.MediaType);
            Assert.Null(requisicao.Headers.Authorization);
            var uri = requisicao.RequestUri!;
            Assert.Equal("https", uri.Scheme);
            Assert.Equal("", uri.Query);
            var dados = await requisicao.Content!.ReadAsStringAsync(ct);
            var itens = dados.Split('&').Select(i => i.Split('=', 2))
                .ToDictionary(i => WebUtility.UrlDecode(i[0]), i => WebUtility.UrlDecode(i[1]));
            var retorno = responder(Interlocked.Increment(ref chamadas), uri.AbsoluteUri, itens);
            return new HttpResponseMessage(retorno.Status)
            {
                Content = new StringContent(retorno.Dados, Encoding.UTF8, "application/json")
            };
        }
    }

    sealed class Relogio : TimeProvider
    {
        DateTimeOffset agora = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
        internal List<int> Esperas { get; } = [];
        public override DateTimeOffset GetUtcNow() => agora;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Assert.Equal(Timeout.InfiniteTimeSpan, period);
            Esperas.Add((int)dueTime.TotalSeconds);
            agora += dueTime;
            return new Timer(callback, state, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        }
    }

    [Theory]
    [InlineData("abcd efgh ijkl mnop", "abcdefghijklmnop")]
    [InlineData("abcd\u00a0efgh\u2009ijkl\u202fmnop", "abcdefghijklmnop")]
    [InlineData("abcdefghijklmnop", "abcdefghijklmnop")]
    [InlineData("123", null)]
    [InlineData("abcd efgh ijkl mnop q", null)]
    [InlineData("abcd efgh ijkl mno+", null)]
    public void SenhaDeAppDoGmailAceitaGruposERejeitaTextoInvalido(string texto, string? esperado) =>
        Assert.Equal(esperado, OAuthCorreio.SenhaDeAppGoogle(texto));

    [Fact]
    public async Task GoogleIntegradoValidaOrigemEReutilizaCadastroProtegidoSemKitOuRede()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var temporarios = new Temporarios();
        var arquivo = Path.Combine(temporarios.Pasta, "rede.json");
        var pasta = Path.Combine(temporarios.Pasta, "privado");
        var normal = JsonSerializer.SerializeToUtf8Bytes(new { installed = new
        {
            client_id = ClienteGoogle, client_secret = "segredo-ficticio"
        } });
        var hash = Convert.ToHexString(SHA256.HashData(normal));
        Task<CadastroGoogle?> Ler(string? novo = null) =>
            CadastroGoogle.IntegradoAsync(arquivo, novo ?? hash, pasta, CancellationToken.None);
        Assert.Null(await Ler());
        File.WriteAllBytes(arquivo, [.. normal, 32]);
        Assert.Null(await Ler());
        File.WriteAllBytes(arquivo, normal);
        var esperado = new CadastroGoogle(ClienteGoogle, "segredo-ficticio");
        Assert.Equal(esperado, await Ler());
        var protegido = Assert.Single(Directory.GetFiles(pasta));
        Assert.EndsWith(".dpapi", protegido);
        Assert.DoesNotContain("segredo-ficticio", Encoding.UTF8.GetString(File.ReadAllBytes(protegido)));
        File.Delete(arquivo);
        Assert.Equal(esperado, await Ler());
        Assert.Null(await Ler(new string('0', 64)));
        File.WriteAllBytes(protegido, [0, 1, 2]);
        Assert.Null(await Ler());
        File.WriteAllBytes(arquivo, normal);
        Assert.Equal(esperado, await Ler());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CadastroGoogle.IntegradoAsync(arquivo, hash, pasta, new CancellationToken(true)));
    }

    [Fact]
    public async Task GoogleSemUnidadeMapeadaConfereOCadastroAlternativoEReparaAConfiguracao()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var temporarios = new Temporarios();
        string Caminho(string nome) => Path.Combine(temporarios.Pasta, nome);
        var local = Caminho("instalacao.json");
        var servidor = Caminho("servidor.json");
        var pasta = Caminho("cofre");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { installed = new
        {
            client_id = ClienteGoogle, client_secret = "segredo-ficticio"
        } });
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        string[] fontes = [Caminho("desconectada"), Caminho("divergente.json"), servidor];
        Task<CadastroGoogle?> Ler(string id = "", string? ambiente = null) =>
            CadastroGoogle.CarregarAsync(id, "", ambiente, local, Caminho("perfil.json"), fontes, hash, pasta, default);
        File.WriteAllText(local, "{");
        File.WriteAllBytes(fontes[1], [.. bytes, 32]);
        Assert.Null(await Ler());
        File.WriteAllBytes(servidor, bytes);
        var esperado = new CadastroGoogle(ClienteGoogle, "segredo-ficticio");
        Assert.Equal(esperado, await Ler());
        File.Delete(servidor);
        Assert.Equal(esperado, await Ler(ambiente: ClienteGoogle));
        Assert.Equal(esperado, await Ler(ambiente: "valor-antigo-incompleto"));
        Assert.Null(await Ler("invalido"));
        const string outro = "12345-outro.apps.googleusercontent.com";
        Assert.Equal(new CadastroGoogle(outro, ""), await Ler(outro));
        Assert.Equal(new CadastroGoogle(outro, ""), await Ler(ambiente: outro));
    }

    [Fact]
    public void CadastroDesktopUsaConfiguracaoDaEstacaoOuDoUsuarioSemImportarDestinos()
    {
        using var temporarios = new Temporarios();
        var pc = Path.Combine(temporarios.Pasta, "estacao.json");
        var usuario = Path.Combine(temporarios.Pasta, "usuario.json");
        CadastroGoogle? Ler(string? ambiente = null) => CadastroGoogle.Resolver("", "", ambiente, pc, usuario);
        Assert.Null(Ler());
        File.WriteAllText(usuario, JsonSerializer.Serialize(new { installed = new
        {
            client_id = ClienteGoogle, client_secret = "aplicativo-ficticio",
            token_uri = "https://outro.invalid", redirect_uris = new[] { "https://outro.invalid" }
        } }));
        var pessoal = Assert.IsType<CadastroGoogle>(Ler());
        Assert.Equal(new CadastroGoogle(ClienteGoogle, "aplicativo-ficticio"), pessoal);
        Assert.DoesNotContain("aplicativo-ficticio", pessoal.ToString());
        const string outro = "2222222-estacao.apps.googleusercontent.com";
        File.WriteAllText(pc, JsonSerializer.Serialize(new { installed = new { client_id = outro } }));
        Assert.Equal(new CadastroGoogle(outro, ""), Ler());
        Assert.Equal(new CadastroGoogle(ClienteGoogle, ""), Ler(ClienteGoogle));
        Assert.Equal(new CadastroGoogle(ClienteGoogle, "manual"), CadastroGoogle.Resolver(ClienteGoogle, "manual", outro, pc, usuario));
        File.WriteAllText(pc, JsonSerializer.Serialize(new { web = new { client_id = outro } }));
        Assert.Null(Ler());
        File.WriteAllText(pc, "{");
        Assert.Null(Ler());
        File.WriteAllText(pc, new string('a', 65537));
        Assert.Null(Ler());
        Assert.Null(Ler("cadastro-invalido"));
    }

    [Fact]
    public async Task GoogleAutorizaComPkceNoNavegadorERenovaSemSegredosNaUrl()
    {
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var navegador = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
        Dictionary<string, string> consulta = [];
        Task<string>? pagina = null;
        Task<bool> Abrir(Uri url)
        {
            Assert.Equal("https://accounts.google.com/o/oauth2/v2/auth", url.GetLeftPart(UriPartial.Path));
            consulta = url.Query[1..].Split('&').Select(p => p.Split('=', 2))
                .ToDictionary(p => p[0], p => WebUtility.UrlDecode(p[1]));
            Assert.Equal("code", consulta["response_type"]);
            Assert.Equal(ClienteGoogle, consulta["client_id"]);
            Assert.Equal("https://mail.google.com/", consulta["scope"]);
            Assert.Equal("S256", consulta["code_challenge_method"]);
            Assert.Equal("offline", consulta["access_type"]);
            Assert.Equal("consent", consulta["prompt"]);
            Assert.Equal(43, consulta["state"].Length);
            Assert.DoesNotContain("segredo-ficticio", url.AbsoluteUri);
            Assert.DoesNotContain("code_verifier", consulta.Keys);
            var retorno = new Uri(consulta["redirect_uri"]);
            Assert.Equal("127.0.0.1", retorno.Host);
            pagina = navegador.GetStringAsync(retorno.AbsoluteUri + "?code=teste%2Bcodigo&state=" + consulta["state"], prazo.Token);
            return Task.FromResult(true);
        }
        using var provedor = new Provedor((numero, uri, campos) =>
        {
            Assert.Equal(Google, uri);
            Assert.Equal(ClienteGoogle, campos["client_id"]);
            Assert.Equal("segredo-ficticio", campos["client_secret"]);
            if (numero == 1)
            {
                Assert.Equal("authorization_code", campos["grant_type"]);
                Assert.Equal("teste+codigo", campos["code"]);
                Assert.Equal(consulta["redirect_uri"], campos["redirect_uri"]);
                Assert.Equal(consulta["code_challenge"], Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(campos["code_verifier"]))));
            }
            else
            {
                Assert.Equal("refresh_token", campos["grant_type"]);
                Assert.Equal("nova-chave", campos["refresh_token"]);
            }
            return (HttpStatusCode.OK, Sucesso);
        });
        using var http = new HttpClient(provedor);
        var conta = Conta(false);
        var acesso = await OAuthCorreio.GoogleAsync(conta, ClienteGoogle, "segredo-ficticio", Abrir, prazo.Token, http);
        Assert.DoesNotContain("teste", await pagina!);
        Assert.Equal("novo-acesso", acesso.Imap);
        Assert.Equal(acesso.Smtp, acesso.Imap);
        await OAuthCorreio.RenovarAsync(conta, acesso.Renovar!, http, prazo.Token);
        Assert.Equal(2, provedor.Chamadas);
    }

    [Fact]
    public async Task GoogleNaoAbreNavegadorParaConfiguracaoAlheiaNemUsaCodigoAposCancelamento()
    {
        var google = Conta(false);
        Task<bool> NaoAbrir(Uri _) => throw new InvalidOperationException("A validação falhou.");
        foreach (var conta in new[] { Conta(),
            google with { Smtp = google.Smtp with { Host = "smtp.gmail.com.teste.invalid" } },
            google with { Smtp = google.Smtp with { Usuario = "outro" } },
            google with { Imap = google.Imap with { Autenticacao = Autenticacao.Senha } } })
            await Assert.ThrowsAsync<ArgumentException>(() => OAuthCorreio.GoogleAsync(conta, ClienteGoogle, "", NaoAbrir, default));
        await Assert.ThrowsAsync<ArgumentException>(() => OAuthCorreio.GoogleAsync(google, ClienteGoogle + ".invalid", "", NaoAbrir, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => OAuthCorreio.GoogleAsync(google, ClienteGoogle, "", NaoAbrir,
            new CancellationToken(true)));
    }

    [Fact]
    public async Task DispositivoEsperaAntesDeConsultarEDesaceleraAteReceberAutorizacaoOffline()
    {
        var relogio = new Relogio();
        using var provedor = new Provedor((numero, uri, dados) =>
        {
            Assert.Equal(Aplicativo, dados["client_id"]);
            Assert.DoesNotContain("client_secret", dados.Keys);
            if (numero == 1)
            {
                Assert.Equal(Microsoft + "devicecode", uri);
                Assert.Equal(Escopo, dados["scope"]);
                return (HttpStatusCode.OK, Codigo);
            }
            Assert.Equal(Microsoft + "token", uri);
            Assert.Equal("urn:ietf:params:oauth:grant-type:device_code", dados["grant_type"]);
            Assert.Equal("dispositivo-ficticio", dados["device_code"]);
            Assert.DoesNotContain("user_code", dados.Keys);
            Assert.Equal(numero - 1, relogio.Esperas.Count);
            return numero switch
            {
                2 => (HttpStatusCode.BadRequest, """{"error":"authorization_pending"}"""),
                3 => (HttpStatusCode.BadRequest, """{"error":"slow_down"}"""),
                4 => (HttpStatusCode.BadRequest, """{"error":"authorization_pending"}"""),
                5 => (HttpStatusCode.OK, Sucesso),
                _ => throw new InvalidOperationException()
            };
        });
        using var cliente = new HttpClient(provedor);
        var acesso = await OAuthCorreio.MicrosoftAsync(Conta(), Aplicativo, (codigo, _) =>
        {
            Assert.Equal("ABCD-1234", codigo.Codigo);
            Assert.Equal("https://microsoft.com/devicelogin", codigo.Endereco.AbsoluteUri);
            Assert.Equal(relogio.GetUtcNow().AddSeconds(900), codigo.Expira);
            Assert.DoesNotContain(codigo.Codigo, codigo.ToString());
            return Task.FromResult(true);
        }, cliente, relogio, default);
        Assert.Equal([7, 7, 12, 12], relogio.Esperas);
        Assert.Equal(5, provedor.Chamadas);
        Assert.Equal("novo-acesso", acesso.Imap);
        Assert.Equal(acesso.Imap, acesso.Smtp);
        Assert.Equal("nova-chave", acesso.Renovar!.RefreshToken);
        Assert.Equal(relogio.GetUtcNow().AddHours(1), acesso.Renovar.Vence);
        Assert.DoesNotContain(acesso.Imap, acesso.ToString());
        Assert.DoesNotContain(acesso.Renovar.RefreshToken, acesso.Renovar.ToString());
    }

    [Theory]
    [InlineData("http://microsoft.com/devicelogin")]
    [InlineData("https://microsoft.com.teste.invalid/devicelogin")]
    [InlineData("https://teste.invalid@microsoft.com/devicelogin")]
    [InlineData("https://microsoft.com:8181/devicelogin")]
    [InlineData("https://microsoft.com/devicelogin?token=privado")]
    public async Task NaoApresentaEnderecoDeValidacaoSuspeito(string url)
    {
        using var provedor = new Provedor((_, _, _) => (HttpStatusCode.OK, Codigo.Replace("https://microsoft.com/devicelogin", url)));
        using var cliente = new HttpClient(provedor);
        await Assert.ThrowsAsync<InvalidOperationException>(() => OAuthCorreio.MicrosoftAsync(Conta(), Aplicativo,
            (_, _) => throw new Exception("Não deveria apresentar o código."), cliente, new Relogio(), default));
        Assert.Equal(1, provedor.Chamadas);
    }

    [Fact]
    public async Task ExpiracaoCancelamentoENegativaInterrompemAEspera()
    {
        using var provedor = new Provedor((numero, _, _) => numero switch
        {
            1 => (HttpStatusCode.OK, Codigo.Replace("900", "6")),
            2 or 3 or 4 => (HttpStatusCode.OK, Codigo),
            5 => (HttpStatusCode.BadRequest, """{"error":"access_denied","error_description":"dado-privado"}"""),
            _ => throw new InvalidOperationException("Consulta adicional")
        });
        using var cliente = new HttpClient(provedor);
        var relogio = new Relogio();
        Task<Autorizacao> Iniciar(bool aceitar, CancellationToken ct = default, Action? cancelar = null) =>
            OAuthCorreio.MicrosoftAsync(Conta(), Aplicativo, (_, _) =>
            {
                cancelar?.Invoke();
                return Task.FromResult(aceitar);
            }, cliente, relogio, ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Iniciar(true));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Iniciar(false));
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Iniciar(true, cts.Token, cts.Cancel));
        var erro = await Assert.ThrowsAsync<InvalidOperationException>(() => Iniciar(true));
        Assert.DoesNotContain("dado-privado", erro.ToString());
        Assert.Equal([7], relogio.Esperas);
        Assert.Equal(5, provedor.Chamadas);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RenovacaoUsaSomenteEndpointOficialERotacionaChaveQuandoInformada(bool microsoft)
    {
        using var provedor = new Provedor((numero, uri, dados) =>
        {
            Assert.Equal(microsoft ? Microsoft + "token" : Google, uri);
            Assert.Equal(Aplicativo, dados["client_id"]);
            Assert.Equal("refresh_token", dados["grant_type"]);
            Assert.Equal(numero == 1 ? "chave+inicial&=" : "nova-chave", dados["refresh_token"]);
            if (microsoft)
            {
                Assert.DoesNotContain("client_secret", dados.Keys);
                Assert.Equal(Escopo, dados["scope"]);
            }
            else Assert.Equal("segredo-ficticio", dados["client_secret"]);
            return (HttpStatusCode.OK, numero == 1 ? Sucesso : """{"access_token":"outra","expires_in":3600}""");
        });
        using var cliente = new HttpClient(provedor);
        var inicial = new Renovacao(Aplicativo, "chave+inicial&=", default, "segredo-ficticio");
        var antes = DateTimeOffset.UtcNow;
        var novo = await OAuthCorreio.RenovarAsync(Conta(microsoft), inicial, cliente, default);
        var proximo = await OAuthCorreio.RenovarAsync(Conta(microsoft), novo.Renovar!, cliente, default);
        Assert.Equal("outra", proximo.Imap);
        Assert.Equal(proximo.Imap, proximo.Smtp);
        Assert.Equal("nova-chave", proximo.Renovar!.RefreshToken);
        Assert.InRange(proximo.Renovar.Vence, antes.AddHours(1), DateTimeOffset.UtcNow.AddHours(1));
    }

    [Theory]
    [InlineData(302, Sucesso)]
    [InlineData(400, Sucesso)]
    [InlineData(503, "dado-privado")]
    [InlineData(200, "<html>dado-privado</html>")]
    [InlineData(400, """{"error":"invalid_grant","error_description":"dado-privado"}""")]
    [InlineData(200, """{"access_token":" ","expires_in":3600}""")]
    [InlineData(200, """{"access_token":"dado-privado","expires_in":0}""")]
    [InlineData(200, """{"access_token":"dado-privado","expires_in":"3600"}""")]
    [InlineData(200, """{"access_token":"dado-privado","expires_in":10,"refresh_token":""}""")]
    [InlineData(200, """{"access_token":"dado-privado","expires_in":10,"token_type":"Outro"}""")]
    public async Task NuncaUsaRespostaInvalidaNemRepassaSegredos(int status, string corpo)
    {
        using var provedor = new Provedor((_, _, _) => ((HttpStatusCode)status, corpo));
        using var cliente = new HttpClient(provedor);
        var erro = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OAuthCorreio.RenovarAsync(Conta(), new(Aplicativo, "chave-ficticia", default), cliente, default));
        Assert.DoesNotContain("dado-privado", erro.ToString());
        Assert.DoesNotContain("chave-ficticia", erro.ToString());
    }

    [Fact]
    public async Task QuedaDeRedeNaRenovacaoGeraErroRecuperavelPeloMonitor()
    {
        using var provedor = new Provedor((n, _, _) => n == 1
            ? throw new HttpRequestException("dado-privado")
            : (HttpStatusCode.OK, Sucesso));
        using var cliente = new HttpClient(provedor);
        var inicial = new Renovacao(Aplicativo, "chave-ficticia", default);
        var erro = await Assert.ThrowsAsync<IOException>(() =>
            OAuthCorreio.RenovarAsync(Conta(), inicial, cliente, default));
        Assert.DoesNotContain("dado-privado", erro.ToString());
        var acesso = await OAuthCorreio.RenovarAsync(Conta(), inicial, cliente, default);
        Assert.Equal("novo-acesso", acesso.Imap);
        Assert.Equal(2, provedor.Chamadas);
    }

    [Fact]
    public async Task RejeitaParesDeHostDivergentesESenhaAntesDaRede()
    {
        using var provedor = new Provedor((_, _, _) => throw new Exception("Requisição indevida."));
        using var cliente = new HttpClient(provedor);
        var a = Conta();
        var b = Conta(false);
        foreach (var conta in new[]
        {
            a with { Smtp = b.Smtp }, a with { Imap = b.Imap },
            b with { Smtp = b.Smtp with { Host = "smtp.gmail.com.teste.invalid" } },
            a with { Imap = a.Imap with { Autenticacao = Autenticacao.Senha } }
        })
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                OAuthCorreio.RenovarAsync(conta, new(Aplicativo, "chave", default), cliente, default));
            await Assert.ThrowsAsync<ArgumentException>(() => OAuthCorreio.MicrosoftAsync(conta, Aplicativo,
                (_, _) => Task.FromResult(false), cliente, new Relogio(), default));
        }
        Assert.Equal(0, provedor.Chamadas);
    }

    [Fact]
    public async Task DuasReconexoesCompartilhamUmaRenovacaoPersistidaEEsquecidaPeloUsuario()
    {
        using var pasta = new Temporarios();
        using var provedor = new Provedor((numero, uri, dados) =>
        {
            Assert.Equal(1, numero);
            Assert.Equal(Microsoft + "token", uri);
            Assert.Equal("renovar", dados["refresh_token"]);
            return (HttpStatusCode.OK, Sucesso);
        });
        using var cliente = new HttpClient(provedor);
        Func<bool, CancellationToken, Task<string>> credencial = null!;
        CentralCorreio Abrir() => new(new CofreCorreio(pasta.Pasta), (conta, pedir) =>
        {
            credencial = pedir;
            return new ServidorEmMemoria { Conta = conta };
        })
        {
            Renovar = (conta, dados, ct) => OAuthCorreio.RenovarAsync(conta, dados, cliente, ct)
        };
        var conta = Conta();
        await using (var central = Abrir())
        {
            await central.SalvarContaAsync(conta, new Autorizacao("expirado", "expirado")
            {
                Renovar = new(Aplicativo, "renovar", DateTimeOffset.UtcNow.AddSeconds(10))
            }, default);
            var ambos = await Task.WhenAll(credencial(false, default), credencial(true, default));
            Assert.All(ambos, token => Assert.Equal("novo-acesso", token));
            Assert.DoesNotContain("novo-acesso", JsonSerializer.Serialize(central.Opcoes));
        }
        foreach (string arquivo in Directory.EnumerateFiles(pasta.Pasta))
        {
            var dados = await File.ReadAllBytesAsync(arquivo);
            Assert.Equal(-1, dados.AsSpan().IndexOf("novo-acesso"u8));
            Assert.Equal(-1, dados.AsSpan().IndexOf("nova-chave"u8));
        }
        await using (var central = Abrir())
        {
            await central.IniciarAsync(default);
            Assert.Equal("novo-acesso", await credencial(false, default));
            Assert.Equal("novo-acesso", await credencial(true, default));
            await central.EsquecerCredencialAsync(conta, default);
            Assert.False(central.Ativa(conta.Id));
            await Assert.ThrowsAsync<InvalidOperationException>(() => central.SalvarContaAsync(conta, null, default));
        }
        Assert.Equal(1, provedor.Chamadas);
    }

    [Theory]
    [InlineData("XOAUTH2")]
    [InlineData("OAUTHBEARER")]
    public async Task MailKitRealUsaSomenteOTokenAtualEmDuasConexoesImapESmtpTls(string mecanismo)
    {
        using var provedor = new Provedor((n, _, campos) =>
        {
            Assert.Equal(n == 1 ? "inicial" : "nova-chave", campos["refresh_token"]);
            return (HttpStatusCode.OK, Sucesso.Replace("novo-acesso", "acesso-" + n));
        });
        using var cliente = new HttpClient(provedor);
        using var lab = new ServidorInstantaneo();
        var servidor = lab.Perfil(ProtocoloConversa.Irc).Servidor with
        {
            Usuario = "ana@teste.invalid", Autenticacao = Autenticacao.OAuth2
        };
        var conta = Conta() with { Imap = servidor, Smtp = servidor };
        var renovacao = new Renovacao(Aplicativo, "inicial", default);
        for (int i = 1; i <= 2; i++)
        {
            var acesso = await OAuthCorreio.RenovarAsync(Conta(), renovacao, cliente, lab.Ct);
            renovacao = acesso.Renovar!;
            void Conferir(string base64)
            {
                var texto = Encoding.UTF8.GetString(Convert.FromBase64String(base64));
                Assert.Contains($"auth=Bearer acesso-{i}\u0001", texto);
                Assert.DoesNotContain("nova-chave", texto);
                if (mecanismo == "XOAUTH2") Assert.StartsWith("user=ana@teste.invalid\u0001", texto);
            }

            var imap = lab.AtenderAsync(async tcp =>
            {
                await using var tls = await lab.TlsAsync(tcp);
                var smtp = lab.AtenderAsync(async envio =>
                {
                    await using var canal = await lab.TlsAsync(envio);
                    await lab.EscreverAsync(canal, "220 teste.invalid ESMTP\r\n");
                    Assert.StartsWith("EHLO ", await lab.AteAsync(canal));
                    await lab.EscreverAsync(canal, $"250-teste.invalid\r\n250 AUTH {mecanismo}\r\n");
                    var auth = await lab.AteAsync(canal);
                    Assert.StartsWith($"AUTH {mecanismo} ", auth);
                    Conferir(auth.Split(' ')[2]);
                    await lab.EscreverAsync(canal, "235 2.7.0 OK\r\n");
                    Assert.Equal("QUIT", await lab.AteAsync(canal));
                    await lab.EscreverAsync(canal, "221 2.0.0 Encerrado\r\n");
                });
                var recursos = $"IMAP4rev1 NAMESPACE SASL-IR AUTH={mecanismo}";
                await lab.EscreverAsync(tls, $"* OK [CAPABILITY {recursos}] teste.invalid\r\n");
                bool autenticado = false;
                while (true)
                {
                    var linha = await lab.AteAsync(tls);
                    var partes = linha.Split(' ');
                    string tag = partes[0];
                    string resposta = tag + " OK concluido\r\n";
                    switch (partes[1])
                    {
                        case "CAPABILITY":
                            resposta = "* CAPABILITY " + recursos + "\r\n" + resposta;
                            break;
                        case "AUTHENTICATE":
                            Assert.Equal(mecanismo, partes[2]);
                            Conferir(partes[3]);
                            autenticado = true;
                            resposta = $"{tag} OK [CAPABILITY {recursos}] autenticado\r\n";
                            break;
                        case "NAMESPACE":
                            resposta = "* NAMESPACE ((\"\" \"/\")) NIL NIL\r\n" + resposta;
                            break;
                        case "LIST":
                            resposta = "* LIST (\\HasNoChildren) \"/\" \"INBOX\"\r\n" + resposta;
                            break;
                        case "NOOP":
                            Assert.True(autenticado);
                            break;
                        case "LOGOUT":
                            await lab.EscreverAsync(tls, "* BYE Encerrando\r\n" + resposta);
                            await smtp;
                            return;
                        default: throw new InvalidOperationException("Comando IMAP inesperado · " + partes[1]);
                    }
                    await lab.EscreverAsync(tls, resposta);
                }
            });
            await using (var remoto = CorreioMailKit.CriarLaboratorio(conta, acesso.Imap, lab.Sha256))
                await remoto.TestarAsync(lab.Ct);
            await imap;
        }
        Assert.Equal(2, provedor.Chamadas);
    }
}
