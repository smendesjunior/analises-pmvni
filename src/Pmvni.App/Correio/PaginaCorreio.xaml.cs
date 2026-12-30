using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;
using System.Collections.ObjectModel;
using Pmvni.App.Correio.Composicao;

namespace Pmvni.App;

public sealed partial class PaginaCorreio : UserControl
{
    Window janela = null!;
    CentralCorreio central = null!;
    Compositor compositor = null!;
    NavegacaoEmail navegacao = null!;
    PerguntasDaJanela dialogos = null!;
    string raiz = "";
    Func<string, IReadOnlyList<ArquivoRecebido>?, CancellationToken, Task> processo = null!;
    Action faixa = null!, buscar = null!;
    readonly CancellationTokenSource vida = new();
    CancellationTokenSource? transicao, operacao;
    readonly Dictionary<string, IReadOnlyList<PastaRemota>> pastas = [];
    readonly Dictionary<string, AvisoCaixa> estados = [];
    readonly List<Resumo> resumos = [];
    readonly Dictionary<(string Conta, string Pasta), CursorDaLista> cursores = [];
    readonly Dictionary<(string Conta, string Pasta), uint> validades = [];
    readonly List<LinhaMensagemEmail> linhas = [];
    readonly ObservableCollection<CartaoVisual> cartoes = [];
    AbaEmail? aba, abaEmAbertura;
    Pesquisa? pesquisa;
    Conversa? conversa;
    Chave? alvo;
    bool atualizandoLista, exibirPastas, carregando, ativada;
    int paginaAuxiliar;
    string situacao = "";
    internal TextBox CampoPesquisa { get; set; } = null!;
    internal string ContextoDaConta
    {
        get
        {
            if (Opcoes.Contas.Length == 0) return "";
            if (aba?.Chave != null)
                return Opcoes.Contas.FirstOrDefault(c => c.Id == ContaDaAba)?.Endereco ?? "Conta indisponível";
            if (aba is { Tipo: TipoAbaEmail.Pesquisa, Alcance: AlcancePesquisa.Todas }) return ResumoTopo;
            return paginaAuxiliar == 0 && navegacao.ListaUnificada && Opcoes.Contas.Count(c => central.Ativa(c.Id)) > 1
                ? "Todas as contas ativas" : ContaAtual?.Endereco ?? ResumoTopo;
        }
    }
    internal string Categoria { get; private set; } = "";
    internal string Titulo { get; private set; } = "E-mail";
    internal string ResumoTopo { get; private set; } = "Mensagens e conversas";
    internal int TotalHistorico => conversa?.Cartoes.Count ?? 0;
    Preferencias Opcoes => central.Opcoes;
    string ContaId => navegacao.ContaId;
    string ContaDaAba => navegacao.ContaDaAba(aba);
    Conta? ContaAtual => Opcoes.Contas.FirstOrDefault(c => c.Id == ContaId);
    ICorreioRemoto Sessao(Chave chave) => central.Sessao(chave.ContaId);
    bool Ativa => ativada && !vida.IsCancellationRequested;
    IReadOnlyList<PastaRemota> PastasDe(string id) => pastas.GetValueOrDefault(id) ?? [];
    static Visibility Ver(bool exibir) => exibir ? Visibility.Visible : Visibility.Collapsed;
    public PaginaCorreio()
    {
        InitializeComponent();
        void ExibirSituacao(DependencyObject _, DependencyProperty __) =>
            BarraSituacao.Visibility = Ver(Cancelar.Visibility == Visibility.Visible || !string.IsNullOrWhiteSpace(Situacao.Text));
        Situacao.RegisterPropertyChangedCallback(TextBlock.TextProperty, ExibirSituacao);
        Cancelar.RegisterPropertyChangedCallback(VisibilityProperty, ExibirSituacao);
        EstilizarAbaUI(Entrada);
        Abas.SelectionChanged += (_,_) => {
            foreach (var abaVisual in Abas.TabItems.OfType<TabViewItem>()) PintarAbaUI(abaVisual);
        };
        Lista.Loaded += IniciarPrevias;
        Lista.Loaded += ObservarFimDaLista;
        Lista.SizeChanged += DimensionarPrevias;
        Abas.TabCloseRequested += (_, e) => { if (e.Tab.Tag is AbaEmail a) Fazer(() => FecharAbaAsync(a)); };
        Abas.SelectionChanged += (_, _) =>
        {
            if (!Ativa || montandoAbas || Abas.SelectedItem is not TabViewItem item) return;
            // A seleção visual muda antes de chegar o resumo da mensagem ou do anexo.
            var destino = abaEmAbertura ?? aba;
            if (item.Tag is AbaEmail a && !ReferenceEquals(destino, a)) Fazer(() => SelecionarAbaAsync(a));
            else if (item == Entrada && destino != null) Fazer(SelecionarListaAsync);
        };
        Divisor(DivPastas);
    }

