using MimeKit;

namespace Pmvni.Correio.Testes;

public sealed class OrganizacaoDePastasTestes
{
    const string Nome = "PROCESSOS ANA";
    const string Marca = "processos=20ana";

    static async Task<CentralCorreio> IniciarAsync(Temporarios perfil, params Caixa[] caixas)
    {
        var central = new CentralCorreio(new(perfil.Pasta), (conta, _) => caixas.Single(c => c.Conta.Id == conta.Id));
        try
        {
            await central.AlterarAsync(p => p with
            {
                Contas = caixas.Select(c => c.Conta).ToArray(),
                Etiquetas = caixas.Where(c => c.ComEtiqueta).Select(c =>
                    new Etiqueta(c.Conta.Id, Marca, Nome, "#127456", TipoEtiqueta.Responsavel)).ToArray()
            });
            await central.IniciarAsync(default);
            return central;
        }
        catch { await central.DisposeAsync(); throw; }
    }

    [Fact]
    public async Task PlanejaSemGravarEMoveTodasAsPaginasDasContasMesmoComUidsIguais()
    {
        using var perfil = new Temporarios();
        var ana = new Caixa("ana", 78);
        var bia = new Caixa("bia", 2);
        await using var central = await IniciarAsync(perfil, ana, bia);
        var plano = await central.PrepararOrganizacaoAsync(default);

        Assert.Equal(2, plano.Pastas.Count);
        foreach (var caixa in new[] { ana, bia })
        {
            var pasta = Assert.Single(plano.Pastas, p => p.Conta.Id == caixa.Conta.Id);
            Assert.Equal(Nome, pasta.Pasta.Nome);
            Assert.Equal(caixa.Conta.Id, pasta.Etiqueta.ContaId);
            Assert.Equal(Marca, pasta.Etiqueta.Chave);
            Assert.Equal(caixa.Origem.Count, pasta.Quantidade);
            Assert.Empty(caixa.Tentativas);
            Assert.Equal(0, caixa.Exclusoes);
        }

        var resultado = await central.OrganizarPorEtiquetasAsync(plano, null, default);
        Assert.Empty(resultado.Avisos);
        Assert.Equal(80, resultado.Movidas);
        Assert.Equal(2, resultado.Removidas);
        foreach (var caixa in new[] { ana, bia })
        {
            Assert.Empty(caixa.Origem);
            Assert.True(caixa.Removida);
            Assert.Equal(1, caixa.Exclusoes);
            Assert.Equal(caixa == ana ? 78 : 2, caixa.Entrada.Count);
            Assert.Equal(caixa.Entrada.Count, caixa.Tentativas.Distinct().Count());
            Assert.True(caixa.Conferidas.SetEquals(caixa.Entrada.Keys));
            Assert.All(caixa.Entrada.Values, m =>
            {
                Assert.Equal(caixa.Conta.Id, m.Chave.ContaId);
                Assert.Equal("INBOX", m.Chave.Pasta);
                Assert.Contains(Marca, m.Etiquetas);
                Assert.Contains("urgente", m.Etiquetas);
            });
        }
    }

    [Fact]
    public async Task ProtegePastasCompartilhadasEspeciaisComFilhasESemEtiquetaDaPropriaConta()
    {
        using var perfil = new Temporarios();
        var pausada = new Caixa("pausada", ativa: false);
        var protegidas = new[]
        {
            pausada,
            new Caixa("compartilhada") { Pasta = new(Nome) { Compartilhada = true } },
            new Caixa("especial") { Pasta = new(Nome, FuncaoPasta.Enviados) },
            new Caixa("mae") { TemFilha = true },
            new Caixa("sem-etiqueta") { ComEtiqueta = false }
        };
        var autorizada = new Caixa("autorizada");
        await using var central = await IniciarAsync(perfil, [autorizada, .. protegidas]);
        var plano = await central.PrepararOrganizacaoAsync(default);
        Assert.Equal(autorizada.Conta.Id, Assert.Single(plano.Pastas).Conta.Id);
        Assert.NotEmpty(plano.Avisos);
        var resultado = await central.OrganizarPorEtiquetasAsync(plano, null, default);
        Assert.Equal(1, resultado.Movidas);
        Assert.Equal(1, resultado.Removidas);
        Assert.Equal(0, pausada.Listagens);
        Assert.All(protegidas, c =>
        {
            Assert.Single(c.Origem);
            Assert.Empty(c.Tentativas);
            Assert.Equal(0, c.Exclusoes);
        });
    }

