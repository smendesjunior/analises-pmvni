using Pmvni.Correio.Composicao;

namespace Pmvni.Correio.Migracao;

/// <summary>Recuperação de itens já registrados no cofre nativo. Não cria novas cópias.</summary>
public sealed partial class MigradorCorreio
{
    const string BaseMigracao = "migracao/perfil-editor/1/";
    const string ChaveAndamento = BaseMigracao + "andamento";
    const string ChaveRelatorio = BaseMigracao + "relatorio";
    const string ChaveLocais = BaseMigracao + "locais";
    const string ChaveRevisao = BaseMigracao + "revisao";
    const string ChaveInventario = BaseMigracao + "inventario";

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