    internal void Configurar(Window principal, CentralCorreio servico, Compositor escrever, NavegacaoEmail estado,
        PerguntasDaJanela perguntas, string diretorio,
        Func<string, IReadOnlyList<ArquivoRecebido>?, CancellationToken, Task> vincular, Action atualizar, Action pesquisar)
    {
        (janela, central, compositor, navegacao, dialogos, raiz) = (principal, servico, escrever, estado, perguntas, diretorio);
        (processo, faixa, buscar) = (vincular, atualizar, pesquisar);
        ativada = true;
        compositor.RespostaLiberada += RespostaLiberada;
        _ = AcompanharCatalogosAsync(vida.Token);
    }

    internal async Task EntrarAsync(bool preferencias)
    {
        somenteAjustes = preferencias;
        Navegacao.Visibility = Ver(!preferencias);
        AtualizarConta();
        MontarAbas();
        if (preferencias)
        {
            await AreaAsync(5);
            return;
        }
        await EntradaAsync();
    }

    void AtualizarConta()
    {
        if (ContaAtual == null || !central.Ativa(ContaId))
            navegacao.ContaId = (Opcoes.Contas.FirstOrDefault(c => central.Ativa(c.Id)) ?? Opcoes.Contas.FirstOrDefault())?.Id ?? "";
    }

    internal void Descarregar()
    {
        if (!Ativa) return;
        Memorizar();
        compositor.RespostaLiberada -= RespostaLiberada;
        vida.Cancel();
        SoltarMovimento();
        PararAcompanhamento();
        SoltarPaginacao();
        SoltarPrevias();
        cacheMiniaturas.Clear();
        contextoMensagens.Clear();
        EncerrarRevisao();
        transicao?.Cancel();
        operacao?.Cancel();
        LiberarVisor();
        if (RodapeResposta.Children.Count > 0) _ = RecolherComSegurancaAsync();
        LimparLeitura();
        Auxiliar.Children.Clear();
        Lista.ItemsSource = null;
        Historico.ItemsSource = null;
        Pastas.ItemsSource = null;
        fonteMensagens = null;
        gruposMensagens.Clear();
        linhas.Clear();
        resumos.Clear();
        // O TabView é descartado com a página. Esvaziar sua coleção durante
        // o descarregamento reagenda foco e seleção para itens já removidos.
        Entrada.Tapped -= ToqueEntrada;
    }

    async Task RecolherComSegurancaAsync()
    {
        if (RodapeResposta.Children.Count == 0) return;
        var exibido = RodapeResposta.Children[0];
        try { await compositor.RecolherEmLinhaAsync(exibido); }
        catch { if (Ativa) Informar("Confira o rascunho na lista de pendências."); }
        finally
        {
            if (RodapeResposta.Children.Count > 0 && ReferenceEquals(RodapeResposta.Children[0], exibido))
                RodapeResposta.Children.RemoveAt(0);
        }
    }

    void Memorizar()
    {
        if (aba is { Tipo: TipoAbaEmail.Mensagem } && alvo != null)
        {
            aba.Deslocamento = Rolagem(Historico)?.VerticalOffset ?? 0;
            aba.Ancora = alvo;
        }
        if (Paineis.Visibility != Visibility.Visible || PainelLista.Visibility != Visibility.Visible) return;
        // A consulta ocupa toda a lista. A coluna estreita do leitor usa alturas diferentes
        // e não deve substituir a posição que o usuário deixou nos resultados.
        if (aba?.Origem?.Tipo == TipoAbaEmail.Pesquisa) return;
        if (Rolagem(Lista) is { } rolagem) navegacao.Posicoes[EnderecoLista] = rolagem.VerticalOffset;
        MemorizarLista();
    }

    string EnderecoLista
    {
        get
        {
            var origem = aba?.Tipo == TipoAbaEmail.Pesquisa ? aba : aba?.Origem;
            return $"{ContaId}\n{navegacao.Pasta}\n{navegacao.ListaUnificada}\n{origem?.Alcance}\n{origem?.MeusProcessos}\n{origem?.EtiquetaExata?.Chave}\n{origem?.Termo}";
        }
    }

    async Task<bool> PrepararAsync(Func<Task> preparar)
    {
        if (!Ativa) return false;
        var tarefa = preparar();
        var iniciada = transicao;
        await tarefa;
        return Ativa && iniciada is { IsCancellationRequested: false } && iniciada == transicao;
    }

