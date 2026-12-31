using MimeKit;

namespace Pmvni.Correio.Testes;

public class EntregaTestes
{
    readonly ServidorEmMemoria servidor = new();
    static MimeMessage Criar()
    {
        var m = new MimeMessage { MessageId = "unica@exemplo.invalid", Date = DateTimeOffset.Now,
            Subject = "Processo 3210/2026", Body = new TextPart("plain") { Text = "mensagem de teste" } };
        m.From.Add(MailboxAddress.Parse("ana@exemplo.invalid"));
        m.To.Add(MailboxAddress.Parse("bia@exemplo.invalid"));
        return m;
    }

    [Theory]
    [InlineData(CopiaEnviados.Confirmar, true, AceiteSmtp.Aceito, EstadoEnvio.Concluido)]
    [InlineData(CopiaEnviados.Confirmar, false, AceiteSmtp.Aceito, EstadoEnvio.CopiaPendente)]
    [InlineData(CopiaEnviados.Servidor, true, AceiteSmtp.Aceito, EstadoEnvio.CopiaPendente)]
    [InlineData(CopiaEnviados.Confirmar, true, AceiteSmtp.Incerto, EstadoEnvio.AConfirmar)]
    [InlineData(CopiaEnviados.Confirmar, true, AceiteSmtp.Parcial, EstadoEnvio.Parcial)]
    [InlineData(CopiaEnviados.Confirmar, true, AceiteSmtp.Recusado, EstadoEnvio.Recusado)]
    public async Task RevisaoSoArquivaEnvioAceitoComAutorizacao(CopiaEnviados modo, bool autorizado,
        AceiteSmtp aceite, EstadoEnvio esperado)
    {
        using var pasta = new Temporarios();
        using var m = Criar();
        servidor.Conta = servidor.Conta with { Copia = modo };
        servidor.Aceite = aceite;
        var entrega = new Entrega(new(pasta.Pasta), _ => servidor);
        var rascunho = await entrega.SalvarRascunhoAsync("a", m, null, 1, default);
        var envio = autorizado ? await entrega.EnviarComCopiaAsync("a", m, rascunho, null, default)
            : await entrega.EnviarAsync("a", m, rascunho, null, default);
        Assert.Equal(esperado, envio.Estado);
        var unico = Assert.Single(servidor.Itens.Keys);
        if (esperado == EstadoEnvio.Concluido)
        {
            Assert.Equal("Sent", unico.Pasta);
            Assert.Empty(await entrega.PendentesAsync("a", default));
        }
        else Assert.Equal(rascunho, unico);
        Assert.Equal(1, servidor.Submissoes);
    }

    [Fact]
    public async Task AceiteSemCopiaSobreviveReinicioENuncaRepeteSmtp()
    {
        using var pasta = new Temporarios();
        using var m = Criar();
        var servico = new Entrega(new(pasta.Pasta), _ => servidor);
        servidor.FalharAppend = true;
        var envio = await servico.EnviarAsync("a", m, null, null, default);
        Assert.Equal("Enviado. Cópia em Enviados pendente.", envio.Mensagem);
        var retomada = new Entrega(new(pasta.Pasta), _ => servidor);
        var p = Assert.Single(await retomada.PendentesAsync("a", default));
        Assert.Equal(AceiteSmtp.Aceito, p.Aceite);
        servidor.FalharAppend = false;
        Assert.Equal(EstadoEnvio.CopiaPendente, (await retomada.ReconciliarAsync("a", p.Id, false, default)).Estado);
        Assert.Equal(EstadoEnvio.Concluido, (await retomada.ReconciliarAsync("a", p.Id, true, default)).Estado);
        Assert.Empty(await retomada.PendentesAsync("a", default));
        Assert.Null(await retomada.LerPendenteAsync("a", p.Id, default));
        Assert.True(await retomada.BloquearReenvioAsync("a", p.Id, default));
        await retomada.EnviarAsync("a", m, null, null, default);
        Assert.Single(servidor.Itens);
        Assert.Equal(1, servidor.Submissoes);
    }

