namespace Pmvni.Correio;

public sealed partial class CentralCorreio
{
    // Somente o consumidor do IDLE grava o diário desta conta. A chave original
    // identifica a chegada mesmo quando uma regra já a levou a outra pasta.
    enum EtapaChegada { Regra, Alterando, Movendo, Associar, Avisar, Publicar }
    sealed record PendenteChegada(Chave Origem, Resumo Atual, RegraLocal[] Regras, int Indice = 0,
        EtapaChegada Etapa = EtapaChegada.Regra, Chave? Destino = null, Chegada? Aviso = null);

    sealed class FilaChegadas(CentralCorreio central, ICorreioRemoto remoto)
    {
        readonly string registro = "chegadas/1/" + remoto.Conta.Id;
        readonly Dictionary<Chave, PendenteChegada> fila = [];
        readonly HashSet<Chave> avisadas = [];
        bool carregada;
        internal bool Pendente => fila.Count != 0;

        async Task GravarAsync(CancellationToken ct)
        {
            if (fila.Count == 0) central.Cofre.Apagar(registro);
            else await central.Cofre.GravarAsync(registro, fila.Values.ToArray(), ct).ConfigureAwait(false);
        }

        // Nem consumir o UID nem aplicar uma regra antes da primeira gravação.
        async Task PersistirAsync(Func<Task> acao, CancellationToken ct)
        {
            for (int tentativa = 0; ; tentativa++)
            {
                try { await acao().ConfigureAwait(false); return; }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    if (tentativa == 0) central.Informar("Não foi possível acessar as chegadas pendentes. Confira o armazenamento local.");
                    await Task.Delay(TimeSpan.FromSeconds(1 << Math.Min(tentativa, 5)), ct).ConfigureAwait(false);
                }
            }
        }

        internal async Task RetomarAsync(uint validade, CancellationToken ct)
        {
            if (!carregada)
            {
                await PersistirAsync(async () =>
                {
                    var dados = await central.Cofre.LerAsync<PendenteChegada[]>(registro, ct).ConfigureAwait(false);
                    foreach (var item in dados ?? []) fila[item.Origem] = item;
                }, ct).ConfigureAwait(false);
                carregada = true;
            }
            foreach (var item in fila.Values.ToArray())
            {
                if (item.Origem.ContaId != remoto.Conta.Id || item.Origem.UidValidity != validade)
                {
                    central.Informar("A Entrada mudou. Confira as mensagens pendentes e as pastas de destino das regras.");
                    fila.Remove(item.Origem);
                    avisadas.Remove(item.Origem);
                    await PersistirAsync(() => GravarAsync(ct), ct).ConfigureAwait(false);
                    continue;
                }
                await ProcessarAsync(item, ct).ConfigureAwait(false);
            }
        }

        internal async Task IncluirAsync(Resumo mensagem, CancellationToken ct)
        {
            var item = new PendenteChegada(mensagem.Chave, mensagem,
                central.Opcoes.Regras.Where(r => r.Aplicavel(mensagem)).ToArray());
            if (!fila.TryAdd(mensagem.Chave, item)) return;
            await PersistirAsync(() => GravarAsync(ct), ct).ConfigureAwait(false);
            await ProcessarAsync(item, ct).ConfigureAwait(false);
        }

