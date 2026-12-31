using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public class DriveProjetosTestes
{
    const string Pasta = "pastaPrivadaTeste";
    const string Id = "projetoTeste123";
    static string Hash(byte[] pdf) => Convert.ToHexStringLower(SHA256.HashData(pdf));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EmissaoDoEditorMantemQrEEnviaSomenteOsBytesAssinadosAoDrive(bool comEtag)
    {
        using var pasta = Ambiente.PastaDeTeste("drive-qr");
        using var certificado = CertificadoDigital.AbrirArquivo(
            AssinaturaFicticia.GravarPfx(pasta, AssinaturaFicticia.Pfx("Maria Silva:00000000000")), AssinaturaFicticia.Senha);
        var chave = RandomNumberGenerator.GetBytes(32);
        var origem = Path.Combine(pasta, "teste.pdf");
        File.WriteAllBytes(origem, AssinaturaFicticia.Pdf(1, comLinha: false).Bytes);
        var agora = DateTimeOffset.Now;
        var dia = agora.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var a = PranchaAprovacao.Abrir(origem, agora);
        a.IdDrive = Id;
        a.Url = AutenticidadeProjeto.Url(chave, Id);
        a.Peticao = comEtag ? "123/2026" : "";
        a.Profissional = "João Pereira · CREA 12345";
        a.Requerente = $"José da Silva - CPF {CpfFicticio.Formatado}";
        a.DataAlvara = "31/02/2026";
        a.Folhas[0].TemCarimbo = true;
        var lote = new LoteAprovacao([a]);
        Assert.NotNull(lote.Pendencia());
        a.DataAlvara = comEtag ? "01/02/2026" : "";
        Assert.Null(lote.Pendencia());
        var item = lote.PrepararEmissao(pasta, new Dictionary<PranchaAprovacao, byte[]> { [a] = [] }).Itens.Single();
        var primeira = item.Assinar(certificado, agora, true, null);
        var segunda = CoassinaturaFicticia.Acrescentar(primeira);
        var dados = new DadosRegistroPrancha(a.Peticao, "João Pereira", "José da Silva", dia, "Maria Silva");
        Assert.Equal(dados, AutenticidadeProjeto.Conferir(primeira, chave).Dados);
        Assert.Equal(dados, AutenticidadeProjeto.Conferir(segunda, chave).Dados);
        using var servidor = new Transporte(primeira, segunda, chave, comEtag, dados);
        using var http = new HttpClient(servidor);
        var drive = new DriveProjetos(http, "acesso-teste", Pasta);
        servidor.Compartilhada = true;
        await Assert.ThrowsAsync<InvalidDataException>(() => drive.PublicarAsync(primeira, chave));
        Assert.Equal(0, servidor.Envios);
        servidor.Compartilhada = false;
        servidor.HashIncorreto = true;
        await Assert.ThrowsAsync<InvalidDataException>(() => drive.PublicarAsync(primeira, chave, item.Peticao));
        Assert.Empty(servidor.Registros);
        servidor.HashIncorreto = false;
        await drive.PublicarAsync(primeira, chave);
        if (!comEtag)
        {
            servidor.VersaoInstavel = true;
            await Assert.ThrowsAsync<InvalidDataException>(() => drive.PublicarAsync(segunda, chave));
            Assert.Equal(1, servidor.Envios);
            servidor.VersaoInstavel = false;
            var falta = await Assert.ThrowsAsync<InvalidDataException>(() => drive.PublicarAsync(segunda, chave));
            Assert.Contains("ETag", falta.Message);
            Assert.Equal(1, servidor.Envios);
            Assert.Equal([Hash(primeira)], servidor.Registros);
            servidor.EtagDisponivel = true;
        }
        await drive.PublicarAsync(segunda, chave);
        await drive.PublicarAsync(segunda, chave);
        await Assert.ThrowsAsync<InvalidDataException>(() => drive.PublicarAsync(primeira, chave));
        Assert.Equal(2, servidor.Envios);
        Assert.Equal([Hash(primeira), Hash(segunda), Hash(segunda)], servidor.Registros);
    }

    sealed class Transporte(byte[] primeira, byte[] segunda, byte[] chave, bool comEtag, DadosRegistroPrancha dados) : HttpMessageHandler
    {
        public bool Compartilhada, HashIncorreto, VersaoInstavel;
        public bool EtagDisponivel = comEtag;
        readonly string prefixo = comEtag ? "123-2026" : "Processo não informado";
        public int Envios;
        public List<string> Registros { get; } = [];

        HttpResponseMessage Dados(object valor) => new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(valor),
            Headers = { ETag = EtagDisponivel ? new("\"versao\"") : null }
        };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
        {
            var uri = pedido.RequestUri!;
            if (pedido.Method == HttpMethod.Put)
            {
                Assert.Equal(new Uri(AutenticidadeProjeto.Url(chave, Id)), uri);
                Assert.Null(pedido.Headers.Authorization);
                Assert.Null(pedido.Content);
                var hash = pedido.Headers.GetValues("X-PMVNI-Hash").Single();
                var n = pedido.Headers.GetValues("X-PMVNI-Count").Single();
                Assert.Equal(Envios.ToString(), n);
                var campos = pedido.Headers.GetValues("X-PMVNI-Dados").Single();
                var json = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(campos));
                Assert.Equal(dados, JsonSerializer.Deserialize<DadosRegistroPrancha>(json, JsonSerializerOptions.Web));
                Assert.DoesNotContain(Id, json);
                Assert.DoesNotContain("00000000000", json);
                Assert.DoesNotContain("CPF", json);
                Assert.DoesNotContain("CREA", json);
                Assert.Equal(5, JsonSerializer.Deserialize<JsonElement>(json).EnumerateObject().Count());
                Assert.Equal(AutenticidadeProjeto.Hmac(chave, $"registro:{uri.AbsolutePath[1..]}:{n}:{hash}:{campos}"),
                    pedido.Headers.GetValues("X-PMVNI-Proof").Single());
                Registros.Add(hash);
                return new(HttpStatusCode.OK) { Content = new StringContent(hash) };
            }
            Assert.Equal("www.googleapis.com", uri.Host);
            Assert.Equal("Bearer acesso-teste", pedido.Headers.Authorization?.ToString());
            if (uri.AbsolutePath.EndsWith("/about")) return Dados(new { user = new { emailAddress = DriveProjetos.Conta } });
            if (uri.AbsolutePath.EndsWith("/"+Pasta))
                return Dados(new { id = Pasta, ownedByMe = true, trashed = false, shared = Compartilhada,
                    mimeType = "application/vnd.google-apps.folder" });
            if (pedido.Method == HttpMethod.Post)
            {
                var partes = Assert.IsType<MultipartContent>(pedido.Content).ToArray();
                var meta = await partes[0].ReadFromJsonAsync<JsonElement>(ct);
                Assert.Equal(Id, meta.GetProperty("id").GetString());
                Assert.Equal(prefixo + $" - {dados.Data} - José da Silva.pdf",
                    meta.GetProperty("name").GetString());
                Assert.Equal(Pasta, meta.GetProperty("parents")[0].GetString());
                Assert.Equal(Hash(primeira), meta.GetProperty("appProperties").GetProperty("primeiraVia").GetString());
                Assert.Equal(primeira, await partes[1].ReadAsByteArrayAsync(ct));
                Envios++;
            }
            else
            {
                Assert.EndsWith("/"+Id, uri.AbsolutePath);
                if (pedido.Method == HttpMethod.Patch)
                {
                    Assert.Equal("\"versao\"", pedido.Headers.IfMatch.Single().Tag);
                    Assert.Equal(segunda, await pedido.Content!.ReadAsByteArrayAsync(ct));
                    Envios++;
                }
                else if (Envios == 0) return new(HttpStatusCode.NotFound);
            }
            return Dados(new { id = Id, version = VersaoInstavel ? Guid.NewGuid().ToString() : "123", parents = new[] { Pasta }, ownedByMe = true, shared = false, trashed = false,
                mimeType = "application/pdf", appProperties = new { primeiraVia = Hash(primeira) },
                sha256Checksum = HashIncorreto ? "incorreto" : Hash(Envios == 1 ? primeira : segunda) });
        }
    }
}
