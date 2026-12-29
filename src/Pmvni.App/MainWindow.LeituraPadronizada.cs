using Pmvni.Composicao.Web.Legislacao;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Pmvni.Legislacao;

namespace Pmvni.App;

/// <summary>Leitura padronizada da lei aberta, com resumo editável por artigo, figuras do PDF e navegação pelo sumário.</summary>
public sealed partial class MainWindow
{
    static Style EstiloLeitura(string chave) => (Style)Application.Current.Resources[chave];

    const string DicaResumoAutomatico = "Resumo automático do texto do artigo (não substitui a leitura). Clique no lápis para escrever outro.";
    internal const string AvisoSemImagens = "Não foi possível preparar as imagens desta lei. Figuras, tabelas em imagem e anexos gráficos estão no PDF original.";
    const string DicaResumoEditado = "Resumo escrito por você. Clique no lápis para mudar ou voltar ao automático.";

    bool leituraPadronizadaLigada;
    /// <summary>Os tópicos (Título, Capítulo, Seção) e artigos da lei aberta, com o bloco da folha a que levam: o cartão da lei na lista
    /// mostra esses itens (2026-11-16, no lugar da coluna "Neste documento").</summary>
    readonly List<(BlocoLei Bloco, TrechoLei Alvo)> topicosLei = [];
    readonly Dictionary<string, (TextBlock Folha, TextBlock Sumario, string Automatico)> resumosNaTela = new(StringComparer.Ordinal);
    Dictionary<string, string> resumosEditados = new(StringComparer.Ordinal);
    IReadOnlyList<string>? paginasLeitura;
    CancellationTokenSource? figurasLeitura;

    // Todos os dispositivos pertencem ao mesmo documento do WinUI. Os resumos e as figuras
    // são controles incorporados, fora dos trechos da lei que podem integrar uma citação.
    sealed record TrechoLei(BlocoLei Bloco, Paragraph Paragrafo, string Texto, int Inicio)
    {
        public int PaginaEm(int indice) => Bloco.PaginaDoCaractere(indice - (Texto.Length - Bloco.Texto.Length));

        // TextPointer conta as marcas de abertura e fechamento do negrito, o texto da lei não.
        public int Indice(int offset) => Paragrafo.Inlines.OfType<Run>()
            .Sum(r => Math.Clamp(offset - r.ContentStart.Offset, 0, r.Text.Length));

        public TextPointer Posicao(int indice)
        {
            foreach (var r in Paragrafo.Inlines.OfType<Run>())
            {
                if (indice < r.Text.Length) return r.ContentStart.GetPositionAtOffset(indice, LogicalDirection.Forward);
                indice -= r.Text.Length;
            }
            return Paragrafo.Inlines.Last().ContentEnd;
        }
    }
    readonly List<TrechoLei> blocosDoLeitor = [];
    List<(TrechoLei Alvo, int Inicio, int Tamanho, int Pagina, int UltimaPagina)> ocorrenciasLeitor = [];
    RichTextBlock? documentoLei;
    FrameworkElement? avisoFigurasLei;
    PainelQuebra? selosDaLei;
    TrechoLei? trechoAtivo;
    string buscaLeitor = "";
    int indiceBusca = -1;

    bool NaLeituraPadronizada => leituraPadronizadaLigada && ReferenceEquals(P.ModoLeitura.SelectedItem, P.ModoPadronizado);

    void LimparRealce()
    {
        documentoLei?.TextHighlighters.Clear();
        trechoAtivo = null;
    }

    void RealcarBloco(TrechoLei alvo, bool navegar, int inicio = 0, int? tamanho = null)
    {
        LimparRealce();
        if (documentoLei is not { } texto || !blocosDoLeitor.Contains(alvo)) return;
        trechoAtivo = alvo;
        var marca = new TextHighlighter();
        marca.Ranges.Add(new TextRange { StartIndex = alvo.Inicio + inicio,
            Length = tamanho ?? (alvo.Bloco.Rotulo.Length > 0 ? alvo.Bloco.Rotulo.Length : alvo.Texto.Length) });
        texto.TextHighlighters.Add(marca);
        if (navegar)
        {
            P.RolagemPadronizada.UpdateLayout();
            var posicao = alvo.Posicao(inicio).GetCharacterRect(LogicalDirection.Forward);
            texto.StartBringIntoView(new BringIntoViewOptions { TargetRect = new Windows.Foundation.Rect(0,
                Math.Max(0, posicao.Y - 8), 1, Math.Max(1, posicao.Height)), VerticalAlignmentRatio = 0, AnimationDesired = false });
        }
    }

