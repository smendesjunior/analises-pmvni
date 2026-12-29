using MailKit;
using MimeKit;
using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Testes.Transporte;

public sealed class PoliticasTransporteTestes
{
    [Fact]
    public void ConfiguracaoMunicipalPreservaLocawebSemDescobrirContaOuPoliticaDeCopia()
    {
        var email = "teste-ficticio@vendanova.es.gov.br";
        var uma = Assert.IsType<Conta>(ContaProvedor.Sugerir(email));
        var outra = Assert.IsType<Conta>(ContaProvedor.Sugerir(email));
        Assert.NotEqual(uma.Id, outra.Id);
        Assert.Equal(new Servidor("email-ssl.com.br", 993, email), uma.Imap);
        Assert.Equal(new Servidor("email-ssl.com.br", 465, email), uma.Smtp);
        Assert.Equal(CopiaEnviados.Confirmar, uma.Copia);
        Assert.Empty(uma.Pastas);
    }

    [Theory]
    [InlineData(Autenticacao.Senha, Autenticacao.OAuth2)]
    [InlineData(Autenticacao.OAuth2, Autenticacao.Senha)]
    [InlineData(Autenticacao.OAuth2, Autenticacao.SenhaDeAplicativo)]
    [InlineData(Autenticacao.SenhaDeAplicativo, Autenticacao.OAuth2)]
    [InlineData(Autenticacao.Senha, Autenticacao.SenhaDeAplicativo)]
    public void MetodosDiferentesExigemCredenciaisSeparadasNosDoisSentidos(Autenticacao imap, Autenticacao smtp)
    {
        var modelo = ContaProvedor.Sugerir("teste-ficticio@vendanova.es.gov.br")!;
        var conta = modelo with
        {
            Imap = modelo.Imap with { Autenticacao = imap },
            Smtp = modelo.Smtp with { Autenticacao = smtp },
            Identidades = [new("Remetente de teste", "alias@laboratorio.invalid")]
        };
        Assert.Equal(UsoCredencial.Separar, ContaProvedor.CredencialSmtp(conta));
        Assert.Throws<ArgumentException>(() => ContaProvedor.AcessoManual(conta, "um", null, true));
        Assert.Throws<ArgumentException>(() => ContaProvedor.AcessoManual(conta, "um", "um", true));
        Assert.Throws<ArgumentException>(() => ContaProvedor.AcessoManual(conta, "um", "", true));
        var acesso = ContaProvedor.AcessoManual(conta, "um", "dois", false);
        Assert.Equal("um", acesso.Imap);
        Assert.Equal("dois", acesso.Smtp);
    }

    [Theory]
    [InlineData("teste-ficticio@vendanova.es.gov.br")]
    [InlineData("teste-ficticio@gmail.com")]
    [InlineData("teste-ficticio@outlook.com")]
    public void AliasNaoMudaAContaMasAReutilizacaoEmOutroServidorOuLoginExigeConfirmacao(string endereco)
    {
        var conta = ContaProvedor.Sugerir(endereco)! with
        {
            Identidades = [new("Remetente de teste", "alias@laboratorio.invalid")]
        };
        Assert.Equal(UsoCredencial.Compartilhar, ContaProvedor.CredencialSmtp(conta));
        Assert.Equal("um", ContaProvedor.AcessoManual(conta, "um", null, false).Smtp);
        var mudancas = new[]
        {
            conta with { Smtp = conta.Smtp with { Usuario = "alias@laboratorio.invalid" } },
            conta with { Imap = conta.Imap with { Host = "imap.laboratorio.invalid" } },
            conta with { Smtp = conta.Smtp with { Host = "smtp.laboratorio.invalid" } },
            conta with { Smtp = conta.Smtp with { Porta = 4443 } },
            conta with { Endereco = "alias@laboratorio.invalid" }
        };
        foreach (var outra in mudancas)
        {
            Assert.Equal(UsoCredencial.Confirmar, ContaProvedor.CredencialSmtp(outra));
            Assert.Throws<InvalidOperationException>(() => ContaProvedor.AcessoManual(outra, "um", null, false));
            Assert.Equal("um", ContaProvedor.AcessoManual(outra, "um", null, true).Smtp);
            Assert.Equal("dois", ContaProvedor.AcessoManual(outra, "um", "dois", false).Smtp);
        }
    }

