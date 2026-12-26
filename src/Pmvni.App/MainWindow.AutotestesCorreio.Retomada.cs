using System.Collections.Concurrent;
using Pmvni.Composicao.Web;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // O roteiro de laboratório pausa apenas o processo criado para este autoteste.
    // O servidor continua ativo, encerra as conexões e recebe duas mensagens.
    async Task ConferirRetomadaCorreioAsync()
    {
        var lab = LaboratorioEmail.CarregarSeAutoteste() ?? throw new InvalidOperationException("Laboratório ausente.");
        var dados = Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente)!;
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(vidaCorreio.Token);
        limite.CancelAfter(TimeSpan.FromSeconds(90));
        var ct = limite.Token;
        await MudarModuloAsync(Modulo.Correio);
        await AguardarPaginaAsync();
        var central = await CentralAsync();
        await MudarModuloAsync(Modulo.Relatorios);
        while (central.NaoLidas == null) await Task.Delay(50, ct);
        var contas = lab.Contas.Select(c => c.Split('@')[0]).ToArray();
        var inicio = contas.ToDictionary(id => id, id => central.EstadoAtual(id)!.Aviso);
        if (inicio.Values.Any(a => a.ProximoUid == null || a.UidValidity == 0 || !a.Online))
            throw new InvalidOperationException("Não há base para a retomada.");
        var novas = new ConcurrentQueue<Chegada>();
        central.Chegou += novas.Enqueue;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dados, "retomada-pronta"), Environment.ProcessId.ToString(), ct);
            while (novas.Count < contas.Length) await Task.Delay(100, ct);
            await Task.Delay(1500, ct);
            if (novas.Count != contas.Length || central.NaoLidas != inicio.Values.Sum(a => a.NaoLidas) + contas.Length)
                throw new InvalidOperationException("A retomada repetiu avisos ou alterou a contagem.");
            foreach (var id in contas)
            {
                var chegada = novas.Single(n => n.Mensagem.Chave.ContaId == id);
                var antes = inicio[id];
                var chave = new Chave(id, "INBOX", antes.UidValidity, antes.ProximoUid!.Value);
                if (chegada.Mensagem.Chave != chave || chegada.MostrarPrevia ||
                    await central.ResolverAvisoAsync(chegada.Token, ct) != chave)
                    throw new InvalidOperationException("O aviso perdeu a identidade ao retomar a conexão.");
                await using var controle = lab.Criar(central.Sessao(id).Conta);
                var confirmada = await controle.ResumoAsync(chave, ct);
                if (!Operacoes.MesmaMensagem(chegada.Mensagem, confirmada) || confirmada.Lida)
                    throw new InvalidOperationException("A sessão independente divergiu da chegada.");
            }
            if (novas.Count != contas.Length || moduloAtual != Modulo.Relatorios)
                throw new InvalidOperationException("A retomada alterou o módulo ativo ou repetiu o aviso.");
            await File.WriteAllTextAsync(Path.Combine(dados, "retomada.txt"),
                "Duas entradas reconectadas, uma chegada por conta, contagem atualizada e dois destinos privados confirmados. " +
                "As mensagens continuaram não lidas nas sessões independentes. Relatórios permaneceu ativo.", ct);
        }
        finally { central.Chegou -= novas.Enqueue; }
    }
}
