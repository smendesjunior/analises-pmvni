using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Pmvni.Correio.Agenda;

namespace Pmvni.Correio.Testes.Agenda;

public class ClienteAgendaDavTestes
{
    sealed class Simulador(Func<HttpRequestMessage, int, HttpResponseMessage> executar) : HttpMessageHandler
    {
        public int Chamadas { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Assert.Equal("https", pedido.RequestUri?.Scheme);
            Assert.Equal("teste.invalid", pedido.RequestUri?.Host);
            Assert.StartsWith("/dados/", pedido.RequestUri?.AbsolutePath);
            return Task.FromResult(executar(pedido, ++Chamadas));
        }
    }

    static readonly ProvedorCorreio Provedor = new("abc", TipoProvedor.CardDav, "Equipe", "https://teste.invalid/dados", "leitor", "a", true);
    static Preferencias Dados(ProvedorCorreio? provedor = null) => new()
    {
        Contas = [new("a", "a@exemplo.invalid", new("imap.invalid", 993, "a"), new("smtp.invalid", 465, "a"))],
        Provedores = [provedor ?? Provedor],
        Pessoas = [new("b", "Outra conta", "b@exemplo.invalid")]
    };

    static HttpResponseMessage Resposta(string conteudo, HttpStatusCode status = HttpStatusCode.OK, string? etag = null)
    {
        var resposta = new HttpResponseMessage(status) { Content = new StringContent(conteudo) };
        if (etag != null) resposta.Headers.ETag = EntityTagHeaderValue.Parse(etag);
        return resposta;
    }

    static HttpResponseMessage Indice(params string[] hrefs) => Resposta(
        "<d:multistatus xmlns:d='DAV:'><d:response><d:href>/dados/</d:href></d:response>" +
        string.Concat(hrefs.Select(href => "<d:response><d:href>" + href + "</d:href><d:propstat><d:prop>" +
            "<d:getetag>\"abc\"</d:getetag></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>")) +
        "</d:multistatus>", HttpStatusCode.MultiStatus);
    const string Cartao = "BEGIN:VCARD\r\nVERSION:4.0\r\nUID:123\r\nFN:Teste\r\nEMAIL:p@exemplo.invalid\r\nEND:VCARD\r\n";
    const string Grupo = "BEGIN:VCARD\r\nVERSION:4.0\r\nUID:grupo\r\nFN:Equipe\r\nKIND:group\r\nMEMBER:urn:uuid:123\r\nEND:VCARD\r\n";
    const string Calendario = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:123\r\nSUMMARY:Evento de teste\r\nDTSTART:20261208T120000Z\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

    [Fact]
    public async Task EtagsReutilizadasContamNoOrcamentoDaColecaoSemDescartarOsContatos()
    {
        string conteudo = new('á', 3_750_000);
        PessoaCorreio Local(string nome) => new("a", nome, "a@teste.invalid", VCard: conteudo, Origem: nome)
            { Remoto = new("abc", nome, "\"abc\"") };
        var opcoes = Dados() with { Pessoas = [Local("1.vcf"), Local("2.vcf")] };
        var rede = new Simulador((_, n) => n == 1 ? Indice("1.vcf", "2.vcf", "3.vcf") :
            Resposta(Cartao.Replace("FN:Teste", "FN:Teste\r\nNOTE:" + new string('x', 2_000_000)), etag: "\"abc\""));
        using var cliente = new ClienteAgendaDav(Provedor, "senha", rede);
        var erro = await Assert.ThrowsAsync<InvalidDataException>(() => cliente.LerAsync(opcoes, null, default));
        Assert.Contains("16 MiB", erro.Message);
        Assert.Equal(2, rede.Chamadas);
        Assert.Equal(2, opcoes.Pessoas.Length);
        Assert.All(opcoes.Pessoas, p => Assert.False(p.Remoto!.Ausente));
    }

