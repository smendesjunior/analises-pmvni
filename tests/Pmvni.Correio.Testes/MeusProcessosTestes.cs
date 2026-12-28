using System.Text.Json;

namespace Pmvni.Correio.Testes;

public class MeusProcessosTestes
{
    static readonly Etiqueta[] etiquetas = [
        new("a", "titular", "Equipe A", "#145929", TipoEtiqueta.Responsavel),
        new("a", "plantao", "Equipe B", "#173ECC", TipoEtiqueta.Responsavel),
        new("a", "todos", "Acompanhar", "#B28800", TipoEtiqueta.Categoria),
        new("b", "titular", "Equipe A", "#145929", TipoEtiqueta.Responsavel)];
    static readonly Conta a = new ServidorEmMemoria().Conta;
    static readonly Conta b = a with { Id = "b", Endereco = "bia@exemplo.invalid" };
    static readonly Preferencias opcoes = new() { Contas = [a, b], Etiquetas = etiquetas };
    static Resumo Item(uint uid, string conta, params string[] marcas) =>
        new(new(conta, "INBOX", 4, uid), "Processo 3210/2026", "Equipe", DateTimeOffset.UnixEpoch.AddHours(uid))
        { MessageId = "id" + uid, Etiquetas = marcas };

    [Fact]
    public void EscolhaUsaContaEChaveMesmoAposRenomearSemTocarNasMarcas()
    {
        var p = EtiquetaAnalista.Configurar(opcoes, [new("a", "titular"), new("a", "titular")], etiquetas);
        var restaurada = JsonSerializer.Deserialize<Preferencias>(JsonSerializer.Serialize(p))!;
        Assert.Single(restaurada.AnalistasDosProcessos);
        Assert.Single(restaurada.Vistas, v => v.PorAnalista);
        var original = Item(1, "a", "titular");
        var herdada = Item(2, "a") with { Referencias = ["id1"] };
        var outra = Item(3, "a", "plantao") with { Referencias = ["id1"] };
        var pessoas = etiquetas.Select(e => e with { Nome = "Renomeada" }).ToArray();
        var cartoes = Conversas.Agrupar([original, outra, herdada, Item(1, "b", "titular")], pessoas)
            .SelectMany(c => c.Cartoes).ToArray();
        var pesquisa = Pesquisa.Interpretar("processo:*") with { Analistas = restaurada.AnalistasDosProcessos };
        Assert.Equal([original.Chave, herdada.Chave], cartoes.Where(pesquisa.Aceita).OrderBy(c => c.Mensagem.Data)
            .Select(c => c.Mensagem.Chave));
        Assert.Equal(["titular"], original.Etiquetas);
        Assert.Empty(herdada.Etiquetas);
        Assert.Equal(4, cartoes.Count(Pesquisa.Interpretar("processo:*").Aceita));
        Assert.Equal(4, cartoes.Count((pesquisa with { Analistas = [] }).Aceita));
    }

    [Fact]
    public void PermiteCategoriaRestaurarPastaERecusarChaveInvalidaSemAbrirEscopo()
    {
        var p = EtiquetaAnalista.Configurar(opcoes with { Vistas = [] }, [new("a", "todos")], etiquetas);
        Assert.True(Assert.Single(p.Vistas).PorAnalista);
        var filtro = Pesquisa.Interpretar("processo:*") with { Analistas = p.AnalistasDosProcessos };
        Assert.True(filtro.Aceita(new(Item(1, "a", "todos"), [], [new(etiquetas[2], false)])));
        Assert.False(filtro.Aceita(new(Item(1, "a") with { Assunto = "Sem protocolo" }, [], [new(etiquetas[2], false)])));
        Assert.Throws<ArgumentException>(() => EtiquetaAnalista.Configurar(p, [new("b", "todos")], etiquetas));
        Assert.Throws<ArgumentException>(() => EtiquetaAnalista.Configurar(p, [new("desconhecida", "todos")], etiquetas));
        var muitas = Enumerable.Range(0, 17).Select(i => etiquetas[0] with { Chave = $"marca{i}" }).ToArray();
        Assert.Throws<ArgumentException>(() => EtiquetaAnalista.Configurar(p, muitas.Select(e => new EtiquetaAnalista("a", e.Chave)), muitas));
        Assert.Single(p.AnalistasDosProcessos);
    }

