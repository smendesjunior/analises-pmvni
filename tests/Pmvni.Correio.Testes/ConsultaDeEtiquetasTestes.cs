namespace Pmvni.Correio.Testes;

public sealed class ConsultaDeEtiquetasTestes
{
    static readonly PastaRemota[] Pastas =
    [
        new("INBOX", FuncaoPasta.Entrada, UidValidity: 4), new("Sent", FuncaoPasta.Enviados),
        new("Arquivo", Assinada: false), new("Spam", FuncaoPasta.Spam), new("Lixeira", FuncaoPasta.Lixeira),
        new("Modelos", FuncaoPasta.Modelos), new("Raiz", Selecionavel: false), new("Sent")
    ];
    static readonly Preferencias Opcoes = new()
    {
        Etiquetas =
        [
            new("a", "titular", "Equipe", "#123456", TipoEtiqueta.Responsavel),
            new("a", "plantao", "Equipe", "#654321", TipoEtiqueta.Responsavel),
            new("a", "urgente", "Urgente", "#FF0000", TipoEtiqueta.Categoria)
        ]
    };

    static Resumo Mensagem(uint uid, string pasta = "INBOX", params string[] marcas) =>
        new(new("a", pasta, 4, uid), "Mesmo assunto", "autor@laboratorio.invalid", DateTimeOffset.UnixEpoch.AddMinutes(uid))
        { MessageId = $"{uid}@laboratorio.invalid", Etiquetas = marcas };

    // Simula o SEARCH da pasta e força a continuação mesmo em conversas pequenas.
    static ServidorEmMemoria Laboratorio(Resumo[] mensagens, int pagina = 1, PastaRemota[]? pastas = null) => new()
    {
        ListarPastas = _ => Task.FromResult<IReadOnlyList<PastaRemota>>(pastas ?? Pastas),
        Consultar = (pasta, q, antes, limite) =>
        {
            var itens = mensagens.Where(m => m.Chave.Pasta == pasta && (antes == null || m.Chave.Uid < antes) &&
                (!q.NaoLidas || !m.Lida) &&
                (q.ChavesEtiquetas == null || m.Etiquetas.Intersect(q.ChavesEtiquetas, m.ComparadorEtiquetas).Any()) &&
                (q.GmailThreadId.HasValue ? q.GmailThreadId == m.GmailThreadId :
                    q.Referencias == null || Conversas.Referencias(m).Intersect(q.Referencias).Any()))
                .OrderByDescending(m => m.Chave.Uid).ToArray();
            int tamanho = Math.Min(pagina, limite);
            return new(itens.Take(tamanho).ToArray(), itens.Length > tamanho, 4, itens.Length);
        }
    };

    static async Task<ResultadoPesquisa> BuscarAsync(ServidorEmMemoria servidor, string chave = "titular",
        CancellationToken ct = default, string conta = "a")
    {
        var itens = new List<Resumo>();
        var avisos = new List<string>();
        await foreach (var etapa in ConsultaDeEtiquetas.BuscarAsync(servidor, new(conta, chave), ct))
        {
            Assert.Empty(etapa.Proximas);
            itens.AddRange(etapa.Itens);
            avisos.AddRange(etapa.Avisos);
        }
        Assert.Distinct(itens.Select(m => m.Chave));
        return new(itens, avisos);
    }

    [Fact]
    public async Task BuscaTodasAsPaginasEAsPastasSelecionaveisSemVarrerMensagensAlheias()
    {
        var antigas = Enumerable.Range(1, 161).Select(i => Mensagem((uint)i, "INBOX", i % 2 == 0 ? "TITULAR" : "titular"));
        var novas = Enumerable.Range(162, 200).Select(i => Mensagem((uint)i, "INBOX", "plantao") with { Lida = true });
        var outras = new[] { "Sent", "Arquivo", "Spam", "Lixeira", "Modelos" }
            .Select((p, i) => Mensagem((uint)(400 + i), p, "titular"));
        var esperadas = antigas.Concat(outras).Select(m => m.Chave).ToArray();
        await using var servidor = Laboratorio([.. antigas, .. novas, .. outras, Mensagem(405, "Raiz", "titular")], 23);

        var resultado = await BuscarAsync(servidor);
        Assert.Empty(resultado.Avisos);
        Assert.Equal(esperadas, resultado.Itens.OrderBy(m => m.Chave.Uid).Select(m => m.Chave));
        Assert.Contains(servidor.Consultas, q => q.Referencias is { Length: > 1 });
        Assert.All(servidor.Consultas, q => Assert.True(q.ChavesEtiquetas is ["titular"] || q.Referencias is { Length: > 0 }));

        servidor.Consultas.Clear();
        var totais = await ConsultaDeEtiquetas.ContarAsync(servidor, Pastas, Opcoes, default);
        Assert.Single(totais);
        Assert.Equal(esperadas.Length, totais["TITULAR"]);
        Assert.All(servidor.Consultas, q => Assert.True(q.NaoLidas || q.Referencias is { Length: > 0 }));
        Assert.Equal(0, servidor.Alteracoes);
        Assert.Equal(0, servidor.Movimentos);
    }

