namespace Pmvni.Correio.Testes;

public class EsperaDeProcessoTestes
{
    static readonly DateTimeOffset segunda = new(2026, 6, 8, 14, 0, 0, TimeSpan.FromHours(-3));
    const string enviados = "[Gmail]/E-mails enviados";
    static readonly Conta conta = new("a", "equipe@exemplo.invalid", new("imap.invalid", 993, "a"),
        new("smtp.invalid", 465, "a")) { Identidades = [new("Equipe", "alias@exemplo.invalid")] };
    static readonly Preferencias opcoes = new()
    {
        Contas = [conta],
        AnalistasDosProcessos = [new("a", "analista")],
        Etiquetas = [new("a", "analista", "Ana", "#336699", TipoEtiqueta.Responsavel),
            new("a", "outro", "Bia", "#336699", TipoEtiqueta.Responsavel)]
    };
    static readonly Resumo envio = new(new("a", enviados, 4, 1), "Processo 3210/2026", "Equipe <alias@exemplo.invalid>", segunda)
    {
        Para = "Pessoa <pessoa@exemplo.invalid>", MessageId = "pedido@exemplo.invalid", Etiquetas = ["analista"]
    };
    static readonly Resumo resposta = new(new("a", "INBOX", 7, 42), "Re: Processo 3210/2026",
        "Pessoa <pessoa@exemplo.invalid>", segunda.AddHours(3))
    {
        Para = conta.Endereco, MessageId = "retorno@exemplo.invalid", EmRespostaA = envio.MessageId
    };

    static Conversa Agrupar(params Resumo[] mensagens) =>
        Assert.Single(Conversas.Agrupar(mensagens, opcoes.Etiquetas, preferirEntrada: true));

    static EsperaDeProcesso? Calcular(params Resumo[] mensagens) =>
        EsperaDeProcesso.Calcular(Agrupar(mensagens), conta, opcoes, enviados);

    static DateTimeOffset? NaLista(Conversa conversa, Cartao? alvo = null, PreferenciaConversa? preferencia = null,
        FuncaoPasta pasta = FuncaoPasta.Entrada, bool acompanhadas = false) =>
        EsperaDeProcesso.DesdeNaLista(conversa, alvo ?? conversa.Ultima, conta, preferencia ?? new(conversa.Id),
            pasta, enviados, segunda.AddDays(25), acompanhadas);

    [Fact]
    public void ListaGeralUsaUltimaEntradaAteOcorrerRespostaEReiniciaComNovoPedido()
    {
        var entrada = resposta with { Lida = true };
        Assert.Equal(entrada.Data, NaLista(Agrupar(entrada)));
        Assert.Null(NaLista(Agrupar(entrada with { Respondida = true })));
        var copia = entrada with { Chave = new("a", "Arquivo", 1, 99), Respondida = true };
        Assert.Null(NaLista(Agrupar(entrada, copia)));
        var saida = envio with { Data = segunda.AddDays(1) };
        var resolvida = Agrupar(entrada, saida);
        Assert.Null(NaLista(resolvida, resolvida.Cartoes[0]));
        Assert.Null(NaLista(resolvida));
        var novo = entrada with { MessageId = "novo@exemplo.invalid", Data = segunda.AddDays(4),
            Chave = new("a", "INBOX", 7, 81) };
        var reaberta = Agrupar(entrada, novo, saida);
        Assert.Null(NaLista(reaberta, reaberta.Cartoes[0]));
        Assert.Equal(novo.Data, NaLista(reaberta));
        var rascunho = Agrupar(entrada, saida with { Rascunho = true });
        Assert.Equal(entrada.Data, NaLista(rascunho, rascunho.Cartoes[0]));
        Assert.Null(NaLista(rascunho));
    }

    [Fact]
    public void AvisosSemDataEPastasDeDescarteNaoGeramDias()
    {
        foreach (var m in new[] { resposta with { Automatica = true }, resposta with { Data = default },
            resposta with { Data = segunda.AddDays(27) }, resposta with { De = "noreply@exemplo.invalid" },
            resposta with { De = "" }, resposta with { Rascunho = true }, envio })
            Assert.Null(NaLista(Agrupar(m)));
        foreach (var pasta in new[] { FuncaoPasta.Rascunhos, FuncaoPasta.Modelos, FuncaoPasta.Spam,
            FuncaoPasta.Lixeira, FuncaoPasta.Enviados })
            Assert.Null(NaLista(Agrupar(resposta), pasta: pasta));
    }