    [Fact]
    public async Task EnviadosTemSeuProprioPrazoMesmoDepoisDeUmaEntradaDemorada()
    {
        const string enviados = "[Gmail]/E-mails enviados";
        var resposta = Item(2, "a", "titular") with { Chave = new("a", enviados, 4, 2) };
        await using var servidor = new ServidorEmMemoria
        {
            ListarPastas = _ => Task.FromResult<IReadOnlyList<PastaRemota>>(
                [new("INBOX", FuncaoPasta.Entrada), new(enviados, FuncaoPasta.Enviados)]),
            ConsultarComToken = async (nome, _, _, _, ct) =>
            {
                await Task.Delay(600, ct);
                return new(nome == enviados ? [resposta] : [], false, 4);
            }
        };
        var consulta = Pesquisa.Interpretar("processo:*") with { Analistas = [new("a", "titular")] };
        // Cada comando cabe no prazo. Juntos, Entrada e Enviados o excedem.
        var lote = await Buscador.BuscarPaginaAsync([servidor], consulta, null, default, null, TimeSpan.FromSeconds(1));
        Assert.Empty(lote.Avisos);
        Assert.Equal(resposta, Assert.Single(lote.Itens));
        Assert.False(lote.Parcial);
    }

    [Fact]
    public async Task SemAnalistaLeAPaginaDiretaMasPreservaOsFiltrosRemotosDaVistaEditada()
    {
        var item = Item(1, "a");
        await using var servidor = new ServidorEmMemoria
        {
            Consultar = (_, criterio, _, _) => criterio.De == "ana" ? new([], false, 4) : throw new IOException()
        };
        servidor.Itens.Add(item.Chave, (item, ""));
        var todos = Pesquisa.Interpretar("processo:*") with { Analistas = [] };
        var lote = await Buscador.BuscarAsync([servidor], todos, "INBOX", default);
        Assert.Equal(item, Assert.Single(lote.Itens));
        Assert.False(lote.Parcial);
        var editada = Pesquisa.Interpretar("processo:* de:ana") with { Analistas = [] };
        var filtro = await Buscador.BuscarAsync([servidor], editada, "INBOX", default);
        Assert.Empty(filtro.Itens);
        Assert.False(filtro.Parcial);
    }

