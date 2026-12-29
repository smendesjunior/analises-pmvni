namespace Pmvni.Correio.Testes;

public class AtualizacaoDaListaTestes
{
    readonly ServidorEmMemoria servidor = new();

    Resumo Adicionar(uint uid, string pasta = "INBOX", uint geracao = 4)
    {
        var m = new Resumo(new("a", pasta, geracao, uid), "Mensagem", "a@teste.invalid", DateTimeOffset.UnixEpoch.AddMinutes(uid))
            { MessageId = uid + "@exemplo.invalid", Etiquetas = ["a", "b"], ModSeq = 10 };
        servidor.Itens[m.Chave] = (m, "");
        return m;
    }

    [Fact]
    public async Task TrocaEmOutraPastaAtualizaOrigemDaEtiquetaHerdada()
    {
        var origem = Adicionar(1);
        var resposta = Adicionar(2, "Sent") with { Etiquetas = [] };
        servidor.Itens[resposta.Chave] = (resposta, "");
        var conversa = new Conversa("conversa", [new(origem, [origem], []), new(resposta, [resposta], [])]);
        servidor.Itens[origem.Chave] = (origem with { Etiquetas = ["outra-equipe"], ModSeq = 11 }, "");
        var alvos = AtualizacaoDaLista.OrigensDasMarcas([conversa, conversa]).ToArray();
        Assert.Equal([origem, resposta], alvos);
        var alteracao = await AtualizacaoDaLista.ConferirAsync(servidor, alvos, default);
        Assert.Equal(["outra-equipe"], Assert.Single(alteracao.Confirmadas).Etiquetas);
    }

    [Fact]
    public async Task AtualizaEtiquetasSinalizacaoEExclusaoSemAlterarItensEstaveis()
    {
        var dados = new[] { Adicionar(1), Adicionar(2), Adicionar(3), Adicionar(4) };
        servidor.Itens[dados[0].Chave] = (dados[0] with { Etiquetas = ["b", "a"] }, "");
        servidor.Itens[dados[1].Chave] = (dados[1] with { Etiquetas = ["c"], Estrela = true, ModSeq = 11 }, "");
        servidor.Itens.Remove(dados[2].Chave);
        servidor.Itens[dados[3].Chave] = (dados[3] with { ModSeq = 9, Lida = true }, "");
        var alteracao = await AtualizacaoDaLista.ConferirAsync(servidor, dados, default);
        var nova = Assert.Single(alteracao.Confirmadas);
        Assert.True(nova.Estrela);
        Assert.Equal(["c"], nova.Etiquetas);
        Assert.Equal(dados[2].Chave, Assert.Single(alteracao.Removidas));
        Assert.Empty(alteracao.Retornos);
    }

    [Fact]
    public async Task NuncaConfundeIndisponibilidadeOuTrocaDePastaComExclusao()
    {
        var m = Adicionar(1);
        Task<BalancoOperacao> Conferir() => AtualizacaoDaLista.ConferirAsync(servidor, [m], default);
        servidor.Atualizacao = _ => throw new IOException();
        await Assert.ThrowsAsync<IOException>(Conferir);
        servidor.Atualizacao = _ => [m with { Chave = m.Chave with { UidValidity = 88 } }];
        await Assert.ThrowsAsync<InvalidOperationException>(Conferir);
        servidor.Atualizacao = _ => [m with { MessageId = "outro" }];
        await Assert.ThrowsAsync<InvalidOperationException>(Conferir);
    }

    [Fact]
    public async Task AtualizaApenasUmLoteDaContaSelecionada()
    {
        var outra = Adicionar(999) with { Chave = new("b", "INBOX", 4, 999) };
        var lista = Enumerable.Range(1, 400).Select(i => Adicionar((uint)i)).Prepend(outra).ToArray();
        servidor.Atualizacao = chaves =>
        {
            Assert.Equal(150, chaves.Count);
            Assert.All(chaves, k => Assert.Equal("a", k.ContaId));
            return [];
        };
        var resultado = await AtualizacaoDaLista.ConferirAsync(servidor, lista, default);
        Assert.Equal(150, resultado.Removidas.Count);
    }

    [Fact]
    public async Task BuscaPaginadaNaoRepeteResultadosNemReiniciaPastasJaEsgotadas()
    {
        for (uint i = 1; i <= 152; i++) Adicionar(i);
        Adicionar(20, "Sent");
        var consulta = new Pesquisa(new());
        var pagina1 = await Buscador.BuscarAsync([servidor], consulta, null, default);
        Assert.Equal(76, pagina1.Itens.Count);
        Assert.Equal(78u, Assert.Single(pagina1.Proximas).Antes);
        var pagina2 = await Buscador.BuscarAsync([servidor], consulta, null, default, pagina1.Proximas);
        var pagina3 = await Buscador.BuscarAsync([servidor], consulta, null, default, pagina2.Proximas);
        Assert.False(pagina3.Parcial);
        var chaves = pagina1.Itens.Concat(pagina2.Itens).Concat(pagina3.Itens).Select(r => r.Chave).ToArray();
        Assert.Equal(153, chaves.Length);
        Assert.Equal(153, chaves.Distinct().Count());
        var invalida = await Buscador.BuscarAsync([servidor], consulta, null, default, [new("a", "INBOX", 42, 78)]);
        Assert.Empty(invalida.Itens);
        Assert.NotEmpty(invalida.Avisos);
        Assert.Empty(invalida.Proximas);
    }

    [Fact]
    public void HerancaDeOutraPastaPreservaOcorrenciaVisivel()
    {
        var entrada = Adicionar(2) with { Etiquetas = [] };
        var copia = entrada with { Chave = new("a", "Arquivo", 7, 1), Etiquetas = ["urgente"] };
        var c = Assert.Single(Conversas.Agrupar([copia, entrada], [], copia.Chave, new HashSet<Chave> { entrada.Chave }));
        var cartao = Assert.Single(c.Cartoes);
        Assert.Equal(entrada.Chave, cartao.Mensagem.Chave);
        Assert.True(Assert.Single(cartao.Marcas).Herdada);
    }
}