    async Task NavegarAsync(Func<CancellationToken, Task> carregar, bool manterLeitura = false, AbaEmail? destino = null)
    {
        if (!Ativa) return;
        Memorizar();
        SuspenderPrevias();
        EncerrarRevisao();
        // CancelAsync invalida o token imediatamente e deixa os callbacks de
        // interrupção do IMAP fora da thread que recebeu o clique.
        if (transicao != null) _ = EncerrarTransicaoAsync(transicao);
        var nova = CancellationTokenSource.CreateLinkedTokenSource(vida.Token);
        transicao = nova;
        abaEmAbertura = destino;
        var ct = nova.Token;
        Aviso.IsOpen = false;
        carregando = true;
        Indicador();
        try
        {
            if (!manterLeitura)
            {
                LiberarVisor();
                if (RodapeResposta.Children.Count > 0) await RecolherComSegurancaAsync();
                ct.ThrowIfCancellationRequested();
                LimparLeitura();
                Auxiliar.Children.Clear();
                paginaAuxiliar = 0;
                Categoria = "";
                exibirPastas = false;
                Auxiliar.Visibility = Visibility.Collapsed;
                Paineis.Visibility = Visibility.Visible;
            }
            await carregar(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            Falha(e);
            if (linhas.Count == 0) ListaVazia.Text = situacaoEtiqueta ?? "Não foi possível abrir esta pasta. Confira a conexão e use Atualizar.";
        }
        catch (Exception) when (ct.IsCancellationRequested) { }
        finally
        {
            if (Ativa && transicao == nova)
            {
                abaEmAbertura = null;
                carregando = false;
                Indicador();
                Dispor();
                PrepararPaginacao();
                AgendarRevisao();
                AgendarPrevias();
                if (ListaDeEnviados && PainelLista.Visibility == Visibility.Visible && aba == null)
                    _ = CompletarEtiquetasDosEnviosAsync(ContaId, ct);
                faixa();
            }
        }
    }

    static async Task EncerrarTransicaoAsync(CancellationTokenSource anterior)
    {
        using (anterior) await anterior.CancelAsync().ConfigureAwait(false);
    }

    async Task TrabalharAsync(Func<CancellationToken, Task> acao)
    {
        if (!Ativa) return;
        if (operacao != null) { Informar("Aguarde a operação em andamento."); return; }
        using var fonte = CancellationTokenSource.CreateLinkedTokenSource(vida.Token);
        operacao = fonte;
        Indicador();
        faixa();
        try { await acao(fonte.Token); }
        catch (OperationCanceledException) when (fonte.IsCancellationRequested) { Informar("Operação interrompida. Confira as alterações confirmadas."); }
        catch (Exception e) { Falha(e); }
        finally
        {
            operacao = null;
            if (Ativa) { Indicador(); AgendarRevisao(); AgendarPrevias(); faixa(); }
        }
    }

    void Indicador()
    {
        Prioridades.IsEnabled = !carregando;
        Mais.IsEnabled = !carregando;
        Progresso.IsIndeterminate = carregando || operacao != null || preparandoResposta != null;
        Progresso.Visibility = Cancelar.Visibility = Ver(Progresso.IsIndeterminate);
        Situacao.Text = carregando ? "Carregando…" : operacao != null ? "Processando…" :
            preparandoResposta != null ? "Preparando resposta…" : situacao;
    }

    void CancelarOperacao(object sender, RoutedEventArgs e) => CancelarEmAndamento();

    internal void CancelarEmAndamento()
    {
        if (operacao != null) operacao.Cancel();
        else if (carregando)
        {
            retomarPesquisa = false;
            transicao?.Cancel();
        }
        else preparandoResposta?.Cancel();
    }

    internal void Informar(string mensagem, InfoBarSeverity gravidade = InfoBarSeverity.Informational)
    {
        if (!Ativa) return;
        Aviso.Message = mensagem;
        Aviso.Severity = gravidade;
        if (mensagem.Length > 0) Aviso.AbrirAviso();
        else Aviso.IsOpen = false;
    }

    void Falha(Exception e)
    {
        if (!Ativa || e is OperationCanceledException) return;
        if (Autoteste.Ativo) throw new InvalidOperationException("Falha durante o ensaio do e-mail.", e);
        var mensagem = e switch
        {
            MailKit.Security.AuthenticationException => "Autenticação recusada. Confira a conta e a forma de acesso.",
            MailKit.Security.SslHandshakeException => "Não foi possível validar a conexão segura. Confira o servidor e o certificado.",
            MailKit.MessageNotFoundException or MailKit.FolderNotFoundException => "O item foi movido ou removido no servidor. Atualize a pasta.",
            UnauthorizedAccessException => "Acesso negado. Confira as permissões do servidor e da pasta.",
            MailKit.ServiceNotConnectedException or IOException or System.Net.Sockets.SocketException or TimeoutException =>
                "Conexão ou arquivo indisponível. Confira a rede e tente novamente.",
            Pmvni.Correio.Composicao.AvisoComposicao => e.Message,
            InvalidOperationException or NotSupportedException or FormatException or ArgumentException
                when e.GetType().Namespace?.StartsWith("System", StringComparison.Ordinal) == true => e.Message,
            _ => "Não foi possível concluir a ação. Confira os ajustes e atualize a pasta."
        };
        Informar(mensagem, InfoBarSeverity.Warning);
    }

    internal void EstadoDaCaixa(EstadoCaixa estado)
    {
        if (!Ativa) return;
        var anterior = estados.GetValueOrDefault(estado.ContaId);
        var alterouConexao = (anterior?.Online != false) != estado.Aviso.Online;
        estados[estado.ContaId] = estado.Aviso;
        if (anterior != estado.Aviso) AgendarContagem(estado.ContaId);
        if (anterior?.Online == false && estado.Aviso.Online && consultadas.TryGetValue(estado.ContaId, out var consulta))
            _ = ConsultarCatalogoAsync(estado.ContaId, consulta);
        AtualizarTotais();
        if (alterouConexao && pastas.Count > 0) MontarPastas();
        else if (Pastas.ItemsSource is IEnumerable<LinhaPastaEmail> itens)
        {
            // Mudar somente o número mantém a seleção, a rolagem e o foco.
            foreach (var linha in itens)
            {
                if (linha.Unificada) linha.AtualizarContagem(estado.TotalNaoLidas);
                else if (linha.ContaId == estado.ContaId && linha.Pasta?.Funcao == FuncaoPasta.Entrada)
                    linha.AtualizarContagem(estado.Aviso.Online ? estado.Aviso.NaoLidas : null);
            }
        }
        if (estado.ContaId == ContaId && !estado.Aviso.Online)
            Informar("Sem conexão com esta conta. O Editor tentará novamente.", InfoBarSeverity.Warning);
        if (estado.Aviso.Online && estado.Aviso.UidValidity != 0 &&
            (navegacao.Pasta == "INBOX" && validades.TryGetValue((estado.ContaId, "INBOX"), out var validade) && estado.Aviso.UidValidity != validade ||
             anterior is { UidValidity: > 0 } && anterior.UidValidity != estado.Aviso.UidValidity))
        {
            Invalidar(estado.ContaId, "INBOX");
            Informar("O servidor recriou a Entrada. Atualize a pasta antes de continuar.", InfoBarSeverity.Warning);
        }
        else if (estado.Aviso.Online && (anterior is { Online: false } || estado.Aviso.RevisaoRemota != (anterior?.RevisaoRemota ?? 0)))
            AgendarRevisao(estado.ContaId);
    }

    void Invalidar(string id, string pasta)
    {
        bool MesmaPasta(Chave chave) => chave.ContaId == id && chave.Pasta == pasta;
        validades.Remove((id, pasta));
        cursores.Remove((id, pasta));
        proximasPesquisas = proximasPesquisas.Where(p => p.ContaId != id || p.Pasta != pasta).ToArray();
        Mais.Visibility = Ver(cursores.Count > 0 || proximasPesquisas.Count > 0);
        var antigas = resumos.Concat(contextoMensagens.Values)
            .Concat(conversa?.Cartoes.SelectMany(c => c.Ocorrencias) ?? [])
            .Select(m => m.Chave).Concat(navegacao.Abas.Select(a => a.Chave).OfType<Chave>())
            .Where(MesmaPasta).Distinct().ToArray();
        if (antigas.Length > 0)
            Fazer(() => ExibirResultadoAsync(new([], [], antigas, [], false, null), sincronizando: true));
    }

    static ScrollViewer? Rolagem(DependencyObject origem)
    {
        if (origem is ScrollViewer leitor) return leitor;
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(origem); i < n; i++)
            if (Rolagem(VisualTreeHelper.GetChild(origem, i)) is { } encontrado) return encontrado;
        return null;
    }

    internal void RolarLista(bool fim)
    {
        if (linhas.Count > 0) Lista.ScrollIntoView(fim ? linhas[^1] : linhas[0]);
    }

    internal async Task<Resumo> LocalizarNaEntradaAsync(uint uid)
    {
        var sessao = central.Sessao(ContaId);
        var validade = validades.TryGetValue((ContaId, "INBOX"), out var v) ? v :
            (await sessao.PaginaAsync("INBOX", null, 1, vida.Token)).UidValidity;
        return await sessao.ResumoAsync(new(ContaId, "INBOX", validade, uid), vida.Token);
    }
}