    [Fact]
    public async Task QuedaAposAppendNaoCriaOutraCopia()
    {
        using var pasta = new Temporarios();
        using var m = Criar();
        var servico = new Entrega(new(pasta.Pasta), _ => servidor);
        servidor.PerderConfirmacao = true;
        var r = await servico.EnviarAsync("a", m, null, null, default);
        Assert.Equal(EstadoEnvio.CopiaPendente, r.Estado);
        Assert.Equal(EstadoEnvio.Concluido, (await servico.ReconciliarAsync("a", m.MessageId!, true, default)).Estado);
        Assert.Single(servidor.Itens);
        Assert.Equal(1, servidor.Submissoes);
    }

    [Theory]
    [InlineData(AceiteSmtp.Incerto, EstadoEnvio.AConfirmar)]
    [InlineData(AceiteSmtp.Parcial, EstadoEnvio.Parcial)]
    [InlineData(AceiteSmtp.Recusado, EstadoEnvio.Recusado)]
    public async Task AceiteIncertoEParcialPreservaRascunho(AceiteSmtp aceite, EstadoEnvio esperado)
    {
        using var pasta = new Temporarios();
        using var m = Criar();
        var servico = new Entrega(new(pasta.Pasta), _ => servidor);
        var chave = await servico.SalvarRascunhoAsync("a", m, null, 1, default);
        servidor.Aceite = aceite;
        var r = await servico.EnviarAsync("a", m, chave, null, default);
        Assert.Equal(esperado, r.Estado);
        Assert.Contains(chave, servidor.Itens.Keys);
        Assert.Equal(aceite != AceiteSmtp.Recusado, await servico.BloquearReenvioAsync("a", m.MessageId!, default));
        if (aceite == AceiteSmtp.Incerto)
        {
            Assert.Equal("Envio a confirmar", r.Mensagem);
            await servico.ReconciliarAsync("a", m.MessageId!, true, default);
            Assert.Single(servidor.Itens);
        }
    }

    [Fact]
    public async Task ProvedorArquivaComAtrasoEDuploCliqueNaoDuplica()
    {
        using var pasta = new Temporarios();
        using var m = Criar();
        servidor.Conta = servidor.Conta with { Copia = CopiaEnviados.Servidor };
        var e = new Entrega(new(pasta.Pasta), _ => servidor);
        var r = await Task.WhenAll(e.EnviarAsync("a", m, null, null, default), e.EnviarAsync("a", m, null, null, default));
        Assert.Contains(r, x => x.Estado == EstadoEnvio.CopiaPendente);
        Assert.Empty(servidor.Itens);
        await servidor.AnexarAsync("Sent", m, false, default);
        Assert.Equal(EstadoEnvio.Concluido, (await e.ReconciliarAsync("a", m.MessageId!, false, default)).Estado);
        Assert.Single(servidor.Itens);
        Assert.Equal(1, servidor.Submissoes);
    }

    [Fact]
    public async Task ConfirmacaoExplicitaDeQuemRecebeuArquivaSemReenviar()
    {
        using var pasta = new Temporarios();
        using var m = Criar();
        servidor.Aceite = AceiteSmtp.Incerto;
        var servico = new Entrega(new(pasta.Pasta), _ => servidor);
        var avisos = new List<Resumo>();
        servico.Arquivada += avisos.Add;
        await servico.EnviarAsync("a", m, null, null, default);
        Assert.Empty(avisos);
        Assert.Empty(servidor.Itens);
        Assert.Equal(EstadoEnvio.Concluido, (await servico.ConfirmarRecebimentoAsync("a", m.MessageId!, default)).Estado);
        await Assert.ThrowsAsync<InvalidOperationException>(() => servico.ConfirmarRecebimentoAsync("a", m.MessageId!, default));
        Assert.Equal(m.MessageId, Assert.Single(avisos).MessageId);
        Assert.Single(servidor.Itens);
        Assert.Equal(1, servidor.Submissoes);
    }

    [Fact]
    public async Task MesmoIdentificadorComOutroAutorNaoAutorizaSegundoAppend()
    {
        using var pasta = new Temporarios();
        using var m = Criar();
        servidor.Conta = servidor.Conta with { Copia = CopiaEnviados.Servidor };
        var e = new Entrega(new(pasta.Pasta), _ => servidor);
        await e.EnviarAsync("a", m, null, null, default);
        m.From.Clear();
        m.From.Add(MailboxAddress.Parse("outro@exemplo.invalid"));
        await servidor.AnexarAsync("Sent", m, false, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => e.ReconciliarAsync("a", m.MessageId!, true, default));
        Assert.Single(servidor.Itens);
        Assert.Single(await e.PendentesAsync("a", default));
        Assert.Equal(1, servidor.Submissoes);
    }