    [Theory]
    [InlineData("recriada")]
    [InlineData("chegada")]
    [InlineData("substituicao")]
    public async Task MudancaDeValidadeOuNovaMensagemInvalidaAConfirmacaoAntesDoPrimeiroMove(string mudanca)
    {
        using var perfil = new Temporarios();
        var caixa = new Caixa("ana");
        await using var central = await IniciarAsync(perfil, caixa);
        var plano = await central.PrepararOrganizacaoAsync(default);
        Assert.Equal(1, Assert.Single(plano.Pastas).Quantidade);
        if (mudanca != "chegada") caixa.Origem.Clear();
        if (mudanca == "recriada") caixa.Validade++;
        caixa.Adicionar(mudanca == "recriada" ? 1u : 2u);
        var resultado = await central.OrganizarPorEtiquetasAsync(plano, null, default);
        Assert.NotEmpty(resultado.Avisos);
        Assert.Empty(caixa.Tentativas);
        Assert.Equal(0, caixa.Exclusoes);
        Assert.Equal(mudanca == "chegada" ? 2 : 1, caixa.Origem.Count);
    }

    [Fact]
    public async Task ChegadaDuranteOMovePermaneceNaOrigemAteNovaConfirmacao()
    {
        using var perfil = new Temporarios();
        var caixa = new Caixa("ana");
        caixa.AposMover = () => { if (caixa.Tentativas.Count == 1) caixa.Adicionar(2); };
        await using var central = await IniciarAsync(perfil, caixa);
        var plano = await central.PrepararOrganizacaoAsync(default);
        var resultado = await central.OrganizarPorEtiquetasAsync(plano, null, default);
        Assert.NotEmpty(resultado.Avisos);
        Assert.Equal(1u, Assert.Single(caixa.Tentativas).Uid);
        Assert.Equal(2u, Assert.Single(caixa.Origem.Keys).Uid);
        Assert.Equal(0, caixa.Exclusoes);
        Assert.Equal(0, resultado.Removidas);
    }

    [Theory]
    [InlineData("ausente")]
    [InlineData("sem-etiqueta")]
    [InlineData("outra-mensagem")]
    [InlineData("outra-chave")]
    public async Task PastaEsvaziadaPeloMoveNaoPodeSerExcluidaSemConferirODestino(string problema)
    {
        using var perfil = new Temporarios();
        var caixa = new Caixa("ana") { ProblemaNaConferencia = problema };
        await using var central = await IniciarAsync(perfil, caixa);
        var plano = await central.PrepararOrganizacaoAsync(default);
        var resultado = await central.OrganizarPorEtiquetasAsync(plano, null, default);
        Assert.NotEmpty(resultado.Avisos);
        Assert.Single(caixa.Tentativas);
        Assert.Empty(caixa.Origem);
        Assert.Single(caixa.Conferidas);
        Assert.Equal(0, caixa.Exclusoes);
        Assert.Equal(0, resultado.Removidas);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RespostaPerdidaOuCancelamentoAposMoveNaoRepeteNemLiberaAPastaVazia(bool cancelar)
    {
        using var perfil = new Temporarios();
        using var interrupcao = new CancellationTokenSource();
        var caixa = new Caixa("ana")
        {
            AposMover = () =>
            {
                if (!cancelar) throw new IOException("Resposta do MOVE perdida.");
                interrupcao.Cancel();
            }
        };
        await using var central = await IniciarAsync(perfil, caixa);
        var plano = await central.PrepararOrganizacaoAsync(default);
        var tarefa = central.OrganizarPorEtiquetasAsync(plano, null, interrupcao.Token);
        if (cancelar) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tarefa);
        else Assert.NotEmpty((await tarefa).Avisos);
        Assert.Empty(caixa.Origem);
        Assert.Single(caixa.Entrada);
        await Assert.ThrowsAsync<InvalidOperationException>(() => central.OrganizarPorEtiquetasAsync(plano, null, default));
        await central.DisposeAsync();
        // A nova sessão conhece apenas o estado remoto e o diário do cofre.
        await using var reaberta = new CentralCorreio(new(perfil.Pasta), (_, _) => caixa);
        await reaberta.IniciarAsync(default);
        var revisao = await reaberta.PrepararOrganizacaoAsync(default);
        Assert.Empty(revisao.Pastas);
        Assert.NotEmpty(revisao.Avisos);
        Assert.Single(caixa.Tentativas);
        Assert.Equal(0, caixa.Exclusoes);
    }

