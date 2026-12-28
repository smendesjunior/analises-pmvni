using Pmvni.Correio.Composicao;

namespace Pmvni.Correio.Migracao;

/// <summary>Importação repetível. O único perfil de origem é Correio/Perfil do Editor.
/// O código não chama o cliente anterior, não lê seu cofre de senhas e não inicia sessões de rede.</summary>
public sealed partial class MigradorCorreio
{
    const string BaseMigracao = "migracao/perfil-editor/1/";
    const string ChaveAndamento = BaseMigracao + "andamento";
    const string ChaveRelatorio = BaseMigracao + "relatorio";
    const string ChaveLocais = BaseMigracao + "locais";
    const string ChaveRevisao = BaseMigracao + "revisao";
    const string ChaveInventario = BaseMigracao + "inventario";
    sealed record Andamento(int Versao, string Nome, string Geracao);
    static readonly RelatorioMigracao Ausente = new(false, "", [], [], []);

    public Task<RelatorioMigracao> InventariarAsync(CancellationToken ct) => Task.Run(async () =>
    {
        Verificar(raiz);
        Verificar(perfil);
        if (!Directory.Exists(perfil)) return Ausente;
        var arquivos = Inventariar(perfil, ct);
        var leitor = new LeitorDePerfil(perfil, perfil);
        await leitor.LerContasAsync(somenteInventario: true, ct).ConfigureAwait(false);
        return leitor.Relatorio("", arquivos);
    }, ct);

    public async Task<RelatorioMigracao?> UltimoAsync(CentralCorreio central, CancellationToken ct)
    {
        if (central.Opcoes.ImportacaoCorreio is not { } nome) return null;
        var backup = PastaBackup(nome);
        if (!Directory.Exists(backup))
            throw new InvalidDataException("A cópia de segurança da migração não está disponível.");
        var cofre = new CofreCorreio(backup);
        var relatorio = await cofre.LerAsync<RelatorioMigracao>(ChaveRelatorio, ct).ConfigureAwait(false)
            ?? throw new InvalidDataException("O relatório da migração não foi localizado.");
        var pendentes = new List<AssinaturaPendente>();
        foreach (var item in relatorio.AssinaturasPendentes)
        {
            if (!Pendente(central.Opcoes, item)) continue;
            if (await cofre.LerAsync<string>(ChaveAssinatura(item), ct).ConfigureAwait(false) != item.EstadoOriginal)
                pendentes.Add(item);
        }
        return relatorio with { AssinaturasPendentes = [.. pendentes] };
    }

    public Task<RelatorioMigracao> ImportarAsync(CentralCorreio central, IProgress<string>? progresso, CancellationToken ct) =>
        ImportarAsync(central, progresso, automatica: false, ct);

