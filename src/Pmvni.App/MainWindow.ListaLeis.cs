using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Legislacao;
using Windows.UI.ViewManagement;

namespace Pmvni.App;

/// <summary>Legislação › aba Leis (lista nova, 2026-11-16): cartões das esferas (Federal, Estadual, Municipal) com a contagem, botões de
/// tipo (Todas, Leis, Decretos, LC, NT), um cartão por lei (ícone, título, ementa, selo do tipo, páginas, aviso e estrela de favorita) e,
/// no cartão da lei aberta, os tópicos com os artigos resumidos (clicar leva o texto até o artigo). A ementa é lida em segundo plano do
/// texto já indexado da lei (nada muda no catálogo); as favoritas ficam nos ajustes e sobem para o topo.</summary>
public sealed partial class MainWindow
{
    IndiceLegislacao? indiceDaLista;
    async Task CarregarIndiceDaListaAsync()
    {
        var carregado = await legislacao.IndiceAsync();
        if (fechada || ReferenceEquals(carregado, indiceDaLista)) return;
        indiceDaLista = carregado;
        if (!string.IsNullOrWhiteSpace(P.FiltroLeis.Text)) MontarListaDeLeis();
    }

    Esfera? esferaDaLista;
    TipoNorma? tipoDaLista;
    /// <summary>A ementa de cada lei, pelo sha do PDF (vazio = a lei não tem ementa reconhecível).</summary>
    readonly Dictionary<string, string> ementasLeis = new(StringComparer.Ordinal);
    Task lendoEmentas = Task.CompletedTask;
    StackPanel? topicosNoCartao;
    readonly AccessibilitySettings acessibilidadeConsulta = new();

    void IniciarListaDeLeis()
    {
        Raiz.ActualThemeChanged += (_, _) => MontarListaDeLeis();
        void AoMudarContraste(AccessibilitySettings _, object __) => DispatcherQueue.TryEnqueue(() =>
        {
            if (fechada) return;
            MontarListaDeLeis();
            if (planilha is not null) MostrarPlanilha();
        });
        // Num app WinUI 3 de desktop, sem CoreWindow, assinar HighContrastChanged pode lançar 0x80070490 (elemento não encontrado) e
        // derrubar a abertura do editor. A troca de contraste também chega por ActualThemeChanged acima; o evento é só um reforço.
        try
        {
            acessibilidadeConsulta.HighContrastChanged += AoMudarContraste;
            Closed += (_, _) =>
            {
                try { acessibilidadeConsulta.HighContrastChanged -= AoMudarContraste; }
                catch (System.Runtime.InteropServices.COMException) { }
            };
        }
        catch (System.Runtime.InteropServices.COMException e) { System.Diagnostics.Debug.WriteLine("[leis] contraste: " + e.Message); }
    }

    /// <summary>A cor do tema do app (claro ou escuro, como a janela está agora) para uma chave de <c>IconesModulos.xaml</c>: os itens desta
    /// lista são montados no código, então a cor é escolhida pelo tema da janela e a lista é remontada quando ele muda.</summary>
    Brush CorDoTema(string chave)
    {
        var tema = acessibilidadeConsulta.HighContrast ? "HighContrast" : Raiz.ActualTheme == ElementTheme.Dark ? "Dark" : "Light";
        foreach (var d in Application.Current.Resources.MergedDictionaries)
            if (d.ThemeDictionaries.TryGetValue(tema, out var t) && t is ResourceDictionary rd && rd.TryGetValue(chave, out var v) && v is Brush b) return b;
        return (Brush)Application.Current.Resources[chave];
    }