    [Fact]
    public async Task MostraContaRapidaEnquantoAOutraEsperaECancelarPreservaRetomada()
    {
        var lenta = new TaskCompletionSource<PaginaRemota>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entrou = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var gmail = new ServidorEmMemoria
        {
            ConsultarComToken = (_, _, _, _, token) => { entrou.TrySetResult(token); return lenta.Task; }
        };
        await using var rapida = new ServidorEmMemoria { Conta = b };
        var m = Item(1, "b", "titular");
        rapida.Itens.Add(m.Chave, (m, ""));
        var consulta = Pesquisa.Interpretar("processo:*") with { Analistas = [new("a", "titular"), new("b", "titular")] };
        using var parar = new CancellationTokenSource();
        await using var lotes = Buscador.EtapasPesquisaAsync([gmail, rapida], consulta, "INBOX", null, parar.Token)
            .GetAsyncEnumerator();
        try
        {
            var primeiro = lotes.MoveNextAsync().AsTask();
            var token = await entrou.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(await primeiro.WaitAsync(TimeSpan.FromSeconds(2)));
            var etapa = lotes.Current;
            Assert.Equal(m, Assert.Single(etapa.Itens));
            Assert.Empty(etapa.Avisos);
            Assert.Contains(etapa.Proximas, p => p.ContaId == "a" && p.PorEtiqueta);
            Assert.DoesNotContain(etapa.Proximas, p => p.ContaId == "b" && p.PorEtiqueta);
            parar.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lotes.MoveNextAsync().AsTask());
            Assert.True(token.IsCancellationRequested);
        }
        finally
        {
            parar.Cancel();
            lenta.TrySetResult(new([], false, 4));
        }
    }

    [Fact]
    public async Task ProssegueAtePastaComProcessoAposQuatroVaziasSemRepetirFalha()
    {
        var pastas = Enumerable.Range(1, 6).Select(i => new PastaRemota("P" + i)).ToArray();
        var m = Item(1, "a", "titular") with { Chave = new("a", "P5", 4, 1) };
        int falhas = 0;
        await using var servidor = new ServidorEmMemoria
        {
            ListarPastas = _ => Task.FromResult<IReadOnlyList<PastaRemota>>(pastas),
            Consultar = (pasta, _, _, _) =>
            {
                if (pasta == "P6") { falhas++; throw new IOException(); }
                return new(pasta == "P5" ? [m] : [], false, 4);
            }
        };
        var consulta = Pesquisa.Interpretar("processo:*") with { Analistas = [new("a", "titular")] };
        var etapas = await Buscador.EtapasPesquisaAsync([servidor], consulta, null, null, default).ToListAsync();
        Assert.Equal(m, Assert.Single(etapas.SelectMany(e => e.Itens)));
        Assert.Equal(1, falhas);
        Assert.Contains("P6", Assert.Single(etapas.SelectMany(e => e.Avisos)));
        Assert.Contains(etapas[^1].Proximas, p => p.Pasta == "P6" && !p.PorEtiqueta);
    }

    [Fact]
    public async Task PaginaProgressivaLimitaResumosMesmoQuandoUmaPastaTerminaNoMeioDoLote()
    {
        await using var servidor = new ServidorEmMemoria();
        foreach (var pasta in new[] { "INBOX", "Sent", "Drafts" })
            for (uint uid = 1; uid <= (pasta == "Sent" ? 12 : 160); uid++)
            {
                var m = Item(uid, "a") with { Chave = new("a", pasta, 4, uid) };
                servidor.Itens.Add(m.Chave, (m, ""));
            }
        var consulta = Pesquisa.Interpretar("processo:*") with { Analistas = [] };
        IReadOnlyList<CursorPesquisa>? proximas = null;
        var entregues = new HashSet<Chave>();
        do
        {
            var lotes = await Buscador.EtapasPesquisaAsync([servidor], consulta, null, proximas, default).ToListAsync();
            var itens = lotes.SelectMany(l => l.Itens).ToArray();
            if (proximas == null) Assert.Equal(63, itens.Count(m => m.Chave.Pasta == "Drafts"));
            Assert.InRange(itens.Length, 1, 150);
            Assert.All(itens, m => Assert.True(entregues.Add(m.Chave)));
            proximas = lotes[^1].Proximas;
        } while (proximas.Count > 0);
        Assert.Equal(332, entregues.Count);
    }

    [Fact]
    public async Task PastaSemRespostaMantemOCursorDaEtiquetaESomenteARetomadaTentaNovamente()
    {
        var bloqueada = new TaskCompletionSource<PaginaRemota>(TaskCreationOptions.RunContinuationsAsynchronously);
        var m = Item(7, "a", "titular");
        int tentativas = 0;
        await using var servidor = new ServidorEmMemoria
        {
            ConsultarComToken = (_, _, _, _, _) => ++tentativas == 1 ? bloqueada.Task :
                Task.FromResult(new PaginaRemota([m], false, 4))
        };
        var consulta = Pesquisa.Interpretar("processo:*") with { Analistas = [new("a", "titular")] };
        var parcial = await Buscador.BuscarPaginaAsync([servidor], consulta, "INBOX", default, null, TimeSpan.FromMilliseconds(200));
        Assert.Single(parcial.Avisos);
        Assert.Empty(parcial.Itens);
        Assert.Contains(parcial.Proximas, p => p.PorEtiqueta && p.Antes == null);
        Assert.Equal(1, tentativas);
        bloqueada.SetResult(new([Item(8, "a")], false, 4));
        var fim = await Buscador.EtapasPesquisaAsync([servidor], consulta, "INBOX", parcial.Proximas, default).ToListAsync();
        Assert.Equal(m, Assert.Single(fim.SelectMany(l => l.Itens)));
        Assert.False(fim[^1].Parcial);
        Assert.Equal(2, tentativas);
    }

    [Fact]
    public async Task PesquisaBuscaMarcacaoAntigaERespostaRecenteMantemCursoresEIgnoraOutraConta()
    {
        await using var servidor = new ServidorEmMemoria();
        await using var ignorada = new ServidorEmMemoria { Conta = b };
        for (uint i = 1; i <= 200; i++)
        {
            var m = i == 200 ? Item(i, "a") with { Referencias = ["id1"] } :
                i < 90 ? Item(i, "a", "titular") : Item(i, "a");
            servidor.Itens.Add(m.Chave, (m, ""));
        }
        var consulta = Pesquisa.Interpretar("processo:*") with { Analistas = [new("a", "titular")] };
        var inicio = await Buscador.BuscarAsync([servidor, ignorada], consulta, "INBOX", default);
        Assert.Empty(ignorada.Consultas);
        Assert.Equal(2, inicio.Proximas.Count);
        Assert.Contains(inicio.Proximas, p => p.PorEtiqueta);
        Assert.Contains(inicio.Proximas, p => !p.PorEtiqueta);
        var segunda = await Buscador.BuscarAsync([servidor, ignorada], consulta, "INBOX", default, inicio.Proximas);
        Assert.Single(segunda.Proximas);
        Assert.False(segunda.Proximas[0].PorEtiqueta);
        var unido = inicio.Itens.Concat(segunda.Itens).DistinctBy(m => m.Chave);
        var marcadas = Conversas.Agrupar(unido, etiquetas).SelectMany(c => c.Cartoes).Where(consulta.Aceita).ToArray();
        Assert.Equal(90, marcadas.Length);
        Assert.Contains(marcadas, c => c.Mensagem.Chave.Uid == 200 && c.Marcas[0].Herdada);
        Assert.Empty(ignorada.Consultas);
        Assert.Equal(2, servidor.Consultas.Count(q => q.ChavesEtiquetas != null));
    }
}
