using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

/// <summary>2026-12-02: medição dos cabeçalhos de módulo (estilo PmvniCabecalhoModulo) para o modo --captura: as bordas do cartão do
/// cabeçalho contra as da barra de botões (faixa de opções), o espaço acima (da barra ao cabeçalho) e abaixo (do cabeçalho ao primeiro
/// elemento visível da página), a altura, o ícone e os textos.</summary>
public sealed partial class MainWindow
{
    void IntegrarCabecalhos()
    {
        foreach (var (origem, modulo) in new (Grid, Modulo)[] {
            (Relatorios.TopoDaFaixa, Modulo.Relatorios), (PaginaDeNovoRelatorio.TopoDaFaixa, Modulo.Relatorios),
            (PaginaDeNovoRelatorio.TopoMonitor, Modulo.Relatorios), (PaginaDeDespachos.TopoDaFaixa, Modulo.Despachos),
            (PaginaDeProcessos.TopoDaFaixa, Modulo.Processos), (PaginaDeLegislacao.TopoDaFaixa, Modulo.Legislacao),
            (PaginaDeImoveis.TopoDaFaixa, Modulo.Imoveis), (PaginaDeAlvaras.TopoDaFaixa, Modulo.Alvaras),
            (PaginaDeAcompanhamento.TopoDaFaixa, Modulo.Acompanhamento), (PaginaDeAjustes.TopoDaFaixa, Modulo.Ajustes),
            (PaginaDeNovoDespacho.TopoConferencia, Modulo.Despachos),
            (TopoCad, Modulo.Cad), (TopoPdf, Modulo.Pdf), (TopoCorreio, Modulo.Correio) })
            Faixa.Integrar(origem, modulo);
        foreach (var estado in new FrameworkElement[] { PaginaDeNovoRelatorio, PaginaDeNovoRelatorio.MonitorNativo,
            PaginaDeNovoDespacho, PaginaDeNovoDespacho.PainelConferencia, PaginaDeImoveis.CabecalhoImoveis, PaginaDeAjustes.Rolagem })
            estado.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => SelecionarCabecalho());
        Faixa.SizeChanged += AoRedimensionarCabecalhoCorreio;
    }

    void SelecionarCabecalho()
    {
        if (moduloAtual == Modulo.Relatorios)
        {
            var faixa = !novoRelatorioAberto ? Faixas.Para(Modulo.Relatorios)
                : NR.MonitorNativo.Visibility == Visibility.Visible ? Faixas.MonitorAnalise : Faixas.FormularioAnalise;
            if (!ReferenceEquals(Faixa.Definicao, faixa)) Faixa.Montar(faixa, faixa.AbaPadrao);
        }
        Faixa.ApresentarTopo(TopoSelecionado());
    }

    Grid? TopoSelecionado() => moduloAtual switch
    {
        Modulo.Relatorios when PaginaDeNovoRelatorio.Visibility == Visibility.Visible =>
            PaginaDeNovoRelatorio.MonitorNativo.Visibility == Visibility.Visible
                ? PaginaDeNovoRelatorio.TopoMonitor : PaginaDeNovoRelatorio.TopoDaFaixa,
        Modulo.Relatorios => Relatorios.TopoDaFaixa,
        Modulo.Despachos when PaginaDeNovoDespacho.Visibility != Visibility.Visible => PaginaDeDespachos.TopoDaFaixa,
        Modulo.Despachos when PaginaDeNovoDespacho.PainelConferencia.Visibility == Visibility.Visible => PaginaDeNovoDespacho.TopoConferencia,
        Modulo.Processos => PaginaDeProcessos.TopoDaFaixa,
        Modulo.Legislacao => PaginaDeLegislacao.TopoDaFaixa,
        Modulo.Acompanhamento => PaginaDeAcompanhamento.TopoDaFaixa,
        Modulo.Alvaras => PaginaDeAlvaras.TopoDaFaixa,
        Modulo.Imoveis when PaginaDeImoveis.CabecalhoImoveis.Visibility == Visibility.Visible => PaginaDeImoveis.TopoDaFaixa,
        Modulo.Ajustes when PaginaDeAjustes.Rolagem.Visibility == Visibility.Visible => PaginaDeAjustes.TopoDaFaixa,
        Modulo.Correio => TopoCorreio,
        Modulo.Pdf => TopoPdf,
        Modulo.Cad => TopoCad,
        _ => null
    };

    // Cenário de desenvolvimento com perfil isolado: a faixa real nas duas larguras.
    async Task ConferirBuscaDoCabecalhoAsync(string pasta, int largura, JsonObject medida)
    {
        // Lista local determinística. Não disparar pesquisa nas pastas ou no índice da estação.
        var termoAnterior = CaixaPesquisa.Text;
        var definindoAntes = definindoPesquisa;
        definindoPesquisa = true;
        try
        {
            CaixaPesquisa.Text = "relatório";
            var exemplos = new ItemPesquisaGeral[]
            {
                new(TipoResultadoGeral.Modulo, "Relatórios", "Análise de projetos", Glifos.DoModulo(Modulo.Relatorios), "relatorios"),
                new(TipoResultadoGeral.Funcao, "Novo relatório", "Relatórios · Página Inicial", Glifos.DoModulo(Modulo.Relatorios), "novo"),
                new(TipoResultadoGeral.Ajuste, "Modelos de relatório", "Ajustes · Modelos", Glifos.DoModulo(Modulo.Ajustes), "modelos")
            };
            MostrarResultadosGerais(CaixaPesquisa.Text, PesquisaGeral.Pesquisar(CaixaPesquisa.Text, exemplos), false, true);
            Raiz.UpdateLayout();
            await Task.Delay(300);
            var menu = molduraGeral.TransformToVisual(Raiz).TransformPoint(default);
            var campo = MolduraPesquisa.TransformToVisual(Raiz).TransformPoint(default);
            medida["largura_busca"] = MolduraPesquisa.ActualWidth;
            medida["largura_resultados"] = molduraGeral.ActualWidth;
            medida["itens_resultados"] = linhasGeral.Count;
            if (AtalhoPesquisa.Visibility == Visibility.Visible)
            {
                var selo = AtalhoPesquisa.TransformToVisual(MolduraPesquisa).TransformPoint(default);
                var direita = MolduraPesquisa.ActualWidth - selo.X - AtalhoPesquisa.ActualWidth;
                var recuo = MolduraPesquisa.CornerRadius.TopRight - AtalhoPesquisa.CornerRadius.TopRight;
                if (Math.Abs(direita - recuo) > 1 || Math.Abs(selo.Y - recuo) > 1 ||
                    FocoPesquisa.CornerRadius.TopRight != MolduraPesquisa.CornerRadius.TopRight)
                    throw new InvalidOperationException("O selo Ctrl + K ou o contorno de foco perdeu o alinhamento com a pesquisa.");
            }
            if (!ListaGeralAberta || linhasGeral.Count != exemplos.Length || selecionadoGeral != 0 ||
                linhasGeral.Any(l => l.Linha.ActualHeight < 1) || MolduraPesquisa.BorderBrush is null ||
                molduraGeral.ActualWidth + 1 < MolduraPesquisa.ActualWidth ||
                Math.Abs(menu.X - Math.Min(campo.X, Raiz.ActualWidth - molduraGeral.ActualWidth)) > 1 ||
                menu.Y < campo.Y + MolduraPesquisa.ActualHeight - 1)
                throw new InvalidOperationException("Resultados ausentes ou desalinhados na busca do cabeçalho.");
            await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, $"{largura}-Pesquisa.png"));
        }
        finally
        {
            FecharPesquisaGeral();
            CaixaPesquisa.Text = termoAnterior;
            definindoPesquisa = definindoAntes;
        }
    }

    async Task CapturarFaixasAsync(string pasta)
    {
        // Os seletores são montados com os modelos e plugins do laboratório. A
        // captura isolada não depende de conta, CLI nem cache da estação.
        if (Environment.GetEnvironmentVariable("PMVNI_KIT_RAIZ") is { Length: > 0 } kit &&
            Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR") is { Length: > 0 } perfil)
            OpcoesAgentes = () => new Pmvni.Agentes.OpcoesLocalizacao(perfil, Path.Combine(perfil, "codex"), [], kit, null)
                { PastaKitAnalise = kit };
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter janela) janela.Restore();
        await Task.Delay(700);
        var medidas = new JsonArray();
        var escala = Raiz.XamlRoot?.RasterizationScale ?? 1;
        foreach (var largura in new[] { 1600, 980 })
        {
            if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter atual &&
                atual.State != Microsoft.UI.Windowing.OverlappedPresenterState.Restored)
            {
                atual.Restore();
                await Task.Delay(350);
            }
            AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(largura * escala), (int)(850 * escala)));
            await Task.Delay(350);
            foreach (var m in Faixas.Disponiveis)
            {
                var origem = DestinoAtual();
                if (m == Modulo.Ajustes) await IrParaCategoriaAsync(CategoriasAjustes.Modelos);
                else await MudarModuloAsync(m);
                if (m == Modulo.WhatsApp) Faixa.EstadoRx(true, true, "Atendimento · Equipe de teste");
                else Faixa.EstadoRx(false);
                await Task.Delay(350);
                var medida = MedirCabecalhoDoModulo();
                // A mensagem precisa pertencer a uma vista ativa, inclusive quando há um mapa ou um navegador aberto.
                for (DependencyObject? p = VisualTreeHelper.GetParent(AvisoDoModulo); p != null; p = VisualTreeHelper.GetParent(p))
                    if (p is FrameworkElement { Visibility: Visibility.Collapsed } && p is not AreaDeAvisos)
                        throw new InvalidOperationException($"O módulo {m} encaminhou o aviso para uma vista oculta.");
                medida["largura"] = Raiz.ActualWidth;
                medida["altura_faixa"] = Faixa.ActualHeight;
                var posicao = Faixa.CartaoFaixa.TransformToVisual(MolduraBarras).TransformPoint(new Windows.Foundation.Point());
                medida["recuos_faixa"] = new JsonArray(posicao.X, posicao.Y,
                    MolduraBarras.ActualWidth - posicao.X - Faixa.CartaoFaixa.ActualWidth);
                if (MolduraBarras.Opacity > 0 && Faixa.Visibility == Visibility.Visible)
                {
                    var recuo = MolduraBarras.CornerRadius.TopLeft - Faixa.CartaoFaixa.CornerRadius.TopLeft;
                    var direitaFaixa = MolduraBarras.ActualWidth - posicao.X - Faixa.CartaoFaixa.ActualWidth;
                    if (Math.Abs(posicao.X - recuo) > 1 || Math.Abs(posicao.Y - recuo) > 1 || Math.Abs(direitaFaixa - recuo) > 1)
                        throw new InvalidOperationException($"A faixa do módulo {m} perdeu o alinhamento com a moldura.");
                }
                if (m == Modulo.Ajustes)
                {
                    var pagina = PaginaDeAjustes;
                    if (origem.Modulo != m && (paginaVisitada < 1 || paginasVisitadas[paginaVisitada - 1] != origem ||
                        pagina.CategoriaAtual != CategoriasAjustes.Modelos))
                        throw new InvalidOperationException("O atalho de Ajustes criou uma página intermediária no histórico.");
                    medida["seletor"] = (pagina.CaixaPreDefinicao.SelectedItem as ComboBoxItem)?.Content?.ToString();
                    medida["salvar"] = pagina.SalvarPreDefinicao.IsEnabled && salvarPreDefinicao is not null;
                    var origemFaixa = Faixa.CartaoFaixa.TransformToVisual(Raiz).TransformPoint(new Windows.Foundation.Point());
                    var origemMenu = pagina.Menu.TransformToVisual(Raiz).TransformPoint(new Windows.Foundation.Point());
                    var conteudo = (FrameworkElement)pagina.Rolagem.Content;
                    var origemConteudo = conteudo.TransformToVisual(pagina.Rolagem).TransformPoint(new Windows.Foundation.Point());
                    var topo = origemMenu.Y - origemFaixa.Y - Faixa.CartaoFaixa.ActualHeight;
                    var direita = pagina.Rolagem.ActualWidth - origemConteudo.X - conteudo.ActualWidth;
                    medida["recuos_ajustes"] = new JsonArray(origemConteudo.X, topo, direita);
                    if (Math.Abs(topo - 8) > 1 || Math.Abs(origemConteudo.X - 12) > 1 || Math.Abs(direita - 12) > 1)
                        throw new InvalidOperationException($"Recuos inesperados em Configurações. Esquerda {origemConteudo.X}, topo {topo}, direita {direita}.");
                }
                medidas.Add(medida);
                await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, $"{largura}-{m}.png"));
                if (m == Modulo.Pdf)
                {
                    var inicial = Faixa.Compacta;
                    foreach (var esperado in new[] { !inicial, inicial })
                    {
                        await ComandoPdfAsync(CatalogoPdf.Acoes[IdRecolherFaixaPdf]);
                        if (Faixa.Compacta != esperado || Faixa.Rotulo(IdRecolherFaixaPdf) != (esperado ? "Expandir faixa" : "Recolher faixa"))
                            throw new InvalidOperationException("O comando de expandir ou recolher a faixa do PDF não alternou o modo.");
                    }
                }
                if (m == Modulo.WhatsApp)
                {
                    if (!Faixa.RxVisivel) throw new InvalidOperationException("O RX não apareceu na faixa do WhatsApp.");
                    var botoesRx = Faixa.ControlesRx.Children.OfType<Button>().ToArray();
                    if (botoesRx.Length != 3 || botoesRx.Take(2).Any(b => b.AllowFocusOnInteraction))
                        throw new InvalidOperationException("Os menus do RX devem preservar o foco da conversa.");
                    foreach (var botao in botoesRx)
                    {
                        var x = botao.TransformToVisual(Faixa).TransformPoint(new Windows.Foundation.Point()).X;
                        if (botao.ActualWidth <= 0 || x < -1 || x + botao.ActualWidth > Faixa.ActualWidth + 1)
                            throw new InvalidOperationException("Um botão do RX ficou fora da faixa do WhatsApp.");
                    }
                    painelRxAberto = true;
                    Faixa.EscolherAba("Ajuda");
                    if (Faixa.RxVisivel || painelRxAberto) throw new InvalidOperationException("O RX ficou sobre a aba Ajuda.");
                    Faixa.EscolherAba(Faixas.NomePaginaInicial);
                    if (!Faixa.RxVisivel) throw new InvalidOperationException("O RX não voltou à Página Inicial.");
                }
                if (m == Modulo.Imoveis)
                {
                    I.Aviso.Content = new Button { Content = "Ação do boletim anterior" };
                    MostrarMensagem(InfoBarSeverity.Warning, "Teste de mensagem", "Outra operação");
                    if (I.Aviso.Content != null || !I.Aviso.IsOpen || I.Aviso.Title != "Teste de mensagem")
                        throw new InvalidOperationException("O aviso conservou uma ação de outro imóvel.");
                    I.Aviso.IsOpen = false;
                }
                if (m == Modulo.Ajustes) await SeletoresPerfilPlugin.CapturarRealcesAsync(PaginaDeAjustes, pasta, largura);
                if (m == Modulo.Relatorios)
                {
                    var resultado = TextoPesquisa.Text;
                    TextoPesquisa.Text = "Este PDF não tem texto pesquisável.";
                    Raiz.UpdateLayout();
                    medida["largura_digitacao"] = CaixaPesquisa.ActualWidth;
                    if (CaixaPesquisa.ActualWidth < 90)
                        throw new InvalidOperationException("O resultado ocupou o espaço de digitação da pesquisa.");
                    TextoPesquisa.Text = resultado;
                    await ConferirBuscaDoCabecalhoAsync(pasta, largura, medida);
                    R.AvisoBloqueio.Message = "Revise o nome e o cargo na assinatura antes de publicar.";
                    R.AvisoMensagem.Title = "Consulta à IA cancelada";
                    R.AvisoMensagem.Message = "Nada mudou no item.";
                    R.AvisoBloqueio.IsOpen = R.AvisoMensagem.IsOpen = true;
                    await Task.Delay(400);
                    await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, $"{largura}-Avisos.png"));
                    R.AvisoBloqueio.IsOpen = R.AvisoMensagem.IsOpen = false;
                    novoRelatorioAberto = true;
                    AtualizarPaginasDeRelatorios();
                    foreach (var monitor in new[] { false, true })
                    {
                        NR.MostrarExecucao(monitor);
                        await Task.Delay(300);
                        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, $"{largura}-{(monitor ? "Monitor" : "Formulario")}.png"));
                    }
                    NR.MostrarExecucao(false);
                    novoRelatorioAberto = false;
                    AtualizarPaginasDeRelatorios();
                }
            }
        }
        File.WriteAllText(Path.Combine(pasta, "faixas.json"), medidas.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    internal JsonObject MedirCabecalhoDoModulo()
    {
        var r = new JsonObject { ["modulo"] = moduloAtual.ToString() };
        Windows.Foundation.Rect Caixa(FrameworkElement e) => e.TransformToVisual(Raiz).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));
        bool Visivel(FrameworkElement e)
        {
            for (DependencyObject? o = e; o is not null; o = VisualTreeHelper.GetParent(o))
                if (o is UIElement { Visibility: Visibility.Collapsed } or UIElement { Opacity: 0 }) return false;
            return e.ActualWidth > 0 && e.ActualHeight > 0;
        }
        IEnumerable<FrameworkElement> Todos(DependencyObject o)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
                if (VisualTreeHelper.GetChild(o, i) is FrameworkElement f) { yield return f; foreach (var x in Todos(f)) yield return x; }
        }
        // BCI, GED e selos inserem navegadores transparentes no início de AreaPaginas.
        var pagina = AreaPaginas.Children.OfType<FrameworkElement>().FirstOrDefault(p => p is not WebView2 && Visivel(p));
        if (pagina is null) { r["sem_cabecalho"] = true; return r; }
        r["integrado"] = Faixa.TemTitulo;
        var cab = Faixa.TemTitulo ? (Grid)Faixa.CartaoFaixa.Child : Todos(pagina).OfType<Grid>().FirstOrDefault(g => g.Tag is "PmvniCabecalhoModulo" && Visivel(g));
        var barra = Visivel(Faixa.CartaoFaixa) ? Faixa.CartaoFaixa : null;
        var area = Caixa(AreaPaginas);
        r["area_x0"] = area.X; r["area_x1"] = area.X + area.Width;
        if (barra is not null) { var b = Caixa(barra); r["barra_x0"] = b.X; r["barra_x1"] = b.X + b.Width; r["barra_base"] = b.Y + b.Height; }
        if (cab is null) { r["sem_cabecalho"] = true; return r; }
        var c = Caixa(cab);
        r["cab_x0"] = c.X; r["cab_x1"] = c.X + c.Width; r["cab_topo"] = c.Y; r["cab_altura"] = c.Height;
        if (barra is not null) r["espaco_acima"] = Faixa.TemTitulo ? 0 : c.Y - (Caixa(barra).Y + Caixa(barra).Height);
        // O primeiro elemento visível abaixo do cabeçalho (fora dele), com largura de conteúdo.
        var dentro = new HashSet<FrameworkElement>(Todos(cab)) { cab };
        var abaixo = Todos(pagina).Where(e => !dentro.Contains(e) && Visivel(e) && e.ActualWidth > 120 && e is Control or Panel or Border)
            .Select(Caixa).Where(b => b.Y >= c.Y + c.Height - 0.5 && b.Height > 8).Select(b => b.Y).DefaultIfEmpty(double.NaN).Min();
        r["espaco_abaixo"] = double.IsNaN(abaixo) ? null : abaixo - (c.Y + c.Height);
        var icone = Todos(cab).OfType<IconeDeModulo>().FirstOrDefault(Visivel);
        if (icone is not null) r["icone"] = $"{icone.ActualWidth}x{icone.ActualHeight}";
        var textos = Todos(cab).OfType<TextBlock>().Where(t => Visivel(t) && t.Text.Length > 0).Take(3)
            .Select(t => $"{t.FontSize}/{t.FontWeight.Weight}:{t.Text[..Math.Min(24, t.Text.Length)]}");
        r["textos"] = string.Join(" | ", textos);
        r["padding"] = cab.Padding.ToString();
        MedirBlocos(pagina, r, barra is null ? null : Caixa(barra));
        return r;
    }

    /// <summary>Os blocos-cartão da página (borda, cantos arredondados e fundo; os de fora, não os de dentro de outro cartão): a borda de
    /// cada um contra a barra de botões e os espaços entre vizinhos (vertical: um abaixo do outro; horizontal: lado a lado).</summary>
    void MedirBlocos(FrameworkElement pagina, JsonObject r, Windows.Foundation.Rect? barra)
    {
        Windows.Foundation.Rect Caixa(FrameworkElement e) => e.TransformToVisual(Raiz).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));
        bool Visivel(FrameworkElement e)
        {
            for (DependencyObject? o = e; o is not null; o = VisualTreeHelper.GetParent(o))
                if (o is UIElement { Visibility: Visibility.Collapsed } or UIElement { Opacity: 0 }) return false;
            return e.ActualWidth > 120 && e.ActualHeight > 20;
        }
        static bool Cartao(FrameworkElement e) => e switch
        {
            Grid g => g.BorderThickness.Left > 0 && g.CornerRadius.TopLeft > 0 && g.Background is not null,
            Border b => b.BorderThickness.Left > 0 && b.CornerRadius.TopLeft > 0 && b.Background is not null,
            _ => false,
        };
        var blocos = new List<Windows.Foundation.Rect>();
        void Visitar(DependencyObject o, bool dentroDeCartao)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                if (VisualTreeHelper.GetChild(o, i) is not FrameworkElement f) continue;
                if (f is ListViewItem or ScrollContentPresenter && dentroDeCartao) continue;
                var cartao = !dentroDeCartao && Cartao(f) && Visivel(f);
                if (cartao) blocos.Add(Caixa(f));
                if (f is not ListView and not WebView2) Visitar(f, dentroDeCartao || cartao);
            }
        }
        Visitar(pagina, false);
        var lista = new JsonArray();
        foreach (var b in blocos.OrderBy(b => b.Y).ThenBy(b => b.X))
            lista.Add($"x {b.X - (barra?.X ?? 0):0.#}..{(barra is { } bb ? bb.X + bb.Width - (b.X + b.Width) : 0):0.#} y {b.Y:0.#} h {b.Height:0.#}");
        r["blocos"] = lista;
        var verticais = new SortedSet<double>();
        var horizontais = new SortedSet<double>();
        foreach (var a in blocos)
            foreach (var b in blocos)
            {
                if (a == b) continue;
                var sobrepoeX = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X) > 20;
                var sobrepoeY = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y) > 20;
                var gv = b.Y - (a.Y + a.Height);
                if (sobrepoeX && gv >= -0.5 && !blocos.Any(c => c != a && c != b && c.Y >= a.Y + a.Height - 0.5 && c.Y + c.Height <= b.Y + 0.5
                        && Math.Min(c.X + c.Width, a.X + a.Width) - Math.Max(c.X, a.X) > 20)) verticais.Add(Math.Round(gv, 1));
                var gh = b.X - (a.X + a.Width);
                if (sobrepoeY && gh >= -0.5 && !blocos.Any(c => c != a && c != b && c.X >= a.X + a.Width - 0.5 && c.X + c.Width <= b.X + 0.5
                        && Math.Min(c.Y + c.Height, a.Y + a.Height) - Math.Max(c.Y, a.Y) > 20)) horizontais.Add(Math.Round(gh, 1));
            }
        r["espacos_verticais"] = string.Join(" ", verticais);
        r["espacos_horizontais"] = string.Join(" ", horizontais);
        if (barra is { } br && blocos.Count > 0)
        {
            r["borda_esq_min"] = Math.Round(blocos.Min(b => b.X) - br.X, 1);
            r["borda_dir_min"] = Math.Round(blocos.Min(b => br.X + br.Width - (b.X + b.Width)), 1);
        }
    }
}