    [Fact]
    public async Task AposReiniciarConfereRecibosAnterioresAntesDeRemoverSemRepetirMovimentos()
    {
        using var perfil = new Temporarios();
        var caixa = new Caixa("ana", 3) { ProblemaNaConferencia = "ausente" };
        await using (var central = await IniciarAsync(perfil, caixa))
        {
            var inicial = await central.PrepararOrganizacaoAsync(default);
            var resultado = await central.OrganizarPorEtiquetasAsync(inicial, null, default);
            Assert.NotEmpty(resultado.Avisos);
            Assert.Empty(caixa.Origem);
            Assert.Equal(0, caixa.Exclusoes);
        }

        caixa.ProblemaNaConferencia = null;
        caixa.Conferidas.Clear();
        await using var reaberta = new CentralCorreio(new(perfil.Pasta), (_, _) => caixa);
        await reaberta.IniciarAsync(default);
        var revisao = await reaberta.PrepararOrganizacaoAsync(default);
        Assert.Equal(0, Assert.Single(revisao.Pastas).Quantidade);
        var fim = await reaberta.OrganizarPorEtiquetasAsync(revisao, null, default);
        Assert.Empty(fim.Avisos);
        Assert.Equal(3, caixa.Tentativas.Count);
        Assert.Equal(3, caixa.Conferidas.Count);
        Assert.Equal(0, fim.Movidas);
        Assert.Equal(1, fim.Removidas);
    }

    [Fact]
    public async Task PastaQueJaEstavaVaziaSemPendenciaPodeSerRemovidaSemMove()
    {
        using var perfil = new Temporarios();
        var caixa = new Caixa("ana", 0);
        await using var central = await IniciarAsync(perfil, caixa);
        var plano = await central.PrepararOrganizacaoAsync(default);
        Assert.Equal(0, Assert.Single(plano.Pastas).Quantidade);
        var resultado = await central.OrganizarPorEtiquetasAsync(plano, null, default);
        Assert.Empty(resultado.Avisos);
        Assert.Empty(caixa.Tentativas);
        Assert.Equal(0, resultado.Movidas);
        Assert.Equal(1, resultado.Removidas);
        Assert.True(caixa.Removida);
    }

