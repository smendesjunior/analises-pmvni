using System.Text;
using System.Xml;
using System.Xml.Linq;
using Pmvni.Correio.Instantaneas;

namespace Pmvni.Correio.Testes.Instantaneas;

public sealed class XmppTestes
{
    const string Inicio = "<stream:stream from='chat.invalid' version='1.0' xmlns='jabber:client' " +
        "xmlns:stream='http://etherx.jabber.org/streams'><stream:features>";
    const string Fim = "</stream:features>";
    const string Sasl = "urn:ietf:params:xml:ns:xmpp-sasl";
    const string Vinculo = "urn:ietf:params:xml:ns:xmpp-bind";
    const string Seguro = "urn:ietf:params:xml:ns:xmpp-tls";

    [Theory]
    [InlineData(Tls.Direto)]
    [InlineData(Tls.StartTls)]
    public async Task VinculoPresencaPingETextoProtegidoSemInterpretarXml(Tls modo)
    {
        using var lab = new ServidorInstantaneo();
        var servidor = lab.AtenderAsync(async tcp =>
        {
            if (modo == Tls.StartTls)
            {
                Assert.Contains("to='chat.invalid'", await lab.AteAsync(tcp, ">"));
                await lab.EscreverAsync(tcp, Inicio + $"<starttls xmlns='{Seguro}'><required/></starttls>" + Fim);
                Assert.Equal(XName.Get("starttls", Seguro), XElement.Parse(await lab.AteAsync(tcp, ">")).Name);
                await lab.EscreverAsync(tcp, $"<proceed xmlns='{Seguro}'/>");
            }
            await using var tls = await lab.TlsAsync(tcp);
            Assert.Contains("to='chat.invalid'", await lab.AteAsync(tls, ">"));
            await lab.EscreverAsync(tls, Inicio + $"<mechanisms xmlns='{Sasl}'><mechanism>PLAIN</mechanism></mechanisms>" + Fim);
            var autenticar = XElement.Parse(await lab.AteAsync(tls, "</auth>"));
            Assert.Equal(XName.Get("auth", Sasl), autenticar.Name);
            Assert.Equal("PLAIN", (string?)autenticar.Attribute("mechanism"));
            Assert.Equal("\0ana\0teste", Encoding.UTF8.GetString(Convert.FromBase64String(autenticar.Value)));
            await lab.EscreverAsync(tls, $"<success xmlns='{Sasl}'/>");
            Assert.Contains("to='chat.invalid'", await lab.AteAsync(tls, ">"));
            await lab.EscreverAsync(tls, Inicio + $"<bind xmlns='{Vinculo}'/>" + Fim);
            var pedido = XElement.Parse(await lab.AteAsync(tls, "</iq>"));
            Assert.Equal("set", (string?)pedido.Attribute("type"));
            Assert.NotNull(pedido.Element(XName.Get("bind", Vinculo)));
            string id = (string)pedido.Attribute("id")!;
            await lab.EscreverAsync(tls, $"<iq id='{id}' type='result'><bind xmlns='{Vinculo}'>" +
                "<jid>ana@chat.invalid/recurso</jid></bind></iq>");
            Assert.Equal("presence", XElement.Parse(await lab.AteAsync(tls, ">")).Name.LocalName);
            await lab.EscreverAsync(tls, "<iq from='chat.invalid' id='ping' type='get'><ping xmlns='urn:xmpp:ping'/></iq>");
            var ping = XElement.Parse(await lab.AteAsync(tls, ">"));
            Assert.Equal("result", (string?)ping.Attribute("type"));
            Assert.Equal("ping", (string?)ping.Attribute("id"));
            await lab.EscreverAsync(tls, "<presence from='bia@chat.invalid/celular'><show>away</show></presence>" +
                "<message from='bia@chat.invalid/celular' type='chat'><body>A &amp; B</body></message>");
            var mensagem = XElement.Parse(await lab.AteAsync(tls, "</message>"));
            Assert.Equal("bia@chat.invalid", (string?)mensagem.Attribute("to"));
            Assert.Equal("chat", (string?)mensagem.Attribute("type"));
            Assert.Equal("A <texto> & 'B'", mensagem.Value);
            Assert.Single(mensagem.Elements());
            var entrar = XElement.Parse(await lab.AteAsync(tls, "</presence>"));
            Assert.Equal("equipe@chat.invalid/ana", (string?)entrar.Attribute("to"));
            Assert.NotNull(entrar.Element(XName.Get("x", "http://jabber.org/protocol/muc")));
            await lab.EscreverAsync(tls, "<message from='equipe@chat.invalid/bia' type='groupchat'><body>Sala</body></message>");
            var sair = XElement.Parse(await lab.AteAsync(tls, ">"));
            Assert.Equal("unavailable", (string?)sair.Attribute("type"));
        });
        await using var sessao = await SessaoInstantanea.LaboratorioAsync(
            lab.Perfil(ProtocoloConversa.Xmpp, modo), "teste", lab.Sha256, lab.Ct);
        await using var ler = sessao.ReceberAsync(lab.Ct).GetAsyncEnumerator();
        Assert.True(await ler.MoveNextAsync());
        Assert.Equal(TipoLinha.Presenca, ler.Current.Tipo);
        Assert.Equal("Ausente", ler.Current.Texto);
        Assert.True(await ler.MoveNextAsync());
        Assert.Equal("A & B", ler.Current.Texto);
        Assert.Equal("bia@chat.invalid", ler.Current.Destino);
        await sessao.EnviarAsync(ler.Current.Destino, "A <texto> & 'B'", false, lab.Ct);
        await sessao.SalaAsync("equipe@chat.invalid", true, lab.Ct);
        Assert.True(await ler.MoveNextAsync());
        Assert.Equal(("bia", "equipe@chat.invalid", "Sala", true),
            (ler.Current.Autor, ler.Current.Destino, ler.Current.Texto, ler.Current.Sala));
        await sessao.SalaAsync(ler.Current.Destino, false, lab.Ct);
        await servidor;
    }

