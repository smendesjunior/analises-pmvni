using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    async Task AcompanharCatalogosAsync(CancellationToken ct)
    {
        using var relogio = new PeriodicTimer(TimeSpan.FromSeconds(20));
        try
        {
            // O IDLE está associado à Entrada. As alterações de outro computador
            // no catálogo não geram eventos de nova mensagem nessa pasta.
            while (await relogio.WaitForNextTickAsync(ct))
            {
                if (!Ativa) break;
                AtualizarDiasSemResposta(DateTimeOffset.Now);
                foreach (var (id, consulta) in consultadas.ToArray())
                    if (consulta.Tarefa.IsCompleted && estados.GetValueOrDefault(id)?.Online != false)
                        _ = ConsultarCatalogoAsync(id, consulta);
                // Uma falha no primeiro LIST remove a consulta. Retomar também
                // essas contas quando a conexão voltar, sem reabrir o módulo.
                foreach (var conta in Opcoes.Contas)
                    if (central.Ativa(conta.Id) && !consultadas.ContainsKey(conta.Id) &&
                        estados.GetValueOrDefault(conta.Id)?.Online != false)
                        await CarregarPastasAsync(ct, false, aguardarRede: false, somente: conta.Id);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    async Task ConsultarCatalogoAsync(string id, ConsultaPastas consulta, bool edicao = false)
    {
        bool Vigente() => Ativa && ReferenceEquals(consultadas.GetValueOrDefault(id), consulta) &&
            central.Ativa(id) && ReferenceEquals(consulta.Sessao, central.Sessao(id));
        if (!Vigente() || consulta.Sessao is not ICatalogoRemoto ||
            (consulta.ConsultandoCatalogo || consulta.LimiteCatalogo) && !edicao) return;
        if (!edicao) consulta.ConsultandoCatalogo = true;
        try
        {
            var mudou = await central.SincronizarCatalogoAsync(id, vida.Token, consulta.Chaves);
            if (!Vigente()) return;
            var recuperou = consulta.FalhaCatalogo;
            consulta.FalhaCatalogo = false;
            if (mudou || CatalogoLateralMudou(Opcoes))
            {
                if (conversa != null && alvo is { } chave && chave.ContaId == id)
                {
                    conversa = Conversas.Agrupar(conversa.Cartoes.SelectMany(c => c.Ocorrencias), Opcoes.Etiquetas,
                        chave, referencias: Opcoes.ReferenciasEtiquetas).FirstOrDefault(g => g.Contem(chave));
                    InserirBloco();
                }
                Reagrupar();
                AgendarContagem(id);
            }
            if (recuperou && !Opcoes.EdicoesEtiquetas.Any(e => e.ContaId == id))
                Informar("As etiquetas desta conta voltaram a sincronizar.", InfoBarSeverity.Success);
        }
        catch (CapacidadeCatalogoException erro)
        {
            if (!Vigente()) return;
            if (edicao || !consulta.LimiteCatalogo) Informar(erro.Message, InfoBarSeverity.Warning);
            consulta.FalhaCatalogo = consulta.LimiteCatalogo = true;
        }
        catch (Exception)
        {
            if (!Vigente()) return;
            if (edicao || !consulta.FalhaCatalogo)
                Informar(Opcoes.EdicoesEtiquetas.Any(e => e.ContaId == id)
                    ? "Etiqueta salva neste computador. O Editor tentará sincronizar a alteração novamente."
                    : "Não foi possível sincronizar as etiquetas desta conta. As configurações locais foram preservadas.",
                    InfoBarSeverity.Warning);
            consulta.FalhaCatalogo = true;
        }
        finally { if (!edicao) consulta.ConsultandoCatalogo = false; }
    }
}
