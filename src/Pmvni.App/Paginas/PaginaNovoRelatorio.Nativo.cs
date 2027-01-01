using System.Globalization;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Pmvni.Agentes;
using Windows.Foundation;

namespace Pmvni.App;

/// <summary>Monitor de análise nativo (3.5.1). Antes era uma página HTML num WebView2, que não deixava o Mica aparecer atrás do menu;
/// agora é XAML: o menu (NavigationView) e o cabeçalho ficam sobre o Mica, o cabeçalho de situação fica fixo e o conteúdo de cada página
/// (Resumo, Etapas, Detalhes, Consumo e Log) é desenhado aqui, a partir dos mesmos dados que alimentam os controles escondidos do monitor
/// antigo (<c>RolagemMonitor</c>). Efeitos: radar nas tags "ao vivo", trilha das etapas com brilho correndo, elevação dos cartões ao passar
/// o mouse (ThemeShadow), entrada escalonada das páginas e a pílula do menu do próprio NavigationView.</summary>
public sealed partial class PaginaNovoRelatorio
{
    internal event EventHandler? EvidenciasSolicitadas;
    internal event Action<ConferenciaNumerica.Evidencia, bool>? ParcelaSolicitada;

    internal static StackPanel MemoriaDeCalculo(ConferenciaNumerica conferencia, Action<ConferenciaNumerica.Evidencia, bool> abrir)
    {
        var conteudo = new StackPanel { Spacing = 6 };
        conteudo.Children.Add(new TextBlock { Text = conferencia.Detalhes, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        foreach (var evidencia in conferencia.Evidencias)
        {
            conteudo.Children.Add(new TextBlock { Text = evidencia.Titulo, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrEmpty(evidencia.Regiao))
                conteudo.Children.Add(new TextBlock { Text = evidencia.Regiao, TextWrapping = TextWrapping.Wrap });
            void AdicionarBotao(string titulo, bool recorte)
            {
                var botao = new HyperlinkButton { Content = titulo };
                AutomationProperties.SetName(botao, titulo + " · " + evidencia.Titulo);
                Dicas.Aplicar(botao, titulo, recorte
                    ? "Mostra o detalhe da prancha que comprova esta parcela do cálculo."
                    : "Mostra a página inteira do documento que fundamenta esta parcela do cálculo.");
                botao.Click += (_, _) => abrir(evidencia, recorte);
                conteudo.Children.Add(botao);
            }
            if (evidencia.Sha256.Length != 64)
                conteudo.Children.Add(new TextBlock { Text = "A fonte desta parcela não tem assinatura documental verificável.", TextWrapping = TextWrapping.Wrap });
            else
            {
                AdicionarBotao("Abrir página da peça", false);
                if (evidencia.Recorte.Length > 0 && evidencia.Sha256Recorte.Length == 64) AdicionarBotao("Abrir recorte", true);
            }
        }
        return conteudo;
    }

    StackPanel ConteudoDoInventario(ConferenciaNumerica conferencia)
    {
        var painel = new StackPanel { Spacing = 8 };
        painel.Children.Add(new TextBlock
        {
            Text = "Dados levantados nas peças. A análise confirma as leituras nas fontes.",
            TextWrapping = TextWrapping.Wrap
        });

        void AdicionarGrupo(string nome, IReadOnlyList<ConferenciaNumerica.Declaracao> itens, params string[] pendencias)
        {
            var grupo = new Expander
            {
                Header = $"{nome} ({itens.Count})",
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            void Preencher()
            {
                if (grupo.Content is not null) return;
                var tabela = new Grid { ColumnSpacing = 12, RowSpacing = 8 };
                foreach (var peso in new[] { 2, 2, 3 })
                    tabela.ColumnDefinitions.Add(new() { Width = new GridLength(peso, GridUnitType.Star) });

                void Linha(string estilo, params string[] valores)
                {
                    var linha = tabela.RowDefinitions.Count;
                    tabela.RowDefinitions.Add(new() { Height = GridLength.Auto });
                    for (var coluna = 0; coluna < valores.Length; coluna++)
                    {
                        var celula = Texto(valores[coluna], estilo);
                        celula.TextWrapping = TextWrapping.Wrap;
                        celula.IsTextSelectionEnabled = true;
                        Grid.SetRow(celula, linha);
                        Grid.SetColumn(celula, coluna);
                        tabela.Children.Add(celula);
                    }
                }

                Linha("MnCorpoForte", "Item", "Valor levantado", "Fonte e ressalvas");
                foreach (var item in itens)
                {
                    var origem = new[] { item.Fonte, item.Revisao, item.Ressalva }.Where(s => s.Length > 0);
                    Linha("MnSecundario",
                        item.Contexto.Length > 0 ? item.Rotulo + Environment.NewLine + item.Contexto : item.Rotulo,
                        item.Valor, string.Join(Environment.NewLine, origem));
                }
                foreach (var pendencia in pendencias) Linha("MnSecundario", pendencia, "Pendente", "");
                grupo.Content = tabela;
            }
            grupo.Expanding += (_, _) => Preencher();
            if (nome == "Identificação do imóvel")
            {
                Preencher();
                grupo.IsExpanded = true;
            }
            painel.Children.Add(grupo);
        }

        static string Grupo(string campo) => campo switch
        {
            "endereco_imovel" or "zona" or "inscricao_imobiliaria" or "matricula_imovel" or "lote_imovel" or "quadra_imovel" => "Identificação do imóvel",
            "ambiente" => "Ambientes e áreas",
            "porta" or "janela" or "vao_livre" => "Esquadrias e vãos",
            "to" or "ca" or "tp" => "Áreas e índices declarados",
            _ when campo.StartsWith("area_", StringComparison.Ordinal) => "Áreas e índices declarados",
            _ => "Outras declarações"
        };
        var porGrupo = conferencia.Inventario.ToLookup(item => Grupo(item.Campo));
        var identificacao = porGrupo["Identificação do imóvel"].ToArray();
        var faltas = new List<string>();
        if (!identificacao.Any(item => item.Campo == "endereco_imovel")) faltas.Add("Endereço do imóvel");
        if (!identificacao.Any(item => item.Campo == "zona")) faltas.Add("Zona");
        AdicionarGrupo("Identificação do imóvel", identificacao, faltas.ToArray());
        foreach (var nome in new[] { "Ambientes e áreas", "Esquadrias e vãos", "Áreas e índices declarados", "Outras declarações" })
            if (porGrupo.Contains(nome)) AdicionarGrupo(nome, porGrupo[nome].ToArray());
        if (conferencia.Limitacoes.Count > 0)
            AdicionarGrupo("Páginas que exigem conferência",
                conferencia.Limitacoes.Select(item => new ConferenciaNumerica.Declaracao(item.Fonte, item.Motivo, "", "")).ToArray());
        return painel;
    }

    readonly DispatcherTimer pulsoMonitor = new() { Interval = TimeSpan.FromMilliseconds(750) };
    readonly ThemeShadow sombraCartoes = new();
    bool monitorLigado, sincronizandoMenu;
    long execucaoHtml, versaoLogHtml;
    string chaveCabecalho = "", chaveConteudo = "", paginaDesenhada = "";
    (string Decorrido, string Previsao) ultimoRelogio;
    string? ultimaDicaPrevisao;
    TextBlock? valorDecorrido, valorPrevisao, legendaTempos;
    RelogioAnalogico? relogioDecorrido, relogioPrevisao;
    readonly List<Action> atualizarCamposCabecalho = [];
    readonly List<Action> atualizarCamposEtapas = [];
    string? filtroAchados;
    int? etapaAberta;
    bool todasEvidencias;
    ContentDialog? dialogoAberto;

    void LigarMonitorNativo()
    {
        if (monitorLigado) return;
        monitorLigado = true;
        sombraCartoes.Receivers.Add(ReceptorSombras);
        pulsoMonitor.Tick += (_, _) => AtualizarMonitor();
        Unloaded += (_, _) => pulsoMonitor.Stop();
        Loaded += (_, _) => { if (VistaDaExecucao) { AtualizarMonitor(true); pulsoMonitor.Start(); } };
        // Mesmo recolhido, o menu recebe a seleção da barra personalizada.
        MenuMonitor.RegisterPropertyChangedCallback(NavigationView.SelectedItemProperty, (_, _) =>
        {
            if (sincronizandoMenu || MenuMonitor.SelectedItem is not NavigationViewItem { Content: string aba }) return;
            if (AbasMonitor.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => Equals(i.Content, aba)) is { } item)
                AbasMonitor.SelectedItem = item;
        });
        MenuMonitor.SelectedItem = MenuMonitor.MenuItems[0];
    }

    void AbrirMonitor()
    {
        LigarMonitorNativo();
        SincronizarMenu();
        AtualizarMonitor(true);
        pulsoMonitor.Start();
    }

    void PararMonitor() => pulsoMonitor.Stop();

    /// <summary>O menu nativo acompanha a aba escolhida pelo código (por exemplo, "Ver registros" leva ao Log).</summary>
    void SincronizarMenu()
    {
        var aba = AbaAtual;
        if (MenuMonitor.SelectedItem is NavigationViewItem { Content: string atual } && atual == aba) return;
        sincronizandoMenu = true;
        MenuMonitor.SelectedItem = MenuMonitor.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => Equals(i.Content, aba));
        sincronizandoMenu = false;
    }

    string AbaAtual => (AbasMonitor.SelectedItem as NavigationViewItem)?.Content as string ?? "Resumo";

    void AtualizarMonitorHtml() => AtualizarMonitor();

    void AtualizarMonitor(bool forcar = false)
    {
        if (!VistaDaExecucao || !IsLoaded) return;
        SincronizarMenu();
        NavProcesso.Text = string.IsNullOrWhiteSpace(ProcessoMonitor.Text) ? "—" : ProcessoMonitor.Text;
        NavRequerente.Text = NomeProprio(TextoRequerente.Text);
        ToolTipService.SetToolTip(NavRequerente, NavRequerente.Text);

        var concluida = etapasMostradas.Length > 0 && etapasMostradas.All(e => e.Estado == EstadoEtapa.Feita);
        var relogio = (Decorrido: TextoTempoDecorrido.Text, Previsao: concluida
            ? MonitorChatGpt is { CoberturaConfirmada: false } ? "Entregue" : "Concluída" : TextoTempoEstimado.Text);
        var dicaPrevisao = AutomationProperties.GetHelpText(TextoTempoEstimado);

        var temaMonitor = $"{ActualTheme}:{AltoContraste}";
        var trilha = string.Join(";", etapasMostradas.Select(e => e.Nome + ":" + e.Estado + ":" + FaltaConferirEtapa(e.Nome, e.Estado)));
        var cabecalho = string.Join("|", temaMonitor, TituloStatus.Text, emCurso, execucaoAtivaNaBarra, resultadoPlugin, TextoEtapaAtual.Text,
            string.IsNullOrWhiteSpace(TextoTotalEtapas.Text), RotuloEstimado.Visibility, trilha, MonitorChatGpt is not null, ProvedorDoMonitor);
        if (forcar || cabecalho != chaveCabecalho)
        {
            chaveCabecalho = cabecalho;
            atualizarCamposCabecalho.Clear();
            CabecalhoFixo.Child = CabecalhoDeSituacao(relogio, dicaPrevisao);
        }
        else
        {
            var progressoGlobal = ProgressoGlobalAtual();
            foreach (var atualizar in atualizarCamposCabecalho) atualizar();
            if (ultimoRelogio.Decorrido != relogio.Decorrido)
            {
                MostrarTempo(valorDecorrido, relogio.Decorrido, relogio.Decorrido);
                relogioDecorrido?.Atualizar(relogio.Decorrido, progressoGlobal, false);
                if (legendaTempos is not null) legendaTempos.Text = TextoTempoAtivo.Text;
            }
            if (ultimoRelogio.Previsao != relogio.Previsao || ultimaDicaPrevisao != dicaPrevisao)
            {
                MostrarTempo(valorPrevisao, relogio.Previsao, string.IsNullOrEmpty(dicaPrevisao) ? relogio.Previsao : dicaPrevisao);
                relogioPrevisao?.Atualizar(relogio.Previsao, progressoGlobal, true);
            }
        }
        ultimoRelogio = relogio;
        ultimaDicaPrevisao = dicaPrevisao;

        var aba = AbaAtual;
        var conteudo = aba switch
        {
            "Log" when ArquivoDoDiario is not null => ArquivoDoDiario,
            "Log" => string.Join("|", versaoLogHtml, atividades.Count, HoraUltimoEvento.Text, TituloStatus.Text, emCurso, BotaoEvidenciasPdf.Visibility),
            "Etapas" => ChaveEstruturaEtapas(trilha),
            "Detalhes" => string.Join("|", ModelosConfigurados, ChaveEtapas(), TextoUltimaMensagem.Text, PainelUltimaMensagem.Visibility,
                string.Join(";", detalhesEtapas.Validacoes), string.Join(";", detalhesEtapas.Plano)),
            "Consumo" when MonitorChatGpt is not null || ConsumoDoPlugin is not null => ConsumoDoPlugin?.Texto(),
            "Consumo" => ChaveConsumo(),
            _ => string.Join("|", string.Join(";", achadosExibidos.Select(a => a.Id + a.Situacao + a.Verificado + a.Titulo)), filtroAchados, todasEvidencias,
                BotaoEvidenciasPdf.Visibility, TotalAtende.Text, TotalNaoAtende.Text, TotalComprovar.Text, TotalDivergentes.Text),
        };
        if (aba == "Resumo") conteudo += "|" + versaoConferenciaNumerica;
        if (MonitorChatGpt is { } chatGpt && aba is "Resumo" or "Etapas" or "Detalhes")
            conteudo += $"|plugin|{esperaPlugin}|{ProvedorDoMonitor}|{chatGpt.Auditoria}|{chatGpt.Reauditoria}|{chatGpt.Qgis}|{chatGpt.Candidatos}|{AtividadeChatGpt}|{PerfilChatGptAtivo}|"
                + $"{chatGpt.Revisao}|{chatGpt.Resultados}|{chatGpt.Evidencias}|{chatGpt.Vinculadas}|"
                + string.Join(";", chatGpt.Rodadas.Select(r => $"{r.Perfil}:{r.Confirmada}:{r.PerfilConfirmado}:{r.Reaberta}:{r.Ambigua}:{r.Registradas}:{r.Vinculadas}")) + "|"
                + string.Join(";", chatGpt.Rodadas.SelectMany(r => r.Plano));
        if (aba is "Resumo" or "Etapas") conteudo += "|" + MonitorChatGpt?.Roteiro?.Chave;
        conteudo = temaMonitor + "|" + aba + "|" + execucaoHtml + "|" + conteudo;
        if (!forcar && conteudo == chaveConteudo)
        {
            if (aba == "Etapas")
                foreach (var atualizar in atualizarCamposEtapas) atualizar();
            if (aba == "Log") AtualizarSeloDoLog();
            return;
        }
        chaveConteudo = conteudo;
        DesenharPagina(aba);
    }

    int IndiceEtapaAberta => etapaAberta ?? Array.FindIndex(etapasMostradas, e => e.Estado == EstadoEtapa.Agora);

    string ChaveEstruturaEtapas(string trilha)
    {
        var indice = IndiceEtapaAberta;
        var paineis = "";
        if (indice >= 0 && indice < etapasMostradas.Length && IdDaEtapa(etapasMostradas[indice].Nome) == "analyze")
            paineis = detalhesEtapas.Grupos.Count > 0 ? $"grupos:{detalhesEtapas.Grupos.Count}"
                : string.Join(";", detalhesEtapas.Frentes.Select(f => $"{f.Inicio}-{f.Fim}"));
        return string.Join("|", trilha, indice, paineis, TituloStatus.Text, emCurso, execucaoAtivaNaBarra);
    }

    string ChaveEtapas() => string.Join(";", etapasMostradas.Select((e, i) => e.Nome + e.Estado + PercentualDaEtapa(e.Nome, e.Estado)
        + linhasEtapas.ElementAtOrDefault(i)?.Resultado.Text + linhasEtapas.ElementAtOrDefault(i)?.Executor.Text))
        + string.Join(";", detalhesEtapas.Frentes) + string.Join(";", detalhesEtapas.Grupos) + string.Join(";", detalhesEtapas.Registros.Select(r => r.Key + r.Value))
        + string.Join(";", detalhesEtapas.Objecoes) + ChaveConsumo();

    string ChaveConsumo() => leituraExibida?.ToString() + "|" + string.Join(";", (consumoExibido ?? []).Select(u => u.ToString() + u.Usada5h + u.UsadaSemana + u.Plano + u.CpuMediaMhz + u.RamPicoBytes));

    // ───────────────────────────── desenho das páginas ─────────────────────────────

    void DesenharPagina(string aba)
    {
        // Preserva o foco e a rolagem do analista quando os dados mudam (a página só "entra" de novo quando muda de aba).
        var anteriorUI=paginaDesenhada; var mudou = aba != paginaDesenhada;
        paginaDesenhada = aba;
        var focado = mudou ? null : FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
        var nomeFocado = focado is not null && Contem(ConteudoMonitor, focado) ? AutomationProperties.GetName(focado) : null;
        var rolagem = RolagemConteudo.VerticalOffset;
        var noFim = rolagem >= RolagemConteudo.ScrollableHeight - 4;

        ConteudoMonitor.Children.Clear();
        seloDoLog = null;
        atualizarCamposEtapas.Clear();
        legendaTempos = null;
        switch (aba)
        {
            case "Etapas": PaginaEtapas(); break;
            case "Detalhes": PaginaDetalhes(); break;
            case "Consumo": PaginaConsumo(); break;
            case "Log": PaginaLog(); break;
            default: PaginaResumo(); break;
        }
        AutomationProperties.SetName(ConteudoMonitor, aba);
        if (mudou)
        {
            // O topo existe com a medida anterior e com a nova. Deixe o WinUI
            // medir todos os cartões uma única vez no próximo quadro.
            RolagemConteudo.ChangeView(null, 0, null, true);
            // Uma entrada por aba, independentemente da quantidade de cartões ou linhas de log.
            EntrarUI(anteriorUI,aba);
            return;
        }
        ConteudoMonitor.UpdateLayout();
        if (aba == "Log" && noFim) RolagemConteudo.ChangeView(null, RolagemConteudo.ScrollableHeight, null, true);
        else RolagemConteudo.ChangeView(null, rolagem, null, true);
        if (nomeFocado is { Length: > 0 } nome && Procurar(ConteudoMonitor, nome) is Control alvo)
            alvo.Focus(FocusState.Programmatic);
    }

    static bool Contem(DependencyObject raiz, DependencyObject alvo)
    {
        for (var o = alvo; o is not null; o = VisualTreeHelper.GetParent(o))
            if (ReferenceEquals(o, raiz)) return true;
        return false;
    }

    static DependencyObject? Procurar(DependencyObject raiz, string nome)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(raiz); i++)
        {
            var filho = VisualTreeHelper.GetChild(raiz, i);
            if (filho is Control && AutomationProperties.GetName(filho) == nome) return filho;
            if (Procurar(filho, nome) is { } achado) return achado;
        }
        return null;
    }

