using MimeKit;
using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Testes.Transporte;

public sealed class CicloDeContaTestes
{
    static readonly Conta Conta = new("caixa", "ana@teste.invalid",
        new("imap.teste.invalid", 993, "ana", Tls.Direto, Autenticacao.OAuth2),
        new("smtp.teste.invalid", 465, "ana", Tls.Direto, Autenticacao.OAuth2))
    {
        Identidades = [new("Ana", "ana@teste.invalid"), new("Equipe", "equipe@teste.invalid")],
        Pastas = new() { [FuncaoPasta.Rascunhos] = "Drafts", [FuncaoPasta.Enviados] = "Sent" }
    };

    sealed class Fabrica
    {
        public int Aberturas;
        public Func<bool, CancellationToken, Task<string>> Pedir = null!;
        public ICorreioRemoto Abrir(Conta conta, Func<bool, CancellationToken, Task<string>> credencial)
        {
            Interlocked.Increment(ref Aberturas);
            Pedir = credencial;
            return new ServidorEmMemoria { Conta = conta };
        }
    }

    [Theory]
    [InlineData("reautenticar")]
    [InlineData("pausar")]
    [InlineData("descartar")]
    public async Task RenovacaoAtrasadaNaoRessuscitaCredencialNemAlteraSessaoPosterior(string acao)
    {
        using var pasta = new Temporarios();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = prazo.Token;
        var comecou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var liberar = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fabrica = new Fabrica();
        await using var central = new CentralCorreio(new(pasta.Pasta), fabrica.Abrir)
        {
            Renovar = async (_, _, token) =>
            {
                using var registro = token.Register(() => cancelou.TrySetResult());
                comecou.TrySetResult();
                // Simula resposta já recebida do provedor imediatamente antes de pausar.
                await liberar.Task.WaitAsync(ct);
                return new Autorizacao("token-atrasado", "token-atrasado");
            }
        };
        await central.SalvarContaAsync(Conta, new("vencido", "vencido")
        {
            Renovar = new("app", "chave", DateTimeOffset.UtcNow.AddMinutes(-1))
        }, ct);
        var pedirAntigo = fabrica.Pedir;
        var obter = pedirAntigo(false, ct);
        await comecou.Task.WaitAsync(ct);
        var troca = acao switch
        {
            "pausar" => central.EsquecerCredencialAsync(Conta, ct),
            "descartar" => central.DisposeAsync().AsTask(),
            _ => central.SalvarContaAsync(Conta, new("atual", "atual"), ct)
        };
        await Task.WhenAny(cancelou.Task, troca).WaitAsync(ct);
        liberar.TrySetResult();
        await troca.WaitAsync(ct);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => obter);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pedirAntigo(true, ct));
        if (acao == "descartar")
        {
            Assert.Empty(central.Ativas);
            await Assert.ThrowsAsync<ObjectDisposedException>(() => central.IniciarAsync(ct));
            await Assert.ThrowsAsync<ObjectDisposedException>(() => central.AlterarAsync(p => p, ct));
            await Assert.ThrowsAsync<ObjectDisposedException>(() => central.SalvarContaAsync(Conta, new("a", "a"), ct));
        }
        else if (acao == "pausar")
        {
            Assert.False(central.Ativa(Conta.Id));
            await Assert.ThrowsAsync<InvalidOperationException>(() => central.SalvarContaAsync(Conta, null, ct));
        }
        else
        {
            Assert.Equal("atual", await fabrica.Pedir(true, ct));
            await central.DisposeAsync();
            await using var reaberta = new CentralCorreio(new(pasta.Pasta), fabrica.Abrir);
            await reaberta.IniciarAsync(ct);
            Assert.Equal("atual", await fabrica.Pedir(false, ct));
        }
    }

    [Fact]
    public async Task AberturasSimultaneasNaoDuplicamSessoesNemPerdemAlteracoesAoPausar()
    {
        using var pasta = new Temporarios();
        var fabrica = new Fabrica();
        await using (var primeira = new CentralCorreio(new(pasta.Pasta), fabrica.Abrir))
            await primeira.SalvarContaAsync(Conta, new("a", "b"), default);
        await using var central = new CentralCorreio(new(pasta.Pasta), fabrica.Abrir);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => central.IniciarAsync(default)));
        Assert.Equal(2, fabrica.Aberturas);
        Assert.Single(central.Ativas);
        await central.SalvarContaAsync(Conta with { Nome = "Edição posterior" }, null, default);
        await central.EsquecerCredencialAsync(Conta, default);
        Assert.Equal("Edição posterior", Assert.Single(central.Opcoes.Contas).Nome);
        Assert.False(central.Ativa(Conta.Id));
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => central.DisposeAsync().AsTask()));
    }

    [Fact]
    public async Task ReconfiguracaoDeServidorOuMetodoExigeNovaAutenticacao()
    {
        using var pasta = new Temporarios();
        var fabrica = new Fabrica();
        await using var central = new CentralCorreio(new(pasta.Pasta), fabrica.Abrir);
        await central.SalvarContaAsync(Conta, new("imap", "smtp"), default);
        foreach (var outra in new[]
        {
            Conta with { Smtp = Conta.Smtp with { Host = "outro.teste.invalid" } },
            Conta with { Smtp = Conta.Smtp with { Usuario = "outro" } },
            Conta with { Smtp = Conta.Smtp with { Tls = Tls.StartTls } },
            Conta with { Imap = Conta.Imap with { Autenticacao = Autenticacao.Senha } }
        })
            await Assert.ThrowsAsync<InvalidOperationException>(() => central.SalvarContaAsync(outra, null, default));
        Assert.Equal("smtp", await fabrica.Pedir(true, default));
        Assert.Equal(Conta, Assert.Single(central.Ativas).Conta);
    }

    [Fact]
    public async Task VinculoDivergenteImpedeEnvioAntesDoAcessoAQualquerServidor()
    {
        using var pasta = new Temporarios();
        var fabrica = new Fabrica();
        await using var central = new CentralCorreio(new(pasta.Pasta), fabrica.Abrir);
        var vinculo = new VinculoIdentidade(Conta.Id, "equipe@teste.invalid", Conta.Smtp with { Usuario = "equipe" },
            new() { [FuncaoPasta.Rascunhos] = "Outros" }, true, true, true, false);
        await central.AlterarAsync(p => p with { VinculosIdentidades = [vinculo] });
        central.ConferirIdentidade(Conta, Conta.Endereco, FuncaoPasta.Enviados);
        Assert.Throws<InvalidOperationException>(() => central.ConferirIdentidade(Conta, vinculo.Endereco, FuncaoPasta.Rascunhos));
        Assert.Throws<InvalidOperationException>(() => central.ConferirIdentidade(Conta, vinculo.Endereco, FuncaoPasta.Enviados));
        var local = new Servidor("127.0.0.1", 1, Conta.Endereco);
        await using var remoto = new CorreioMailKit(Conta with { Imap = local, Smtp = local }, (_, _) =>
            throw new Exception("Não pode solicitar credenciais.")) { ConferirIdentidade = central.ConferirIdentidade };
        using var m = new MimeMessage();
        m.From.Add(MailboxAddress.Parse(vinculo.Endereco));
        m.To.Add(MailboxAddress.Parse("destino@teste.invalid"));
        m.MessageId = "teste@teste.invalid";
        await Assert.ThrowsAsync<InvalidOperationException>(() => remoto.EnviarAsync(m, null, default));
        await central.AlterarAsync(p => p with { VinculosIdentidades = [vinculo with { Smtp = null, Pastas = [] }] });
        central.ConferirIdentidade(Conta, vinculo.Endereco, FuncaoPasta.Enviados);
        central.ConferirIdentidade(Conta, vinculo.Endereco, FuncaoPasta.Rascunhos);
    }
}
