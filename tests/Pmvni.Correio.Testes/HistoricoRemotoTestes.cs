namespace Pmvni.Correio.Testes;

public sealed class HistoricoRemotoTestes
{
    static readonly PastaRemota[] Pastas =
    [
        new("Junk", FuncaoPasta.Spam), new("INBOX", FuncaoPasta.Entrada),
        new("Geral", Selecionavel: false), new("Sent", FuncaoPasta.Enviados, UidValidity: 4),
        new("Trash", FuncaoPasta.Lixeira), new("Models", FuncaoPasta.Modelos), new("Sent")
    ];

    static Resumo Mensagem(uint uid, uint pai = 0, string pasta = "INBOX") =>
        new(new("a", pasta, 4, uid), "Processo 100/2026", "autor@laboratorio.invalid",
            DateTimeOffset.UnixEpoch.AddMinutes(uid))
        {
            Para = "destino@laboratorio.invalid",
            MessageId = $"{uid}@id.invalid",
            EmRespostaA = pai > 0 ? $"<{pai}@id.invalid>" : ""
        };

    static ServidorEmMemoria Laboratorio(Resumo[] mensagens, List<string> visitadas, int pagina = 75) =>
        new()
        {
            Consultar = (pasta, q, antes, limite) =>
            {
                visitadas.Add(pasta);
                var candidatos = mensagens.Where(m => m.Chave.Pasta == pasta &&
                    (antes == null || m.Chave.Uid < antes) &&
                    (q.GmailThreadId.HasValue ? m.GmailThreadId == q.GmailThreadId :
                        Conversas.Referencias(m).Intersect(q.Referencias!).Any()))
                    .OrderByDescending(m => m.Chave.Uid).ToArray();
                int tamanho = Math.Min(pagina, limite);
                return new(candidatos.Take(tamanho).ToArray(), candidatos.Length > tamanho, 4);
            }
        };

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(3, false)]
    public async Task EmRespostaAIsoladoLigaQuatroMensagensEntrePastasSemUsarAssunto(int indice, bool completa)
    {
        var mensagens = new[]
        {
            Mensagem(1), Mensagem(2, 1, "Sent"), Mensagem(3, 2) with { Assunto = "Retificação" },
            Mensagem(4, 3, "Sent"), Mensagem(5), Mensagem(6, 3, "Junk"), Mensagem(7, 2, "Trash")
        };
        var visitadas = new List<string>();
        var servidor = Laboratorio(mensagens, visitadas, pagina: 1);
        var r = await Buscador.HistoricoAsync(servidor, mensagens[indice], Pastas, default, completa);
        Assert.Empty(r.Avisos);
        Assert.Equal([1u, 2u, 3u, 4u], r.Itens.Select(m => m.Chave.Uid).Order());
        Assert.Equal(4, Assert.Single(Conversas.Agrupar(r.Itens, [])).Cartoes.Count);
        Assert.Equal(mensagens[indice].Chave.Pasta, visitadas.First());
        Assert.Equal(["INBOX", "Sent"], visitadas.Distinct().Order());
        Assert.InRange(visitadas.Count, 2, 16);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AberturaELoteConferemDescendentesQuePerderamParteDasReferencias(bool lote)
    {
        var origem = Mensagem(1);
        var servidor = Laboratorio([origem, Mensagem(2, 1),
            Mensagem(3, 2) with { Referencias = [origem.MessageId, "2@id.invalid"] }, Mensagem(4, 3)], []);
        var r = await Buscador.HistoricoAsync(servidor, origem, Pastas, default, verificarTodaConversa: lote);
        Assert.False(r.Parcial);
        Assert.Equal(4, r.Itens.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LeituraInicialIndependeDeVerificacaoECancelaAoSair(bool cancelar)
    {
        var origem = Mensagem(1);
        var servidor = Laboratorio([origem, Mensagem(2, 1),
            Mensagem(3, 2) with { Referencias = [origem.MessageId, "2@id.invalid"] }, Mensagem(4, 3)], []);
        using var prazo = new CancellationTokenSource();
        await using var etapas = Buscador.EtapasHistoricoAsync(servidor, origem, Pastas, prazo.Token).GetAsyncEnumerator();
        Assert.True(await etapas.MoveNextAsync());
        var primeira = etapas.Current;
        Assert.True(primeira.ConferindoHistorico);
        Assert.True(primeira.Parcial);
        Assert.Equal(3, primeira.Itens.Count);
        Assert.Equal(2, servidor.Consultas.Count);
        if (cancelar)
        {
            await prazo.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => etapas.MoveNextAsync().AsTask());
            Assert.Equal(2, servidor.Consultas.Count);
            return;
        }
        Assert.True(await etapas.MoveNextAsync());
        Assert.Equal(4, etapas.Current.Itens.Count);
        Assert.False(etapas.Current.Parcial);
        Assert.False(await etapas.MoveNextAsync());
        Assert.Equal(3, primeira.Itens.Count);
        Assert.Equal(2, servidor.Consultas.Count(c => c.Referencias!.Contains(origem.MessageId)));
    }

    [Fact]
    public async Task CicloTerminaESoUsaIdsLigadosAoAlvo()
    {
        var alvo = Mensagem(1, 2);
        var servidor = Laboratorio([alvo, Mensagem(2, 3), Mensagem(3, 1), Mensagem(4)], []);
        var r = await Buscador.HistoricoAsync(servidor, alvo, Pastas, default, true);
        Assert.Empty(r.Avisos);
        Assert.Equal(3, r.Itens.Count);
        Assert.InRange(servidor.Consultas.Count, 1, 4);
    }

    [Fact]
    public async Task MesmoIdComDestinatariosDiferentesNaoServeDePonteParaOutraConversa()
    {
        var alvo = Mensagem(1);
        var repetida = alvo with { Chave = new("a", "Sent", 4, 8), Para = "outra@laboratorio.invalid", EmRespostaA = "9@id.invalid" };
        var servidor = Laboratorio([alvo, repetida, Mensagem(9)], []);
        var r = await Buscador.HistoricoAsync(servidor, alvo, Pastas, default, true);
        var grupos = Conversas.Agrupar(r.Itens, []);
        Assert.Equal(2, grupos.Count);
        Assert.Single(grupos.Single(g => g.Contem(alvo.Chave)).Cartoes);
        Assert.DoesNotContain(servidor.Consultas, c => c.Referencias!.Contains("9@id.invalid"));
    }

    [Fact]
    public async Task GmailPesquisaUmaVezPorPastaEConservaAsOcorrencias()
    {
        var alvo = Mensagem(1) with { GmailThreadId = 81, GmailMessageId = 82 };
        var outra = Mensagem(3) with { GmailThreadId = 81, GmailMessageId = 83 };
        var pastas = new List<string>();
        var servidor = Laboratorio([alvo, outra, alvo with { Chave = new("a", "Sent", 4, 5) },
            Mensagem(7, 1) with { GmailThreadId = 91 }], pastas);
        var r = await Buscador.HistoricoAsync(servidor, alvo, Pastas, default, true);
        Assert.Empty(r.Avisos);
        Assert.Equal(["INBOX", "Sent"], pastas);
        Assert.Equal(3, r.Itens.Count);
        Assert.Equal(2, Assert.Single(Conversas.Agrupar(r.Itens, [])).Cartoes.Count);
    }

    [Theory]
    [InlineData("validade")]
    [InlineData("conta")]
    [InlineData("pasta")]
    [InlineData("cursor")]
    [InlineData("ausente")]
    [InlineData("semProgresso")]
    [InlineData("inacessivel")]
    public async Task ConsultaInconsistenteImpedeTratarUmLoteParcialComoCompleto(string falha)
    {
        var alvo = Mensagem(1);
        var outro = Mensagem(2, 1, "Sent");
        var servidor = new ServidorEmMemoria
        {
            Consultar = (pasta, _, _, _) => pasta == "INBOX" ?
                new(falha == "ausente" ? [] : [alvo], false, 4) : falha switch
                {
                    "validade" => new([outro with { Chave = new("a", "Sent", 5, 2) }], false, 5),
                    "conta" => new([outro with { Chave = new("b", "Sent", 4, 2) }], false, 4),
                    "pasta" => new([alvo], false, 4),
                    "cursor" => new([outro], true, 4),
                    "semProgresso" => new([], true, 4),
                    "inacessivel" => throw new IOException(),
                    _ => new([], false, 4)
                }
        };
        var r = await Buscador.HistoricoAsync(servidor, alvo, Pastas, default, true);
        Assert.True(r.Parcial);
        Assert.NotEmpty(r.Avisos);
        Assert.All(r.Itens, m => Assert.Equal("a", m.Chave.ContaId));
        Assert.All(r.Itens, m => Assert.Equal(4u, m.Chave.UidValidity));
        Assert.InRange(servidor.Consultas.Count, 1, 5);
    }

    [Fact]
    public async Task CancelamentoEOrigemDeOutraContaNaoDisparamPesquisas()
    {
        var s = Laboratorio([], []);
        var alvo = Mensagem(1);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Buscador.HistoricoAsync(s, alvo, Pastas, new CancellationToken(true)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Buscador.HistoricoAsync(s,
            alvo with { Chave = alvo.Chave with { ContaId = "b" } }, Pastas, default));
        Assert.Empty(s.Consultas);
    }

    [Fact]
    public async Task ReferenciasDemaisTemLimiteEAvisoExplicito()
    {
        var alvo = Mensagem(1) with { Referencias = Enumerable.Range(1, 700).Select(i => $"{i}@exemplo.invalid").ToArray() };
        var servidor = Laboratorio([alvo], []);
        var r = await Buscador.HistoricoAsync(servidor, alvo, [new("INBOX")], default, true);
        Assert.True(r.Parcial);
        Assert.Equal(32, servidor.Consultas.Count);
        Assert.All(servidor.Consultas, q => Assert.InRange(q.Referencias!.Length, 1, 20));
    }
}