    ProcuraLei BuscarNaLeitura(string termo, int passo, int pagina, bool navegar = true)
    {
        var chave = Pmvni.Legislacao.TextoPesquisa.ChaveBusca(termo);
        // F3 e Shift+F3 só movem o destaque entre os resultados da mesma leitura.
        if (chave != buscaLeitor || chave.Length == 0) ocorrenciasLeitor = [];
        var ocorrencias = ocorrenciasLeitor;
        if (chave.Length > 0 && ocorrencias.Count == 0)
        {
            foreach (var trecho in blocosDoLeitor)
            {
                foreach (var (inicio, tamanho) in Pmvni.Legislacao.TextoPesquisa.Ocorrencias(trecho.Texto, chave))
                    ocorrencias.Add((trecho, inicio, tamanho, trecho.PaginaEm(inicio), trecho.PaginaEm(inicio + tamanho - 1)));
            }
        }
        LimparRealce();
        if (ocorrencias.Count == 0) { buscaLeitor = chave; indiceBusca = -1; return new(0, 0, null); }
        var primeira = buscaLeitor != chave || indiceBusca < 0;
        if (primeira)
        {
            // Localiza a ocorrência na página pedida mesmo quando o artigo começa em outra.
            indiceBusca = ocorrencias.FindIndex(o => o.UltimaPagina >= pagina);
            if (indiceBusca < 0) indiceBusca = 0;
        }
        else indiceBusca = (indiceBusca + passo + ocorrencias.Count) % ocorrencias.Count;
        buscaLeitor = chave;
        var atual = ocorrencias[indiceBusca];
        var paginaDaOcorrencia = primeira ? Math.Clamp(pagina, atual.Pagina, atual.UltimaPagina) : atual.Pagina;
        RealcarBloco(atual.Alvo, navegar, atual.Inicio, atual.Tamanho);
        return new(ocorrencias.Count, indiceBusca + 1, paginaDaOcorrencia);
    }

    bool selecionandoPdfPorComando;

    void SelecionarPdfPorComando()
    {
        selecionandoPdfPorComando = true;
        try { P.ModoLeitura.SelectedItem = P.ModoPdf; }
        finally { selecionandoPdfPorComando = false; }
    }

    void IniciarLeituraPadronizada()
    {
        P.ModoLeitura.SelectionChanged += (_, _) =>
        {
            var pagina = paginaLei;
            AplicarModoLeitura();
            // O seletor manual acompanha o tópico ou a ocorrência da leitura.
            // Uma troca solicitada pelos comandos de navegação já tem destino próprio.
            if (selecionandoPdfPorComando || !leituraPadronizadaLigada || NaLeituraPadronizada ||
                navegacaoLeis.Documento is not { } documento) return;
            P.Leitor.UpdateLayout();
            _ = NaFilaAsync(() => !fechada && moduloAtual == Modulo.Legislacao && !P.ConsultaVisivel &&
                !NaLeituraPadronizada && navegacaoLeis.AindaAberto(documento)
                    ? TentarAsync(() => IrPaginaNaVezAsync(pagina)) : Task.CompletedTask);
        };
    }

    /// <summary>Depois de abrir a lei: estrutura o texto (fora da thread da janela) com as figuras e os resumos guardados e mostra a
    /// leitura padronizada, se houver texto. Figuras ainda não lidas: a leitura aparece já, com o aviso "Preparando as imagens…", e é
    /// redesenhada quando o extrator as entregar (uma vez por PDF; depois ficam guardadas).</summary>
    async Task MostrarLeituraPadronizadaAsync(Anexo anexo)
    {
        figurasLeitura?.Cancel();
        buscaLeitor = "";
        indiceBusca = -1;
        var id = anexo.Id;
        var (paginas, figuras, resumos) = await Task.Run(() =>
        {
            var a = legislacao.Acervo;
            return (a.TextoDaVersao(anexo), a.Figuras(id, anexo.Sha256), a.Resumos(id));
        });
        var blocos = paginas is null ? [] : await Task.Run(() => LeituraPadronizada.Estruturar(paginas, figuras));
        if (fechada || leiAberta?.Id != anexo.Id || leiAberta.Sha256 != anexo.Sha256) return;
        paginasLeitura = paginas;
        resumosEditados = new Dictionary<string, string>(resumos, StringComparer.Ordinal);
        var semImagens = figuras is null && blocos.Count > 0;
        leituraPadronizadaLigada = blocos.Count > 0;
        Desenhar(anexo, blocos, semImagens ? EstadoFiguras.Preparando : EstadoFiguras.Prontas);
        P.ModoLeitura.Visibility = blocos.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        P.ModoLeitura.SelectedItem = leituraPadronizadaLigada ? P.ModoPadronizado : P.ModoPdf;
        AplicarModoLeitura();
        if (semImagens)
        {
            var cts = figurasLeitura = new CancellationTokenSource();
            _ = PrepararFigurasAsync(anexo, cts);
        }
    }

    enum EstadoFiguras { Prontas, Preparando }