    [Fact]
    public async Task SemStartTlsNaoIniciaAutenticacao()
    {
        using var lab = new ServidorInstantaneo();
        var servidor = lab.AtenderAsync(async tcp =>
        {
            Assert.Contains("to='chat.invalid'", await lab.AteAsync(tcp, ">"));
            await lab.EscreverAsync(tcp, Inicio + $"<mechanisms xmlns='{Sasl}'><mechanism>PLAIN</mechanism></mechanisms>" + Fim);
            Assert.Equal(0, await tcp.ReadAsync(new byte[1], lab.Ct));
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => SessaoInstantanea.LaboratorioAsync(
            lab.Perfil(ProtocoloConversa.Xmpp, Tls.StartTls), "ignorada", lab.Sha256, lab.Ct));
        await servidor;
    }

    [Fact]
    public async Task ConsultasExternasEUnidadesGigantesSaoRecusadas()
    {
        using var invalido = new MemoryStream(Encoding.UTF8.GetBytes("<!DOCTYPE stream [<!ENTITY teste 'valor'>]>" + Inicio + Fim));
        using var xmlInvalido = new FluxoXmpp(invalido);
        await Assert.ThrowsAsync<XmlException>(() => xmlInvalido.ReceberAsync(default));
        using var grande = new MemoryStream(Encoding.UTF8.GetBytes(Inicio + new string('x', 280000) + Fim));
        using var xmlGrande = new FluxoXmpp(grande);
        await Assert.ThrowsAsync<InvalidDataException>(() => xmlGrande.ReceberAsync(default));
    }

    [Fact]
    public async Task LeCadaMensagemSobDemandaELimitaNomesDistintosNoMesmoFluxo()
    {
        const int total = 1200;
        var texto = new string('a', 700);
        var dados = new StringBuilder(Inicio + Fim);
        for (int i = 0; i < total; i++)
            dados.Append($"<message id='{i}'><body>{texto}</body></message>");
        for (int i = 0; i < 5000; i++) dados.Append($"<extensao{i}/>");
        dados.Append("</stream:stream>");
        using var entrada = new MemoryStream(Encoding.UTF8.GetBytes(dados.ToString()));
        using var fluxo = new FluxoXmpp(entrada);
        Assert.Equal("features", (await fluxo.ReceberAsync(default)).Name.LocalName);
        Assert.InRange(entrada.Position, 1, 256 * 1024);
        for (int i = 0; i < total; i++)
        {
            var item = await fluxo.ReceberAsync(default);
            Assert.Equal(i, (int?)item.Attribute("id"));
            Assert.Equal(texto, item.Value);
        }
        var erro = await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            for (int i = 0; i < 5000; i++) await fluxo.ReceberAsync(default);
        });
        Assert.Contains("extensões", erro.Message);
    }

    [Fact]
    public void ConfiguracaoDeProvedorNaoAtivaConexaoNemAceitaDestinatariosAmbiguos()
    {
        var origem = new ProvedorCorreio("id", TipoProvedor.Conversa, "A", "chat.invalid", "ana@chat.invalid")
        { Protocolo = "prpl-jabber" };
        var perfil = PerfilConversa.Ler(origem)!;
        Assert.Equal(Tls.StartTls, perfil.Servidor.Tls);
        Assert.Equal(5222, perfil.Servidor.Porta);
        Assert.False(perfil.Salvar().Ativo);
        Assert.Equal(perfil, PerfilConversa.Ler(perfil.Salvar()));
        Assert.Null(PerfilConversa.Ler(origem with { Protocolo = "outro" }));
        Assert.Throws<ArgumentException>(() => perfil.ValidarDestino("a@chat.invalid b@chat.invalid", false));
        Assert.Throws<ArgumentException>(() => perfil.ValidarDestino("sala@chat.invalid/outro", true));
        var irc = PerfilConversa.Ler(origem with { Protocolo = "prpl-irc", Usuario = "ana" })!;
        Assert.Throws<ArgumentException>(() => irc.ValidarDestino("#a,#b", true));
        Assert.Throws<ArgumentException>(() => irc.ValidarDestino("a,b", false));
    }
}
