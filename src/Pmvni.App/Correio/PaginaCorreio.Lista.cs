using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    void IrEntrada(object sender, RoutedEventArgs e) => Fazer(EntradaAsync);
    Task EntradaAsync()
    {
        AtualizarConta();
        if (Opcoes.Contas.Length == 0 && !somenteAjustes) return MostrarInicioEmailAsync();
        return ContaAtual == null || !central.Ativa(ContaId) ? AreaAsync(5)
            : AbrirPastaAsync(ContaId, "INBOX", Opcoes.Unificada, reiniciar: true);
    }

    internal Task AbrirPastaAsync(string conta, string pasta, bool unificada = false, bool reiniciar = false,
        Chave? selecionada = null, EstadoListaEmail? retomada = null) =>
        NavegarAsync(async ct =>
        {
            if (reiniciar || conta != ContaId || pasta != navegacao.Pasta || unificada != navegacao.ListaUnificada)
            {
                navegacao.Filtro = new();
                navegacao.Selecionada = null;
            }
            navegacao.ContaId = conta;
            navegacao.Pasta = pasta;
            navegacao.ListaUnificada = unificada;
            aba = null;
            pesquisa = null;
            MontarAbas();
            LimparLista();
            if (retomada != null) AplicarEstadoLista(retomada);
            // Encerrar a seleção múltipla limpa a chave anterior. Só depois
            // selecione o destino e garanta que a categoria não o esconda.
            if (selecionada != null)
            {
                navegacao.Selecionada = selecionada;
                if (UsarPrioridade) Prioridades.SelectedItem = Prioridades.Items[0];
            }
            CampoPesquisa.Text = "";
            Titulo = PastaAtual.Text = unificada ? "Entrada unificada" : NomePasta(PastasDe(conta).FirstOrDefault(p => p.Nome == pasta), pasta);
            ResumoTopo = unificada ? "Todas as contas ativas" : ContaAtual?.Endereco ?? "";
            faixa();
            // INBOX tem nome estável no IMAP. Reserve a fila para a página visível
            // antes de atualizar as árvores, inclusive a das outras contas.
            bool entrada = pasta == "INBOX";
            foreach (var id in (unificada ? Opcoes.Contas.Where(c => central.Ativa(c.Id)).Select(c => c.Id) : [conta]))
                if (central.Ativa(id)) cursores[id] = default;
            if (entrada && cursores.Count > 0)
            {
                await Task.WhenAll(ProximaAsync(ct), CarregarPastasAsync(ct, false, aguardarRede: false));
            }
            else await CarregarPastasAsync(ct, false, somente: conta);
            ct.ThrowIfCancellationRequested();
            if (!unificada)
            {
                Titulo = PastaAtual.Text = NomePasta(PastasDe(conta).FirstOrDefault(p => p.Nome == pasta), pasta);
                if (!central.Ativa(conta))
                {
                    ListaVazia.Text = "Esta conta está pausada. Abra Contas para autenticar.";
                    Informar("Os nomes das pastas foram preservados. Reconecte a conta para ler as mensagens.");
                    return;
                }
            }
            if (!entrada) await ProximaAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (selecionada is { } chave && resumos.All(r => r.Chave != chave))
            {
                var localizada = await Sessao(chave).ResumoAsync(chave, ct);
                ct.ThrowIfCancellationRequested();
                resumos.Add(localizada);
                Reagrupar();
            }
            if (retomada != null) await ConcluirRetomadaAsync(null, retomada, ct);
            else RestaurarLista(selecionada);
        });

    void LimparLista()
    {
        if (Lista.SelectionMode == ListViewSelectionMode.Multiple) ModoMultiplo(false);
        atualizandoLista = true;
        Lista.SelectedItem = null;
        linhas.Clear();
        TotalPesquisa.Text = "0";
        situacao = "";
        AtualizarMarcacao();
        Mais.Content = "Carregar mais";
        atualizandoLista = false;
        resumos.Clear();
        cursores.Clear();
        proximasPesquisas = [];
        situacaoEtiqueta = null;
        chegadasNaConsulta = null;
        herancaLimitada = false;
        validades.Clear();
        Mais.Visibility = Visibility.Collapsed;
        ListaVazia.Text = "";
        AtualizarFiltrosVisiveis(Opcoes);
    }

    void RestaurarLista(Chave? selecionada = null, bool focar = false)
    {
        string endereco = EnderecoLista;
        var atual = transicao;
        var origem = aba;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!Ativa || PainelLista.Visibility != Visibility.Visible || EnderecoLista != endereco || linhas.Count == 0 ||
                atual != transicao || !ReferenceEquals(aba, origem) || Lista.XamlRoot == null) return;
            Lista.UpdateLayout();
            if (focar && Lista.IsLoaded && Ativa && atual == transicao) Lista.Focus(FocusState.Programmatic);
            if (selecionada is { } c && linhas.FirstOrDefault(l => l.Conversa.Contem(c)) is { } linha)
                Lista.ScrollIntoView(linha);
            else if (navegacao.Posicoes.TryGetValue(endereco, out var posicao))
                Rolagem(Lista)?.ChangeView(null, posicao, null, true);
        });
    }

    void ProximaPagina(object sender, RoutedEventArgs e) => CarregarMais();

    void CarregarMais()
    {
        if (carregando || Mais.Visibility != Visibility.Visible) return;
        if (pesquisa == null) Fazer(() => NavegarAsync(ProximaAsync, manterLeitura: true));
        else if (proximasPesquisas.Count > 0 && (aba?.Tipo == TipoAbaEmail.Pesquisa ? aba : aba?.Origem) is { } origem)
            Fazer(() => NavegarAsync(ct => PesquisarPaginaAsync(origem, pesquisa, proximasPesquisas, ct), manterLeitura: true));
    }

    async Task ProximaAsync(CancellationToken ct)
    {
        var pasta = navegacao.Pasta;
        var trabalhos = cursores.ToArray().Select(async par =>
        {
            try { return (par.Key, Pagina: await PaginaDaLista.CarregarAsync(central.Sessao(par.Key), pasta, par.Value, ct)); }
            catch (Exception) when (!ct.IsCancellationRequested && !Autoteste.Ativo) { return (par.Key, Pagina: (PaginaDaLista?)null); }
        }).ToArray();
        List<string> problemas = [];
        bool pendente = true;
        // A primeira conta disponível já permite abrir a mensagem enquanto a
        // caixa unificada aguarda as demais. Não reconstruir para cada conta.
        await foreach (var tarefa in Task.WhenEach(trabalhos))
        {
            var (conta, pagina) = await tarefa;
            ct.ThrowIfCancellationRequested();
            if (pagina == null)
            {
                problemas.Add(Opcoes.Contas.FirstOrDefault(c => c.Id == conta)?.Endereco ?? "Conta");
                continue;
            }
            if (validades.TryGetValue(conta, out uint v) && v != pagina.UidValidity)
            {
                Invalidar(conta, pasta);
                problemas.Add("A pasta mudou no servidor");
                continue;
            }
            validades[conta] = pagina.UidValidity;
            IncorporarLote(pagina.Itens);
            if (pagina.Proxima is { } proxima)
            {
                cursores[conta] = proxima;
                if (proxima.AntesNaoLidas > 1)
                    _ = CompletarNaoLidasAsync(conta, pasta, proxima, pagina.UidValidity, ct);
            }
            else cursores.Remove(conta);
            if (pendente && pagina.Itens.Count > 0 && trabalhos.Any(t => !t.IsCompleted))
            {
                pendente = false;
                Reagrupar();
            }
        }
        ct.ThrowIfCancellationRequested();
        Mais.Visibility = Ver(cursores.Count != 0);
        Reagrupar();
        if (problemas.Count > 0)
        {
            Informar("Sincronização parcial. Use Atualizar para tentar novamente. " + string.Join(" · ", problemas),
                InfoBarSeverity.Warning);
            if (linhas.Count == 0) ListaVazia.Text = "Não foi possível abrir a pasta. Confira a conexão ou autentique a conta em Ajustes.";
        }
    }

    async Task CompletarNaoLidasAsync(string conta, string pasta, CursorDaLista cursor, uint validade, CancellationToken ct)
    {
        bool Vigente() => Ativa && !ct.IsCancellationRequested && pesquisa == null && navegacao.Pasta == pasta &&
            cursores.TryGetValue(conta, out var atual) && atual == cursor && validades.GetValueOrDefault(conta) == validade;
        try
        {
            // A primeira página já pode ser lida. A pesquisa não prende a abertura nem
            // descarta a página se o servidor estiver lento ou recusar a consulta.
            await Task.Yield();
            if (!Vigente()) return;
            var sessao = central.Sessao(conta);
            using var prazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
            prazo.CancelAfter(TimeSpan.FromSeconds(12));
            var (itens, proxima) = await PaginaDaLista.NaoLidasAnterioresAsync(sessao, pasta, cursor, validade, prazo.Token);
            if (!Vigente() || !central.Ativa(conta) || !ReferenceEquals(central.Sessao(conta), sessao)) return;
            cursores[conta] = proxima;
            if (itens.Count == 0) return;
            // Não sobrescrever uma leitura ou marca atualizada enquanto o lote estava em trânsito.
            var conhecidas = resumos.Select(m => m.Chave).ToHashSet();
            resumos.AddRange(itens.Where(m => conhecidas.Add(m.Chave)));
            Reagrupar();
        }
        catch (Exception)
        {
            if (Vigente()) Informar("Não foi possível conferir os não lidos mais antigos. Use Atualizar ou Carregar mais.",
                InfoBarSeverity.Warning);
        }
    }

    void IncorporarLote(IEnumerable<Resumo> lote)
    {
        var indices = resumos.Select((m, i) => (m.Chave, i)).ToDictionary(p => p.Chave, p => p.i);
        foreach (var item in lote)
        {
            if (indices.TryGetValue(item.Chave, out int i)) resumos[i] = item;
            else { indices[item.Chave] = resumos.Count; resumos.Add(item); }
        }
    }

    void Incorporar(Resumo resumo)
    {
        var indice = resumos.FindIndex(m => m.Chave == resumo.Chave);
        if (indice < 0) resumos.Add(resumo);
        else resumos[indice] = resumo;
    }

    internal void AtualizarPrazos()
    {
        if (Ativa && !carregando && Paineis.Visibility == Visibility.Visible)
            Reagrupar();
    }

    void Reagrupar()
    {
        if (!Ativa) return;
        Chave[] selecionadas = Lista.SelectionMode == ListViewSelectionMode.Multiple
            ? Lista.SelectedItems.OfType<LinhaMensagemEmail>().Select(l => l.Mensagem.Chave).ToArray() : [];
        var opcoes = Opcoes;
        bool atualizarEtiquetas = AtualizarCatalogoLateral(opcoes);
        var novas = new List<LinhaMensagemEmail>();
        var funcoes = new Dictionary<(string Conta, string Pasta), FuncaoPasta>();
        var enviados = opcoes.Contas.ToDictionary(c => c.Id, c => PastaEnviados(c.Id));
        var exibidas = resumos.Select(m => m.Chave).ToHashSet();
        // A etiqueta confere a conversa no servidor. Um resumo de uma aba antiga
        // não pode reintroduzir uma marca que já foi removida em outro aparelho.
        var todas = pesquisa?.EtiquetaExata != null ? resumos :
            resumos.Concat(contextoMensagens.Values.Where(r => !exibidas.Contains(r.Chave)));
        foreach (var c in Conversas.Agrupar(todas, opcoes.Etiquetas, navegacao.Selecionada, exibidas,
                     referencias: opcoes.ReferenciasEtiquetas, preferirEntrada: pesquisa?.EtiquetaExata != null))
        {
            if (etiquetasLaterais.TryGetValue(c.Ultima.Mensagem.Chave.ContaId, out var catalogo))
                atualizarEtiquetas |= catalogo.Registrar(c);
            if (pesquisa?.EtiquetaExata == null && !opcoes.Exibir(c, pesquisa?.Estado, DateTimeOffset.Now)) continue;
            var conta = opcoes.Contas.FirstOrDefault(t => t.Id == c.Ultima.Mensagem.Chave.ContaId);
            if (conta == null) continue;
            var aceitaveis = c.Cartoes.Where(m => exibidas.Contains(m.Mensagem.Chave) && navegacao.Filtro.Aceita(m) && (pesquisa?.Aceita(m) ?? true));
            var acao = opcoes.Acoes.FirstOrDefault(a => a.ContaId == conta.Id);
            if (pesquisa == null) aceitaveis = aceitaveis.TakeLast(1);
            foreach (var item in aceitaveis)
            {
                var origem = item.Mensagem.Chave;
                var pasta = (origem.ContaId, origem.Pasta);
                if (!funcoes.TryGetValue(pasta, out var funcao)) funcoes[pasta] = funcao = Funcao(origem);
                novas.Add(new(c, item, conta, opcoes.Compacta, navegacao.ListaUnificada ||
                    pesquisa != null && navegacao.Alcance == AlcancePesquisa.Todas, opcoes.DaConversa(c), acao,
                    pesquisa?.Analistas != null, previas, resultadoPesquisa: pesquisa != null, funcaoPasta: funcao,
                    pastaEnviados: enviados[conta.Id]));
            }
        }
        var ordenadas = OrdenarLista(novas);
        atualizandoLista = true;
        try
        {
            // Não remonta as linhas que não mudaram, mesmo quando uma nova mensagem entra no topo.
            var manter = ordenadas.Select(l => l.Mensagem.Chave).ToHashSet();
            for (int i = linhas.Count - 1; i >= 0; i--)
                if (!manter.Contains(linhas[i].Mensagem.Chave)) linhas.RemoveAt(i);
            var existentes = linhas.ToDictionary(l => l.Mensagem.Chave);
            for (int i = 0; i < ordenadas.Length; i++)
            {
                var nova = ordenadas[i];
                if (i >= linhas.Count || linhas[i].Mensagem.Chave != nova.Mensagem.Chave)
                {
                    if (existentes.TryGetValue(nova.Mensagem.Chave, out var antiga)) linhas.Move(linhas.IndexOf(antiga), i);
                    else { linhas.Insert(i, nova); continue; }
                }
                var atual = linhas[i];
                if (atual.Periodo != nova.Periodo || atual.Mensagem != nova.Mensagem || atual.Compacta != nova.Compacta || atual.MeusProcessos != nova.MeusProcessos ||
                    atual.ResultadoPesquisa != nova.ResultadoPesquisa || atual.Edicao != nova.Edicao ||
                    atual.Opcoes with { Vinculos = null } != nova.Opcoes with { Vinculos = null } ||
                    atual.Unificada != nova.Unificada || atual.Acao != nova.Acao || atual.Conta != nova.Conta ||
                    atual.PastaEnviados != nova.PastaEnviados || atual.Alvo.Ocorrencias.Count != nova.Alvo.Ocorrencias.Count ||
                    atual.Alvo.Ocorrencias.Count > 1 && !atual.Alvo.Ocorrencias.Select(o => o.Chave)
                        .SequenceEqual(nova.Alvo.Ocorrencias.Select(o => o.Chave)) ||
                    !atual.Alvo.Marcas.SequenceEqual(nova.Alvo.Marcas) ||
                    !atual.Conversa.Cartoes.Select(a => a.Mensagem).SequenceEqual(nova.Conversa.Cartoes.Select(a => a.Mensagem)))
                    linhas[i] = nova;
            }
            // Entregue o primeiro lote já ordenado, sem um evento nativo por inclusão.
            // A coleção continua ligada para todos os movimentos e alterações seguintes.
            if (linhas.Count > 0) Lista.ItemsSource ??= linhas;
            if (Lista.SelectionMode == ListViewSelectionMode.Multiple)
            {
                Lista.SelectedItems.Clear();
                foreach (var l in linhas.Where(l => selecionadas.Contains(l.Mensagem.Chave))) Lista.SelectedItems.Add(l);
            }
            else Lista.SelectedItem = linhas.FirstOrDefault(l => l.Mensagem.Chave == navegacao.Selecionada) ??
                (navegacao.Selecionada is { } chave ? linhas.FirstOrDefault(l => l.Conversa.Contem(chave)) : null);
        }
        finally { atualizandoLista = false; }
        AtualizarMarcacao();
        ListaVazia.Text = linhas.Count != 0 ? "" :
            situacaoEtiqueta is { } aviso ? aviso :
            pesquisa?.EtiquetaExata != null && navegacao.Filtro == new FiltroRapido() ? "Nenhum e-mail com esta etiqueta." :
            pesquisa != null && proximasPesquisas.Count > 0 ? "Ainda não há resultados. Continue a pesquisa nas próximas pastas." :
            UsarPrioridade && Prioridades.SelectedItem != Prioridades.Items[0] ? "Nenhuma mensagem nesta categoria. Veja Todas ou carregue mais." :
            pesquisa != null ? "Nenhum resultado neste conjunto. Revise os termos e o alcance." :
            navegacao.Filtro != new FiltroRapido() ? "Nenhuma mensagem com estes filtros. Limpe os filtros ou carregue mais." : "Esta pasta está vazia.";
        AtualizarTotais();
        if (atualizarEtiquetas) MontarPastas();
        AtualizarFiltrosVisiveis(opcoes);
        AgendarPrevias();
        faixa();
    }

    internal void AplicarFiltro(FiltroRapido novo)
    {
        navegacao.Filtro = novo;
        Reagrupar();
    }

    void AtualizarFiltrosVisiveis(Preferencias opcoes) =>
        CoresEmail.Filtros(FiltrosAtivos, navegacao.Filtro, navegacao.Filtro.Responsavel.Length == 0 ? null :
            opcoes.Catalogo(ContaId, resumos, ChavesDaEntrada(ContaId)).FirstOrDefault(t =>
                opcoes.ComparadorEtiquetas(ContaId).Equals(t.Chave, navegacao.Filtro.Responsavel)),
            AplicarFiltro, DescreverAnalista(opcoes),
            () => Fazer(ConfigurarAnalistaAsync));

    void AtualizarTotais()
    {
        if (!Ativa || paginaAuxiliar != 0 || Paineis.Visibility != Visibility.Visible) return;
        var avisos = central.NaoLidas switch { 1 => "  ·  1 não lida nas entradas",
            { } total => $"  ·  {total} não lidas nas entradas", null => "" };
        TotalPesquisa.Text = linhas.Count.ToString("N0");
        var rotulo = pesquisa == null ? linhas.Count == 1 ? "conversa" : "conversas" : linhas.Count == 1 ? "resultado" : "resultados";
        situacao = $"{linhas.Count} {rotulo}  ·  " + (resumos.Count == 1 ? "1 mensagem carregada" : $"{resumos.Count} mensagens carregadas") + avisos;
        if (pesquisa?.EtiquetaExata != null)
        {
            var naoLidas = linhas.Count(l => !l.Mensagem.Lida);
            situacao = (linhas.Count == 1 ? "1 e-mail" : $"{linhas.Count:N0} e-mails") + "  ·  " +
                (naoLidas == 1 ? "1 não lido" : $"{naoLidas:N0} não lidos");
        }
        if (proximasPesquisas.Count > 0 || situacaoEtiqueta != null) situacao += "  ·  pesquisa parcial";
        if (herancaLimitada) situacao += "  ·  herança das etiquetas limitada às mensagens carregadas";
        if (!carregando && operacao == null) Situacao.Text = situacao;
    }

    void MudouSelecao(object sender, SelectionChangedEventArgs e)
    {
        if (atualizandoLista || !Ativa || alvo != null || PainelLista.Visibility != Visibility.Visible) return;
        AtualizarMarcacao();
        if (Lista.SelectedItem is LinhaMensagemEmail linha && Lista.SelectionMode == ListViewSelectionMode.Single)
            navegacao.Selecionada = linha.Mensagem.Chave;
        faixa();
    }

    // O primeiro clique pode fazer a barra de abas aparecer e deslocar a lista.
    // Registre a posição do ponteiro antes de mudar o layout, sem atrasar a leitura.
    readonly record struct CliqueMensagem(Chave Chave, Windows.Foundation.Point Posicao, double Topo, long Instante);
    CliqueMensagem? ultimoClique, toqueNaLista;
    readonly PointerEventHandler aoPressionarMensagem;
    CliqueMensagem? cliqueDeslocado;
    void ReiniciarClique(object sender, KeyRoutedEventArgs e)
    {
        ultimoClique = toqueNaLista = null;
        cliqueDeslocado = null;
    }

    void PressionarMensagem(object sender, PointerRoutedEventArgs e)
    {
        cliqueDeslocado = null;
        var ponto = e.GetCurrentPoint(RaizCorreio);
        toqueNaLista = ponto.Properties.IsLeftButtonPressed &&
            ponto.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse &&
            LinhaDoEvento(Lista, e.OriginalSource) is { Content: LinhaMensagemEmail l }
            ? new(l.Mensagem.Chave, ponto.Position, ponto.Position.Y - e.GetCurrentPoint(Lista).Position.Y, Environment.TickCount64) : null;
        if (toqueNaLista == null) ultimoClique = null;
    }

    void ClicarMensagem(object sender, ItemClickEventArgs e)
    {
        if (Lista.SelectionMode == ListViewSelectionMode.Multiple || e.ClickedItem is not LinhaMensagemEmail l) return;
        if (ManterPrimeiroClique(l)) return;
        ultimoClique = toqueNaLista;
        toqueNaLista = null;
        navegacao.Selecionada = l.Mensagem.Chave;
        Fazer(() => AbrirResumoAsync(l.Mensagem));
    }

    // ItemClick e DoubleTapped podem chegar em ordens diferentes. Eles
    // pertencem à mesma pressão até o próximo toque ou ação de teclado.
    bool ManterPrimeiroClique(LinhaMensagemEmail linha)
    {
        if (cliqueDeslocado is { } gesto && gesto.Chave == linha.Mensagem.Chave &&
            Environment.TickCount64 - gesto.Instante <= new Windows.UI.ViewManagement.UISettings().DoubleClickTime) return true;
        if (ultimoClique is not { } a || toqueNaLista is not { } b || b.Chave != linha.Mensagem.Chave ||
            a.Chave == b.Chave || Math.Abs(a.Topo - b.Topo) <= 2 ||
            Math.Abs(a.Posicao.X - b.Posicao.X) > 2 || Math.Abs(a.Posicao.Y - b.Posicao.Y) > 2 ||
            b.Instante - a.Instante > new Windows.UI.ViewManagement.UISettings().DoubleClickTime ||
            linhas.FirstOrDefault(item => item.Mensagem.Chave == a.Chave) is not { } original) return false;
        ultimoClique = toqueNaLista = null;
        cliqueDeslocado = b;
        // Uma barra de aviso pode sumir antes da resposta IMAP. Acompanhar
        // a transição original também nesse intervalo, enquanto alvo é nulo.
        var iniciada = transicao;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!Ativa || cliqueDeslocado != b || iniciada != transicao || iniciada?.IsCancellationRequested == true ||
                (alvo != a.Chave && (alvo != null || !carregando)) || Lista.SelectionMode != ListViewSelectionMode.Single ||
                Lista.SelectedItem is not LinhaMensagemEmail atual || atual.Mensagem.Chave != b.Chave ||
                linhas.FirstOrDefault(item => item.Mensagem.Chave == a.Chave) is not { } manter) return;
            Lista.SelectedItem = manter;
            if (Lista.ContainerFromItem(manter) is ListViewItem recipiente) recipiente.Focus(FocusState.Pointer);
        });
        if (original.Edicao is { } edicao) Fazer(() => EditarAsync(original.Mensagem, edicao));
        return true;
    }

    void DuploClique(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (LinhaDoEvento(Lista, e.OriginalSource) is not { Content: LinhaMensagemEmail l } ||
            Lista.SelectionMode == ListViewSelectionMode.Multiple) return;
        e.Handled = true;
        if (ManterPrimeiroClique(l)) return;
        if (l.Edicao is { } edicao)
            Fazer(() => EditarAsync(l.Mensagem, edicao));
        else if (alvo != l.Mensagem.Chave) Fazer(() => AbrirResumoAsync(l.Mensagem));
    }

    void SelecionarVarios(object sender, RoutedEventArgs e) => ModoMultiplo(Lista.SelectionMode != ListViewSelectionMode.Multiple);

    void ModoMultiplo(bool ativo)
    {
        Lista.IsItemClickEnabled = !ativo;
        Lista.SelectionMode = ativo ? ListViewSelectionMode.Multiple : ListViewSelectionMode.Single;
        if (ativo) Lista.SelectedItems.Clear(); else Lista.SelectedItem = null;
        if (!ativo) navegacao.Selecionada = null;
        AtualizarMarcacao();
        if (Ativa) { Dispor(); faixa(); }
    }

    // Uma inscrição por lista. O contêiner recebe os dados atuais inclusive
    // quando volta da fila de reciclagem com o mesmo modelo visual.
    void PrepararLinhaMensagem(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        if (e.ItemContainer.ContentTemplateRoot is not Grid raizLinha) return;
        var linha = e.InRecycleQueue ? null : e.Item as LinhaMensagemEmail;
        if (raizLinha.FindName("DadosDaLinha") is Grid dados)
        {
            if (linha != null) DistribuirResultado(dados, linha);
            else
            {
                dados.Tag = null;
                ((Grid)dados.FindName("ProtocoloNaLista")).Children.Clear();
            }
        }
        if (raizLinha.FindName("MarcasNaLista") is StackPanel marcas)
        {
            if (linha == null) marcas.Children.Clear();
            else CoresEmail.MarcasDaLista(marcas, linha);
        }

        // Só observar textos para pesquisas com trechos a realçar. O corpo
        // usado como prévia pode chegar depois que a linha ficou visível.
        bool realcar = linha != null && pesquisa != null && pesquisa.Realce.Any(t => t != "*");
        if (!realcar && raizLinha.Tag is not true) return;
        ObservarRealce(raizLinha, "AutorNaLista", realcar);
        ObservarRealce(raizLinha, "AssuntoNaLista", realcar);
        ObservarRealce(raizLinha, "PreviaNaLista", realcar);
        raizLinha.Tag = realcar;
    }

    void PreencherProtocolo(Grid destino, (int Numero, int Ano)? protocolo)
    {
        destino.Children.Clear();
        if (protocolo is not { } p) return;
        // A ação abre apenas a pasta indicada no selo, inclusive quando o número
        // veio da prévia. Não busca a mensagem nem seleciona anexos para copiar.
        var abrir = Botao("Abrir processo", "", () => TrabalharAsync(ct =>
            processo($"{p.Numero}/{p.Ano}", null, ct)), true);
        abrir.Margin = new(0, 2, 0, 0);
        CoresEmail.Processo(abrir, p.Numero, p.Ano, compacto: true);
        destino.Children.Add(abrir);
    }

    void ObservarRealce(Grid raizLinha, string nome, bool realcar)
    {
        if (raizLinha.FindName(nome) is not TextBlock texto) return;
        if (realcar)
        {
            if (texto.Tag is not long)
                texto.Tag = texto.RegisterPropertyChangedCallback(TextBlock.TextProperty, AoMudarTextoDaLista);
            Realcar(texto);
        }
        else if (texto.Tag is long registro)
        {
            texto.UnregisterPropertyChangedCallback(TextBlock.TextProperty, registro);
            texto.Tag = null;
            texto.TextHighlighters.Clear();
        }
    }

    void AoMudarTextoDaLista(DependencyObject sender, DependencyProperty _) => Realcar((TextBlock)sender);

    void Realcar(TextBlock texto)
    {
        texto.TextHighlighters.Clear();
        if (pesquisa == null || string.IsNullOrEmpty(texto.Text)) return;
        var recursos = Application.Current.Resources;
        var realce = new Microsoft.UI.Xaml.Documents.TextHighlighter
        {
            Background = (Brush)recursos["PmvniRealceBusca"],
            Foreground = (Brush)recursos["PmvniTextoBusca"]
        };
        foreach (var termo in pesquisa.Realce.Where(t => t != "*"))
        {
            int i = 0;
            while ((i = texto.Text.IndexOf(termo, i, StringComparison.CurrentCultureIgnoreCase)) >= 0 && i + termo.Length <= texto.Text.Length)
            {
                realce.Ranges.Add(new Microsoft.UI.Xaml.Documents.TextRange { StartIndex = i, Length = termo.Length });
                i += termo.Length;
            }
        }
        if (realce.Ranges.Count != 0) texto.TextHighlighters.Add(realce);
    }
}