    // ── Cabeçalho fixo: anel, situação, tempos e trilha das etapas ──

    readonly FaseDoAnel faseDoMonitor = new();

    double? ProgressoGlobalAtual() =>
        BarraResumoEtapas.IsActive && !BarraResumoEtapas.IsIndeterminate ? BarraResumoEtapas.Value
        : etapasMostradas.Length > 0 && etapasMostradas.All(e => e.Estado == EstadoEtapa.Feita) ? 100d
        : null;

    UIElement CabecalhoDeSituacao((string Decorrido, string Previsao) relogio, string? dicaPrevisao)
    {
        var incompleta = etapasMostradas.Any(e => FaltaConferirEtapa(e.Nome, e.Estado));
        var concluida = etapasMostradas.Length > 0 && etapasMostradas.All(e => e.Estado == EstadoEtapa.Feita);
        var pausada = resultadoPlugin == "pausada";
        var rodando = emCurso && execucaoAtivaNaBarra && !pausada;

        var cartao = new Border { Style = Estilo<Style>("MnCartaoSituacao"), Padding = new Thickness(0) };
        Vidro.Cartao(cartao);
        var raiz = new Grid { RowDefinitions = { new() { Height = GridLength.Auto }, new() { Height = GridLength.Auto } } };

        var topo = new Grid { Padding = new Thickness(14, 2, 16, 1), CornerRadius = MotorInterface.TopoCartao };
        // Se os tempos disputarem espaço com a situação, a dupla passa para baixo do anel.
        var linha = new LinhaComAcoes { LarguraMinimaDoTexto = 340 };
        var progresso = new Grid { ColumnSpacing = 25 };
        progresso.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        progresso.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        linha.Children.Add(progresso);
        topo.Children.Add(linha);

        var anel = new AnelDoMonitor(faseDoMonitor);
        Id(anel.Percentual, "percent");
        void MostrarAnel()
        {
            bool pausa = resultadoPlugin == "pausada";
            string origem = RotuloEstimado.Visibility == Visibility.Visible ? "estimado" :
                MonitorChatGpt is not null ? "do fluxo" : "";
            anel.Mostrar(BarraResumoEtapas.IsActive && !BarraResumoEtapas.IsIndeterminate ? BarraResumoEtapas.Value : null,
                TextoPercentual.Text, TituloStatus.Text, emCurso && execucaoAtivaNaBarra && !pausa, pausa,
                incompleta || falhaNoResumo, origem, AutomationProperties.GetHelpText(BarraResumoEtapas));
        }
        MostrarAnel();
        atualizarCamposCabecalho.Add(MostrarAnel);
        progresso.Children.Add(anel);

        var info = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        var linhaStatus = new PainelQuebra { Espaco = 12, EspacoLinhas = 4, CentrarNaLinha = true };
        var status = Id(Texto(TituloStatus.Text, "MnStatus"), "status");Vidro.Tipo(status,30,670,true);
        status.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        linhaStatus.Children.Add(status);
        if (emCurso) linhaStatus.Children.Add(TagAoVivo("Ao vivo"));
        info.Children.Add(linhaStatus);

        if (!string.IsNullOrWhiteSpace(TextoEtapaAtual.Text))
        {
            var atual = new Grid { ColumnSpacing = 8 };
            atual.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            atual.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            var glifoAtual = concluida ? Glifos.Concluido : pausada ? Glifos.Pausado : rodando ? Glifos.Atividade : Glifos.Executar;
            var estiloGlifoAtual = rodando || concluida ? "MnGlifo" : "MnGlifoNeutro";
            atual.Children.Add(Glifo(glifoAtual, estiloGlifoAtual, Tipografia.Glifo15));
            var descricao = Texto(etapaAtual ?? TextoEtapaAtual.Text, "MnEtapaAtualTexto");
            Grid.SetColumn(descricao, 1);
            atual.Children.Add(descricao);
            info.Children.Add(atual);
            if (emCurso && ProvedorDoMonitor == Provedor.ChatGpt)
            {
                var passo = Texto("", "MnLegenda");
                passo.TextWrapping = TextWrapping.Wrap;
                passo.MaxLines = 2;
                void AtualizarPasso()
                {
                    var tarefa = MonitorChatGpt?.Roteiro?.Ativo;
                    AtualizarTexto(passo, tarefa ?? "");
                    passo.Visibility = Visivel(!string.IsNullOrEmpty(tarefa));
                }
                AtualizarPasso();
                atualizarCamposCabecalho.Add(AtualizarPasso);
                info.Children.Add(passo);
            }
        }

        if (!string.IsNullOrWhiteSpace(TextoTotalEtapas.Text))
        {
            string ResumoVisivel()
            {
                int atual = Array.FindIndex(etapasMostradas, e => e.Estado == EstadoEtapa.Agora);
                if (atual >= 0 && AbaAtual == "Resumo") return $"Etapa {atual + 1} de {etapasMostradas.Length}";
                return AbaAtual == "Etapas" && emCurso && execucaoAtivaNaBarra && atual >= 0
                    ? ResumoDaContagem(incluirExecutor: false) : TextoTotalEtapas.Text;
            }

            string ComplementoEtapa()
            {
                if (concluida) return "";
                var ativa = etapasMostradas.FirstOrDefault(e => e.Estado == EstadoEtapa.Agora);
                if (!string.IsNullOrEmpty(ativa.Nome))
                {
                    var p = PercentualDaEtapa(ativa.Nome, ativa.Estado);
                    if (p.Valor.HasValue) return $"{TextoPercentualEtapa(p)} da etapa";
                }
                return RotuloEstimado.Visibility == Visibility.Visible ? "Progresso estimado" : "";
            }

            var contador = new PainelQuebra { Espaco = 10, EspacoLinhas = 4, CentrarNaLinha = true };
            var etapa = Selo(ResumoVisivel(), "MnChipEtapa", "MnChipEtapaTexto");
            etapa.HorizontalAlignment = HorizontalAlignment.Left;
            ToolTipService.SetToolTip(etapa, TextoTotalEtapas.Text);
            contador.Children.Add(etapa);

            var complemento = Texto(ComplementoEtapa(), "MnLegenda");
            complemento.VerticalAlignment = VerticalAlignment.Center;
            complemento.Visibility = Visivel(!string.IsNullOrEmpty(complemento.Text));
            contador.Children.Add(complemento);

            atualizarCamposCabecalho.Add(() =>
            {
                var resumo = ResumoVisivel();
                ToolTipService.SetToolTip(etapa, TextoTotalEtapas.Text);
                if (((TextBlock)etapa.Child).Text != resumo)
                {
                    ((TextBlock)etapa.Child).Text = resumo;
                    AutomationProperties.SetName(etapa, resumo);
                }
                var comp = ComplementoEtapa();
                AtualizarTexto(complemento, comp);
                var vis = Visivel(!string.IsNullOrEmpty(comp));
                if (complemento.Visibility != vis) complemento.Visibility = vis;
            });
            info.Children.Add(contador);
        }
        Grid.SetColumn(info, 1);
        progresso.Children.Add(info);

        var progressoInicial = ProgressoGlobalAtual();
        var tempos = new PainelQuebra { Espaco = 10, EspacoLinhas = 10, VerticalAlignment = VerticalAlignment.Center };
        tempos.Children.Add(LadrilhoDeTempo("Tempo decorrido", relogio.Decorrido, relogio.Decorrido, progressoInicial, false, out valorDecorrido, out relogioDecorrido));
        Id(valorDecorrido, "elapsed");
        tempos.Children.Add(LadrilhoDeTempo(MonitorChatGpt is null ? "Previsão de término" : "Tempo restante estimado", relogio.Previsao,
            string.IsNullOrEmpty(dicaPrevisao) ? relogio.Previsao : dicaPrevisao, progressoInicial, true, out valorPrevisao, out relogioPrevisao));
        Id(valorPrevisao, "eta");
        double? ultimoProgressoRelogios = progressoInicial;
        atualizarCamposCabecalho.Add(() =>
        {
            var p = ProgressoGlobalAtual();
            if (p == ultimoProgressoRelogios) return;
            ultimoProgressoRelogios = p;
            var concluidoAgora = etapasMostradas.Length > 0 && etapasMostradas.All(e => e.Estado == EstadoEtapa.Feita);
            var previsaoAgora = concluidoAgora
                ? MonitorChatGpt is { CoberturaConfirmada: false } ? "Entregue" : "Concluída" : TextoTempoEstimado.Text;
            relogioDecorrido?.Atualizar(TextoTempoDecorrido.Text, p, false);
            relogioPrevisao?.Atualizar(previsaoAgora, p, true);
        });
        linha.Children.Add(tempos);
        raiz.Children.Add(topo);

        var trilha = TrilhaDasEtapas();
        Grid.SetRow(trilha, 1);
        raiz.Children.Add(trilha);
        cartao.Child = raiz;
        return Vidro.Moldura(cartao,.85);
    }

    Grid LadrilhoDeTempo(string rotulo, string valor, string dica, double? progressoGlobal, bool ehRestante, out TextBlock campo, out RelogioAnalogico relogio)
    {
        var ladrilho = new Border { Style = Estilo<Style>("MnLadrilhoTempo"), MinWidth = 178, MaxWidth = 250 };
        var grade = new Grid { ColumnSpacing = 12 };
        grade.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grade.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        relogio = new RelogioAnalogico(Estilo<Brush>("MnMostradorRelogio"), Estilo<Brush>("MnMostradorTrilho"), ehRestante);
        relogio.Atualizar(valor, progressoGlobal, ehRestante);
        grade.Children.Add(relogio.Raiz);
        var textos = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var titulo = Texto(rotulo, "MnLegendaQuebra");
        titulo.FontSize = Tipografia.Detalhe;
        textos.Children.Add(titulo);
        campo = Texto("", "MnValor");
        campo.TextWrapping = TextWrapping.Wrap;
        MostrarTempo(campo, valor, dica);
        textos.Children.Add(campo);
        Grid.SetColumn(textos, 1);
        grade.Children.Add(textos);
        ladrilho.Child = grade;
        AutomationProperties.SetName(ladrilho, rotulo);
        Vidro.Cartao(ladrilho);return Vidro.Moldura(ladrilho,.5);
    }

    /// <summary>Mostrador analógico vetorial (38 DIP) com ponteiros reais dos tempos e arco externo animado pelo compositor.</summary>
    sealed class RelogioAnalogico
    {
        const double Lado = 38.0, Centro = 19.0, RaioArco = 16.8;
        readonly Line ponteiroMinuto, ponteiroHora;
        readonly Microsoft.UI.Xaml.Shapes.Path arco;
        double anguloMinuto, anguloHora, ultimoArco = -1;
        bool inicializado;

        internal Grid Raiz { get; }