    [Theory]
    [InlineData("a@outlook.com", "outlook.office365.com", "smtp-mail.outlook.com", 587, Tls.StartTls)]
    [InlineData("a@GMAIL.com", "imap.gmail.com", "smtp.gmail.com", 465, Tls.Direto)]
    public void OAuthSemIdFabricado(string email, string imap, string smtp, int porta, Tls tls)
    {
        var conta = Assert.IsType<Conta>(ContaProvedor.Sugerir(email));
        Assert.Equal(new Servidor(imap, 993, email, Tls.Direto, Autenticacao.OAuth2), conta.Imap);
        Assert.Equal(new Servidor(smtp, porta, email, tls, Autenticacao.OAuth2), conta.Smtp);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nome")]
    [InlineData("a@vendanova.es.gov.br.invalid")]
    [InlineData("Nome <a@gmail.com>")]
    [InlineData("a@gmail.com\r\nBcc: outro@laboratorio.invalid")]
    public void NaoInventaConfiguracao(string email) => Assert.Null(ContaProvedor.Sugerir(email));

    [Theory]
    [InlineData("keyword-legada", true, true)]
    [InlineData("$label1", true, true)]
    [InlineData("Processos Equipe", false, true)]
    [InlineData("Família/Equipe", false, true)]
    [InlineData("desconhecida]", false, true)]
    [InlineData("INBOX", true, false)]
    [InlineData("\\Deleted", false, false)]
    [InlineData("[Gmail]/Trash", false, false)]
    [InlineData("Teste\r\nUID", false, false)]
    public void ChavesNaoAlteramMarcadoresDeSistema(string chave, bool imap, bool gmail)
    {
        Assert.Equal(imap, CorreioMailKit.ChaveValida(chave, false));
        Assert.Equal(gmail, CorreioMailKit.ChaveValida(chave, true));
    }

    [Fact]
    public void PermanentFlagsRespeitaAsteriscoEChavesExistentes()
    {
        Assert.True(CorreioMailKit.PodeGravar("keyword-legada", MessageFlags.None, ["Keyword-Legada"]));
        Assert.True(CorreioMailKit.PodeGravar("nova", MessageFlags.UserDefined, []));
        Assert.False(CorreioMailKit.PodeGravar("nova", MessageFlags.Flagged, ["existente"]));
        Assert.False(CorreioMailKit.PodeGravar("\\Seen", MessageFlags.UserDefined, []));
        Assert.Throws<ArgumentException>(() => CorreioMailKit.ValidarNome("Grupos.Teste", '.'));
        CorreioMailKit.ValidarNome("Grupos.Teste", '/');
        Assert.Equal(FuncaoPasta.Enviados, CorreioMailKit.NomeConhecido("Sent Items"));
        Assert.Equal(FuncaoPasta.Comum, CorreioMailKit.NomeConhecido("MeuRascunho"));
        Assert.Equal(FuncaoPasta.Rascunhos, CorreioMailKit.NomeConhecido("Draft"));
        Assert.Equal(FuncaoPasta.Comum, CorreioMailKit.NomeConhecido("Sent-arquivo-pessoal"));
    }

    [Theory]
    [InlineData(1, "INBOX/Sent", "INBOX/Enviados")]
    [InlineData(3, "INBOX/Enviados", "INBOX/Sent")]
    public void HistoricoNaoTrocaDestinoNemMisturaOutrasPastas(int prioridade, string principal, string historico)
    {
        var papeis = CorreioMailKit.DistribuirPapeis([
            ("INBOX/Sent", (FuncaoPasta.Enviados, 1)),
            ("INBOX/Enviados", (FuncaoPasta.Enviados, prioridade)),
            ("INBOX/Drafts", (FuncaoPasta.Rascunhos, 2)),
            ("INBOX/Rascunhos", (FuncaoPasta.Rascunhos, 1)),
            ("Clientes/Sent", (FuncaoPasta.Comum, 0))
        ]);
        Assert.Equal((FuncaoPasta.Enviados, false), papeis[principal]);
        Assert.Equal((FuncaoPasta.Comum, true), papeis[historico]);
        Assert.Single(papeis.Values, p => p.OutrosEnvios);
        Assert.DoesNotContain("Clientes/Sent", papeis.Keys);
        Assert.Equal((FuncaoPasta.Rascunhos, false), papeis["INBOX/Drafts"]);
    }

    [Fact]
    public async Task NaoIniciaConexaoComIdentificadorAlheioOuCertificadoForaDoLaboratorio()
    {
        var conta = new Conta("a", "conta@exemplo.invalid", new("imap.exemplo.invalid", 993, "usuario"),
            new("smtp.exemplo.invalid", 465, "usuario"));
        Assert.Throws<ArgumentException>(() => CorreioMailKit.CriarLaboratorio(conta, "teste", new string('0', 64)));
        await using var sessao = new CorreioMailKit(conta, (_, _) => throw new InvalidOperationException());
        var outra = new Chave("outra", "INBOX", 1, 11);
        await Assert.ThrowsAsync<InvalidOperationException>(() => sessao.ResumoAsync(outra, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sessao.AlterarAsync(outra, new(Lida: true), default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sessao.ExcluirAsync(outra, default));
        Assert.Contains(HeaderId.Bcc, CorreioMailKit.OpcoesDeEnvio().HiddenHeaders);
        Assert.Contains(HeaderId.ResentBcc, CorreioMailKit.OpcoesDeEnvio().HiddenHeaders);
    }
}
