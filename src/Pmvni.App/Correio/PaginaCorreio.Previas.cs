using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    // PREVIEW nativo já vem no resumo. Só existe esta fila quando faltam trechos,
    // e somente para linhas efetivamente visíveis da página corrente.
    readonly Dictionary<Chave, string> previas = [];
    readonly Queue<Chave> ordemPrevias = [];
    const int MaximoPrevias = 150, LinhasPorJanela = 12;
    ScrollViewer? rolagemPrevias;
    DispatcherTimer? pausaPrevias;
    int geracaoPrevias;
    bool lendoPrevia;
    bool PodeCarregarPrevias => Ativa && !carregando && operacao == null && paginaAuxiliar == 0 &&
        Paineis.Visibility == Visibility.Visible && PainelLista.Visibility == Visibility.Visible &&
        Lista.IsLoaded && Lista.ActualHeight > 0 && linhas.Count > 0 && !linhas[0].Compacta;

    void IniciarPrevias(object sender, RoutedEventArgs e)
    {
        if (rolagemPrevias != null) rolagemPrevias.ViewChanged -= RolouLista;
        rolagemPrevias = Rolagem(Lista);
        if (rolagemPrevias != null) rolagemPrevias.ViewChanged += RolouLista;
        AgendarPrevias();
    }

    void DimensionarPrevias(object sender, SizeChangedEventArgs e) => AgendarPrevias();

    void RolouLista(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (e.IsIntermediate) SuspenderPrevias();
        else AgendarPrevias();
    }

    void SuspenderPrevias()
    {
        geracaoPrevias++;
        pausaPrevias?.Stop();
    }

    void SoltarPrevias()
    {
        SuspenderPrevias();
        Lista.Loaded -= IniciarPrevias;
        Lista.SizeChanged -= DimensionarPrevias;
        if (rolagemPrevias != null) rolagemPrevias.ViewChanged -= RolouLista;
        rolagemPrevias = null;
        if (pausaPrevias != null) pausaPrevias.Tick -= LerJanelaAtual;
        pausaPrevias = null;
        ordemPrevias.Clear();
        previas.Clear();
    }

    void AgendarPrevias()
    {
        SuspenderPrevias();
        if (!PodeCarregarPrevias) return;
        if (pausaPrevias == null)
        {
            pausaPrevias = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            pausaPrevias.Tick += LerJanelaAtual;
        }
        pausaPrevias.Start();
    }

    async void LerJanelaAtual(object? sender, object e)
    {
        pausaPrevias?.Stop();
        if (!PodeCarregarPrevias || Lista.ItemsPanelRoot is not ItemsStackPanel painel || painel.FirstVisibleIndex < 0)
            return;
        if (lendoPrevia) { pausaPrevias?.Start(); return; }
        int geracao = geracaoPrevias;
        int inicio = painel.FirstVisibleIndex;
        int fim = Math.Min(painel.LastVisibleIndex + 1, Math.Min(inicio + LinhasPorJanela, linhas.Count));
        lendoPrevia = true;
        try
        {
            HashSet<string>? falhas = null;
            for (int i = inicio; i < fim && i < linhas.Count; i++)
            {
                if (geracao != geracaoPrevias || !PodeCarregarPrevias) return;
                var linha = linhas[i];
                var m = linha.Mensagem;
                var id = m.Chave.ContaId;
                if (m.OrigemPrevia == null || previas.ContainsKey(m.Chave) || !central.Ativa(id) ||
                    estados.GetValueOrDefault(id)?.Online == false || falhas?.Contains(id) == true) continue;
                string texto;
                try
                {
                    // Não cancele uma leitura IMAP em curso a cada pixel de rolagem.
                    // Uma nova geração descarta a resposta e para antes da próxima linha.
                    using var prazo = CancellationTokenSource.CreateLinkedTokenSource(vida.Token);
                    prazo.CancelAfter(TimeSpan.FromSeconds(8));
                    texto = await Sessao(m.Chave).PreviaAsync(m, prazo.Token);
                }
                catch (Exception)
                {
                    if (!Ativa) return;
                    // A pasta continua utilizável com destinatário ou nomes de anexo.
                    (falhas ??= []).Add(id);
                    continue;
                }
                if (geracao != geracaoPrevias || !PodeCarregarPrevias || i >= linhas.Count ||
                    !ReferenceEquals(linha, linhas[i])) return;
                if (ordemPrevias.Count >= MaximoPrevias) previas.Remove(ordemPrevias.Dequeue());
                ordemPrevias.Enqueue(m.Chave);
                previas[m.Chave] = texto;
                if (texto.Length > 0)
                {
                    linha.AtualizarPrevia();
                    // Uma prévia recém-chegada pode identificar o processo sem
                    // alterar as medidas da linha. Atualize apenas o item ainda exibido.
                    if (Lista.ContainerFromItem(linha) is ListViewItem { ContentTemplateRoot: Grid raiz } item &&
                        ReferenceEquals(item.Content, linha) && raiz.FindName("DadosDaLinha") is Grid dados)
                        DistribuirResultado(dados, linha);
                }
            }
        }
        finally { lendoPrevia = false; }
    }
}