    [Fact]
    public async Task RevisaoRemotaMaisRecenteImpedeGravacaoAntigaMesmoDepoisDeReiniciar()
    {
        using var pasta = new Temporarios();
        using var m = Criar();
        var e = new Entrega(new(pasta.Pasta), _ => servidor);
        var primeira = await e.SalvarRascunhoAsync("a", m, null, 1, default);
        var segunda = await servidor.AnexarAsync("Drafts", m, true, default);
        var nova = new Entrega(new(pasta.Pasta), _ => servidor);
        await Assert.ThrowsAsync<InvalidOperationException>(() => nova.SalvarRascunhoAsync("a", m, primeira, 2, default));
        Assert.Equal(2, servidor.Itens.Count);
        await e.DescartarAsync(primeira, default);
        await nova.DescartarAsync(segunda!.Value, default);
        var reiniciada = await e.SalvarRascunhoAsync("a", m, null, 1, default);
        Assert.Equal(reiniciada, Assert.Single(servidor.Itens).Key);
    }

    [Fact]
    public async Task RascunhoSoSubstituiAposConfirmacaoENaoCruzaConta()
    {
        using var pasta = new Temporarios();
        using var m = Criar();
        var e = new Entrega(new(pasta.Pasta), _ => servidor);
        m.Bcc.Add(MailboxAddress.Parse("revisao@exemplo.invalid"));
        await e.ProtegerAsync("a", m.MessageId!, m, default);
        Assert.Null(await e.RecuperarAsync("b", m.MessageId!, default));
        using var copia = await e.RecuperarAsync("a", m.MessageId!, default);
        // A serialização MIME pode acrescentar o terminador CRLF de transporte.
        Assert.Equal("mensagem de teste\r\n", copia!.TextBody);
        Assert.Equal(m.Bcc.ToString(), copia.Bcc.ToString());
        var primeira = await e.SalvarRascunhoAsync("a", m, null, 1, default);
        servidor.FalharAppend = true;
        await Assert.ThrowsAsync<IOException>(() => e.SalvarRascunhoAsync("a", m, primeira, 2, default));
        Assert.Contains(primeira, servidor.Itens.Keys);
        servidor.FalharAppend = false;
        var segunda = await e.SalvarRascunhoAsync("a", m, primeira, 3, default);
        Assert.NotEqual(primeira, segunda);
        await Assert.ThrowsAsync<InvalidOperationException>(() => e.SalvarRascunhoAsync("a", m, primeira, 2, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => e.EnviarAsync("b", m, segunda, null, default));
        Assert.Equal(segunda, Assert.Single(servidor.Itens).Key);
    }
}

internal sealed class ServidorEmMemoria : ICorreioRemoto, IListaPorData
{
    internal OrdemDaLista? Cronologia { get; init; }
    public Task<OrdemDaLista?> OrdenarPorDataAsync(string pasta, CancellationToken ct) => Task.FromResult(Cronologia);
    public Conta Conta { get; set; } = new("a", "ana@exemplo.invalid", new("imap.invalid", 993, "ana"),
        new("smtp.invalid", 465, "ana")) { Copia = CopiaEnviados.Editor };
    public bool FalharAppend, PerderConfirmacao;
    public int Submissoes;
    public int FalhasDePagina, Alteracoes, Movimentos;
    public uint ValidadePagina { get; set; } = 4;
    public Func<Action<AvisoCaixa>, CancellationToken, Task>? Vigia { get; set; }
    public AceiteSmtp Aceite = AceiteSmtp.Aceito;
    uint uid;
    public Dictionary<Chave, (Resumo Resumo, string Texto)> Itens { get; } = [];
    public Func<CancellationToken, Task<IReadOnlyList<PastaRemota>>>? ListarPastas { get; init; }
    public Task<IReadOnlyList<PastaRemota>> PastasAsync(CancellationToken ct) => ListarPastas?.Invoke(ct) ?? Task.FromResult<IReadOnlyList<PastaRemota>>(
        [new("INBOX", FuncaoPasta.Entrada), new("Sent", FuncaoPasta.Enviados), new("Drafts", FuncaoPasta.Rascunhos)]);
    public Task<ReciboSmtp> EnviarAsync(MimeMessage mensagem, IProgress<double>? progresso, CancellationToken ct)
    {
        Submissoes++;
        return Task.FromResult(new ReciboSmtp(Aceite, [], Aceite == AceiteSmtp.Parcial ? ["recusado@example.invalid"] : []));
    }
    public Task<Chave?> ProcurarMessageIdAsync(string pasta, string id, CancellationToken ct) =>
        Task.FromResult(Itens.Values.Where(x => x.Resumo.Chave.Pasta == pasta && x.Resumo.MessageId == id)
            .Select(x => (Chave?)x.Resumo.Chave).LastOrDefault());
    public Task<Chave?> AnexarAsync(string pasta, MimeMessage m, bool rascunho, CancellationToken ct)
    {
        if (FalharAppend) throw new IOException();
        var chave = new Chave(Conta.Id, pasta, 4, ++uid);
        Itens.Add(chave, (new(chave, m.Subject ?? "", m.From.ToString(), m.Date)
            { MessageId = m.MessageId!, Rascunho = rascunho, Para = m.To.ToString() }, m.TextBody ?? ""));
        if (PerderConfirmacao) throw new IOException();
        return Task.FromResult<Chave?>(chave);
    }
    public Task<Resumo> ResumoAsync(Chave chave, CancellationToken ct) => Task.FromResult(Itens[chave].Resumo);
    public Func<IReadOnlyList<Chave>, IReadOnlyList<Resumo>>? Atualizacao;
    public Task<IReadOnlyList<Resumo>> AtualizarResumosAsync(IReadOnlyList<Chave> chaves, CancellationToken ct) =>
        Task.FromResult(Atualizacao?.Invoke(chaves) ?? chaves.Where(Itens.ContainsKey).Select(k => Itens[k].Resumo).ToArray());
    public byte[]? OriginalDeCorpoTruncado { get; init; }
    public Task<CorpoMensagem> CorpoAsync(Chave chave, CancellationToken ct) =>
        Task.FromResult(new CorpoMensagem(Itens[chave].Texto, Truncado: OriginalDeCorpoTruncado != null));
    public Task ExcluirAsync(Chave chave, CancellationToken ct) { Itens.Remove(chave); return Task.CompletedTask; }
    public Task<FaixaChegadas> ChegadasAsync(uint desde, uint ateExclusivo, CancellationToken ct)
    {
        if (FalhasDePagina > 0) { FalhasDePagina--; throw new IOException(); }
        var proximas = Itens.Values.Select(x => x.Resumo).Where(m => m.Chave.Pasta == "INBOX" &&
            m.Chave.Uid >= desde && m.Chave.Uid < ateExclusivo).OrderBy(m => m.Chave.Uid).Take(Buscador.PorPagina + 1).ToArray();
        uint cursor = proximas.Length > Buscador.PorPagina ? proximas[^1].Chave.Uid : ateExclusivo;
        return Task.FromResult(new FaixaChegadas(proximas.Take(Buscador.PorPagina).ToArray(), 4, cursor));
    }