    [Fact]
    public async Task CardDavConservaOutraContaReutilizaEtagsResolveGruposEMantemAusentes()
    {
        var rede = new Simulador((pedido, n) =>
        {
            Assert.Equal("Basic", pedido.Headers.Authorization?.Scheme);
            Assert.Equal("leitor:senha-sintética", Encoding.UTF8.GetString(Convert.FromBase64String(pedido.Headers.Authorization!.Parameter!)));
            if (pedido.Method.Method == "PROPFIND")
            {
                Assert.Equal("1", Assert.Single(pedido.Headers.GetValues("Depth")));
                return n == 5 ? Indice() : Indice("/dados/1%20a.vcf", "/dados/grupo.vcf");
            }
            Assert.Equal(HttpMethod.Get, pedido.Method);
            Assert.Equal("\"abc\"", Assert.Single(pedido.Headers.IfMatch).Tag);
            return Resposta(n == 2 ? Cartao : Grupo, etag: "\"abc\"");
        });
        using var cliente = new ClienteAgendaDav(Provedor, "senha-sintética", rede);
        var dados = Dados();
        var leitura = await cliente.LerAsync(dados, null, default);
        Assert.Equal(2, leitura.RecursosLidos);
        Assert.DoesNotContain(dados.Pessoas, p => p.ContaId == "a");
        var aplicados = leitura.Aplicar(dados);
        Assert.Equal(3, aplicados.Pessoas.Length);
        Assert.Equal("p@exemplo.invalid", aplicados.Pessoas.Single(p => p.Grupo).Enderecos);
        Assert.Throws<InvalidOperationException>(() => leitura.Aplicar(aplicados));
        var novamente = await cliente.LerAsync(aplicados, null, default);
        Assert.Equal(2, novamente.RecursosReusados);
        Assert.Equal(4, rede.Chamadas);
        var removidos = await cliente.LerAsync(aplicados, null, default);
        Assert.Equal(2, removidos.Ausentes);
        Assert.Equal(3, removidos.Aplicar(aplicados).Pessoas.Length);
    }

    [Theory]
    [InlineData("https://outro.invalid/dados/1.vcf")]
    [InlineData("https://teste.invalid:8443/dados/1.vcf")]
    [InlineData("//outro.invalid/dados/1.vcf")]
    [InlineData("https://usuario@teste.invalid/dados/1.vcf")]
    [InlineData("/outra/1.vcf")]
    [InlineData("/dados/%2foutra.vcf")]
    [InlineData("/dados/1.vcf?segredo=123")]
    [InlineData("/dados/sub/1.vcf")]
    public async Task UmaListagemNaoPodeTrocarODestinoDasCredenciais(string href)
    {
        var rede = new Simulador((_, _) => Indice(href));
        using var cliente = new ClienteAgendaDav(Provedor, "senha", rede);
        await Assert.ThrowsAsync<InvalidDataException>(() => cliente.LerAsync(Dados(), null, default));
        Assert.Equal(1, rede.Chamadas);
    }

    [Fact]
    public async Task XmlNaoPodeCarregarEntidades()
    {
        var rede = new Simulador((_, _) => Resposta("<!DOCTYPE d [<!ENTITY x 'exemplo'>]><d>&x;</d>", HttpStatusCode.MultiStatus));
        using var cliente = new ClienteAgendaDav(Provedor, "senha", rede);
        await Assert.ThrowsAsync<System.Xml.XmlException>(() => cliente.LerAsync(Dados(), null, default));
        Assert.Equal(1, rede.Chamadas);
    }

    [Theory]
    [InlineData(301)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(500)]
    public async Task FalhaNoSegundoRecursoNaoAlteraNenhumContato(int status)
    {
        var dados = Dados();
        var rede = new Simulador((_, n) => n switch
        {
            1 => Indice("1.vcf", "2.vcf"),
            2 => Resposta(Cartao, etag: "\"abc\""),
            _ => Resposta("", (HttpStatusCode)status)
        });
        using var cliente = new ClienteAgendaDav(Provedor, "senha", rede);
        await Assert.ThrowsAsync<InvalidOperationException>(() => cliente.LerAsync(dados, null, default));
        Assert.Single(dados.Pessoas);
        Assert.Equal(3, rede.Chamadas);
    }

