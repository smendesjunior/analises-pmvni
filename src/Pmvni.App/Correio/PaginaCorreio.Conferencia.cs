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

    async Task<ResultadoPesquisa> ConsultarHistoricoAsync(ICorreioRemoto remoto, Resumo mensagem,
        CancellationToken token, CancellationToken navegacaoAtual)
    {
        var conta = mensagem.Chave.ContaId;
        if (consultadas.TryGetValue(conta, out var anterior) && ReferenceEquals(anterior.Sessao, remoto))
            await anterior.Tarefa.WaitAsync(navegacaoAtual);
        else await CarregarPastasAsync(navegacaoAtual, false, somente: conta);
        navegacaoAtual.ThrowIfCancellationRequested();

        // O histórico tem seu próprio prazo e sua própria fila. Ele nunca cancela
        // os corpos, os anexos ou o rascunho da leitura que continua em tela.
        var consulta = ConsultaEmSegundoPlano.Para(remoto);
        var pastas = PastasDe(mensagem.Chave.ContaId);
        var prazo = CancellationTokenSource.CreateLinkedTokenSource(token);
        prazo.CancelAfter(PrazoDaConferencia);
        var etapas = Buscador.EtapasHistoricoAsync(consulta, mensagem, pastas, prazo.Token).GetAsyncEnumerator();
        bool continuar = false;
        try
        {
            // A primeira busca pertence à navegação. As próximas pertencem à leitura,
            // que pode continuar aberta durante uma atualização da lista.
            await using var parar = navegacaoAtual.Register(prazo.Cancel);
            if (!await etapas.MoveNextAsync()) throw new InvalidOperationException("A conversa ficou indisponível.");
            navegacaoAtual.ThrowIfCancellationRequested();
            var inicial = etapas.Current;
            if (inicial.ConferindoHistorico)
            {
                MostrarConferencia(true);
                continuar = true;
                _ = ConcluirLeituraAsync(etapas, mensagem.Chave, token, prazo);
            }
            return inicial;
        }
        catch (OperationCanceledException) when (prazo.IsCancellationRequested &&
            !navegacaoAtual.IsCancellationRequested && !token.IsCancellationRequested)
        {
            return new([mensagem], [AvisoPrazoHistorico]);
        }
        finally
        {
            if (!continuar)
            {
                prazo.Dispose();
                await etapas.DisposeAsync();
            }
        }
    }

    static readonly TimeSpan PrazoDaConferencia = TimeSpan.FromSeconds(45);
    const string AvisoPrazoHistorico = "A busca de outras mensagens demorou. Use Atualizar para tentar novamente.";

    async Task ConcluirLeituraAsync(IAsyncEnumerator<ResultadoPesquisa> etapas, Chave chave, CancellationToken ct,
        CancellationTokenSource prazo)
    {
        bool MesmaLeitura() => Ativa && !ct.IsCancellationRequested && leitura?.Token == ct;
        try
        {
            // Deixe passar aberturas rápidas e dê prioridade ao corpo visível.
            prazo.CancelAfter(PrazoDaConferencia);
            await Task.Delay(450, prazo.Token);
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
        catch (OperationCanceledException) when (prazo.IsCancellationRequested)
        {
            if (MesmaLeitura()) Informar("Histórico parcial. " + AvisoPrazoHistorico, InfoBarSeverity.Warning);
        }
        catch (Exception)
        {
            if (MesmaLeitura()) Informar("Não foi possível conferir todas as respostas. Use Atualizar.", InfoBarSeverity.Warning);
        }
        finally
        {
            if (MesmaLeitura()) MostrarConferencia(false);
            prazo.Dispose();
            await etapas.DisposeAsync();
        }
    }

    void CompletarCartoes(Chave chave, Conversa anterior, IReadOnlyList<Resumo> adicionais, bool primeiroLote = false)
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
        if (primeiroLote && unida.Cartoes.Count <= BlocoConversa)
        {
            primeiro = 0;
            ultimo = unida.Cartoes.Count;
            InserirBloco();
        }
        else if (inicioAtual < 0 || finalAtual < inicioAtual)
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
        AtualizarListaDaLeitura();
    }
}
