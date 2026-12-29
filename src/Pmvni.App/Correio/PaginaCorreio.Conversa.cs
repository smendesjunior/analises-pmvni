using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    readonly HashSet<CartaoEmail> visiveis = [];
    CancellationTokenSource? leitura;
    internal string AssuntoAtual => Assunto.Text;
    internal void RealcarCorpo(TextBlock texto) => Realcar(texto);
    internal void Agir(Func<Task> acao) => Fazer(acao);
    internal void Encaminhar(Resumo m) => Fazer(() => ResponderAsync(m, encaminhar: true));
    readonly SemaphoreSlim corpos = new(2, 2);
    const int BlocoConversa = 30;
    // Até Loaded o painel ainda está vazio. Uma estimativa evita que o WinUI
    // materialize de uma vez dezenas de cartões e anexos para preencher o visor.
    const double AlturaProvisoriaCartao = 128;
    int primeiro, ultimo;
    bool novasAcima;

    int ultimoAviso;

    internal async Task AbrirAvisoAsync(Task<Chave?> destino)
    {
        // A resolução do token lê o cofre. Uma nova ação enquanto isso
        // tem precedência, inclusive se o usuário abrir outro aviso.
        int pedido = ++ultimoAviso;
        var origem = transicao;
        var chave = await destino;
        if (!Ativa || origem != transicao || pedido != ultimoAviso) return;
        if (chave is { } mensagem) await AbrirAlvoAsync(mensagem);
        else Informar("O aviso expirou. Consulte a Entrada.");
    }

    internal Task AbrirAlvoAsync(Chave chave) => AbrirAlvoAsync(chave, false);
    Task AbrirResumoAsync(Resumo esperado, bool individual = false) =>
        AbrirAlvoAsync(esperado.Chave, individual, esperado: esperado);

    async Task AbrirAlvoAsync(Chave chave, bool individual, AbaEmail? existente = null, Resumo? esperado = null)
    {
        if (existente == null && (resumos.Count == 0 && pesquisa == null || paginaAuxiliar > 0 && aba?.Tipo != TipoAbaEmail.Anexo))
        {
            if (!await PrepararAsync(() => AbrirPastaAsync(chave.ContaId, chave.Pasta, selecionada: chave))) return;
        }
        await NavegarAsync(async ct =>
        {
            var remoto = Sessao(chave);
            var mensagem = await remoto.ResumoAsync(chave, ct);
            ct.ThrowIfCancellationRequested();
            if (existente != null && !navegacao.Aberta(existente)) return;
            if (mensagem.Chave != chave || esperado != null && !Operacoes.MesmaMensagem(esperado, mensagem))
                throw new InvalidOperationException("O resultado mudou. Atualize a pasta.");
            // Uma aba guarda apenas a origem e a posição. A árvore de leitura,
            // o corpo e os anexos são liberados ao mudar de aba.
            var origem = existente != null ? navegacao.OrigemAberta(existente) :
                aba?.Tipo == TipoAbaEmail.Pesquisa ? aba : navegacao.OrigemAberta(aba);
            if (origem?.Tipo != TipoAbaEmail.Pesquisa) origem = null;
            var titulo = string.IsNullOrWhiteSpace(mensagem.Assunto) ? "(Sem assunto)" : mensagem.Assunto;
            if (existente?.Lista is { } anterior && (existente.Origem == null || origem != null))
                AplicarEstadoLista(anterior);
            navegacao.Selecionada = chave;
            var lista = navegacao.CapturarLista(navegacao.Posicoes.GetValueOrDefault(EnderecoLista), resumos.Count, OrdenacaoAtual);
            aba = existente ?? navegacao.Abrir(new(TipoAbaEmail.Mensagem, titulo, chave.ContaId, chave.Pasta, chave,
                Individual: individual) { Origem = origem, Lista = lista });
            Titulo = origem?.Titulo ?? PastaAtual.Text;
            ResumoTopo = remoto.Conta.Endereco;
            Assunto.Text = titulo;
            ToolTipService.SetToolTip(Assunto, titulo);
            var retorno = origem != null ? "Voltar aos resultados" : "Voltar à pasta";
            AutomationProperties.SetName(BotaoVoltar, retorno);
            ToolTipService.SetToolTip(BotaoVoltar, retorno);
            leitura = CancellationTokenSource.CreateLinkedTokenSource(vida.Token);
            alvo = chave;
            // Os comandos precisam da seleção da mensagem assim que a leitura
            // abre, mesmo quando o reagrupamento da lista fica para depois.
            if (Lista.SelectionMode == ListViewSelectionMode.Single)
                Lista.SelectedItem = LinhaSelecionada(chave);
            if (resumos.Any(r => r.Chave == mensagem.Chave) || pesquisa == null && mensagem.Chave.Pasta == navegacao.Pasta &&
                (navegacao.ListaUnificada || mensagem.Chave.ContaId == ContaId)) Incorporar(mensagem);
            MontarAbas();
            Dispor();
            var aberta = aba;
            var atual = leitura;
            void MostrarPrimeiros(IReadOnlyList<Resumo> itens)
            {
                var reunidas = individual ? itens : itens.Concat(resumos.Where(r => r.Chave.ContaId == chave.ContaId));
                conversa = Conversas.Agrupar(reunidas, Opcoes.Etiquetas, chave, referencias: Opcoes.ReferenciasEtiquetas)
                    .Single(c => c.Contem(chave));
                GuardarContexto(conversa.Cartoes.SelectMany(c => c.Ocorrencias));
                ExibirHistorico(aberta.Ancora, aberta.Deslocamento);
                MostrarResposta(mensagem);
                AtualizarListaDaLeitura();
            }
            if (individual)
            {
                MostrarPrimeiros([mensagem]);
                return;
            }

            // Em conexões rápidas monte o lote inteiro de uma vez. Se a busca
            // ainda estiver ocupada, o resumo já validado basta para ler, abrir
            // anexos, responder ou navegar. O restante só completa os cartões.
            var consulta = ConsultarHistoricoAsync(remoto, mensagem, atual.Token, ct);
            bool antecipada = !consulta.IsCompleted && await Task.WhenAny(consulta, Task.Delay(250, ct)) != consulta &&
                !ct.IsCancellationRequested && !consulta.IsCompleted;
            ResultadoPesquisa? historico = null;
            try
            {
                if (antecipada)
                {
                    MostrarPrimeiros([mensagem]);
                    MostrarConferencia(true);
                    carregando = false;
                    Indicador();
                    faixa();
                }
                historico = await consulta;
            }
            finally
            {
                if (antecipada && leitura == atual && historico?.ConferindoHistorico != true)
                    MostrarConferencia(false);
            }
            ct.ThrowIfCancellationRequested();
            if (leitura != atual || !ReferenceEquals(aberta, aba)) return;
            if (historico.Avisos.Count > 0) Informar("Histórico parcial. " + string.Join(" ", historico.Avisos.Take(2)), InfoBarSeverity.Warning);
            if (antecipada)
            {
                if (conversa != null && alvo is { } selecionada && conversa.Contem(selecionada))
                    CompletarCartoes(selecionada, conversa, historico.Itens, primeiroLote: true);
                return;
            }
            var naLista = resumos.Select(r => r.Chave).ToHashSet();
            foreach (var item in historico.Itens)
                if (naLista.Contains(item.Chave)) Incorporar(item);
            MostrarPrimeiros(historico.Itens);
        }, destino: existente);
    }

    CancellationTokenSource? listaPendente;

    void AtualizarListaDaLeitura()
    {
        // Na leitura a lista de origem está oculta. Reunir os avisos do corpo,
        // do histórico e da abertura e atender o ponteiro antes de refazer a lista.
        if (leitura == null || PainelLista.Visibility == Visibility.Visible) { Reagrupar(); return; }
        if (listaPendente == leitura) return;
        var atual = listaPendente = leitura;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (listaPendente != atual) return;
            listaPendente = null;
            if (Ativa && leitura == atual && !atual.IsCancellationRequested) Reagrupar();
        });
    }

    void LimparLeitura()
    {
        listaPendente = null;
        foreach (var cartao in visiveis.ToArray())
        {
            if (cartao.Parent is StackPanel celula) EsvaziarCelula(celula);
            else cartao.Liberar();
        }
        visiveis.Clear();
        novasAcima = false;
        MostrarConferencia(false);
        leitura?.Cancel();
        leitura?.Dispose();
        leitura = null;
        preparandoResposta = null;
        cartoes.Clear();
        alvo = null;
        conversa = null;
        Assunto.Text = "";
        Nenhuma.Visibility = Visibility.Visible;
        Anteriores.Visibility = Novas.Visibility = Visibility.Collapsed;
        RodapeResposta.Children.Clear();
        AtalhoResposta.Children.Clear();
    }

    void ExibirHistorico(Chave? ancora = null, double deslocamento = 0)
    {
        if (conversa == null || alvo == null) return;
        var itens = conversa.Cartoes;
        int idx = ancora is { } a ? itens.ToList().FindIndex(c => c.Mensagem.Chave == a) :
            itens.ToList().FindIndex(c => !c.Mensagem.Lida);
        if (idx < 0) idx = itens.ToList().FindIndex(c => c.Mensagem.Chave == alvo);
        if (idx < 0) idx = itens.Count - 1;
        primeiro = Math.Max(0, Math.Min(idx - 4, itens.Count - BlocoConversa));
        ultimo = Math.Min(itens.Count, primeiro + BlocoConversa);
        InserirBloco();
        var posicao = itens[idx].Mensagem.Chave;
        var esperada = leitura;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!Ativa || leitura != esperada || cartoes.Count == 0) return;
            if (Historico.ItemsPanelRoot == null) Historico.UpdateLayout();
            var rolagem = Rolagem(Historico);
            // A última mensagem ainda pode crescer ao receber o corpo e os anexos.
            // Ancorar a extremidade de chegada evita deixar as ações fora da tela.
            if (rolagem != null) rolagem.VerticalAnchorRatio = Opcoes.RecentesPrimeiro || cartoes.Count <= 1 ? 0 : 1;
            if (deslocamento > 0 || cartoes[0].Mensagem.Chave == posicao && Anteriores.Visibility == Visibility.Collapsed)
                rolagem?.ChangeView(null, deslocamento, null, true);
            else if (cartoes.FirstOrDefault(c => c.Mensagem.Chave == posicao) is { } cartao)
            {
                if (Historico.ContainerFromItem(cartao) == null)
                {
                    Historico.ScrollIntoView(cartao, ScrollIntoViewAlignment.Leading);
                    Historico.UpdateLayout();
                }
                if (Historico.ContainerFromItem(cartao) is FrameworkElement linha && rolagem is { } visor)
                {
                    double inicio = linha.TransformToVisual(visor).TransformPoint(default).Y;
                    if (Math.Abs(inicio) > 1) visor.ChangeView(null, Math.Max(0, visor.VerticalOffset + inicio), null, true);
                }
            }
        });
    }

    internal Task ExpandirLeituraAsync()
    {
        if (conversa == null) return Task.CompletedTask;
        // Ao expandir, o destino passa a ser o início. A âncora no fim
        // traria a última mensagem de volta enquanto os cartões crescem.
        if (Rolagem(Historico) is { } visor) visor.VerticalAnchorRatio = 0;
        primeiro = 0;
        ultimo = conversa.Cartoes.Count;
        aba?.ExpandirTodas();
        InserirBloco();
        if (cartoes.Count > 0) Historico.ScrollIntoView(cartoes[0]);
        return Task.CompletedTask;
    }

    void InserirBloco()
    {
        if (conversa == null || aba == null) return;
        ultimo = Math.Min(ultimo, conversa.Cartoes.Count);
        var lista = conversa.Cartoes.Skip(primeiro).Take(ultimo - primeiro);
        if (Opcoes.RecentesPrimeiro) lista = lista.Reverse();
        var existentes = cartoes.ToDictionary(c => c.Mensagem.Chave);
        var atual = new List<CartaoVisual>();
        var enviados = PastaEnviados(aba.ContaId);
        DateTime? data = null;
        foreach (var item in lista)
        {
            var m = item.Mensagem;
            var dia = m.Data.LocalDateTime.Date;
            string rotulo = dia == data ? "" : dia == DateTime.Today ? "Hoje" :
                dia == DateTime.Today.AddDays(-1) ? "Ontem" : dia.ToString("dddd, d 'de' MMMM 'de' yyyy", new System.Globalization.CultureInfo("pt-BR"));
            data = dia;
            if (existentes.TryGetValue(m.Chave, out var anterior) && anterior.PastaEnviados == enviados)
            {
                anterior.Cartao = item;
                anterior.Dia = rotulo;
                anterior.Expandido = aba.Expandida(m.Chave);
                atual.Add(anterior);
            }
            else
            {
                atual.Add(new(item, central.Sessao(m.Chave.ContaId).Conta, rotulo, aba.Expandida(m.Chave), enviados));
            }
        }
        var manter = atual.ToHashSet();
        for (int i = cartoes.Count - 1; i >= 0; i--) if (!manter.Contains(cartoes[i])) cartoes.RemoveAt(i);
        for (int i = 0; i < atual.Count; i++)
        {
            if (i < cartoes.Count && cartoes[i] == atual[i]) continue;
            int pos = cartoes.IndexOf(atual[i]);
            if (pos >= 0) cartoes.Move(pos, i);
            else cartoes.Insert(i, atual[i]);
        }
        // O ListView virtualiza o primeiro bloco pronto e observa os lotes seguintes.
        if (cartoes.Count > 0) Historico.ItemsSource ??= cartoes;
        foreach (var c in visiveis.ToArray()) c.Atualizar();
        // Na ordem inversa o aviso já dá acesso à chegada. Alterar também
        // o cabeçalho da lista deslocaria em uma linha a mensagem em leitura.
        if (!Opcoes.RecentesPrimeiro || !novasAcima)
            Anteriores.Visibility = Ver(Opcoes.RecentesPrimeiro ? ultimo < conversa.Cartoes.Count : primeiro > 0);
        Anteriores.Content = Opcoes.RecentesPrimeiro ? "Carregar mais recentes" : "Mensagens anteriores";
        bool temDepois = Opcoes.RecentesPrimeiro ? primeiro > 0 : ultimo < conversa.Cartoes.Count;
        Novas.Visibility = Ver(temDepois || novasAcima);
        Novas.Content = novasAcima ? "Novas mensagens" : Opcoes.RecentesPrimeiro ? "Mensagens anteriores" : "Mensagens mais recentes";
    }

    void MaisHistorico(object sender, RoutedEventArgs e)
    {
        if (conversa == null) return;
        var ancora = cartoes.FirstOrDefault();
        if (Opcoes.RecentesPrimeiro) ultimo = Math.Min(conversa.Cartoes.Count, ultimo + BlocoConversa);
        else primeiro = Math.Max(0, primeiro - BlocoConversa);
        InserirBloco();
        if (ancora != null) Historico.ScrollIntoView(ancora, ScrollIntoViewAlignment.Leading);
    }

    void NovasMensagens(object sender, RoutedEventArgs e)
    {
        if (conversa == null) return;
        if (novasAcima)
        {
            ultimo = conversa.Cartoes.Count;
            primeiro = Math.Max(0, ultimo - BlocoConversa);
            novasAcima = false;
            // O salto troca a janela inteira da conversa. Apresente o novo
            // bloco pronto, sem reciclar uma célula para cada remoção.
            Historico.ItemsSource = null;
            Historico.UpdateLayout();
            if (Rolagem(Historico) is { } visor) visor.VerticalAnchorRatio = Opcoes.RecentesPrimeiro ? 0 : 1;
            InserirBloco();
            if (cartoes.Count > 0) Historico.ScrollIntoView(Opcoes.RecentesPrimeiro ? cartoes[0] : cartoes[^1]);
            return;
        }
        if (Opcoes.RecentesPrimeiro) primeiro = Math.Max(0, primeiro - BlocoConversa);
        else ultimo = Math.Min(conversa.Cartoes.Count, ultimo + BlocoConversa);
        InserirBloco();
    }

    internal void Receber(Resumo mensagem)
    {
        if (!Ativa) return;
        GuardarContexto([mensagem]);
        if (paginaAuxiliar == 0 && pesquisa?.EtiquetaExata is { } etiqueta && mensagem.Chave.ContaId == etiqueta.ContaId)
            ReceberNaEtiqueta(mensagem);
        if (paginaAuxiliar == 0 && pesquisa == null && (navegacao.ListaUnificada || mensagem.Chave.ContaId == ContaId) &&
            (mensagem.Chave.Pasta == navegacao.Pasta || origensDeEnvios.Contains(mensagem.Chave.Pasta)))
        {
            Incorporar(mensagem);
            Reagrupar();
        }
        if (conversa == null || alvo is not { } selecionada || mensagem.Chave.ContaId != selecionada.ContaId ||
            aba?.Individual == true || conversa.Contem(mensagem.Chave)) return;
        var ampliada = Conversas.Agrupar(conversa.Cartoes.SelectMany(c => c.Ocorrencias).Append(mensagem),
            Opcoes.Etiquetas, selecionada, referencias: Opcoes.ReferenciasEtiquetas).Single(c => c.Contem(selecionada));
        if (!ampliada.Contem(mensagem.Chave)) return;
        var rolagem = Rolagem(Historico);
        var acima = rolagem != null && (Opcoes.RecentesPrimeiro ? rolagem.VerticalOffset > 50 :
            rolagem.ScrollableHeight - rolagem.VerticalOffset > 50);
        novasAcima = acima || ultimo < conversa.Cartoes.Count;
        conversa = ampliada;
        Reagrupar();
        if (!novasAcima) ultimo = conversa.Cartoes.Count;
        InserirBloco();
        if (!novasAcima && cartoes.Count > 0)
        {
            if (rolagem != null) rolagem.VerticalAnchorRatio = Opcoes.RecentesPrimeiro ? 0 : 1;
            Historico.ScrollIntoView(Opcoes.RecentesPrimeiro ? cartoes[0] : cartoes[^1]);
        }
    }

    void MontarCartao(object sender, RoutedEventArgs e) => Encaixar((StackPanel)sender);
    void ReusarCartao(FrameworkElement sender, DataContextChangedEventArgs e)
    {
        if (e.NewValue is not CartaoVisual) EsvaziarCelula((StackPanel)sender);
        else if (sender.IsLoaded) Encaixar((StackPanel)sender);
        else sender.MinHeight = AlturaProvisoriaCartao;
    }
    void DesmontarCartao(object sender, RoutedEventArgs e) => EsvaziarCelula((StackPanel)sender);
    void EsvaziarCelula(StackPanel p)
    {
        if (p.Children.FirstOrDefault() is CartaoEmail cartao)
        {
            visiveis.Remove(cartao);
            cartao.Liberar();
            p.MinHeight = AlturaProvisoriaCartao;
            p.Children.Clear();
        }
    }
    void Encaixar(StackPanel p)
    {
        if (!Ativa || p.DataContext is not CartaoVisual item) return;
        // O cartão real, inclusive recolhido, ocupa somente a própria altura.
        p.ClearValue(MinHeightProperty);
        if (p.Children.FirstOrDefault() is CartaoEmail existente)
        {
            if (existente.Visual == item) return;
            existente.Liberar();
            visiveis.Remove(existente);
            p.Children.Clear();
        }
        var controle = new CartaoEmail(this, item, leitura?.Token ?? vida.Token);
        visiveis.Add(controle);
        p.Children.Add(controle);
    }

    internal int ZoomMensagem => navegacao.Zoom;
    internal bool Repetido(Resumo mensagem, AnexoRemoto anexo) => conversa?.Cartoes.Any(c =>
        c.Mensagem.Chave != mensagem.Chave && c.Mensagem.Anexos.Any(a => a.Nome == anexo.Nome && a.Bytes == anexo.Bytes)) == true;

    internal void Expandir(CartaoVisual visual, bool expandida)
    {
        if (aba == null) return;
        aba.DefinirExpansao(visual.Mensagem.Chave, expandida);
        visual.Expandido = expandida;
    }

    internal async Task<CorpoMensagem> LerAsync(Resumo resumo, CancellationToken ct)
    {
        await corpos.WaitAsync(ct);
        try
        {
            using var prazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
            prazo.CancelAfter(TimeSpan.FromSeconds(45));
            var corpo = await Sessao(resumo.Chave).CorpoAsync(resumo.Chave, prazo.Token);
            ct.ThrowIfCancellationRequested();
            // O texto está pronto. Não o retenha (nem ocupe a vaga de outro
            // cartão) enquanto o servidor confirma a marca de leitura.
            if (!resumo.Lida && alvo == resumo.Chave && leitura != null)
                _ = ConfirmarLeituraAsync(resumo.Chave, leitura.Token);
            return corpo;
        }
        finally { corpos.Release(); }
    }

    async Task ConfirmarLeituraAsync(Chave chave, CancellationToken ct)
    {
        try
        {
            await gravacoes.WaitAsync(ct);
            try
            {
                var atual = conversa?.Cartoes.SelectMany(c => c.Ocorrencias).FirstOrDefault(r => r.Chave == chave);
                if (ct.IsCancellationRequested || alvo != chave || atual == null || atual.Lida) return;
                var lida = await Sessao(chave).AlterarAsync(chave, new(Lida: true, SeModSeq: atual.ModSeq), ct);
                if (!ct.IsCancellationRequested) AtualizarResumo(lida);
            }
            finally { gravacoes.Release(); }
        }
        catch (Exception) when (ct.IsCancellationRequested) { }
        catch (Exception) { Informar("Não foi possível confirmar a leitura no servidor."); }
    }

    void AtualizarResumo(Resumo m)
    {
        if (!Ativa) return;
        AgendarContagem(m.Chave.ContaId);
        if (resumos.Any(r => r.Chave == m.Chave)) Incorporar(m);
        GuardarContexto([m]);
        if (conversa?.Contem(m.Chave) == true && alvo is { } c)
        {
            var todos = conversa.Cartoes.SelectMany(a => a.Ocorrencias).Select(r => r.Chave == m.Chave ? m : r);
            conversa = Conversas.Agrupar(todos, Opcoes.Etiquetas, c, referencias: Opcoes.ReferenciasEtiquetas).FirstOrDefault(a => a.Contem(c));
            InserirBloco();
        }
        AtualizarListaDaLeitura();
    }

    void RespostaLiberada(Chave chave)
    {
        if (Ativa && alvo == chave && !carregando &&
            conversa?.Cartoes.SelectMany(c => c.Ocorrencias).FirstOrDefault(m => m.Chave == chave) is { } m)
            MostrarResposta(m);
    }

    internal EdicaoMensagemEmail? EdicaoDaMensagem(Resumo m) =>
        LinhaMensagemEmail.ClassificarEdicao(m, Funcao(m.Chave));

    void MostrarResposta(Resumo m)
    {
        RodapeResposta.Children.Clear();
        AtalhoResposta.Children.Clear();
        var destinatario = string.IsNullOrWhiteSpace(m.ResponderPara) ? m.De : m.ResponderPara;
        var resposta = EdicaoDaMensagem(m) is { } edicao ?
            Botao(edicao.Rodape, Glifos.Editar, () => EditarAsync(m, edicao)) :
            Botao("Responder a " + LinhaMensagemEmail.Nome(destinatario) + "…", Glifos.Responder, () => RespostaRapidaAsync(m));
        resposta.HorizontalAlignment = HorizontalAlignment.Stretch;
        resposta.Style = (Style)Resources["RespostaEmail"];
        resposta.Margin = new(2, 0, 2, 2);
        resposta.Padding = MotorInterface.RecuoAcaoConversa;
        AutomationProperties.SetAutomationId(resposta, "EmailRespostaRapida");
        AtalhoResposta.Children.Add(resposta);
    }

    CancellationTokenSource? preparandoResposta;

    internal Task RespostaRapidaAsync(Resumo m) => RespostaRapidaAsync(m, false);
    async Task RespostaRapidaAsync(Resumo m, bool todos)
    {
        // Ao responder pela lista, uma navegação posterior tem precedência,
        // mesmo que outra aba contenha uma cópia desta mesma mensagem.
        if (conversa?.Contem(m.Chave) != true && !await PrepararAsync(() => AbrirResumoAsync(m))) return;
        if (conversa?.Contem(m.Chave) != true || leitura is not { } origem) return;
        if (preparandoResposta is { IsCancellationRequested: false })
        {
            Informar("A resposta ainda está sendo preparada. Aguarde ou cancele a abertura.");
            return;
        }
        using var pedido = CancellationTokenSource.CreateLinkedTokenSource(origem.Token);
        preparandoResposta = pedido;
        Indicador();
        var ct = pedido.Token;
        FrameworkElement painel;
        try
        {
            // Uma única validação no servidor para o cartão escolhido. O editor
            // retoma o rascunho antes de pedir o original com seus anexos.
            var atual = await ConferirAsync(m, ct);
            ct.ThrowIfCancellationRequested();
            painel = await compositor.RetomarEmLinhaAsync(atual.Chave, todos, ct) ??
                await compositor.EmLinhaAsync(atual.Chave.ContaId, atual.Chave,
                    await central.AbrirOriginalAsync(atual.Chave, ct), todos, ct);
        }
        catch (Exception) when (ct.IsCancellationRequested) { return; }
        finally
        {
            if (preparandoResposta == pedido)
            {
                preparandoResposta = null;
                if (Ativa) Indicador();
            }
        }
        if (ct.IsCancellationRequested || leitura != origem || conversa?.Contem(m.Chave) != true)
        {
            // Outro pedido pode ter retomado o mesmo rascunho enquanto este
            // era cancelado. Nesse caso o painel já pertence à nova leitura.
            if (!RodapeResposta.Children.Contains(painel) && preparandoResposta == null)
                await compositor.RecolherEmLinhaAsync(painel);
            return;
        }
        AtalhoResposta.Children.Clear();
        compositor.LimitarResposta(AlturaResposta);
        if (!RodapeResposta.Children.Contains(painel))
        {
            RodapeResposta.Children.Clear();
            RodapeResposta.Children.Add(painel);
        }
        alvo = m.Chave;
        faixa();
        Historico.UpdateLayout();
        if (Rolagem(Historico) is { } visor)
            visor.ChangeView(null, visor.ScrollableHeight, null, true);
        if (painel is Border { Child: Correio.Composicao.PainelDeEscrita editor }) editor.Focar();
        else if (painel is Button continuar) continuar.Focus(FocusState.Programmatic);
    }

    async Task<MimeKit.MimeMessage> OriginalAsync(Resumo m, CancellationToken ct)
    {
        await ConferirAsync(m, ct);
        return await central.AbrirOriginalAsync(m.Chave, ct);
    }

    Task ResponderAsync(Resumo m, bool todos = false, bool encaminhar = false) => encaminhar
        ? TrabalharAsync(async ct => await compositor.ResponderAsync(m.Chave.ContaId, m.Chave,
            await OriginalAsync(m, ct), todos, encaminhar, ct))
        : RespostaRapidaAsync(m, todos);

    Task EditarAsync(Resumo m, EdicaoMensagemEmail edicao) => TrabalharAsync(async ct =>
    {
        var atual = await ConferirAsync(m, ct);
        if (EdicaoDaMensagem(atual) != edicao)
            throw new InvalidOperationException("A situação da mensagem mudou. Atualize a pasta antes de editar.");
        var original = await central.AbrirOriginalAsync(atual.Chave, ct);
        if (edicao == EdicaoMensagemEmail.Modelo)
            await compositor.UsarModeloAsync(m.Chave.ContaId, original, ct);
        else await compositor.EditarAsync(m.Chave.ContaId, m.Chave, original, ct);
    });
}