        async Task ProcessarAsync(PendenteChegada item, CancellationToken ct)
        {
            async Task SalvarAsync(PendenteChegada novo)
            {
                fila[item.Origem] = item = novo;
                await GravarAsync(ct).ConfigureAwait(false);
            }
            try
            {
                while (item.Indice < item.Regras.Length && item.Etapa < EtapaChegada.Associar)
                {
                    var regra = item.Regras[item.Indice];
                    var atual = item.Atual;
                    if (item.Etapa == EtapaChegada.Regra)
                    {
                        if (!central.Opcoes.Regras.Contains(regra) ||
                            central.Opcoes.ChaveAnteriorSemMarcador(atual.Chave.ContaId, regra.Etiqueta, atual.GmailMessageId.HasValue))
                        {
                            central.Informar("Confira a configuração da regra " + regra.Nome + ". A regra não foi aplicada.");
                            await SalvarAsync(item with { Indice = item.Indice + 1 }).ConfigureAwait(false);
                            continue;
                        }
                        if (regra.Etiqueta != null || regra.MarcarLida)
                        {
                            await SalvarAsync(item with { Etapa = EtapaChegada.Alterando }).ConfigureAwait(false);
                            atual = await remoto.AlterarAsync(atual.Chave, new(Lida: regra.MarcarLida ? true : null,
                                Adicionar: regra.Etiqueta != null ? [regra.Etiqueta] : null), ct).ConfigureAwait(false);
                        }
                    }
                    else if (item.Etapa == EtapaChegada.Alterando)
                    {
                        // STORE sem recibo só autoriza leitura de confirmação.
                        atual = await remoto.ResumoAsync(atual.Chave, ct).ConfigureAwait(false);
                        if (atual.Chave != item.Atual.Chave || regra.MarcarLida && !atual.Lida ||
                            regra.Etiqueta != null && !atual.Etiquetas.Contains(regra.Etiqueta, atual.ComparadorEtiquetas))
                            throw new InvalidOperationException();
                    }
                    if (!string.IsNullOrWhiteSpace(regra.Pasta) && regra.Pasta != atual.Chave.Pasta)
                    {
                        if (item.Etapa != EtapaChegada.Movendo)
                        {
                            await SalvarAsync(item with { Etapa = EtapaChegada.Movendo, Atual = atual }).ConfigureAwait(false);
                            var movida = await remoto.MoverAsync(atual.Chave, regra.Pasta, false, ct).ConfigureAwait(false);
                            await SalvarAsync(item with { Destino = movida }).ConfigureAwait(false);
                        }
                        var destino = item.Destino;
                        if (destino == null && !string.IsNullOrEmpty(atual.MessageId))
                            destino = await remoto.ProcurarMessageIdAsync(regra.Pasta, atual.MessageId, ct).ConfigureAwait(false);
                        atual = await Operacoes.ConferirDestinoAsync(remoto, atual, regra.Pasta, destino, ct).ConfigureAwait(false);
                        await SalvarAsync(item with { Etapa = EtapaChegada.Associar, Atual = atual }).ConfigureAwait(false);
                        break;
                    }
                    await SalvarAsync(item with { Etapa = EtapaChegada.Regra, Indice = item.Indice + 1, Atual = atual })
                        .ConfigureAwait(false);
                }
                if (item.Etapa <= EtapaChegada.Associar)
                {
                    await central.AssociarChegadaAsync(remoto, item.Atual, ct).ConfigureAwait(false);
                    await SalvarAsync(item with { Etapa = EtapaChegada.Avisar }).ConfigureAwait(false);
                }
                if (item.Etapa == EtapaChegada.Avisar)
                {
                    var aviso = await central.PrepararAvisoAsync(item.Atual, ct).ConfigureAwait(false);
                    await SalvarAsync(item with { Etapa = EtapaChegada.Publicar, Aviso = aviso }).ConfigureAwait(false);
                }
                ct.ThrowIfCancellationRequested();
                central.PublicarChegada(item.Aviso!);
                fila.Remove(item.Origem);
                avisadas.Remove(item.Origem);
                await PersistirAsync(() => GravarAsync(ct), ct).ConfigureAwait(false);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                if (avisadas.Add(item.Origem)) central.Informar(item.Etapa is EtapaChegada.Alterando or EtapaChegada.Movendo
                    ? "Regra sem confirmação. Confira a Entrada e o destino. O Editor não repetirá a alteração."
                    : "Uma mensagem nova ficou pendente. O Editor retomará as etapas restantes.");
            }
        }
    }
}