    [Fact]
    public void EsperaDoEnvioNaoSeConfundeComPrazoManualOuMensagemJaRespondida()
    {
        var grupo = Agrupar(envio);
        var v = PreferenciaConversa.Criar(grupo) with { EnvioAutomatico = envio.Data, PrazoAutomatico = segunda.AddDays(7) };
        Assert.Equal(envio.Data, NaLista(grupo, preferencia: v, pasta: FuncaoPasta.Enviados));
        Assert.Equal(envio.Data, NaLista(grupo, preferencia: v, acompanhadas: true));
        var resolvida = Agrupar(envio, resposta);
        Assert.Null(NaLista(resolvida, resolvida.Cartoes[0], v, acompanhadas: true));
        Assert.Null(NaLista(Agrupar(resposta), preferencia: v, acompanhadas: true));
        Assert.Null(NaLista(resolvida, preferencia: new(resolvida.Id, Prazo: segunda.AddDays(1)), acompanhadas: true));
        Assert.Equal(resposta.Data, NaLista(resolvida, preferencia: new(resolvida.Id, Aguardando: true), acompanhadas: true));
    }

    [Fact]
    public void UsaDataDoEnvioComEtiquetaHerdadaEPreservaReferenciaEmEnviados()
    {
        var origem = resposta with { Data = segunda.AddDays(-2), EmRespostaA = "", Etiquetas = ["analista"] };
        var pedido = envio with { Etiquetas = [], EmRespostaA = origem.MessageId };
        var copia = pedido with { Chave = new("a", "INBOX", 7, 43) };
        var c = Agrupar(origem, pedido, copia);
        Assert.Equal(copia.Chave, c.Ultima.Mensagem.Chave);
        var espera = Assert.IsType<EsperaDeProcesso>(EsperaDeProcesso.Calcular(c, conta, opcoes, enviados));
        Assert.Equal(pedido.Chave, espera.Vinculo.Referencia);
        Assert.Equal(segunda, espera.Envio);
        Assert.Equal(segunda.AddDays(7), espera.Vencimento);
        Assert.Contains(pedido.MessageId, espera.Vinculo.Vinculos!);
        Assert.True(espera.Vinculo.Localizar(Agrupar(origem)));
    }

    [Fact]
    public void RespostaHumanaEncerraENovoEnvioReiniciaAContagem()
    {
        Assert.True(EsperaDeProcesso.Resposta(conta, resposta));
        Assert.Null(Calcular(envio, resposta));
        var novo = envio with { Chave = new("a", enviados, 4, 2), Data = segunda.AddDays(1),
            MessageId = "segundo@exemplo.invalid", EmRespostaA = resposta.MessageId };
        var espera = Assert.IsType<EsperaDeProcesso>(Calcular(novo, envio, resposta));
        Assert.Equal(novo.Chave, espera.Vinculo.Referencia);
        Assert.Equal(segunda.AddDays(8), espera.Vencimento);
    }

    [Theory]
    [InlineData("equipe@exemplo.invalid", "Re: Processo 3210/2026")]
    [InlineData("Nome <ALIAS@exemplo.invalid>", "Re: Processo 3210/2026")]
    [InlineData("Mail Delivery System <mailer-daemon@exemplo.invalid>", "Falha")]
    [InlineData("postmaster@exemplo.invalid", "Erro de entrega")]
    [InlineData("no-reply@exemplo.invalid", "Recebido")]
    [InlineData("pessoa@exemplo.invalid", "Resposta automática: Processo 3210/2026")]
    [InlineData("pessoa@exemplo.invalid", "Automatic reply: Processo 3210/2026")]
    [InlineData("pessoa@exemplo.invalid", "Out of office: Processo 3210/2026")]
    [InlineData("", "Re: Processo 3210/2026")]
    public void CopiaPropriaOuAvisoAutomaticoNaoDaBaixa(string remetente, string assunto)
    {
        var aviso = resposta with { De = remetente, Assunto = assunto };
        Assert.False(EsperaDeProcesso.Resposta(conta, aviso));
        Assert.Equal(envio.Chave, Calcular(envio, aviso)?.Vinculo.Referencia);
    }