    void MontarListaDeLeis()
    {
        if (fechada) return;
        var favoritas = ajustes.LeisFavoritas.ToHashSet(StringComparer.Ordinal);
        var filtro = P.FiltroLeis.Text ?? "";
        var termo = filtro.Trim();
        var trechos = termo.Length == 0 ? null : indiceDaLista?.TrechosPorLei(termo);
        var conteudo = trechos?.Keys.ToHashSet(StringComparer.Ordinal);
        var linhas = ListaLegislacao.Filtrar(linhasLegislacao, filtro, esferaDaLista, tipoDaLista, favoritas, conteudo);
        LeisMostradas = ListaLegislacao.Agrupar(linhas, null);
        MontarCartoesEsferas(filtro, conteudo);
        MontarBotoesTipos(filtro, conteudo);

        var lista = P.ListaLeis;
        LiberarFocoDaLista(lista);
        lista.Items.Clear();
        topicosNoCartao = null;
        foreach (var l in linhas)
        {
            var cartao = CartaoDaLei(l, favoritas.Contains(l.Id), trechos?.GetValueOrDefault(l.Id), termo);
            lista.Items.Add(cartao);
        }
        AtualizarTopicosNaLista();
        var vazia = linhasLegislacao.Count == 0;
        P.VazioLeis.Visibility = vazia ? Visibility.Visible : Visibility.Collapsed;
        P.ListaLeis.Visibility = vazia ? Visibility.Collapsed : Visibility.Visible;
        P.NenhumaLeiFiltro.Visibility = !vazia && linhas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        P.CartoesEsferas.Visibility = vazia ? Visibility.Collapsed : Visibility.Visible;
        P.BotoesTipos.Visibility = vazia ? Visibility.Collapsed : Visibility.Visible;
        P.FiltroLeis.IsEnabled = !vazia;
        P.BotaoAnexar.IsEnabled = !legislacao.Acervo.SomenteLeitura && cancelarAnexo is null;
        Dicas.Aplicar(P.BotaoAnexar, "Anexar PDFs…", "Acrescenta leis em PDF ao acervo.",
            motivo: legislacao.Acervo.SomenteLeitura ? "O acervo está disponível apenas para leitura."
                : cancelarAnexo is not null ? "Já há uma anexação em andamento." : null);
        LerEmentasQueFaltam();
    }

    // ---------- cabeçalho: esferas e tipos ----------

