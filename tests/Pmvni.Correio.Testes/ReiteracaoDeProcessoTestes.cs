namespace Pmvni.Correio.Testes;

public class ReiteracaoDeProcessoTestes
{
    static readonly Conta conta = new ServidorEmMemoria().Conta;
    static readonly Preferencias opcoes = new()
    {
        Contas = [conta],
        AnalistasDosProcessos = [new("a", "ana")],
        Etiquetas = [new("a", "ana", "Ana", "#336699", TipoEtiqueta.Responsavel),
            new("a", "bia", "Bia", "#336699", TipoEtiqueta.Responsavel)]
    };
    static readonly Resumo envio = new(new("a", "Sent", 4, 12), "Processo 3210/2026", conta.Endereco,
        new DateTimeOffset(2026, 6, 8, 14, 0, 0, TimeSpan.FromHours(-3)))
    {
        MessageId = "pedido@exemplo.invalid", Para = "autor@exemplo.invalid", Etiquetas = ["ana"]
    };
    static readonly Resumo reiteracao = envio with
    {
        Chave = envio.Chave with { Uid = 13 }, Assunto = "Reitero o pedido de documentos",
        MessageId = "reiteracao@exemplo.invalid", EmRespostaA = envio.MessageId,
        Data = envio.Data.AddDays(1), Etiquetas = []
    };

    static EsperaDeProcesso? Calcular(params Resumo[] mensagens) =>
        EsperaDeProcesso.Calcular(Assert.Single(Conversas.Agrupar(mensagens, opcoes.Etiquetas)), conta, opcoes, "Sent");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReiteracaoNoHistoricoDoProcessoReiniciaContagemMesmoSemRepetirNumero(bool gmail)
    {
        var primeira = gmail ? envio with { GmailThreadId = 42 } : envio;
        var segunda = gmail ? reiteracao with { GmailThreadId = 42, EmRespostaA = "" } : reiteracao;
        var espera = Assert.IsType<EsperaDeProcesso>(Calcular(primeira, segunda));
        Assert.Equal(segunda.Chave, espera.Vinculo.Referencia);
        Assert.Equal(segunda.Data, espera.Envio);
        Assert.Equal(segunda.Data.AddDays(7), espera.Vencimento);
    }

    [Fact]
    public void ReiteracaoComOutroResponsavelExplicitoNaoDeixaPrazoDoAnalistaAnterior()
    {
        Assert.Null(Calcular(envio, reiteracao with { Etiquetas = ["bia"] }));
    }

    [Fact]
    public void ConversaSemProcessoMesmoComEtiquetaNaoGeraPrazo()
    {
        Assert.Null(Calcular(envio with { Assunto = "Reunião" }, reiteracao));
        Assert.Null(Calcular(reiteracao with { Etiquetas = ["ana"] }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SomenteVinculoAtivoNaMesmaContaMotivaConsultaSemNumero(bool gmail)
    {
        var primeira = gmail ? envio with { GmailThreadId = 42 } : envio;
        var segunda = gmail ? reiteracao with { GmailThreadId = 42, EmRespostaA = "" } : reiteracao;
        var grupo = Assert.Single(Conversas.Agrupar([primeira], opcoes.Etiquetas));
        var ativas = opcoes.Alterar(grupo, p => p with { PrazoAutomatico = envio.Data.AddDays(7), EnvioAutomatico = envio.Data });
        var avulsa = gmail ? segunda with { GmailThreadId = 43 } : segunda with { EmRespostaA = "pessoal@exemplo.invalid" };
        var outraConta = conta with { Id = "b" };
        Assert.True(EsperaDeProcesso.Candidato(segunda, conta, "Sent", ativas));
        Assert.False(EsperaDeProcesso.Candidato(avulsa, conta, "Sent", ativas));
        Assert.False(EsperaDeProcesso.Candidato(segunda with { Chave = segunda.Chave with { ContaId = "b" } },
            outraConta, "Sent", ativas));
        var manual = opcoes.Alterar(grupo, p => p with { Prazo = envio.Data.AddDays(1) });
        Assert.False(EsperaDeProcesso.Candidato(segunda, conta, "Sent", manual));
    }

    [Fact]
    public void RespostaExternaTambemEmEnviadosEncerraAEspera()
    {
        var retorno = reiteracao with { De = envio.Para, Para = envio.De, Chave = new("a", "INBOX", 5, 14) };
        var copia = retorno with { Chave = reiteracao.Chave };
        Assert.Null(Calcular(envio, retorno, copia));
    }

    [Fact]
    public async Task ConferenciaIncrementalDetectaReiteracaoVinculadaAntesDeVencer()
    {
        using var perfil = new Temporarios();
        var correio = new List<Resumo> { envio };
        await using var remoto = new ServidorEmMemoria
        {
            Consultar = (pasta, consulta, antes, limite) => new(correio.Where(m => m.Chave.Pasta == pasta &&
                (antes == null || m.Chave.Uid < antes) && (consulta.UidMinimo == null || m.Chave.Uid >= consulta.UidMinimo) &&
                (consulta.Referencias == null || Conversas.Referencias(m).Any(consulta.Referencias.Contains)))
                .OrderByDescending(m => m.Chave.Uid).Take(limite).ToArray(), false, 4)
        };
        remoto.Itens[envio.Chave] = (envio, "");
        await using var central = new CentralCorreio(new(perfil.Pasta), (_, _) => remoto);
        await central.AlterarAsync(_ => opcoes);
        await central.IniciarAsync(default);
        Assert.True(await central.ConferirProcessosAsync(remoto, true, envio.Data, default));
        Assert.Equal(envio.Data, Assert.Single(central.Opcoes.Conversas).EnvioAutomatico);
        correio.Add(reiteracao);
        remoto.Itens[reiteracao.Chave] = (reiteracao, "");
        Assert.True(await central.ConferirProcessosAsync(remoto, false, reiteracao.Data, default));
        Assert.Equal(reiteracao.Data, Assert.Single(central.Opcoes.Conversas).EnvioAutomatico);
    }
}
