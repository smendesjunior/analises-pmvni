using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Testes;

public class PesquisaLivreTestes
{
    static Resumo Mensagem(string pasta, uint uid, string conta = "a") =>
        new(new(conta, pasta, 4, uid), "Projeto", "autor@teste.invalid", DateTimeOffset.UnixEpoch.AddMinutes(uid));

    [Theory]
    [InlineData("romério")]
    [InlineData("romerio")]
    [InlineData("ROME\u0301RIO")]
    public void BuscaIncluiNomeComESemAcento(string consulta)
    {
        string[] grafias = CorreioMailKit.Grafias(consulta).ToArray();
        Assert.Equal(consulta, grafias[0]);
        Assert.Contains("romério", grafias, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("romerio", grafias, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(grafias.Length, grafias.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.InRange(CorreioMailKit.Grafias(new string('a', 30)).Count(), 1, 14);
    }

    [Fact]
    public async Task AntecipaEntradaEEnviadosDepoisEntregaSoAsNovasDoTextoCompleto()
    {
        var consulta = Pesquisa.Interpretar("romério é:estrela desde:10/10/2025");
        var etapas = new List<(string, ConsultaRemota)>();
        await using var servidor = new ServidorEmMemoria
        {
            ListarPastas = _ => Task.FromResult<IReadOnlyList<PastaRemota>>(
                [new("Sent", FuncaoPasta.Enviados), new("INBOX", FuncaoPasta.Entrada)]),
            Consultar = (pasta, busca, _, _) =>
            {
                etapas.Add((pasta, busca));
                return new(busca.Cabecalhos ? [Mensagem(pasta, 2)] : [Mensagem(pasta, 2), Mensagem(pasta, 1)], false, 4);
            }
        };
        var lotes = await Buscador.EtapasPesquisaAsync([servidor], consulta, null, null, default).ToListAsync();
        var cabecalhos = consulta.Remota with { Cabecalhos = true };
        var conteudo = consulta.Remota with { PorFaixas = true };
        Assert.Equal([("INBOX", cabecalhos), ("Sent", cabecalhos), ("INBOX", conteudo), ("Sent", conteudo)], etapas);
        Assert.Equal([2u, 2u, 1u, 1u], lotes.SelectMany(l => l.Itens).Select(m => m.Chave.Uid));
        Assert.False(lotes[^1].Parcial);
    }

    [Fact]
    public async Task ContaLentaNaoAtrasaAOutraENavegacaoRetomaOCursorDeTexto()
    {
        using var parar = new CancellationTokenSource();
        var espera = new TaskCompletionSource<PaginaRemota>(TaskCreationOptions.RunContinuationsAsynchronously);
        var busca = Pesquisa.Interpretar("projeto");
        await using var lenta = new ServidorEmMemoria
        {
            ConsultarComToken = (_, _, _, _, ct) => espera.Task.WaitAsync(ct)
        };
        await using var rapida = new ServidorEmMemoria
        {
            Conta = lenta.Conta with { Id = "b" },
            Consultar = (nome, filtro, _, _) => new([Mensagem(nome, filtro.Cabecalhos ? 2u : 1u, "b")], false, 4)
        };
        await using var lotes = Buscador.EtapasPesquisaAsync([lenta, rapida], busca, "INBOX", null, parar.Token).GetAsyncEnumerator();
        Assert.True(await lotes.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal("b", Assert.Single(lotes.Current.Itens).Chave.ContaId);
        var posicao = lotes.Current.Proximas;
        Assert.False(Assert.Single(posicao, c => c.ContaId == "b").Cabecalhos);
        parar.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lotes.MoveNextAsync().AsTask());
        espera.SetResult(new([Mensagem("INBOX", 3)], false, 4));
        var fim = await Buscador.EtapasPesquisaAsync([lenta, rapida], busca, "INBOX", posicao, default).ToListAsync();
        Assert.Equal([1u, 3u], fim.SelectMany(l => l.Itens).Select(m => m.Chave.Uid).Order());
        Assert.False(fim[^1].Parcial);
    }

    [Theory]
    [InlineData(300u)]
    [InlineData(1500u)]
    public async Task FaixaVaziaNaoOcultaOcorrenciaAntiga(uint inicio)
    {
        await using var servidor = new ServidorEmMemoria
        {
            Consultar = (nome, c, antes, _) =>
                c.Cabecalhos ? new([], false, 4) :
                antes == null ? new PaginaRemota([], true, 4) { ContinuarAntesDe = inicio } :
                antes == inicio ? new([Mensagem(nome, inicio - 1)], false, 4) : throw new InvalidOperationException()
        };
        var lotes = await Buscador.EtapasPesquisaAsync([servidor], Pesquisa.Interpretar("projeto"), "Sent", null, default).ToListAsync();
        Assert.Equal(inicio - 1, Assert.Single(lotes.SelectMany(l => l.Itens)).Chave.Uid);
        Assert.Equal(inicio, Assert.Single(lotes[1].Proximas).Antes);
        Assert.False(lotes[^1].Parcial);
    }

    [Theory]
    [InlineData("projeto", 2)]
    [InlineData("conteúdo:projeto", 1)]
    public async Task ProvedorSemBuscaCompostaAindaPesquisaOConteudo(string termo, int consultas)
    {
        int total = 0;
        await using var servidor = new ServidorEmMemoria
        {
            Consultar = (pasta, consulta, _, _) =>
            {
                total++;
                if (consulta.Cabecalhos) throw new NotSupportedException();
                return new([Mensagem(pasta, 5)], false, 4);
            }
        };
        var fim = await Buscador.EtapasPesquisaAsync([servidor], Pesquisa.Interpretar(termo), "Sent", null, default).ToListAsync();
        Assert.Equal(consultas, total);
        Assert.Single(fim.SelectMany(l => l.Itens));
        Assert.False(fim[^1].Parcial);
    }
}