    [Fact]
    public void RespeitaCabecalhoAutomaticoERascunhoMesmoComAssuntoDeRespostaHumana()
    {
        foreach (var ignorada in new[] { resposta with { Automatica = true }, resposta with { Rascunho = true } })
        {
            Assert.False(EsperaDeProcesso.Resposta(conta, ignorada));
            Assert.Equal(segunda, Calcular(envio, ignorada)?.Envio);
        }
        Assert.Null(Calcular(envio with { Automatica = true }));
    }

    [Fact]
    public void ExigeProcessoRemetenteProprioDestinatarioExternoEPastaConfirmada()
    {
        Assert.Null(Calcular(envio with { Assunto = "Relatório" }));
        Assert.Null(Calcular(envio with { Rascunho = true }));
        Assert.Null(Calcular(envio with { Chave = new("a", "INBOX", 4, 8) }));
        Assert.Null(Calcular(envio with { De = resposta.De }));
        Assert.Null(Calcular(envio with { Para = conta.Endereco }));
        Assert.NotNull(Calcular(envio with { Para = conta.Endereco, Cc = resposta.De }));
        Assert.Null(Calcular(envio with { MessageId = "" }));
        Assert.False(EsperaDeProcesso.Resposta(conta, resposta with { Chave = new("b", "INBOX", 1, 1) }));
    }

    [Fact]
    public void AntesDaBuscaExigeEnvioVerificavelMasPermiteHerdarAnalistaDepois()
    {
        Assert.True(EsperaDeProcesso.Candidato(envio with { Etiquetas = [] }, conta, enviados));
        Assert.False(EsperaDeProcesso.Candidato(envio with { Data = DateTimeOffset.UnixEpoch }, conta, enviados));
        Assert.False(EsperaDeProcesso.Candidato(envio with { Assunto = "Relatório" }, conta, enviados));
        Assert.False(EsperaDeProcesso.Candidato(envio with { Para = "" }, conta, enviados));
        Assert.False(EsperaDeProcesso.Candidato(envio with { MessageId = "<>" }, conta, enviados));
        Assert.False(EsperaDeProcesso.Candidato(envio with { Automatica = true }, conta, enviados));
        Assert.False(EsperaDeProcesso.Candidato(envio, conta with { Id = "b" }, enviados));
        Assert.False(EsperaDeProcesso.Candidato(envio with { Chave = resposta.Chave }, conta, "INBOX"));
    }

    [Fact]
    public void ResponsavelExplicitoDaMensagemTemPrioridadeEChavesHomonimasSaoIsoladas()
    {
        var anterior = resposta with { Data = segunda.AddHours(-1), Etiquetas = ["analista"] };
        Assert.Null(Calcular(anterior, envio with { Etiquetas = ["outro"] }));
        var c = Agrupar(envio);
        Assert.Null(EsperaDeProcesso.Calcular(c, conta, opcoes with { AnalistasDosProcessos = [new("b", "analista")] }, enviados));
        var semFiltro = opcoes with { AnalistasDosProcessos = [] };
        Assert.NotNull(EsperaDeProcesso.Calcular(Agrupar(envio with { Etiquetas = [] }), conta, semFiltro, enviados));
    }

    [Fact]
    public void GmailUsaThreadMesmoSemMessageIdEOAssuntoSozinhoNaoUneConversas()
    {
        var pedido = envio with { MessageId = "", GmailThreadId = 83, GmailMessageId = 199 };
        var retorno = resposta with { EmRespostaA = "", GmailThreadId = 83, GmailMessageId = 202 };
        Assert.Equal(83UL, Calcular(pedido)?.Vinculo.GmailThreadId);
        Assert.Null(Calcular(pedido, retorno));
        var separada = Agrupar(retorno with { GmailThreadId = 84 });
        Assert.False(Calcular(pedido)!.Vinculo.Localizar(separada));
    }
}