    public Task<PaginaRemota> PaginaAsync(string pasta, uint? antesUid, int limite, CancellationToken ct)
    {
        if (FalhasDePagina > 0) { FalhasDePagina--; throw new IOException(); }
        var resumos = Itens.Values.Select(x => x.Resumo).Where(m => m.Chave.Pasta == pasta &&
            (antesUid == null || m.Chave.Uid < antesUid)).OrderByDescending(m => m.Chave.Uid).ToArray();
        return Task.FromResult(new PaginaRemota(resumos.Take(limite).ToArray(), resumos.Length > limite, ValidadePagina));
    }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    public Task TestarAsync(CancellationToken ct) => throw new NotSupportedException();
    public Task CriarPastaAsync(string? pai, string nome, CancellationToken ct) => throw new NotSupportedException();
    public Task RenomearPastaAsync(string pasta, string? pai, string novoNome, CancellationToken ct) => throw new NotSupportedException();
    public Task AssinarAsync(string pasta, bool assinar, CancellationToken ct) => throw new NotSupportedException();
    public Task RemoverPastaAsync(string pasta, CancellationToken ct) => throw new NotSupportedException();
    public List<ConsultaRemota> Consultas { get; } = [];
    public Func<string, ConsultaRemota, uint?, int, PaginaRemota>? Consultar { get; init; }
    public Func<string, ConsultaRemota, uint?, int, CancellationToken, Task<PaginaRemota>>? ConsultarComToken { get; init; }
    public Task<PaginaRemota> BuscarAsync(string pasta, ConsultaRemota consulta, uint? antesUid, int limite, CancellationToken ct)
    {
        Consultas.Add(consulta);
        if (ConsultarComToken != null) return ConsultarComToken(pasta, consulta, antesUid, limite, ct);
        if (Consultar != null) return Task.FromResult(Consultar(pasta, consulta, antesUid, limite));
        if (consulta == new ConsultaRemota()) return PaginaAsync(pasta, antesUid, limite, ct);
        if (consulta.ChavesEtiquetas is not { } chaves) throw new NotSupportedException();
        var resultado = Itens.Values.Select(x => x.Resumo).Where(m => m.Chave.Pasta == pasta &&
            (antesUid == null || m.Chave.Uid < antesUid) && m.Etiquetas.Any(chaves.Contains))
            .OrderByDescending(m => m.Chave.Uid).ToArray();
        return Task.FromResult(new PaginaRemota(resultado.Take(limite).ToArray(), resultado.Length > limite, 4));
    }
    public Task SalvarAnexoAsync(Chave chave, string parte, Stream destino, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> ObterParaMiniaturaAsync(Chave chave, string parte, Stream destino, CancellationToken ct) => Task.FromResult(false);
    public async Task OriginalAsync(Chave chave, Stream destino, CancellationToken ct)
    {
        if (OriginalDeCorpoTruncado is { } eml)
        {
            await destino.WriteAsync(eml, ct);
            return;
        }
        var (resumo, corpo) = Itens[chave];
        using var m = new MimeMessage { MessageId = resumo.MessageId, Date = resumo.Data, Subject = resumo.Assunto,
            Body = new TextPart("plain") { Text = corpo } };
        m.From.AddRange(InternetAddressList.Parse(resumo.De));
        m.To.AddRange(InternetAddressList.Parse(resumo.Para));
        await m.WriteToAsync(destino, ct);
    }
    public Task<Resumo> AlterarAsync(Chave chave, Alteracao alteracao, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (mensagem, texto) = Itens[chave];
        if (alteracao.SeModSeq.HasValue && alteracao.SeModSeq != mensagem.ModSeq) throw new InvalidOperationException();
        Alteracoes++;
        var novo = mensagem with { Lida = alteracao.Lida ?? mensagem.Lida, Estrela = alteracao.Estrela ?? mensagem.Estrela,
            Respondida = alteracao.Respondida ?? mensagem.Respondida, ModSeq = (mensagem.ModSeq ?? 0) + 1,
            Etiquetas = mensagem.Etiquetas.Union(alteracao.Adicionar ?? []).Except(alteracao.Remover ?? []).ToArray() };
        Itens[chave] = (novo, texto);
        return Task.FromResult(novo);
    }
    public Func<Chave, Chave?>? RespostaMovimento { get; set; }
    public Task<Chave?> MoverAsync(Chave chave, string destino, bool copiar, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Movimentos++;
        var (mensagem, texto) = Itens[chave];
        var nova = chave with { Pasta = destino, Uid = ++uid };
        Itens.Add(nova, (mensagem with { Chave = nova }, texto));
        if (!copiar) Itens.Remove(chave);
        return Task.FromResult<Chave?>(RespostaMovimento is null ? nova : RespostaMovimento(nova));
    }
    public Task MonitorarAsync(Action<AvisoCaixa> avisar, CancellationToken ct) =>
        Vigia?.Invoke(avisar, ct) ?? Task.Delay(Timeout.Infinite, ct);
}
