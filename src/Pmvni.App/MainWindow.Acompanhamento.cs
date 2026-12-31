using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Pmvni.Acompanhamento;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;
using Windows.UI;
using Rect = Windows.Foundation.Rect;
using LinhaAc = Pmvni.Acompanhamento.LinhaProcesso;
using Coluna = Pmvni.Acompanhamento.Coluna;
using Celula = Pmvni.Acompanhamento.Celula;

namespace Pmvni.App;

/// <summary>Módulo Acompanhamento de processos (2026-11-17): a planilha padrão (Ajustes › Pastas e fontes de dados) é lida fora da thread da janela e
/// mostrada com todas as colunas, as listas e as cores da formatação condicional dela; o cabeçalho tem o resumo por status (clicar filtra)
/// e o gráfico de barras do andamento. Tudo o que muda aqui (novo, edição, status, exclusão, local e autor detectados) é gravado na
/// planilha, mexendo só nas células alteradas, com uma cópia de segurança antes. Mudou no Excel: a página relê sozinha.</summary>
public sealed partial class MainWindow
{
    PaginaAcompanhamento Ac => PaginaDeAcompanhamento;
    PlanilhaLida? planilha;
    LinhaAc? LinhaEscolhida => acompanhamentoCriado?.Lista.SelectedItem as LinhaAc;
    readonly Dictionary<SelectorItem, LinhaDaTabela> linhasMontadas = [];
    LinhaAc? linhaEmEdicao;
    ChaveColuna? ordemChave = ChaveColuna.Processo;
    int ordemIndice = -1;
    bool ordemDecrescente;
    readonly HashSet<string> filtroStatus = new(StringComparer.Ordinal);
    readonly HashSet<string> filtroPrioridade = new(StringComparer.Ordinal);
    readonly HashSet<string> filtroAprovacao = new(StringComparer.Ordinal);
    readonly HashSet<string> filtroProfissional = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<(ChaveColuna Campo, string Fonte)>> detectados = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<(string Planilha, string Aba, string Raiz)> planilhasJaDetectadas = [];
    readonly CancellationTokenSource vidaAcompanhamento = new();
    FileSystemWatcher? vigiaPlanilha;
    DateTime gravouPlanilhaEm;
    bool gravandoPlanilha;
    DispatcherTimer? releituraPlanilha;
    List<LinhaAc> processosNaTela = [];
    bool preenchendoAba;
    Microsoft.UI.Dispatching.DispatcherQueueTimer esperaBusca = null!;
    /// <summary>O texto vem da caixa da barra de título (digitação): a tabela espera <see cref="esperaBusca"/>.</summary>
    bool adiarBusca;
    string? ultimaBuscaAplicada;
    /// <summary>O texto normalizado de todas as colunas de cada linha, para a busca (feito uma vez por leitura da planilha e por dia, por
    /// causa dos "dias sem atualização").</summary>
    readonly Dictionary<LinhaAc, string> textoDeBusca = new(ReferenceEqualityComparer.Instance);
    PlanilhaLida? textoDeBuscaDe;
    DateTime textoDeBuscaEm;

    /// <summary>A caixa da barra de título escreve o termo na busca da tabela, que espera a digitação assentar.</summary>
    internal void DigitarNaBuscaDoAcompanhamento(string termo)
    {
        adiarBusca = true;
        try { Ac.CaixaBusca.Text = termo; }
        finally { adiarBusca = false; }
    }

    string TextoDeBusca(PlanilhaLida p, LinhaAc l)
    {
        if (!ReferenceEquals(textoDeBuscaDe, p) || textoDeBuscaEm != DateTime.Today)
        {
            textoDeBusca.Clear();
            textoDeBuscaDe = p;
            textoDeBuscaEm = DateTime.Today;
        }
        if (!textoDeBusca.TryGetValue(l, out var t))
            // O separador não aparece num termo normalizado: um termo não casa "atravessando" duas colunas.
            textoDeBusca[l] = t = string.Join('\u0001', p.Colunas.Select(c => Planilha.Normal(p.TextoDe(l, c))));
        return t;
    }

    static string PastaCopiasPlanilha => Path.Combine(PastaDados.Raiz, "acompanhamento", "copias");

    /// <summary>A largura da coluna: a que o usuário arrastou (lembrada nos Ajustes) ou a padrão.</summary>
    double Largura(Coluna c) => ajustes.AcompanhamentoLarguras.TryGetValue(ChaveColunaAjustes(c), out var w) ? w : LarguraPadrao(c);

    /// <summary>Como a coluna é lembrada nos Ajustes: pelo título normalizado (o mesmo em qualquer aba ou cópia da planilha).</summary>
    static string ChaveColunaAjustes(Coluna c) => Planilha.Normal(c.Titulo);

    /// <summary>Colunas de etiqueta (status, aprovação, prioridade, dias, listas com cores): conteúdo e título centralizados.</summary>
    static bool Centralizada(Coluna c) => c.Chave is ChaveColuna.Numero or ChaveColuna.Processo or ChaveColuna.Status or ChaveColuna.Aprovacao or ChaveColuna.Prioridade or ChaveColuna.DiasSemAtualizacao
        || (c.Chave == ChaveColuna.Outra && c.Tipo == TipoColuna.Lista);

    static double LarguraPadrao(Coluna c) => c.Chave switch
    {
        ChaveColuna.Numero => 56,
        ChaveColuna.DataInicial or ChaveColuna.Recebido or ChaveColuna.Atualizacao => 112,
        ChaveColuna.Prioridade => 100,
        ChaveColuna.Processo => 156,
        ChaveColuna.Requerente => 250,
        ChaveColuna.Local => 240,
        ChaveColuna.Status => 196,
        ChaveColuna.Aprovacao => 150,
        ChaveColuna.Profissional => 170,
        ChaveColuna.Inscricao => 150,
        ChaveColuna.DiasSemAtualizacao => 160,
        ChaveColuna.Observacao => 340,
        _ => 110,
    };