    [Fact]
    public async Task RespostasEncadeadasHerdamMarcasDeLidasSemSubstituirResponsavelExplicito()
    {
        var origem = Mensagem(1, "Arquivo", "titular", "urgente") with { Lida = true };
        var elo = Mensagem(2, "Sent") with { Lida = true, EmRespostaA = origem.MessageId };
        var substituida = Mensagem(3, "INBOX", "plantao") with { Referencias = [elo.MessageId] };
        var resposta = Mensagem(4) with { EmRespostaA = substituida.MessageId };
        var outra = Mensagem(5) with { EmRespostaA = substituida.MessageId };
        var copia = resposta with { Chave = new("a", "Arquivo", 4, 25) };
        await using var servidor = Laboratorio([origem, elo, substituida, resposta, outra, copia, Mensagem(6)]);
        var resultado = await BuscarAsync(servidor);
        Assert.Empty(resultado.Avisos);
        var conversa = Assert.Single(Conversas.Agrupar(resultado.Itens, Opcoes.Etiquetas));
        var filtro = new Pesquisa(new()) { EtiquetaExata = new("a", "titular") };
        Assert.Equal([origem.MessageId, elo.MessageId, resposta.MessageId, outra.MessageId],
            conversa.Cartoes.Where(filtro.Aceita).Select(c => c.Mensagem.MessageId));
        var plantao = Assert.Single(conversa.Cartoes, c => c.Mensagem == substituida);
        Assert.Contains(plantao.Marcas, m => m.Herdada && m.Etiqueta.Chave == "urgente");
        Assert.Empty(resposta.Etiquetas);

        // A aba de etiqueta inclui as conversas adiadas. A contagem acompanha a aba.
        var opcoes = Opcoes.Alterar(conversa, p => p with { Adiada = DateTimeOffset.MaxValue });
        Assert.False(opcoes.Exibir(conversa, null, DateTimeOffset.UtcNow));
        var totais = await ConsultaDeEtiquetas.ContarAsync(servidor, Pastas, opcoes, default);
        Assert.Equal(3, totais.Count);
        Assert.Equal(2, totais["titular"]);
        Assert.Equal(3, totais["plantao"]);
        Assert.Equal(3, totais["urgente"]);
    }

    [Fact]
    public async Task GmailDistingueCaminhosECaixaEContaUmaVezCadaMensagemDaConversa()
    {
        const string chave = "Área/Equipe";
        PastaRemota[] pastas = [new("INBOX", FuncaoPasta.Entrada) { Gmail = true }, new("Todos", FuncaoPasta.Todas) { Gmail = true }];
        var marcada = Mensagem(1, "Todos", chave) with { GmailMessageId = 11, GmailThreadId = 81, Lida = true };
        var resposta = Mensagem(2) with { GmailMessageId = 12, GmailThreadId = 81 };
        var copia = resposta with { Chave = new("a", "Todos", 4, 8) };
        var diferente = Mensagem(3, "INBOX", "Área/equipe") with { GmailMessageId = 13, GmailThreadId = 82 };
        var folha = Mensagem(4, "Todos", "Equipe") with { GmailMessageId = 14, GmailThreadId = 83 };
        await using var servidor = Laboratorio([marcada, resposta, copia, diferente, folha], pastas: pastas);
        var resultado = await BuscarAsync(servidor, chave);
        Assert.Empty(resultado.Avisos);
        var conversa = Assert.Single(Conversas.Agrupar(resultado.Itens, []));
        Assert.Equal(2, conversa.Cartoes.Count);
        Assert.Equal(2, conversa.Ultima.Ocorrencias.Count);
        Assert.Contains(servidor.Consultas, q => q.GmailThreadId == 81);
        Assert.DoesNotContain(servidor.Consultas, q => q.Referencias != null);

        var totais = await ConsultaDeEtiquetas.ContarAsync(servidor, pastas, new() { ContasGmail = ["a"] }, default);
        Assert.Equal(3, totais.Count);
        Assert.Equal(1, totais[chave]);
        Assert.Equal(1, totais["Área/equipe"]);
        Assert.Equal(1, totais["Equipe"]);
        Assert.False(totais.ContainsKey("Área/EQUIPE"));
    }

