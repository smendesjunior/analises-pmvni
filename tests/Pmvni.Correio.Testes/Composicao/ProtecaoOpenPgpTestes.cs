using MimeKit;
using Pmvni.Correio.Composicao;

namespace Pmvni.Correio.Testes.Composicao;

public class ProtecaoOpenPgpTestes
{
    [Fact]
    public async Task ReferenciaMigradaNaoAutorizaChaveNemRascunhoEmClaro()
    {
        using var lab = new LaboratorioComposicao();
        var conta = LaboratorioComposicao.Conta;
        var edicao = new MensagemEmEdicao(conta) { Para = "contato@teste.invalid", Corpo = new("Sigilo") };
        var antiga = new SegurancaIdentidade(conta.Id, conta.Endereco, true, true, "", "", "1234567890AB", false, false);
        edicao.AplicarSeguranca(antiga);
        Assert.True(edicao.ExigeOpenPgp);
        Assert.False(edicao.UsaOpenPgp);
        Assert.Throws<AvisoComposicao>(() => edicao.Conferir());
        int acessos = 0;
        var servicos = new ServicosDeComposicao(lab.Cofre, () => [conta], _ => [],
            (_, _, _, _, _) => { acessos++; throw new InvalidOperationException(); },
            (_, _, _, _, _) => { acessos++; throw new InvalidOperationException(); },
            (_, _, m, ct) => lab.Cofre.GravarMimeAsync("local", m, ct),
            (_, _, ct) => lab.Cofre.LerMimeAsync("local", ct),
            (_, _, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, _ => { });
        using var sessao = new SessaoDeEscrita(servicos, edicao);
        sessao.Alterar(false);
        Assert.False(await sessao.SalvarAsync());
        Assert.True(sessao.Protegida && lab.Cofre.Existe("local"));
        await Assert.ThrowsAsync<AvisoComposicao>(() => sessao.EnviarAsync(0, null, null, default));
        Assert.Equal(0, acessos);
        edicao.AplicarSeguranca(antiga with { ImpressaoOpenPgp = "" });
        Assert.False(edicao.ExigeOpenPgp || edicao.UsaOpenPgp);
        Assert.Equal("S/MIME", edicao.Protocolo);
    }

    [Fact]
    public async Task SigiloDaRespostaSobreviveAoTrocarIdentidadeEReabrirCopiaLocal()
    {
        using var lab = new LaboratorioComposicao();
        var conta = LaboratorioComposicao.Conta;
        using var edicao = new MensagemEmEdicao(conta) { Para = "contato@teste.invalid", Corpo = new("Conteúdo") };
        edicao.PreservarSigiloOpenPgp();
        edicao.AplicarSeguranca(null);
        Assert.True(edicao.ManterCriptografia && edicao.Criptografar && edicao.ExigeOpenPgp);
        using var mime = edicao.Montar(true);
        using var nova = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, null, mime, ModoEscrita.Rascunho, default);
        nova.AplicarSeguranca(null, false);
        Assert.True(nova.ManterCriptografia && nova.Criptografar && nova.ExigeOpenPgp);
        Assert.Throws<AvisoComposicao>(() => nova.Conferir());
    }

    [Theory]
    [InlineData("application/pgp-signature", true)]
    [InlineData("application/pkcs7-signature", false)]
    public void ReconhecimentoNaoDesviaSmime(string protocolo, bool pgp)
    {
        var conteudo = new Multipart("signed");
        conteudo.ContentType.Parameters["protocol"] = protocolo;
        using var mime = new MimeMessage { Body = conteudo };
        Assert.Equal(pgp, SegurancaMime.OpenPgp(mime));
        Assert.NotEqual(pgp, SegurancaMime.Protegida(mime));
    }

    [Fact]
    public async Task ImportacaoRecusaArquivoInvalidoOuExtensoSemCadastrar()
    {
        using var lab = new LaboratorioComposicao();
        var cofre = new ChavesOpenPgp(lab.Cofre, "teste");
        using var invalido = new MemoryStream("Arquivo sem chaves"u8.ToArray());
        using var grande = new MemoryStream(new byte[ChavesOpenPgp.Limite + 1]);
        foreach (var arquivo in new[] { invalido, grande })
            await Assert.ThrowsAsync<AvisoComposicao>(() => cofre.ExaminarAsync(arquivo, "teste@teste.invalid", true, default));
        Assert.Empty(await cofre.ListarAsync(default));
    }
}