    void IniciarPaginaAcompanhamento()
    {
        Ac.Unloaded += (_, _) => EncerrarArraste();
        Ac.BotaoEscolherVazio.Click += async (_, _) => await ImportarPlanilhaAsync();
        Ac.BotaoAjustesVazio.Click += async (_, _) => await ConfigurarPlanilhaAsync();
        Ac.MenuExportarCsv.Click += async (_, _) => await ExportarCsvAsync();
        Ac.MenuCopiarLista.Click += (_, _) =>
        {
            if (AreaTransferencia.Copiar(TextoDaLista('\t')))
                MostrarAvisoAcompanhamento(InfoBarSeverity.Success, "Lista copiada", "Cole no Excel ou no e-mail.");
            else MostrarAvisoAcompanhamento(InfoBarSeverity.Warning, "A lista não foi copiada", "A área de transferência está ocupada. Tente novamente.");
        };
        // 2026-11-28 (auditoria APP-14): cada letra digitada recriava a lista inteira. Digitando (nesta caixa ou na da barra de título,
        // que escreve aqui com adiarBusca), a tabela espera a digitação assentar; o texto posto por código (pesquisa geral, limpar
        // filtros) filtra na hora, porque quem o pôs procura a linha logo em seguida.
        esperaBusca = DispatcherQueue.CreateTimer();
        esperaBusca.Interval = TimeSpan.FromMilliseconds(250);
        esperaBusca.IsRepeating = false;
        esperaBusca.Tick += (_, _) => { esperaBusca.Stop(); PreencherLista(); };
        Ac.CaixaBusca.TextChanged += (_, _) =>
        {
            esperaBusca.Stop();
            // TextChanged também pode chegar depois de LimparFiltros já ter refeito a
            // lista e selecionado uma linha. Não desfaça a rolagem com outra troca da fonte.
            if (Ac.CaixaBusca.Text == ultimaBuscaAplicada) return;
            if (adiarBusca || Ac.CaixaBusca.FocusState != FocusState.Unfocused) esperaBusca.Start();
            else PreencherLista();
        };
        // A busca, a releitura e as setas apenas selecionam. ItemClick também chega ao clicar de novo na mesma linha.
        Ac.Lista.SelectionChanged += (_, _) => AtualizarComandosDoAcompanhamento();
        Ac.Lista.ItemClick += async (_, e) =>
        {
            if (e.ClickedItem is LinhaAc l) await EditarLinhaDoAcompanhamentoAsync(l);
        };
        Ac.ActualThemeChanged += (_, _) => { if (planilha is not null) MostrarPlanilha(); };
        // O resumo lembra se ficou aberto ou recolhido (Ajustes); clicar é escolha do usuário e desliga o recolhimento automático.
        Ac.BotaoResumo.IsChecked = ajustes.AcompanhamentoResumo;
        Ac.BotaoResumo.Click += (_, _) =>
        {
            ajustes.AcompanhamentoResumo = Ac.BotaoResumo.IsChecked == true;
            resumoAbertoEmTelaBaixa = ajustes.AcompanhamentoResumo && TelaBaixaAcompanhamento;
            SalvarAjustes();
            AjustarResumo();
        };
        Ac.SizeChanged += (_, _) => AjustarResumo();
        Ac.BotaoLimparFiltros.Click += (_, _) => LimparFiltrosAcompanhamento();
        // Teclado (auditoria de acessibilidade): Enter edita, Delete exclui e a tecla Menu/Shift+F10 abre o menu do processo escolhido.
        Ac.Lista.KeyDown += async (_, e) =>
        {
            if (e.Handled || e.OriginalSource is ButtonBase || LinhaEscolhida is not { } l) return;
            if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; await EditarLinhaDoAcompanhamentoAsync(l); }
            else if (e.Key == Windows.System.VirtualKey.Delete) { e.Handled = true; await ExcluirProcessoAsync(l); }
        };
        Ac.Lista.ContextRequested += (_, e) =>
        {
            if (LinhaEscolhida is not { } l || e.Handled) return;
            var m = PartesDoMotor.CriarMenu();
            MontarMenuDoProcesso(m, l);
            var alvo = Ac.Lista.ContainerFromItem(Ac.Lista.SelectedItem) as FrameworkElement ?? Ac.Lista;
            m.ShowAt(alvo);
            e.Handled = true;
        };
        Ac.Lista.ContainerContentChanging += (_, e) =>
            PrepararLinhaDaTabela(e.ItemContainer, e.InRecycleQueue ? null : e.Item as LinhaAc);
        Ac.RolagemTabela.ViewChanged += (_, _) => FixarColunas(soSeMudou: true);
        Ac.CaixaAba.SelectionChanged += async (_, _) =>
        {
            if (preenchendoAba || Ac.CaixaAba.SelectedItem is not string aba || aba == ajustes.PlanilhaAba && planilha is { AbaPedidaAusente: false }) return;
            if (HaGravacoesDaPlanilha)
            {
                MostrarAvisoAcompanhamento(InfoBarSeverity.Warning, "Há alterações ainda não gravadas", "Feche a planilha no Excel para o app gravar as alterações pendentes e depois troque de aba.");
                MostrarPlanilha();
                return;
            }
            var anterior = ajustes.PlanilhaAba;
            ajustes.PlanilhaAba = aba;
            if (!SalvarAjustes())
            {
                ajustes.PlanilhaAba = anterior;
                MostrarPlanilha();
                MostrarAvisoAcompanhamento(InfoBarSeverity.Warning, "A aba não foi trocada",
                    "Confira a seleção nas outras janelas e o acesso à pasta de ajustes. Reabra o Editor se outra janela mudou a planilha.");
                return;
            }
            LimparContextoDaPlanilha();
            LimparFiltros();
            await CarregarPlanilhaAsync();
        };
        MostrarPendentes();
    }

    void IniciarAcompanhamento()
    {
        manipuladores[ComandosApp.AcompanhamentoNovo] = NovoProcessoNaPlanilhaAsync;
        // Sem processo escolhido, Editar não faz nada (EditarProcessoAsync(null) é o "Novo processo").
        manipuladores[ComandosApp.AcompanhamentoEditar] = () => LinhaEscolhida is { } l ? EditarLinhaDoAcompanhamentoAsync(l) : Task.CompletedTask;
        manipuladores[ComandosApp.AcompanhamentoExcluir] = () => ExcluirProcessoAsync(LinhaEscolhida);
        manipuladores[ComandosApp.AcompanhamentoRecarregar] = () => CarregarPlanilhaAsync();
        manipuladores[ComandosApp.AcompanhamentoAbrirExcel] = () => { AbrirPlanilhaNoExcel(); return Task.CompletedTask; };
        manipuladores[ComandosApp.AcompanhamentoImportar] = ImportarPlanilhaAsync;
        manipuladores[ComandosApp.AcompanhamentoDetectar] = () => DetectarLocalEAutorAsync(manual: true);
        manipuladores[ComandosApp.AcompanhamentoConfigurar] = ConfigurarPlanilhaAsync;

        CarregarPendentes();
    }

    void IniciarAcompanhamentoNosAjustes()
    {
        var a = PaginaDeAjustes;
        a.BotaoEscolherPlanilha.Click += async (_, _) => await EscolherPlanilhaAsync(depoisAbrir: false);
        a.BotaoVerificarPlanilha.Click += async (_, _) => await VerificarPlanilhaAsync();
        a.BotaoAbrirPlanilha.Click += (_, _) => AbrirPlanilhaNoExcel();
        AtualizarAjustesPlanilha();
    }

    // Enter também pode gerar ItemClick. A janela em curso absorve a segunda ativação, inclusive no duplo clique.
    async Task EditarLinhaDoAcompanhamentoAsync(LinhaAc linha)
    {
        if (linhaEmEdicao is not null) return;
        linhaEmEdicao = linha;
        try { await TentarAsync(() => EditarProcessoAsync(linha)); }
        finally { linhaEmEdicao = null; }
    }

    // ---------- entrar, carregar ----------

    async Task EntrarNoAcompanhamentoAsync()
    {
        AtualizarComandosDoAcompanhamento();
        if (janelaAtiva && pendentesPlanilha.Count > 0 && conflitoCelula is null) tentarPendentes?.Start();
        if (string.IsNullOrWhiteSpace(ajustes.PlanilhaAcompanhamento))
        {
            MostrarVazioAcompanhamento("Escolha a planilha de acompanhamento de processos (o .xlsx no modelo padrão). Ela também pode ser escolhida em Ajustes › Pastas e fontes de dados.");
            return;
        }
        var mesma = planilha is not null && string.Equals(planilha.Caminho, ajustes.PlanilhaAcompanhamento, StringComparison.OrdinalIgnoreCase);
        // 2026-11-28 (auditoria APP-15): reativar a janela (a vigia para ao perder o foco) relia o .xlsx inteiro. Se o arquivo não mudou
        // (data de gravação e tamanho iguais aos da última leitura), só volta a vigiar.
        if (mesma && vigiaPlanilha is null && carimboPlanilha is { } c && Carimbo(planilha!.Caminho) == c) VigiarPlanilha(planilha.Caminho);
        if (vigiaPlanilha is null || !mesma) await CarregarPlanilhaAsync();
        else MostrarPlanilha();
        if (ajustes.AcompanhamentoDetectar && planilha is { AbaPedidaAusente: false } p &&
            planilhasJaDetectadas.Add((p.Caminho, p.Aba, ajustes.PastaProcessosEfetiva)))
            await DetectarLocalEAutorAsync(manual: false);
    }

    /// <summary>A data de gravação e o tamanho do arquivo (null se não deu para ler): dizem se a planilha mudou desde a última leitura.</summary>
    (DateTime, long)? carimboPlanilha;

    static (DateTime, long)? Carimbo(string caminho)
    {
        try
        {
            var f = new FileInfo(caminho);
            return f.Exists ? (f.LastWriteTimeUtc, f.Length) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>Muda a cada leitura ou troca da planilha: uma leitura que terminou depois de outra troca (importar outra planilha) é descartada.</summary>
    int versaoPlanilha;

    /// <summary>Relê a planilha na fila das gravações (2026-11-28, auditoria APP-09): antes, uma leitura podia correr junto de uma gravação
    /// (IOException na troca do arquivo, leitura velha por cima da nova, barra de progresso escondida no meio da outra).</summary>
    async Task CarregarPlanilhaAsync()
    {
        await filaPlanilha.WaitAsync();
        try { await CarregarPlanilhaNaFilaAsync(); }
        finally { filaPlanilha.Release(); }
    }

    /// <summary>A leitura em si; quem chama já segura <see cref="filaPlanilha"/> (não é reentrante).</summary>
    async Task CarregarPlanilhaNaFilaAsync()
    {
        var caminho = ajustes.PlanilhaAcompanhamento;
        if (string.IsNullOrWhiteSpace(caminho)) { MostrarVazioAcompanhamento("Nenhuma planilha escolhida."); return; }
        Ac.Progresso.Visibility = Visibility.Visible;
        var versao = ++versaoPlanilha;
        try
        {
            var aba = ajustes.PlanilhaAba;
            var carimbo = Carimbo(caminho);
            var lida = await Task.Run(() => LeitorPlanilha.Ler(caminho, aba));
            if (versao != versaoPlanilha || ajustes.PlanilhaAba != aba || !string.Equals(caminho, ajustes.PlanilhaAcompanhamento, StringComparison.OrdinalIgnoreCase)) return;
            planilha = lida;
            carimboPlanilha = carimbo;
            Ac.Aviso.IsOpen = Ac.Aviso.Severity == InfoBarSeverity.Error ? false : Ac.Aviso.IsOpen;
            VigiarPlanilha(caminho);
            if (planilha.AbaPedidaAusente)
                MostrarAvisoAcompanhamento(InfoBarSeverity.Warning, $"A aba \"{aba}\" não está disponível para acompanhamento",
                    $"Mostrando a aba \"{planilha.Aba}\" só para leitura. Escolha a aba certa ao lado do título; até lá, nada é gravado.");
            else if (aba is null)
            {
                ajustes.PlanilhaAba = planilha.Aba;
                if (!SalvarAjustes()) ajustes.PlanilhaAba = null;
            }
            MostrarPlanilha();
            if (pendentesPlanilha.Count > 0 && !gravandoPlanilha) _ = GravarPendentesAsync(manual: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
        {
            if (versao != versaoPlanilha) return;
            planilha = null;
            carimboPlanilha = null;
            MostrarVazioAcompanhamento("A planilha não pôde ser lida: " + Erro(e) + " Confira se o arquivo existe e abre no Excel.");
        }
        finally
        {
            Ac.Progresso.Visibility = Visibility.Collapsed;
            AtualizarComandosDoAcompanhamento();
            // O selo do trilho reconta junto (em segundo plano; se o arquivo não mudou desde a última contagem, não relê).
            _ = AtualizarSeloDoAcompanhamentoAsync();
        }
    }

    /// <summary>A planilha mudou no disco (Excel, OneDrive): relê 1,5 s depois do último aviso; as gravações do próprio app não contam.</summary>
    void PararVigiaPlanilha()
    {
        vigiaPlanilha?.Dispose();
        vigiaPlanilha = null;
        releituraPlanilha?.Stop();
        tentarPendentes?.Stop();
    }

    void VigiarPlanilha(string caminho)
    {
        if (fechada || !janelaAtiva || moduloAtual != Modulo.Acompanhamento) return;
        if (vigiaPlanilha is not null && string.Equals(Path.Combine(vigiaPlanilha.Path, vigiaPlanilha.Filter), caminho, StringComparison.OrdinalIgnoreCase)) return;
        vigiaPlanilha?.Dispose();
        vigiaPlanilha = null;
        try
        {
            var w = new FileSystemWatcher(Path.GetDirectoryName(caminho)!, Path.GetFileName(caminho)) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName };
            void Mudou(object? _, FileSystemEventArgs __) => DispatcherQueue.TryEnqueue(() =>
            {
                if (vigiaPlanilha != w || gravandoPlanilha || (DateTime.UtcNow - gravouPlanilhaEm).TotalSeconds < 4) return;
                AgendarReleitura();
            });
            w.Changed += Mudou;
            w.Renamed += (s, e) => Mudou(s, e);
            w.Created += Mudou;
            w.EnableRaisingEvents = true;
            vigiaPlanilha = w;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { }
    }

    /// <summary>Relê 1,5 s depois (o último pedido vence).</summary>
    void AgendarReleitura()
    {
        releituraPlanilha ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        releituraPlanilha.Stop();
        releituraPlanilha.Tick -= Reler;
        releituraPlanilha.Tick += Reler;
        releituraPlanilha.Start();
    }

    void Reler(object? s, object e)
    {
        releituraPlanilha?.Stop();
        if (!gravandoPlanilha) Soltar(CarregarPlanilhaAsync);
    }

    void MostrarVazioAcompanhamento(string texto)
    {
        Ac.BarraBusca.Visibility = Visibility.Collapsed;
        Ac.SemResultado.Visibility = Visibility.Collapsed;
        Ac.CaixaAba.Visibility = Visibility.Collapsed;
        Ac.CaixaAba.ItemsSource = null;
        Ac.MenuColunas.Items.Clear();
        restaurarLargurasAcompanhamento = null;
        Ac.TextoColunas.Text = "Colunas";
        Ac.TextoFiltrar.Text = "Filtrar";
        Ac.Vazio.Visibility = Visibility.Visible;
        Ac.RolagemTabela.Visibility = Visibility.Collapsed;
        Ac.Resumo.Visibility = Visibility.Collapsed;
        Ac.TextoVazio.Text = texto;
        Ac.TextoSubtitulo.Text = "Controle de tramitação";
        ToolTipService.SetToolTip(Ac.TextoSubtitulo, null);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Ac.TextoSubtitulo, Ac.TextoSubtitulo.Text);
        Ac.Rodape.Text = "";
        Ac.TextoContagem.Text = "";
        Ac.Lista.SelectedItem = null;
        Ac.Lista.ItemsSource = null;
        processosNaTela = [];
        DesvincularLinhasDaTabela();
        textoDeBusca.Clear();
        textoDeBuscaDe = null;
    }

    // ---------- desenhar ----------

    bool Escuro => Ac.ActualTheme == ElementTheme.Dark;

    static Color? Hex(string? h)
    {
        if (h is null || h.Length != 7) return null;
        // Cor da planilha com algarismo que não é hexadecimal: sem cor (antes, FormatException no desenho da tabela).
        static bool Par(string t, int i, out byte v) => byte.TryParse(t.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v);
        return Par(h, 1, out var r) && Par(h, 3, out var g) && Par(h, 5, out var b) ? Color.FromArgb(255, r, g, b) : null;
    }

    static Color Misturar(Color a, Color b, double t) =>
        Color.FromArgb(255, (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    internal (Brush Fundo, Brush Texto)? CoresDosDiasSemResposta(int dias, ElementTheme tema) =>
        CoresEtiqueta(CoresDeEspera.Para(dias, planilha?.Coluna(ChaveColuna.DiasSemAtualizacao)), tema == ElementTheme.Dark);

    // Transpõe a família cromática da regra para a paleta do tema.
    static string TomPlanilhaUI(Color c)
    {
        int r=c.R,g=c.G,b=c.B,alto=Math.Max(r,Math.Max(g,b));
        double delta=alto-Math.Min(r,Math.Min(g,b));
        if(delta<9)return "Cinza";
        double h=60*(alto==r?(g-b)/delta:alto==g?2+(b-r)/delta:4+(r-g)/delta);
        if(h<0)h+=360;
        return h switch {
            <20 or >=330=>"Vermelho", <69=>"Ambar", <164=>"Verde",
            <192=>"Petroleo", <247=>"Azul", _=>"Violeta"
        };
    }
    (Brush Fundo, Brush Texto)? CoresEtiqueta(Cor? c, bool? escuro = null)
    {
        if(acessibilidadeConsulta.HighContrast)return null;
        var fundo=Hex(c?.Fundo);
        var texto=Hex(c?.Texto);
        if((fundo??texto) is not { } origem)return null;
        var tom=TomPlanilhaUI(origem);
        if(tom=="Cinza" && texto is { } t)tom=TomPlanilhaUI(t);
        var par=(tom,escuro??Escuro) switch {
            ("Verde",false)=>("#E1EBE6","#236444"),
            ("Verde",true)=>("#273B33","#AEDAC1"),
            ("Ambar",false)=>("#F2EBDD","#77551D"),
            ("Ambar",true)=>("#413729","#E9CA8F"),
            ("Vermelho",false)=>("#F3E4E4","#8A383F"),
            ("Vermelho",true)=>("#432E32","#F0B9BD"),
            ("Azul",false)=>("#E3EAF1","#3B5570"),
            ("Azul",true)=>("#2B3644","#B7D2EB"),
            ("Petroleo",false)=>("#DEEBEA","#2F6061"),
            ("Petroleo",true)=>("#243A3C","#A9D8D4"),
            ("Violeta",false)=>("#EAE6EF","#5E4E72"),
            ("Violeta",true)=>("#383242","#D3C2E6"),
            ("Cinza",false)=>("#E7E7EA","#41434B"),
            ("Cinza",true)=>("#34353A","#DADBE1"),
            _=>("#E7E7EA","#41434B")
        };
        return (new SolidColorBrush(Hex(par.Item1)!.Value),new SolidColorBrush(Hex(par.Item2)!.Value));
    }

    Brush CorDaFatia(Cor? c, int i)
    {
        var recursos=Application.Current.Resources;
        if(acessibilidadeConsulta.HighContrast)return (Brush)recursos["TextFillColorPrimaryBrush"];
        return CoresEtiqueta(c)?.Texto ?? (Brush)recursos[CoresDosStatus[i % CoresDosStatus.Length]];
    }

    static readonly string[] CoresDosStatus =
    [
        "AccentFillColorDefaultBrush", "SystemFillColorCautionBrush", "SystemFillColorSuccessBrush",
        "SystemFillColorCriticalBrush", "TextFillColorSecondaryBrush",
    ];

    FrameworkElement Etiqueta(string texto, Cor? c)
    {
        if (CoresEtiqueta(c) is not { } cores) return TextoCelula(texto);
        var selo = new Border
        {
            Background = cores.Fundo, Padding = new Thickness(10, 3, 10, 4), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = texto, Style = (Style)Application.Current.Resources["PmvniPainelRotulo"],
                Foreground = cores.Texto, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis },
        };
        Pilulas.SetAdaptar(selo, true);
        return selo;
    }

    /// <summary>A etiqueta de status no desenho da etiqueta de situação do editor (<see cref="EtiquetaSituacao"/>): fundo e borda da cor da
    /// regra da planilha (ajustados ao tema) e bolinha na cor do texto.</summary>
    FrameworkElement EtiquetaStatus(string texto, Cor? cor)
    {
        var cores = CoresEtiqueta(cor);
        var painel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        painel.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Fill = cores?.Texto ?? CorDaFatia(cor, 0) });
        var rotulo = new TextBlock
        {
            Text = Titulo(texto), Style = (Style)Application.Current.Resources["PmvniPainelRotulo"],
            TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 190,
        };
        if (cores is { } c) rotulo.Foreground = c.Texto;
        painel.Children.Add(rotulo);
        var b = new Border
        {
            Child = painel, Padding = new Thickness(7, 2, 9, 3), BorderThickness = MotorInterface.Borda,
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
        };
        // A borda é um pincel próprio (mexer na opacidade do pincel do texto apagaria o texto também).
        if (cores is { } c2) { b.Background = c2.Fundo; if (c2.Texto is SolidColorBrush t) b.BorderBrush = new SolidColorBrush(t.Color) { Opacity = .35 }; }
        Pilulas.SetAdaptar(b, true);
        ToolTipService.SetToolTip(b, Titulo(texto));
        return b;
    }

    static TextBlock TextoCelula(string texto, bool apagado = false)
    {
        var t = new TextBlock { Text = texto.Length == 0 ? "—" : texto, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.Wrap, MaxLines = 2, VerticalAlignment = VerticalAlignment.Center };
        if (texto.Length == 0 || apagado) t.Opacity = .55;
        if (texto.Length > 28) ToolTipService.SetToolTip(t, texto);
        return t;
    }

    static readonly HashSet<string> Minusculas = new(StringComparer.Ordinal)
    {
        "da", "de", "do", "das", "dos", "e", "em", "na", "no", "nas", "nos", "a", "o", "as", "os", "ao", "aos", "à", "às",
        "para", "por", "com", "sem", "pelo", "pela", "pelos", "pelas",
    };

    /// <summary>"POLICIA CIENTIFICA DO ESTADO" → "Policia Cientifica do Estado" (só para a tela; a planilha fica como está).</summary>
    static string Titulo(string s)
    {
        if (s.Length == 0 || s.Any(char.IsLower)) return s;
        var pt = CulturaPt;   // a mesma cultura, sem criar uma por célula
        var palavras = s.ToLower(pt).Split(' ');
        for (var i = 0; i < palavras.Length; i++)
        {
            var w = palavras[i];
            if (w.Length == 0 || (i > 0 && Minusculas.Contains(w))) continue;
            if (w.Length <= 3 && w.Contains('.')) { palavras[i] = w.ToUpper(pt); continue; } // "a.s.s." e siglas com ponto
            palavras[i] = char.ToUpper(w[0], pt) + w[1..];
        }
        return string.Join(' ', palavras);
    }

    void MostrarPlanilha()
    {
        if (planilha is not { } p) return;
        Ac.BarraBusca.Visibility = Visibility.Visible;
        Ac.Vazio.Visibility = Visibility.Collapsed;
        Ac.RolagemTabela.Visibility = Visibility.Visible;
        CalcularColunasVisiveis(p);
        var contexto = Faixas.ContextoAcompanhamento(p.Titulo, p.Subtitulo, p.Aba);
        Ac.TextoSubtitulo.Text = contexto.Texto;
        ToolTipService.SetToolTip(Ac.TextoSubtitulo, contexto.Dica);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Ac.TextoSubtitulo, contexto.Dica);
        preenchendoAba = true;
        Ac.CaixaAba.ItemsSource = p.Abas.ToList();
        Ac.CaixaAba.SelectedItem = p.AbaPedidaAusente ? null : p.Aba;
        Ac.CaixaAba.Visibility = p.Abas.Count > 1 || p.AbaPedidaAusente ? Visibility.Visible : Visibility.Collapsed;
        preenchendoAba = false;
        MostrarResumo();
        AjustarResumo(); // a altura da página decide: compacto ou recolhido (antes só rodava antes de a planilha carregar)
        MontarCabecalho();
        MontarFiltros();
        PreencherLista();
    }

    void MostrarResumo()
    {
        if (planilha is not { } p) return;
        var compacto = ResumoCompacto;
        resumoCompactoMostrado = compacto;
        Ac.CartaoAprovacao.Visibility = p.Coluna(ChaveColuna.Aprovacao) is null ? Visibility.Collapsed : Visibility.Visible;
        Ac.BarraAndamento.Children.Clear();
        Ac.BarraAndamento.ColumnDefinitions.Clear();
        var total=p.Linhas.Count;
        Ac.TotalResumo.Text=compacto ? $"{total} processos":filtroStatus.Count>0?"Filtro por status ativo":"";
        Ac.BarraAndamento.Visibility=compacto?Visibility.Collapsed:Visibility.Visible;
        var status=p.Coluna(ChaveColuna.Status);
        var cont=p.Contagem(ChaveColuna.Status);
        Ac.CartoesStatus.Children.Clear();
        var roda=Ac.BarraAndamento;
        var baseUI=new Canvas {Width=122,Height=122,IsHitTestVisible=false};
        roda.Children.Add(baseUI);
        var legenda=new StackPanel {HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        var soma=new TextBlock{Text=total.ToString("N0"),FontSize=total<1000?28:19,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,TextAlignment=TextAlignment.Center};
        var sub=new TextBlock{Text=total==1?"processo":"processos",Style=Estilo("PmvniSecondaryTextStyle"),FontSize=11,TextAlignment=TextAlignment.Center};
        legenda.Children.Add(soma);legenda.Children.Add(sub);roda.Children.Add(legenda);
        Windows.Foundation.Point Ponto(double t,double raio)=>new(61+raio*Math.Sin(t),61-raio*Math.Cos(t));
        Brush NeutroUI()=>acessibilidadeConsulta.HighContrast
            ? AparenciaDoMotor.Pincel(Ac,"TextFillColorSecondaryBrush") : Vidro.C("Secundario");
        for(int k=0;k<60;k++){
            var ini=Ponto(k*Math.Tau/60,57);var fim=Ponto(k*Math.Tau/60,k%5==0?60:58);
            baseUI.Children.Add(new Microsoft.UI.Xaml.Shapes.Line{X1=ini.X,Y1=ini.Y,X2=fim.X,Y2=fim.Y,StrokeThickness=1,Stroke=NeutroUI(),Opacity=k%5==0?.42:.19});
        }
        var pista=new Microsoft.UI.Xaml.Shapes.Ellipse{Width=96,Height=96,StrokeThickness=10,Stroke=NeutroUI(),Opacity=.12};
        Canvas.SetLeft(pista,13);Canvas.SetTop(pista,13);baseUI.Children.Add(pista);
        var i=0;
        double angulo=0;
        foreach(var (valor,n) in cont){
            var ativo=filtroStatus.Contains(Planilha.Normal(valor));
            if(n==0&&!ativo)continue;
            var cor=status?.CorDe(valor,null);
            var corFatia=CorDaFatia(cor,i++);
            double frac=total==0?0:(double)n/total;
            var trecho=frac*Math.Tau;
            var folga=Math.Min(.03,trecho*.15);
            var inicio=angulo+folga;angulo+=trecho;
            var figura=new PathFigure {StartPoint=Ponto(inicio,48)};
            figura.Segments.Add(new ArcSegment{Point=Ponto(angulo-folga,48),Size=new(48,48),SweepDirection=SweepDirection.Clockwise,IsLargeArc=trecho-2*folga>Math.PI});
            var arco=new Microsoft.UI.Xaml.Shapes.Path {Data=new PathGeometry{Figures={figura}},Stroke=corFatia,StrokeThickness=ativo?13:10,Opacity=filtroStatus.Count==0||ativo?1:.48};
            if(n>0){
                baseUI.Children.Add(arco);
                if(filtroStatus.Count==0)Vidro.Mover(arco,"Opacity",.24f,1,410,Math.Min(i*45,340));
            }
            var conteudo=new Grid{ColumnSpacing=9,VerticalAlignment=VerticalAlignment.Center};
            conteudo.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            conteudo.ColumnDefinitions.Add(new ColumnDefinition());
            conteudo.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            conteudo.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            var ponto=new Microsoft.UI.Xaml.Shapes.Ellipse{Width=9,Height=9,Fill=corFatia};
            var nomeStatus=new TextBlock{Text=Titulo(valor),FontSize=13,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,MaxLines=2,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
            var qtd=new TextBlock{Text=n.ToString("N0"),FontSize=compacto?16:21,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center};
            var pct=new TextBlock{Text=frac is >0 and <.01?"<1%":$"{Math.Round(frac*100)}%",FontSize=12,MinWidth=32,TextAlignment=TextAlignment.Right,Foreground=NeutroUI(),VerticalAlignment=VerticalAlignment.Center};
            Grid.SetColumn(nomeStatus,1);Grid.SetColumn(qtd,2);Grid.SetColumn(pct,3);
            conteudo.Children.Add(ponto);conteudo.Children.Add(nomeStatus);conteudo.Children.Add(qtd);conteudo.Children.Add(pct);
            var b=new ToggleButton{Style=Estilo("PmvniCartaoStatus"),Content=conteudo,IsChecked=ativo,MinHeight=compacto?42:54,Padding=new(13,5,13,5)};
            if(!acessibilidadeConsulta.HighContrast){
                foreach(var estadoUI in new[]{"","PointerOver","Pressed"}){
                    b.Resources["ToggleButtonBackgroundChecked"+estadoUI]=AparenciaDoMotor.Pincel(Ac,"PmvniItemEscolha");
                    b.Resources["ToggleButtonBorderBrushChecked"+estadoUI]=corFatia;
                }
            }
            void RealcarUI(bool sim){
                arco.StrokeThickness=sim?15:ativo?13:10;
                arco.Opacity=sim||ativo||filtroStatus.Count==0?1:.48;
                soma.Text=sim?n.ToString("N0"):total.ToString("N0");
                sub.Text=sim?pct.Text:total==1?"processo":"processos";
                if(sim)Vidro.Mover(soma,"Translation.Y",3,0,200);
            }
            b.PointerEntered+=(_,_)=>RealcarUI(true);b.PointerExited+=(_,_)=>RealcarUI(false);
            b.GotFocus+=(_,_)=>{if(b.FocusState==FocusState.Keyboard)RealcarUI(true);};
            b.LostFocus+=(_,_)=>RealcarUI(false);
            var chave = Planilha.Normal(valor);
            b.Click += (_, _) =>
            {
                if (!filtroStatus.Remove(chave)) filtroStatus.Add(chave);
                MostrarResumo();
                MontarFiltros();
                PreencherLista();
            };
            Dicas.Aplicar(b, Titulo(valor), ativo ? "Retira este status do filtro de processos." : "Inclui este status no filtro de processos.");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, $"{valor}: {n} processos, {pct.Text}");
            Ac.CartoesStatus.Children.Add(b);
        }


        Ac.DistribuirCartoes();
        Ac.BlocoAprovacao.Children.Clear();
        var aprov = p.Coluna(ChaveColuna.Aprovacao);
        if (aprov is not null)
        {
            foreach (var (valor, n) in p.Contagem(ChaveColuna.Aprovacao))
                AdicionarAprovacao(valor, n, aprov.CorDe(valor, null));
            AdicionarAprovacao("Sem decisão", p.Linhas.Count(l => string.IsNullOrWhiteSpace(l.Aprovacao)), null);
        }
    }

    void AdicionarAprovacao(string titulo, int total, Cor? cor)
    {
        var cores = CoresEtiqueta(cor);
        var linha = new Grid { ColumnSpacing = 8, Padding = new Thickness(10, 3, 10, 3), CornerRadius = MotorInterface.RaioMiniatura,
            Background = cores?.Fundo ?? (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"] };
        linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        linha.ColumnDefinitions.Add(new ColumnDefinition());
        linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var marca = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 7, Height = 7, Fill = cores?.Texto ?? (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] };
        // Nome numa linha, com reticências e a dica com o texto inteiro (o estilo explícito não traz as reticências do estilo implícito).
        var nome = new TextBlock { Text = Titulo(titulo), Style = (Style)Application.Current.Resources["PmvniPainelCartaoTitulo"],
            TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTipService.SetToolTip(nome, Titulo(titulo));
        var numero = new TextBlock { Text = total.ToString(CultureInfo.InvariantCulture), Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"] };
        if (cores.HasValue) nome.Foreground = numero.Foreground = cores.Value.Texto;
        Grid.SetColumn(nome, 1);
        Grid.SetColumn(numero, 2);
        linha.Children.Add(marca);
        linha.Children.Add(nome);
        linha.Children.Add(numero);
        Ac.BlocoAprovacao.Children.Add(linha);
    }

    /// <summary>As colunas visíveis na ordem da tabela, sem mexer na aba da planilha.</summary>
    IReadOnlyList<Coluna> colunasVisiveis = [];
    IReadOnlyList<Coluna> ColunasVisiveis => colunasVisiveis;
    IReadOnlyList<string> colunasEscondidas = [];

    void CalcularColunasVisiveis(PlanilhaLida p)
    {
        var vazias = p.Linhas.Count == 0 ? [] : p.Colunas.Where(c => !Planilha.ColunasIniciais.Contains(c.Chave)
            && p.Linhas.All(l => p.TextoDe(l, c).Length == 0)).ToList();
        // Colunas que o usuário tirou pelo botão "Colunas" (o Processo fica sempre: é por ele que a linha é achada).
        var ocultas = p.Colunas.Where(c => c.Chave != ChaveColuna.Processo && ajustes.AcompanhamentoColunasOcultas.Contains(ChaveColunaAjustes(c))).ToList();
        var visiveis = p.Colunas.Where(c => !vazias.Contains(c) || ajustes.AcompanhamentoColunasExibidas.Contains(ChaveColunaAjustes(c))).Except(ocultas);
        colunasVisiveis = Planilha.ColunasDaTabela(visiveis, ajustes.AcompanhamentoColunasOrdem, ajustes.AcompanhamentoOrdemPersonalizada);
        colunasEscondidas = vazias.Except(colunasVisiveis).Select(c => c.Titulo).ToList();
        MontarMenuColunas(p, vazias);
        ColunasFixas = colunasVisiveis.TakeWhile(c => c.Chave is ChaveColuna.Numero or ChaveColuna.Processo).Count();
    }

    /// <summary>Altura pequena (notebook 1366 × 768): o resumo vira uma faixa de uma linha, sem a pizza, para a tabela nunca sumir.</summary>
    bool ResumoCompacto => Ac.ActualHeight is > 0 and < 620 || Ac.ActualWidth is > 0 and < 1010;
    bool? resumoCompactoMostrado;

    bool TelaBaixaAcompanhamento => Ac.ActualHeight is > 0 and < 560;
    bool resumoAbertoEmTelaBaixa;

    void AjustarResumo()
    {
        if (planilha is null) return;
        // Em tela baixa o resumo começa recolhido. Se o usuário abrir, respeitar até a página crescer.
        var baixa = TelaBaixaAcompanhamento;
        if (!baixa) resumoAbertoEmTelaBaixa = false;
        Ac.BotaoResumo.IsChecked = ajustes.AcompanhamentoResumo && (!baixa || resumoAbertoEmTelaBaixa);
        Ac.Resumo.Visibility = Ac.BotaoResumo.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (resumoCompactoMostrado != ResumoCompacto) MostrarResumo();
    }

    void LimparFiltros() { filtroStatus.Clear(); filtroPrioridade.Clear(); filtroAprovacao.Clear(); filtroProfissional.Clear(); }

    void LimparFiltrosAcompanhamento()
    {
        LimparFiltros();
        Ac.CaixaBusca.Text = "";
        if (moduloAtual == Modulo.Acompanhamento) CaixaPesquisa.Text = "";
        MostrarResumo();
        MontarFiltros();
        PreencherLista();
    }

    void RevelarProcesso(LinhaAc linha)
    {
        // A troca de ItemsSource pode ter saído de um filtro vazio. O ListView precisa medir
        // a nova extensão antes de rolar até uma linha que ainda não tem contêiner.
        Ac.Lista.SelectedItem = linha;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!ReferenceEquals(LinhaEscolhida, linha) || Ac.Lista.XamlRoot is null) return;
            Ac.Lista.UpdateLayout();
            Ac.Lista.ScrollIntoView(linha);
        });
    }

    /// <summary>O que o Narrador lê na linha: "Processo 123/2026, Fulano de Tal, Em Análise, 12 dias sem atualização".</summary>
    string NomeAcessivelDaLinha(LinhaAc l)
    {
        var partes = new List<string> { "Processo " + l.Processo };
        if (l.Texto(ChaveColuna.Requerente) is { Length: > 0 } r) partes.Add(Titulo(r));
        if (l.Status.Length > 0) partes.Add(Titulo(l.Status));
        if (l.Dias(DateTime.Today) is { } d) partes.Add(d == 1 ? "1 dia sem atualização" : $"{d} dias sem atualização");
        return string.Join(", ", partes);
    }

    // ---------- colunas fixas (Nº e Processo) ----------

    /// <summary>As células das colunas fixas (cabeçalho e linhas): ao rolar a tabela para o lado, elas andam junto com a rolagem e ficam
    /// sempre à vista, com um fundo opaco por baixo (como "congelar painéis" do Excel).</summary>
    readonly HashSet<Border> celulasFixas = [];

    /// <summary>Quantas colunas da frente são fixas (Nº e Processo); calculado junto com as colunas visíveis, não a cada célula.</summary>
    int ColunasFixas;
    double ultimoDeslocamento = -1;

    /// <summary>Célula fixa em três camadas (fundo da página › cartão › faixa do título), que repetem as da tabela: rolada, a parte fixa
    /// tem a mesma cor do resto. <paramref name="titulo"/> = célula do cabeçalho (ganha a terceira camada).</summary>
    Border CelulaFixa(FrameworkElement conteudo, int coluna, Thickness padding, bool titulo = false)
    {
        // Cobre o espaço entre colunas com folga de 1 px de cada lado: em 125/150 % de escala sobrava uma fresta por onde aparecia
        // o texto das colunas que passam por baixo.
        // A primeira coluna cobre também a margem da linha dentro da lista (uns 4 px): por ali apareciam pedaços das etiquetas de status.
        var metade = Ac.CabecalhoTabela.ColumnSpacing / 2 + 1;
        var esquerda = coluna == 0 ? padding.Left + (titulo ? 0 : 6) : metade;
        var interno = new Border { Child = conteudo, Padding = new Thickness(esquerda, padding.Top, metade, padding.Bottom), Tag = titulo };
        var b = new Border
        {
            Child = new Border { Child = interno },
            Margin = new Thickness(-esquerda, -padding.Top, -metade, -padding.Bottom),
            RenderTransform = new TranslateTransform(),
            Tag = coluna,
        };
        Canvas.SetZIndex(b, 2);
        if (titulo) celulasFixas.Add(b);
        return b;
    }

    /// <summary><paramref name="soSeMudou"/>: a rolagem chama a cada quadro (também na vertical); só refaz quando o deslocamento lateral muda.</summary>
    void FixarColunas(bool soSeMudou = false, Grid? apenas = null)
    {
        var x = Ac.RolagemTabela.HorizontalOffset;
        if (soSeMudou && x == ultimoDeslocamento) return;
        if (apenas is null) ultimoDeslocamento = x;
        var rolada = x > 0.5;
        var r = Ac.RaizPagina.Resources;
        Style? Estilo(string chave) => rolada ? (Style)r[chave] : null;
        void Por(Border b, Style? s)
        {
            if (ReferenceEquals(b.Style, s)) return;
            b.Style = s;
            if (s is null) { b.ClearValue(Border.BackgroundProperty); b.ClearValue(Border.BorderBrushProperty); b.ClearValue(Border.BorderThicknessProperty); }
        }
        // As do cabeçalho vêm direto da grade do título: na lista elas se perdiam ao redesenhar as linhas e o título fixo ficava
        // parado enquanto as linhas andavam (2026-11-17).
        var cabecalho = Ac.CabecalhoTabela.Children.OfType<Border>().Where(b => b.Tag is int);
        var fixas = apenas is null ? celulasFixas.Where(c => !ReferenceEquals(c.Parent, Ac.CabecalhoTabela)).Concat(cabecalho)
            : apenas.Children.OfType<Border>().Where(b => b.Tag is int);
        foreach (var b in fixas)
        {
            if (b.RenderTransform is TranslateTransform t) t.X = x + DeslocamentoColuna(Grid.GetColumn(b));
            var ultima = b.Tag is int col && col == ColunasFixas - 1;
            Por(b, Estilo(ultima ? "PmvniCelulaFixaBordaStyle" : "PmvniCelulaFixaStyle"));
            if (b.Child is Border cartao)
            {
                Por(cartao, Estilo("PmvniCelulaFixaCartaoStyle"));
                if (cartao.Child is Border { Tag: true } faixa) Por(faixa, Estilo("PmvniCelulaFixaTituloStyle"));
            }
        }
    }

    void DefinirColunas(Grid g)
    {
        g.ColumnDefinitions.Clear();
        foreach (var c in ColunasVisiveis) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Largura(c)) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
    }

    double LarguraDaTabela => ColunasVisiveis.Sum(Largura) + 48 + Ac.CabecalhoTabela.ColumnSpacing * ColunasVisiveis.Count
        + Ac.CabecalhoTabela.Padding.Left + Ac.CabecalhoTabela.Padding.Right + 8;

    static string IdentificadorClassificacao(Coluna coluna) => coluna.Chave == ChaveColuna.Outra
        ? "titulo:" + ChaveColunaAjustes(coluna) : coluna.Chave.ToString();

    void MontarCabecalho()
    {
        var salva = planilha?.Colunas.FirstOrDefault(c => IdentificadorClassificacao(c) == ajustes.AcompanhamentoClassificacao);
        ordemChave = salva?.Chave == ChaveColuna.Outra ? null : salva?.Chave ?? ChaveColuna.Processo;
        ordemIndice = salva?.Indice ?? -1;
        ordemDecrescente = salva is not null && ajustes.AcompanhamentoDecrescente;
        Ac.MenuOrdenacao.Items.Clear();
        Ac.Ordenacao.Content = "Ordenar";
        var g = Ac.CabecalhoTabela;
        celulasFixas.RemoveWhere(b => ReferenceEquals(b.Parent, g));
        g.Children.Clear();
        DefinirColunas(g);
        Ac.Tabela.Width = LarguraDaTabela;
        var i = 0;
        foreach (var c in ColunasVisiveis)
        {
            var ativa = c.Chave != ChaveColuna.Outra ? ordemChave == c.Chave : ordemIndice == c.Indice;
            // 2026-12-04: Grid (*,Auto) no lugar de StackPanel horizontal (as reticências do rótulo não agiam: o título era cortado no meio
            // da letra) e botão sem recuo vertical, com o conteúdo centralizado (10 + 10 num botão de 32 px cortava as descendentes).
            var painel = new Grid { ColumnSpacing = 6 };
            painel.ColumnDefinitions.Add(new ColumnDefinition());
            painel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var nomeCol = c.Chave == ChaveColuna.Aprovacao ? "Aprovação" : c.Titulo;
            var rotulo = new TextBlock { Style = Estilo("PmvniTituloColunaProcessos"),FontSize=13,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold };
            rotulo.Text=c.Chave switch{ ChaveColuna.Processo=>"Processo",ChaveColuna.DiasSemAtualizacao=>"Sem atualização",ChaveColuna.Numero=>"Nº",_=>Titulo(nomeCol)};
            painel.Children.Add(rotulo);
            if (ativa)
            {
                var seta = new FontIcon { Glyph = ordemDecrescente ? Glifos.OcorrenciaProxima : Glifos.Ocorrencia,
                    // 12 px e centralizada: com 16 px a seta passava da altura da linha do rótulo e a ponta ficava cortada.
                    FontSize = Tipografia.Legenda, VerticalAlignment = VerticalAlignment.Center, Style = (Style)Application.Current.Resources["PmvniIconeSecundarioStyle"] };
                Grid.SetColumn(seta, 1);
                painel.Children.Add(seta);
            }
            var b = new Button { Content = painel, Style = (Style)Application.Current.Resources["PmvniBarraButtonStyle"],
                Padding = MotorInterface.SemRecuo, VerticalContentAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = Centralizada(c) ? HorizontalAlignment.Center : HorizontalAlignment.Left };
            // O sentido da ordem não fica só no ícone: o nome e a dica dizem (Narrador).
            var dicaOrdem = ativa ? $"{nomeCol}, em ordem {(ordemDecrescente ? "decrescente" : "crescente")}. Clique para a ordem {(ordemDecrescente ? "crescente" : "decrescente")}." : $"Ordenar por {nomeCol}";
            Dicas.Aplicar(b, nomeCol, ativa && !ordemDecrescente
                ? "Ordena os processos por esta coluna em ordem decrescente."
                : "Ordena os processos por esta coluna em ordem crescente.");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, dicaOrdem);
            var col = c;
            void OrdenarColuna()
            {
                var mesma = col.Chave != ChaveColuna.Outra ? ordemChave == col.Chave : ordemIndice == col.Indice;
                ajustes.AcompanhamentoClassificacao = IdentificadorClassificacao(col);
                ajustes.AcompanhamentoDecrescente = mesma && !ordemDecrescente;
                SalvarAjustes();
                MontarCabecalho();
                PreencherLista();
            }
            var opcao = new ToggleMenuFlyoutItem { Text = nomeCol, IsChecked = ativa };
            Dicas.Aplicar(opcao, opcao.Text, ativa ? "Inverte a ordem desta coluna." : "Ordena os processos pelos valores desta coluna.");
            opcao.Click += (_, _) => OrdenarColuna();
            Ac.MenuOrdenacao.Items.Add(opcao);
            if (ativa) Ac.Ordenacao.Content = $"Ordenar: {Titulo(nomeCol)}";
            b.Click += (_, _) => OrdenarColuna();
            var superficie = new CabecalhoMovel();
            superficie.CliqueDoPonteiro += OrdenarColuna;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(superficie, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            // Alça de largura na borda direita do título (pedido do usuário, 2026-11-17: colunas redimensionáveis, como no Excel).
            ConfigurarMovimento(superficie, b, col, i);
            var indice = i;
            var alca = new AlcaColuna(() => g.ColumnDefinitions[indice].Width.Value) { Margin = new Thickness(0, 0, -11, 0) };
            ToolTipService.SetToolTip(alca, "Arraste para mudar a largura; dois cliques voltam ao padrão");
            alca.Mudando += w => AplicarLargura(indice, w);
            alca.Mudou += w => { ajustes.AcompanhamentoLarguras[ChaveColunaAjustes(col)] = w; SalvarLargura(w); };
            alca.Restaurar += () => { ajustes.AcompanhamentoLarguras.Remove(ChaveColunaAjustes(col)); SalvarLargura(LarguraPadrao(col)); };
            void SalvarLargura(double largura)
            {
                SalvarAjustes();
                AplicarLargura(indice, largura);
                AtualizarRestauracaoDeLarguras();
            }
            var titulo = new Grid();
            titulo.Children.Add(b);
            titulo.Children.Add(superficie);
            titulo.Children.Add(alca);
            Canvas.SetZIndex(alca, 1);
            FrameworkElement celula = i < ColunasFixas ? CelulaFixa(titulo, i, g.Padding, titulo: true) : titulo;
            Grid.SetColumn(celula, i++);
            g.Children.Add(celula);
        }
        FixarColunas();
    }

    (string Chave, int Indice, double X)? origemMovimento;
    readonly List<(FrameworkElement Celula, int Coluna, int Camada)> celulasEmMovimento = [];
    readonly List<(int Coluna, Rect Limites, int Camada)> destinosMovimento = [];
    float[] deslocamentosColunas = [];

    float DeslocamentoColuna(int coluna) => coluna < deslocamentosColunas.Length ? deslocamentosColunas[coluna] : 0;

    static void PosicionarNoArraste(FrameworkElement celula, double rolagem, float deslocamento)
    {
        // Nas fixas o RenderTransform já compensa a rolagem. O WinUI não permite
        // aplicar UIElement.Translation ao mesmo elemento que usa RenderTransform.
        if (celula is Border { Tag: int, RenderTransform: TranslateTransform fixa })
            fixa.X = rolagem + deslocamento;
        else
            celula.Translation = celula.Translation with { X = deslocamento };
    }

    void EncerrarArraste()
    {
        bool arrastou = deslocamentosColunas.Length > 0;
        deslocamentosColunas = [];
        var rolagem = arrastou ? Ac.RolagemTabela.HorizontalOffset : 0;
        foreach (var (celula, _, camada) in celulasEmMovimento)
        {
            PosicionarNoArraste(celula, rolagem, 0);
            Canvas.SetZIndex(celula, camada);
        }
        celulasEmMovimento.Clear();
        destinosMovimento.Clear();
        origemMovimento = null;
        // Linhas montadas durante a rolagem podem ter recebido o deslocamento em FixarColunas.
        if (arrastou) FixarColunas();
    }

    void MostrarArraste(double x)
    {
        if (origemMovimento is not { } origem || (celulasEmMovimento.Count == 0 && Math.Abs(x - origem.X) < 5)) return;
        if (celulasEmMovimento.Count == 0)
        {
            deslocamentosColunas = new float[ColunasVisiveis.Count];
            foreach (var linha in linhasMontadas.Values.Select(l => l.Grade).Prepend(Ac.CabecalhoTabela))
                foreach (var celula in linha.Children.OfType<FrameworkElement>())
                {
                    var coluna = Grid.GetColumn(celula);
                    if (coluna >= ColunasVisiveis.Count) continue;
                    var camada = Canvas.GetZIndex(celula);
                    celulasEmMovimento.Add((celula, coluna, camada));
                    if (coluna == origem.Indice) Canvas.SetZIndex(celula, 4);
                }
        }
        var destino = destinosMovimento.FirstOrDefault(d => x >= d.Limites.Left && x <= d.Limites.Right);
        var alvo = destino.Limites.Width > 0 ? destino.Coluna : origem.Indice;
        float largura = (float)(Ac.CabecalhoTabela.ColumnDefinitions[origem.Indice].ActualWidth + Ac.CabecalhoTabela.ColumnSpacing);
        for (int coluna = 0; coluna < deslocamentosColunas.Length; coluna++)
            deslocamentosColunas[coluna] = coluna == origem.Indice ? (float)(x - origem.X)
                : coluna > origem.Indice && coluna <= alvo ? -largura
                : coluna < origem.Indice && coluna >= alvo ? largura : 0;
        var rolagem = Ac.RolagemTabela.HorizontalOffset;
        foreach (var (celula, coluna, _) in celulasEmMovimento)
            PosicionarNoArraste(celula, rolagem, DeslocamentoColuna(coluna));
    }

    void ConfigurarMovimento(CabecalhoMovel superficie, Button botao, Coluna coluna, int indice)
    {
        superficie.InicioDoArraste += ponto =>
        {
            EncerrarArraste();
            origemMovimento = (ChaveColunaAjustes(coluna), indice, ponto.X);
            foreach (var celula in Ac.CabecalhoTabela.Children.OfType<FrameworkElement>().OrderByDescending(c => Canvas.GetZIndex(c)))
            {
                var limites = celula.TransformToVisual(null).TransformBounds(new Rect(0, 0, celula.ActualWidth, celula.ActualHeight));
                destinosMovimento.Add((Grid.GetColumn(celula), limites, Canvas.GetZIndex(celula)));
            }
        };
        superficie.MovendoColuna += MostrarArraste;
        superficie.ArrasteCancelado += EncerrarArraste;
        superficie.SoltouColuna += ponto =>
        {
            var origem = origemMovimento;
            var alvo = destinosMovimento.FirstOrDefault(d => d.Limites.Contains(ponto));
            EncerrarArraste();
            if (origem is { } inicio && Math.Abs(inicio.X - ponto.X) >= 5 && alvo.Limites.Width > 0)
                MoverColuna(inicio.Chave, alvo.Coluna);
        };
        var menu = PartesDoMotor.CriarMenu();
        foreach (var (texto, alvo) in new[] { ("Mover para a esquerda", indice - 1), ("Mover para a direita", indice + 1) })
        {
            var item = new MenuFlyoutItem { Text = texto, IsEnabled = alvo >= 0 && alvo < ColunasVisiveis.Count };
            if (!item.IsEnabled) Dicas.Aplicar(item, texto, "", motivo: "A coluna já está neste extremo da tabela.");
            else Dicas.Aplicar(item, item.Text, "Desloca a coluna uma posição na tabela.");
            item.Click += (_, _) => MoverColuna(ChaveColunaAjustes(coluna), alvo);
            menu.Items.Add(item);
        }
        botao.ContextFlyout = menu;
        superficie.ContextFlyout = menu;
        if (Dicas.De(botao) is { } dica)
            Dicas.Aplicar(superficie, dica.Titulo, dica.Descricao + " Arraste o título para mover a coluna.");
    }

    void MoverColuna(string chave, int destino)
    {
        var ordem = ColunasVisiveis.Select(ChaveColunaAjustes).ToList();
        if (destino < 0 || destino >= ordem.Count || ordem[destino] == chave || !ordem.Remove(chave)) return;
        ordem.Insert(destino, chave);
        ajustes.DefinirOrdemAcompanhamento(ordem);
        SalvarAjustes();
        RefazerTabela();
    }

    void AplicarLargura(int indice, double largura)
    {
        if (indice >= Ac.CabecalhoTabela.ColumnDefinitions.Count) return;
        var antes = Ac.CabecalhoTabela.ColumnDefinitions[indice].Width.Value;
        if (Math.Abs(antes - largura) < 0.5) return;
        var nova = new GridLength(largura);
        Ac.CabecalhoTabela.ColumnDefinitions[indice].Width = nova;
        Ac.Tabela.Width += largura - antes;
        foreach (var linha in linhasMontadas.Values)
            if (indice < linha.Grade.ColumnDefinitions.Count)
                linha.Grade.ColumnDefinitions[indice].Width = nova;
    }

    // ---------- escolher as colunas (botão "Colunas") ----------

    MenuFlyoutItem? restaurarLargurasAcompanhamento;

    // Arrastar a alça altera só as larguras. O menu existente precisa acompanhar a primeira mudança e o último duplo clique.
    void AtualizarRestauracaoDeLarguras()
    {
        if (restaurarLargurasAcompanhamento is not { } item) return;
        item.IsEnabled = ajustes.AcompanhamentoLarguras.Count > 0;
        Dicas.Aplicar(item, item.Text, "Volta às larguras iniciais de todas as colunas.",
            motivo: item.IsEnabled ? null : "As colunas já estão com as larguras padrão.");
    }

    /// <summary>Uma marca por coluna da planilha: desmarcar tira a coluna da tabela (lembrado nos Ajustes). Processo não sai; colunas
    /// vazias em todos os processos ficam desativadas ("sem dados"). No fim, "Mostrar todas" e "Larguras padrão".</summary>
    void MontarMenuColunas(PlanilhaLida p, IReadOnlyCollection<Coluna> vazias)
    {
        var menu = Ac.MenuColunas;
        menu.Items.Clear();
        foreach (var c in p.Colunas)
        {
            var nome = c.Chave == ChaveColuna.Aprovacao ? "Aprovação" : c.Titulo;
            var vazia = vazias.Contains(c);
            var item = new ToggleMenuFlyoutItem
            {
                Text = vazia ? nome + " (sem dados)" : nome,
                IsChecked = ColunasVisiveis.Contains(c),
                IsEnabled = c.Chave != ChaveColuna.Processo,
            };
            if (!item.IsEnabled) Dicas.Aplicar(item, nome, "", motivo: "A coluna Processo precisa permanecer visível.");
            else Dicas.Aplicar(item, item.Text, "Mostra ou oculta esta coluna da tabela.");
            var col = c;
            item.Click += (_, _) =>
            {
                var chave = ChaveColunaAjustes(col);
                ajustes.AcompanhamentoColunasOcultas.Remove(chave);
                ajustes.AcompanhamentoColunasExibidas.Remove(chave);
                if (item.IsChecked) ajustes.AcompanhamentoColunasExibidas.Add(chave);
                if (!item.IsChecked) ajustes.AcompanhamentoColunasOcultas.Add(chave);
                SalvarAjustes();
                RefazerTabela();
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        var todas = new MenuFlyoutItem { Text = "Mostrar todas", IsEnabled = ColunasVisiveis.Count < p.Colunas.Count };
        if (!todas.IsEnabled) Dicas.Aplicar(todas, todas.Text, "", motivo: "Todas as colunas já estão visíveis.");
        else Dicas.Aplicar(todas, todas.Text, "Exibe também as colunas ocultas ou sem dados.");
        todas.Click += (_, _) => { ajustes.AcompanhamentoColunasExibidas.Clear(); ajustes.AcompanhamentoColunasExibidas.AddRange(p.Colunas.Select(ChaveColunaAjustes)); ajustes.AcompanhamentoColunasOcultas.Clear(); SalvarAjustes(); RefazerTabela(); };
        menu.Items.Add(todas);
        var padrao = restaurarLargurasAcompanhamento = new MenuFlyoutItem { Text = "Restaurar larguras" };
        AtualizarRestauracaoDeLarguras();
        padrao.Click += (_, _) => { ajustes.AcompanhamentoLarguras.Clear(); SalvarAjustes(); RefazerTabela(); };
        menu.Items.Add(padrao);
        var restaurar = new MenuFlyoutItem { Text = "Restaurar ordem", IsEnabled = ajustes.AcompanhamentoColunasOrdem.Count > 0 };
        if (!restaurar.IsEnabled) Dicas.Aplicar(restaurar, restaurar.Text, "", motivo: "As colunas já estão na ordem padrão.");
        else Dicas.Aplicar(restaurar, restaurar.Text, "Volta à sequência original das colunas.");
        restaurar.Click += (_, _) => { ajustes.DefinirOrdemAcompanhamento([]); SalvarAjustes(); RefazerTabela(); };
        menu.Items.Add(restaurar);
        var ocultas = p.Colunas.Count(c => !vazias.Contains(c) && c.Chave != ChaveColuna.Processo && ajustes.AcompanhamentoColunasOcultas.Contains(ChaveColunaAjustes(c)));
        Ac.TextoColunas.Text = ocultas == 0 ? "Colunas" : $"Colunas ({ocultas} oculta{(ocultas == 1 ? "" : "s")})";
    }

    void RefazerTabela()
    {
        if (planilha is not { } p) return;
        CalcularColunasVisiveis(p);
        MontarCabecalho();
        PreencherLista();
    }

    bool PassaNoFiltro(LinhaAc l, string busca, string numero)
    {
        if (filtroStatus.Count > 0 && !filtroStatus.Contains(Planilha.Normal(l.Status))) return false;
        if (filtroPrioridade.Count > 0 && !filtroPrioridade.Contains(Planilha.Normal(l.Texto(ChaveColuna.Prioridade)))) return false;
        if (filtroAprovacao.Count > 0 && !filtroAprovacao.Contains(Planilha.Normal(l.Aprovacao))) return false;
        if (filtroProfissional.Count > 0 && !filtroProfissional.Contains(Planilha.Normal(l.Texto(ChaveColuna.Profissional)))) return false;
        if (busca.Length == 0) return true;
        return TextoDeBusca(planilha!, l).Contains(busca, StringComparison.Ordinal)
            || Planilha.Normal(l.ProcessoNormalizado).Contains(numero, StringComparison.Ordinal);
    }

    Func<LinhaAc, IComparable> ChaveDeOrdenacao(PlanilhaLida p)
    {
        var c = ordemChave is { } k ? p.Coluna(k) : p.Colunas.FirstOrDefault(x => x.Indice == ordemIndice);
        if (c is null) return l => l.Linha;
        if (c.Chave == ChaveColuna.Processo) return l => Planilha.OrdemProcesso(l.ProcessoNormalizado);
        if (c.Chave == ChaveColuna.DiasSemAtualizacao)
        {
            var hoje = DateTime.Today;
            return l => l.Dias(hoje) ?? int.MinValue;
        }
        if (c.Tipo == TipoColuna.Data) return l => Planilha.ComoData(l.Celula(c.Indice)) ?? DateTime.MinValue;
        if (c.Tipo == TipoColuna.Numero) return l => l.Celula(c.Indice).Numero ?? double.MinValue;
        if (c.Tipo == TipoColuna.Lista && c.Opcoes.Count > 0)
        {
            var indices = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < c.Opcoes.Count; i++) indices.TryAdd(Planilha.Normal(c.Opcoes[i]), i);
            return l => indices.GetValueOrDefault(Planilha.Normal(l.Celula(c.Indice).Texto), int.MaxValue);
        }
        return l => Planilha.Normal(p.TextoDe(l, c));
    }

    void PreencherLista()
    {
        if (planilha is not { } p) return;
        // A busca normalizada uma vez por lista (antes, uma vez por linha).
        esperaBusca.Stop();
        ultimaBuscaAplicada = Ac.CaixaBusca.Text;
        var busca = Planilha.Normal(ultimaBuscaAplicada);
        var numero = busca.Replace(" ", "");
        var filtrados = p.Linhas.Where(l => PassaNoFiltro(l, busca, numero));
        var chave = ChaveDeOrdenacao(p);
        var novos = (ordemDecrescente ? filtrados.OrderByDescending(chave) : filtrados.OrderBy(chave)).ThenBy(l => l.Linha).ToList();
        var escolhido = p.Reencontrar(LinhaEscolhida);
        if (Ac.Lista.ItemsSource is not null && linhasMontadas.Values.All(l => l.MesmasColunas(ColunasVisiveis)) &&
            processosNaTela.SequenceEqual(novos))
        {
            // A troca da fonte descarta até os contêineres da reserva. Com os mesmos processos e ordem,
            // atualize apenas as linhas montadas. Nova aba ou personalização recria a estrutura.
            foreach (var (item, linha) in linhasMontadas.ToArray())
                PrepararLinhaDaTabela(item, linha.Grade.Tag as LinhaAc);
        }
        else
        {
            DesvincularLinhasDaTabela();
            processosNaTela = novos;
            Ac.Lista.ItemsSource = processosNaTela;
        }
        Ac.Lista.SelectedItem = escolhido is not null && processosNaTela.Contains(escolhido) ? escolhido : null;
        var filtros = filtroStatus.Count + filtroPrioridade.Count + filtroAprovacao.Count + filtroProfissional.Count;
        Ac.StatusRapido.Content = filtroStatus.Count switch
        {
            0 => "Todos os status",
            1 => Titulo(p.OpcoesDeFiltro(ChaveColuna.Status).FirstOrDefault(v => filtroStatus.Contains(Planilha.Normal(v))) ?? filtroStatus.First()),
            _ => $"{filtroStatus.Count} status",
        };
        foreach (var item in Ac.MenuStatusRapido.Items.OfType<ToggleMenuFlyoutItem>())
            item.IsChecked = ReferenceEquals(item, Ac.MenuStatusRapido.Items[0]) ? filtroStatus.Count == 0 : filtroStatus.Contains(Planilha.Normal(item.Text));
        Ac.TextoFiltrar.Text = filtros == 0 ? "Filtrar" : $"Filtrar ({filtros})";
        var ultima = p.Linhas.Select(l => l.Atualizacao).Where(d => d is not null).DefaultIfEmpty(null).Max();
        static string Processos(int n) => n == 1 ? "1 processo" : $"{n} processos";
        var mostrando = processosNaTela.Count == p.Linhas.Count ? Processos(p.Linhas.Count) : $"{processosNaTela.Count} de {Processos(p.Linhas.Count)}";
        Ac.TextoContagem.Text = mostrando;
        Ac.Rodape.Text = (ultima is { } u ? $"Última atualização em {u:dd/MM/yyyy}  •  " : "") + $"Planilha lida às {p.LidoEm:HH:mm} (aba {p.Aba})"
            + (colunasEscondidas.Count == 0 ? "" : $"  •  Colunas sem dados, fora da tabela: {string.Join(", ", colunasEscondidas)}");
        ToolTipService.SetToolTip(Ac.Rodape, Ac.Rodape.Text + Environment.NewLine + p.Caminho);
        // Sem nenhuma linha (planilha vazia ou filtros): a frase e a saída ficam na área da tabela.
        var semFiltro = filtros == 0 && Ac.CaixaBusca.Text.Length == 0;
        Ac.SemResultado.Visibility = processosNaTela.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Ac.TextoSemResultado.Text = p.Linhas.Count == 0 ? "A planilha ainda não tem processos. Use \"Novo processo\" para acrescentar o primeiro." : "Nenhum processo com esses filtros.";
        Ac.BotaoLimparFiltros.Visibility = p.Linhas.Count > 0 && !semFiltro ? Visibility.Visible : Visibility.Collapsed;
        FixarColunas();
    }

    // O Border do DataTemplate acompanha o contêiner do ListView. Ele guarda somente os controles
    // da linha, tanto na tela como na fila de reciclagem. Uma linha da planilha mantém a planilha
    // inteira viva, por isso só os controles em uso podem referenciá-la.
    sealed class LinhaDaTabela(IReadOnlyList<Coluna> colunas, bool editavel, bool temNumero)
    {
        public readonly Grid Grade = new() { Style = Estilo("PmvniLinhaProcesso"), MinHeight = 48 };
        public readonly CelulaDaTabela[] Celulas = new CelulaDaTabela[colunas.Count];
        public readonly List<Border> Fixas = [];
        public readonly Button Mais = new()
        {
            Content = new FontIcon { Glyph = Glifos.MaisOpcoes, Style = Estilo("PmvniIconeAcao") },
            Style = Estilo("PmvniBarraButtonStyle"), Padding = MotorInterface.SemRecuo,
            Width = MotorInterface.Altura, Height = MotorInterface.Altura,
        };
        public Button? Editar;
        public (bool Escuro, bool AltoContraste) Tema;
        public bool MesmasColunas(IReadOnlyList<Coluna> atuais) => ReferenceEquals(colunas, atuais);

        public bool Compativel(IReadOnlyList<Coluna> atuais, bool podeEditar, bool numero) =>
            editavel == podeEditar && temNumero == numero &&
            (MesmasColunas(atuais) || colunas.SequenceEqual(atuais));

        public void Vincular(LinhaAc? linha)
        {
            Grade.Tag = Mais.Tag = linha;
            if (Editar is not null) Editar.Tag = linha;
        }
    }

    sealed class CelulaDaTabela(TextBlock texto, Border? selo = null, Run? numero = null, Run? ano = null)
    {
        public readonly TextBlock Texto = texto;
        public readonly Border? Selo = selo;
        public readonly Run? Numero = numero;
        public readonly Run? Ano = ano;
        public string? Valor;
    }

    void DesvincularLinhasDaTabela()
    {
        foreach (var linha in linhasMontadas.Values) linha.Vincular(null);
        linhasMontadas.Clear();
        celulasFixas.RemoveWhere(b => !ReferenceEquals(b.Parent, Ac.CabecalhoTabela));
    }

    void PrepararLinhaDaTabela(SelectorItem item, LinhaAc? processo)
    {
        if (linhasMontadas.Remove(item, out var anterior))
        {
            anterior.Vincular(null);
            foreach (var fixa in anterior.Fixas) celulasFixas.Remove(fixa);
        }
        if (processo is null || planilha is not { } p || item.ContentTemplateRoot is not Border host)
        {
            AutomationProperties.SetName(item, "");
            return;
        }

        var editavel = PodeEditarPlanilha(p);
        var temNumero = processo.Processo.Length > 0;
        if (host.Tag is not LinhaDaTabela linha || !linha.Compativel(ColunasVisiveis, editavel, temNumero))
        {
            linha = CriarLinhaDaTabela(editavel, temNumero);
            host.Tag = linha;
            host.Child = linha.Grade;
        }
        linha.Vincular(processo);
        linhasMontadas.Add(item, linha);
        foreach (var fixa in linha.Fixas) celulasFixas.Add(fixa);
        var tema = (Escuro, acessibilidadeConsulta.HighContrast);
        for (int i = 0; i < linha.Celulas.Length; i++)
        {
            // Uma coluna pode ter mudado de largura enquanto a linha estava fora da tela.
            var largura = Ac.CabecalhoTabela.ColumnDefinitions[i].Width;
            var definicao = linha.Grade.ColumnDefinitions[i];
            if (definicao.Width.Value != largura.Value) definicao.Width = largura;

            var coluna = ColunasVisiveis[i];
            var celula = linha.Celulas[i];
            var valor = p.TextoDe(processo, coluna);
            if (valor == celula.Valor && linha.Tema == tema && coluna.Chave != ChaveColuna.DiasSemAtualizacao) continue;
            AtualizarCelula(celula, coluna, valor);
            if (coluna.Chave == ChaveColuna.DiasSemAtualizacao && processo.DiasCalculadosNoExcel && celula.Selo is { } selo)
                ToolTipService.SetToolTip(selo, valor.Length == 0
                    ? "O Excel ainda não salvou o resultado desta fórmula. Recalcule e salve a planilha no Excel."
                    : "Último resultado salvo pelo Excel. Para atualizar, recalcule e salve a planilha no Excel.");
            celula.Valor = valor;
        }
        linha.Tema = tema;
        AutomationProperties.SetName(item, NomeAcessivelDaLinha(processo));
        AutomationProperties.SetName(linha.Mais, "Mais ações do processo " + processo.Processo);
        if (linha.Editar is { } abrir) AutomationProperties.SetName(abrir, "Editar processo " + processo.Processo);
        // Também ao voltar à origem: a linha reciclada pode ainda ter a translação e o fundo opaco.
        if (linha.Fixas.Count > 0) FixarColunas(apenas: linha.Grade);
    }

    LinhaDaTabela CriarLinhaDaTabela(bool editavel, bool temNumero)
    {
        var linha = new LinhaDaTabela(ColunasVisiveis, editavel, temNumero);
        var g = linha.Grade;
        DefinirColunas(g);
        var i = 0;
        foreach (var c in ColunasVisiveis)
        {
            FrameworkElement el;
            if (c.Chave == ChaveColuna.Processo && temNumero)
            {
                var rotulo = new TextBlock { Style = Estilo("PmvniNumeroProcesso"), MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis };
                var numero = new Run { FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
                var ano = new Run { FontSize = 14 };
                rotulo.Inlines.Add(numero);
                rotulo.Inlines.Add(ano);
                var selo = new Border { Child = rotulo, Style = Estilo("PmvniSeloProcesso"), MinWidth = AlcaColuna.Minima, Padding=new(11,3,11,3),CornerRadius=new(16) };

                linha.Celulas[i] = new(rotulo, selo, numero, ano);
                el = selo;
                if (editavel)
                {
                    // O número oferece a ação ao Narrador. A linha continua sendo o ponto de tabulação.
                    var abrir = linha.Editar = new Button
                    {
                        Content = selo, Style = Estilo("PmvniComandoFaixa"), Padding = MotorInterface.SemRecuo, IsTabStop = false,
                    };
                    Pilulas.SetAdaptar(abrir, true);
                    abrir.Click += async (origem, _) =>
                    {
                        if (((Button)origem).Tag is not LinhaAc atual || planilha is not { } p ||
                            !PodeEditarPlanilha(p) || !p.Linhas.Contains(atual)) return;
                        Ac.Lista.SelectedItem = atual;
                        await EditarLinhaDoAcompanhamentoAsync(atual);
                    };
                    el = abrir;
                }
            }
            else if (c.Chave != ChaveColuna.Requerente && (c.Tipo == TipoColuna.Lista ||
                c.Chave is ChaveColuna.Status or ChaveColuna.Aprovacao or ChaveColuna.Prioridade or ChaveColuna.DiasSemAtualizacao))
            {
                var texto = TextoCelula("");
                var selo = new Border { Child = texto };
                Pilulas.SetAdaptar(selo, true);
                linha.Celulas[i] = new(texto, selo);
                el = selo;
            }
            else
            {
                var texto = TextoCelula("");
                texto.TextAlignment = Centralizada(c) ? TextAlignment.Center : TextAlignment.Left;
                linha.Celulas[i] = new(texto);
                el = texto;
            }
            el.VerticalAlignment = VerticalAlignment.Center;
            if (Centralizada(c)) el.HorizontalAlignment = HorizontalAlignment.Center;
            if (i < ColunasFixas)
            {
                var fixa = CelulaFixa(el, i, g.Padding);
                linha.Fixas.Add(fixa);
                el = fixa;
            }
            Grid.SetColumn(el, i++);
            g.Children.Add(el);
        }
        var mais = linha.Mais;
        Dicas.Aplicar(mais, "Mais ações", "Abre o menu do processo: pasta, edição, status e exclusão.");
        mais.Click += (origem, _) =>
        {
            if (origem is not Button { Tag: LinhaAc atual } botao) return;
            var menu = PartesDoMotor.CriarMenu();
            MontarMenuDoProcesso(menu, atual);
            menu.ShowAt(botao);
        };
        Grid.SetColumn(mais, i);
        g.Children.Add(mais);
        g.ContextRequested += (origem, e) =>
        {
            if (origem is not Grid { Tag: LinhaAc atual } grade) return;
            var menu = PartesDoMotor.CriarMenu();
            MontarMenuDoProcesso(menu, atual);
            if (e.TryGetPosition(grade, out var ponto)) menu.ShowAt(grade, new FlyoutShowOptions { Position = ponto });
            else menu.ShowAt(grade);
            e.Handled = true;
        };
        return linha;
    }

    double profundidadePilulasUI=.20;
    readonly List<Action<double>> ajustarPilulasUI=new();
    void AtualizarProfundidadeUI(double nivel){
        nivel=Math.Clamp(nivel,0,1);
        if(Math.Abs(nivel-profundidadePilulasUI)<.0001)return;
        profundidadePilulasUI=nivel;
        foreach(var ajustar in ajustarPilulasUI)ajustar(nivel);
    }
    readonly Dictionary<(Color,bool),(Brush fundo,Brush borda)> tintasPilulaUI=new();
    void RelevoDaPilulaUI(Border selo,Brush? fundo,bool vazia=false)
    {
        if(vazia || acessibilidadeConsulta.HighContrast){
            selo.ClearValue(Border.BackgroundProperty);
            selo.ClearValue(Border.BorderBrushProperty);
            return;
        }
        Color baseUI=fundo is SolidColorBrush p?p.Color:Hex(Escuro?"#34353A":"#E7E7EA")!.Value;
        if(!tintasPilulaUI.TryGetValue((baseUI,Escuro),out var tintas)){
            Color Tom(double f){
                byte Misturar(byte v)=>(byte)Math.Round(f>0?v+(255-v)*f:v*(1+f));
                return Color.FromArgb(255,Misturar(baseUI.R),Misturar(baseUI.G),Misturar(baseUI.B));
            }
            LinearGradientBrush Faixa(double neutro,params (double,double)[] pontos){
                var tinta=new LinearGradientBrush{StartPoint=new(.5,0),EndPoint=new(.5,1)};
                foreach(var (pos,_) in pontos)tinta.GradientStops.Add(new GradientStop{Offset=pos});
                void Atualizar(double nivel){
                    for(int i=0;i<pontos.Length;i++)
                        tinta.GradientStops[i].Color=Tom(neutro+(pontos[i].Item2-neutro)*nivel);
                }
                Atualizar(profundidadePilulasUI);
                ajustarPilulasUI.Add(Atualizar);
                return tinta;
            }
            tintas=(Faixa(0,(0,Escuro?.19:.88),(.065,Escuro?.058:.42),(.58,0),(1,Escuro?-.07:-.04)),
                    Faixa(Escuro?.064:-.057,(0,Escuro?.21:-.075),(.56,Escuro?.10:-.088),(1,Escuro?-.28:-.19)));
            tintasPilulaUI[(baseUI,Escuro)]=tintas;
        }
        selo.Background=tintas.fundo;
        selo.BorderBrush=tintas.borda;
    }

    void AtualizarCelula(CelulaDaTabela celula, Coluna coluna, string valor)
    {
        var texto = celula.Texto;
        if (celula.Numero is { } numero)
        {
            var barra = valor.LastIndexOf('/');
            numero.Text = barra > 0 ? valor[..barra] : valor;
            celula.Ano!.Text = barra > 0 ? valor[barra..] : "";
            RelevoDaPilulaUI(celula.Selo!,null);
            ToolTipService.SetToolTip(celula.Selo!, valor);
            return;
        }

        var vazia = valor.Length == 0;
        texto.Opacity = vazia ? .55 : 1;
        if (celula.Selo is { } selo)
        {
            // Uma etiqueta sem valor volta ao traço simples, sem as cores ou a dica da linha anterior.
            selo.Style = vazia ? null : Estilo("PmvniSeloNeutro");
            texto.Style = vazia ? null : Estilo("PmvniTextoLegenda");
            texto.TextAlignment = !vazia || Centralizada(coluna) ? TextAlignment.Center : TextAlignment.Left;
            texto.Text = vazia ? "—" : coluna.Chave switch
            {
                ChaveColuna.DiasSemAtualizacao => valor + (valor == "1" ? " dia" : " dias"),
                ChaveColuna.Status or ChaveColuna.Aprovacao or ChaveColuna.Prioridade => Titulo(valor),
                _ => valor,
            };
            var cor = vazia ? null : coluna.CorDe(valor, double.TryParse(valor, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null);
            if(!vazia && coluna.Chave==ChaveColuna.DiasSemAtualizacao && int.TryParse(valor,out var diasUI))
                cor=CoresDeEspera.Para(diasUI,coluna);
            if (CoresEtiqueta(cor) is { } cores)
            {
                RelevoDaPilulaUI(selo,cores.Fundo);
                texto.Foreground = cores.Texto;
            }
            else
            {
                RelevoDaPilulaUI(selo,null,vazia);
                texto.ClearValue(TextBlock.ForegroundProperty);
            }
            ToolTipService.SetToolTip(selo, vazia ? null : texto.Text);
            return;
        }

        if (coluna.Chave == ChaveColuna.Requerente)
        {
            texto.Style = vazia ? null : Estilo("PmvniRequerenteProcesso");
            texto.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;

            valor = Titulo(valor);
        }
        texto.Text = vazia ? "—" : valor;
        ToolTipService.SetToolTip(texto, valor.Length > 28 ? valor : null);
    }

    /// <summary>O menu da linha (botão '…' e botão direito) é montado só quando é pedido: antes, cada redesenho montava dois menus completos por linha.</summary>
    void MontarMenuDoProcesso(MenuFlyout m, LinhaAc l)
    {
        var podeEditar = planilha is { } p && PodeEditarPlanilha(p) && p.Linhas.Contains(l);
        var pasta = new MenuFlyoutItem { Text = "Abrir pasta", Icon = new FontIcon { Glyph = Glifos.AbrirPasta, Style = (Microsoft.UI.Xaml.Style)Microsoft.UI.Xaml.Application.Current.Resources["PmvniIconeAcao"] } };
        Dicas.Aplicar(pasta, pasta.Text, "Abre a pasta deste processo no Explorador.");
        pasta.Click += (_, _) => AbrirPastaDoProcesso(l);
        m.Items.Add(pasta);
        m.Items.Add(new MenuFlyoutSeparator());
        var editar = new MenuFlyoutItem { Text = "Editar processo…", Icon = new FontIcon { Glyph = Glifos.Editar, Style = (Microsoft.UI.Xaml.Style)Microsoft.UI.Xaml.Application.Current.Resources["PmvniIconeAcao"] },
            KeyboardAcceleratorTextOverride = "Enter" };
        Dicas.Aplicar(editar, editar.Text, "Abre o formulário para alterar os dados deste processo.", "Enter");
        editar.IsEnabled = podeEditar;
        editar.Click += async (_, _) => await EditarLinhaDoAcompanhamentoAsync(l);
        m.Items.Add(editar);
        void Submenu(ChaveColuna k, string titulo, string glifo)
        {
            if (planilha?.Coluna(k) is not { } c || planilha.CampoEditavel(c, l) is not { } campo) return;
            var sub = new MenuFlyoutSubItem { Text = titulo, Icon = new FontIcon { Glyph = glifo, Style = (Microsoft.UI.Xaml.Style)Microsoft.UI.Xaml.Application.Current.Resources["PmvniIconeAcao"] } };
            Dicas.Aplicar(sub, sub.Text, $"Mostra as opções do campo {c.Titulo} para este processo.");
            var opcoes = campo.Tipo == TipoColuna.Lista ? campo.Opcoes : planilha.Opcoes(k);
            foreach (var op in opcoes.Concat(k == ChaveColuna.Aprovacao ? [""] : []))
            {
                var item = new ToggleMenuFlyoutItem { Text = op.Length == 0 ? "Sem decisão" : op, IsChecked = string.Equals(Planilha.Normal(l.Texto(k)), Planilha.Normal(op), StringComparison.Ordinal) };
                Dicas.Aplicar(item, item.Text, op.Length == 0 ? "Limpa a decisão de aprovação deste processo." : $"Atualiza o campo {c.Titulo} deste processo na planilha.");
                var valor = op;
                item.Click += async (_, _) => await MudarCampoAsync(l, c, valor);
                sub.Items.Add(item);
            }
            sub.IsEnabled = podeEditar && sub.Items.Count > 0;
            m.Items.Add(sub);
        }
        Submenu(ChaveColuna.Status, "Alterar status", Glifos.Situacao);
        Submenu(ChaveColuna.Aprovacao, "Alterar aprovação", Glifos.Conferir);
        Submenu(ChaveColuna.Prioridade, "Alterar prioridade", Glifos.Avisos);
        m.Items.Add(new MenuFlyoutSeparator());
        var copiar = new MenuFlyoutItem { Text = "Copiar número", Icon = new FontIcon { Glyph = Glifos.Copiar, Style = (Microsoft.UI.Xaml.Style)Microsoft.UI.Xaml.Application.Current.Resources["PmvniIconeAcao"] } };
        Dicas.Aplicar(copiar, copiar.Text, "Copia o número do processo para a área de transferência.");
        copiar.Click += (_, _) =>
        {
            if (!AreaTransferencia.Copiar(l.ProcessoNormalizado))
                MostrarAvisoAcompanhamento(InfoBarSeverity.Warning, "O número não foi copiado", "A área de transferência está ocupada. Tente novamente.");
        };
        m.Items.Add(copiar);
        m.Items.Add(new MenuFlyoutSeparator());
        var excluir = new MenuFlyoutItem { Text = "Excluir da planilha…", Icon = new FontIcon { Glyph = Glifos.Excluir, Style = (Microsoft.UI.Xaml.Style)Microsoft.UI.Xaml.Application.Current.Resources["PmvniIconeAcao"] },
            KeyboardAcceleratorTextOverride = "Del" };
        Dicas.Aplicar(excluir, excluir.Text, "Pede confirmação para remover este processo da planilha.", "Del");
        excluir.IsEnabled = podeEditar && planilha?.Protegida != true;
        excluir.Click += async (_, _) => await ExcluirProcessoAsync(l);
        m.Items.Add(excluir);
    }

    void MontarFiltros()
    {
        if (planilha is not { } p) return;
        var painel = Ac.PainelFiltros;
        painel.Children.Clear();
        void Grupo(string titulo, IEnumerable<string> opcoes, HashSet<string> marcados)
        {
            var lista = Planilha.OpcoesUnicas(opcoes);
            if (lista.Count == 0) return;
            painel.Children.Add(new TextBlock { Text = titulo, Style = (Style)Application.Current.Resources["PmvniPainelRotulo"], Margin = new Thickness(0, painel.Children.Count == 0 ? 0 : 10, 0, 2) });
            foreach (var o in lista)
            {
                var chave = Planilha.Normal(o);
                var cb = new CheckBox { Content = o, IsChecked = marcados.Contains(chave), MinHeight = 28, Padding = MotorInterface.RecuoOpcao };
                cb.Checked += (_, _) => { marcados.Add(chave); MostrarResumo(); PreencherLista(); };
                cb.Unchecked += (_, _) => { marcados.Remove(chave); MostrarResumo(); PreencherLista(); };
                painel.Children.Add(cb);
            }
        }
        Ac.MenuStatusRapido.Items.Clear();
        void SelecionarStatus(string? valor)
        {
            filtroStatus.Clear();
            if (valor is not null) filtroStatus.Add(Planilha.Normal(valor));
            MostrarResumo();
            MontarFiltros();
            PreencherLista();
        }
        var todos = new ToggleMenuFlyoutItem { Text = "Todos os status", IsChecked = filtroStatus.Count == 0 };
        Dicas.Aplicar(todos, todos.Text, "Remove o filtro de status e mantém os outros filtros.");
        todos.Click += (_, _) => SelecionarStatus(null);
        Ac.MenuStatusRapido.Items.Add(todos);
        var status = p.OpcoesDeFiltro(ChaveColuna.Status);
        foreach (var valor in status)
        {
            var opcao = new ToggleMenuFlyoutItem { Text = Titulo(valor), IsChecked = filtroStatus.Contains(Planilha.Normal(valor)) };
            Dicas.Aplicar(opcao, opcao.Text, "Mostra apenas os processos com este status.");
            opcao.Click += (_, _) => SelecionarStatus(valor);
            Ac.MenuStatusRapido.Items.Add(opcao);
        }
        Grupo("Status", status, filtroStatus);
        Grupo("Prioridade", p.OpcoesDeFiltro(ChaveColuna.Prioridade), filtroPrioridade);
        Grupo("Aprovação", p.OpcoesDeFiltro(ChaveColuna.Aprovacao), filtroAprovacao);
        Grupo("Profissional", p.Linhas.Select(l => l.Texto(ChaveColuna.Profissional)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase), filtroProfissional);
        var limpar = new Button { Content = "Limpar filtros", Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
        IconeDeAcao.SetGlifo(limpar, Glifos.Limpar);
        Dicas.Aplicar(limpar, "Limpar filtros", "Limpa a pesquisa e remove os filtros da tabela.");
        limpar.Click += (_, _) => LimparFiltrosAcompanhamento();
        painel.Children.Add(limpar);
    }

    void AtualizarComandosDoAcompanhamento()
    {
        if (acompanhamentoCriado is null) return;
        var tem = !string.IsNullOrWhiteSpace(ajustes.PlanilhaAcompanhamento);
        var lida = planilha is not null;
        var selecionada = LinhaEscolhida is not null;
        foreach (var id in Faixas.IdsAcompanhamento)
            Faixa.Habilitar(id, Faixas.HabilitarAcompanhamento(id, tem, lida, selecionada, planilha?.AbaPedidaAusente == true));
        Faixa.DefinirDica(ComandosApp.AcompanhamentoDetectar, !lida ? "Escolha a planilha de acompanhamento primeiro."
            : planilha!.AbaPedidaAusente ? "Escolha uma aba disponível para gravar os dados."
            : "Preenche local, profissional e inscrição em branco com dados dos relatórios, da consulta QGIS, do BCI e das pranchas.");
        Ac.BotaoExportar.IsEnabled = lida;
        Ac.BotaoFiltrar.IsEnabled = lida;
        Ac.BotaoColunas.IsEnabled = lida;
        Ac.BotaoResumo.IsEnabled = lida;
        Ac.Lista.IsItemClickEnabled = planilha is { } p && PodeEditarPlanilha(p);
        const string semPlanilha = "Abra uma planilha de acompanhamento.";
        Dicas.Aplicar(Ac.BotaoExportar, "Exportar", "Abre as opções de exportação e cópia da lista filtrada.",
            motivo: lida ? null : semPlanilha);
        Dicas.Aplicar(Ac.BotaoFiltrar, "Filtrar", "Escolhe os filtros detalhados da tabela.",
            motivo: lida ? null : semPlanilha);
    }

    void MostrarAvisoAcompanhamento(InfoBarSeverity s, string titulo, string mensagem, ButtonBase? acao = null)
    {
        var b = Ac.Aviso;
        b.Severity = s;
        b.Title = titulo;
        b.Message = mensagem;
        b.ActionButton = acao;
        b.AbrirAviso();
    }

    // ---------- gravar na planilha ----------

    /// <summary>Uma alteração que ainda não entrou na planilha (presa no Excel, ou um erro passageiro de disco/OneDrive): fica numa fila
    /// guardada em disco, com aviso fixo, e é gravada quando der (releitura, a cada 15 s ou no "Tentar de novo"). <see cref="Aba"/> é a aba
    /// em que foi feita (trocar de aba depois não a leva para outra). <see cref="NovaColuna"/>: o título da coluna a criar antes (a da inscrição).</summary>
    sealed record PendentePlanilha(IReadOnlyList<Alteracao> Alteracoes, string Descricao, string? Aba, string? NovaColuna,
        IReadOnlyDictionary<int, string>? CabecalhosOriginais);

    readonly List<PendentePlanilha> pendentesPlanilha = [];
    readonly SemaphoreSlim filaPlanilha = new(1, 1);
    readonly SemaphoreSlim filaAlteracoesPlanilha = new(1, 1);
    int gravacoesSolicitadas;
    bool HaGravacoesDaPlanilha => gravacoesSolicitadas > 0 || pendentesPlanilha.Count > 0;
    bool pendenciasSemCopia;
    bool GravacaoDaPlanilhaEmCurso => gravacoesSolicitadas > 0 || tentandoPendentes;
    bool ConferirPlanilhaAoFechar => GravacaoDaPlanilhaEmCurso || pendenciasSemCopia;
    TaskCompletionSource? fimGravacoesDaPlanilha;
    DispatcherTimer? tentarPendentes;
    string? motivoPendentes;
    ConflitoCelulaException? conflitoCelula;

    static string ArquivoPendentes => Path.Combine(PastaDados.Raiz, "acompanhamento", "pendentes.json");

    // Um clique na tabela e as novas tentativas automáticas trabalham fora da fila de comandos.
    // Aguarde também a atualização da cópia local, inclusive a retirada de pedidos já gravados.
    void ConcluirEsperaDaPlanilha()
    {
        if (GravacaoDaPlanilhaEmCurso) return;
        fimGravacoesDaPlanilha?.TrySetResult();
        fimGravacoesDaPlanilha = null;
    }

    async Task<bool> PodeFecharComPlanilhaAsync()
    {
        if (GravacaoDaPlanilhaEmCurso)
            MostrarMensagem(InfoBarSeverity.Informational, "Aguarde", "O Editor está concluindo a gravação do Acompanhamento antes de fechar.");
        while (GravacaoDaPlanilhaEmCurso)
            await (fimGravacoesDaPlanilha ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        if (!pendenciasSemCopia) return true;
        GuardarPendentes();
        MostrarPendentes();
        if (!pendenciasSemCopia) return true;

        var fila = pendentesPlanilha.ToArray();
        var aviso = fila.Length == 0
            ? "Não foi possível remover a cópia local de alterações já resolvidas. Se fechar agora, o Editor poderá tentar gravá-las de novo na próxima abertura."
            : "Não foi possível guardar a fila de gravação do Acompanhamento neste computador. Se fechar agora, você poderá perder alterações que ainda não entraram na planilha.";
        return await Perguntas.Atual.ConfirmarAsync("Fechar com pendências no Acompanhamento?", aviso, "Fechar mesmo assim", "Voltar")
            && !GravacaoDaPlanilhaEmCurso && fila.SequenceEqual(pendentesPlanilha);
    }

    bool PodeEditarPlanilha(PlanilhaLida p) =>
        !fechada && !p.AbaPedidaAusente && planilha is { AbaPedidaAusente: false } atual &&
        p.Aba == atual.Aba && p.Aba == ajustes.PlanilhaAba &&
        string.Equals(p.Caminho, atual.Caminho, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(p.Caminho, ajustes.PlanilhaAcompanhamento, StringComparison.OrdinalIgnoreCase);

    void LimparContextoDaPlanilha()
    {
        detectados.Clear();
        notasAguardando.Clear();
        Ac.Lista.SelectedItem = null;
    }

    /// <summary>Grava na planilha (uma gravação por vez) e relê. Presa no Excel ou com erro passageiro: a alteração vai para a fila de
    /// pendentes (nunca se perde por fechar um aviso). Só um conflito (a linha ou a aba sumiu da planilha) descarta, com aviso. Devolve as
    /// linhas gravadas ou null.</summary>
    async Task<IReadOnlyList<int>?> GravarNaPlanilhaAsync(IReadOnlyList<Alteracao> alteracoes, string sucesso, string? novaColuna = null,
        PlanilhaLida? origem = null)
    {
        if (alteracoes.Count == 0 || fechada) return null;
        origem ??= planilha;
        if (origem is null || !PodeEditarPlanilha(origem))
        {
            MostrarAvisoAcompanhamento(InfoBarSeverity.Warning, "A alteração não foi gravada", "A planilha ou a aba mudou. Confira a seleção e tente de novo.");
            return null;
        }
        var pendente = new PendentePlanilha(alteracoes.Select(a => a.ComConferencia(origem)).ToArray(), sucesso, origem.Aba, novaColuna,
            origem.Colunas.ToDictionary(c => c.Indice, c => c.Titulo));
        // Decidir entre gravar e enfileirar faz parte da mesma operação. Se o Excel estiver aberto,
        // uma segunda edição deve aguardar a primeira entrar na fila antes de tentar gravar.
        gravacoesSolicitadas++;
        await filaAlteracoesPlanilha.WaitAsync();
        try { return await EnviarAlteracaoAsync(pendente); }
        finally { gravacoesSolicitadas--; filaAlteracoesPlanilha.Release(); ConcluirEsperaDaPlanilha(); }
    }

    async Task<IReadOnlyList<int>?> EnviarAlteracaoAsync(PendentePlanilha pendente)
    {
        // Com algo na fila, a ordem importa: a nova entra atrás e a fila é tentada inteira.
        if (pendentesPlanilha.Count > 0)
        {
            pendentesPlanilha.Add(pendente);
            GuardarPendentes();
            MostrarPendentes();
            await GravarPendentesAsync(manual: false);
            return null;
        }
        var (resultado, linhas, motivo) = await GravarUmaAsync(pendente, avisar: true);
        if (resultado == ResultadoGravacao.Descartada && motivo is not null)
            MostrarAvisoAcompanhamento(InfoBarSeverity.Warning, "A alteração não entrou na planilha", pendente.Descricao + ": " + motivo);
        if (resultado is ResultadoGravacao.EmUso or ResultadoGravacao.Erro or ResultadoGravacao.Revisar)
        {
            motivoPendentes = motivo;
            pendentesPlanilha.Add(pendente);
            GuardarPendentes();
            MostrarPendentes();
        }
        return linhas;
    }

    /// <summary>Gravou; EmUso (aberta em outro programa); Erro (passageiro ou não, a alteração fica na fila); Descartada (conflito).</summary>
    enum ResultadoGravacao { Gravou, EmUso, Erro, Revisar, Descartada }

    async Task<(ResultadoGravacao Resultado, IReadOnlyList<int>? Linhas, string? Motivo)> GravarUmaAsync(PendentePlanilha p, bool avisar)
    {
        if (ajustes.PlanilhaAcompanhamento is not { } caminho) return (ResultadoGravacao.Descartada, null, null);
        var abaAtual = ajustes.PlanilhaAba;
        await filaPlanilha.WaitAsync();
        Ac.Progresso.Visibility = Visibility.Visible;
        gravandoPlanilha = true;
        var relerDepois = false;
        try
        {
            GravacaoPlanilha gravada;
            try
            {
                gravada = await Task.Run(() => GravadorPlanilha.GravarConferindo(caminho, p.Alteracoes, PastaCopiasPlanilha, aba: p.Aba,
                    novaColuna: p.NovaColuna, cabecalhosOriginais: p.CabecalhosOriginais));
                gravouPlanilhaEm = DateTime.UtcNow;
            }
            catch (PlanilhaEmUsoException) // o aviso fixo já explica "aberta no Excel"
            {
                return (ResultadoGravacao.EmUso, null, null);
            }
            catch (ConflitoCelulaException e)
            {
                conflitoCelula = e;
                await CarregarPlanilhaNaFilaAsync();
                return (ResultadoGravacao.Revisar, null, null);
            }
            catch (ConflitoPlanilhaException e)
            {
                // A alteração não entrou: o aviso diz isso com todas as letras (antes só dizia que a planilha mudou).
                // Já está na fila das gravações: lê sem pedir a vez de novo.
                await CarregarPlanilhaNaFilaAsync();
                return (ResultadoGravacao.Descartada, null, e.Message);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
            {
                // A planilha não foi trocada (a versão nova é conferida num .tmp antes); a alteração fica na fila e as cópias de antes, na pasta
                // das cópias. Um erro passageiro (o OneDrive trocando o arquivo) passa na próxima tentativa.
                return (ResultadoGravacao.Erro, null, Erro(e));
            }
            catch (ArgumentException e)
            {
                // Valor que nunca cabe na planilha (caractere inválido no XML, por exemplo): repetir não resolve. Sai da fila com aviso em vez de
                // derrubar quem gravou ou travar as pendentes de trás a cada 15 s.
                RegistroErros.Gravar("acompanhamento.gravacao", e);
                return (ResultadoGravacao.Descartada, null, Erro(e));
            }
            // 2026-11-28 (auditoria APP-02): a releitura tem o próprio try. Antes, uma releitura que falhava devolvia Erro e a alteração, já
            // gravada, voltava à fila (um "Novo processo" virava linha duplicada). Gravou é Gravou; a releitura é tentada de novo logo depois.
            try
            {
                var versao = ++versaoPlanilha;
                var carimbo = Carimbo(caminho);
                var lida = await Task.Run(() => gravada.LerAtual(abaAtual));
                if (versao == versaoPlanilha && abaAtual == ajustes.PlanilhaAba &&
                    string.Equals(caminho, ajustes.PlanilhaAcompanhamento, StringComparison.OrdinalIgnoreCase))
                {
                    planilha = lida;
                    carimboPlanilha = carimbo;
                    MostrarPlanilha();
                    ConferirNotasAguardando();
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
            {
                RegistroErros.Gravar("acompanhamento.releitura", e);
                relerDepois = true;
            }
            if (avisar) MostrarAvisoAcompanhamento(InfoBarSeverity.Success, p.Descricao, $"Gravado na planilha às {DateTime.Now:HH:mm}.");
            return (ResultadoGravacao.Gravou, gravada.Linhas, null);
        }
        finally
        {
            gravandoPlanilha = false;
            Ac.Progresso.Visibility = Visibility.Collapsed;
            filaPlanilha.Release();
            if (relerDepois) AgendarReleitura();
        }
    }

    /// <summary>Tenta gravar a fila de pendentes, na ordem. Para na primeira que ainda não pôde ser gravada.</summary>
    async Task GravarPendentesAsync(bool manual)
    {
        if (tentandoPendentes || conflitoCelula is not null) return;
        tentandoPendentes = true;
        try { await GravarPendentesNaVezAsync(manual); }
        finally { tentandoPendentes = false; ConcluirEsperaDaPlanilha(); }
    }

    bool tentandoPendentes;

    async Task GravarPendentesNaVezAsync(bool manual)
    {
        var gravadas = 0;
        var descartadas = new List<string>();
        while (pendentesPlanilha.Count > 0)
        {
            var p = pendentesPlanilha[0];
            var (r, _, motivo) = await GravarUmaAsync(p, avisar: false);
            if (r is ResultadoGravacao.EmUso or ResultadoGravacao.Erro or ResultadoGravacao.Revisar) { motivoPendentes = motivo; break; }
            pendentesPlanilha.RemoveAt(0);
            GuardarPendentes();
            if (r == ResultadoGravacao.Gravou) gravadas++;
            else if (r == ResultadoGravacao.Descartada) descartadas.Add(p.Descricao + (motivo is null ? "" : ": " + motivo));
        }
        MostrarPendentes();
        // Conflito (linha apagada, aba renomeada): a alteração saiu da fila sem entrar na planilha, e o usuário precisa saber qual.
        if (descartadas.Count > 0)
            MostrarAvisoAcompanhamento(InfoBarSeverity.Warning,
                descartadas.Count == 1 ? "Uma alteração não entrou na planilha" : $"{descartadas.Count} alterações não entraram na planilha",
                string.Join("; ", descartadas.Take(3)) + (descartadas.Count > 3 ? "…" : ""));
        else if (pendentesPlanilha.Count == 0 && gravadas > 0)
            MostrarAvisoAcompanhamento(InfoBarSeverity.Success, gravadas == 1 ? "Alteração pendente gravada" : $"{gravadas} alterações pendentes gravadas", $"Gravado na planilha às {DateTime.Now:HH:mm}.");
        else if (manual && pendentesPlanilha.Count > 0 && conflitoCelula is null)
            MostrarAvisoAcompanhamento(InfoBarSeverity.Informational, "A planilha ainda não pôde ser gravada", motivoPendentes ?? "Feche-a no Excel; o app grava sozinho quando ela for liberada.");
    }

    Task<ContentDialogResult> PerguntarConflitoPlanilhaAsync(string mensagem, bool excluir)
    {
        var corpo = new TextBlock
        {
            Text = mensagem + "\n\nManter a planilha descarta toda esta edição pendente. As outras continuam na fila.",
            TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
        };
        var dialogo = new ContentDialog
        {
            XamlRoot = Raiz.XamlRoot, Title = "Confira a alteração pendente", Style = Estilo("PmvniDialogoAcrilico"),
            RequestedTheme = Raiz.ActualTheme, DefaultButton = ContentDialogButton.Close,
            Content = new ScrollViewer { Content = corpo, MaxHeight = Math.Max(120, Raiz.ActualHeight - 300) },
            PrimaryButtonText = excluir ? "Excluir linha" : "Usar edição",
            SecondaryButtonText = "Manter planilha", CloseButtonText = "Decidir depois",
        };
        return filaDialogos.MostrarAsync(dialogo, Glifos.Avisos);
    }

    async Task ConferirConflitoDaPlanilhaAsync()
    {
        if (conflitoCelula is not { } conflito || pendentesPlanilha.Count == 0 || tentandoPendentes) return;
        var p = pendentesPlanilha[0];
        var resposta = await PerguntarConflitoPlanilhaAsync(conflito.Message, p.Alteracoes.Any(a => a.Excluir));
        if (resposta == ContentDialogResult.None || fechada || !ReferenceEquals(conflitoCelula, conflito) ||
            !ReferenceEquals(pendentesPlanilha.FirstOrDefault(), p)) return;
        if (resposta == ContentDialogResult.Primary)
            pendentesPlanilha[0] = p with { Alteracoes = conflito.Confirmar(p.Alteracoes) };
        else
            pendentesPlanilha.RemoveAt(0);
        conflitoCelula = null;
        GuardarPendentes();
        MostrarPendentes();
        if (pendentesPlanilha.Count > 0) await GravarPendentesAsync(manual: true);
    }

    /// <summary>O aviso fixo das pendentes (não fecha no X nem numa releitura), com o motivo da última tentativa, e a nova tentativa a cada 15 s.</summary>
    void MostrarPendentes()
    {
        var n = pendentesPlanilha.Count;
        var b = Ac.AvisoPendentes;
        if (n == 0)
        {
            b.IsOpen = false;
            tentarPendentes?.Stop();
            return;
        }
        // Situação sob controle (as alterações estão guardadas): aviso, não erro; a frase não manda "tentar de novo" e "esperar" ao mesmo tempo.
        b.Severity = InfoBarSeverity.Warning;
        b.Title = n == 1 ? "1 alteração aguardando gravação" : $"{n} alterações aguardando gravação";
        if (conflitoCelula is not null)
        {
            tentarPendentes?.Stop();
            b.Message = "Há valores diferentes na planilha. A gravação aguarda sua decisão." +
                (pendenciasSemCopia ? " A fila não pôde ser salva em disco. Mantenha o Editor aberto." : "");
            var conferir = new Button { Content = "Conferir alteração" };
            Dicas.Aplicar(conferir, "Conferir alteração", "Compara o que está na planilha com a edição que aguarda gravação.");
            conferir.Click += async (_, _) => await ConferirConflitoDaPlanilhaAsync();
            b.ActionButton = conferir;
            b.AbrirAviso();
            return;
        }
        b.Message = (motivoPendentes is { } motivo
                ? "A planilha não pôde ser gravada (" + motivo.TrimEnd('.') + "). O app tenta de novo a cada 15 segundos com o Acompanhamento em foco."
                : "A planilha está aberta em outro programa (provavelmente o Excel). Feche-a e volte ao Acompanhamento para gravar automaticamente.")
            + (pendenciasSemCopia
                ? " Não foi possível salvar a fila em disco. Mantenha o Editor aberto até gravar as alterações."
                : " As alterações estão guardadas. Até lá a tabela mostra os valores de antes.")
            + " Aguardando: "
            + string.Join("; ", pendentesPlanilha.Select(x => x.Descricao).Take(3)) + (n > 3 ? "…" : ".");
        var tentar = new Button { Content = "Gravar agora" };
        IconeDeAcao.SetGlifo(tentar, Glifos.Salvar);
        Dicas.Aplicar(tentar, "Gravar agora", "Tenta gravar as alterações pendentes na planilha.");
        tentar.Click += async (_, _) => await GravarPendentesAsync(manual: true);
        b.ActionButton = tentar;
        b.AbrirAviso();
        if (tentarPendentes is null)
        {
            tentarPendentes = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            tentarPendentes.Tick += async (_, _) => { if (!gravandoPlanilha && pendentesPlanilha.Count > 0) await GravarPendentesAsync(manual: false); };
        }
        if (janelaAtiva && moduloAtual == Modulo.Acompanhamento) tentarPendentes.Start();
    }

    /// <summary>A fila de pendentes vai para o disco (sobrevive a fechar o editor), com a planilha e a aba de cada uma.</summary>
    void GuardarPendentes()
    {
        pendenciasSemCopia = false;
        try
        {
            if (pendentesPlanilha.Count == 0) { if (File.Exists(ArquivoPendentes)) File.Delete(ArquivoPendentes); return; }
            var lista = new System.Text.Json.Nodes.JsonArray();
            foreach (var p in pendentesPlanilha)
            {
                var alts = new System.Text.Json.Nodes.JsonArray();
                foreach (var a in p.Alteracoes)
                {
                    var vals = new System.Text.Json.Nodes.JsonObject();
                    foreach (var (c, v) in a.Valores)
                        vals[c.ToString(CultureInfo.InvariantCulture)] = new System.Text.Json.Nodes.JsonObject { ["t"] = v.Texto, ["d"] = v.Data?.ToString("O", CultureInfo.InvariantCulture), ["n"] = v.Numero };
                    var originais = new System.Text.Json.Nodes.JsonObject();
                    if (a.Originais is not null)
                        foreach (var (i, versao) in a.Originais) originais[i.ToString(CultureInfo.InvariantCulture)] = versao;
                    alts.Add(new System.Text.Json.Nodes.JsonObject { ["linha"] = a.Linha, ["processo"] = a.ProcessoEsperado, ["excluir"] = a.Excluir,
                        ["vazias"] = a.SomenteSeVazias, ["valores"] = vals, ["originais"] = originais });
                }
                var titulos = new System.Text.Json.Nodes.JsonObject();
                if (p.CabecalhosOriginais is not null)
                    foreach (var (i, titulo) in p.CabecalhosOriginais) titulos[i.ToString(CultureInfo.InvariantCulture)] = titulo;
                lista.Add(new System.Text.Json.Nodes.JsonObject
                {
                    ["descricao"] = p.Descricao, ["aba"] = p.Aba, ["coluna_nova"] = p.NovaColuna, ["alteracoes"] = alts,
                    ["cabecalhos"] = p.CabecalhosOriginais is null ? null : titulos
                });
            }
            var raiz = new System.Text.Json.Nodes.JsonObject { ["planilha"] = ajustes.PlanilhaAcompanhamento, ["pendentes"] = lista };
            Directory.CreateDirectory(Path.GetDirectoryName(ArquivoPendentes)!);
            // Troca segura (tmp + mover): uma queda no meio não apaga a fila guardada. 2026-11-28 (auditoria APP-01): o JSON era
            // montado e nunca gravado, e a fila se perdia ao fechar o editor.
            var tmp = ArquivoPendentes + ".tmp";
            File.WriteAllText(tmp, raiz.ToJsonString(), new UTF8Encoding(false));
            File.Move(tmp, ArquivoPendentes, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            pendenciasSemCopia = true;
            RegistroErros.Gravar("acompanhamento.pendentes", e);
        }
    }

    /// <summary>Na abertura: as pendentes guardadas da mesma planilha voltam para a fila (e o aviso aparece). Entrada que não se lê é pulada.</summary>
    void CarregarPendentes()
    {
        System.Text.Json.Nodes.JsonObject? raiz;
        try
        {
            if (!File.Exists(ArquivoPendentes)) return;
            raiz = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(ArquivoPendentes)) as System.Text.Json.Nodes.JsonObject;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            RegistroErros.Gravar("acompanhamento.pendentes", e);
            return;
        }
        try { LerPendentes(raiz); }
        catch (Exception e) when (e is InvalidOperationException or FormatException) { RegistroErros.Gravar("acompanhamento.pendentes", e); }
    }

    /// <summary>Um valor de tipo errado no arquivo (GetValue) é InvalidOperationException: quem chama registra e segue sem as pendentes.</summary>
    void LerPendentes(System.Text.Json.Nodes.JsonObject? raiz)
    {
        if (raiz is null || !string.Equals(raiz["planilha"]?.GetValue<string>(), ajustes.PlanilhaAcompanhamento, StringComparison.OrdinalIgnoreCase)) return;
        foreach (var p in (raiz["pendentes"] as System.Text.Json.Nodes.JsonArray) ?? [])
        {
            if (p is not System.Text.Json.Nodes.JsonObject po || po["alteracoes"] is not System.Text.Json.Nodes.JsonArray lista) continue;
            var alts = new List<Alteracao>();
            foreach (var a in lista)
            {
                if (a is not System.Text.Json.Nodes.JsonObject ao || ao["valores"] is not System.Text.Json.Nodes.JsonObject vo) continue;
                var vals = new Dictionary<int, ValorNovo>();
                foreach (var (k, v) in vo)
                {
                    if (!int.TryParse(k, NumberStyles.Integer, CultureInfo.InvariantCulture, out var col) || v is not System.Text.Json.Nodes.JsonObject cel) continue;
                    DateTime? data = cel["d"]?.GetValue<string>() is { } d && DateTime.TryParse(d, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt) ? dt : null;
                    vals[col] = new ValorNovo(cel["t"]?.GetValue<string>(), data, cel["n"]?.GetValue<double>());
                }
                // Pendências de versões antigas não têm o valor antes da edição. Peça a conferência se houver diferença.
                var originais = new Dictionary<int, string>();
                if (ao["originais"] is System.Text.Json.Nodes.JsonObject versoes)
                    foreach (var (k, v) in versoes)
                        if (int.TryParse(k, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && v?.GetValue<string>() is { } hash)
                            originais[i] = hash;
                alts.Add(new Alteracao(ao["linha"]?.GetValue<int>(), ao["processo"]?.GetValue<string>(), vals,
                    ao["excluir"]?.GetValue<bool>() ?? false, ao["vazias"]?.GetValue<bool>() ?? false) { Originais = originais });
            }
            Dictionary<int, string>? cabecalhos = null;
            if (po["cabecalhos"] is System.Text.Json.Nodes.JsonObject titulos)
            {
                cabecalhos = [];
                foreach (var (k, v) in titulos)
                    if (int.TryParse(k, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && v?.GetValue<string>() is { } titulo)
                        cabecalhos[i] = titulo;
            }
            if (alts.Count > 0) pendentesPlanilha.Add(new PendentePlanilha(alts, po["descricao"]?.GetValue<string>() ?? "alteração",
                po["aba"]?.GetValue<string>(), po["coluna_nova"]?.GetValue<string>(), cabecalhos));
        }
    }

    /// <summary>Mudar status, aprovação ou prioridade pelo menu: a data de atualização vira hoje.</summary>
    async Task MudarCampoAsync(LinhaAc l, Coluna c, string valor)
    {
        if (planilha is not { } p || !PodeEditarPlanilha(p) || !p.Linhas.Contains(l) || !p.Colunas.Contains(c)) return;
        if (string.Equals(l.Texto(c.Chave), valor, StringComparison.Ordinal)) return;
        var valores = new Dictionary<int, ValorNovo> { [c.Indice] = valor.Length == 0 ? ValorNovo.Vazio : new ValorNovo(Texto: valor) };
        if (c.Chave != ChaveColuna.Prioridade && p.Coluna(ChaveColuna.Atualizacao) is { } at &&
            p.CampoEditavel(at, l) is { Tipo: TipoColuna.Data }) valores[at.Indice] = new ValorNovo(Data: DateTime.Today);
        await GravarNaPlanilhaAsync([new Alteracao(l.Linha, l.Processo, valores)], $"{c.Titulo} de {l.Processo}: {(valor.Length == 0 ? "sem decisão" : valor)}");
    }

    async Task ExcluirProcessoAsync(LinhaAc? l)
    {
        if (l is null || planilha is not { } p || !PodeEditarPlanilha(p) || !p.Linhas.Contains(l)) return;
        if (p.Protegida)
        {
            MostrarAvisoAcompanhamento(InfoBarSeverity.Warning, "Aba protegida", "Exclua o processo pelo Excel.");
            return;
        }
        if (!await Perguntas.Atual.ConfirmarAsync($"Excluir o processo {l.Processo} da planilha?", $"A linha de {Titulo(l.Texto(ChaveColuna.Requerente))} será apagada da planilha de acompanhamento. Antes, o app guarda uma cópia da planilha na pasta de dados.", "Excluir processo", "Manter")) return;
        // A faixa acompanha a seleção e deixa de oferecer a edição da linha excluída.
        Ac.Lista.SelectedItem = null;
        await GravarNaPlanilhaAsync([new Alteracao(l.Linha, l.Processo, new Dictionary<int, ValorNovo>(), Excluir: true)], $"Processo {l.Processo} excluído da planilha", origem: p);
    }

    async Task NovoProcessoNaPlanilhaAsync()
    {
        if (planilha is null) { await ImportarPlanilhaAsync(); return; }
        await EditarProcessoAsync(null);
    }

    static readonly CultureInfo CulturaPt = new("pt-BR");

    // ---------- planilha: escolher, importar, abrir, exportar ----------

    async Task ConfigurarPlanilhaAsync()
    {
        await IrParaCategoriaAsync(CategoriasAjustes.Pastas);
    }

    async Task ImportarPlanilhaAsync() => await EscolherPlanilhaAsync(depoisAbrir: true);

    async Task EscolherPlanilhaAsync(bool depoisAbrir)
    {
        bool TrocaBloqueada()
        {
            if (fechada) return true;
            if (!HaGravacoesDaPlanilha) return false;
            const string mensagem = "Aguarde a gravação das alterações antes de trocar de planilha. Se a planilha estiver aberta no Excel, feche-a.";
            if (depoisAbrir) MostrarAvisoAcompanhamento(InfoBarSeverity.Warning, "Há alterações ainda não gravadas", mensagem);
            else MostrarResultadoPlanilha(InfoBarSeverity.Warning, "Há alterações ainda não gravadas", mensagem);
            return true;
        }
        if (TrocaBloqueada()) return;
        var arquivo = await Perguntas.Atual.AbrirArquivoAsync(".xlsx;.xlsm");
        if (arquivo is null) return;
        PlanilhaLida lida;
        var carimbo = Carimbo(arquivo);
        try { lida = await Task.Run(() => LeitorPlanilha.Ler(arquivo)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
        {
            MostrarResultadoPlanilha(InfoBarSeverity.Error, "Essa planilha não segue o modelo padrão", Erro(e));
            if (depoisAbrir) MostrarAvisoAcompanhamento(InfoBarSeverity.Error, "Essa planilha não segue o modelo padrão", Erro(e));
            return;
        }
        // Uma detecção iniciada antes de abrir o seletor pode ter solicitado uma gravação nesse intervalo.
        if (TrocaBloqueada()) return;
        var anterior = ajustes.PlanilhaAcompanhamento;
        var abaAnterior = ajustes.PlanilhaAba;
        ajustes.PlanilhaAcompanhamento = arquivo;
        ajustes.PlanilhaAba = lida.Aba;
        try { ajustes.Salvar(PastaDados.Itinerante); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ajustes.PlanilhaAcompanhamento = anterior;
            ajustes.PlanilhaAba = abaAnterior;
            if (depoisAbrir) MostrarAvisoAcompanhamento(InfoBarSeverity.Error, "A escolha não foi salva", Erro(e));
            else MostrarResultadoPlanilha(InfoBarSeverity.Error, "A escolha não foi salva", Erro(e));
            return;
        }
        planilha = lida;
        carimboPlanilha = carimbo;
        versaoPlanilha++; // uma releitura da planilha anterior ainda em curso é descartada
        LimparContextoDaPlanilha();
        LimparFiltros();
        VigiarPlanilha(arquivo);
        AtualizarAjustesPlanilha();
        MostrarResultadoPlanilha(InfoBarSeverity.Success, "Planilha pronta", ResumoDaPlanilha(lida));
        if (depoisAbrir)
        {
            if (moduloAtual != Modulo.Acompanhamento) await MudarModuloAsync(Modulo.Acompanhamento);
            else await EntrarNoAcompanhamentoAsync();
            MostrarAvisoAcompanhamento(InfoBarSeverity.Success, "Planilha importada", ResumoDaPlanilha(lida));
        }
    }

    static string ResumoDaPlanilha(PlanilhaLida p) =>
        $"{p.Linhas.Count} processos na aba {p.Aba}; {p.Colunas.Count} colunas ({string.Join(", ", p.Colunas.Select(c => c.Titulo))}); "
        + $"{p.Colunas.Count(c => c.Opcoes.Count > 0)} listas e {p.Colunas.Sum(c => c.Regras.Count)} regras de cor.";

    async Task VerificarPlanilhaAsync()
    {
        if (ajustes.PlanilhaAcompanhamento is not { } arquivo) return;
        var aba = ajustes.PlanilhaAba;
        bool Atual() => !fechada && arquivo == ajustes.PlanilhaAcompanhamento && aba == ajustes.PlanilhaAba;
        try
        {
            var lida = await Task.Run(() => LeitorPlanilha.Ler(arquivo, aba));
            if (!Atual()) return;
            MostrarResultadoPlanilha(lida.AbaPedidaAusente ? InfoBarSeverity.Warning : InfoBarSeverity.Success,
                lida.AbaPedidaAusente ? $"A aba \"{aba}\" não está disponível para acompanhamento" : "Planilha acessível", ResumoDaPlanilha(lida));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
        {
            if (Atual()) MostrarResultadoPlanilha(InfoBarSeverity.Error, "A planilha não pôde ser lida", Erro(e));
        }
    }

    void AtualizarAjustesPlanilha()
    {
        if (ajustesCriados is not { } a) return;
        a.CaixaPlanilhaAcompanhamento.Text = ajustes.PlanilhaAcompanhamento ?? "";
        a.BotaoVerificarPlanilha.IsEnabled = a.BotaoAbrirPlanilha.IsEnabled = !string.IsNullOrWhiteSpace(ajustes.PlanilhaAcompanhamento);
    }

    void MostrarResultadoPlanilha(InfoBarSeverity s, string titulo, string mensagem)
    {
        var b = PaginaDeAjustes.ResultadoPlanilha;
        b.Severity = s;
        b.Title = titulo;
        b.Message = mensagem;
        b.AbrirAviso();
    }

    void AbrirPlanilhaNoExcel()
    {
        if (ajustes.PlanilhaAcompanhamento is not { } arquivo) return;
        if (AberturaExterna.Abrir(arquivo, out var motivo)) return;
        if (moduloAtual == Modulo.Ajustes) MostrarResultadoPlanilha(InfoBarSeverity.Error, "A planilha não abriu", motivo ?? arquivo);
        else MostrarAvisoAcompanhamento(InfoBarSeverity.Error, "A planilha não abriu", motivo ?? arquivo);
    }

    string TextoDaLista(char separador)
    {
        if (planilha is not { } p) return "";
        var sb = new StringBuilder();
        string Campo(string s) => Planilha.CampoExportado(s, separador);
        sb.AppendLine(string.Join(separador, p.Colunas.Select(c => Campo(c.Titulo))));
        foreach (var l in processosNaTela) sb.AppendLine(string.Join(separador, p.Colunas.Select(c => Campo(p.TextoDe(l, c)))));
        return sb.ToString();
    }

    async Task ExportarCsvAsync()
    {
        if (planilha is null) return;
        var destino = await Perguntas.Atual.SalvarArquivoAsync("Acompanhamento de processos " + DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ".csv");
        if (destino is null) return;
        try
        {
            await File.WriteAllTextAsync(ArquivoGerado.Caminho(destino), TextoDaLista(';'), new UTF8Encoding(true));
            MostrarAvisoAcompanhamento(InfoBarSeverity.Success, "Lista exportada", destino);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MostrarAvisoAcompanhamento(InfoBarSeverity.Error, "A lista não foi exportada", Erro(e)); }
    }

    // ---------- pasta do processo e detecção de local e autor ----------

    /// <summary>Notas "Preenchido sozinho" de detecções cuja gravação ainda pode estar na fila: (processo, campo, valor detectado, origem).</summary>
    readonly List<(string Processo, ChaveColuna Campo, string Valor, string Fonte)> notasAguardando = [];

    /// <summary>Passa para a edição as notas cujo valor já está na planilha (a célula pode ter sido preenchida por alguém durante a busca:
    /// aí a nota não vale e sai).</summary>
    void ConferirNotasAguardando()
    {
        if (planilha is not { } p || notasAguardando.Count == 0) return;
        foreach (var n in notasAguardando.ToList())
        {
            if (p.Linhas.FirstOrDefault(x => string.Equals(x.ProcessoNormalizado, n.Processo, StringComparison.OrdinalIgnoreCase)) is not { } l) continue;
            var atual = l.Texto(n.Campo);
            if (atual.Length == 0 && pendentesPlanilha.Count > 0) continue; // ainda na fila
            notasAguardando.Remove(n);
            if (!string.Equals(atual, n.Valor, StringComparison.Ordinal)) continue;
            if (!detectados.TryGetValue(n.Processo, out var lista)) detectados[n.Processo] = lista = [];
            lista.RemoveAll(x => x.Campo == n.Campo);
            lista.Add((n.Campo, n.Fonte));
        }
    }

    static ProtocoloProcesso? NumeroAno(string processo) => ProtocoloProcesso.Ler(processo);

    async Task<IReadOnlyList<Processo>> PastasDeProcessoAsync()
    {
        var raiz = ajustes.PastaProcessosEfetiva;
        try { return (await Task.Run(() => Processos.Listar(raiz, CancellationToken.None))).Itens; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    async Task<IReadOnlyDictionary<ProtocoloProcesso, Processo?>> PastasPorProtocoloAsync(CancellationToken ct)
    {
        var raiz = ajustes.PastaProcessosEfetiva;
        try { return await Task.Run(() => DetectorProcesso.IndexarPastas(Processos.Listar(raiz, ct).Itens, ct), ct); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new Dictionary<ProtocoloProcesso, Processo?>();
        }
    }

    async void AbrirPastaDoProcesso(LinhaAc? l)
    {
        if (l is null) return;
        var raiz = ajustes.PastaProcessosEfetiva;
        var na = NumeroAno(l.Processo);
        Processo? pasta = null;
        bool ambigua = false;
        try
        {
            if (na is { } x)
                ambigua = (await PastasPorProtocoloAsync(vidaAcompanhamento.Token)).TryGetValue(x, out pasta) && pasta is null;
        }
        catch (OperationCanceledException) when (vidaAcompanhamento.IsCancellationRequested) { return; }
        if (fechada || raiz != ajustes.PastaProcessosEfetiva) return;
        if (ambigua) MostrarAvisoAcompanhamento(InfoBarSeverity.Warning, "Mais de uma pasta para o processo", $"Confira as pastas de {l.Processo} em {raiz} antes de abrir.");
        else if (pasta is null) MostrarAvisoAcompanhamento(InfoBarSeverity.Warning, "Pasta não encontrada", $"Confira o processo {l.Processo} e o acesso à pasta {raiz}.");
        else AberturaExterna.AbrirPasta(pasta.Pasta);
    }

    /// <summary>Preenche o Local, o Profissional (autor do projeto) e a Inscrição imobiliária vazios: primeiro o relatório analisado mais
    /// recente (capa: LOCALIZAÇÃO e AUTORIA; inscrição da localização), depois a consulta QGIS do processo, o PDF do BCI e, por fim, o carimbo
    /// das pranchas; com a inscrição, o endereço vem do cadastro do módulo Imóveis. Só células vazias: o que foi digitado nunca é trocado. A
    /// coluna INSCRIÇÃO IMOBILIÁRIA é criada na planilha na primeira inscrição achada. <paramref name="manual"/>: carrega a base QGIS se preciso
    /// e sempre avisa.</summary>
    async Task DetectarLocalEAutorAsync(bool manual, string? so = null)
    {
        if (planilha is not { AbaPedidaAusente: false } p) return;
        var raiz = ajustes.PastaProcessosEfetiva;
        // Uma consulta longa não pode gravar em outra planilha ou aba, nem ignorar a desativação nos Ajustes.
        bool AindaVale() => !fechada && ReferenceEquals(planilha, p) && ajustes.PlanilhaAba == p.Aba &&
            ajustes.PastaProcessosEfetiva == raiz && (manual || ajustes.AcompanhamentoDetectar);
        var colLocal = p.Coluna(ChaveColuna.Local);
        var colAutor = p.Coluna(ChaveColuna.Profissional);
        // Sem a coluna, a inscrição vai para a coluna nova (criada só se alguma for achada).
        var colInsc = p.Coluna(ChaveColuna.Inscricao) ?? FormularioProcesso.ColunaDeInscricaoNova(p)!;
        bool Falta(LinhaAc l, Coluna? c) => c is not null && p.CampoEditavel(c, l) is not null && p.TextoDe(l, c).Trim().Length == 0;
        var alvos = p.Linhas.Where(l => so is null || string.Equals(l.ProcessoNormalizado, so, StringComparison.OrdinalIgnoreCase))
            .Where(l => Falta(l, colLocal) || Falta(l, colAutor) || Falta(l, colInsc)).ToList();
        if (alvos.Count == 0)
        {
            if (manual) MostrarAvisoAcompanhamento(InfoBarSeverity.Informational, "Nada a preencher", "Todos os processos já têm local, profissional e inscrição.");
            return;
        }
        var ct = vidaAcompanhamento.Token;
        Ac.Progresso.Visibility = Visibility.Visible;
        try
        {
            var pastas = await PastasPorProtocoloAsync(ct);
            if (!AindaVale()) return;
            if (pastas.Count == 0)
            {
                if (manual) MostrarAvisoAcompanhamento(InfoBarSeverity.Warning, "Nenhum processo encontrado", $"Confira a pasta {raiz} em Ajustes › Pastas e fontes de dados.");
                return;
            }
            Imoveis.BaseQgis? baseQgis = baseImoveis;
            if (manual)
            {
                var pastaQgis = await ajustes.ResolverPastaQgisAsync();
                baseQgis = pastaQgis is null ? null : await CarregarBaseAsync(pastaQgis);
            }
            int ambiguas = 0;
            var conflitos = new List<string>();
            var achados = await Task.Run(() =>
            {
                var r = new List<(LinhaAc L, Descoberta D)>();
                foreach (var l in alvos)
                {
                    ct.ThrowIfCancellationRequested();
                    if (NumeroAno(l.Processo) is not { } na || !pastas.TryGetValue(na, out var pasta)) continue;
                    if (pasta is null) { ambiguas++; continue; }
                    var d = DetectorProcesso.Descobrir(pasta, baseQgis, ct);
                    if (d.Conflito is { } motivo)
                    {
                        conflitos.Add($"{l.Processo} — {motivo}");
                        continue;
                    }
                    if (!DadosDoProcesso.EnderecoCompativel(l.Texto(ChaveColuna.Inscricao), d.Inscricao))
                    {
                        conflitos.Add($"{l.Processo} — A inscrição da planilha difere da inscrição encontrada na pasta.");
                        continue;
                    }
                    if (!d.Vazia) r.Add((l, d));
                }
                return r;
            }, ct);
            if (!AindaVale()) return;
            var motivoAmbiguas = ambiguas == 0 ? "" : $" Linhas preservadas por haver mais de uma pasta com o mesmo número e ano: {ambiguas}.";
            var avisoFontes = conflitos.Count == 0 ? "" : $" Linhas preservadas para conferência: {conflitos.Count}. " +
                string.Join(" ", conflitos.Take(3));
            var alteracoes = new List<Alteracao>();
            var notas = new List<(string Processo, ChaveColuna Campo, string Fonte)>();
            var valoresDetectados = new Dictionary<(string, ChaveColuna), string>();
            foreach (var (l, d) in achados)
            {
                var v = new Dictionary<int, ValorNovo>();
                void Por(Coluna? c, ChaveColuna campo, string? valor, string? fonte)
                {
                    if (c is null || !Falta(l, c) || string.IsNullOrWhiteSpace(valor)) return;
                    if (p.CampoEditavel(c, l) is { Tipo: TipoColuna.Lista } lista && !lista.Opcoes.Contains(valor, StringComparer.OrdinalIgnoreCase)) return;
                    v[c.Indice] = new ValorNovo(Texto: valor);
                    valoresDetectados[(l.ProcessoNormalizado, campo)] = valor;
                    notas.Add((l.ProcessoNormalizado, campo, fonte ?? ""));
                }
                Por(colLocal, ChaveColuna.Local, d.Local is null ? null : DadosDoProcesso.ParaPlanilha(d.Local), d.FonteLocal);
                Por(colAutor, ChaveColuna.Profissional, d.Autor is null ? null : DadosDoProcesso.ParaPlanilha(d.Autor), d.FonteAutor);
                Por(colInsc, ChaveColuna.Inscricao, d.Inscricao is null ? null : DadosDoProcesso.InscricaoParaPlanilha(d.Inscricao), d.FonteInscricao);
                if (v.Count > 0) alteracoes.Add(new Alteracao(l.Linha, l.Processo, v, SomenteSeVazias: true));
            }
            if (alteracoes.Count == 0)
            {
                if (conflitos.Count > 0) MostrarAvisoAcompanhamento(InfoBarSeverity.Warning, "Confira as fontes do processo", (avisoFontes + motivoAmbiguas).Trim());
                else if (manual) MostrarAvisoAcompanhamento(InfoBarSeverity.Informational, "Nada encontrado", $"Procurei em {alvos.Count} processos (relatórios, consulta QGIS, BCI e pranchas) e não achei local, autor nem inscrição novos."
                    + (baseQgis is null ? " A base QGIS ficou indisponível para esta consulta." : "") + motivoAmbiguas);
                return;
            }
            // As notas de origem só valem para o que de fato entrou: ficam aguardando e são conferidas depois de cada gravação (também
            // quando a alteração foi para a fila de pendentes e entra mais tarde).
            foreach (var (proc, campo, fonte) in notas)
                notasAguardando.Add((proc, campo, valoresDetectados.GetValueOrDefault((proc, campo)) ?? "", fonte));
            var novaColuna = alteracoes.Any(a => a.Valores.ContainsKey(colInsc.Indice)) && p.Coluna(ChaveColuna.Inscricao) is null ? colInsc.Titulo : null;
            await GravarNaPlanilhaAsync(alteracoes, $"Campos preenchidos em {alteracoes.Count} {(alteracoes.Count == 1 ? "processo" : "processos")}." + motivoAmbiguas + avisoFontes, novaColuna, origem: p);
            ConferirNotasAguardando();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { Ac.Progresso.Visibility = Visibility.Collapsed; }
    }
}
