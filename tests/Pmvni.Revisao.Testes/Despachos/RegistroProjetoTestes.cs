using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public class RegistroProjetoTestes
{
    static CertificadoAberto AbrirCertificado(string pasta) => CertificadoDigital.AbrirArquivo(
        AssinaturaFicticia.GravarPfx(pasta, AssinaturaFicticia.Pfx("Maria Silva:00000000000")), AssinaturaFicticia.Senha);

    static byte[] Emitir(CertificadoAberto certificado, DateTimeOffset agora, byte[] chave, string id, int paginas = 1)
    {
        var original = AssinaturaFicticia.Pdf(paginas, comLinha: false).Bytes;
        var previa = CarimboAprovado.DesenharLote(original, [new(0, true, 200, 350, null, [])],
            "12345/2026", certificado, agora, alvara: new(2020, 3, 4),
            url: AutenticidadeProjeto.Url(chave, id), idDrive: id,
            profissional: "João Pereira · CREA 12345", requerente: $"José da Silva - CPF {CpfFicticio.Formatado}");
        return CarimboAprovado.Assinar(previa, 0, certificado, agora).Pdf;
    }

    [Fact]
    public async Task CadaPdfTemQrProprioECoassinaturaPreservaORegistroDaPrimeiraVia()
    {
        using var pasta = Ambiente.PastaDeTeste("registro-imap");
        using var certificado = AbrirCertificado(pasta);
        var chave = RandomNumberGenerator.GetBytes(32);
        var agora = DateTimeOffset.Now;
        var dia = agora.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var campos = new DadosRegistroPrancha("12345/2026", "João Pereira", "José da Silva", dia, "Maria Silva");
        using var worker = new Verificador(chave, campos);
        using var http = new HttpClient(worker);

        async Task<ViaConferida> RegistrarPdf(int paginas)
        {
            var id = RegistroProjeto.ReservarImap();
            Assert.True(RegistroProjeto.UsaImap(id));
            var primeira = Emitir(certificado, agora, chave, id, paginas);
            var segunda = CoassinaturaFicticia.Acrescentar(primeira);
            async Task Arquivar(ViaConferida via, string nome, byte[] bytes, CancellationToken ct)
            {
                Assert.Equal(id, via.Id);
                Assert.Equal(AutenticidadeProjeto.Url(chave, id), via.Url);
                Assert.Equal($"12345-2026 - {dia} - José da Silva.pdf", nome);
                Assert.Equal(via.Assinaturas == 1 ? primeira : segunda, bytes);
                Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), via.Hash);
                Assert.Equal(campos, via.Dados);
                await Task.Yield();
                worker.ConfirmarArquivo(via);
            }

            var parcial = await RegistroProjeto.ArquivarImapAsync(http, primeira, chave, Arquivar);
            var final = await RegistroProjeto.ArquivarImapAsync(http, segunda, chave, Arquivar);
            Assert.Equal(1, parcial.Assinaturas);
            Assert.Equal(2, final.Assinaturas);
            Assert.Equal(parcial.Id, final.Id);
            Assert.Equal(parcial.Url, final.Url);
            Assert.Equal(parcial.Hash, final.PrimeiroHash);
            Assert.NotEqual(parcial.Hash, final.Hash);
            return final;
        }

        // Mesmo processo, requerente e data. O identificador distingue os dois PDFs.
        var a = await RegistrarPdf(1);
        var b = await RegistrarPdf(2);
        Assert.NotEqual(a.Id, b.Id);
        Assert.NotEqual(a.Url, b.Url);
        Assert.Equal(4, worker.Chamadas);
    }

    [Fact]
    public async Task IdDoDriveNaoEntraNoArquivoImapEFalhaNoArquivoImpedePublicacao()
    {
        using var pasta = Ambiente.PastaDeTeste("registro-imap-falha");
        using var certificado = AbrirCertificado(pasta);
        var chave = RandomNumberGenerator.GetBytes(32);
        var agora = DateTimeOffset.Now;
        using var worker = new Verificador(chave, null);
        using var http = new HttpClient(worker);
        int tentativas = 0;
        async Task Falhar(ViaConferida via, string nome, byte[] pdf, CancellationToken ct)
        {
            tentativas++;
            await Task.Yield();
            throw new IOException("Falha IMAP simulada.");
        }

        var legado = Emitir(certificado, agora, chave, "projetoDriveLegado123");
        var via = AutenticidadeProjeto.Conferir(legado, chave);
        Assert.False(RegistroProjeto.UsaImap(via.Id));
        await Assert.ThrowsAsync<InvalidDataException>(() => RegistroProjeto.ArquivarImapAsync(http, legado, chave, Falhar));
        Assert.Equal(0, tentativas);

        var atual = Emitir(certificado, agora, chave, RegistroProjeto.ReservarImap());
        var erro = await Assert.ThrowsAsync<IOException>(() => RegistroProjeto.ArquivarImapAsync(http, atual, chave, Falhar));
        Assert.Equal("Falha IMAP simulada.", erro.Message);
        Assert.Equal(1, tentativas);
        Assert.Equal(0, worker.Chamadas);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DespachoTemCodigoProprioESomenteDataEEmitenteNoRegistro(bool assinado)
    {
        var chave = RandomNumberGenerator.GetBytes(32);
        var url = RegistroProjeto.NovaUrlDespacho();
        var via = RegistroProjeto.ViaDespacho(url, new string('a', 64), assinado);
        Assert.True(RegistroProjeto.EhDespacho(via.Id));
        Assert.True(RegistroProjeto.UsaImap(via.Id));
        Assert.NotEqual(url, RegistroProjeto.NovaUrlDespacho());
        Assert.Throws<InvalidDataException>(() =>
            RegistroProjeto.ViaDespacho(AutenticidadeProjeto.Url(chave, RegistroProjeto.ReservarImap()), via.Hash, assinado));

        using var worker = new Verificador(chave, new { data = "2026-12-30", emitente = "Maria Silva" });
        using var http = new HttpClient(worker);
        var data = new DateOnly(2026, 12, 30);
        Assert.Throws<InvalidDataException>(() =>
        {
            _ = RegistroProjeto.PublicarDespachoAsync(http, via with { Id = RegistroProjeto.ReservarImap() }, chave, data, "Maria");
        });
        Assert.Equal(0, worker.Chamadas);
        worker.ConfirmarArquivo(via);
        await RegistroProjeto.PublicarDespachoAsync(http, via, chave, data, "Maria Silva:00000000000");
        Assert.Equal(1, worker.Chamadas);
    }

    // Cada PUT consome exatamente uma confirmação do arquivo privado, depois de concluída a gravação.
    sealed class Verificador(byte[] chave, object? campos) : HttpMessageHandler
    {
        ViaConferida? confirmada;
        public int Chamadas { get; private set; }

        public void ConfirmarArquivo(ViaConferida via)
        {
            Assert.Null(confirmada);
            confirmada = via;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
        {
            Chamadas++;
            var via = Assert.IsType<ViaConferida>(confirmada);
            confirmada = null;
            Assert.Equal(HttpMethod.Put, pedido.Method);
            Assert.Equal(new Uri(via.Url), pedido.RequestUri);
            Assert.Null(pedido.Content);
            Assert.Null(pedido.Headers.Authorization);
            Assert.Equal(new[] { "X-PMVNI-Count", "X-PMVNI-Dados", "X-PMVNI-Hash", "X-PMVNI-Proof" },
                pedido.Headers.Select(h => h.Key).Order(StringComparer.Ordinal).ToArray());

            var n = pedido.Headers.GetValues("X-PMVNI-Count").Single();
            var hash = pedido.Headers.GetValues("X-PMVNI-Hash").Single();
            var dados = pedido.Headers.GetValues("X-PMVNI-Dados").Single();
            Assert.Equal(via.Assinaturas.ToString(CultureInfo.InvariantCulture), n);
            Assert.Equal(via.Hash, hash);
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(dados));
            // A igualdade integral exclui ID do arquivo, PDF, dados de acesso e certificado.
            Assert.Equal(JsonSerializer.Serialize(campos, JsonSerializerOptions.Web), json);
            var tag = pedido.RequestUri!.AbsolutePath[1..];
            Assert.Equal(AutenticidadeProjeto.Hmac(chave, $"registro:{tag}:{n}:{hash}:{dados}"),
                pedido.Headers.GetValues("X-PMVNI-Proof").Single());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(hash) });
        }
    }
}