    void MontarCartoesEsferas(string filtro, IReadOnlySet<string>? idsNoConteudo)
    {
        var contagem = ListaLegislacao.ContarEsferas(linhasLegislacao, filtro, idsNoConteudo);
        var grade = P.CartoesEsferas;
        var coluna = 0;
        foreach (var e in ListaLegislacao.EsferasComCartao)
        {
            var nome = e.ToString();
            var fundo = CorDoTema($"PmvniEsfera{nome}Fundo");
            var texto = CorDoTema($"PmvniEsfera{nome}Texto");
            var borda = CorDoTema($"PmvniEsfera{nome}Borda");
            var escolhida = esferaDaLista == e;
            var conteudo = new StackPanel { Spacing = 0, HorizontalAlignment = HorizontalAlignment.Center };
            conteudo.Children.Add(new FontIcon { Glyph = Glifos.Globo, FontSize = Tipografia.Glifo16, Foreground = texto, Margin = new Thickness(0, 0, 0, 2) });
            conteudo.Children.Add(new TextBlock { Text = Esferas.Rotulo(e), Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"], Foreground = texto, HorizontalAlignment = HorizontalAlignment.Center });
            conteudo.Children.Add(new TextBlock { Text = contagem[e].ToString(System.Globalization.CultureInfo.InvariantCulture),
                Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"], Foreground = texto, HorizontalAlignment = HorizontalAlignment.Center });
            // As esferas têm ordem fixa. Atualizar o botão no lugar preserva o foco durante o clique.
            if (grade.Children.Count == coluna)
            {
                var novo = new Button
                {
                    Height = double.NaN, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                    Padding = MotorInterface.RecuoAtalho, BorderThickness = MotorInterface.BordaDestaque,
                };
                novo.Click += (_, _) => { esferaDaLista = esferaDaLista == e ? null : e; tipoDaLista = null; MontarListaDeLeis(); };
                Grid.SetColumn(novo, coluna);
                grade.Children.Add(novo);
            }
            var b = (Button)grade.Children[coluna++];
            b.Content = conteudo;
            b.Background = fundo;
            b.BorderBrush = escolhida ? borda : fundo;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, $"{Esferas.Rotulo(e)}: {contagem[e]} leis{(escolhida ? ", filtro ligado" : "")}");
            Dicas.Aplicar(b, Esferas.Rotulo(e), escolhida
                ? "Remove o filtro de esfera e volta a mostrar todas as leis."
                : "Mostra apenas as leis desta esfera.");
        }
    }

    void MontarBotoesTipos(string filtro, IReadOnlySet<string>? idsNoConteudo)
    {
        var grade = P.BotoesTipos;
        var coluna = 0;
        foreach (var (tipo, quantidade) in ListaLegislacao.ContarTipos(linhasLegislacao, filtro, esferaDaLista, idsNoConteudo))
        {
            var rotulo = tipo is { } t ? ListaLegislacao.RotuloBotaoTipo(t) : "Todas";
            var conteudo = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            // No filtro ativo, o rótulo herda a mesma cor do contador em cada estado do botão.
            var ativo = tipoDaLista == tipo;
            var estiloRotulo = ativo ? "PmvniTextoLegenda" : "PmvniSecondaryTextStyle";
            conteudo.Children.Add(new TextBlock { Text = rotulo, Style = (Style)Application.Current.Resources[estiloRotulo],
                HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            conteudo.Children.Add(new TextBlock { Text = quantidade.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"], HorizontalAlignment = HorizontalAlignment.Center });
            if (grade.Children.Count == coluna)
            {
                var novo = new ToggleButton { HorizontalAlignment = HorizontalAlignment.Stretch, Padding = MotorInterface.RecuoAlternador };
                novo.Click += (_, _) => { tipoDaLista = tipoDaLista == tipo ? null : tipo; MontarListaDeLeis(); };
                Grid.SetColumn(novo, coluna);
                grade.Children.Add(novo);
            }
            var b = (ToggleButton)grade.Children[coluna++];
            b.Content = conteudo;
            b.IsChecked = ativo;
            b.IsEnabled = quantidade > 0 || ativo;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, $"{rotulo}: {quantidade}");
            Dicas.Aplicar(b, rotulo, "Filtra a lista por tipo de norma.",
                motivo: b.IsEnabled ? null : "Nenhuma lei deste tipo corresponde aos filtros atuais.");
        }
    }

    // ---------- o cartão da lei ----------

    /// <summary>Os trechos da lei com o termo do filtro (2026-11-22): "p. N — …texto…" com o termo em negrito; clicar abre a lei na página,
    /// já com o termo procurado e selecionado nela (o mesmo caminho da aba Resultados).</summary>
    StackPanel TrechosNoCartao(TrechosDaLei achados, string termo)
    {
        var painel = new StackPanel { Spacing = 0, Margin = new Thickness(22, 6, 6, 0) };
        var estilo = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"];
        foreach (var r in achados.Trechos)
        {
            var pagina = r.Pagina.ToString(System.Globalization.CultureInfo.InvariantCulture) + (r.Ocr ? " · OCR" : "");
            var texto = new TextBlock { Style = estilo, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Left };
            texto.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = $"p. {pagina} — ", FontWeight = Tipografia.PesoForte });
            if (IndiceLegislacao.TermoNoTrecho(r, termo) is { } alvo)
            {
                var (inicio, tamanho) = alvo;
                texto.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = r.Trecho[..inicio] });
                texto.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = r.Trecho.Substring(inicio, tamanho), FontWeight = Tipografia.PesoNegrito, Foreground = CorDoTema("PmvniIconeLei") });
                texto.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = r.Trecho[(inicio + tamanho)..] });
            }
            else texto.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = r.Trecho });
            var b = new Button
            {
                Content = texto, Height = double.NaN, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = MotorInterface.RecuoAcaoLista, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = MotorInterface.SemBorda,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, $"Página {pagina}: {r.Trecho}");
            Dicas.Aplicar(b, $"Página {pagina}", r.Ocr
                ? "Abre a página no PDF original para conferir o texto reconhecido na imagem."
                : "Abre a lei no trecho que contém a palavra pesquisada.");
            var resultado = r;
            b.Click += async (_, _) => await TentarAsync(() => AbrirResultadoAsync(resultado, termo));
            painel.Children.Add(b);
        }
        var resto = achados.Paginas - achados.Trechos.Count;
        if (resto > 0)
            painel.Children.Add(new TextBlock
            {
                Text = resto == 1 ? "+ 1 outra página com este termo" : $"+ {resto.ToString(System.Globalization.CultureInfo.InvariantCulture)} outras páginas com este termo",
                Style = estilo, Margin = new Thickness(6, 2, 0, 0),
            });
        return painel;
    }

    Grid CartaoDaLei(LinhaAnexo l, bool favorita, TrechosDaLei? achados = null, string termo = "")
    {
        var grade = new Grid { Tag = l.Id, Padding = new Thickness(4, 8, 0, 8), ColumnSpacing = 10 };
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grade.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grade.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        grade.Children.Add(new FontIcon { Glyph = Glifos.Livro, FontSize = Tipografia.Glifo16, Foreground = CorDoTema("PmvniIconeLei"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) });

        var textos = new StackPanel { Spacing = 2 };
        textos.Children.Add(new TextBlock { Text = l.Titulo, Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"], MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
        var ementa = EmentaDe(l.Id);
        if (!string.IsNullOrEmpty(ementa))
        {
            var e = new TextBlock { Text = ementa, Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"],
                TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTipService.SetToolTip(e, ementa);
            textos.Children.Add(e);
        }
        var meta = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 3, 0, 0) };
        var tipo = ListaLegislacao.TipoDoTitulo(l.Titulo);
        if (tipo != TipoNorma.Outro)
        {
            meta.Children.Add(new Border
            {
                Background = CorDoTema("PmvniSeloTipoFundo"), CornerRadius = MotorInterface.RaioBlocoCompacto, Padding = new Thickness(9, 1, 9, 2), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = ListaLegislacao.RotuloTipo(tipo), Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"],
                    Foreground = CorDoTema("PmvniSeloTipoTexto") },
            });
            meta.Children.Add(new Border { Width = 1, Height = 14, Style = (Style)Application.Current.Resources["PmvniDivisoriaVerticalStyle"], VerticalAlignment = VerticalAlignment.Center });
        }
        meta.Children.Add(new FontIcon { Glyph = Glifos.Documento, FontSize = Tipografia.Glifo12, Style = (Style)Application.Current.Resources["PmvniIconeSecundarioStyle"] });
        meta.Children.Add(new TextBlock { Text = l.Paginas, Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"] });
        if (l.Selo is { } selo)
        {
            var aviso = new FontIcon { Glyph = Glifos.Avisos, FontSize = Tipografia.Glifo12, Style = (Style)Application.Current.Resources["PmvniIconeAtencaoStyle"], VerticalAlignment = VerticalAlignment.Center };
            ToolTipService.SetToolTip(aviso, selo);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(aviso, selo);
            meta.Children.Add(aviso);
        }
        textos.Children.Add(meta);
        Grid.SetColumn(textos, 1);
        grade.Children.Add(textos);

        var estrela = new Button
        {
            Content = new FontIcon { Glyph = favorita ? Glifos.Favorito : Glifos.Favoritar, Style = (Microsoft.UI.Xaml.Style)Microsoft.UI.Xaml.Application.Current.Resources["PmvniIconeAcao"], Foreground = favorita ? CorDoTema("PmvniFavorito") : null },
            Style = (Style)Application.Current.Resources["PmvniBarraButtonStyle"],
            Width = MotorInterface.Altura, Height = MotorInterface.Altura, Padding = MotorInterface.SemRecuo, VerticalAlignment = VerticalAlignment.Top,
        };
        var nomeEstrela = favorita ? "Tirar dos favoritos" : "Marcar como favorita";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(estrela, $"{nomeEstrela}: {l.Titulo}");
        // 2026-11-28: a dica no padrão do app (nome e descrição), como os outros botões.
        Dicas.Aplicar(estrela, nomeEstrela, favorita ? "A lei deixa de ficar no topo da lista." : "A lei passa a ficar no topo da lista.");
        var id = l.Id;
        estrela.Click += (_, _) =>
        {
            if (!ajustes.LeisFavoritas.Remove(id)) ajustes.LeisFavoritas.Add(id);
            SalvarAjustes();
            // A ordenação remove a própria estrela. Aguarde o fim do clique.
            DispatcherQueue.TryEnqueue(MontarListaDeLeis);
        };
        Grid.SetColumn(estrela, 2);
        grade.Children.Add(estrela);

        grade.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (achados is { Trechos.Count: > 0 })
        {
            var trechos = TrechosNoCartao(achados, termo);
            Grid.SetRow(trechos, 1);
            Grid.SetColumnSpan(trechos, 3);
            grade.Children.Add(trechos);
        }
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(grade, l.Titulo);
        return grade;
    }

    // Nunca retire da árvore o botão que ainda detém o foco do WinUI.
    void LiberarFocoDaLista(FrameworkElement removido)
    {
        if (removido.XamlRoot is not { } raiz || FocusManager.GetFocusedElement(raiz) is not DependencyObject foco ||
            !DentroDe(foco, removido)) return;
        if (removido != P.ListaLeis && removido.Parent is Grid cartao && P.ListaLeis.ContainerFromItem(cartao) is ListViewItem linha &&
            linha.Focus(FocusState.Programmatic)) return;
        P.FiltroLeis.Focus(FocusState.Programmatic);
    }

    /// <summary>Repõe os tópicos da lei aberta no cartão dela (depois que a leitura padronizada termina de desenhar a lei).</summary>
    void AtualizarTopicosNaLista()
    {
        // A troca de lei só altera o sumário. Conservar os cartões evita desmontar a linha clicada
        // e reconstruir a lista inteira enquanto a seleção e a rolagem estão mudando.
        var lista = P.ListaLeis;
        var aberto = leiAberta is { } lei ? lista.Items.OfType<Grid>().FirstOrDefault(c => Equals(c.Tag, lei.Id)) : null;
        if (topicosNoCartao is { } anterior)
        {
            LiberarFocoDaLista(anterior);
            if (anterior.Parent is Grid antigo) antigo.Children.Remove(anterior);
            topicosNoCartao = null;
        }
        lista.SelectedItem = aberto;
        if (aberto is null) return;
        var painel = new StackPanel { Margin = new Thickness(0, 8, 6, 0), Style = (Style)Application.Current.Resources["PmvniPilhaContornoStyle"], BorderThickness = MotorInterface.BordaSelecao, Padding = new Thickness(4, 0, 0, 0) };
        Grid.SetRow(painel, 2);
        Grid.SetColumnSpan(painel, 3);
        aberto.Children.Add(painel);
        topicosNoCartao = painel;
        if (topicosLei.Count == 0)
        {
            painel.Children.Add(new TextBlock
            {
                Text = leituraPadronizadaLigada ? "Esta lei não tem tópicos nem artigos reconhecíveis." : "Os artigos aparecem aqui quando o texto da lei estiver pronto.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 2, 0, 2),
                Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"],
            });
            return;
        }
        foreach (var (b, alvo) in topicosLei) painel.Children.Add(ItemDoTopico(b, alvo));
    }

    // ---------- ementas ----------

    string? EmentaDe(string id)
    {
        var a = anexosDoModulo.FirstOrDefault(x => x.Id == id);
        return a is not null && ementasLeis.TryGetValue(a.Sha256, out var e) ? e : null;
    }

    /// <summary>Lê, em segundo plano, a ementa das leis que ainda não têm (das 3 primeiras páginas do texto indexado) e remonta a lista
    /// quando terminar. Uma leitura por vez; lei sem texto fica sem ementa.</summary>
    void LerEmentasQueFaltam()
    {
        if (!lendoEmentas.IsCompleted) return;
        var faltam = anexosDoModulo.Where(a => a.TemTexto && !ementasLeis.ContainsKey(a.Sha256)).ToList();
        if (faltam.Count == 0) return;
        var acervo = legislacao.Acervo;
        lendoEmentas = Task.Run(() =>
        {
            var lidas = new List<(string Sha, string Ementa)>();
            foreach (var anexo in faltam)
            {
                var sha = anexo.Sha256;
                try
                {
                    var paginas = acervo.TextoDaVersao(anexo);
                    if (paginas is null) continue; // índice ainda não pronto: tenta de novo na próxima montagem
                    var blocos = LeituraPadronizada.Estruturar(paginas.Take(3).ToList());
                    var ementa = blocos.FirstOrDefault(b => b.Tipo == TipoBlocoLei.Ementa)?.Texto.Trim() ?? "";
                    lidas.Add((sha, ementa.Length > 240 ? ementa[..240] : ementa));
                }
                catch (Exception e) { RegistroErros.Gravar("legislacao.ementa", e); lidas.Add((sha, "")); }
            }
            return lidas;
        }).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully && t.Result.Count > 0)
                DispatcherQueue.TryEnqueue(() =>
                {
                    foreach (var (sha, ementa) in t.Result) ementasLeis[sha] = ementa;
                    MontarListaDeLeis();
                });
        }, TaskScheduler.Default);
    }
}
