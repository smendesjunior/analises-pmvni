using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    // Resumos recentes ajudam a resolver referências e etiquetas de outras pastas.
    // Não contêm o MIME, não viram resultados por conta própria e desaparecem ao sair do módulo.
    readonly Dictionary<Chave, Resumo> contextoMensagens = [];
    const int MaxContexto = 375;
    readonly HashSet<string> revisarContas = [];
    CancellationTokenSource? revisaoEmTela;
    bool conferindo;

    void GuardarContexto(IEnumerable<Resumo> lote)
    {
        foreach (var m in lote.TakeLast(MaxContexto))
        {
            if (contextoMensagens.TryGetValue(m.Chave, out var atual) && atual.ModSeq > m.ModSeq) continue;
            contextoMensagens[m.Chave] = m;
        }
        int excesso = contextoMensagens.Count - MaxContexto;
        if (excesso > 0)
            foreach (var r in contextoMensagens.Values.OrderBy(r => r.Data).Take(excesso).ToArray())
                contextoMensagens.Remove(r.Chave);
    }

    void EncerrarRevisao()
    {
        var fonte = revisaoEmTela;
        revisaoEmTela = null;
        conferindo = false;
        fonte?.Cancel();
    }

    void AgendarRevisao(string? conta = null)
    {
        if (!Ativa) return;
        if (conta != null) revisarContas.Add(conta);
        if (conferindo || carregando || operacao != null || Paineis.Visibility != Visibility.Visible || paginaAuxiliar != 0) return;
        // Há servidores que anunciam em IDLE apenas novas mensagens. Confere também as marcas
        // uma vez por intervalo, só enquanto a tela tem itens e sem abrir conexões adicionais.
        bool aguardar = revisarContas.Count == 0;
        if (aguardar && (revisaoEmTela != null || resumos.Count + cartoes.Count == 0)) return;
        EncerrarRevisao();
        revisaoEmTela = CancellationTokenSource.CreateLinkedTokenSource(vida.Token);
        _ = ConferirEmTelaAsync(revisaoEmTela, aguardar);
    }

    IEnumerable<Resumo> Visiveis()
    {
        if (alvo is { } chave && conversa?.Cartoes.SelectMany(c => c.Ocorrencias)
            .FirstOrDefault(m => m.Chave == chave) is { } selecionada) yield return selecionada;
        static IEnumerable<T> Janela<T>(ListView lista, IList<T> itens)
        {
            var painel = lista.ItemsPanelRoot as ItemsStackPanel;
            int inicio = Math.Max(0, (painel?.FirstVisibleIndex ?? 0) - 3);
            int fim = Math.Min(itens.Count, inicio + Buscador.PorPagina);
            for (int i = inicio; i < fim; i++) yield return itens[i];
        }
        foreach (var c in Janela(Historico, cartoes)) yield return c.Mensagem;
        foreach (var l in Janela(Lista, linhas)) yield return l.Mensagem;
        // Inclui os ancestrais carregados para a herança, inclusive se o filtro os ocultar.
        foreach (var m in resumos.Take(Buscador.PorPagina)) yield return m;
    }

    async Task ConferirEmTelaAsync(CancellationTokenSource fonte, bool aguardar)
    {
        var ct = fonte.Token;
        try
        {
            await Task.Delay(aguardar ? TimeSpan.FromSeconds(90) : TimeSpan.FromMilliseconds(350), ct);
            if (revisaoEmTela != fonte || carregando || operacao != null) return;
            conferindo = true;
            var solicitadas = revisarContas.ToHashSet();
            revisarContas.Clear();
            var lotes = Visiveis().Where(r => aguardar || solicitadas.Contains(r.Chave.ContaId))
                .DistinctBy(r => r.Chave).GroupBy(r => r.Chave.ContaId).ToArray();
            foreach (var lote in lotes)
            {
                ct.ThrowIfCancellationRequested();
                if (estados.GetValueOrDefault(lote.Key)?.Online == false || !central.Ativa(lote.Key)) continue;
                var antes = lote.ToDictionary(r => r.Chave);
                try
                {
                    var conferencia = await AtualizacaoDaLista.ConferirAsync(central.Sessao(lote.Key), lote, ct);
                    ct.ThrowIfCancellationRequested();
                    if (revisaoEmTela != fonte || carregando || operacao != null) { revisarContas.Add(lote.Key); continue; }
                    if (conferencia.Confirmadas.Count == 0 && conferencia.Removidas.Count == 0) continue;
                    var presentes = Visiveis().DistinctBy(m => m.Chave).ToDictionary(r => r.Chave);
                    bool Atual(Chave chave) => presentes.TryGetValue(chave, out var m) && ReferenceEquals(m, antes[chave]);
                    var alteradas = conferencia.Confirmadas.Where(r => Atual(r.Chave)).ToArray();
                    var removidas = conferencia.Removidas.Where(Atual).ToArray();
                    if (alteradas.Length + removidas.Length == 0) continue;
                    await ExibirResultadoAsync(conferencia with { Confirmadas = alteradas, Removidas = removidas }, sincronizando: true);
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    Informar("Não foi possível conferir todas as alterações desta conta. Atualize a pasta.", InfoBarSeverity.Warning);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception) { if (!ct.IsCancellationRequested) Informar("Confira as mensagens com Atualizar.", InfoBarSeverity.Warning); }
        finally
        {
            if (revisaoEmTela == fonte)
            {
                revisaoEmTela = null;
                conferindo = false;
                AgendarRevisao();
            }
            fonte.Dispose();
        }
    }
}