    [Theory]
    [InlineData("validade")]
    [InlineData("outraConta")]
    [InlineData("outraPasta")]
    [InlineData("semProgresso")]
    [InlineData("uidRepetido")]
    [InlineData("indisponivel")]
    [InlineData("heranca")]
    public async Task FalhaNaoRepeteCursorNemPublicaContagensIncompletas(string falha)
    {
        PastaRemota[] pastas = [new("INBOX", FuncaoPasta.Entrada, UidValidity: 4), new("Sent", FuncaoPasta.Enviados)];
        var valida = Mensagem(1, "Sent", "titular");
        var antiga = Mensagem(8, "INBOX", "titular");
        int tentativas = 0;
        await using var servidor = new ServidorEmMemoria
        {
            ListarPastas = _ => Task.FromResult<IReadOnlyList<PastaRemota>>(pastas),
            Consultar = (pasta, q, antes, _) =>
            {
                if (pasta == "Sent") return new([valida], false, 4);
                if (++tentativas > 6) throw new IOException();
                if (falha == "heranca" && q.Referencias == null) return new([], false, 4);
                if (antes == null && falha is "validade" or "uidRepetido") return new([antiga], true, 4);
                return falha switch
                {
                    "validade" => new([antiga with { Chave = new("a", pasta, 5, 2) }], false, 5),
                    "outraConta" => new([antiga with { Chave = new("b", pasta, 4, 2) }], false, 4),
                    "outraPasta" => new([antiga with { Chave = new("a", "Spam", 4, 2) }], false, 4),
                    "semProgresso" => new([], true, 4),
                    "uidRepetido" => new([antiga], true, 4),
                    _ => throw new IOException()
                };
            }
        };
        var resultado = await BuscarAsync(servidor);
        Assert.Contains("INBOX", Assert.Single(resultado.Avisos));
        Assert.Contains(valida, resultado.Itens);
        Assert.All(resultado.Itens, m => Assert.True(m == valida || m == antiga));
        await Assert.ThrowsAsync<InvalidDataException>(() => ConsultaDeEtiquetas.ContarAsync(servidor, pastas, Opcoes, default));
        Assert.InRange(tentativas, 2, 4);
    }

    [Fact]
    public async Task OutraContaNaoDisparaConsultaEChaveSemResultadoNaoDisparaBuscaSemFiltro()
    {
        await using var servidor = Laboratorio([Mensagem(1, "INBOX", "plantao")]);
        await Assert.ThrowsAsync<ArgumentException>(() => BuscarAsync(servidor, conta: "b"));
        Assert.Empty(servidor.Consultas);
        var resultado = await BuscarAsync(servidor);
        Assert.Empty(resultado.Itens);
        Assert.Empty(resultado.Avisos);
        Assert.Equal(Pastas.Where(p => p.Selecionavel).DistinctBy(p => p.Nome).Count(), servidor.Consultas.Count);
        Assert.All(servidor.Consultas, q => Assert.Equal(["titular"], q.ChavesEtiquetas ?? []));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelarDescartaRespostaTardiaSemAguardarAConexao(bool contar)
    {
        var entrou = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendente = new TaskCompletionSource<PaginaRemota>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var servidor = new ServidorEmMemoria
        {
            ConsultarComToken = (_, _, _, _, ct) => { entrou.SetResult(ct); return pendente.Task; }
        };
        using var fonte = new CancellationTokenSource();
        Task tarefa = contar ? ConsultaDeEtiquetas.ContarAsync(servidor, Pastas, Opcoes, fonte.Token)
            : BuscarAsync(servidor, ct: fonte.Token);
        var guarda = TimeSpan.FromSeconds(5);
        var recebido = await entrou.Task.WaitAsync(guarda);
        fonte.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tarefa.WaitAsync(guarda));
        Assert.True(recebido.IsCancellationRequested);
        pendente.SetResult(new([Mensagem(1, "INBOX", "titular")], true, 4));
        Assert.Single(servidor.Consultas);
    }
}
