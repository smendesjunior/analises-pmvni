using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    void MostrarConferencia(bool visivel)
    {
        ConferindoHistorico.IsIndeterminate = visivel;
        ConferindoHistorico.Visibility = Ver(visivel);
    }

    async Task<ResultadoPesquisa> IniciarLeituraAsync(ICorreioRemoto remoto, Resumo mensagem,
        CancellationToken token, CancellationToken navegacaoAtual)
    {
        var etapas = Buscador.EtapasHistoricoAsync(remoto, mensagem, PastasDe(mensagem.Chave.ContaId), token)
            .GetAsyncEnumerator();
        bool continuar = false;
        try
        {
            // A primeira busca pertence à navegação. As próximas pertencem à leitura,
            // que pode continuar aberta durante uma atualização da lista.
            using var parar = navegacaoAtual.Register(leitura!.Cancel);
            if (!await etapas.MoveNextAsync()) throw new InvalidOperationException("A conversa ficou indisponível.");
            navegacaoAtual.ThrowIfCancellationRequested();
            var inicial = etapas.Current;
            if (inicial.ConferindoHistorico)
            {
                MostrarConferencia(true);
                continuar = true;
                _ = ConcluirLeituraAsync(etapas, mensagem.Chave, token);
            }
            return inicial;
        }
        finally
        {
            if (!continuar) await etapas.DisposeAsync();
        }
    }

    async Task ConcluirLeituraAsync(IAsyncEnumerator<ResultadoPesquisa> etapas, Chave chave, CancellationToken ct)
    {
        bool MesmaLeitura() => Ativa && !ct.IsCancellationRequested && leitura?.Token == ct;
        try
        {
            // Deixe passar aberturas rápidas e dê prioridade ao corpo visível.
            await Task.Delay(450, ct);
            var jaRecebidas = etapas.Current.Itens.Select(m => m.Chave).ToHashSet();
            while (await etapas.MoveNextAsync())
            {
                if (!MesmaLeitura() || conversa == null || !conversa.Contem(chave) || alvo is not { } atual) return;
                var resultado = etapas.Current;
                var adicionais = resultado.Itens.Where(m => jaRecebidas.Add(m.Chave)).ToList();
                if (adicionais.Count > 0) CompletarCartoes(atual, conversa, adicionais);
                if (resultado.Avisos.Count > 0)
                    Informar("Histórico parcial. " + string.Join(" ", resultado.Avisos.Take(2)), InfoBarSeverity.Warning);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception)
        {
            if (MesmaLeitura()) Informar("Não foi possível conferir todas as respostas. Use Atualizar.", InfoBarSeverity.Warning);
        }
        finally
        {
            await etapas.DisposeAsync();
            if (MesmaLeitura()) MostrarConferencia(false);
        }
    }

    void CompletarCartoes(Chave chave, Conversa anterior, List<Resumo> adicionais)
    {
        // Preserve versões recentes de leitura, etiquetas, movimento e IDLE. A
        // conferência só fornece os resumos que faltaram na primeira etapa.
        var existentes = anterior.Cartoes.SelectMany(c => c.Ocorrencias);
        var unida = Conversas.Agrupar(existentes.Concat(adicionais), Opcoes.Etiquetas, chave, referencias: Opcoes.ReferenciasEtiquetas)
            .Single(c => c.Contem(chave));
        GuardarContexto(unida.Cartoes.SelectMany(c => c.Ocorrencias));
        int inicio = Math.Clamp(primeiro, 0, anterior.Cartoes.Count - 1);
        int final = Math.Clamp(ultimo - 1, inicio, anterior.Cartoes.Count - 1);
        var cartoesAtualizados = unida.Cartoes.ToList();
        int Posicao(int i) => cartoesAtualizados.FindIndex(c =>
            c.Ocorrencias.Any(m => m.Chave == anterior.Cartoes[i].Mensagem.Chave));
        int inicioAtual = Posicao(inicio), finalAtual = Posicao(final);
        conversa = unida;
        if (inicioAtual < 0 || finalAtual < inicioAtual)
        {
            // Um ID repetido descoberto depois pode separar dois grupos.
            ExibirHistorico(chave);
        }
        else
        {
            primeiro = inicio == 0 && finalAtual < BlocoConversa ? 0 : inicioAtual;
            ultimo = finalAtual + 1;
            if (ultimo < unida.Cartoes.Count && final == anterior.Cartoes.Count - 1)
                novasAcima = true;
            InserirBloco();
        }
        Reagrupar();
        faixa();
    }
}
