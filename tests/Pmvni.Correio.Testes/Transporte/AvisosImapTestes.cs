using System.Threading.Channels;

namespace Pmvni.Correio.Testes.Transporte;

public sealed class AvisosImapTestes
{
    [Theory]
    [InlineData("Ana <ana@teste.invalid>", "<b>Parecer</b> &amp; revisão<script>erro()</script>",
        "E-mail · Ana <ana@teste.invalid>", "Parecer & revisão")]
    [InlineData("ana@teste.invalid", "&lt;p&gt;Análise&lt;/p&gt;", "E-mail · ana@teste.invalid", "Análise")]
    [InlineData("\"Bia &amp; João\" <bia@teste.invalid>", "Relação < 3 e custo > 20",
        "E-mail · Bia & João <bia@teste.invalid>", "Relação < 3 e custo > 20")]
    [InlineData("ana@teste.invalid", "Olá\r\n equipe 👩🏽‍💻", "E-mail · ana@teste.invalid", "Olá equipe 👩🏽‍💻")]
    [InlineData("", "<style>body{color: red}</style>", "Novo e-mail", "(Sem assunto)")]
    [InlineData("", "=?UTF-8?B?!!!?=", "Novo e-mail", "(Sem assunto)")]
    public void AvisoUsaSomenteCabecalhosLegiveis(string de, string assunto, string titulo, string texto)
    {
        var mensagem = new Resumo(new("a", "INBOX", 1, 2), assunto, de, DateTimeOffset.UtcNow)
            { Previa = "Corpo reservado." };
        var chegada = new Chegada(mensagem, "token", true, false);
        Assert.Equal((titulo, texto), chegada.TextoDoAviso());
        Assert.Equal(("Novo e-mail", "Você recebeu uma mensagem. Abra a conversa para ler."),
            (chegada with { MostrarPrevia = false }).TextoDoAviso());
    }

    [ComServidor]
    public async Task ChegadaDuranteBuscaEContagemDeEtiquetasPreservaConteudoERetomaIdle()
    {
        using var pasta = new Temporarios();
        await using var lab = await ServidorDeEnsaio.CriarAsync("--incremental");
        var remoto = lab.Sessao();
        await using var central = new CentralCorreio(new(pasta.Pasta), (_, _) => remoto);
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ct = prazo.Token;
        var avisos = Channel.CreateUnbounded<Chegada>();
        central.Chegou += chegada => avisos.Writer.TryWrite(chegada);
        await central.AlterarAsync(p => p with { Contas = [remoto.Conta], MostrarPrevia = true }, ct);
        await central.IniciarAsync(ct);
        while ((await lab.EstatisticasAsync()).GetValueOrDefault("IDLE") == 0)
            await Task.Delay(100, ct);
        var antes = await lab.EstatisticasAsync();
        Assert.Equal(2, central.NaoLidas);
        async Task ConferirBuscaAsync()
        {
            bool achou = false;
            await foreach (var etapa in ConsultaDeEtiquetas.BuscarAsync(remoto, new(remoto.Conta.Id, "keyword-legada"), ct))
            {
                Assert.Empty(etapa.Avisos);
                achou |= etapa.Itens.Any(i => i.Etiquetas.Contains("keyword-legada"));
            }
            Assert.True(achou);
        }
        var pastas = await remoto.PastasAsync(ct);
        var busca = ConferirBuscaAsync();
        var totais = ConsultaDeEtiquetas.ContarAsync(remoto, pastas, central.Opcoes, ct);
        await lab.ControlarAsync("receber-aviso");
        await Task.WhenAll(busca, totais);
        Assert.Equal(1, (await totais)["keyword-legada"]);
        var aviso = await avisos.Reader.ReadAsync(ct);
        Assert.Equal(("E-mail · Bia São José <bia@laboratorio.invalid>", "Revisão & análise"), aviso.TextoDoAviso());
        Assert.Equal(aviso.Mensagem.Chave, await central.ResolverAvisoAsync(aviso.Token, ct));
        Assert.Equal(3, central.NaoLidas);
        while ((await lab.EstatisticasAsync())["IDLE"] <= antes["IDLE"])
            await Task.Delay(100, ct);
        await central.AlterarAsync(p => p with { MostrarPrevia = false }, ct);
        await lab.ControlarAsync("receber");
        var seguinte = await avisos.Reader.ReadAsync(ct);
        Assert.Equal(aviso.Mensagem.Chave.Uid + 1, seguinte.Mensagem.Chave.Uid);
        Assert.Equal(("Novo e-mail", "Você recebeu uma mensagem. Abra a conversa para ler."), seguinte.TextoDoAviso());
        Assert.Equal(seguinte.Mensagem.Chave, await central.ResolverAvisoAsync(seguinte.Token, ct));
        Assert.Equal(4, central.NaoLidas);
        Assert.False(avisos.Reader.TryRead(out _));
        Assert.Equal(0, (await lab.EstatisticasAsync()).GetValueOrDefault("corpos"));
    }
}
