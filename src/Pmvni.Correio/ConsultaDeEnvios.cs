namespace Pmvni.Correio;

internal sealed record RevisaoEnvio(uint Uid, DateTimeOffset? AguardarEtiquetaAte = null);
internal sealed record PosicaoEnvios(string Pasta, uint Validade, uint UltimoUid, DateTimeOffset ConferidoEm)
{
    public RevisaoEnvio[] Revisar { get; init; } = [];
}

internal sealed record ConsultaDeEnvios(PosicaoEnvios Posicao, IReadOnlyList<Resumo> Envios,
    IReadOnlyList<PastaRemota> Pastas)
{
    internal static async Task<ConsultaDeEnvios> BuscarAsync(ICorreioRemoto remoto, PosicaoEnvios? anterior,
        DateTimeOffset agora, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var conta = remoto.Conta;
        var pastas = await remoto.PastasAsync(ct).WaitAsync(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        bool definida = conta.Pastas.TryGetValue(FuncaoPasta.Enviados, out var nome);
        var alvos = pastas.Where(p => p.Selecionavel &&
            (definida ? p.Nome == nome : p.Funcao == FuncaoPasta.Enviados)).ToArray();
        if (alvos.Length != 1 || string.IsNullOrWhiteSpace(alvos[0].Nome))
            throw new InvalidOperationException("Defina uma única pasta de enviados para o acompanhamento.");

        var pasta = alvos[0];
        uint validade = pasta.UidValidity ?? 0;
        // SENTSINCE usa a data do cabeçalho. Uma cópia arquivada com atraso pode
        // trazer uma data antiga. Havendo cursor válido, consulte apenas por UID.
        var inicio = agora.LocalDateTime.Date.AddDays(-14);
        if (anterior is { Validade: > 0 } && anterior.ConferidoEm != default && anterior.ConferidoEm <= agora)
        {
            var retomada = anterior.ConferidoEm.LocalDateTime.Date.AddDays(-1);
            if (retomada < inicio) inicio = retomada;
        }
        uint confirmado = anterior is { Validade: > 0 } && anterior.Pasta == pasta.Nome &&
            (validade == 0 || validade == anterior.Validade) ? anterior.UltimoUid : 0;
        uint? antes = null;
        var envios = new List<Resumo>();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var consulta = confirmado == 0 ? new ConsultaRemota(Desde: inicio) :
                new ConsultaRemota { UidMinimo = confirmado == uint.MaxValue ? uint.MaxValue : confirmado + 1 };
            var lote = await remoto.BuscarAsync(pasta.Nome, consulta, antes, Buscador.PorPagina, ct)
                .WaitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (lote.UidValidity == 0 || validade != 0 && validade != lote.UidValidity ||
                lote.HaMais && lote.Itens.Count == 0)
                throw new InvalidDataException("A pasta de enviados mudou durante a consulta.");
            validade = lote.UidValidity;
            // LIST nem sempre informa a validade. Se a troca só apareceu no
            // primeiro SELECT, refaça a consulta desde o início da janela.
            if (confirmado != 0 && anterior?.Validade != validade)
            {
                confirmado = 0;
                continue;
            }
            foreach (var item in lote.Itens)
            {
                var chave = item.Chave;
                if (chave.ContaId != conta.Id || chave.Pasta != pasta.Nome || chave.UidValidity != validade ||
                    chave.Uid == 0 || chave.Uid >= antes)
                    throw new InvalidDataException("O servidor retornou uma sequência inválida de enviados.");
                antes = chave.Uid;
                if (chave.Uid > confirmado) envios.Add(item);
            }
            if (!lote.HaMais || antes <= confirmado)
            {
                uint ultimo = envios.Count == 0 ? confirmado : envios[0].Chave.Uid;
                envios.Reverse();
                return new(new(pasta.Nome, validade, ultimo, agora), envios, pastas);
            }
        }
    }
}