    [Fact]
    public async Task ReservaNaoInscritaAposQuedaBloqueiaSomenteAContaAfetada()
    {
        using var perfil = new Temporarios();
        var ana = new Caixa("ana") { Reserva = true };
        var bia = new Caixa("bia");
        await using var central = await IniciarAsync(perfil, ana, bia);
        var plano = await central.PrepararOrganizacaoAsync(default);
        Assert.Equal("bia", Assert.Single(plano.Pastas).Conta.Id);
        Assert.Contains("PMVNI-recuperar-", Assert.Single(plano.Avisos));
        Assert.Empty(ana.Tentativas);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MonitorIgnoraRetornoMesmoComPerdaDaRespostaMasNotificaOutraMensagem(bool falha)
    {
        using var perfil = new Temporarios();
        var caixa = new Caixa("ana");
        await using var central = await IniciarAsync(perfil, caixa);
        var chegada = new TaskCompletionSource<Chave>(TaskCreationOptions.RunContinuationsAsynchronously);
        central.Chegou += c => chegada.TrySetResult(c.Mensagem.Chave);
        var avisar = await caixa.Monitor.Task.WaitAsync(TimeSpan.FromSeconds(5));
        avisar(new(0, 31, 1000));
        if (falha) caixa.AposMover = () => throw new IOException();
        var plano = await central.PrepararOrganizacaoAsync(default);
        var resultado = await central.OrganizarPorEtiquetasAsync(plano, null, default);
        Assert.Equal(falha ? 0 : 1, resultado.Removidas);
        var retorno = Assert.Single(caixa.Entrada.Values);
        var nova = retorno.Chave with { Uid = 1001 };
        caixa.Entrada.Add(nova, retorno with { Chave = nova, MessageId = "outra@teste.invalid" });
        avisar(new(2, 31, 1002));
        Assert.Equal(nova, await chegada.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    // O falso efetua a troca de UID antes de devolver a resposta. Uma falha de rede
    // nesse intervalo deixa a origem vazia sem provar ao cliente o resultado do MOVE.
    sealed class Caixa : ICorreioRemoto, IMigracaoDePastas
    {
        const uint ValidadeEntrada = 31;
        public Conta Conta { get; }
        public PastaRemota Pasta { get; init; } = new(Nome);
        public bool ComEtiqueta { get; init; } = true;
        public readonly TaskCompletionSource<Action<AvisoCaixa>> Monitor = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Reserva { get; init; }
        public bool TemFilha { get; init; }
        public Action? AposMover { get; set; }
        public string? ProblemaNaConferencia { get; set; }
        public uint Validade = 7;
        public int Listagens, Exclusoes;
        public bool Removida;
        public Dictionary<Chave, Resumo> Origem { get; } = [];
        public Dictionary<Chave, Resumo> Entrada { get; } = [];
        public List<Chave> Tentativas { get; } = [];
        public HashSet<Chave> Conferidas { get; } = [];

        public Caixa(string id, int quantidade = 1, bool ativa = true)
        {
            Conta = new(id, id + "@teste.invalid", new("imap.teste.invalid", 993, id),
                new("smtp.teste.invalid", 465, id)) { Ativa = ativa };
            for (uint uid = 1; uid <= quantidade; uid++) Adicionar(uid);
        }

        public void Adicionar(uint uid)
        {
            var chave = new Chave(Conta.Id, Nome, Validade, uid);
            Origem.Add(chave, new(chave, $"Processo {uid}/2026", "autor@teste.invalid", DateTimeOffset.UnixEpoch.AddMinutes(uid))
                { MessageId = $"{Conta.Id}-{uid}@teste.invalid", Bytes = 512, Etiquetas = ["urgente"] });
        }

        public Task<IReadOnlyList<PastaRemota>> PastasAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Listagens++;
            var pastas = new List<PastaRemota> { new("INBOX", FuncaoPasta.Entrada, Total: Entrada.Count, UidValidity: ValidadeEntrada) };
            if (!Removida) pastas.Add(Pasta with { Total = Origem.Count, UidValidity = Validade });
            if (Reserva) pastas.Add(new("INBOX/PMVNI-recuperar-PROCESSOS ANA-123", Assinada: false));
            if (TemFilha) pastas.Add(new(Nome + "/Arquivo"));
            return Task.FromResult<IReadOnlyList<PastaRemota>>(pastas);
        }

        public Task<PaginaRemota> PaginaAsync(string pasta, uint? antesUid, int limite, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var itens = pasta == "INBOX" ? Entrada : pasta == Nome && !Removida ? Origem : throw new IOException();
            var lote = itens.Values.Where(m => antesUid == null || m.Chave.Uid < antesUid)
                .OrderByDescending(m => m.Chave.Uid).Take(limite + 1).ToArray();
            return Task.FromResult(new PaginaRemota(lote.Take(limite).ToArray(), lote.Length > limite,
                pasta == "INBOX" ? ValidadeEntrada : Validade, itens.Count));
        }

        public Task<Chave> MoverParaEntradaAsync(Chave origem, string etiqueta, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Tentativas.Add(origem);
            if (etiqueta != Marca || !Origem.Remove(origem, out var mensagem)) throw new IOException();
            var destino = new Chave(Conta.Id, "INBOX", ValidadeEntrada, 1000 + (uint)Entrada.Count);
            Entrada.Add(destino, mensagem with { Chave = destino, Etiquetas = [.. mensagem.Etiquetas, etiqueta] });
            AposMover?.Invoke();
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(destino);
        }

        public Task<IReadOnlyList<Resumo>> AtualizarResumosAsync(IReadOnlyList<Chave> chaves, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var lote = new List<Resumo>();
            foreach (var chave in chaves)
            {
                if (Origem.TryGetValue(chave, out var origem)) { lote.Add(origem); continue; }
                if (!Entrada.TryGetValue(chave, out var m)) continue;
                Conferidas.Add(chave);
                if (ProblemaNaConferencia == "ausente") continue;
                lote.Add(ProblemaNaConferencia switch
                {
                    "sem-etiqueta" => m with { Etiquetas = ["urgente"] },
                    "outra-mensagem" => m with { MessageId = "diferente@teste.invalid" },
                    "outra-chave" => m with { Chave = chave with { Uid = chave.Uid + 1 } },
                    _ => m
                });
            }
            return Task.FromResult<IReadOnlyList<Resumo>>(lote);
        }

        public Task RemoverSeVaziaAsync(string pasta, uint uidValidity, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Exclusoes++;
            if (Removida || pasta != Nome || uidValidity != Validade || Origem.Count != 0 ||
                !Conferidas.SetEquals(Entrada.Keys)) throw new IOException("Remoção fora de ordem.");
            Removida = true;
            return Task.CompletedTask;
        }

        public Task<Resumo> ResumoAsync(Chave chave, CancellationToken ct) => Task.FromResult(
            chave.Pasta == "INBOX" ? Entrada[chave] : Origem[chave]);
        public Task MonitorarAsync(Action<AvisoCaixa> avisar, CancellationToken ct)
        {
            Monitor.TrySetResult(avisar);
            return Task.Delay(Timeout.Infinite, ct);
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task TestarAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task CriarPastaAsync(string? pai, string nome, CancellationToken ct) => throw new NotSupportedException();
        public Task RenomearPastaAsync(string pasta, string? pai, string novoNome, CancellationToken ct) => throw new NotSupportedException();
        public Task AssinarAsync(string pasta, bool assinar, CancellationToken ct) => throw new NotSupportedException();
        public Task RemoverPastaAsync(string pasta, CancellationToken ct) => throw new NotSupportedException();
        public Task<FaixaChegadas> ChegadasAsync(uint desde, uint ateExclusivo, CancellationToken ct) =>
            Task.FromResult(new FaixaChegadas(Entrada.Values.Where(m => m.Chave.Uid >= desde && m.Chave.Uid < ateExclusivo)
                .ToArray(), ValidadeEntrada, ateExclusivo));
        public Task<PaginaRemota> BuscarAsync(string pasta, ConsultaRemota consulta, uint? antesUid, int limite, CancellationToken ct) => throw new NotSupportedException();
        public Task<CorpoMensagem> CorpoAsync(Chave chave, CancellationToken ct) => throw new NotSupportedException();
        public Task SalvarAnexoAsync(Chave chave, string parte, Stream destino, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> ObterParaMiniaturaAsync(Chave chave, string parte, Stream destino, CancellationToken ct) => throw new NotSupportedException();
        public Task OriginalAsync(Chave chave, Stream destino, CancellationToken ct) => throw new NotSupportedException();
        public Task<Resumo> AlterarAsync(Chave chave, Alteracao alteracao, CancellationToken ct) => throw new NotSupportedException();
        public Task<Chave?> MoverAsync(Chave chave, string destino, bool copiar, CancellationToken ct) => throw new NotSupportedException();
        public Task ExcluirAsync(Chave chave, CancellationToken ct) => throw new NotSupportedException();
        public Task<Chave?> AnexarAsync(string pasta, MimeMessage mensagem, bool rascunho, CancellationToken ct) => throw new NotSupportedException();
        public Task<Chave?> ProcurarMessageIdAsync(string pasta, string id, CancellationToken ct) => throw new NotSupportedException();
        public Task<ReciboSmtp> EnviarAsync(MimeMessage mensagem, IProgress<double>? progresso, CancellationToken ct) => throw new NotSupportedException();
    }
}