    async Task PrepararFigurasAsync(Anexo anexo, CancellationTokenSource cts)
    {
        var ct = cts.Token;
        try
        {
            var figuras = await legislacao.FigurasAsync(anexo.Id, ct, anexo.Sha256);
            if (fechada || ct.IsCancellationRequested || !ReferenceEquals(figurasLeitura, cts) || leiAberta?.Id != anexo.Id ||
                leiAberta.Sha256 != anexo.Sha256 || !leituraPadronizadaLigada || paginasLeitura is not { } paginas) return;
            // Sem figuras novas, o texto e a seleção continuam os mesmos. Substituir só o indicador.
            if (figuras is not { Count: > 0 })
            {
                if (selosDaLei is { } selos && avisoFigurasLei is { } aviso)
                {
                    selos.Children.Remove(aviso);
                    avisoFigurasLei = null;
                    if (figuras is null) AvisarSemImagens(selos);
                }
                return;
            }
            var blocos = await Task.Run(() => LeituraPadronizada.Estruturar(paginas, figuras), ct);
            if (fechada || ct.IsCancellationRequested || !ReferenceEquals(figurasLeitura, cts) ||
                leiAberta?.Id != anexo.Id || leiAberta.Sha256 != anexo.Sha256 || !leituraPadronizadaLigada) return;
            var selecionado = trechoAtivo?.Bloco;
            var deslocamento = P.RolagemPadronizada.VerticalOffset;
            var selecao = IntervalosDaLei().ToArray();
            Desenhar(anexo, blocos, EstadoFiguras.Prontas);
            P.RolagemPadronizada.UpdateLayout();
            RestaurarSelecaoDaLei(selecao);
            if (buscaLeitor.Length > 0) BuscarNaLeitura(buscaLeitor, 0, paginaLei, false);
            else if (selecionado != null && blocosDoLeitor.FirstOrDefault(x => x.Bloco == selecionado) is { } alvo) RealcarBloco(alvo, false);
            P.RolagemPadronizada.ChangeView(null, deslocamento, null, true);
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (Exception e) { RegistroErros.Gravar("legislacao.figuras", e); }
        finally
        {
            // Terminada a leitura ninguém mais usa o token: libera (e só some da janela se ainda é a leitura em curso).
            if (ReferenceEquals(figurasLeitura, cts)) figurasLeitura = null;
            cts.Dispose();
        }
    }

    void EsconderLeituraPadronizada()
    {
        figurasLeitura?.Cancel();
        figurasLeitura = null;
        leituraPadronizadaLigada = false;
        paginasLeitura = null;
        P.ModoLeitura.Visibility = Visibility.Collapsed;
        SoltarDocumentoDaLei();
        P.VistaPadronizada.Visibility = Visibility.Collapsed;
        AtualizarTopicosNaLista();
    }

    void AplicarModoLeitura()
    {
        var padronizada = NaLeituraPadronizada;
        AtualizarSelecaoDaLei();
        P.VistaPadronizada.Visibility = padronizada ? Visibility.Visible : Visibility.Collapsed;
        P.Leitor.Visibility = padronizada ? Visibility.Collapsed : Visibility.Visible;
        AtualizarMemoriaWeb();
    }

    void SoltarDocumentoDaLei()
    {
        // O WinUI pode entregar SelectionChanged e SizeChanged na retirada da árvore visual.
        // Invalide os ponteiros do documento antigo antes de destacar os controles.
        var anterior = documentoLei;
        documentoLei = null;
        avisoFigurasLei = null;
        selosDaLei = null;
        trechoAtivo = null;
        if (anterior is { IsLoaded: true })
        {
            if (Raiz.XamlRoot is { } raiz && Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(raiz) is DependencyObject foco &&
                DentroDe(foco, anterior)) P.RolagemPadronizada.Focus(FocusState.Programmatic);
            anterior.TextHighlighters.Clear();
        }
        blocosDoLeitor.Clear();
        ocorrenciasLeitor = [];
        topicosLei.Clear();
        resumosNaTela.Clear();
        P.TextoPadronizado.Children.Clear();
    }

    static void AvisarSemImagens(PainelQuebra selos)
    {
        var semImagens = Selo("Sem as imagens do PDF", alerta: true);
        ToolTipService.SetToolTip(semImagens, AvisoSemImagens);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(semImagens, AvisoSemImagens);
        selos.Children.Add(semImagens);
    }

    void Desenhar(Anexo anexo, IReadOnlyList<BlocoLei> blocos, EstadoFiguras estado)
    {
        SoltarDocumentoDaLei();
        var t = P.TextoPadronizado;
        t.Children.Add(CabecalhoDaFolha());
        // Selos de cima: a esfera, o aviso de que é a leitura do texto do PDF e o andamento das imagens.
        var selos = selosDaLei = new PainelQuebra { Espaco = 8, EspacoLinhas = 6, CentrarNaLinha = true, Margin = new Thickness(0, 0, 0, 6) };
        selos.Children.Add(Selo(Esferas.Rotulo(anexo.Esfera)));
        selos.Children.Add(Selo("Leitura padronizada do texto do PDF"));
        if (estado == EstadoFiguras.Preparando)
        {
            var andamento = new Grid { ColumnSpacing = 8 };
            andamento.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            andamento.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            andamento.Children.Add(new ProgressRing { IsActive = true, Width = 14, Height = 14 });
            var aviso = CartoesDePainel.Apoio("Preparando as imagens do PDF…");
            Grid.SetColumn(aviso, 1);
            andamento.Children.Add(aviso);
            selos.Children.Add(avisoFigurasLei = new Border { Style = EstiloLeitura("PmvniSeloNeutro"), Padding = new Thickness(12, 4, 14, 5), Child = andamento });
        }
        t.Children.Add(selos);
        if (!blocos.Any(b => b.Tipo == TipoBlocoLei.Epigrafe)) t.Children.Add(Epigrafe(anexo.Titulo));
        CriarDocumentoLei(anexo, blocos);
        MenuTexto.Aplicar(t);
        P.RolagemPadronizada.ChangeView(null, 0, null, true);
        AtualizarTopicosNaLista();
    }

    /// <summary>Um item dos tópicos no cartão da lei: "Art. 1º" e o resumo (automático em itálico; o escrito pelo usuário, normal), ou
    /// o título/capítulo/seção em negrito. Clicar leva a folha até o bloco (e mostra a leitura padronizada, se estava no PDF).</summary>
    Button ItemDoTopico(BlocoLei b, TrechoLei alvo)
    {
        var recuo = b.Tipo switch { TipoBlocoLei.Titulo => 0, TipoBlocoLei.Capitulo => 6, TipoBlocoLei.Secao or TipoBlocoLei.Subsecao => 12, _ => 16 };
        FrameworkElement conteudo;
        if (b.Tipo == TipoBlocoLei.Artigo)
        {
            var rotulo = Rotulinho(b.Rotulo);
            var resumo = new TextBlock
            {
                Style = EstiloLeitura("PmvniSecondaryTextStyle"), TextWrapping = TextWrapping.Wrap, MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var linha = new Grid { ColumnSpacing = 8 };
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 52 });
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(resumo, 1);
            linha.Children.Add(rotulo);
            linha.Children.Add(resumo);
            if (resumosNaTela.TryGetValue(b.Chave, out var r)) resumosNaTela[b.Chave] = (r.Folha, resumo, r.Automatico);
            AplicarResumo(b.Chave);
            conteudo = linha;
        }
        else
        {
            conteudo = new TextBlock
            {
                Text = b.Rotulo + (b.Texto.Length > 0 ? " – " + b.Texto : ""), TextWrapping = TextWrapping.Wrap, MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis, Style = EstiloLeitura("PmvniPainelCartaoTitulo"),
            };
        }
        var botao = new Button
        {
            Content = conteudo, Height = double.NaN, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = MotorInterface.RecuoNivel(recuo), Margin = new Thickness(0, b.Tipo == TipoBlocoLei.Artigo ? 0 : 4, 0, 0),
            Style = EstiloLeitura("PmvniBarraButtonStyle"),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(botao, b.Tipo == TipoBlocoLei.Artigo ? b.Rotulo : b.Rotulo + " " + b.Texto);
        Dicas.Aplicar(botao, b.Rotulo, "Vai até este trecho da lei e o destaca na leitura.");
        botao.Click += (_, _) =>
        {
            if (fechada || !leituraPadronizadaLigada || !blocosDoLeitor.Contains(alvo)) return;
            if (leituraPadronizadaLigada && !ReferenceEquals(P.ModoLeitura.SelectedItem, P.ModoPadronizado))
            {
                P.ModoLeitura.SelectedItem = P.ModoPadronizado;
                AplicarModoLeitura();
                P.RolagemPadronizada.UpdateLayout();
            }
            buscaLeitor = "";
            indiceBusca = -1;
            paginaLei = b.Pagina;
            AtualizarRodapeLegislacao();
            AtualizarComandos();
            RealcarBloco(alvo, true);
        };
        return botao;
    }


    // ---- Peças da folha ----

    static FrameworkElement CabecalhoDaFolha()
    {
        var textos = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Spacing = 2, Margin = new Thickness(0, 0, 0, 10) };
        textos.Children.Add(new TextBlock
        {
            Text = Pmvni.Composicao.Kit.Cabecalho.OrgaoPadrao, Style = EstiloLeitura("PmvniAjusteTitulo"), TextAlignment = TextAlignment.Right,
        });
        textos.Children.Add(new TextBlock
        {
            Text = "Leitura padronizada da legislação", Style = EstiloLeitura("PmvniSecondaryTextStyle"), TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap,
        });
        var faixas = new Grid { Height = 4 };
        foreach (var (peso, estilo) in new[] { (48, "PmvniDivisoriaVerticalStyle"), (28, "PmvniSeloSucesso"), (24, "PmvniSeloAtencao") })
        {
            faixas.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(peso, GridUnitType.Star) });
            var r = new Border { Style = EstiloLeitura(estilo), Padding = new Thickness(0), BorderThickness = MotorInterface.SemBorda, CornerRadius = MotorInterface.RaioReto };
            Grid.SetColumn(r, faixas.ColumnDefinitions.Count - 1);
            faixas.Children.Add(r);
        }
        return new StackPanel { Margin = new Thickness(0, 0, 0, 14), Children = { textos, faixas } };
    }

    static BitmapImage ImagemDe(Stream origem)
    {
        var fluxo = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        var escrita = System.IO.WindowsRuntimeStreamExtensions.AsStreamForWrite(fluxo);
        origem.CopyTo(escrita);
        escrita.Flush();
        fluxo.Seek(0);
        var imagem = new BitmapImage();
        imagem.SetSource(fluxo);
        return imagem;
    }

    static Border Selo(string texto, bool alerta = false) => new()
    {
        Style = EstiloLeitura(alerta ? "PmvniSeloAtencao" : "PmvniSeloNeutro"),
        Padding = new Thickness(12, 5, 12, 6),
        Child = CartoesDePainel.Apoio(texto),
    };

    static FrameworkElement Nota(string titulo, string texto)
    {
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(new FontIcon
        {
            Glyph = Glifos.Avisos, FontSize = Tipografia.Glifo16, Width = 24, Height = 24,
            Style = EstiloLeitura("PmvniIconeAtencaoStyle"), VerticalAlignment = VerticalAlignment.Top,
        });
        var tb = CartoesDePainel.Apoio("");
        tb.Inlines.Add(new Bold { Inlines = { new Run { Text = titulo } } });
        tb.Inlines.Add(new Run { Text = "   " + texto });
        Grid.SetColumn(tb, 1);
        g.Children.Add(tb);
        return new Border
        {
            Style = EstiloLeitura("PmvniSeloAtencao"), Padding = new Thickness(14, 9, 14, 9),
            Margin = new Thickness(0, 4, 0, 6), Child = g,
        };
    }

    static TextBlock Rotulinho(string texto) => new()
    {
        Text = texto, Style = EstiloLeitura("PmvniPainelRotulo"),
    };

    static FrameworkElement Epigrafe(string texto)
    {
        var g = new Grid { ColumnSpacing = 14, Margin = new Thickness(0, 10, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(new Border { Style = EstiloLeitura("PmvniDivisoriaVerticalStyle"), CornerRadius = MotorInterface.RaioDetalhe });
        var tb = new TextBlock
        {
            Text = texto, Style = EstiloLeitura("PmvniTituloPaginaStyle"), IsTextSelectionEnabled = true,
        };
        Grid.SetColumn(tb, 1);
        g.Children.Add(tb);
        return g;
    }

    void AtualizarSelecaoDaLei()
    {
        var tem = NaLeituraPadronizada
            ? IntervalosDaLei().Any(i => !blocosDoLeitor[i.Bloco].Texto.AsSpan(i.De, i.Ate - i.De).IsWhiteSpace())
            : selecaoPdfDaLei;
        if (tem == selecaoNaLei) return;
        selecaoNaLei = tem;
        AtualizarComandosLegislacao();
    }

    IEnumerable<(int Bloco, int De, int Ate)> IntervalosDaLei()
    {
        // Durante a abertura, o RichTextBlock já existe, mas o WinUI pode ainda não ter
        // criado os ponteiros da seleção. A mudança para a leitura ocorre antes do layout.
        if (documentoLei is not { SelectionStart: { } primeiroPonto, SelectionEnd: { } ultimoPonto }) yield break;
        var inicio = primeiroPonto.Offset;
        var fim = ultimoPonto.Offset;
        if (inicio == fim) yield break;
        // A seleção muda a cada movimento do ponteiro. Pule os artigos anteriores ao início.
        int primeiro = 0, limite = blocosDoLeitor.Count;
        while (primeiro < limite)
        {
            int meio = primeiro + (limite - primeiro) / 2;
            if (blocosDoLeitor[meio].Paragrafo.ContentEnd.Offset <= inicio) primeiro = meio + 1;
            else limite = meio;
        }
        for (int i = primeiro; i < blocosDoLeitor.Count; i++)
        {
            var trecho = blocosDoLeitor[i];
            if (trecho.Paragrafo.ContentStart.Offset >= fim) break;
            int de = trecho.Indice(inicio), ate = trecho.Indice(fim);
            if (ate > de) yield return (i, de, ate);
        }
    }

    // O índice é entre blocos de texto, independente das figuras que acabaram de chegar.
    void RestaurarSelecaoDaLei((int Bloco, int De, int Ate)[] intervalos)
    {
        if (intervalos.Length > 0 && intervalos[^1].Bloco < blocosDoLeitor.Count)
            documentoLei?.Select(blocosDoLeitor[intervalos[0].Bloco].Posicao(intervalos[0].De),
                blocosDoLeitor[intervalos[^1].Bloco].Posicao(intervalos[^1].Ate));
        AtualizarSelecaoDaLei();
    }

    SelecaoLei SelecaoPadronizada()
    {
        var linhas = new List<string>();
        int? primeira = null, ultima = null;
        foreach (var (i, de, ate) in IntervalosDaLei())
        {
            var trecho = blocosDoLeitor[i];
            var linha = trecho.Texto[de..ate];
            if (string.IsNullOrWhiteSpace(linha)) continue;
            linhas.Add(linha);
            primeira ??= trecho.PaginaEm(ate - linha.TrimStart().Length);
            ultima = trecho.PaginaEm(de + linha.TrimEnd().Length - 1);
        }
        return new(string.Join(Environment.NewLine, linhas), primeira, ultima);
    }

    void CriarDocumentoLei(Anexo anexo, IReadOnlyList<BlocoLei> blocos)
    {
        var texto = documentoLei = new RichTextBlock { SelectionFlyout = null };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(texto, anexo.Titulo);
        texto.SelectionChanged += (_, _) =>
        {
            if (ReferenceEquals(documentoLei, texto) && texto.IsLoaded && !fechada) AtualizarSelecaoDaLei();
        };
        var menu = PartesDoMotor.CriarMenu();
        var copiar = new MenuFlyoutItem { Text = "Copiar", KeyboardAcceleratorTextOverride = "Ctrl+C" };
        var citar = new MenuFlyoutItem { Text = "Copiar citação", KeyboardAcceleratorTextOverride = "Ctrl+Shift+C" };
        Dicas.Aplicar(citar, citar.Text, "Copia o trecho selecionado com a referência da norma e das páginas.", "Ctrl+Shift+C");
        var tudo = new MenuFlyoutItem { Text = "Selecionar tudo", KeyboardAcceleratorTextOverride = "Ctrl+A" };
        Dicas.Aplicar(tudo, tudo.Text, "Seleciona todo o texto da norma no leitor.", "Ctrl+A");
        menu.Items.Add(tudo);
        menu.Items.Add(copiar);
        menu.Items.Add(citar);
        TrechoLei? sobMouse = null;
        texto.ContextRequested += (_, e) =>
        {
            if (fechada || !ReferenceEquals(documentoLei, texto) || !texto.IsLoaded) return;
            var comPonto = e.TryGetPosition(texto, out var ponto);
            sobMouse = null;
            if (comPonto && !selecaoNaLei && texto.GetPositionFromPoint(ponto) is { } pos)
                sobMouse = blocosDoLeitor.FirstOrDefault(t =>
                    t.Paragrafo.ContentStart.Offset <= pos.Offset && pos.Offset <= t.Paragrafo.ContentEnd.Offset);
            copiar.Text = sobMouse is null ? "Copiar" : "Copiar parágrafo";
            Dicas.Aplicar(copiar, copiar.Text, sobMouse is null ? "Copia o trecho selecionado da norma." : "Copia o parágrafo sob o ponteiro.", "Ctrl+C");
            copiar.IsEnabled = selecaoNaLei || sobMouse is not null;
            citar.IsEnabled = selecaoNaLei;
            if (comPonto) menu.ShowAt(texto, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = ponto });
            else menu.ShowAt(texto);
            e.Handled = true;
        };
        copiar.Click += async (_, _) =>
        {
            if (sobMouse is { } alvo) AreaTransferencia.Copiar(alvo.Texto);
            else await ExecutarComandoAsync(ComandosApp.LegislacaoCopiar);
        };
        citar.Click += async (_, _) => await ExecutarComandoAsync(ComandosApp.LegislacaoCopiarCitacao);
        tudo.Click += (_, _) => texto.SelectAll();
        texto.ContextFlyout = null;

        var incorporados = new List<FrameworkElement>();
        // TextHighlighter conta apenas os caracteres dos Runs, sem separadores de
        // parágrafo nem os controles de resumo e figura.
        int posicao = 0;
        void Incorporar(FrameworkElement controle)
        {
            incorporados.Add(controle);
            var p = new Paragraph { Margin = new Thickness(0, 14, 0, 2) };
            p.Inlines.Add(new InlineUIContainer { Child = controle });
            texto.Blocks.Add(p);
        }
        foreach (var b in blocos)
        {
            if (b.Tipo == TipoBlocoLei.Figura) { Incorporar(Figura(b)); continue; }
            if (b.Tipo == TipoBlocoLei.Artigo) Incorporar(ResumoDoArtigo(anexo, b));
            var recuo = b.Tipo switch { TipoBlocoLei.Paragrafo => 24, TipoBlocoLei.Inciso => 44, TipoBlocoLei.Alinea => 66, _ => 0 };
            var titulo = b.Tipo is TipoBlocoLei.Epigrafe or TipoBlocoLei.Titulo or TipoBlocoLei.Capitulo or TipoBlocoLei.Secao or TipoBlocoLei.Subsecao;
            var p = new Paragraph
            {
                Margin = new Thickness(recuo, titulo ? 16 : 5, 0, 4),
                TextAlignment = titulo ? TextAlignment.Left : TextAlignment.Justify,
                LineHeight = titulo ? 30 : 26
            };
            if (titulo)
            {
                p.FontSize = b.Tipo switch { TipoBlocoLei.Epigrafe => 22, TipoBlocoLei.Titulo => 19, _ => 16 };
                p.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            }
            if (b.Tipo == TipoBlocoLei.Ementa) p.FontStyle = Windows.UI.Text.FontStyle.Italic;
            var rotulo = b.Rotulo;
            if (rotulo.Length > 0 && b.Texto.Length > 0) rotulo += titulo ? " — " : " ";
            if (rotulo.Length > 0) p.Inlines.Add(new Run { Text = rotulo, FontWeight = Microsoft.UI.Text.FontWeights.Bold });
            if (b.Texto.Length > 0) p.Inlines.Add(new Run { Text = b.Texto });
            texto.Blocks.Add(p);
            var trecho = new TrechoLei(b, p, rotulo + b.Texto, posicao);
            posicao += trecho.Texto.Length;
            blocosDoLeitor.Add(trecho);
            if (b.Tipo is TipoBlocoLei.Titulo or TipoBlocoLei.Capitulo or TipoBlocoLei.Secao or TipoBlocoLei.Subsecao or TipoBlocoLei.Artigo)
                topicosLei.Add((b, trecho));
        }
        // Os controles de edição dos resumos continuam clicáveis, sem fazer parte da seleção.
        texto.SizeChanged += (_, e) =>
        {
            if (fechada || !ReferenceEquals(documentoLei, texto) || e.NewSize.Width <= 0 || e.NewSize.Width == e.PreviousSize.Width) return;
            foreach (var controle in incorporados) controle.Width = Math.Max(1, e.NewSize.Width - 2);
        };
        P.TextoPadronizado.Children.Add(texto);
    }

    FrameworkElement ResumoDoArtigo(Anexo anexo, BlocoLei b)
    {
        var topo = new Grid { ColumnSpacing = 10 };
        topo.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var resumo = new TextBlock
        {
            Style = EstiloLeitura("PmvniAjusteAjuda"),
            TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.WordEllipsis,
        };
        topo.Children.Add(resumo);
        var lapis = new Button
        {
            Style = EstiloLeitura("PmvniBarraButtonStyle"), Width = MotorInterface.Altura, Height = MotorInterface.Altura, Padding = MotorInterface.SemRecuo,
            Content = new FontIcon { Glyph = Glifos.Editar, Style = EstiloLeitura("PmvniIconeSecundarioStyle") },
        };
        Dicas.Aplicar(lapis, "Escrever o resumo", "Troca o resumo automático deste artigo por um escrito por você.");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(lapis, "Escrever o resumo do " + b.Rotulo);
        // Leis longas podem ter centenas de artigos. Monte o editor apenas no primeiro uso.
        Flyout? editor = null;
        lapis.Click += (_, _) => (editor ??= FlyoutDoResumo(anexo, b)).ShowAt(lapis);
        Grid.SetColumn(lapis, 1);
        topo.Children.Add(lapis);
        resumosNaTela[b.Chave] = (resumo, resumo, b.Resumo);
        AplicarResumo(b.Chave);

        return new Border { Style = EstiloLeitura("PmvniCartaoStyle"), BorderThickness = MotorInterface.BordaInferior,
            Padding = new Thickness(0, 0, 0, 6), Child = topo };
    }

    /// <summary>Mostra o resumo do artigo na folha e no sumário: o escrito pelo usuário, se houver; senão o automático (itálico).</summary>
    void AplicarResumo(string chave)
    {
        if (!resumosNaTela.TryGetValue(chave, out var r)) return;
        var editado = resumosEditados.TryGetValue(chave, out var e) ? e : null;
        var texto = editado ?? r.Automatico;
        foreach (var tb in new[] { r.Folha, r.Sumario }.Distinct())
        {
            tb.Text = texto;
            tb.FontStyle = editado is null ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal;
            tb.Visibility = texto.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            ToolTipService.SetToolTip(tb, editado is null ? DicaResumoAutomatico : DicaResumoEditado);
        }
    }

    Flyout FlyoutDoResumo(Anexo anexo, BlocoLei b)
    {
        var caixa = new TextBox
        {
            Header = "Resumo do " + b.Rotulo, PlaceholderText = b.Resumo, MaxLength = AcervoLegislacao.MaximoResumo, Width = 360, TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = false,
        };
        var salvar = new Button { Content = "Salvar", Style = EstiloLeitura("PmvniBotaoPrimarioStyle") };
        IconeDeAcao.SetGlifo(salvar, Glifos.Salvar);
        var automatico = new Button { Content = "Voltar ao automático" };
        IconeDeAcao.SetGlifo(automatico, Glifos.Restaurar);
        Dicas.Aplicar(salvar, "Salvar", "Guarda o seu resumo deste artigo com os dados da lei.");
        var nota = new TextBlock
        {
            Text = "O resumo automático é tirado do próprio texto do artigo. O seu fica guardado com os dados da lei; o PDF não muda.",
            Style = EstiloLeitura("PmvniAjusteAjuda"), Width = 360,
        };
        var flyout = new Flyout
        {
            ShouldConstrainToRootBounds = true,
            Content = new StackPanel { Spacing = 10, Children = { caixa, nota, new PainelQuebra { Espaco = 8, Children = { salvar, automatico } } } },
        };
        string? anterior = null;
        flyout.Opening += (_, _) =>
        {
            anterior = resumosEditados.GetValueOrDefault(b.Chave);
            caixa.Text = anterior ?? b.Resumo;
            automatico.IsEnabled = resumosEditados.ContainsKey(b.Chave);
            Dicas.Aplicar(automatico, "Voltar ao automático", "Apaga o seu resumo e volta a usar o tirado do texto do artigo.",
                motivo: automatico.IsEnabled ? null : "O resumo deste artigo já é automático.");
        };
        async void Gravar(string? texto)
        {
            flyout.Hide();
            var esperado = anterior;
            var t = AcervoLegislacao.NormalizarResumo(texto);
            if (t == b.Resumo) t = ""; // igual ao automático: não precisa guardar
            try
            {
                await NaFilaAsync(async () =>
                {
                    await Task.Run(() => legislacao.Acervo.DefinirResumo(anexo.Id, b.Chave, t, anexo.Sha256, esperado));
                    // A mesma chave (por exemplo, "Art. 1º") pode existir na próxima lei aberta.
                    if (fechada || leiAberta is not { } atual || atual.Id != anexo.Id || atual.Sha256 != anexo.Sha256) return;
                    if (t.Length == 0) resumosEditados.Remove(b.Chave);
                    else resumosEditados[b.Chave] = t;
                    AplicarResumo(b.Chave);
                });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or KeyNotFoundException or ArgumentException)
            {
                RegistroErros.Gravar("legislacao.resumo", e);
                MostrarMensagem(InfoBarSeverity.Error, "Não foi possível guardar o resumo", Erro(e));
            }
        }
        salvar.Click += (_, _) => Gravar(caixa.Text);
        automatico.Click += (_, _) => Gravar(null);
        caixa.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; Gravar(caixa.Text); } };
        return flyout;
    }

    FrameworkElement Figura(BlocoLei b)
    {
        var f = b.Figura!;
        var painel = new StackPanel { Spacing = 8 };
        var paginaInteira = f.Origem is OrigemFigura.Pagina or OrigemFigura.Falhou;
        if (paginaInteira)
            painel.Children.Add(Nota(b.Rotulo, f.Origem == OrigemFigura.Pagina
                ? "Esta página do PDF tem conteúdo gráfico que não pôde ser separado do texto: abaixo, a página inteira."
                : $"Não foi possível mostrar este conteúdo aqui. Veja a página {f.Pagina} em PDF original."));
        else painel.Children.Add(Rotulinho(b.Rotulo));
        if (f.Dados.Length > 0)
        {
            try
            {
                using var dados = new MemoryStream(f.Dados, writable: false);
                var imagem = new Image
                {
                    Source = ImagemDe(dados), Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center,
                    MaxWidth = Math.Max(48, f.Largura * 96 / 72),
                };
                ToolTipService.SetToolTip(imagem, $"Recorte da página {f.Pagina} do PDF");
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(imagem, b.Rotulo);
                painel.Children.Add(imagem);
            }
            catch (Exception e)
            {
                RegistroErros.Gravar("legislacao.figura", e);
                if (!paginaInteira) painel.Children.Add(Nota(b.Rotulo, $"Não foi possível mostrar esta figura. Veja a página {f.Pagina} em PDF original."));
            }
        }
        return new Border
        {
            Style = EstiloLeitura("PmvniCartaoStyle"),
            Padding = new Thickness(14, 10, 14, 14), Margin = new Thickness(0, 10, 0, 6), Child = painel,
        };
    }
}