    Task<RelatorioMigracao> ImportarAsync(CentralCorreio central, IProgress<string>? progresso, bool automatica, CancellationToken ct) =>
        Task.Run(async () =>
        {
            await Fila.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await central.CarregarAsync(ct).ConfigureAwait(false);
                var antes = central.Opcoes;
                if (automatica && (antes.ImportacaoRevertida ||
                    antes.ImportacaoCorreio != null && !AplicativoAnteriorPresente)) return Ausente;
                var concluida = await UltimoAsync(central, ct).ConfigureAwait(false);
                if (concluida != null) return concluida;
                Verificar(raiz);
                Verificar(perfil);
                if (!Directory.Exists(perfil)) return Ausente;
                if (automatica && !File.Exists(Resolver(perfil, "prefs.js"))) return Ausente;
                progresso?.Report("Conferindo o perfil anterior do Editor");
                var arquivos = Inventariar(perfil, ct);
                var geracao = Geracao(arquivos);
                var tarefa = await central.Cofre.LerAsync<Andamento>(ChaveAndamento, ct).ConfigureAwait(false);
                if (tarefa != null && tarefa.Versao != Versao)
                    throw new InvalidDataException("Versão de migração incompatível. Atualize o Editor.");
                if (tarefa != null)
                {
                    // Uma interrupção entre as gravações pode ter tornado o índice visível antes
                    // do registro das preferências. Só retirar os itens desta tentativa incompleta.
                    _ = PastaBackup(tarefa.Nome);
                    await CartoesInstitucionais.ReverterMigracaoAsync(central.Cofre, tarefa.Nome, ct).ConfigureAwait(false);
                }
                if (tarefa == null || tarefa.Geracao != geracao)
                {
                    tarefa = new(Versao, Prefixo + Guid.NewGuid().ToString("N"), geracao);
                    await central.Cofre.GravarAsync(ChaveAndamento, tarefa, ct).ConfigureAwait(false);
                }
                var backup = PastaBackup(tarefa.Nome);
                var cofre = new CofreCorreio(backup);
                var copia = Resolver(backup, "Perfil");
                if (automatica) ConferirEspaco(arquivos, copia, ct);
                EntradaPerfil[] conferidos;
                try { conferidos = await CopiarAsync(arquivos, copia, progresso, ct).ConfigureAwait(false); }
                catch (InvalidDataException)
                {
                    // A próxima tentativa usará um novo destino. A cópia divergente fica intacta para inspeção.
                    central.Cofre.Apagar(ChaveAndamento);
                    throw;
                }
                await cofre.GravarAsync(ChaveInventario, conferidos, ct).ConfigureAwait(false);
                progresso?.Report("Lendo contas, identidades, etiquetas e regras");
                var leitor = new LeitorDePerfil(copia, perfil);
                await leitor.LerContasAsync(somenteInventario: false, ct).ConfigureAwait(false);
                // A cópia automática pode durar vários minutos. Reconhecer inclusive
                // uma conta que o usuário conectou durante a cópia.
                if (automatica) antes = central.Opcoes;
                leitor.AssociarContasExistentes(antes.Contas);
                progresso?.Report("Lendo contatos, agenda e tarefas");
                await leitor.LerDadosAsync(conferidos, ct).ConfigureAwait(false);
                progresso?.Report("Identificando mensagens locais para revisão");
                await leitor.LerLocaisAsync(backup, conferidos, ct).ConfigureAwait(false);
                await cofre.GravarAsync(ChaveLocais, leitor.Locais, ct).ConfigureAwait(false);
                const string cartoes = @"extensions\cartoes-fluent@local.invalid.xpi";
                if (conferidos.Any(a => string.Equals(a.Relativo, cartoes, StringComparison.OrdinalIgnoreCase)))
                {
                    progresso?.Report("Importando imagens das assinaturas institucionais");
                    try
                    {
                        await using var xpi = File.OpenRead(Resolver(copia, cartoes));
                        if (xpi.Length > 32 * 1024 * 1024) throw new InvalidDataException();
                        leitor.Cartoes = await CartoesInstitucionais.ImportarAsync(cofre, xpi, ct,
                            preservarExistentes: true).ConfigureAwait(false);
                        if (leitor.Cartoes == 0) leitor.Avisar("Nenhum cartão válido no complemento. Importe o catálogo de assinaturas do kit.");
                        xpi.Position = 0;
                        await leitor.LerReferenciasAsync(xpi, ct).ConfigureAwait(false);
                    }
                    catch (InvalidDataException) { leitor.Avisar("Pacote de cartões não reconhecido. A cópia foi preservada. Confira o catálogo de assinaturas do kit."); }
                }
                else leitor.Avisar("O perfil não inclui o complemento de cartões. Para usar os cartões institucionais, importe assinaturas.zip do kit ao escrever.");
                var relatorio = leitor.Relatorio(backup, conferidos);
                await cofre.GravarAsync(ChaveRelatorio, relatorio, ct).ConfigureAwait(false);
                // Preservar ações feitas na caixa enquanto o leitor trabalhava. Se
                // as contas mudaram após a associação, manter a proteção de concorrência.
                if (automatica && central.Opcoes is var atuais && ReferenceEquals(atuais.Contas, antes.Contas))
                    antes = atuais;
                var depois = Mesclar(antes, leitor.Preferencias(), tarefa.Nome);
                await cofre.GravarAsync(ChaveRevisao, new Revisao(antes, depois), ct).ConfigureAwait(false);
                progresso?.Report("Concluindo a migração sem ativar as contas");
                ct.ThrowIfCancellationRequested();
                // O identificador é gravado atomicamente junto com os novos dados. Uma interrupção
                // após essa troca retorna o relatório da mesma geração sem reaplicar registros.
                if (leitor.Cartoes > 0)
                    await CartoesInstitucionais.IncluirDaMigracaoAsync(central.Cofre, cofre, tarefa.Nome, ct).ConfigureAwait(false);
                try
                {
                    await central.AlterarAsync(atual => ReferenceEquals(atual, antes) ? depois :
                        throw new InvalidOperationException("As preferências mudaram. Retome a importação para preservar a edição."),
                        ct).ConfigureAwait(false);
                }
                finally
                {
                    if (leitor.Cartoes > 0 && central.Opcoes.ImportacaoCorreio != tarefa.Nome)
                        await CartoesInstitucionais.ReverterMigracaoAsync(central.Cofre, tarefa.Nome, CancellationToken.None)
                            .ConfigureAwait(false);
                }
                central.Cofre.Apagar(ChaveAndamento);
                return relatorio;
            }
            finally { Fila.Release(); }
        }, ct);

    public async Task RestaurarAsync(CentralCorreio central, CancellationToken ct)
    {
        await Fila.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (central.Opcoes.ImportacaoCorreio is not { } nome) return;
            var pasta = PastaBackup(nome);
            if (!Directory.Exists(pasta)) throw new InvalidDataException("A cópia de segurança não está disponível.");
            var cofre = new CofreCorreio(pasta);
            var revisao = await cofre.LerAsync<Revisao>(ChaveRevisao, ct).ConfigureAwait(false);
            if (revisao?.Depois.ImportacaoCorreio != nome) throw new InvalidDataException("Revisão de origem incompatível.");
            // O perfil original, cartões compartilhados, credenciais posteriores, rascunhos e o servidor não são alterados.
            await CartoesInstitucionais.ReverterMigracaoAsync(central.Cofre, nome, ct).ConfigureAwait(false);
            try
            {
                await central.AlterarAsync(atual => atual.ImportacaoCorreio == nome ? Desfazer(atual, revisao) :
                    throw new InvalidOperationException("A importação em uso mudou. Confira o relatório."), ct).ConfigureAwait(false);
            }
            finally
            {
                if (central.Opcoes.ImportacaoCorreio == nome)
                    await CartoesInstitucionais.IncluirDaMigracaoAsync(central.Cofre, cofre, nome, CancellationToken.None)
                        .ConfigureAwait(false);
            }
            central.Cofre.Apagar(ChaveAndamento);
        }
        finally { Fila.Release(); }
    }
}