    [Fact]
    public async Task CalDavCriaComIfNoneMatchEMudaOuExcluiComIfMatch()
    {
        var calendario = Provedor with { Tipo = TipoProvedor.CalDav };
        var rede = new Simulador((pedido, n) =>
        {
            if (n is 1 or 2)
            {
                Assert.Equal(HttpMethod.Put, pedido.Method);
                Assert.Equal("text/calendar", pedido.Content?.Headers.ContentType?.MediaType);
                if (n == 1) Assert.Equal("*", Assert.Single(pedido.Headers.IfNoneMatch).Tag);
                else Assert.Equal("\"a\"", Assert.Single(pedido.Headers.IfMatch).Tag);
                return Resposta("", n == 1 ? HttpStatusCode.Created : HttpStatusCode.NoContent, n == 1 ? "\"a\"" : "\"b\"");
            }
            Assert.Equal(HttpMethod.Delete, pedido.Method);
            Assert.Equal("\"b\"", Assert.Single(pedido.Headers.IfMatch).Tag);
            Assert.Equal("F", Assert.Single(pedido.Headers.GetValues("Schedule-Reply")));
            return Resposta("", HttpStatusCode.PreconditionFailed);
        });
        using var cliente = new ClienteAgendaDav(calendario, "senha", rede);
        var novo = await cliente.SalvarAsync("123", Calendario, null, default);
        var atualizado = await cliente.SalvarAsync("123", Calendario, novo, default);
        Assert.Equal(novo.Recurso, atualizado.Recurso);
        await Assert.ThrowsAsync<InvalidOperationException>(() => cliente.ExcluirAsync(atualizado, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => cliente.ExcluirAsync(novo with { ETag = "W/\"a\"" }, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => cliente.ExcluirAsync(novo with { ProvedorId = "outro" }, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => cliente.SalvarAsync("123",
            Calendario.Replace("SUMMARY", "ATTENDEE:mailto:p@teste.invalid\r\nSUMMARY"), atualizado, default));
        Assert.Equal(3, rede.Chamadas);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotModified)]
    [InlineData(HttpStatusCode.OK)]
    public async Task IcsPublicoUsaGetCondicionalESomenteLeitura(HttpStatusCode status)
    {
        var assinatura = Provedor with { Tipo = TipoProvedor.Ics, Endereco = "https://teste.invalid/dados/agenda.ics", Usuario = "" };
        var rede = new Simulador((pedido, n) =>
        {
            Assert.Null(pedido.Headers.Authorization);
            Assert.Equal(HttpMethod.Get, pedido.Method);
            if (n == 1) return Resposta(Calendario, etag: "\"v1\"");
            Assert.Equal("\"v1\"", Assert.Single(pedido.Headers.IfNoneMatch).Tag);
            return status == HttpStatusCode.OK ? Resposta(Calendario, etag: "\"v1\"") : Resposta("", status);
        });
        using var cliente = new ClienteAgendaDav(assinatura, null, rede);
        var dados = Dados(assinatura);
        var primeira = await cliente.LerAsync(dados, null, default);
        var verificacao = await cliente.LerAsync(primeira.Aplicar(dados), null, default);
        Assert.Equal(1, verificacao.RecursosReusados);
        var remoto = Assert.Single(verificacao.Agenda).Remoto!;
        Assert.True(remoto.SomenteLeitura);
        await Assert.ThrowsAsync<InvalidOperationException>(() => cliente.ExcluirAsync(remoto, default));
        Assert.Equal(2, rede.Chamadas);
    }

    [Fact]
    public void ProvedorDesativadoExigeNomeMesmoSemEndereco()
    {
        var inativo = Provedor with { Id = "pendente", Nome = " ", Ativo = false, Endereco = "" };
        Assert.Throws<FormatException>(() => ProvedoresAgenda.Configurar(Dados(), "a", null, inativo));
        var identificado = inativo with { Nome = "Contatos da equipe" };
        var atual = ProvedoresAgenda.Configurar(Dados(), "a", null, identificado);
        Assert.Contains(identificado, atual.Provedores);
        Assert.Throws<FormatException>(() => ProvedoresAgenda.Configurar(atual, "a", identificado, inativo));
    }

    [Fact]
    public void AutenticacaoNaoPodeSerReutilizadaEntreContasOuServidores()
    {
        Assert.NotEqual(ProvedoresAgenda.Chave(Provedor), ProvedoresAgenda.Chave(Provedor with { ContaId = "b" }));
        Assert.NotEqual(ProvedoresAgenda.Chave(Provedor), ProvedoresAgenda.Chave(Provedor with { Endereco = "https://outro.invalid/" }));
        Assert.Throws<InvalidOperationException>(() => new ClienteAgendaDav(Provedor, ""));
        Assert.Throws<InvalidOperationException>(() => new ClienteAgendaDav(Provedor with { Ativo = false }, "senha"));
        Assert.Throws<FormatException>(() => new ClienteAgendaDav(Provedor with { Endereco = "http://teste.invalid/" }, "senha"));
        var atual = Dados() with { Pessoas = [new("a", "Teste", "a@teste.invalid") { Remoto = new("abc", "1.vcf", "\"a\"") }] };
        Assert.Throws<InvalidOperationException>(() => ProvedoresAgenda.Configurar(atual, "a", Provedor, Provedor with { Usuario = "outro" }));
    }
}
