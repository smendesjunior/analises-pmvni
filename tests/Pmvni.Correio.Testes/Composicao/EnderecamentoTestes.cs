using MimeKit;
using Pmvni.Correio.Composicao;

namespace Pmvni.Correio.Testes.Composicao;

public class EnderecamentoTestes
{
    [Fact]
    public void ResponderATodosRespeitaReplyToNaoIncluiCcoNemAliasesProprios()
    {
        using var original = new MimeMessage();
        original.From.Add(MailboxAddress.Parse("automacao@origem.invalid"));
        original.ReplyTo.Add(MailboxAddress.Parse("retorno@origem.invalid"));
        original.To.AddRange(InternetAddressList.Parse("alias@editor.invalid, Cópia <colaborador@origem.invalid>"));
        original.Cc.AddRange(InternetAddressList.Parse("editor@editor.invalid, COLABORADOR@origem.invalid, outro@origem.invalid"));
        original.Bcc.Add(MailboxAddress.Parse("oculto@origem.invalid"));

        var conta = LaboratorioComposicao.Conta;
        Assert.Equal("alias@editor.invalid", Enderecamento.Escolher(conta, original.To.Mailboxes).Endereco);
        var resposta = Enderecamento.Resposta(conta, original, true);
        Assert.Equal("retorno@origem.invalid", Assert.Single(resposta.Para).Address);
        Assert.Equal(["colaborador@origem.invalid", "outro@origem.invalid"], resposta.Cc.Select(i => i.Address));
        Assert.Empty(resposta.Cco);
        Assert.Empty(Enderecamento.Resposta(conta, original, false).Cc);
    }

    [Fact]
    public void ResponderAoProprioEnvioMantemDestinatarioVisivel()
    {
        using var original = new MimeMessage();
        original.From.Add(MailboxAddress.Parse("alias@editor.invalid"));
        original.To.Add(MailboxAddress.Parse("externo@destino.invalid"));
        Assert.Equal("externo@destino.invalid", Assert.Single(Enderecamento.Resposta(LaboratorioComposicao.Conta, original, false).Para).Address);
    }

    [Theory]
    [InlineData("sem-dominio")]
    [InlineData("errado@")]
    [InlineData("a@b.invalid,,b@a.invalid")]
    [InlineData("email@dominio.invalid\r\nBcc: intruso@externo.invalid")]
    [InlineData("Cliente <email@dominio.invalid>; erro")]
    [InlineData("cliente@dominio.invalid;cliente@@dominio.invalid")]
    [InlineData("a..b@test.invalid")]
    [InlineData("a@invalido..invalid")]
    public void EnderecoInvalidoBloqueiaTodoEnvio(string texto) =>
        Assert.Throws<AvisoComposicao>(() => Enderecamento.Validar(texto, "", ""));

    [Fact]
    public void ValidaNomesComVirgulaGruposDuplicadosECco()
    {
        const string nome = "\"Lima, Ana\" <ana@exemplo.invalid>";
        var lidos = Enderecamento.Validar(nome + "; cliente@editor.invalid; ", "ANA@exemplo.invalid", "pessoa@editor.invalid");
        Assert.Equal(2, lidos.Para.Length);
        Assert.Equal("Lima, Ana", lidos.Para[0].Name);
        Assert.Empty(lidos.Cc);
        Assert.Equal("ana@exemplo.invalid", Assert.Single(lidos.Externos(LaboratorioComposicao.Conta, out var dominio)));
        Assert.Equal("editor.invalid", dominio);
        Assert.Throws<AvisoComposicao>(() => Enderecamento.Validar(nome, "", "ANA@exemplo.invalid"));
        Assert.Single(Enderecamento.Validar("", "", "restrito@editor.invalid").Cco);
    }

    [Fact]
    public void DominioDaContaNaoUsaAliasNemSufixosEIncluiCopiasOcultas()
    {
        var conta = LaboratorioComposicao.Conta with
        {
            Identidades = [new("Equipe externa", "alias@parceiro.invalid")]
        };
        var envio = Enderecamento.Validar("ana@EDITOR.invalid, outra@parceiro.invalid",
            "grupo@sub.editor.invalid, pessoa@editor.invalid.outro.invalid", "privado@meueditor.invalid");
        Assert.Equal(["outra@parceiro.invalid", "grupo@sub.editor.invalid",
            "pessoa@editor.invalid.outro.invalid", "privado@meueditor.invalid"], envio.Externos(conta, out var dominio));
        Assert.Equal("editor.invalid", dominio);
    }

    [Fact]
    public void DominioInternacionalUsaFormaNormalizadaInclusiveParaProtegerCco()
    {
        var conta = LaboratorioComposicao.Conta with { Endereco = "conta@café.invalid" };
        var envio = Enderecamento.Validar("equipe@xn--caf-dma.invalid", "", "x@outra.invalid");
        Assert.Equal(["x@outra.invalid"], envio.Externos(conta, out var dominio));
        Assert.Equal("xn--caf-dma.invalid", dominio);
        Assert.Throws<AvisoComposicao>(() => Enderecamento.Validar("membro@café.invalid", "", "membro@xn--caf-dma.invalid"));
    }

    [Theory]
    [InlineData("email-incompleto")]
    [InlineData("eu@localhost")]
    [InlineData("eu@[127.0.0.1]")]
    public void DominioNaoValidadoPedeRevisaoDeTodos(string endereco)
    {
        var envio = Enderecamento.Validar("x@editor.invalid", "y@editor.invalid", "z@outro.invalid");
        Assert.Equal(3, envio.Externos(LaboratorioComposicao.Conta with { Endereco = endereco }, out var dominio).Length);
        Assert.Null(dominio);
    }

    [Fact]
    public void SugestaoDeGrupoExpandeParaConferencia()
    {
        var grupo = new SugestaoDeContato("Revisão", "um@teste.invalid, dois@teste.invalid");
        const string entrada = "\"A, B\" <a@teste.invalid>; revisa";
        Assert.Equal(grupo, Assert.Single(Enderecamento.Sugerir([grupo], entrada)));
        var valor = Enderecamento.Completar(entrada, grupo);
        Assert.Equal(3, Enderecamento.Validar(valor, "", "").Para.Length);
    }

    [Theory]
    [InlineData("Re: projeto", false, "Re: projeto")]
    [InlineData("RES: seção", false, "RES: seção")]
    [InlineData("Processo 115/2027", true, "Enc: Processo 115/2027")]
    [InlineData("Fwd: projeto", true, "Fwd: projeto")]
    public void NaoMultiplicaPrefixos(string assunto, bool encaminhar, string esperado) =>
        Assert.Equal(esperado, Enderecamento.Assunto(assunto, encaminhar));
}