        internal RelogioAnalogico(Brush tinta, Brush trilho, bool tracejado)
        {
            Raiz = new Grid { Width = Lado, Height = Lado, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            AutomationProperties.SetAccessibilityView(Raiz, AccessibilityView.Raw);

            Raiz.Children.Add(new Ellipse { Width = RaioArco * 2, Height = RaioArco * 2, Stroke = trilho, StrokeThickness = 1 });

            for (var i = 0; i < 12; i++)
            {
                var rad = i * Math.PI / 6.0;
                var sin = Math.Sin(rad);
                var cos = Math.Cos(rad);
                Raiz.Children.Add(new Line
                {
                    X1 = Centro + 13.3 * sin, Y1 = Centro - 13.3 * cos,
                    X2 = Centro + 15.0 * sin, Y2 = Centro - 15.0 * cos,
                    Stroke = tinta, StrokeThickness = i % 3 == 0 ? 1.45 : 1.15,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                    Opacity = i % 3 == 0 ? 0.78 : 0.55
                });
            }

            arco = new Microsoft.UI.Xaml.Shapes.Path
            {
                Width = Lado, Height = Lado,
                Stroke = tinta, StrokeThickness = 2.0,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                Opacity = tracejado ? 0.45 : 0.92,
                Visibility = Visibility.Collapsed
            };
            if (tracejado) arco.StrokeDashArray = new DoubleCollection { 1.8, 1.4 };
            Raiz.Children.Add(arco);

            ponteiroMinuto = new Line
            {
                Width = Lado, Height = Lado,
                X1 = Centro, Y1 = Centro + 0.8, X2 = Centro, Y2 = Centro - 10.6,
                Stroke = tinta, StrokeThickness = 1.55,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
            };
            Raiz.Children.Add(ponteiroMinuto);

            ponteiroHora = new Line
            {
                Width = Lado, Height = Lado,
                X1 = Centro, Y1 = Centro, X2 = Centro, Y2 = Centro - 6.8,
                Stroke = tinta, StrokeThickness = 2.0,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
            };
            Raiz.Children.Add(ponteiroHora);

            Raiz.Children.Add(new Ellipse { Width = 4.2, Height = 4.2, Fill = tinta, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        }

        internal void Atualizar(string? textoTempo, double? progressoGlobal, bool ehRestante)
        {
            var (minuto, hora, fracaoLocal, ativo, concluido) = InterpretarTempo(textoTempo, ehRestante);
            Raiz.Opacity = ativo ? 1.0 : 0.52;

            var fracaoArco = concluido ? 1.0
                : !ativo ? 0.0
                : progressoGlobal.HasValue ? Math.Clamp((ehRestante ? 100.0 - progressoGlobal.Value : progressoGlobal.Value) / 100.0, 0.0, 1.0)
                : Math.Clamp(fracaoLocal ?? 0.0, 0.0, 1.0);

            AtualizarArco(fracaoArco);
            AnimarPonteiro(ponteiroMinuto, ref anguloMinuto, minuto, !inicializado);
            AnimarPonteiro(ponteiroHora, ref anguloHora, hora, !inicializado);
            inicializado = true;
        }

        void AtualizarArco(double fracao)
        {
            if (Math.Abs(fracao - ultimoArco) < 0.002) return;
            ultimoArco = fracao;
            if (fracao <= 0.002)
            {
                arco.Data = null;
                arco.Visibility = Visibility.Collapsed;
                return;
            }
            var figura = new PathFigure { StartPoint = new Point(Centro, Centro - RaioArco), IsClosed = false };
            if (fracao >= 0.998)
            {
                figura.Segments.Add(new ArcSegment { Point = new Point(Centro, Centro + RaioArco), Size = new Size(RaioArco, RaioArco), SweepDirection = SweepDirection.Clockwise });
                figura.Segments.Add(new ArcSegment { Point = new Point(Centro, Centro - RaioArco), Size = new Size(RaioArco, RaioArco), SweepDirection = SweepDirection.Clockwise });
            }
            else
            {
                var angulo = fracao * 2 * Math.PI;
                var fim = new Point(Centro + RaioArco * Math.Sin(angulo), Centro - RaioArco * Math.Cos(angulo));
                figura.Segments.Add(new ArcSegment { Point = fim, Size = new Size(RaioArco, RaioArco), IsLargeArc = fracao > 0.5, SweepDirection = SweepDirection.Clockwise });
            }
            arco.Data = new PathGeometry { Figures = { figura } };
            arco.Visibility = Visibility.Visible;
        }

        static void AnimarPonteiro(Line ponteiro, ref double atual, double alvo, bool imediato)
        {
            var normalizado = ((alvo % 360.0) + 360.0) % 360.0;
            var visual = ElementCompositionPreview.GetElementVisual(ponteiro);
            visual.CenterPoint = new Vector3((float)Centro, (float)Centro, 0f);
            if (imediato || !Movimento.Permitido)
            {
                visual.StopAnimation("RotationAngleInDegrees");
                visual.RotationAngleInDegrees = (float)normalizado;
                atual = normalizado;
                return;
            }
            var delta = ((normalizado - atual + 540.0) % 360.0) - 180.0;
            if (Math.Abs(delta) < 0.05) return;
            var compositor = visual.Compositor;
            var curva = compositor.CreateCubicBezierEasingFunction(new Vector2(Ritmo.CurvaX1, Ritmo.CurvaY1), new Vector2(Ritmo.CurvaX2, Ritmo.CurvaY2));
            var anim = compositor.CreateScalarKeyFrameAnimation();
            anim.InsertKeyFrame(0f, (float)atual);
            anim.InsertKeyFrame(1f, (float)(atual + delta), curva);
            anim.Duration = TimeSpan.FromMilliseconds(480);
            visual.StartAnimation("RotationAngleInDegrees", anim);
            atual = normalizado;
        }

        static (double Minuto, double Hora, double? FracaoLocal, bool Ativo, bool Concluido) InterpretarTempo(string? texto, bool ehRestante)
        {
            if (string.IsNullOrWhiteSpace(texto)) return (0, 0, null, false, false);
            var limpo = texto.Trim();
            if (limpo is "—" or "-" or "–") return (0, 0, null, false, false);
            if (limpo.Equals("Concluída", StringComparison.OrdinalIgnoreCase) || limpo.Equals("Entregue", StringComparison.OrdinalIgnoreCase))
                return (0, 0, 1.0, true, true);

            var hms = System.Text.RegularExpressions.Regex.Match(limpo, @"(?<!\d)(\d{1,2}):(\d{2}):(\d{2})(?!\d)");
            if (hms.Success)
            {
                var seg = int.Parse(hms.Groups[1].Value, CultureInfo.InvariantCulture) * 3600
                    + int.Parse(hms.Groups[2].Value, CultureInfo.InvariantCulture) * 60
                    + int.Parse(hms.Groups[3].Value, CultureInfo.InvariantCulture);
                return (((seg % 3600) / 3600.0) * 360.0, ((seg % 43200) / 43200.0) * 360.0, (seg % 3600) / 3600.0, true, false);
            }

            var hm = System.Text.RegularExpressions.Regex.Match(limpo, @"(?<!\d)(\d{1,2}):(\d{2})(?!\d)");
            if (hm.Success)
            {
                var a = int.Parse(hm.Groups[1].Value, CultureInfo.InvariantCulture);
                var b = int.Parse(hm.Groups[2].Value, CultureInfo.InvariantCulture);
                if (ehRestante)
                    return (b * 6.0, ((a % 12) + b / 60.0) * 30.0, null, true, false);
                var seg = a * 60 + b;
                return (((seg % 3600) / 3600.0) * 360.0, ((seg % 43200) / 43200.0) * 360.0, (seg % 3600) / 3600.0, true, false);
            }

            var mh = System.Text.RegularExpressions.Regex.Match(limpo, @"(\d+)\s*h\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var mm = System.Text.RegularExpressions.Regex.Match(limpo, @"(\d+)\s*min\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var ms = System.Text.RegularExpressions.Regex.Match(limpo, @"(\d+)\s*s\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (mh.Success || mm.Success || ms.Success)
            {
                var seg = (mh.Success ? int.Parse(mh.Groups[1].Value, CultureInfo.InvariantCulture) * 3600 : 0)
                    + (mm.Success ? int.Parse(mm.Groups[1].Value, CultureInfo.InvariantCulture) * 60 : 0)
                    + (ms.Success ? int.Parse(ms.Groups[1].Value, CultureInfo.InvariantCulture) : 0);
                return (((seg % 3600) / 3600.0) * 360.0, ((seg % 43200) / 43200.0) * 360.0, (seg % 3600) / 3600.0, true, false);
            }

            return (0, 0, null, false, false);
        }
    }

    /// <summary>"12 min 05 s": os segundos em tamanho menor, como no monitor aprovado.</summary>
    static void MostrarTempo(TextBlock? campo, string valor, string dica)
    {
        if (campo is null) return;
        campo.Inlines.Clear();
        var texto = string.IsNullOrWhiteSpace(valor) ? "—" : valor;
        var m = System.Text.RegularExpressions.Regex.Match(texto, @"^(.+?) (\d{1,2} s)$");
        if (m.Success)
        {
            campo.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = m.Groups[1].Value + " " });
            campo.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = m.Groups[2].Value, FontSize = Tipografia.Detalhe, FontWeight = Tipografia.PesoNormal });
        }
        else campo.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = texto });
        ToolTipService.SetToolTip(campo, dica);
        AutomationProperties.SetName(campo, texto);
    }

    /// <summary>Uma faixa contínua entre os centros das etapas, com um único marcador luminoso na etapa ativa.</summary>
    bool FaltaConferirEtapa(string nome, EstadoEtapa estado) => estado == EstadoEtapa.Feita && MonitorChatGpt is { } monitor &&
        (IdDaEtapa(nome) switch
        {
            "analisar_grupos" => monitor.GruposConcluidos < 15 || monitor.VerificacoesConcluidas < 28,
            "auditar_relatorio" => monitor.SomenteItens ? !monitor.Auditoria.Concluida : !monitor.Revisao.Integral,
            _ => false
        });

    Grid TrilhaDasEtapas()
    {
        var raioInferior = new CornerRadius(0, 0, MotorInterface.RaioCartao.BottomRight, MotorInterface.RaioCartao.BottomLeft);
        var trilha = new Grid
        {
            Padding = new Thickness(12, 3, 12, 10),
            Background = Vidro.C("Painel"),
            BorderThickness = MotorInterface.BordaSuperior,
            BorderBrush = Estilo<Brush>("PmvniLinhaVidro"),
            CornerRadius = raioInferior
        };
        AutomationProperties.SetName(trilha, "Progresso das etapas");
        FecharDicaEtapa();alvosEtapas.Clear();
        trilha.PointerExited+=(_,_)=>FecharDicaEtapa();
        var n = etapasMostradas.Length;
        for (var coluna = 0; coluna < 2 * n; coluna++)
            trilha.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        if (n > 1)
        {
            var baseLinha = new Rectangle
            {
                Height = 2, RadiusX = 1, RadiusY = 1,
                Margin = new Thickness(0, 19, 0, 0), VerticalAlignment = VerticalAlignment.Top,
                Fill = Estilo<Brush>("MnTrilhaLinha")
            };
            Grid.SetColumn(baseLinha, 1);
            Grid.SetColumnSpan(baseLinha, 2 * n - 2);
            trilha.Children.Add(baseLinha);

            var faixa = new Rectangle
            {
                Height = 2, RadiusX = 1, RadiusY = 1,
                Margin = new Thickness(0, 19, 0, 0), VerticalAlignment = VerticalAlignment.Top,
                Fill = Estilo<Brush>("MnVerde")
            };
            AutomationProperties.SetAutomationId(faixa, "trilhaContinua");
            Grid.SetColumn(faixa, 1);
            Grid.SetColumnSpan(faixa, 2 * n - 2);
            trilha.Children.Add(faixa);

            double ProgressoContinuo()
            {
                var feitas = etapasMostradas.TakeWhile(e => e.Estado == EstadoEtapa.Feita).Count();
                if (feitas >= n) return 1.0;
                double avanco = feitas;
                if (feitas < n && etapasMostradas[feitas].Estado == EstadoEtapa.Agora)
                {
                    var p = PercentualDaEtapa(etapasMostradas[feitas].Nome, etapasMostradas[feitas].Estado);
                    if (p.Valor.HasValue) avanco += Math.Clamp(p.Valor.Value / 100.0, 0, 1);
                }
                return Math.Clamp(avanco / (n - 1.0), 0, 1);
            }

            var visualFaixa = ElementCompositionPreview.GetElementVisual(faixa);
            faixa.SizeChanged += (_, _) => visualFaixa.CenterPoint = new Vector3(0f, (float)(faixa.ActualHeight / 2), 0f);
            double escalaAnterior = -1;
            void AtualizarFaixa(bool imediato)
            {
                var alvo = ProgressoContinuo();
                if (Math.Abs(alvo - escalaAnterior) < 0.002) return;
                if (imediato || !Movimento.Permitido)
                {
                    visualFaixa.StopAnimation("Scale.X");
                    visualFaixa.Scale = new Vector3((float)alvo, 1f, 1f);
                }
                else
                {
                    var compositor = visualFaixa.Compositor;
                    var curva = compositor.CreateCubicBezierEasingFunction(new Vector2(Ritmo.CurvaX1, Ritmo.CurvaY1), new Vector2(Ritmo.CurvaX2, Ritmo.CurvaY2));
                    var anim = compositor.CreateScalarKeyFrameAnimation();
                    anim.InsertKeyFrame(0f, (float)Math.Max(0, escalaAnterior));
                    anim.InsertKeyFrame(1f, (float)alvo, curva);
                    anim.Duration = TimeSpan.FromMilliseconds(420);
                    visualFaixa.StartAnimation("Scale.X", anim);
                }
                escalaAnterior = alvo;
            }
            AtualizarFaixa(true);
            atualizarCamposCabecalho.Add(() => AtualizarFaixa(false));
        }

        for (var i = 0; i < n; i++)
        {
            var (nome, estado) = etapasMostradas[i];
            var celula = new Grid { Padding=new Thickness(0,7,0,0), RowDefinitions = { new() { Height = new GridLength(26) }, new() { Height = GridLength.Auto } } };
            var conferir = FaltaConferirEtapa(nome, estado);
            celula.Children.Add(Marcador(estado, conferir));
            var prefixo = $"{i + 1:00} {nome}" + (conferir ? " · Conferir" : "");

            if (estado == EstadoEtapa.Agora && !conferir)
            {
                var seloAtivo = new Border
                {
                    Style = Estilo<Style>("MnEtapaAtivaSelo"),
                    Margin = new Thickness(4, 3, 4, 0),
                    Child = Texto(prefixo, "MnEtapaAtivaTexto")
                };
                Grid.SetRow(seloAtivo, 1);
                celula.Children.Add(seloAtivo);
                void AtualizarRotuloAtivo()
                {
                    var p = PercentualDaEtapa(nome, estado);
                    var detalhe = p.Valor is null ? SituacaoDaEtapa(estado, execucaoAtivaNaBarra) : TextoPercentualEtapa(p);
                    AutomationProperties.SetName(celula, $"{nome} · {detalhe}");

                }
                AtualizarRotuloAtivo();
                atualizarCamposCabecalho.Add(AtualizarRotuloAtivo);
            }
            else
            {
                var legenda = Texto(prefixo, conferir ? "MnTagTextoAtencao" : "MnLegenda");
                legenda.FontWeight = conferir ? Tipografia.PesoForte : Tipografia.PesoNormal;
                legenda.FontSize = Tipografia.Legenda;
                legenda.HorizontalAlignment = HorizontalAlignment.Center;
                legenda.TextTrimming = TextTrimming.CharacterEllipsis;
                legenda.Margin = new Thickness(4, 5, 4, 0);
                Grid.SetRow(legenda, 1);
                celula.Children.Add(legenda);
                var nomeAcessivel = conferir ? prefixo : $"{nome} · {SituacaoDaEtapa(estado, execucaoAtivaNaBarra)}";
                AutomationProperties.SetName(celula, nomeAcessivel);

            }
            var acao=NoDaTrilha(celula,i,nome,estado);
            Grid.SetColumn(acao, 2 * i);
            Grid.SetColumnSpan(acao, 2);
            trilha.Children.Add(acao);
        }
        return trilha;
    }

    FrameworkElement Marcador(EstadoEtapa estado, bool conferir)
    {
        var caixa = new Grid { Width = 26, Height = 26, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var fundo = Estilo<Brush>("MnFundoNo");
        switch (estado)
        {
            case EstadoEtapa.Feita when conferir:
                caixa.Children.Add(new Ellipse { Width = 22, Height = 22, Fill = fundo });
                var aviso = Glifo(Glifos.Avisos, "MnGlifo", 16);
                aviso.Foreground = Estilo<Brush>("SystemFillColorCautionBrush");
                caixa.Children.Add(aviso);
                break;
            case EstadoEtapa.Feita:
                caixa.Children.Add(new Ellipse { Width = 22, Height = 22, Style = Estilo<Style>("MnPontoVerde") });
                var ok = Glifo(Glifos.Marca, "MnGlifo", 11);
                ok.Foreground = Estilo<Brush>("TextOnAccentFillColorPrimaryBrush");
                caixa.Children.Add(ok);
                break;
            case EstadoEtapa.Agora:
                if (emCurso && Movimento.Permitido) caixa.Children.Add(Radar(new Ellipse { Width = 22, Height = 22, Style = Estilo<Style>("MnPontoVerde") }, 1.9));
                caixa.Children.Add(new Ellipse { Width = 26, Height = 26, Fill = Estilo<Brush>("MnHaloNoAtivo") });
                caixa.Children.Add(new Ellipse { Width = 22, Height = 22, Fill = fundo, Stroke = Estilo<Brush>("MnVerde"), StrokeThickness = 2 });
                caixa.Children.Add(new Ellipse { Width = 9, Height = 9, Style = Estilo<Style>("MnPontoVerde") });
                break;
            default:
                caixa.Children.Add(new Ellipse { Width = 22, Height = 22, Fill = fundo, Stroke = Estilo<Brush>("MnBordaNoPendente"), StrokeThickness = 1.5 });
                break;
        }
        return caixa;
    }

    // ── Resumo ──

    void PaginaResumo()
    {
        if (MonitorChatGpt is { } estadoChatGpt)
        {
            MostrarResumoChatGpt(estadoChatGpt);
            return;
        }
        Adicionar(TituloDePagina(Glifos.Painel, "Principais descobertas", "Resultados parciais da análise dos documentos."), 0);

        static int ContagemReal(string texto) =>
            int.TryParse(texto.Trim(), NumberStyles.Integer, CultureInfo.GetCultureInfo("pt-BR"), out var n) ? Math.Max(0, n) : 0;

        var contagens = new GradeAdaptavel { MaxColunas = 4, LarguraMinima = 196, Espaco = 10 };
        (string Glifo, string Rotulo, string Filtro, string Valor, string Singular, string Plural, string Id)[] ladrilhos =
        [
            (Glifos.Marca, "Atende", "Atende", TotalAtende.Text, "conformidade", "conformidades", "ok"),
            (Glifos.NaoConfigurado, "Não atende", "Não atende", TotalNaoAtende.Text, "não conformidade", "não conformidades", "fail"),
            (Glifos.Avisos, "Falta comprovar", "Falta comprovar", TotalComprovar.Text, "sem evidência", "sem evidência", "unknown"),
            (Glifos.Original, "Divergências", "Informações divergentes", TotalDivergentes.Text, "inconsistência", "inconsistências", "conflicts"),
        ];
        var quantidades = ladrilhos.Select(l => ContagemReal(l.Valor)).ToArray();
        var totalDescobertas = quantidades.Sum();

        for (var i = 0; i < ladrilhos.Length; i++)
        {
            var l = ladrilhos[i];
            var quantidade = quantidades[i];
            var selecionado = filtroAchados == l.Filtro;
            var legendaTexto = quantidade == 1 ? l.Singular : l.Plural;
            var valorTexto = string.IsNullOrWhiteSpace(l.Valor) ? "0" : l.Valor.Trim();

            var cartao = new Button { Style = Estilo<Style>(selecionado ? "MnBotaoIndicadorAtivo" : "PmvniIndicadorInterativo") };
            cartao.CornerRadius=new(Vidro.N("RaioCartao",17));cartao.BorderThickness=new(1);
            if(!selecionado){cartao.Background=Vidro.Fundo("Vidro");cartao.BorderBrush=Vidro.Borda();}
            cartao.Padding=new(16,9,16,9);
            var pilha = new StackPanel { Spacing = 2 };
            var topo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
            var icone = Glifo(l.Glifo, selecionado ? "MnGlifo" : "MnGlifoNeutro", Tipografia.Glifo15);
            if (selecionado) icone.Foreground = Estilo<Brush>("MnVerdeTexto");
            topo.Children.Add(icone);
            var rotulo = Texto(l.Rotulo, selecionado ? "MnVerdeForte" : "MnRotuloIndicador");
            rotulo.HorizontalAlignment = HorizontalAlignment.Left;
            rotulo.VerticalAlignment = VerticalAlignment.Center;
            topo.Children.Add(rotulo);
            pilha.Children.Add(topo);

            var base_ = new Grid { ColumnSpacing = 8 };
            base_.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            base_.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            base_.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var valor = Id(Texto(valorTexto, "MnValorIndicador"), l.Id);
            if (selecionado) valor.Foreground = Estilo<Brush>("MnVerdeTexto");
            Vidro.Tipo(valor,28,620,true);valor.HorizontalAlignment = HorizontalAlignment.Left;
            valor.VerticalAlignment = VerticalAlignment.Bottom;
            base_.Children.Add(valor);

            var leg = Texto(legendaTexto, "MnLegenda");
            if (selecionado) leg.Foreground = Estilo<Brush>("MnVerdeTexto");
            leg.VerticalAlignment = VerticalAlignment.Center;
            leg.Margin = new Thickness(0, 4, 0, 0);
            Grid.SetColumn(leg, 1);
            base_.Children.Add(leg);

            var matriz = MatrizDePontos(quantidade, totalDescobertas, selecionado);
            Grid.SetColumn(matriz, 2);
            base_.Children.Add(matriz);
            pilha.Children.Add(base_);

            cartao.Content = pilha;
            var filtroDestino = l.Filtro;
            cartao.Click += (_, _) => FiltrarAchados(selecionado ? null : filtroDestino);
            AutomationProperties.SetName(cartao, $"{l.Rotulo}: {valorTexto} {legendaTexto}");
            AutomationProperties.SetItemStatus(cartao, selecionado ? "Selecionado" : "");
            Dicas.Aplicar(cartao, l.Rotulo, selecionado
                ? "Remove o filtro e exibe todas as descobertas."
                : "Filtra a lista de evidências por esta classificação.");
            Elevar(cartao);
            Movimento.ElevarIndicador(cartao);
            contagens.Children.Add(Vidro.Moldura(cartao,.62));
        }
        Adicionar(contagens, 12);
        if (ConferenciaNumericaExibida is { } numeros)
        {
            if (numeros.TemInventario)
            {
                var inventario = Cartao();
                var conteudo = new StackPanel { Margin = new Thickness(16, 12, 16, 12), Spacing = 6 };
                conteudo.Children.Add(Texto("Inventário do preparo", "MnCorpoForte"));
                conteudo.Children.Add(ConteudoDoInventario(numeros));
                inventario.Child = conteudo;
                Adicionar(Id(inventario, "inventario-preparo"), 12);
            }
            var cartao = Cartao();
            var dados = new StackPanel { Margin = new Thickness(16, 12, 16, 12), Spacing = 6 };
            dados.Children.Add(Texto(numeros.Titulo, "MnCorpoForte"));
            dados.Children.Add(Id(Texto(numeros.Resumo, "MnSecundario"), "conferencia-numerica-resumo"));
            dados.Children.Add(new Expander { Header = "Ver índices e fontes", HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = MemoriaDeCalculo(numeros, (evidencia, recorte) => ParcelaSolicitada?.Invoke(evidencia, recorte)) });
            if (!numeros.TemInventario && numeros.Declaracoes.Count > 0)
            {
                var tabela = new Grid { ColumnSpacing = 12, RowSpacing = 6 };
                foreach (var peso in new[] { 2, 1, 3, 1 })
                    tabela.ColumnDefinitions.Add(new() { Width = new GridLength(peso, GridUnitType.Star) });
                void Linha(string estilo, params string[] valores)
                {
                    var linha = tabela.RowDefinitions.Count;
                    tabela.RowDefinitions.Add(new() { Height = GridLength.Auto });
                    for (var coluna = 0; coluna < valores.Length; coluna++)
                    {
                        var celula = Texto(valores[coluna], estilo);
                        celula.TextWrapping = TextWrapping.Wrap;
                        celula.IsTextSelectionEnabled = true;
                        Grid.SetRow(celula, linha);
                        Grid.SetColumn(celula, coluna);
                        tabela.Children.Add(celula);
                    }
                }
                Linha("MnCorpoForte", "Campo", "Valor declarado", "Fonte", "Revisão");
                foreach (var d in numeros.Declaracoes)
                {
                    var campo = string.Join(Environment.NewLine, new[] { d.Rotulo, d.Contexto, d.Ressalva }
                        .Where(texto => texto.Length > 0));
                    Linha("MnSecundario", campo, d.Valor, d.Fonte, d.Revisao);
                }
                dados.Children.Add(new Expander { Header = "Dados extraídos", HorizontalAlignment = HorizontalAlignment.Stretch, Content = tabela });
            }
            cartao.Child = dados;
            Adicionar(Id(cartao, "conferencia-numerica-local"), 12);
        }

        var linhas = filtroAchados is null ? achadosExibidos : achadosExibidos.Where(a => Classificacao(a) == filtroAchados).ToArray();
        var filtro = new DropDownButton { Content = BotaoConteudo(Glifos.Filtro, filtroAchados ?? "Filtrar") };
        AutomationProperties.SetName(filtro, "Filtrar descobertas");
        var menu = PartesDoMotor.CriarMenu();
        foreach (var opcao in new string?[] { null }.Concat(achadosExibidos.Select(Classificacao).Distinct()))
        {
            var item = new RadioMenuFlyoutItem { Text = opcao ?? "Todas as classificações", GroupName = "Classificacao", IsChecked = opcao == filtroAchados };
            Dicas.Aplicar(item, item.Text, opcao is null ? "Mostra todos os registros da análise." : "Mostra apenas as evidências desta classificação.");
            item.Click += (_, _) => FiltrarAchados(opcao);
            menu.Items.Add(item);
        }
        filtro.Flyout = menu;
        Adicionar(CabecalhoDeSecao("Evidências identificadas", $"{linhas.Count} registros", filtro, idLegenda: "count"), 22);

        var lista = Cartao();
        Elevar(lista);
        var pilhaLista = new StackPanel();
        foreach (var a in linhas.Take(todasEvidencias ? int.MaxValue : 4))
            pilhaLista.Children.Add(LinhaDeEvidencia(a, pilhaLista.Children.Count > 0));
        if (linhas.Count == 0)
            pilhaLista.Children.Add(Vazio(filtroAchados is null ? "Aguardando primeiras descobertas." : "Nenhuma descoberta nesta classificação."));
        lista.Child = pilhaLista;
        Adicionar(Vidro.Moldura(lista,.7), 8);

        var acoes = new PainelQuebra { Espaco = 8, EspacoLinhas = 8, AlturaUniforme = true };
        if (linhas.Count > 4)
            acoes.Children.Add(BotaoAcao(todasEvidencias ? Glifos.Anterior : Glifos.Proximo, todasEvidencias ? "Recolher para a prévia" : $"Ver todos os {linhas.Count} registros",
                () => { todasEvidencias = !todasEvidencias; AtualizarMonitor(); }));
        if (BotaoEvidenciasPdf.Visibility == Visibility.Visible)
            acoes.Children.Add(BotaoAcao(Glifos.Relatorio, "Ver evidências por PDF e página", () => EvidenciasSolicitadas?.Invoke(this, EventArgs.Empty)));
        if (acoes.Children.Count > 0) Adicionar(acoes, 12);
    }

    static string Classificacao(AchadoExecucao a) => Situacoes[a.Situacao].Cor switch
    {
        "g" => "Atende",
        "r" => "Não atende",
        "a" => "Falta comprovar",
        "conferir" => Situacoes[a.Situacao].Texto,
        _ => "Informações divergentes",
    };

    Grid MatrizDePontos(int quantidade, int total, bool selecionado)
    {
        const int colunas = 6, linhas = 3, slots = colunas * linhas;
        var grade = new Grid { ColumnSpacing = 3, RowSpacing = 3, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        for (var c = 0; c < colunas; c++) grade.ColumnDefinitions.Add(new() { Width = new GridLength(5) });
        for (var r = 0; r < linhas; r++) grade.RowDefinitions.Add(new() { Height = new GridLength(5) });
        AutomationProperties.SetAccessibilityView(grade, AccessibilityView.Raw);

        int preenchidos, presentes;
        if (total <= 0)
        {
            preenchidos = 0;
            presentes = 0;
        }
        else if (total <= slots)
        {
            preenchidos = Math.Clamp(quantidade, 0, total);
            presentes = total;
        }
        else
        {
            preenchidos = quantidade <= 0 ? 0 : Math.Clamp((int)Math.Round((double)slots * quantidade / total), 1, slots);
            presentes = slots;
        }

        var cheio = Estilo<Brush>(selecionado ? "MnVerde" : "MnPontoMatrizCheio");
        var baseTraco = Estilo<Brush>("MnPontoMatrizBase");

        for (var idx = 0; idx < slots; idx++)
        {
            Ellipse ponto;
            if (idx < preenchidos)
                ponto = new Ellipse { Width = 5, Height = 5, Fill = cheio };
            else if (idx < presentes)
                ponto = new Ellipse { Width = 5, Height = 5, Fill = baseTraco };
            else
                ponto = new Ellipse { Width = 5, Height = 5, Stroke = baseTraco, StrokeThickness = 1 };

            Grid.SetColumn(ponto, idx / linhas);
            Grid.SetRow(ponto, idx % linhas);
            grade.Children.Add(ponto);
        }
        return grade;
    }

    Button LinhaDeEvidencia(AchadoExecucao a, bool divisoria)
    {
        var cor = Situacoes[a.Situacao].Cor;
        var glifoClasse = cor switch
        {
            "g" => Glifos.Marca,
            "r" => Glifos.NaoConfigurado,
            "a" => Glifos.Avisos,
            _ => Glifos.Original,
        };
        var nomeClasse = Classificacao(a);
        var rotuloClasse = nomeClasse == "Informações divergentes" ? "Divergência" : nomeClasse;

        var grade = new Grid { ColumnSpacing = 14, Padding = new Thickness(16, 11, 16, 11), MinHeight = 56 };
        grade.ColumnDefinitions.Add(new() { Width = GridLength.Auto, MinWidth = 142 });
        grade.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        grade.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grade.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        FrameworkElement seloClasse;
        if (cor == "conferir")
        {
            seloClasse = Selo(rotuloClasse, "MnTagConferir", "MnTagTextoConferir");
            seloClasse.HorizontalAlignment = HorizontalAlignment.Left;
        }
        else
        {
            var pilhaSelo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            pilhaSelo.Children.Add(Glifo(glifoClasse, "MnGlifoNeutro", Tipografia.Glifo13));
            pilhaSelo.Children.Add(Texto(rotuloClasse, "MnSeloEvidenciaTexto"));
            var bordaSelo = new Border { Style = Estilo<Style>("MnSeloEvidencia"), Child = pilhaSelo };
            AutomationProperties.SetName(bordaSelo, nomeClasse);
            seloClasse = bordaSelo;
        }
        grade.Children.Add(seloClasse);

        var texto = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var titulo = Texto(a.Titulo, "MnCorpoForte");
        titulo.TextWrapping = TextWrapping.Wrap;
        texto.Children.Add(titulo);
        if (!string.IsNullOrWhiteSpace(a.Id))
        {
            var sub = Texto(a.Id, "MnLegenda");
            sub.TextWrapping = TextWrapping.Wrap;
            texto.Children.Add(sub);
        }
        Grid.SetColumn(texto, 1);
        grade.Children.Add(texto);

        var textoVerif = a.Verificado ? "Verificada" : "Preliminar";
        var pilhaVerif = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        var iconeVerif = Glifo(a.Verificado ? Glifos.Concluido : Glifos.Relogio, a.Verificado ? "MnGlifo" : "MnGlifoNeutro", Tipografia.Glifo12);
        if (a.Verificado) iconeVerif.Foreground = Estilo<Brush>("MnVerdeTexto");
        pilhaVerif.Children.Add(iconeVerif);
        var rotuloVerif = Texto(textoVerif, "MnLegenda");
        if (a.Verificado) rotuloVerif.Foreground = Estilo<Brush>("MnVerdeTexto");
        pilhaVerif.Children.Add(rotuloVerif);
        var seloVerif = Id(new Border { Padding = new Thickness(6, 2, 2, 2), VerticalAlignment = VerticalAlignment.Center, Child = pilhaVerif }, "verification");
        AutomationProperties.SetName(seloVerif, textoVerif);
        Grid.SetColumn(seloVerif, 2);
        grade.Children.Add(seloVerif);

        var seta = Glifo(Glifos.ExpandirLinha, "MnGlifoNeutro", Tipografia.Glifo12);
        Grid.SetColumn(seta, 3);
        grade.Children.Add(seta);

        var botao = LinhaClicavel(grade, a.Titulo, divisoria, "Mostra a situação desta evidência e se ela já foi verificada.", () => Mostrar(a.Id + " · " + a.Titulo,
            Situacoes[a.Situacao].Texto + " · " + (a.Verificado ? "Verificada" : "Preliminar")));
        Movimento.DeslocarSeta(botao, seta);
        return botao;
    }

    // ── Etapas ──

    void PaginaEtapas()
    {
        botoesListaEtapasUI.Clear();
        var subtitulo = MonitorChatGpt is null ? "Acompanhe as etapas e os registros de execução."
            : $"Acompanhe os grupos do {OrquestradorAnalise.NomeDoPlugin(ProvedorDoMonitor)} e a conferência do relatório.";
        Adicionar(TituloDePagina(Glifos.Lista, "Etapas da análise", subtitulo,
            emCurso ? TagAoVivo("Em andamento") : Selo(TituloStatus.Text, "MnTag", "MnTagTexto")), 0);
        var atual = IndiceEtapaAberta;
        var lista = Cartao();
        Elevar(lista);
        var pilha = new StackPanel();
        for (var i = 0; i < etapasMostradas.Length; i++)
        {
            var (nome, estado) = etapasMostradas[i];
            var aberta = i == atual;
            var p = PercentualDaEtapa(nome, estado);
            var linha = new StackPanel();
            var cabeca = new Grid { ColumnSpacing = 14, Padding = new Thickness(16, 12, 16, 12) };
            cabeca.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            cabeca.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            cabeca.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            cabeca.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            cabeca.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            cabeca.Children.Add(IconeDaEtapa(nome, estado));
            var textos = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            textos.Children.Add(Texto(nome, "MnCorpoForte"));
            textos.Children.Add(Texto(DescricaoDaEtapa(nome), "MnSecundario"));
            Grid.SetColumn(textos, 1);
            cabeca.Children.Add(textos);
            if (!aberta)
            {
                var pct = Texto(TextoPercentualEtapa(p), estado == EstadoEtapa.Pendente ? "MnLegenda" : "MnVerdeForte");
                pct.Visibility = Visivel(p.Valor.HasValue);
                atualizarCamposEtapas.Add(() =>
                {
                    var percentual = PercentualDaEtapa(nome, estado);
                    AtualizarTexto(pct, TextoPercentualEtapa(percentual));
                    var visibilidade = Visivel(percentual.Valor.HasValue);
                    if (pct.Visibility != visibilidade) pct.Visibility = visibilidade;
                });
                pct.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(pct, 2);
                cabeca.Children.Add(pct);
            }
            var conferir = FaltaConferirEtapa(nome, estado);
            var selo = conferir ? Selo("Conferir", "MnTagAtencao", "MnTagTextoAtencao") : SeloDaEtapa(estado);
            if (estado == EstadoEtapa.Agora && execucaoAtivaNaBarra && emCurso && MonitorChatGpt is null)
                selo = SituacaoEModeloDaEtapa(selo, nome);
            Grid.SetColumn(selo, 3);
            cabeca.Children.Add(selo);
            var seta = Glifo(aberta ? Glifos.Anterior : Glifos.Proximo, "MnGlifoNeutro", 12);
            Grid.SetColumn(seta, 4);
            cabeca.Children.Add(seta);
            linha.Children.Add(cabeca);
            if (aberta) linha.Children.Add(MonitorChatGpt is { } chatGpt
                ? FaixaDaEtapaChatGpt(chatGpt, IdDaEtapa(nome), estado)
                : FaixaDaEtapaAberta(i, nome, estado, p));
            var indice = i;
            var botao = LinhaClicavel(linha, $"{nome} · {(conferir ? "Conferir" : SituacaoDaEtapa(estado, execucaoAtivaNaBarra))}", i > 0,
                aberta ? "Recolhe os detalhes desta etapa." : "Mostra os detalhes do andamento desta etapa.", () =>
            {
                etapaAberta = aberta ? -1 : indice;
                AtualizarMonitor();
            });
            botoesListaEtapasUI.Add(botao);
            AutomationProperties.SetItemStatus(botao, aberta ? "Aberta" : "Fechada");
            if (aberta)
            {
                var destaque = new Grid();
                destaque.Children.Add(botao);
                destaque.Children.Add(new Rectangle { Width = 3, HorizontalAlignment = HorizontalAlignment.Left, Style = Estilo<Style>("MnFormaVerde") });
                pilha.Children.Add(destaque);
            }
            else pilha.Children.Add(botao);
        }
        lista.Child = pilha;
        Adicionar(lista, 18);
        if (MonitorChatGpt?.Roteiro is { } roteiro)
        {
            var paineis = new PainelQuebra { Espaco = 8 };
            foreach (var (trabalho, plano) in roteiro.Planos)
            {
                var titulo = trabalho == RoteiroCodex.Coordenador ? "Roteiro do Codex" : "Codex · " + trabalho.Replace('-', ' ');
                ListaDeVerificacao(paineis, titulo, plano.Passos.Select(p =>
                    (p.Estado == "in_progress" ? "Em andamento · " + p.Texto : p.Texto, (bool?)(p.Estado == "completed"))));
            }
            Adicionar(paineis, 12);
        }
        Adicionar(BotaoAcao(Glifos.Recentes, "Ver registros", AbrirLogDoMonitorNativo), 14);
    }

    void AbrirLogDoMonitorNativo() => AbasMonitor.SelectedItem = AbasMonitor.MenuItems.OfType<NavigationViewItem>().First(i => Equals(i.Content, "Log"));

    FrameworkElement IconeDaEtapa(string nome, EstadoEtapa estado)
    {
        var glifo = FaltaConferirEtapa(nome, estado) ? Glifos.Avisos : estado == EstadoEtapa.Feita ? Glifos.Concluido : IdDaEtapa(nome) switch
        {
            "prepare" or "preparar_fontes" => Glifos.Pasta,
            "analyze" or "analisar_grupos" => Glifos.Relatorio,
            "final_review" or "auditar_relatorio" => Glifos.Marca,
            _ => Glifos.EmitirProcessoAprovado,
        };
        var estilo = estado switch
        {
            EstadoEtapa.Feita => "MnIconeTile",
            EstadoEtapa.Agora => "MnIconeTileAtivo",
            _ => "MnIconeTileNeutro",
        };
        var icone = IconeEmLadrilho(glifo, estilo, 32);
        if (estado == EstadoEtapa.Agora && ((Border)icone).Child is FontIcon f) f.Foreground = Estilo<Brush>("TextOnAccentFillColorPrimaryBrush");
        if (estado is EstadoEtapa.Pendente or EstadoEtapa.Erro && ((Border)icone).Child is FontIcon fp) fp.Foreground = Estilo<Brush>("TextFillColorSecondaryBrush");
        return icone;
    }

    FrameworkElement SeloDaEtapa(EstadoEtapa estado)
    {
        var texto = SituacaoDaEtapa(estado, execucaoAtivaNaBarra);
        FrameworkElement selo = estado switch
        {
            EstadoEtapa.Agora when execucaoAtivaNaBarra && emCurso => TagAoVivo(texto),
            EstadoEtapa.Feita or EstadoEtapa.Agora => Selo(texto, "MnTagSucesso", "MnTagTextoSucesso"),
            _ => Selo(texto, "MnTag", "MnTagTexto"),
        };
        selo.MinWidth = 110;
        return selo;
    }

    FrameworkElement SituacaoEModeloDaEtapa(FrameworkElement selo, string etapa)
    {
        var pilha = new StackPanel { Width = 156, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        selo.HorizontalAlignment = HorizontalAlignment.Stretch;
        pilha.Children.Add(selo);
        var linhas = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        var corpo = new Grid { ColumnSpacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        corpo.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        corpo.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var marca = new Image { Width = 17, Height = 17, Stretch = Stretch.Uniform };
        var fundoMarca = new Border { Width = 23, Height = 23, CornerRadius = MotorInterface.RaioSelo,
            Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = marca,
            VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(fundoMarca, AccessibilityView.Raw);
        corpo.Children.Add(fundoMarca);
        Grid.SetColumn(linhas, 1);
        corpo.Children.Add(linhas);
        var cartao = Id(new Border { Style = Estilo<Style>("MnTag"), Padding = new Thickness(7, 8, 7, 8),
            MinHeight = 40, Child = corpo }, "modelCard");
        pilha.Children.Add(cartao);
        string? textoAnterior = null, rotaAnterior = null;
        void Atualizar()
        {
            var dado = leituraExibida;
            var modelos = dado is not null && dado.EtapaEmExecucao == IdDaEtapa(etapa)
                && !string.IsNullOrWhiteSpace(dado.ModelosEmExecucao) ? dado.ModelosEmExecucao : null;
            var texto = modelos ?? ExecutorAtual() ?? "Aguardando identificação do modelo";
            var marcaDaRota = modelos is null ? null : dado?.Rota switch
            {
                "codex" => "openai.svg",
                "claude" => "claude-color.svg",
                "antigravity" => "antigravity.png",
                _ => null
            };
            if (texto == textoAnterior && marcaDaRota == rotaAnterior) return;
            if (marcaDaRota != rotaAnterior || textoAnterior is null)
            {
                fundoMarca.Visibility = Visivel(marcaDaRota is not null);
                corpo.ColumnSpacing = marcaDaRota is null ? 0 : 6;
                marca.Source = marcaDaRota switch
                {
                    null => null,
                    "antigravity.png" => new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Recursos/Provedores/antigravity.png")),
                    _ => new Microsoft.UI.Xaml.Media.Imaging.SvgImageSource(new Uri("ms-appx:///Recursos/Provedores/" + marcaDaRota)),
                };
            }
            linhas.Children.Clear();
            foreach (var sessao in texto.Split(" / ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var partes = sessao.Split(" · ", 2, StringSplitOptions.TrimEntries);
                var nome = Texto(partes[0], "MnCorpoForte");
                nome.FontSize = Tipografia.Legenda;
                nome.TextWrapping = TextWrapping.Wrap;
                nome.TextAlignment = marcaDaRota is null ? TextAlignment.Center : TextAlignment.Left;
                linhas.Children.Add(nome);
                if (partes.Length == 2)
                {
                    var esforco = Texto(partes[1], "MnLegenda");
                    esforco.TextWrapping = TextWrapping.Wrap;
                    linhas.Children.Add(esforco);
                }
            }
            AutomationProperties.SetName(cartao, texto);
            ToolTipService.SetToolTip(cartao, texto);
            textoAnterior = texto;
            rotaAnterior = marcaDaRota;
        }
        Atualizar();
        atualizarCamposEtapas.Add(Atualizar);
        return pilha;
    }

    /// <summary>Etapa aberta: numa linha só, anel + situação | frentes de seções com minibarra | modelo da IA.</summary>
    FrameworkElement FaixaDaEtapaAberta(int i, string nome, EstadoEtapa estado, (double? Valor, bool Aproximado) p)
    {
        var faixa = new Grid { ColumnSpacing = 20, Padding = new Thickness(62, 0, 16, 16) };
        faixa.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        faixa.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        faixa.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        var guia = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        var anel = new Grid { Width = 52, Height = 52 };
        var arco = new AnelDeProgresso(52);
        var ativa = estado == EstadoEtapa.Agora && emCurso && execucaoAtivaNaBarra;
        arco.Mostrar(p.Valor, ativa);
        anel.Children.Add(arco);
        var pct = Id(Texto(TextoPercentualEtapa(p), "MnVerdeForte"), "stagePercent");
        pct.FontSize = Tipografia.Legenda;
        pct.HorizontalAlignment = HorizontalAlignment.Center;
        pct.VerticalAlignment = VerticalAlignment.Center;
        anel.Children.Add(pct);
        guia.Children.Add(anel);
        var situacao = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var origem = linhasEtapas[i];
        var resultado = Id(Texto(origem.Resultado.Text, "MnCorpoForte"), "result");
        situacao.Children.Add(resultado);
        atualizarCamposEtapas.Add(() =>
        {
            AtualizarTexto(resultado, origem.Resultado.Text);
            var progresso = PercentualDaEtapa(nome, estado);
            if (progresso == p) return;
            AtualizarTexto(pct, TextoPercentualEtapa(progresso));
            if (p.Valor != progresso.Valor) arco.Mostrar(progresso.Valor, ativa);
            p = progresso;
        });
        situacao.Children.Add(Texto("Resultados recebidos nesta etapa", "MnLegenda"));
        guia.Children.Add(situacao);
        faixa.Children.Add(guia);

        var id = IdDaEtapa(nome);
        IReadOnlyList<FrenteAnalise> frentes = id == "analyze" ? detalhesEtapas.Frentes : [];
        if (id == "analyze" && detalhesEtapas.Grupos.Count > 0)
        {
            var grupos = new PainelQuebra { Espaco = 10, EspacoLinhas = 10 };
            for (var k = 0; k < detalhesEtapas.Grupos.Count; k++)
            {
                var indice = k;
                var grupo = detalhesEtapas.Grupos[indice];
                var painel = new Border { Style = Estilo<Style>("MnPainel"), Width = 220 };
                var pilha = new StackPanel { Spacing = 6 };
                var titulo = Texto(grupo.Nome, "MnCorpoForte");
                var contagem = Texto("", "MnLegenda");
                var barra = BarraFina(0, "MnFormaVerde");
                void Preencher(GrupoAnalise g)
                {
                    AtualizarTexto(titulo, g.Nome);
                    AtualizarTexto(contagem, g.Concluido ? "Concluído" : $"{g.Prontas} de {g.Total} verificações");
                    contagem.Style = Estilo<Style>(g.Concluido ? "MnVerdeForte" : "MnLegenda");
                    AtualizarBarraFina(barra, g.Total > 0 ? 100d * g.Prontas / g.Total : 0);
                }
                Preencher(grupo);
                atualizarCamposEtapas.Add(() =>
                {
                    var novo = detalhesEtapas.Grupos[indice];
                    if (grupo == novo) return;
                    Preencher(novo);
                    grupo = novo;
                });
                pilha.Children.Add(titulo);
                pilha.Children.Add(contagem);
                pilha.Children.Add(barra);
                painel.Child = pilha;
                grupos.Children.Add(painel);
            }
            Grid.SetColumn(grupos, 1);
            faixa.Children.Add(grupos);
        }
        else if (frentes.Count > 0)
        {
            var grade = new Grid { ColumnSpacing = 10, VerticalAlignment = VerticalAlignment.Center };
            for (var k = 0; k < frentes.Count; k++)
            {
                var f = frentes[k];
                grade.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
                var painel = new Border { Style = Estilo<Style>("MnPainel") };
                var pilha = new StackPanel { Spacing = 6 };
                var topo = new Grid();
                topo.Children.Add(Texto($"Seções {f.Inicio}–{f.Fim}", "MnCorpoForte"));
                var conta = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                var marca = Glifo(Glifos.Marca, "MnGlifo", 11);
                marca.Visibility = Visivel(f.Concluida);
                conta.Children.Add(marca);
                var quantidade = Id(Texto($"{f.Prontas} de {f.Total}", f.Concluida ? "MnVerdeForte" : "MnLegenda"), "count" + k);
                conta.Children.Add(quantidade);
                topo.Children.Add(conta);
                pilha.Children.Add(topo);
                var barra = BarraFina(f.Total > 0 ? 100d * f.Prontas / f.Total : 0, "MnFormaVerde");
                pilha.Children.Add(barra);
                var indice = k;
                atualizarCamposEtapas.Add(() =>
                {
                    var nova = detalhesEtapas.Frentes[indice];
                    if (f == nova) return;
                    marca.Visibility = Visivel(nova.Concluida);
                    AtualizarTexto(quantidade, $"{nova.Prontas} de {nova.Total}");
                    quantidade.Style = Estilo<Style>(nova.Concluida ? "MnVerdeForte" : "MnLegenda");
                    AtualizarBarraFina(barra, nova.Total > 0 ? 100d * nova.Prontas / nova.Total : 0);
                    ToolTipService.SetToolTip(painel, nova.Atividade);
                    f = nova;
                });
                painel.Child = pilha;
                if (!string.IsNullOrWhiteSpace(f.Atividade)) ToolTipService.SetToolTip(painel, f.Atividade);
                Elevar(painel);
                Grid.SetColumn(painel, k);
                grade.Children.Add(painel);
            }
            Grid.SetColumn(grade, 1);
            faixa.Children.Add(grade);
        }
        if (estado == EstadoEtapa.Agora && execucaoAtivaNaBarra && emCurso) return faixa;
        var modelo = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(16, 0, 0, 0), BorderThickness = MotorInterface.BordaEsquerda };
        modelo.BorderBrush = Estilo<Brush>("DividerStrokeColorDefaultBrush");
        modelo.Children.Add(Texto("Modelo", "MnLegenda"));
        var executor = Texto(origem.Executor.Text, "MnCorpoForte");
        modelo.Children.Add(executor);
        modelo.Visibility = origem.Executor.Visibility;
        atualizarCamposEtapas.Add(() =>
        {
            AtualizarTexto(executor, origem.Executor.Text);
            if (modelo.Visibility != origem.Executor.Visibility) modelo.Visibility = origem.Executor.Visibility;
        });
        Grid.SetColumn(modelo, 2);
        faixa.Children.Add(modelo);
        return faixa;
    }

    // ── Detalhes ──

    internal string ModelosConfigurados { get; set; } = "";
    long versaoConferenciaNumerica;
    ConferenciaNumerica? conferenciaExibida;
    internal ConferenciaNumerica? ConferenciaNumericaExibida
    {
        get => conferenciaExibida;
        set
        {
            if (Equals(conferenciaExibida, value)) return;
            conferenciaExibida = value;
            versaoConferenciaNumerica++;
        }
    }

    void PaginaDetalhes()
    {
        Adicionar(TituloDePagina(Glifos.Documento, "Detalhes da análise", "Plano, registros e resultados de cada etapa do processo.",
            Selo(etapasMostradas.Length == 1 ? "1 etapa mapeada" : $"{etapasMostradas.Length} etapas mapeadas", "MnTagSucesso", "MnTagTextoSucesso")), 0);
        var modelos = Cartao();
        var grade = new StackPanel { Spacing = 5, Margin = new Thickness(16, 12, 16, 12) };
        grade.Children.Add(Texto(esperaPlugin ? "Execução em espera" : emCurso ? "Executor em atividade" : "Modelos configurados para esta análise", "MnCorpoForte"));
        grade.Children.Add(Texto(esperaPlugin ? AtividadeChatGpt ?? "Aguardando retomada da análise"
            : emCurso ? ExecutorAtual() ?? "Aguardando registro"
            : string.IsNullOrEmpty(ModelosConfigurados) ? "Modelos ainda não informados" : ModelosConfigurados, "MnSecundario"));
        modelos.Child = grade;
        Adicionar(modelos, 12);
        if (MonitorChatGpt is { Rodadas.Count: > 0, Reauditoria: false } monitor)
            Adicionar(CartoesDosGrupos(monitor.Rodadas, false, default), 12);
        var lista = Cartao();
        Elevar(lista);
        var pilha = new StackPanel();
        for (var i = 0; i < etapasMostradas.Length; i++)
        {
            var (nome, estado) = etapasMostradas[i];
            var feita = estado == EstadoEtapa.Feita;
            var id = IdDaEtapa(nome);
            var linha = new StackPanel { BorderThickness = i > 0 ? MotorInterface.BordaSuperior : MotorInterface.SemBorda, BorderBrush = Estilo<Brush>("DividerStrokeColorDefaultBrush") };
            var cabeca = new Grid { ColumnSpacing = 12, Padding = new Thickness(16, 12, 16, 12) };
            cabeca.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            cabeca.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            cabeca.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            cabeca.Children.Add(IconeDaEtapa(nome, estado));
            var textos = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
            textos.Children.Add(Id(Texto($"{i + 1:00}  {nome}", "MnCorpoForte"), "stage"));
            textos.Children.Add(Texto(EscopoDaEtapa(id, nome), "MnSecundario"));
            Grid.SetColumn(textos, 1);
            cabeca.Children.Add(textos);
            var direita = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            var uso = (consumoExibido ?? []).Where(u => u.Etapa == id).ToArray();
            var executor = linhasEtapas.ElementAtOrDefault(i)?.Executor.Text;
            direita.Children.Add(SeloDaEtapa(estado));
            Grid.SetColumn(direita, 2);
            cabeca.Children.Add(direita);
            linha.Children.Add(cabeca);
            // Modelo e medições numa linha própria (quebra se não couber), sem disputar espaço com o nome da etapa.
            var fatos = new[] { executor }.Concat(uso.SelectMany(u => TextoConsumo.Metricas(u).Select(m => $"{m.Rotulo} · {m.Valor}"))).Where(f => !string.IsNullOrWhiteSpace(f)).ToArray();
            if (fatos.Length > 0)
            {
                var fichas = new PainelQuebra { Espaco = 6, EspacoLinhas = 6, Margin = new Thickness(62, 0, 16, 12) };
                foreach (var fato in fatos) fichas.Children.Add(Selo(fato!, "MnTag", "MnTagTexto"));
                linha.Children.Add(fichas);
            }

            var paineis = new PainelQuebra { Espaco = 12, EspacoLinhas = 12, Margin = new Thickness(62, 0, 16, 16) };
            var plano = id is null ? null : detalhesEtapas.DescricoesDoPlano.GetValueOrDefault(id);
            if (plano?.StartsWith("Saídas previstas: ", StringComparison.Ordinal) == true)
                ListaDeVerificacao(paineis, "Entregas previstas", DividirEntregas(plano["Saídas previstas: ".Length..]).Select(t => (t, (bool?)feita)));
            else if (!string.IsNullOrWhiteSpace(plano))
                ListaDeVerificacao(paineis, "Plano do preparo", Linhas(plano).Select(t => (t, (bool?)feita)));
            ListaDeVerificacao(paineis, "Passos da IA", uso.Where(u => u.Plano != null).Select(u => u.Plano!).Distinct().SelectMany(Linhas).Select(t => (t, (bool?)feita)));
            if (id == "analyze" && detalhesEtapas.Grupos.Count > 0)
                ListaDeVerificacao(paineis, "Grupos de análise", detalhesEtapas.Grupos.Select(g => (
                    $"{g.Nome} · {g.Prontas} de {g.Total} verificações", (bool?)g.Concluido)));
            else if (id == "analyze")
                ListaDeVerificacao(paineis, "Frentes de análise", detalhesEtapas.Frentes.Select(f => (
                    $"Seções {f.Inicio}–{f.Fim} · {f.Prontas} de {f.Total}" + (string.IsNullOrWhiteSpace(f.Atividade) ? "" : " · " + f.Atividade), (bool?)(feita || f.Concluida))));
            var registros = id is null ? null : detalhesEtapas.Registros.GetValueOrDefault(id);
            ListaDeVerificacao(paineis, "Registros da execução", Linhas(registros).Select(t => (t == "nova" ? "Sessão iniciada" : t, (bool?)true)));
            ListaDeVerificacao(paineis, "Objeções", detalhesEtapas.Objecoes.Where(o => o.Etapa == id).Select(o => (FluxoNovoRelatorio.TextoObjecao(o), (bool?)null)));
            if (paineis.Children.Count > 0) linha.Children.Add(paineis);
            pilha.Children.Add(linha);
        }
        lista.Child = pilha;
        Adicionar(lista, 18);

        foreach (var (titulo, itens, situacao) in new (string, IEnumerable<string>, bool?)[]
        {
            ("Avisos e consertos registrados", detalhesEtapas.Validacoes, null),
            ("Última mensagem", PainelUltimaMensagem.Visibility == Visibility.Visible ? [TextoUltimaMensagem.Text] : [], true),
        })
        {
            var linhas = itens.Where(t => !string.IsNullOrWhiteSpace(t)).ToArray();
            if (linhas.Length == 0) continue;
            var extra = new PainelQuebra();
            ListaDeVerificacao(extra, titulo, linhas.Select(t => (t, situacao)));
            if (extra.Children.FirstOrDefault() is Border painel)
            {
                extra.Children.Clear();
                painel.Style = Estilo<Style>("MnCartao");
                painel.Padding = new Thickness(16, 12, 16, 12);
                Elevar(painel);
                Adicionar(painel, 12);
            }
        }
    }

    string EscopoDaEtapa(string? id, string nome) => id switch
    {
        "prepare" => "Identificar as peças atuais, organizar as pranchas e levantar os documentos, as cotas e os dados de enquadramento que precisam de conferência.",
        "analyze" => "Conferir os grupos do plano, localizar cada achado na peça e na página e registrar as evidências e os cálculos que sustentam o relatório.",
        "technical_audit" => "Confrontar cada achado com a figura citada, reabrir o original quando necessário e conferir o mérito, as referências e os cálculos.",
        "audit" => "Conferir a integridade do manifesto e dos controles certificados na auditoria técnica.",
        "produce" => "Montar o PDF no modelo oficial e conferir se os textos, cálculos e figuras reproduzem os dados aprovados.",
        "final_review" => "Inspecionar cada página do PDF e verificar as assinaturas de integridade dos arquivos antes da entrega.",
        _ => DescricaoDaEtapa(nome),
    };

    static IEnumerable<string> Linhas(string? texto) =>
        (texto ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);

    static IEnumerable<string> DividirEntregas(string texto) =>
        System.Text.RegularExpressions.Regex.Split(texto, @", (?![^()]*\))").Select(t => t.Trim()).Where(t => t.Length > 0);

    /// <summary>Painel com ✓ (concluído), ○ (pendente) ou ! (atenção, quando <c>null</c>) na frente de cada item e a contagem de concluídos.</summary>
    void ListaDeVerificacao(Panel destino, string titulo, IEnumerable<(string Texto, bool? Feito)> itens)
    {
        var lista = itens.Where(i => !string.IsNullOrWhiteSpace(i.Texto)).ToArray();
        if (lista.Length == 0) return;
        var painel = new Border { Style = Estilo<Style>("MnPainel"), Width = 300 };
        var pilha = new StackPanel { Spacing = 6 };
        var topo = new Grid();
        topo.Children.Add(Texto(titulo, "MnCorpoForte"));
        var conta = Texto($"{lista.Count(i => i.Feito == true)}/{lista.Length}", "MnLegenda");
        conta.HorizontalAlignment = HorizontalAlignment.Right;
        topo.Children.Add(conta);
        pilha.Children.Add(topo);
        foreach (var (texto, feito) in lista)
        {
            var linha = new Grid { ColumnSpacing = 8 };
            linha.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            linha.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            var marca = new Grid { Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) };
            if (feito == true)
            {
                marca.Children.Add(new Ellipse { Style = Estilo<Style>("MnPontoVerde") });
                var ok = Glifo(Glifos.Marca, "MnGlifo", 9);
                ok.Foreground = Estilo<Brush>("TextOnAccentFillColorPrimaryBrush");
                marca.Children.Add(ok);
                AutomationProperties.SetName(marca, "Concluído");
            }
            else if (feito == false)
            {
                marca.Children.Add(new Ellipse { Stroke = Estilo<Brush>("MnCinzaMedio"), StrokeThickness = 1.5 });
                AutomationProperties.SetName(marca, "Pendente");
            }
            else
            {
                marca.Children.Add(new Ellipse { Fill = Estilo<Brush>("SystemFillColorCautionBackgroundBrush"), Stroke = Estilo<Brush>("SystemFillColorCautionBrush"), StrokeThickness = 1 });
                var aviso = Glifo("!", "MnGlifo", 10);
                aviso.FontFamily = Tipografia.Interface;
                aviso.FontWeight = Tipografia.PesoNegrito;
                aviso.Foreground = Estilo<Brush>("SystemFillColorCautionBrush");
                marca.Children.Add(aviso);
                AutomationProperties.SetName(marca, "Atenção");
            }
            linha.Children.Add(marca);
            var t = Id(Texto(texto, feito == false ? "MnSecundario" : "MnCorpo"), "item");
            t.TextWrapping = TextWrapping.Wrap;
            t.TextTrimming = TextTrimming.None;
            t.IsTextSelectionEnabled = true;
            Grid.SetColumn(t, 1);
            linha.Children.Add(t);
            pilha.Children.Add(linha);
        }
        painel.Child = pilha;
        Elevar(painel);
        destino.Children.Add(painel);
    }

    // ── Consumo ──

    (long? Total, long? Entrada, long? Saida, long? Cache, long? Nova, bool Parcial, DateTimeOffset? Hora) TotaisMedidos(IReadOnlyList<UsoEtapa> ia)
    {
        static long? Tokens(UsoEtapa l) => l.Total ?? (l.Executor is "Claude" or "Antigravity" && l.EntradaIncluiCache != true
            ? l.Entrada + l.Saida + (l.CacheLido ?? 0) + (l.CacheGravado ?? 0) : l.Entrada + l.Saida);
        static bool Parcial(UsoEtapa l) => Tokens(l) is null || (l.Total is null && l.EntradaIncluiCache == false &&
            (l.CacheLido is null || (l.Executor == "Claude" && l.CacheGravado is null)));
        var total = SomaMedida(ia.Select(Tokens));
        if (MonitorChatGpt is null && ConsumoDoPlugin is null && leituraExibida is { Total: { } atual } leitura && (total is null || atual >= total))
            return (atual, leitura.Entrada, leitura.Saida, leitura.CacheLido,
                leitura.CacheLido <= leitura.Entrada ? leitura.Entrada - leitura.CacheLido : null,
                leitura.TokensParciais, leitura.TokensObservadosEm);
        var cache = EntradasComCache(ia);
        return (total, SomaMedida(ia.Select(e => e.Entrada)), SomaMedida(ia.Select(e => e.Saida)),
            SomaMedida(ia.Select(e => e.CacheLido)), cache is { } c ? (long?)c.Nova : null, ia.Any(Parcial), null);
    }

    internal ConsumoDoPlugin? ConsumoDoPlugin { get; set; }
    internal string? ArquivoDoDiario { get; set; }

    void PaginaConsumo()
    {
        var plugin = MonitorChatGpt is not null || ConsumoDoPlugin is not null;
        var provedor = ConsumoDoPlugin?.ProvedorEfetivo ?? ProvedorDoMonitor;
        var exibirCotas = !plugin || provedor == Provedor.ChatGpt;
        var exibirGravacao = plugin && provedor == Provedor.Claude;
        IReadOnlyList<UsoEtapa> uso = plugin
            ? ConsumoDoPlugin is { } consumo ? [consumo.UsoDaSessao()] : []
            : consumoExibido ?? [];
        var ia = uso.Where(e => e.Executor != UsoDasIas.Programa).ToArray();
        var fichas = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var totais = TotaisMedidos(ia);
        var total = totais.Total is { } t ? TextoConsumo.Numero(t) : ConsumoDoPlugin?.Fim.HasValue == true ? "Sem medição" : "Aguardando medição";
        var parcial = totais.Parcial || ConsumoDoPlugin?.ContagemParcial == true;
        fichas.Children.Add(Selo((parcial ? "Tokens parciais · " : "Tokens totais · ") + total, "MnTag", "MnTagTexto"));
        if (totais.Hora is { } hora)
            fichas.Children.Add(Selo("Medidos às " + hora.ToLocalTime().ToString("HH:mm:ss"), "MnTag", "MnTagTexto"));
        var subtitulo = exibirCotas ? "Tokens, cotas e tempo gastos pela análise até agora."
            : $"{Provedores.Nome(provedor)} · Tokens informados e duração da análise.";
        Adicionar(TituloDePagina(Glifos.Grafico, "Consumo e desempenho", subtitulo, fichas), 0);

        // O anel de composição e a legenda precisam dividir o cartão mesmo com o menu lateral aberto.
        var graficos = new GradeAdaptavel { MaxColunas = exibirCotas ? 3 : 2, LarguraMinima = 390, Espaco = 12 };
        graficos.Children.Add(GraficoComposicao(ia));
        if (exibirCotas) graficos.Children.Add(GraficoCotas(ia));
        graficos.Children.Add(GraficoTempos(uso));
        Adicionar(graficos, 16);

        var executores = Cartao();
        var pilhaEx = new StackPanel();
        var descricao = !exibirCotas ? "Tokens registrados pelo coordenador e pelas sessões técnicas"
            : plugin ? "Variação da conta entre leituras comparáveis" : "Cota gasta por modelo de IA e recursos da máquina no processamento local";
        pilhaEx.Children.Add(CabecalhoDeSecao("Consumo por executor", descricao, null, true));
        foreach (var grupo in uso.GroupBy(NomeExecutor))
        {
            var r = grupo.Last();
            var local = r.Executor == UsoDasIas.Programa;
            var linha = new Grid { ColumnSpacing = 20, Padding = new Thickness(20, 12, 20, 12), BorderThickness = MotorInterface.BordaSuperior, BorderBrush = Estilo<Brush>("DividerStrokeColorDefaultBrush") };
            linha.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            linha.ColumnDefinitions.Add(new() { Width = new GridLength(1.3, GridUnitType.Star) });
            linha.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            linha.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            linha.Children.Add(SeloExecutor(local, 32));
            var quem = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            quem.Children.Add(Texto(plugin ? r.Executor : grupo.Key, "MnCorpoForte"));
            quem.Children.Add(Texto(plugin && r.Modelo is { Length: > 0 } modelo ? $"Coordenador · {modelo}"
                : string.Join(", ", grupo.Select(g => FluxoNovoRelatorio.NomeDaEtapa(g.Etapa)).Distinct()), "MnLegenda"));
            Grid.SetColumn(quem, 1);
            linha.Children.Add(quem);
            (string, string, double?, string?)[] medidas = local
                ? new (string, string, double?, string?)[] { ("CPU", $"{Ghz(r.CpuMediaMhz)} · pico {Ghz(r.CpuPicoMhz)}", null, null), ("RAM", r.RamPicoBytes is { } b ? $"{b / 1048576d:0.#} MiB" : "—", null, null) }
                : !exibirCotas ? [("Entrada", TextoConsumo.Numero(r.Entrada), null, null), ("Saída", TextoConsumo.Numero(r.Saida), null, null)]
                : [("Variação · 5 h", Pontos(r.Cota5h), r.Cota5h, "MnFormaOcre"), ("Variação · semana", Pontos(r.CotaSemana), r.CotaSemana, "MnFormaLilas")];
            for (var k = 0; k < medidas.Length; k++)
            {
                var (rotulo, valor, barra, cor) = medidas[k];
                var m = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                var topo = new LinhaComAcoes { LarguraMinimaDoTexto = 100 };
                topo.Children.Add(Texto(rotulo, "MnLegendaQuebra"));
                var v = Texto(valor, "MnCorpoForte");
                v.TextWrapping = TextWrapping.Wrap;
                topo.Children.Add(v);
                m.Children.Add(topo);
                if (cor is not null) m.Children.Add(BarraFina(Math.Clamp(barra ?? 0, 0, 100), cor));
                Grid.SetColumn(m, 2 + k);
                linha.Children.Add(m);
            }
            pilhaEx.Children.Add(linha);
        }
        if (uso.Count == 0) pilhaEx.Children.Add(Vazio("Aguardando medição."));
        executores.Child = pilhaEx;
        Elevar(executores);
        Adicionar(executores, 16);

        var tabela = Cartao();
        var pilhaTab = new StackPanel();
        var resumo = !plugin ? $"{uso.Select(u => u.Etapa).Distinct().Count()} de {etapasMostradas.Length} etapas com registro"
            : exibirCotas ? $"{ConsumoDoPlugin?.TurnosMedidos ?? 0} turno(s) com medição de tokens"
            : "Entrada e cache aparecem em colunas separadas.";
        pilhaTab.Children.Add(CabecalhoDeSecao(plugin ? "Consumo da sessão" : "Consumo por etapa", resumo, null, true));
        double[] colunas = exibirCotas ? [1.2, 1.6, .8, .8, .8, .8, .9, .9]
            : exibirGravacao ? [1.2, 1.6, .8, .8, .9, .9, .9] : [1.2, 1.6, .8, .8, .9, .9];
        GridLength[] larguras = [.. colunas.Select(c => new GridLength(c, GridUnitType.Star))];
        string[] extras = exibirCotas ? ["Cota 5 h", "Cota semanal"] : exibirGravacao ? ["Cache gravado"] : [];
        var cab = LinhaDeTabela(larguras, [plugin ? "Sessão" : "Etapa", "Executor", "Entrada", "Saída", "Cache lido", .. extras, "Tempo"], cabecalho: true);
        pilhaTab.Children.Add(cab);
        foreach (var r in uso)
        {
            var local = r.Executor == UsoDasIas.Programa;
            string[] medidas = exibirCotas ? [Pontos(r.Cota5h), Pontos(r.CotaSemana)] : exibirGravacao ? [TextoConsumo.Numero(r.CacheGravado)] : [];
            var linha = LinhaDeTabela(larguras, [FluxoNovoRelatorio.NomeDaEtapa(r.Etapa), plugin ? r.Executor : NomeExecutor(r), TextoConsumo.Numero(r.Entrada), TextoConsumo.Numero(r.Saida),
                TextoConsumo.Numero(r.CacheLido), .. medidas, r.Duracao is { } d ? FluxoNovoRelatorio.TempoLegivel(d, true) : "—"], local: local);
            var detalhes = string.Join("\n", TextoConsumo.Metricas(r).Select(m => $"{m.Rotulo} · {m.Valor}"));
            pilhaTab.Children.Add(LinhaClicavel(linha, $"{FluxoNovoRelatorio.NomeDaEtapa(r.Etapa)} · {NomeExecutor(r)}", true,
                "Detalha as medições de consumo deste executor na etapa selecionada.",
                () => Mostrar($"{FluxoNovoRelatorio.NomeDaEtapa(r.Etapa)} · {NomeExecutor(r)}", detalhes.Length > 0 ? detalhes : "Sem medição.")));
        }
        if (uso.Count == 0) pilhaTab.Children.Add(Vazio("Aguardando medição."));
        tabela.Child = pilhaTab;
        Elevar(tabela);
        Adicionar(tabela, 16);
        if (plugin)
        {
            Adicionar(CartaoChatGpt("Leituras da tentativa", ConsumoDoPlugin?.Texto() ?? "Aguardando a primeira leitura."), 12);
            Adicionar(BotaoAcao(Glifos.Recentes, "Ver log desta análise", AbrirLogDoMonitorNativo), 12);
        }
    }

    Grid LinhaDeTabela(GridLength[] larguras, string[] valores, bool cabecalho = false, bool local = false)
    {
        var linha = new Grid { ColumnSpacing = 12, Padding = new Thickness(20, cabecalho ? 8 : 10, 20, cabecalho ? 8 : 10) };
        if (cabecalho) linha.Style = Estilo<Style>("MnCabecalhoTabela");
        foreach (var l in larguras) linha.ColumnDefinitions.Add(new() { Width = l });
        for (var k = 0; k < valores.Length; k++)
        {
            FrameworkElement celula;
            if (!cabecalho && k == 1)
            {
                var ex = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                ex.Children.Add(SeloExecutor(local, 24));
                ex.Children.Add(Texto(valores[k], "MnCorpo"));
                celula = ex;
            }
            else
            {
                var t = Texto(cabecalho ? valores[k].ToUpper(CultureInfo.GetCultureInfo("pt-BR")) : valores[k],
                    cabecalho ? "MnLegenda" : k == 0 ? "MnCorpoForte" : "MnCorpo");
                if (cabecalho) { t.FontWeight = Tipografia.PesoForte; }
                if (k >= 2) t.HorizontalAlignment = HorizontalAlignment.Right;
                celula = t;
            }
            celula.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(celula, k);
            linha.Children.Add(celula);
        }
        return linha;
    }

    FrameworkElement SeloExecutor(bool local, double tamanho)
    {
        var selo = new Border { Width = tamanho, Height = tamanho, CornerRadius = new CornerRadius(tamanho / 4),
            Background = Estilo<Brush>(local ? "SubtleFillColorSecondaryBrush" : "MnIaFundo"), VerticalAlignment = VerticalAlignment.Center };
        var t = Texto(local ? "PC" : "IA", local ? "MnTagTexto" : "MnTagTextoIa");
        t.FontSize = tamanho > 28 ? Tipografia.Legenda : Tipografia.IndicadorCompacto;
        selo.Child = t;
        AutomationProperties.SetName(selo, local ? "Programa local" : "Inteligência artificial");
        return selo;
    }

    Border GraficoComposicao(IReadOnlyList<UsoEtapa> ia)
    {
        var cartao = CartaoDeGrafico("Composição dos tokens de entrada", "Quanto veio do cache e quanto foi processado de novo", out var corpo);
        var medidos = TotaisMedidos(ia);
        var soma = (decimal?)medidos.Nova + medidos.Cache;
        var percentual = soma is > 0 ? (double?)(100m * medidos.Cache / soma) : null;
        var grade = new Grid { ColumnSpacing = 20 };
        grade.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grade.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var anel = new Grid { Width = 112, Height = 112 };
        var cache = new AnelDeProgresso(112);
        cache.Mostrar(percentual);
        anel.Children.Add(cache);
        var centro = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var pct = Id(Texto(percentual is { } v ? $"{v.ToString("0.#", CultureInfo.GetCultureInfo("pt-BR"))}%" : "—", "MnValor"), "cachePercent");
        pct.HorizontalAlignment = HorizontalAlignment.Center;
        centro.Children.Add(pct);
        var em = Texto("em cache", "MnLegenda");
        em.HorizontalAlignment = HorizontalAlignment.Center;
        centro.Children.Add(em);
        anel.Children.Add(centro);
        grade.Children.Add(anel);
        var legenda = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        legenda.Children.Add(ItemDeLegenda("MnPontoVerde", "Cache lido", TextoConsumo.Numero(medidos.Cache)));
        legenda.Children.Add(ItemDeLegenda("MnPontoOcre", "Entrada nova", TextoConsumo.Numero(medidos.Nova)));
        legenda.Children.Add(new Border { Style = Estilo<Style>("MnDivisoria") });
        legenda.Children.Add(ItemDeLegenda("MnPontoLilas", "Saída gerada", TextoConsumo.Numero(medidos.Saida)));
        var saidaPct = soma is > 0 ? 100m * medidos.Saida / soma : null;
        legenda.Children.Add(Id(Texto(saidaPct is { } sp ? $"Saída: {sp.ToString("0.#", CultureInfo.GetCultureInfo("pt-BR"))}% do volume de entrada" : "Saída informada pela IA", "MnLegendaQuebra"), "outputHelp"));
        Grid.SetColumn(legenda, 1);
        grade.Children.Add(legenda);
        corpo.Children.Add(grade);
        return cartao;
    }

    Border GraficoCotas(IReadOnlyList<UsoEtapa> ia)
    {
        var cartao = CartaoDeGrafico("Uso das cotas", "Uso da conta e variação no intervalo observado", out var corpo);
        var curta = ia.LastOrDefault(r => r.Usada5h != null);
        var semana = ia.LastOrDefault(r => r.UsadaSemana != null);
        var leitura = MonitorChatGpt is null && ConsumoDoPlugin is null ? leituraExibida : null;
        var usadaCurta = leitura is null ? curta?.Usada5h : leitura.Usada5h;
        var usadaSemana = leitura is null ? semana?.UsadaSemana : leitura.UsadaSemana;
        var aneis = new Grid { ColumnSpacing = 12 };
        aneis.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        aneis.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var horaCurta = usadaCurta.HasValue ? ConsumoDoPlugin?.CotaMedida(300).Hora ?? leitura?.CotaObservadaEm : null;
        var horaSemana = usadaSemana.HasValue ? ConsumoDoPlugin?.CotaMedida(10080).Hora ?? leitura?.CotaSemanaObservadaEm : null;
        aneis.Children.Add(AnelDeCota("Cota de 5 h", usadaCurta, curta?.Cota5h, "MnArcoOcre", "MnTagTextoAtencao", "shortPercent", horaCurta));
        var s = AnelDeCota("Cota semanal", usadaSemana, semana?.CotaSemana, "MnArcoLilas", "MnTagTextoIa", "weeklyPercent", horaSemana);
        Grid.SetColumn(s, 1);
        aneis.Children.Add(s);
        corpo.Children.Add(aneis);
        var legenda = new PainelQuebra { Espaco = 14, EspacoLinhas = 6, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
        var esta = ItemDeLegenda("MnPontoOcre", "Variação da conta", null);
        esta.Children.Insert(1, new Ellipse { Width = 8, Height = 8, Style = Estilo<Style>("MnPontoLilas"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-4, 0, 0, 0) });
        legenda.Children.Add(esta);
        legenda.Children.Add(ItemDeLegenda("MnPontoCinza", "Uso anterior", null));
        legenda.Children.Add(ItemDeLegenda("MnPontoTrilho", "Disponível", null));
        corpo.Children.Add(legenda);
        return cartao;
    }

    StackPanel AnelDeCota(string titulo, double? usada, double? variacao, string arco, string estiloDelta, string id, DateTimeOffset? observado)
    {
        var pilha = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
        var anel = new Grid { Width = 96, Height = 96, HorizontalAlignment = HorizontalAlignment.Center };
        var total = usada ?? 0;
        var anterior = variacao is { } d ? Math.Max(0, total - Math.Min(d, total)) : total;
        anel.Children.Add(Anel(96, 7, variacao is null ? [(total, "MnArcoCinza")] : [(total, arco), (anterior, "MnArcoCinza")]));
        var centro = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var pct = Id(Texto(usada is { } u ? $"{u.ToString("0.#", CultureInfo.GetCultureInfo("pt-BR"))}%" : "—", "MnValor"), id);
        pct.FontSize = Tipografia.Bloco;
        pct.HorizontalAlignment = HorizontalAlignment.Center;
        centro.Children.Add(pct);
        var usadaT = Texto(usada.HasValue ? "usada" : leituraExibida?.CotaAplicavel == false ? "inaplicável"
            : id == "shortPercent" && leituraExibida?.SemJanela5h == true ? "cota semanal" : "sem leitura", "MnLegenda");
        usadaT.HorizontalAlignment = HorizontalAlignment.Center;
        centro.Children.Add(usadaT);
        anel.Children.Add(centro);
        pilha.Children.Add(anel);
        var t = Texto(titulo, "MnCorpoForte");
        t.HorizontalAlignment = HorizontalAlignment.Center;
        pilha.Children.Add(t);
        if (observado is { } hora)
            pilha.Children.Add(Texto(hora.ToLocalTime().ToString("dd/MM HH:mm:ss"), "MnLegenda"));
        var delta = Texto(Pontos(variacao) + " no intervalo", variacao is null ? "MnLegenda" : estiloDelta);
        delta.FontWeight = Tipografia.PesoNormal;
        delta.HorizontalAlignment = HorizontalAlignment.Center;
        pilha.Children.Add(delta);
        return pilha;
    }

    Border GraficoTempos(IReadOnlyList<UsoEtapa> uso)
    {
        var cartao = CartaoDeGrafico(MonitorChatGpt is null && ConsumoDoPlugin is null ? "Tempo por etapa" : "Tempo da sessão", TextoTempoAtivo.Text, out var corpo);
        legendaTempos = ((StackPanel)((Border)cartao).Child).Children.OfType<TextBlock>().Skip(1).FirstOrDefault();
        var grupos = uso.Where(r => r.Duracao != null).GroupBy(r => FluxoNovoRelatorio.NomeDaEtapa(r.Etapa))
            .Select(g => (Nome: g.Key, Segundos: g.Sum(r => r.Duracao!.Value.TotalSeconds), Lista: g.ToArray())).ToArray();
        var maximo = Math.Max(1, grupos.Select(g => g.Segundos).DefaultIfEmpty(1).Max());
        var pilha = new StackPanel { Spacing = 10 };
        foreach (var g in grupos)
        {
            var item = new StackPanel { Spacing = 4 };
            var topo = new LinhaComAcoes { LarguraMinimaDoTexto = 120 };
            var etapa = Texto(g.Nome, "MnCorpo");
            etapa.TextWrapping = TextWrapping.Wrap;
            topo.Children.Add(etapa);
            var v = Texto(g.Lista.Length == 1 ? FluxoNovoRelatorio.TempoLegivel(g.Lista[0].Duracao!.Value, true) : FluxoNovoRelatorio.TempoLegivel(TimeSpan.FromSeconds(g.Segundos), true), "MnLegenda");
            v.TextWrapping = TextWrapping.Wrap;
            topo.Children.Add(v);
            item.Children.Add(topo);
            item.Children.Add(BarraFina(100 * g.Segundos / maximo, "MnFormaVerde"));
            pilha.Children.Add(item);
        }
        if (grupos.Length == 0) pilha.Children.Add(Texto("Aguardando o primeiro registro de duração.", "MnLegenda"));
        corpo.Children.Add(pilha);
        return cartao;
    }

    Border CartaoDeGrafico(string titulo, string legenda, out StackPanel corpo)
    {
        var cartao = Cartao();
        cartao.Padding = new Thickness(16, 14, 16, 16);
        var pilha = new StackPanel { Spacing = 2 };
        pilha.Children.Add(Texto(titulo, "MnTituloSecao"));
        pilha.Children.Add(Texto(legenda, "MnLegendaQuebra"));
        corpo = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        pilha.Children.Add(corpo);
        cartao.Child = pilha;
        Elevar(cartao);
        return cartao;
    }

    StackPanel ItemDeLegenda(string ponto, string rotulo, string? valor)
    {
        var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        item.Children.Add(new Ellipse { Width = 8, Height = 8, Style = Estilo<Style>(ponto), VerticalAlignment = VerticalAlignment.Center });
        item.Children.Add(Texto(rotulo, valor is null ? "MnLegenda" : "MnCorpo"));
        if (valor is not null)
        {
            var grade = new Grid();
            grade.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            grade.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            grade.Children.Add(item);
            var v = Texto(valor, "MnCorpoForte");
            Grid.SetColumn(v, 1);
            grade.Children.Add(v);
            var envoltorio = new StackPanel();
            envoltorio.Children.Add(grade);
            return envoltorio;
        }
        return item;
    }

    // ── Log ──

    Border? seloDoLog;
    (bool EmCurso, string Titulo) estadoDoLog;

    void AtualizarSeloDoLog()
    {
        // O estado pode mudar sem mudar o arquivo. Não recrie o leitor durante uma seleção.
        if (seloDoLog is null || (seloDoLog.Child is not null && estadoDoLog == (emCurso, TituloStatus.Text))) return;
        estadoDoLog = (emCurso, TituloStatus.Text);
        seloDoLog.Child = emCurso ? TagAoVivo("Em execução") : Selo(TituloStatus.Text, "MnTag", "MnTagTexto");
    }

    void PaginaLog()
    {
        seloDoLog = new Border();
        AtualizarSeloDoLog();
        Adicionar(TituloDePagina(Glifos.Recentes, "Log de execução", "Registros cronológicos por hora do evento e ações realizadas durante a análise.", seloDoLog), 0);
        if (ArquivoDoDiario is { } arquivo)
        {
            Adicionar(MainWindow.LeitorDoDiario(arquivo, ""), 12);
            return;
        }
        var terminal = MainWindow.TerminalDoMonitor();
        foreach (var item in atividades)
        {
            var a = item.Atividade;
            terminal.Items.Add($"[{a.HoraTexto}] {a.Titulo} {a.Detalhe}".TrimEnd());
        }
        Adicionar(terminal, 12);
        if (BotaoEvidenciasPdf.Visibility == Visibility.Visible)
            Adicionar(BotaoAcao(Glifos.Relatorio, "Ver evidências por PDF e página", () => EvidenciasSolicitadas?.Invoke(this, EventArgs.Empty)), 12);
    }

    // ───────────────────────────── peças comuns ─────────────────────────────

    void Adicionar(FrameworkElement elemento, double acima)
    {
        elemento.Margin = new Thickness(elemento.Margin.Left, acima, elemento.Margin.Right, elemento.Margin.Bottom);
        ConteudoMonitor.Children.Add(elemento);
    }

    T Estilo<T>(string chave) where T : class
    {
        var tema = AltoContraste ? "HighContrast" : ActualTheme == ElementTheme.Dark ? "Default" : "Light";
        foreach (var d in new[] { Resources, Application.Current.Resources })
            if (NoTema(d, tema, chave) is T porTema) return porTema;
        if (Resources.TryGetValue(chave, out var local) && local is T t) return t;
        foreach (var m in Resources.MergedDictionaries)
            if (m.TryGetValue(chave, out var v) && v is T achado) return achado;
        return (T)Application.Current.Resources[chave];
    }

    static object? NoTema(ResourceDictionary d, string tema, string chave)
    {
        // O dicionário do monitor usa Default para o escuro. A paleta global
        // declara Dark explicitamente, inclusive para as placas e divisórias.
        if (tema == "Default" && d.ThemeDictionaries.TryGetValue("Dark", out var escuro) &&
            escuro is ResourceDictionary paleta && paleta.TryGetValue(chave, out var cor)) return cor;
        if (d.ThemeDictionaries.TryGetValue(tema, out var td) && td is ResourceDictionary rd && rd.TryGetValue(chave, out var v)) return v;
        foreach (var m in d.MergedDictionaries)
            if (NoTema(m, tema, chave) is { } achado) return achado;
        return null;
    }

    // Um objeto só (lido ao vivo): antes um AccessibilitySettings novo era ativado a cada estilo pedido, centenas de vezes por desenho.
    static Windows.UI.ViewManagement.AccessibilitySettings? acessibilidade;
    static bool AltoContraste => (acessibilidade ??= new Windows.UI.ViewManagement.AccessibilitySettings()).HighContrast;

    TextBlock Texto(string texto, string estilo) => new() { Text = texto, Style = Estilo<Style>(estilo) };

    static void AtualizarTexto(TextBlock campo, string texto)
    {
        if (campo.Text != texto) campo.Text = texto;
    }

    FontIcon Glifo(string glifo, string estilo, double tamanho)
    {
        var f = new FontIcon { Glyph = glifo, Style = Estilo<Style>(estilo), FontSize = tamanho, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(f, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return f;
    }

    FrameworkElement IconeEmLadrilho(string glifo, string estilo, double tamanho)
    {
        var b = new Border { Style = Estilo<Style>(estilo), Width = tamanho, Height = tamanho, VerticalAlignment = VerticalAlignment.Center };
        b.Child = Glifo(glifo, "MnGlifo", tamanho * .47);
        return b;
    }

    Border Cartao() { var b=new Border { Style=Estilo<Style>("MnCartao") }; Vidro.Cartao(b);return b; }

    Border Selo(string texto, string estiloFundo, string estiloTexto)
    {
        var b = new Border { Style = Estilo<Style>(estiloFundo) };
        b.Child = Texto(texto, estiloTexto);
        AutomationProperties.SetName(b, texto);
        return b;
    }

    /// <summary>Tag "ao vivo" (verde sólido, texto branco) com uma onda de radar saindo da borda enquanto a análise roda.</summary>
    FrameworkElement TagAoVivo(string texto)
    {
        var tag = new Border { Style = Estilo<Style>("MnTagAtiva") };
        var conteudo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        conteudo.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = Estilo<Brush>("TextOnAccentFillColorPrimaryBrush"), VerticalAlignment = VerticalAlignment.Center });
        conteudo.Children.Add(Texto(texto, "MnTagTextoAtiva"));
        tag.Child = conteudo;
        AutomationProperties.SetName(tag, texto);
        if (!Movimento.Permitido) return tag;
        var onda = new Border { Style = Estilo<Style>("MnTagAtiva"), IsHitTestVisible = false };
        var grade = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        grade.Children.Add(Radar(onda, 1.25, 1.7));
        grade.Children.Add(tag);
        return grade;
    }

    /// <summary>Onda de radar: o elemento cresce e some, sem parar (respeita "Efeitos de animação" do Windows).</summary>
    static FrameworkElement Radar(FrameworkElement onda, double escalaX, double? escalaY = null)
    {
        onda.IsHitTestVisible = false;
        var visual = ElementCompositionPreview.GetElementVisual(onda);
        visual.Opacity = 0;
        onda.SizeChanged += (_, _) => visual.CenterPoint = new Vector3(onda.ActualSize / 2, 0);
        onda.Loaded += (_, _) =>
        {
            if (Movimento.Permitido) RadarAoVivo.Pulsar(visual, new Vector3((float)escalaX, (float)(escalaY ?? escalaX), 1));
        };
        onda.Unloaded += (_, _) => RadarAoVivo.Apagar(visual);
        return onda;
    }

    /// <summary>A sombra do cartão é fixa. Os controles internos têm realce próprio.</summary>
    void Elevar(FrameworkElement elemento)
    {
        var repouso = (double)Application.Current.Resources["PmvniElevacaoMonitor"];
        elemento.Shadow = sombraCartoes;
        Elevacao.SetAltura(elemento, repouso);
    }

    Grid TituloDePagina(string glifo, string titulo, string subtitulo, FrameworkElement? direita = null)
    {
        var grade = new Grid { ColumnSpacing = 12 };
        grade.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grade.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        grade.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grade.RowDefinitions.Add(new() { Height = GridLength.Auto });
        grade.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var icone = Vidro.Icone(titulo switch {"Principais descobertas"=>0,"Atividades da análise"=>1,"Consumo e desempenho"=>4,_=>5},22,Vidro.C("Secundario")); grade.ColumnSpacing=10;
        icone.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRowSpan(icone, 2);
        grade.Children.Add(icone);
        var t = Texto(titulo, "MnTituloPagina"); Vidro.Tipo(t,Vidro.N("FonteSecao",22),620,true);
        t.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level2);
        Grid.SetColumn(t, 1);
        grade.Children.Add(t);
        var sub = Texto(subtitulo, "MnSecundario");
        Vidro.Tipo(sub,Vidro.N("FonteLegenda",13),400);sub.Foreground=Vidro.C("Secundario");
        sub.TextWrapping = TextWrapping.Wrap;
        Grid.SetColumn(sub, 1);
        Grid.SetRow(sub, 1);
        grade.Children.Add(sub);
        if (direita is not null)
        {
            direita.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(direita, 2);
            Grid.SetRowSpan(direita, 2);
            grade.Children.Add(direita);
        }
        return grade;
    }

    Grid CabecalhoDeSecao(string titulo, string? legenda, FrameworkElement? acao, bool dentroDoCartao = false, string? idLegenda = null, string? idTitulo = null)
    {
        var grade = new Grid { ColumnSpacing = 12, MinHeight = 32 };
        if (dentroDoCartao) grade.Padding = new Thickness(20, 14, 20, 10);
        grade.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        grade.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grade.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        var t = Texto(titulo, "MnTituloSecao");
        t.VerticalAlignment = VerticalAlignment.Center;
        if (idTitulo is not null) Id(t, idTitulo);

        if (!dentroDoCartao && !string.IsNullOrWhiteSpace(legenda))
        {
            var tituloELegenda = new PainelQuebra { Espaco = 10, EspacoLinhas = 2, CentrarNaLinha = true, VerticalAlignment = VerticalAlignment.Center };
            tituloELegenda.Children.Add(t);
            var l = Texto(legenda, "MnSecundario");
            if (idLegenda is not null) Id(l, idLegenda);
            l.FontSize = Tipografia.Detalhe;
            l.VerticalAlignment = VerticalAlignment.Center;
            l.Margin = new Thickness(0, 1, 0, 0);
            tituloELegenda.Children.Add(l);
            grade.Children.Add(tituloELegenda);
        }
        else
        {
            grade.Children.Add(t);
            if (!string.IsNullOrWhiteSpace(legenda))
            {
                var l = Texto(legenda, "MnSecundario");
                if (idLegenda is not null) Id(l, idLegenda);
                l.FontSize = Tipografia.Detalhe;
                l.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(l, 1);
                grade.Children.Add(l);
            }
        }
        if (acao is not null)
        {
            acao.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(acao, 2);
            grade.Children.Add(acao);
        }
        return grade;
    }

    static StackPanel BotaoConteudo(string glifo, string texto)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        p.Children.Add(new FontIcon { Glyph = glifo, FontSize = Tipografia.Glifo14 });
        p.Children.Add(new TextBlock { Text = texto });
        return p;
    }

    Button BotaoAcao(string glifo, string texto, Action acao)
    {
        var b = new Button { Content = BotaoConteudo(glifo, texto), HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(b, texto);
        b.Click += (_, _) => acao();
        return b;
    }

    Button LinhaClicavel(FrameworkElement conteudo, string nome, bool divisoria, string descricao, Action acao)
    {
        var b = new Button { Style = Estilo<Style>("MnBotaoLinha"), Content = conteudo };
        if (divisoria)
        {
            b.BorderThickness = MotorInterface.BordaSuperior;
            b.BorderBrush = Estilo<Brush>("PmvniLinhaVidro");
            // O modelo da linha não desenha borda: a divisória vai no conteúdo.
            if (conteudo is Grid grade) { grade.BorderThickness = MotorInterface.BordaSuperior; grade.BorderBrush = b.BorderBrush; }
            else if (conteudo is StackPanel pilha) { pilha.BorderThickness = MotorInterface.BordaSuperior; pilha.BorderBrush = b.BorderBrush; }
            else if (conteudo is Border borda) { borda.BorderThickness = MotorInterface.BordaSuperior; borda.BorderBrush = b.BorderBrush; }
        }
        AutomationProperties.SetName(b, nome);
        Dicas.Aplicar(b, nome, descricao);
        b.Click += (_, _) => acao();
        return b;
    }

    TextBlock Vazio(string texto)
    {
        var t = Texto(texto, "MnSecundario");
        t.Margin = new Thickness(20, 16, 20, 16);
        return t;
    }

    Grid BarraFina(double percentual, string estilo)
    {
        var grade = new Grid { Height = 4 };
        grade.ColumnDefinitions.Add(new());
        grade.ColumnDefinitions.Add(new());
        AtualizarBarraFina(grade, percentual);
        var fundo = new Rectangle { Style = Estilo<Style>("MnFormaTrilho"), RadiusX = 2, RadiusY = 2 };
        Grid.SetColumnSpan(fundo, 2);
        grade.Children.Add(fundo);
        grade.Children.Add(new Rectangle { Style = Estilo<Style>(estilo), RadiusX = 2, RadiusY = 2 });
        return grade;
    }

    static void AtualizarBarraFina(Grid grade, double percentual)
    {
        var valor = Math.Clamp(percentual, 0, 100);
        grade.ColumnDefinitions[0].Width = new GridLength(valor, GridUnitType.Star);
        grade.ColumnDefinitions[1].Width = new GridLength(100 - valor, GridUnitType.Star);
    }

    /// <summary>Anel de progresso: a trilha e, por cima, cada fatia (valor 0–100) no estilo de arco indicado, começando no topo.</summary>
    Grid Anel(double tamanho, double espessura, (double Valor, string Estilo)[] fatias)
    {
        var grade = new Grid { Width = tamanho, Height = tamanho };
        grade.Children.Add(new Ellipse { Stroke = Estilo<Brush>("MnTrilho"), StrokeThickness = espessura, Margin = new Thickness(espessura / 2) });
        AtualizarArcos(grade, tamanho, espessura, fatias);
        AutomationProperties.SetAccessibilityView(grade, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return grade;
    }

    void AtualizarArcos(Grid grade, double tamanho, double espessura, (double Valor, string Estilo)[] fatias)
    {
        while (grade.Children.Count > 1) grade.Children.RemoveAt(grade.Children.Count - 1);
        foreach (var (valor, estilo) in fatias)
        {
            var v = Math.Clamp(valor, 0, 100);
            if (v <= 0) continue;
            var r = (tamanho - espessura) / 2;
            var c = tamanho / 2;
            var figura = new PathFigure { StartPoint = new Point(c, c - r), IsClosed = false };
            if (v >= 100)
            {
                figura.Segments.Add(new ArcSegment { Point = new Point(c, c + r), Size = new Size(r, r), SweepDirection = SweepDirection.Clockwise });
                figura.Segments.Add(new ArcSegment { Point = new Point(c, c - r), Size = new Size(r, r), SweepDirection = SweepDirection.Clockwise });
            }
            else
            {
                var angulo = v / 100 * 2 * Math.PI;
                var fim = new Point(c + r * Math.Sin(angulo), c - r * Math.Cos(angulo));
                figura.Segments.Add(new ArcSegment { Point = fim, Size = new Size(r, r), IsLargeArc = v > 50, SweepDirection = SweepDirection.Clockwise });
            }
            grade.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
            {
                Style = Estilo<Style>(estilo), StrokeThickness = espessura,
                Data = new PathGeometry { Figures = { figura } },
            });
        }
    }

    /// <summary>Identifica um campo para o roteiro e para o Narrador (o mesmo nome do antigo data-field do monitor HTML).</summary>
    static T Id<T>(T elemento, string id) where T : FrameworkElement
    {
        AutomationProperties.SetAutomationId(elemento, id);
        return elemento;
    }

    internal string? TituloDoDialogo { get; private set; }
    internal string? TextoDoDialogo { get; private set; }
    internal void FiltrarAchados(string? classificacao) { filtroAchados = classificacao; todasEvidencias = false; AtualizarMonitor(); }

    internal static ContentDialog DialogoDoMonitor(string titulo, string texto)
    {
        var corpo = new TextBlock { Text = texto, TextAlignment = TextAlignment.Left, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        return new ContentDialog
        {
            Title = titulo, CloseButtonText = "Fechar", DefaultButton = ContentDialogButton.Close,
            Content = new ScrollViewer { Content = corpo, MaxHeight = 420 },
        };
    }

    async void Mostrar(string titulo, string texto)
    {
        if (dialogoAberto is not null || XamlRoot is null) return;
        TituloDoDialogo = titulo;
        TextoDoDialogo = texto;
        dialogoAberto = DialogoDoMonitor(titulo, texto);
        dialogoAberto.XamlRoot = XamlRoot;
        dialogoAberto.RequestedTheme = ActualTheme;
        VisualDialogos.Preparar(dialogoAberto, Glifos.Grafico);
        try { await VisualDialogos.ExibirAsync(dialogoAberto); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
        finally { dialogoAberto = null; TituloDoDialogo = TextoDoDialogo = null; }
    }

    /// <summary>"EDESIO MINET ZAVARIZE" → "Edesio Minet Zavarize" (preposições em minúsculas), como no monitor aprovado.</summary>
    internal static string NomeProprio(string? nome)
    {
        if (string.IsNullOrWhiteSpace(nome) || nome == "Não informado") return "Não informado";
        var cultura = CultureInfo.GetCultureInfo("pt-BR");
        var palavras = nome.Trim().ToLower(cultura).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select((p, i) => i > 0 && p is "de" or "da" or "do" or "das" or "dos" or "e" ? p : cultura.TextInfo.ToTitleCase(p));
        return string.Join(' ', palavras);
    }
}
