using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Composicao.Web;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    static void ConferirGruposDeEmail(Conta conta)
    {
        LinhaMensagemEmail Linha(uint uid, string periodo)
        {
            var resumo = new Resumo(new(conta.Id, "INBOX", 1, uid), "Exemplo", "Equipe", DateTimeOffset.Now);
            var cartao = new Cartao(resumo, [resumo], []);
            var conversa = new Conversa(uid.ToString(), [cartao]);
            return new(conversa, cartao, conta, false, false, new(conversa.Id), null) { Periodo = periodo };
        }

        var grupos = new System.Collections.ObjectModel.ObservableCollection<GrupoMensagensEmail>();
        List<LinhaMensagemEmail> linhas = [Linha(1, "Este mês"), Linha(2, "Hoje"), Linha(3, "Este mês")];
        GrupoMensagensEmail.Sincronizar(grupos, linhas);
        var iniciais = grupos.ToArray();
        var fonte = new Microsoft.UI.Xaml.Data.CollectionViewSource { IsSourceGrouped = true, Source = grupos };
        var lista = new ListView { ItemsSource = fonte.View };
        linhas.Insert(0, Linha(4, "Não lidos"));
        linhas.Add(Linha(5, ""));
        GrupoMensagensEmail.Sincronizar(grupos, linhas);
        if (iniciais.Length != 3 || !grupos.Skip(1).SequenceEqual(iniciais) ||
            !lista.Items.Cast<object>().SequenceEqual(linhas))
            throw new InvalidOperationException("Títulos repetidos mesclaram grupos ou alteraram as mensagens da lista.");
    }

    // O laboratório fornece uma prancha colorida em paisagem e um parecer em retrato
    // com texto no topo. Um retângulo vazio também teria tamanho e Source válidos.
    static bool MiniaturaDoEnsaio(Image imagem, bool pdf)
    {
        var nome = Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(imagem);
        if (!nome.Contains(pdf ? "parecer.pdf" : "croqui.png", StringComparison.Ordinal) ||
            imagem.Source is not Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap bitmap ||
            (pdf ? bitmap.PixelHeight != 96 || bitmap.PixelWidth >= 96 :
                   bitmap.PixelWidth != 96 || bitmap.PixelHeight >= 96)) return false;

        using var fluxo = bitmap.PixelBuffer.AsStream();
        int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
        var bgra = new byte[w * h * 4];
        fluxo.ReadExactly(bgra);
        int tinta = 0, claros = 0;
        for (int i = 0; i < bgra.Length; i += 4)
        {
            if (bgra[i + 3] == 0) continue;
            if (bgra[i] > 245 && bgra[i + 1] > 245 && bgra[i + 2] > 245) claros++;
            if (pdf ? i / (4 * w) < h / 4 && bgra[i] < 235 : Math.Abs(bgra[i] - bgra[i + 2]) > 40)
                tinta++;
        }
        return pdf ? tinta >= 4 && claros > w * h / 2 : tinta > w * h / 10;
    }

    /// <summary>Ensaio opcional. Só a sessão sintética marcada, com a porta, conta e certificado
    /// do simulador local, pode entrar nesta rota ou produzir as capturas.</summary>
    async Task ConferirVisualCorreioAsync()
    {
        if (LaboratorioEmail.CarregarSeAutoteste() is not { } lab)
            throw new InvalidOperationException("O ensaio visual exige o laboratório descartável.");
        await MudarModuloAsync(Modulo.Correio);
        var pagina = await AguardarPaginaAsync();
        var central = await CentralAsync();
        var s = central.Sessao("ana");
        if (s.Conta.Imap.Host != lab.Host || s.Conta.Imap.Porta != lab.Imap || s.Conta.Endereco != lab.Contas[0])
            throw new InvalidOperationException("Conta fora do laboratório.");
        ConferirGruposDeEmail(s.Conta);
        var ct = vidaCorreio.Token;
        var raiz = Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente)!;
        var pasta = Directory.CreateDirectory(Path.Combine(raiz, "visual")).FullName;
        var medidas = new List<string>();
        var lista = (ListView)pagina.FindName("Lista");
        var abas = (TabView)pagina.FindName("Abas");
        void ConferirCanto(FrameworkElement externo, FrameworkElement interno, bool direita, bool conferirBase)
        {
            static double Raio(FrameworkElement e) => e switch
            {
                Border b => b.CornerRadius.TopLeft,
                Grid g => g.CornerRadius.TopLeft,
                Button b => b.CornerRadius.TopLeft,
                _ => throw new InvalidOperationException("Elemento inesperado no ensaio dos cantos.")
            };
            var posicao = interno.TransformToVisual(externo).TransformPoint(default);
            double lado = direita ? externo.ActualWidth - posicao.X - interno.ActualWidth : posicao.X;
            double baseInferior = externo.ActualHeight - posicao.Y - interno.ActualHeight;
            double recuo = Raio(externo) - Raio(interno);
            // A borda e o recuo são arredondados separadamente pelo WinUI.
            double tolerancia = 1.5 / Raiz.XamlRoot.RasterizationScale + 0.01;
            if (Math.Abs(lado - recuo) > tolerancia || Math.Abs(posicao.Y - recuo) > tolerancia ||
                conferirBase && Math.Abs(baseInferior - recuo) > tolerancia)
                throw new InvalidOperationException($"Cantos desalinhados em {externo.Name} / {interno.Name}, " +
                    $"recuo esperado {recuo:0.##} DIP, lateral {lado:0.##}, topo {posicao.Y:0.##}, base {baseInferior:0.##}.");
        }

        async Task FotoAsync(string nome)
        {
            await Task.Delay(480, ct);
            Raiz.UpdateLayout();
            await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, nome + ".png"));
            if (nome.StartsWith("entrada-") || nome.StartsWith("pesquisa-"))
            {
                var moldura = (Border)pagina.FindName("PainelLista");
                var pastas = (Grid)pagina.FindName("Lateral");
                if (pastas.Visibility == Visibility.Visible && Movimento.TransparenciaPermitida)
                {
                    // O motor diferencia o painel de pastas do cartão da lista. Ambos seguem a paleta
                    // da janela corrente. O acrílico é reservado aos menus e às janelas flutuantes.
                    void ConferirFundo(FrameworkElement parte, Brush atual, string chave)
                    {
                        var tinta = AparenciaDoMotor.Pincel(parte, chave);
                        if (Raiz.ActualTheme == ElementTheme.Dark)
                        {
                            if (parte.ActualTheme != Raiz.ActualTheme || tinta is not SolidColorBrush baseEscura ||
                                atual is not SolidColorBrush plano || plano.Color != baseEscura.Color ||
                                plano.Color.R >= 128 || plano.Color.A != 255)
                                throw new InvalidOperationException($"{parte.Name} perdeu a superfície sólida {chave} em {nome}.");
                            return;
                        }
                        if (tinta is not LinearGradientBrush esperado ||
                            atual is not LinearGradientBrush vidro || vidro.GradientStops.Count < 2 ||
                            parte.ActualTheme != Raiz.ActualTheme || vidro.StartPoint != esperado.StartPoint ||
                            vidro.EndPoint != esperado.EndPoint ||
                            !vidro.GradientStops.Select(p => (p.Offset, p.Color)).SequenceEqual(
                                esperado.GradientStops.Select(p => (p.Offset, p.Color))) ||
                            vidro.GradientStops.Any(p => p.Color.A == 0 || (p.Color.R < 128) != (Raiz.ActualTheme == ElementTheme.Dark)))
                            throw new InvalidOperationException($"{parte.Name} perdeu o fundo {chave} do tema em {nome}.");
                    }
                    ConferirFundo(pastas, pastas.Background, "PmvniVidroPainel");
                    ConferirFundo(moldura, moldura.Background, "PmvniVidroCartao");
                }
                var canto = (Grid)pagina.FindName("CantoSelecao");
                ConferirCanto(moldura, canto.Visibility == Visibility.Visible ? canto :
                    (Button)pagina.FindName("MostrarPastas"), false, false);
                if (canto.Visibility == Visibility.Visible &&
                    NosDe(lista).OfType<CheckBox>().FirstOrDefault(c => c.Name == "SelecionarMensagem") is { } linha)
                {
                    var geral = (CheckBox)pagina.FindName("MarcarLista");
                    foreach (var caixa in new[] { geral, linha })
                    {
                        var areaCaixa = caixa.TransformToVisual(moldura).TransformBounds(new Windows.Foundation.Rect(0, 0, caixa.ActualWidth, caixa.ActualHeight));
                        if (areaCaixa.Width is < 24 or > 28 || areaCaixa.Height < 24 || Math.Abs(areaCaixa.Width - caixa.ActualWidth) > 0.5 ||
                            Math.Abs(areaCaixa.Height - caixa.ActualHeight) > 0.5 || !caixa.UseLayoutRounding)
                            throw new InvalidOperationException("A caixa de seleção deve manter o tamanho nativo e o alinhamento aos pixels.");
                    }
                    var esquerda = geral.TransformToVisual(moldura).TransformPoint(default).X;
                    if (Math.Abs(linha.TransformToVisual(moldura).TransformPoint(default).X - esquerda) > 2)
                        throw new InvalidOperationException("As caixas de seleção da lista não estão alinhadas ao cabeçalho.");
                }
                ConferirCanto(moldura, (Button)pagina.FindName("MenuConta"), true, false);
            }
            if (nome.StartsWith("conversa-") || nome.StartsWith("leitura-"))
            {
                var cabecalho = (Grid)pagina.FindName("CabConversa");
                ConferirCanto(cabecalho, (Button)pagina.FindName("BotaoVoltar"), false, true);
                ConferirCanto(cabecalho, cabecalho.Children.OfType<Button>().Single(b => Grid.GetColumn(b) == 2), true, true);
                var estiloGrupo = EstiloEmailRecursos.Obter("GrupoAnexoEmail");
                var grupos = NosDe(cabecalho.Parent).OfType<Grid>().Where(g =>
                    g.Style == estiloGrupo && g.ActualHeight > 0).ToArray();
                if (grupos.Length == 0 && nome.StartsWith("conversa-"))
                    throw new InvalidOperationException("Nenhum grupo de anexos disponível para medir.");
                foreach (var grupo in grupos)
                {
                    var arquivo = grupo.Children.OfType<Button>().Single(b => Grid.GetColumn(b) == 0);
                    var menu = grupo.Children.OfType<Button>().Single(b => Grid.GetColumn(b) == 2);
                    var quadro = (Grid)((Grid)arquivo.Content).Children[0];
                    ConferirCanto(grupo, arquivo, false, true);
                    ConferirCanto(grupo, menu, true, true);
                    ConferirCanto(grupo, quadro, false, true);
                    if (menu.ActualWidth < 25 || menu.ActualHeight < 29)
                        throw new InvalidOperationException("O menu de anexo perdeu área de clique.");
                }
                medidas.Add($"{nome} · cantos do cabeçalho e de {grupos.Length} grupos de anexos conferidos.");
            }
            if (nome.StartsWith("pesquisa-", StringComparison.Ordinal) || nome.StartsWith("conversa-", StringComparison.Ordinal))
            {
                // A lista continua realizada atrás da conversa. Seus selos compactos
                // mantêm o raio de uma linha mesmo quando o nome quebra em duas.
                bool conversa = nome.StartsWith("conversa-", StringComparison.Ordinal);
                var origem = conversa ? (ListView)pagina.FindName("Historico") : lista;
                var pessoas = NosDe(origem).OfType<Border>().Where(b =>
                    b.Tag is Marca { Etiqueta.Tipo: TipoEtiqueta.Responsavel } && b.ActualHeight > 0 && b.ActualWidth > 0).ToArray();
                if (pessoas.Length == 0)
                    throw new InvalidOperationException($"Etiqueta de responsável ausente em {nome}.");
                foreach (var selo in pessoas)
                {
                    var esperado = conversa ? MedidasDaPilula.Raio(selo.ActualWidth, selo.ActualHeight) : MotorInterface.RaioBlocoCompacto.TopLeft;
                    if (Math.Abs(selo.CornerRadius.TopLeft - esperado) > 0.05)
                        throw new InvalidOperationException($"Etiqueta de responsável em {nome} com raio {selo.CornerRadius.TopLeft}, esperado {esperado}.");
                }
                if (pessoas.Any(b => !NosDe(b).OfType<TextBlock>().Any(t =>
                    t.Text == ((Marca)b.Tag).Etiqueta.Nome.ToUpperInvariant())))
                    throw new InvalidOperationException($"O nome da etiqueta deve aparecer em caixa alta em {nome}.");
                medidas.Add($"{nome} · etiquetas de equipe (altura/raio) · " +
                    string.Join(", ", pessoas.Select(b => $"{b.ActualHeight:0.##}/{b.CornerRadius.TopLeft:0.##}").Distinct()));
            }
            var area = (Grid)pagina.FindName("Paineis");
            var larguraJanela = Raiz.ActualWidth;
            var alturaTitulo = larguraJanela <= 740 ? 74 : larguraJanela <= 850 ? 84 : 92;
            var dicas = larguraJanela <= 740 ? Visibility.Collapsed : Visibility.Visible;
            if (SystemBackdrop is not null || BarraTitulo.Height != alturaTitulo ||
                Math.Abs(BarraTitulo.ActualHeight - alturaTitulo) > 1 / Raiz.XamlRoot.RasterizationScale ||
                FaixaVoceSabia.Visibility != dicas || MolduraBarras.Opacity != 1 ||
                PesquisaCorreio.Visibility != Visibility.Visible || TermoDeBuscaCorreio.ActualWidth < 140)
                throw new InvalidOperationException($"{nome} a {larguraJanela:0.#} DIP: título {BarraTitulo.ActualHeight:0.#}/{alturaTitulo}, " +
                    $"dicas {FaixaVoceSabia.Visibility}/{dicas}, moldura {MolduraBarras.Opacity}, " +
                    $"busca {PesquisaCorreio.Visibility} com {TermoDeBuscaCorreio.ActualWidth:0.#} DIP, fundo {SystemBackdrop?.GetType().Name}.");
            medidas.Add($"{nome} | {Raiz.ActualWidth:0} × {Raiz.ActualHeight:0} | escala {Raiz.XamlRoot.RasterizationScale:N2}" +
                $" | título {BarraTitulo.ActualHeight:0} | faixa {Faixa.ActualHeight:0} | área de e-mail {area.ActualWidth:0} × {area.ActualHeight:0}" +
                $" | lista {lista.ActualWidth:0} × {lista.ActualHeight:0} | abas {abas.TabItems.Count} | {SystemBackdrop?.GetType().Name}");
        }
        async Task ConferirBuscaAsync(string sufixo)
        {
            Raiz.UpdateLayout();
            var campo = TermoDeBuscaCorreio;
            var painel = (Grid)pagina.FindName("Paineis");
            var leitura = (Grid)pagina.FindName("Leitura");
            var divisor = (Grid)pagina.FindName("DivLista");
            var lado = (Grid)pagina.FindName("Lateral");
            var titulo = (TextBlock)pagina.FindName("PastaAtual");
            if (campo.Text != "processo:3210/2026 etiqueta:Urgente" || campo.ActualWidth < 150 ||
                titulo.IsTextTrimmed || leitura.Visibility != Visibility.Collapsed || divisor.Visibility != Visibility.Collapsed ||
                lista.ActualWidth < painel.ActualWidth - (lado.Visibility == Visibility.Visible ? lado.ActualWidth + 8 : 0) - 6 ||
                abas.SelectedItem is not TabViewItem { Header: TextBlock { IsTextTrimmed: false } })
                throw new InvalidOperationException($"O resultado não aproveitou a largura ou o título ficou cortado em {sufixo}.");
            var tarefa = pagina.ExecutarAsync("correio.pesquisaAvancada");
            var dialogo = await EsperarDialogoAsync() ?? throw new InvalidOperationException("A busca avançada não abriu.");
            try
            {
                for (int i = 0; i < 60 && !dialogo.IsLoaded; i++) await Task.Delay(50, ct);
                await Task.Delay(380, ct);
                dialogo.UpdateLayout();
                var campos = NosDe(dialogo).OfType<TextBox>().Where(t =>
                    Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(t).StartsWith("Email", StringComparison.Ordinal)).ToArray();
                var palavras = campos.Single(c => c.Header is "Palavras e filtros");
                if (palavras.Text.Length != 0 || campos.Single(c => c.Tag is "processo").Text != "3210/2026" ||
                    campos.Single(c => c.Tag is "etiqueta").Text != "Urgente")
                    throw new InvalidOperationException("A consulta não passou para os campos da busca avançada.");
                var caixas = NosDe(dialogo).OfType<CheckBox>().ToArray();
                var de = campos.Single(c => c.Tag is "de");
                double Y(FrameworkElement e) => e.TransformToVisual(dialogo).TransformPoint(new(0, 0)).Y;
                if (campos.Length != 12 || caixas.Length != 3 || caixas.Any(c => Y(c) + c.ActualHeight > Y(de) + 1))
                {
                    await CapturaXaml.CapturarXamlAsync(dialogo, Path.Combine(pasta, "diagnostico-busca" + sufixo + ".png"));
                    throw new InvalidOperationException($"Busca avançada com {campos.Length} campos, {caixas.Length} caixas, De em {Y(de)}, limites " +
                        string.Join(", ", caixas.Select(c => Y(c) + c.ActualHeight)));
                }
                var fundo = NosDe(dialogo).OfType<Border>().First(b => b.Name == "BackgroundElement");
                var raio = (CornerRadius)Application.Current.Resources["PmvniRaioJanelaFlutuante"];
                if (fundo.CornerRadius != raio || fundo.BorderThickness.Top < 1 || fundo.BorderBrush is null ||
                    (!new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast &&
                        fundo.Background is not Microsoft.UI.Xaml.Media.AcrylicBrush) ||
                    (Raiz.ActualWidth > 900 && (fundo.ActualWidth < 700 || Math.Abs(Y(caixas[0]) - Y(caixas[2])) > 2)))
                    throw new InvalidOperationException($"Busca fora do padrão flutuante em {sufixo}: " +
                        $"{fundo.ActualWidth}, raio {fundo.CornerRadius.TopLeft}, {fundo.Background?.GetType().Name}.");
                await CapturaXaml.CapturarXamlAsync(fundo, Path.Combine(pasta, "busca-avancada" + sufixo + ".png"));
                if (File.Exists(Path.Combine(raiz, "capturar-janela")))
                {
                    string pedido = Path.Combine(pasta, "captura" + sufixo);
                    File.WriteAllText(pedido + ".txt", WinRT.Interop.WindowNative.GetWindowHandle(this).ToString());
                    for (int i = 0; i < 100 && !File.Exists(pedido + ".ok"); i++) await Task.Delay(100, ct);
                }
                if (sufixo == "-claro")
                {
                    var botao = NosDe(dialogo).OfType<Button>().First(b => b.Name == "PrimaryButton");
                    var par = new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(botao);
                    ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)par).Invoke();
                    await tarefa.WaitAsync(TimeSpan.FromSeconds(15), ct);
                    Raiz.UpdateLayout();
                    if (lista.Items.Count == 0 || campo.Text != "processo:3210/2026 etiqueta:Urgente")
                        throw new InvalidOperationException("A busca avançada não retornou à consulta original.");
                }
            }
            finally
            {
                if (!tarefa.IsCompleted) dialogo.Hide();
                await tarefa.WaitAsync(TimeSpan.FromSeconds(12), ct);
            }
        }

        async Task ConferirGruposAsync()
        {
            var seletor = (SelectorBar)Faixa.FindName("Abas");
            var nomes = PaginaCorreio.FaixaEmail().Abas.Select(a => a.Nome).ToArray();
            if (!seletor.Items.Select(a => a.Text).SequenceEqual(nomes) ||
                Faixa.FindName("LinhaTopo") is not FrameworkElement { Visibility: Visibility.Visible } ||
                Faixa.FindName("Identidade") is not Grid { Visibility: Visibility.Visible })
                throw new InvalidOperationException("A faixa do e-mail não mostrou a identificação e as abas do Editor.");
            foreach (var nome in nomes.Skip(1).Append(nomes[0]))
            {
                Faixa.EscolherAba(nome);
                Raiz.UpdateLayout();
                await Task.Delay(60, ct);
                if (Faixa.AbaAtual != nome || seletor.SelectedItem?.Text != nome)
                    throw new InvalidOperationException($"A faixa não marcou apenas o grupo {nome}.");
            }
            medidas.Add("Grupos da faixa · " + string.Join(", ", nomes));
        }

        var entrada = await s.PaginaAsync("INBOX", null, 75, ct);
        var parecer = entrada.Itens.Single(m => m.MessageId == "parecer@laboratorio.invalid");
        var retorno = entrada.Itens.FirstOrDefault(m => m.EmRespostaA == parecer.MessageId) ?? parecer;
        await s.AlterarAsync(parecer.Chave, new(Adicionar: ["urgente", "equipeA"]), ct);
        if (retorno != parecer) await s.AlterarAsync(retorno.Chave, new(Adicionar: ["equipeB"]), ct);
        var outra = entrada.Itens.FirstOrDefault(m => m.MessageId == "homonimo@laboratorio.invalid");
        if (outra != null) await s.AlterarAsync(outra.Chave, new(Adicionar: ["equipeA"]), ct);
        await pagina.ExecutarAsync(ComandosApp.CorreioAtualizar);
        var original = Raiz.RequestedTheme;
        var tamanho = AppWindow.Size;
        try
        {
            foreach (var tema in new[] { ElementTheme.Light, ElementTheme.Dark })
            {
                Raiz.RequestedTheme = tema;
                var sufixo = tema == ElementTheme.Light ? "-claro" : "-escuro";
                await pagina.ExecutarAsync(ComandosApp.CorreioEmail);
                await ConferirGruposAsync();
                await FotoAsync("entrada" + sufixo);
                var pastas = (ListView)pagina.FindName("Pastas");
                var contaVisivel = NosDe(pastas).OfType<ListViewItem>().First(i => i.ActualWidth > 0 &&
                    i.Content is LinhaPastaEmail { Cabecalho: true, GrupoEtiquetas: false } cab && cab.ContaId != "#favoritos");
                var apresentador = NosDe(contaVisivel).OfType<Microsoft.UI.Xaml.Controls.Primitives.ListViewItemPresenter>().First();
                var fundoConta = NosDe(contaVisivel).OfType<Border>().Single(b => b.Name == "FundoDaPasta");
                if (apresentador.PressedBackground is not Microsoft.UI.Xaml.Media.SolidColorBrush { Color.A: 0 } ||
                    apresentador.SelectedPressedBackground is not Microsoft.UI.Xaml.Media.SolidColorBrush { Color.A: 0 } ||
                    fundoConta.ActualHeight < 35 || contaVisivel.ActualHeight < 39)
                    throw new InvalidOperationException($"Fundo nativo sobreposto ou altura incorreta nas pastas ({fundoConta.ActualHeight}, {contaVisivel.ActualHeight}).");
                try
                {
                    VisualStateManager.GoToState(contaVisivel, "Pressed", false);
                    if (!Movimento.AplicarEscalaBotao(fundoConta, false, true) || Movimento.EscalaDestino(fundoConta) <= 1 ||
                        !Movimento.AplicarEscalaBotao(fundoConta, true, true) || Movimento.EscalaDestino(fundoConta) >= 1)
                        throw new InvalidOperationException("A pasta não reagiu à entrada ou à pressão do ponteiro.");
                    Movimento.RestaurarEscala(fundoConta);
                    pagina.AplicarPressaoDaPasta(fundoConta, 1);
                    await CapturaXaml.CapturarXamlAsync((FrameworkElement)pagina.FindName("Lateral"),
                        Path.Combine(pasta, "conta-pressionada" + sufixo + ".png"));
                }
                finally
                {
                    pagina.SoltarPasta();
                    VisualStateManager.GoToState(contaVisivel, "Normal", false);
                }
                var assuntos = NosDe(lista).OfType<TextBlock>().Where(t => t.Name == "AssuntoNaLista" && t.ActualWidth > 0).ToArray();
                foreach (var naoLida in new[] { true, false })
                {
                    var assunto = assuntos.First(t => t.DataContext is LinhaMensagemEmail l && (l.NaoLida == Visibility.Visible) == naoLida);
                    var dados = NosDe(lista).OfType<Grid>().First(g => g.Name == "DadosDaLinha" && g.DataContext == assunto.DataContext);
                    var peso = (naoLida ? Tipografia.PesoForte : Tipografia.PesoNormal).Weight;
                    var remetente = (TextBlock)dados.FindName("AutorNaLista");
                    var indicador = (Border)dados.FindName("IndicadorNaoLido");
                    var fundoNaoLido = (Border)dados.FindName("FundoNaoLido");
                    if ((fundoNaoLido.Visibility == Visibility.Visible) != naoLida || fundoNaoLido.IsHitTestVisible ||
                        (naoLida && !new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast &&
                         (fundoNaoLido.Background is not SolidColorBrush tintaNaoLida ||
                          (tintaNaoLida.Color.A > 0) != (Raiz.ActualTheme == ElementTheme.Dark))))
                        throw new InvalidOperationException("A faixa das mensagens não lidas precisa acompanhar o tema e o estado de leitura.");
                    var caixaSelecao = (CheckBox)dados.FindName("SelecionarMensagem");
                    if (naoLida && caixaSelecao.TransformToVisual(indicador).TransformPoint(default).X - indicador.ActualWidth < 10)
                        throw new InvalidOperationException("Falta espaço entre a marca de não lida e a caixa de seleção.");
                    if (remetente.FontWeight.Weight != peso ||
                        assunto.FontWeight.Weight != peso || ((TextBlock)dados.FindName("HorarioNaLista")).FontWeight.Weight != peso ||
                        (indicador.Visibility == Visibility.Visible) != naoLida ||
                        remetente.Foreground is not SolidColorBrush corAutor || assunto.Foreground is not SolidColorBrush corAssunto ||
                        corAutor.Color != corAssunto.Color ||
                        naoLida && (indicador.Background is not SolidColorBrush faixa ||
                            AparenciaDoMotor.Pincel(indicador, "PmvniTonalTexto") is not SolidColorBrush realce ||
                            faixa.Color != realce.Color || remetente.Style != (Style)pagina.Resources["MensagemNaoLidaEmail"] ||
                            (corAutor.Color.R < 128) != (Raiz.ActualTheme == ElementTheme.Light) ||
                            Math.Abs(corAutor.Color.B - corAutor.Color.R) > 12 || Tipografia.PesoForte.Weight <= Tipografia.PesoNormal.Weight))
                        throw new InvalidOperationException("O remetente, o assunto e o horário precisam diferenciar as mensagens lidas e não lidas.");
                    if (pagina.FindName("ColunasMensagens") is Grid { Visibility: Visibility.Visible })
                    {
                        var cabecalho = (Grid)pagina.FindName("TitulosMensagens");
                        var bloco = (StackPanel)dados.FindName("AssuntoEPrevia");
                        var previa = (TextBlock)dados.FindName("PreviaNaLista");
                        var processo = (Grid)dados.FindName("ProtocoloNaLista");
                        if (dados.ColumnDefinitions.Count != 6 || cabecalho.ColumnDefinitions.Count != 6 ||
                            Grid.GetColumn(processo) != 1 || Grid.GetColumn(bloco) != 2 || Grid.GetColumnSpan(bloco) != 1 ||
                            previa.ActualWidth > dados.ColumnDefinitions[2].ActualWidth + 1 ||
                            dados.ColumnDefinitions[3].ActualWidth is < 135 or > 177 ||
                            NosDe((StackPanel)dados.FindName("MarcasNaLista")).OfType<TextBlock>().Any(t => t.IsTextTrimmed) ||
                            Math.Abs(dados.TransformToVisual(cabecalho).TransformPoint(default).X) > 2 ||
                            dados.ColumnDefinitions.Zip(cabecalho.ColumnDefinitions).Any(c =>
                                Math.Abs(c.First.ActualWidth - c.Second.ActualWidth) > 2))
                            throw new InvalidOperationException("As mensagens devem respeitar as seis colunas do cabeçalho.");
                    }
                }
                if (tema == ElementTheme.Light)
                {
                    var guias = (SelectorBar)pagina.FindName("Prioridades");
                    var todas = lista.Items.OfType<LinhaMensagemEmail>().ToArray();
                    if (guias.Visibility != Visibility.Visible || todas.Length == 0 ||
                        todas.Any(m => m.AlturaMinima < 56 || m.Margem.Top != m.Margem.Bottom))
                        throw new InvalidOperationException("A lista padrão perdeu altura ou as guias da Entrada.");
                    lista.SelectedItem = todas[0];
                    lista.UpdateLayout();
                    if (lista.ContainerFromItem(todas[0]) is not ListViewItem { ContentTemplateRoot: Grid linha } ||
                        linha.FindName("AutorNaLista") is not TextBlock autor ||
                        NosDe(lista).OfType<TextBlock>().FirstOrDefault(t => t.Name == "TituloPeriodo" && t.Text == "Não lidos") is not { } titulo ||
                        Math.Abs(titulo.TransformToVisual(autor).TransformPoint(default).X) > 2 ||
                        NosDe(linha).OfType<TextBlock>().Any(t => t.Name == "TituloPeriodo"))
                        throw new InvalidOperationException("O título Não lidos deve ficar alinhado ao contato e fora da seleção.");
                    await FotoAsync("entrada-selecao");
                    var fundoPasta = NosDe(pastas).OfType<Border>().First(b => b.Name == "FundoDaPasta" &&
                        b.DataContext is LinhaPastaEmail { Cabecalho: false } && b.ActualWidth > 0 && b.ActualHeight > 0);
                    var posicaoPasta = fundoPasta.TransformToVisual(pastas).TransformPoint(default);
                    var raio = Math.Min(fundoPasta.ActualWidth, fundoPasta.ActualHeight) / 2;
                    if (Math.Abs(fundoPasta.CornerRadius.TopLeft - raio) > .5 || posicaoPasta.X < 2 ||
                        pastas.ActualWidth - posicaoPasta.X - fundoPasta.ActualWidth < 14 ||
                        !Movimento.GetTransicaoFundo(fundoPasta) || fundoPasta.Scale != System.Numerics.Vector3.One)
                        throw new InvalidOperationException($"Realce da pasta sem espaço ou com cantos deformados ({posicaoPasta.X}, {fundoPasta.ActualWidth} de {pastas.ActualWidth}, raio {fundoPasta.CornerRadius.TopLeft} de {raio}).");
                    lista.SelectedItem = null;
                    foreach (var indice in new[] { 1, 2, 0 })
                    {
                        guias.SelectedItem = guias.Items[indice];
                        Raiz.UpdateLayout();
                        var esperadas = todas.Where(m => indice == 0 || m.Destaque == (indice == 1));
                        if (!lista.Items.OfType<LinhaMensagemEmail>().Select(m => m.Mensagem.Chave)
                            .SequenceEqual(esperadas.Select(m => m.Mensagem.Chave)))
                            throw new InvalidOperationException("Destaques, Outros e Todas divergiram das mensagens carregadas.");
                    }
                }
                await pagina.AbrirAlvoAsync(retorno.Chave);
                if (parecer.Anexos.Length >= 6)
                {
                    var miniaturas = Array.Empty<Image>();
                    bool corretas = false;
                    for (int i = 0; i < 80; i++)
                    {
                        miniaturas = NosDe(pagina).OfType<Image>().Where(im =>
                            Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(im) == "EmailMiniatura" &&
                            im.Visibility == Visibility.Visible && im.Source is Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap
                            { PixelWidth: > 0 and <= 96, PixelHeight: > 0 and <= 96 }).ToArray();
                        corretas = miniaturas.Any(i => MiniaturaDoEnsaio(i, true)) &&
                            miniaturas.Any(i => MiniaturaDoEnsaio(i, false));
                        if (corretas) break;
                        await Task.Delay(75, ct);
                    }
                    if (!corretas)
                        throw new InvalidOperationException("Miniaturas do PNG e do PDF ausentes, vazias ou incorretas na conversa.");
                    medidas.Add("Miniaturas" + sufixo + " · " + string.Join(", ", miniaturas.Select(i =>
                        Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(i))));
                }
                await FotoAsync("conversa" + sufixo);
                if (pagina.MarcasAtuais().Count < 2) throw new InvalidOperationException("Não há etiquetas na seleção.");
                await pagina.RespostaRapidaAsync(retorno);
                await FotoAsync("resposta" + sufixo);
                await pagina.FecharAbaAtualAsync();
                await pagina.PesquisarAsync("processo:3210/2026 etiqueta:Urgente");
                if (lista.Items.Count == 0) throw new InvalidOperationException("Pesquisa sem o parecer de laboratório.");
                await FotoAsync("pesquisa" + sufixo);
                await ConferirBuscaAsync(sufixo);
                if (!NosDe(lista).OfType<TextBlock>().Any(t => t.Name == "AssuntoNaLista" &&
                    t.Text.Contains("3210/2026", StringComparison.Ordinal) && t.TextHighlighters.Count > 0))
                    throw new InvalidOperationException("A pesquisa deixou de realçar o processo na lista.");
                await pagina.FecharAbaAtualAsync();
                await pagina.ExecutarAsync(ComandosApp.CorreioAjustes);
                await FotoAsync("ajustes" + sufixo);
            }
            Raiz.RequestedTheme = ElementTheme.Light;
            await pagina.ExecutarAsync(ComandosApp.CorreioEmail);
            bool Visivel(string nome) => ((FrameworkElement)pagina.FindName(nome)).Visibility == Visibility.Visible;
            var recolhidas = central.Opcoes.PastasRecolhidas;
            foreach (int largura in new[] { 1066, 980, 850, 600 })
            {
                var escala = Raiz.XamlRoot.RasterizationScale;
                AppWindow.Resize(new((int)(largura * escala), (int)(662 * escala)));
                if (largura == 600)
                {
                    await ConferirGruposAsync();
                    await pagina.PesquisarAsync("processo:3210/2026 etiqueta:Urgente");
                    await FotoAsync("pesquisa-600");
                    await ConferirBuscaAsync("-600");
                    await pagina.FecharAbaAtualAsync();
                }
                await FotoAsync("entrada-" + largura);
                void ConferirAbaInteira(bool lendo)
                {
                    Raiz.UpdateLayout();
                    var area = (Grid)pagina.FindName("Paineis");
                    var conteudo = (FrameworkElement)pagina.FindName(lendo ? "Leitura" : "PainelLista");
                    var lateral = (FrameworkElement)pagina.FindName("Lateral");
                    double reservado = Visivel("Lateral") ? lateral.ActualWidth + DisposicaoCorreio.Divisor : 0;
                    if (Visivel("DivLista") || Visivel("PainelLista") == lendo || Visivel("Leitura") != lendo ||
                        Math.Abs(conteudo.ActualWidth + reservado - area.ActualWidth) > 2 ||
                        lendo && abas.SelectedItem is not TabViewItem { Tag: AbaEmail { Tipo: TipoAbaEmail.Mensagem } })
                        throw new InvalidOperationException($"A aba {conteudo.Name} não ocupou a área disponível a {largura}.");
                    medidas.Add($"{largura} · {conteudo.Name} · {conteudo.ActualWidth:0.#} DIP de {area.ActualWidth - reservado:0.#}");
                }
                ConferirAbaInteira(false);
                if (NosDe(lista).OfType<TextBlock>().Any(t => t.Name == "AssuntoNaLista" && t.TextHighlighters.Count != 0))
                    throw new InvalidOperationException("Um realce permaneceu na lista depois de sair da pesquisa.");
                await pagina.AbrirAlvoAsync(retorno.Chave);
                await FotoAsync("leitura-" + largura);
                ConferirAbaInteira(true);
                bool ampla = largura is 1066 or 980;
                if (ampla) await pagina.ExecutarAsync("correio.ampla");
                if (!Visivel("Leitura") || pagina.Ligado("correio.pastas") || pagina.Ligado("correio.ampla") != ampla)
                    throw new InvalidOperationException($"Estado antes de abrir Pastas a {largura}.");
                var selecionada = navegacaoEmail.Selecionada;
                await pagina.ExecutarAsync("correio.pastas");
                await FotoAsync("pastas-" + largura);
                if (!Visivel("Lateral") || !pagina.Ligado("correio.pastas") ||
                    !Visivel("VoltarDasPastas") || Visivel("PainelLista") ||
                    (!Visivel("Leitura") && (pagina.Habilitado(ComandosApp.CorreioExcluir) ||
                        pagina.Habilitado("correio.etiquetas") || pagina.Habilitado(ComandosApp.CorreioResponder))) ||
                    central.Opcoes.PastasRecolhidas != recolhidas)
                    throw new InvalidOperationException($"Pastas deixou uma ação de leitura invisível ou alterou a preferência a {largura}.");
                if (Visivel("VoltarDasPastas"))
                {
                    var voltar = (Button)pagina.FindName("VoltarDasPastas");
                    var controle = new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(voltar);
                    ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)controle).Invoke();
                    for (int i = 0; i < 80 && Visivel("Lateral"); i++) await Task.Delay(30, ct);
                }
                else await pagina.ExecutarAsync("correio.pastas");
                Raiz.UpdateLayout();
                if (Visivel("Lateral") || pagina.Ligado("correio.pastas") || !Visivel("Leitura") ||
                    central.Opcoes.PastasRecolhidas != recolhidas || navegacaoEmail.Selecionada != selecionada ||
                    !pagina.Habilitado(ComandosApp.CorreioResponder))
                    throw new InvalidOperationException($"A leitura não foi restaurada ao fechar Pastas a {largura}.");
                if (ampla) await pagina.ExecutarAsync("correio.ampla");
                await pagina.FecharAbaAtualAsync();
                ConferirAbaInteira(false);
            }
            AppWindow.Resize(tamanho);
            Raiz.RequestedTheme = ElementTheme.Light;
            await ConferirOrganizacaoCorreioAsync(pagina, central, parecer, FotoAsync, pasta, medidas, ct);
        }
        finally
        {
            await File.WriteAllLinesAsync(Path.Combine(pasta, "medidas.txt"), medidas);
            AppWindow.Resize(tamanho);
            Raiz.RequestedTheme = original;
        }
    }
}
