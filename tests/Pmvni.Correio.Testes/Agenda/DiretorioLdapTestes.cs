using System.DirectoryServices.Protocols;
using System.Formats.Asn1;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Pmvni.Correio.Agenda;

namespace Pmvni.Correio.Testes.Agenda;

public class DiretorioLdapTestes
{
    static readonly ProvedorCorreio Provedor = new("diretorio", TipoProvedor.Ldap, "Equipe",
        "ldaps://diretorio.invalid/dc=exemplo,dc=invalid", "leitor", "a", true);

    [Fact]
    public void ConsultaTrataTextoComoLiteralELimitaEscopoETempo()
    {
        var uri = ProvedoresAgenda.Validar(Provedor);
        var pedido = DiretorioLdap.Pedido(uri, "á*()");
        Assert.Equal("dc=exemplo,dc=invalid", pedido.DistinguishedName);
        Assert.Contains(@"\c3\a1\2a\28\29", Assert.IsType<string>(pedido.Filter));
        Assert.Equal(100, pedido.SizeLimit);
        Assert.True(pedido.TimeLimit <= TimeSpan.FromSeconds(15));
        Assert.Throws<FormatException>(() => DiretorioLdap.Pedido(uri, "a"));
        Assert.Throws<FormatException>(() => ProvedoresAgenda.Validar(Provedor with { Endereco = "ldap://exemplo.invalid/dc=teste" }));
    }

    [Fact]
    public async Task DiretorioLocalComTlsConsultaSomenteAContaSintetica()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var tempo = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var chave = RSA.Create(2048);
        var pedido = new CertificateRequest("CN=localhost", chave, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(IPAddress.Loopback);
        pedido.CertificateExtensions.Add(san.Build());
        using var provisoria = pedido.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-2), DateTimeOffset.UtcNow.AddHours(1));
        using var certificado = X509CertificateLoader.LoadPkcs12(provisoria.Export(X509ContentType.Pkcs12), null);
        using var servidor = new TcpListener(IPAddress.Loopback, 0);
        servidor.Start();
        int porta = ((IPEndPoint)servidor.LocalEndpoint).Port;
        var resposta = ServirAsync(servidor, certificado, tempo.Token);
        var provedor = Provedor with { Endereco = $"ldaps://127.0.0.1:{porta}/dc=exemplo,dc=invalid" };
        var pesquisa = DiretorioLdap.Pedido(ProvedoresAgenda.Validar(provedor), "Exemplo");
        var consulta = Task.Run(() =>
        {
            using var conexao = new LdapConnection(new LdapDirectoryIdentifier("127.0.0.1", porta),
                new NetworkCredential("leitor", "senha-sintetica"), AuthType.Basic);
            // Somente este servidor de teste em loopback é aceito. Nenhuma raiz é instalada.
            conexao.SessionOptions.VerifyServerCertificate = (_, recebido) => recebido.GetRawCertData().AsSpan().SequenceEqual(certificado.RawData);
            return DiretorioLdap.Consultar(conexao, provedor, pesquisa, tempo.Token);
        }, tempo.Token);
        var primeira = await Task.WhenAny(consulta, resposta);
        await primeira;
        await resposta;
        var resultado = await consulta;
        var contato = Assert.Single(resultado.Pessoas);
        Assert.Equal("Exemplo", contato.Nome);
        Assert.Equal("pessoa@teste.invalid", contato.Enderecos);
        Assert.Equal("a", contato.ContaId);
        Assert.False(resultado.Parcial);
    }

    static async Task ServirAsync(TcpListener listener, X509Certificate2 certificado, CancellationToken ct)
    {
        using var cliente = await listener.AcceptTcpClientAsync(ct);
        using var tls = new SslStream(cliente.GetStream());
        await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificado }, ct);
        var login = await LerAsync(tls, 0, ct);
        await tls.WriteAsync(Responder(login, 1), ct);
        var busca = await LerAsync(tls, 3, ct);
        byte[] respostas = [.. Responder(busca, 4), .. Responder(busca, 5)];
        await tls.WriteAsync(respostas, ct);
        // O provedor WinLDAP pode interpretar FIN antes do processamento da última PDU como
        // perda de sessão. Aguarde o unbind do cliente em vez de derrubar a conexão após gravar.
        try { _ = await tls.ReadAsync(new byte[128], ct); }
        catch (IOException) { }
    }

    static async Task<int> LerAsync(Stream fluxo, int operacao, CancellationToken ct)
    {
        var pacote = new byte[8192];
        await fluxo.ReadExactlyAsync(pacote.AsMemory(0, 2), ct);
        int n = pacote[1], cabecalho = 2;
        if (n >= 128)
        {
            int adicionais = n & 127;
            Assert.InRange(adicionais, 1, 4);
            await fluxo.ReadExactlyAsync(pacote.AsMemory(2, adicionais), ct);
            cabecalho += adicionais;
            n = 0;
            for (int i = 2; i < cabecalho; i++) n = (n << 8) + pacote[i];
        }
        await fluxo.ReadExactlyAsync(pacote.AsMemory(cabecalho, n), ct);
        var dados = new AsnReader(pacote.AsMemory(0, n + cabecalho), AsnEncodingRules.BER).ReadSequence();
        int id = (int)dados.ReadInteger();
        Assert.Equal(new Asn1Tag(TagClass.Application, operacao, true), dados.PeekTag());
        return id;
    }

    static byte[] Responder(int id, int operacao)
    {
        var dados = new AsnWriter(AsnEncodingRules.BER);
        using (dados.PushSequence())
        {
            dados.WriteInteger(id);
            using (dados.PushSequence(new Asn1Tag(TagClass.Application, operacao, true)))
            {
                if (operacao == 4)
                {
                    dados.WriteOctetString("cn=Exemplo,dc=exemplo,dc=invalid"u8);
                    using var atributos = dados.PushSequence();
                    foreach (var (nome, valor) in new[] { ("cn", "Exemplo"), ("mail", "pessoa@teste.invalid") })
                    {
                        using var entrada = dados.PushSequence();
                        dados.WriteOctetString(Encoding.UTF8.GetBytes(nome));
                        using var valores = dados.PushSetOf();
                        dados.WriteOctetString(Encoding.UTF8.GetBytes(valor));
                    }
                }
                else
                {
                    dados.WriteEnumeratedValue(ResultCode.Success);
                    dados.WriteOctetString([]);
                    dados.WriteOctetString([]);
                }
            }
        }
        return dados.Encode();
    }
}
