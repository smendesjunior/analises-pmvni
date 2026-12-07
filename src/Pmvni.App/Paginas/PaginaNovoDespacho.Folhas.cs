using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Pmvni.Revisao;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace Pmvni.App;

/// <summary>As folhas da prévia (correções 2026-11-15): o despacho no modelo oficial do kit, uma folha A4 por página, desenhado direto em
/// XAML a partir do <see cref="LayoutDespacho"/> lido do DOCX do kit (faixas e brasão do cabeçalho, tarja lateral, linha vermelha e
/// endereço do rodapé, margens, Verdana e tamanhos de cada parágrafo). O corpo é um <see cref="RichTextBlock"/> só, que transborda de uma
/// folha para a seguinte (<see cref="RichTextBlockOverflow"/>): as quebras de página caem entre linhas, como no Word. Nada passa pelo
/// LibreOffice: a cada mudança, a folha é redesenhada na hora; a paginação final continua conferida nas páginas do PDF (passo 3).
/// Os trechos variáveis (protocolo, requerente, assunto, data, títulos de grupo, exigências e fundamentos, tipo de obra e área) são
/// links sem sublinhado: clicar abre a caixa de edição ali mesmo; o texto volta ao rascunho por <see cref="PreviaEditada"/>.</summary>
public sealed partial class PaginaNovoDespacho
{
    /// <summary>DIP por ponto: a folha na tela em tamanho real (96 DIP por polegada).</summary>
    const double K = 96.0 / 72.0;
    const int MaximoDeFolhas = 40;
    static readonly SolidColorBrush Preto = new(Colors.Black);
    static readonly SolidColorBrush Branco = new(Colors.White);
    static readonly SolidColorBrush Vermelho = new(Windows.UI.Color.FromArgb(255, 0xC4, 0x2B, 0x1C));

    IReadOnlyList<ParagrafoPrevia> previa = [];
    LayoutDespacho? layout;
    readonly Dictionary<byte[], ImageSource> bitmaps = new(ReferenceEqualityComparer.Instance);
    (UIElement Folha, Point Ponto)? ultimoToque;
    bool redesenhoPendente;
    bool vigiando;

    /// <summary>Edição direta na prévia: a chave do trecho (<see cref="TrechoPrevia.Chave"/>) e o texto novo
    /// (ver <see cref="ConteudoDespacho.AplicarEdicao"/>).</summary>
    internal event Action<string, string>? PreviaEditada;

    /// <summary>Edição no editor de texto formatado (<see cref="EditorTextoDespacho"/>): a chave do trecho e o texto com a formatação
    /// (ver <see cref="ConteudoDespacho.AplicarEdicaoRica"/>).</summary>
    internal event Action<string, TextoRico>? PreviaEditadaRica;

    /// <summary>Os realces (marca-texto) do bloco em montagem: cada run realçado e a cor; viram <see cref="TextHighlighter"/> no bloco.</summary>
    readonly List<(Run Run, CorMarcaTexto Cor)> realcesPendentes = [];

    /// <summary>Os realces do último bloco desenhado (início, tamanho, total do bloco, texto): a captura confere as posições.</summary>
    internal List<(int Inicio, int Tamanho, int Total, string Texto)> UltimosRealces { get; } = [];

    /// <summary>"Ajustar com IA" na caixa do texto da exigência: recebe a chave do trecho e o texto atual e devolve o texto melhorado
    /// (a janela liga à IA da revisão; ver <see cref="IaAjusteTexto"/>). null = o botão não aparece.</summary>
    internal Func<string, string, CancellationToken, Task<string>>? AjustarTextoComIa { get; set; }

    /// <summary>"Ajustar com IA" do editor de texto formatado (2026-12-02): chave do trecho, instrução livre e texto em Markdown simples;
    /// devolve a resposta crua (a janela liga ao Luna 6, esforço alto). null = o editor abre sem a faixa da IA.</summary>
    internal Func<string, string, string, CancellationToken, Task<string>>? PedirAIaNoEditor { get; set; }

    /// <summary>O texto de uma exigência (não o fundamento nem o título do grupo): só ele ganha o "Ajustar com IA".</summary>
    static bool EhTextoDeExigencia(string chave) =>
        chave.StartsWith("exigencia:", StringComparison.Ordinal) && !chave.EndsWith(":fundamento", StringComparison.Ordinal);

    /// <summary>Os parágrafos na ordem do DOCX, no modelo <paramref name="modelo"/>: o que falta aparece como "[preencher: …]" em vermelho (só
    /// aqui, nunca no DOCX).</summary>
    internal void MostrarPrevia(IReadOnlyList<ParagrafoPrevia> paragrafos, LayoutDespacho? modelo)
    {
        if (!vigiando)
        {
            // Desenhada com a página escondida, a folha não tem medida: ao aparecer, é redesenhada (para paginar de verdade).
            vigiando = true;
            RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => AgendarRedesenho());
            PainelEdicao.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => AgendarRedesenho());
        }
        if (!ReferenceEquals(modelo, layout)) bitmaps.Clear();
        previa = paragrafos;
        layout = modelo;
        AgendarRedesenho();
    }

    void LimparFolhas()
    {
        previa = [];
        layout = null;
        bitmaps.Clear();
        Folhas.Children.Clear();
    }

    /// <summary>Várias mudanças seguidas (as caixas do passo 2 se atualizam uma a uma) dão um redesenho só, logo depois. Auditoria
    /// 2026-11-28: digitando, a folha é redesenhada no máximo a cada <see cref="IntervaloRedesenhoMs"/> ms (antes, a cada tecla); o primeiro
    /// redesenho depois de uma pausa continua imediato.</summary>
    void AgendarRedesenho()
    {
        if (redesenhoPendente) return;
        redesenhoPendente = true;
        var espera = IntervaloRedesenhoMs - (Environment.TickCount64 - ultimoDesenho);
        if (espera > 0)
        {
            if (relogioRedesenho is null)
            {
                relogioRedesenho = DispatcherQueue.CreateTimer();
                relogioRedesenho.IsRepeating = false;
                relogioRedesenho.Tick += (_, _) => { redesenhoPendente = false; Desenhar(); };
            }
            relogioRedesenho.Interval = TimeSpan.FromMilliseconds(espera);
            relogioRedesenho.Start();
            return;
        }
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => { redesenhoPendente = false; Desenhar(); }))
            redesenhoPendente = false;
    }

    const long IntervaloRedesenhoMs = 200;
    Microsoft.UI.Dispatching.DispatcherQueueTimer? relogioRedesenho;
    /// <summary>Quando a folha foi desenhada pela última vez (<see cref="Environment.TickCount64"/>; 0 = nunca).</summary>
    long ultimoDesenho;

    void Desenhar()
    {
        // Escondida, a folha não tem medida (não daria para paginar): fica para quando a página aparecer.
        if (Visibility != Visibility.Visible || PainelEdicao.Visibility != Visibility.Visible) return;
        // 2026-12-07: as folhas são refeitas a cada edição; enquanto só a primeira existe, a rolagem encolhia e voltava ao início do
        // despacho (editar ou ocultar um item da página 2 levava a tela à página 1). A posição é guardada e volta depois do redesenho.
        var (x, y) = (RolagemPrevia.HorizontalOffset, RolagemPrevia.VerticalOffset);
        try { DesenharFolhas(); }
        finally
        {
            if (y > 0 || x > 0)
            {
                RolagemPrevia.UpdateLayout();
                RolagemPrevia.ChangeView(x, y, null, disableAnimation: true);
            }
        }
    }

    void DesenharFolhas()
    {
        ultimoDesenho = Environment.TickCount64;
        Folhas.Children.Clear();
        UltimosRealces.Clear();
        if (layout is not { } l || previa.Count == 0) return;
        var largura = l.LarguraUtilPt * K;
        var altura = l.AlturaUtilPt * K;
        // O fecho (da data à matrícula) não se separa entre folhas, como no DOCX ("manter com o próximo"): é um bloco à parte, posto
        // inteiro no que sobra da última folha do texto ou, se não couber, numa folha nova (FechoDaPrevia).
        var iData = previa.ToList().FindIndex(p => p.Estilo == EstiloPrevia.Data);
        var texto = iData > 0 ? previa.Take(iData).ToList() : previa;
        var fecho = iData > 0 ? previa.Skip(iData).ToList() : [];

        var corpo = Bloco(l, largura, texto);
        var folha = Folha(l, Moldura(corpo, largura, altura), 1);
        Folhas.Children.Add(folha);
        Folhas.UpdateLayout();
        // Cada folha recebe o que não coube na anterior (o RichTextBlock só sabe o que transborda depois de medido).
        FrameworkElement ultimo = corpo;
        while (Folhas.Children.Count < MaximoDeFolhas && Transborda(ultimo))
        {
            var resto = new RichTextBlockOverflow { Width = largura, VerticalAlignment = VerticalAlignment.Top };
            if (ultimo is RichTextBlock r) r.OverflowContentTarget = resto;
            else ((RichTextBlockOverflow)ultimo).OverflowContentTarget = resto;
            folha = Folha(l, Moldura(resto, largura, altura), Folhas.Children.Count + 1);
            Folhas.Children.Add(folha);
            Folhas.UpdateLayout();
            ultimo = resto;
        }
        if (fecho.Count == 0) return;

        var assinatura = Bloco(l, largura, fecho);
        // 2026-12-06 (a data "colada" no parágrafo anterior): o bloco do fecho começava no fim exato das linhas do texto, e nem o espaço
        // depois do último parágrafo nem o antes da data apareciam (o RichTextBlock não desenha a margem de cima do 1º parágrafo nem a de
        // baixo do último). Agora o espaço entra à parte, como o Word faz (o maior dos dois), e a margem de cima da data fica zerada aqui.
        if (assinatura.Blocks.FirstOrDefault() is Paragraph primeiraDoFecho)
            primeiraDoFecho.Margin = new Thickness(primeiraDoFecho.Margin.Left, 0, primeiraDoFecho.Margin.Right, primeiraDoFecho.Margin.Bottom);
        var espaco = FechoDaPrevia.Espaco(texto.Count > 0 ? l.Formato(texto[^1].Modelo).DepoisPt : 0, PreenchimentoDocx.EspacoAntesDaDataPt) * K;
        assinatura.Measure(new Size(largura, double.PositiveInfinity));
        // A moldura tem a altura do corpo e o texto fica no alto dela: a altura do elemento é a que o texto ocupa nesta folha.
        if (FechoDaPrevia.NaUltimaFolha(ultimo.ActualHeight + espaco, assinatura.DesiredSize.Height, altura) is { } deslocamento)
        {
            Canvas.SetLeft(assinatura, l.MargemEsquerdaPt * K);
            Canvas.SetTop(assinatura, l.TopoDoCorpoPt * K + deslocamento);
            var tela = (Canvas)((Border)folha).Child;
            // Antes das imagens da frente (faixas, tarja), como o corpo.
            tela.Children.Insert(tela.Children.IndexOf((UIElement)ultimo.Parent) + 1, assinatura);
        }
        else if (Folhas.Children.Count < MaximoDeFolhas)
            Folhas.Children.Add(Folha(l, Moldura(assinatura, largura, altura), Folhas.Children.Count + 1));
    }

    /// <summary>Um bloco de texto da largura do corpo, com os parágrafos na formatação do modelo; a altura é a do conteúdo.</summary>
    RichTextBlock Bloco(LayoutDespacho l, double largura, IEnumerable<ParagrafoPrevia> paragrafos)
    {
        var b = new RichTextBlock
        {
            FontFamily = new FontFamily(l.Fonte), FontSize = l.TamanhoPt * K, Foreground = Preto, TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = false, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Width = largura,
            TextLineBounds = TextLineBounds.Full, VerticalAlignment = VerticalAlignment.Top,
        };
        realcesPendentes.Clear();
        string? anterior = null;
        foreach (var p in paragrafos)
        {
            b.Blocks.Add(Paragrafo(p, l, p.Grupo != anterior));
            anterior = p.Grupo;
        }
        var indices = IndicesDosRuns(b);
        // Marca-texto na folha: um realce por cor, nos trechos de cada run (posições contadas no conteúdo do bloco).
        foreach (var grupo in realcesPendentes.GroupBy(x => x.Cor))
        {
            var h = new TextHighlighter { Background = new SolidColorBrush(EditorTextoDespacho.Cor(grupo.Key)), Foreground = Preto };
            var total = indices.Total;
            foreach (var (run, _) in grupo)
            {
                if (!indices.Inicio.TryGetValue(run, out var inicio)) continue;
                UltimosRealces.Add((inicio, run.Text.Length, total, run.Text));
                if (run.Text.Length > 0 && inicio + run.Text.Length <= total)
                    h.Ranges.Add(new TextRange { StartIndex = inicio, Length = run.Text.Length });
            }
            if (h.Ranges.Count > 0) b.TextHighlighters.Add(h);
        }
        realcesPendentes.Clear();
        return b;
    }

    /// <summary>A posição de cada run no texto do bloco, como o <see cref="TextHighlighter"/> conta: só os caracteres dos runs (e um por
    /// <see cref="LineBreak"/>); a passagem de um parágrafo para o outro não conta (conferido na captura). O <see cref="TextPointer.Offset"/>
    /// conta também as bordas dos elementos e não serve.</summary>
    static (Dictionary<Run, int> Inicio, int Total) IndicesDosRuns(RichTextBlock b)
    {
        var mapa = new Dictionary<Run, int>(ReferenceEqualityComparer.Instance);
        var n = 0;
        void Visitar(IEnumerable<Inline> inlines)
        {
            foreach (var i in inlines)
                switch (i)
                {
                    case Run r: mapa[r] = n; n += r.Text.Length; break;
                    case LineBreak: n += 1; break;
                    case Span s: Visitar(s.Inlines); break;
                }
        }
        foreach (var bloco in b.Blocks.OfType<Paragraph>()) Visitar(bloco.Inlines);
        return (mapa, n);
    }

    /// <summary>A área do corpo numa folha: o texto dentro dela ocupa só a altura das linhas que couberam (o resto transborda).</summary>
    static Grid Moldura(FrameworkElement texto, double largura, double altura)
    {
        var g = new Grid { Width = largura, Height = altura };
        g.Children.Add(texto);
        return g;
    }

    static bool Transborda(FrameworkElement e) => e switch
    {
        RichTextBlock r => r.HasOverflowContent,
        RichTextBlockOverflow o => o.HasOverflowContent,
        _ => false,
    };

    // ---------- a folha ----------

    /// <summary>Uma folha A4: imagens de trás, linha e endereço do rodapé, o corpo nas margens e as imagens da frente (faixas, brasão, tarja).</summary>
    FrameworkElement Folha(LayoutDespacho l, FrameworkElement corpo, int numero)
    {
        var c = new Canvas { Width = l.LarguraPt * K, Height = l.AlturaPt * K, Background = Branco, RequestedTheme = ElementTheme.Light };
        foreach (var i in l.Imagens.Where(i => i.AtrasDoTexto)) c.Children.Add(Imagem(i));
        // 1.0.0 (correção do endereço do site cortado): a última linha do rodapé do modelo ("CEP … CNPJ … - www.vendanova.es.gov.br", Verdana
        // 10) é mais larga que a área do rodapé; o Word a quebra em duas linhas e sobe o rodapé (que fica preso à distância de baixo), mas a
        // prévia desenhava cada parágrafo numa linha só, de largura fixa, e cortava o site. Agora cada parágrafo quebra como no Word e o rodapé
        // é empilhado de baixo para cima com as alturas medidas; a linha vermelha sobe junto. Nenhum texto é escondido nem reduzido.
        var blocosRodape = new List<(TextBlock Texto, double Altura)>();
        foreach (var r in l.Rodape)
        {
            var largura = Math.Max(1, (l.LarguraUtilPt - r.RecuoEsquerdoPt - r.RecuoDireitoPt) * K);
            var t = new TextBlock
            {
                FontFamily = new FontFamily(l.Fonte), Foreground = Preto, TextAlignment = Alinhamento(r.Alinhamento), TextWrapping = TextWrapping.Wrap,
                Width = largura, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                LineHeight = Math.Max(1, r.AlturaPt * K), IsHitTestVisible = false,
            };
            foreach (var trecho in r.Trechos)
                t.Inlines.Add(new Run { Text = trecho.Texto, FontSize = trecho.TamanhoPt * K, FontWeight = trecho.Negrito ? FontWeights.Bold : FontWeights.Normal });
            t.Measure(new Size(largura, double.PositiveInfinity));
            var linhasDoParagrafo = r.Trechos.Count == 0 ? 1 : Math.Max(1, (int)Math.Round(t.DesiredSize.Height / Math.Max(1, r.AlturaPt * K)));
            blocosRodape.Add((t, linhasDoParagrafo * r.AlturaPt));
            Canvas.SetLeft(t, (l.MargemEsquerdaPt + r.RecuoEsquerdoPt) * K);
        }
        var (topos, subida) = RodapeDespacho.Posicionar(l.Rodape, blocosRodape.Select(b => b.Altura).ToList());
        for (var i = 0; i < blocosRodape.Count; i++)
        {
            Canvas.SetTop(blocosRodape[i].Texto, topos[i] * K);
            c.Children.Add(blocosRodape[i].Texto);
        }
        foreach (var linha in l.Linhas)
            c.Children.Add(new Line
            {
                X1 = linha.X1Pt * K, Y1 = (linha.Y1Pt - subida) * K, X2 = linha.X2Pt * K, Y2 = (linha.Y2Pt - subida) * K, StrokeThickness = linha.EspessuraPt * K,
                Stroke = new SolidColorBrush(Cor(linha.Cor)), IsHitTestVisible = false,
            });
        Canvas.SetLeft(corpo, l.MargemEsquerdaPt * K);
        // O corpo começa abaixo da faixa do cabeçalho em toda folha (no modelo do kit a margem de cima é menor que a faixa).
        Canvas.SetTop(corpo, l.TopoDoCorpoPt * K);
        c.Children.Add(corpo);
        foreach (var i in l.Imagens.Where(i => !i.AtrasDoTexto)) c.Children.Add(Imagem(i));
        // O ponto do clique: a caixa de edição abre ali (o link do trecho não é um elemento com posição própria).
        c.AddHandler(PointerPressedEvent, new PointerEventHandler((_, e) => ultimoToque = (c, e.GetCurrentPoint(c).Position)), true);
        var folha = new Border
        {
            Child = c, HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(0), CornerRadius = new CornerRadius(0),
            Style = (Style)Application.Current.Resources["PmvniCartaoStyle"],
        };
        AutomationProperties.SetName(folha, "Página " + numero.ToString(CultureInfo.InvariantCulture) + " da prévia");
        return folha;
    }

    /// <summary>Uma imagem do cabeçalho com o recorte do modelo (a tarja é um pedaço da imagem da página inteira).</summary>
    FrameworkElement Imagem(ImagemPagina i)
    {
        var w = Math.Max(1, i.LarguraPt * K);
        var h = Math.Max(1, i.AlturaPt * K);
        var fw = Math.Max(0.01, 1 - i.CorteEsquerdo - i.CorteDireito);
        var fh = Math.Max(0.01, 1 - i.CorteTopo - i.CorteBaixo);
        var cheia = new Image { Source = Bitmap(i.Bytes), Width = w / fw, Height = h / fh, Stretch = Stretch.Fill };
        Canvas.SetLeft(cheia, -i.CorteEsquerdo * w / fw);
        Canvas.SetTop(cheia, -i.CorteTopo * h / fh);
        var moldura = new Canvas { Width = w, Height = h, Clip = new RectangleGeometry { Rect = new Rect(0, 0, w, h) }, IsHitTestVisible = false };
        moldura.Children.Add(cheia);
        Canvas.SetLeft(moldura, i.XPt * K);
        Canvas.SetTop(moldura, i.YPt * K);
        return moldura;
    }

    ImageSource Bitmap(byte[] bytes)
    {
        if (bitmaps.TryGetValue(bytes, out var b)) return b;
        b = bytes.AsSpan().StartsWith("<svg"u8) ? new SvgImageSource() : new BitmapImage();
        bitmaps[bytes] = b;
        _ = CarregarAsync(b, bytes);
        return b;
    }

    static async Task CarregarAsync(ImageSource b, byte[] bytes)
    {
        try
        {
            using var s = new InMemoryRandomAccessStream();
            await s.WriteAsync(bytes.AsBuffer());
            s.Seek(0);
            if (b is SvgImageSource svg) await svg.SetSourceAsync(s);
            else await ((BitmapImage)b).SetSourceAsync(s);
        }
        catch (Exception e) when (e is COMException or ArgumentException or IOException) { /* sem a imagem, a folha segue sem ela */ }
    }

    static Windows.UI.Color Cor(string hex) =>
        hex.Length == 7 && int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)
            ? Windows.UI.Color.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v)
            : Colors.Black;

    static TextAlignment Alinhamento(string jc) => jc switch
    {
        "both" or "distribute" => TextAlignment.Justify,
        "center" => TextAlignment.Center,
        "right" or "end" => TextAlignment.Right,
        _ => TextAlignment.Left,
    };

    // ---------- o corpo ----------

    /// <summary>Um parágrafo com a formatação do parágrafo do modelo de onde ele vem (espaço antes e depois, entrelinha, alinhamento,
    /// tamanho, negrito e sublinhado); os trechos editáveis viram links.</summary>
    Paragraph Paragrafo(ParagrafoPrevia p, LayoutDespacho l, bool primeiroDoGrupo = true)
    {
        var f = l.Formato(p.Modelo);
        if (p.Estilo == EstiloPrevia.Data) f = f with { AntesPt = PreenchimentoDocx.EspacoAntesDaDataPt };
        var par = new Paragraph
        {
            FontSize = f.TamanhoPt * K, TextAlignment = Alinhamento(f.Alinhamento),
            Margin = new Thickness(f.RecuoEsquerdoPt * K, f.AntesPt * K, 0, f.DepoisPt * K),
            LineHeight = f.TamanhoPt * LayoutDespacho.LinhaSimples * f.Entrelinha * K, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        var trechos = p.TrechosOuTexto;
        if (p.Estilo == EstiloPrevia.Vazio || trechos.All(t => t.Texto.Length == 0))
        {
            par.Inlines.Add(new Run { Text = " " });
            return par;
        }
        foreach (var t in trechos.Where(t => t.Texto.Length > 0))
        {
            var run = new Run
            {
                Text = t.Texto, FontWeight = f.Negrito || t.Negrito || t.Faltando is not null ? FontWeights.Bold : FontWeights.Normal,
                Foreground = t.Faltando is null ? Preto : Vermelho,
            };
            if (f.Sublinhado) run.TextDecorations = Windows.UI.Text.TextDecorations.Underline;
            // Texto formatado no editor: os runs com a formatação; o alinhamento do primeiro parágrafo vale para o parágrafo da folha.
            var inlines = t.Rico is { } rico ? InlinesFormatados(rico, t, f, par) : [run];
            // Fora do despacho (2026-12-06): o grupo continua na folha, em cinza, para voltar com um clique; no DOCX ele não sai.
            if (p.Oculto)
                foreach (var r in inlines.OfType<Run>()) r.Foreground = Cinza;
            // Um grupo (cabeçalho, exigência, título de grupo, parágrafo): todo o texto dele abre a janela do grupo, com o foco no trecho.
            if (p.Grupo is { } grupo)
            {
                var abrir = new Hyperlink { UnderlineStyle = UnderlineStyle.None, Foreground = p.Oculto ? Cinza : run.Foreground };
                foreach (var i in inlines) abrir.Inlines.Add(i);
                var nome = GrupoNaDica(grupo);
                AutomationProperties.SetName(abrir, "Abrir " + nome);
                Dicas.Aplicar(abrir, "Abrir " + nome, p.Oculto ? "Fora do despacho. Clique para abrir a janela do grupo e trazê-lo de volta."
                    : "Clique para abrir a janela do grupo: editar o texto e escolher se ele aparece no despacho.");
                var chaveDoTrecho = t.Chave;
                abrir.Click += (_, _) => AbrirGrupo(grupo, chaveDoTrecho);
                par.Inlines.Add(abrir);
                continue;
            }
            if (t.Chave is null) { foreach (var i in inlines) par.Inlines.Add(i); continue; }
            var link = new Hyperlink { UnderlineStyle = UnderlineStyle.None, Foreground = run.Foreground };
            foreach (var i in inlines) link.Inlines.Add(i);
            AutomationProperties.SetName(link, "Editar " + GruposDespacho.NomeDoCampo(t.Chave).ToLower(CultureInfo.GetCultureInfo("pt-BR")));
            Dicas.Aplicar(link, "Editar " + GruposDespacho.NomeDoCampo(t.Chave).ToLower(CultureInfo.GetCultureInfo("pt-BR")),
                "Clique para mudar este trecho do despacho.");
            var trecho = t;
            var formato = f;
            link.Click += (_, _) => Editar(trecho, formato);
            par.Inlines.Add(link);
        }
        // A nota vai só no primeiro parágrafo do grupo (o cabeçalho tem quatro).
        if (p.Oculto && primeiroDoGrupo && par.Inlines.Count > 0)
            par.Inlines.Add(new Run { Text = "  (fora do despacho)", Foreground = Cinza, FontStyle = Windows.UI.Text.FontStyle.Italic, FontSize = Math.Max(8, f.TamanhoPt - 2) * K });
        return par;
    }

    static readonly SolidColorBrush Cinza = new(Windows.UI.Color.FromArgb(255, 0x8A, 0x8A, 0x8A));

    /// <summary>O nome do grupo na dica e no Narrador ("o cabeçalho", "a exigência"…).</summary>
    static string GrupoNaDica(string grupo) => grupo switch
    {
        GruposDespacho.Cabecalho => "o cabeçalho",
        GruposDespacho.Destinatario => "o destinatário",
        _ when GruposDespacho.IdDaExigencia(grupo) is not null => "a exigência",
        _ when GruposDespacho.TituloDoGrupo(grupo) is not null => "o grupo de exigências",
        _ => "o parágrafo",
    };

    /// <summary>Os inlines de um trecho formatado: negrito, itálico, sublinhado, tachado, tamanho e marca-texto em cada run; os parágrafos
    /// do editor viram quebras de linha (com "•" ou "1." nas listas). Os espaços que separam o trecho do texto fixo vizinho continuam.</summary>
    List<Inline> InlinesFormatados(TextoRico rico, TrechoPrevia t, FormatoParagrafo f, Paragraph par)
    {
        var lista = new List<Inline>();
        if (t.Texto.Length > 0 && char.IsWhiteSpace(t.Texto[0])) lista.Add(new Run { Text = " " });
        var marcadores = rico.Marcadores();
        for (var i = 0; i < rico.Paragrafos.Count; i++)
        {
            var p = rico.Paragrafos[i];
            if (i == 0 && p.Alinhamento != AlinhamentoRico.Padrao) par.TextAlignment = Alinhamento(TextoRicoDocx.Jc(p.Alinhamento));
            // Os parágrafos do editor viram quebras de linha no próprio texto (um LineBreak não pode ficar dentro do link do trecho).
            var quebra = i > 0 ? "\n" : "";
            if (quebra.Length > 0 || marcadores[i].Length > 0) lista.Add(new Run { Text = quebra + (marcadores[i].Length > 0 ? marcadores[i] + "  " : ""), Foreground = Preto });
            // A tabela na folha: uma linha de texto por linha da tabela, as células separadas por "│" (a grade de verdade sai no PDF).
            var trechosDaFolha = p.Tabela is { } tabela
                ? tabela.SelectMany((l, k) => (k > 0 ? [new TrechoRico("\n")] : Enumerable.Empty<TrechoRico>())
                    .Concat(l.SelectMany((c, j) => (j > 0 ? [new TrechoRico("  │  ")] : Enumerable.Empty<TrechoRico>()).Concat(c))))
                : p.Trechos;
            foreach (var x in trechosDaFolha)
            {
                var r = new Run
                {
                    Text = x.Texto, Foreground = Preto,
                    FontWeight = f.Negrito || t.Negrito || x.Negrito ? FontWeights.Bold : FontWeights.Normal,
                    FontStyle = x.Italico ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal,
                };
                if (x.TamanhoPt is { } pt) r.FontSize = pt * K;
                var deco = Windows.UI.Text.TextDecorations.None;
                if (x.Sublinhado || f.Sublinhado) deco |= Windows.UI.Text.TextDecorations.Underline;
                if (x.Tachado) deco |= Windows.UI.Text.TextDecorations.Strikethrough;
                r.TextDecorations = deco;
                if (x.Marca != CorMarcaTexto.Nenhuma) realcesPendentes.Add((r, x.Marca));
                lista.Add(r);
            }
        }
        if (t.Texto.Length > 0 && char.IsWhiteSpace(t.Texto[^1])) lista.Add(new Run { Text = " " });
        return lista;
    }

    /// <summary>A caixa de edição do trecho, aberta no ponto do clique: Enter grava, Esc desiste; o tipo de obra abre as três caixas.
    /// O texto do despacho (exigência, corpo, campos do formulário) abre o editor de texto formatado (<see cref="EditarFormatado"/>).</summary>
    void Editar(TrechoPrevia t, FormatoParagrafo f)
    {
        if (t.Chave is not { } chave) return;
        if (ConteudoDespacho.AceitaFormatacao(chave)) { EditarFormatado(t, f); return; }
        var valor = t.Valor ?? "";
        // O cartão do Flyout tem largura máxima própria (456) e rolagem interna: conteúdo e cartão recebem medidas que combinam e cabem
        // na janela (antes, um conteúdo de 640 saía cortado à direita, com a rolagem horizontal aparecendo embaixo).
        var janela = XamlRoot?.Size ?? default;
        var m = CaixaEdicaoPrevia.Medir(janela.Width, janela.Height);
        var painel = new StackPanel { Spacing = 8, Width = m.LarguraConteudo };
        var cartao = new Style(typeof(FlyoutPresenter));
        if (Application.Current.Resources.TryGetValue("DefaultFlyoutPresenterStyle", out var padrao) && padrao is Style estiloPadrao) cartao.BasedOn = estiloPadrao;
        cartao.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, m.LarguraCartao));
        cartao.Setters.Add(new Setter(ScrollViewer.HorizontalScrollModeProperty, ScrollMode.Disabled));
        cartao.Setters.Add(new Setter(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled));
        // Dentro da janela: o cartão não vira janela própria, e o WinUI o encosta na borda quando o clique é perto dela.
        var fly = new Flyout { Content = painel, Placement = FlyoutPlacementMode.Bottom, FlyoutPresenterStyle = cartao, ShouldConstrainToRootBounds = true };
        if (chave == ConteudoDespacho.ChaveIntervencao)
        {
            painel.Children.Add(new TextBlock { Text = GruposDespacho.NomeDoCampo(chave), Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"] });
            var marcadas = valor.Replace(" e ", ",", StringComparison.Ordinal).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var caixas = ConteudoDespacho.NomesDasIntervencoes
                .Select(n => new CheckBox { Content = n, IsChecked = marcadas.Contains(n, StringComparer.OrdinalIgnoreCase) }).ToList();
            foreach (var c in caixas) painel.Children.Add(c);
            // Opção manual (2026-11-17, pedido do usuário): outro tipo de obra, digitado.
            var outro = new TextBox
            {
                Header = "Outro (digitar)", PlaceholderText = "Ex.: regularização de obra",
                Text = string.Join(", ", marcadas.Where(n => !ConteudoDespacho.NomesDasIntervencoes.Contains(n, StringComparer.OrdinalIgnoreCase))),
            };
            AutomationProperties.SetName(outro, "Outro tipo de obra");
            outro.KeyDown += (_, e) => { if ( e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; fly.Hide(); } };
            painel.Children.Add(outro);
            fly.Closed += (_, _) =>
            {
                var novo = string.Join(", ", caixas.Where(c => c.IsChecked == true).Select(c => (string)c.Content)
                    .Concat(string.IsNullOrWhiteSpace(outro.Text) ? [] : [outro.Text.Trim().Replace(" e ", ", ", StringComparison.Ordinal)]));
                if (!string.Equals(novo, valor, StringComparison.Ordinal)) PreviaEditada?.Invoke(chave, novo);
            };
        }
        else
        {
            // Altura conforme o texto: uma linha para um trecho curto, crescendo com as quebras até o máximo (daí em diante, rolagem vertical).
            var caixa = new TextBox
            {
                Header = GruposDespacho.NomeDoCampo(chave), Text = valor, TextWrapping = TextWrapping.Wrap, AcceptsReturn = chave == "formulario:Texto",
                MinHeight = m.AlturaMinima, MaxHeight = m.AlturaMaxima, HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            ScrollViewer.SetVerticalScrollBarVisibility(caixa, ScrollBarVisibility.Auto);
            ScrollViewer.SetHorizontalScrollBarVisibility(caixa, ScrollBarVisibility.Disabled);
            AutomationProperties.SetName(caixa, GruposDespacho.NomeDoCampo(chave));
            painel.Children.Add(caixa);
            painel.Children.Add(new TextBlock { Text = caixa.AcceptsReturn ? "Clique fora para aplicar. Esc para descartar." : "Enter para aplicar. Esc para descartar.", Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"] });
            var desistiu = false;
            caixa.KeyDown += (_, e) =>
            {
                if (!caixa.AcceptsReturn && e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; fly.Hide(); }
            };
            // Esc desiste de qualquer ponto do cartão (também com o foco no botão da IA), não só da caixa.
            painel.AddHandler(KeyDownEvent, new KeyEventHandler((_, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Escape) desistiu = true;
            }), true);
            Action? cancelarIa = null;
            if (AjustarTextoComIa is { } ajustar && EhTextoDeExigencia(chave))
                cancelarIa = AdicionarAjusteComIa(painel, caixa, chave, ajustar, () => caixa.Text, novo =>
                {
                    // Pela seleção (e não por Text): a troca entra no Desfazer da caixa, e o Ctrl+Z volta o texto anterior.
                    caixa.Focus(FocusState.Programmatic);
                    caixa.SelectAll();
                    caixa.SelectedText = novo;
                    caixa.Select(0, caixa.Text.Length);
                }, sim => caixa.IsReadOnly = sim);
            fly.Opened += (_, _) => { caixa.Focus(FocusState.Programmatic); caixa.SelectAll(); };
            fly.Closed += (_, _) =>
            {
                cancelarIa?.Invoke(); // fechou com a IA ainda trabalhando: encerra o programa; a resposta não entra mais

                if (!desistiu && caixa.Text != valor) PreviaEditada?.Invoke(chave, caixa.Text);
            };
        }
        if (ultimoToque is { } toque) fly.ShowAt(toque.Folha, new FlyoutShowOptions { Position = toque.Ponto });
        else fly.ShowAt(Folhas);
        ultimoToque = null;
    }

    /// <summary>O editor de texto formatado (2026-12-02) no cartão aberto no ponto do clique: barra de formatação, a caixa com o texto
    /// e a formatação atuais e, na exigência, o "Ajustar com IA". Clicar fora ou Ctrl+Enter aplica; Esc descarta. Correção do erro de
    /// edição: a caixa antiga abria com o texto inteiro selecionado, e a primeira tecla apagava o trecho; agora o cursor vai para o fim.</summary>
    void EditarFormatado(TrechoPrevia t, FormatoParagrafo f)
    {
        var chave = t.Chave!;
        var janela = XamlRoot?.Size ?? default;
        var m = CaixaEdicaoPrevia.MedirEditor(janela.Width, janela.Height);
        var cartao = new Style(typeof(FlyoutPresenter));
        if (Application.Current.Resources.TryGetValue("DefaultFlyoutPresenterStyle", out var padrao) && padrao is Style estiloPadrao) cartao.BasedOn = estiloPadrao;
        var maximo = CaixaEdicaoPrevia.MaximoEditor(janela.Width, janela.Height);
        // O cartão acompanha a alça do editor (largura até a da janela, altura até a da janela).
        cartao.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, maximo.Largura + CaixaEdicaoPrevia.MolduraCartao));
        cartao.Setters.Add(new Setter(FrameworkElement.MaxHeightProperty, double.IsFinite(janela.Height) && janela.Height > 0 ? janela.Height - 2 * CaixaEdicaoPrevia.FolgaJanela : 2000));
        cartao.Setters.Add(new Setter(ScrollViewer.HorizontalScrollModeProperty, ScrollMode.Disabled));
        cartao.Setters.Add(new Setter(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled));
        Func<string, string, CancellationToken, Task<string>>? ia = PedirAIaNoEditor is { } pedir ? (instrucao, md, ct) => pedir(chave, instrucao, md, ct) : null;
        var editor = new EditorTextoDespacho(GruposDespacho.NomeDoCampo(chave), layout?.Fonte ?? "Verdana", f.TamanhoPt, m.LarguraConteudo, (m.AlturaMinima, m.AlturaMaxima), maximo, ia)
        {
            AlinhamentoBase = TextoRicoDocx.Jc(AlinhamentoRico.Justificado) == f.Alinhamento || f.Alinhamento == "distribute" ? AlinhamentoRico.Justificado
                : f.Alinhamento == "center" ? AlinhamentoRico.Centro : f.Alinhamento is "right" or "end" ? AlinhamentoRico.Direita : AlinhamentoRico.Esquerda,
        };
        var valor = t.Valor ?? "";
        var original = t.Rico ?? TextoRico.DeTexto(valor);
        var fly = new Flyout { Content = editor.Painel, Placement = FlyoutPlacementMode.Bottom, FlyoutPresenterStyle = cartao, ShouldConstrainToRootBounds = true };
        // Só o ✓ (ou Ctrl+Enter) põe o texto no despacho; ✗ ou Esc descartam. Clicar fora com o texto mudado não fecha: o rodapé avisa.
        var confirmado = false;
        var descartado = false;
        var carregado = false;
        editor.Painel.AddHandler(KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Escape) descartado = true;
        }), true);
        editor.Confirmar += () => { confirmado = true; fly.Hide(); };
        editor.Descartar += () => { descartado = true; fly.Hide(); };
        fly.Opened += (_, _) =>
        {
            if (carregado) return;
            carregado = true;
            editor.Carregar(original);
            editor.Caixa.Focus(FocusState.Programmatic);
        };
        fly.Closing += (_, e) =>
        {
            if (confirmado || descartado || !carregado) return;
            var atual = editor.Ler();
            if (atual.ToString() == original.ToString()) return;
            e.Cancel = true;
            editor.AvisarPendente();
        };
        fly.Closed += (_, _) =>
        {
            editor.CancelarIa(); // fechou com a IA ainda trabalhando: encerra o programa; a resposta não entra mais
            if (!confirmado) return;
            var novo = editor.Ler();
            if (novo.ToString() != original.ToString() || novo.TextoPlano != original.TextoPlano) PreviaEditadaRica?.Invoke(chave, novo);
        };
        editorAberto = editor;
        fly.Closed += (_, _) => { if (ReferenceEquals(editorAberto, editor)) editorAberto = null; };
        if (ultimoToque is { } toque) fly.ShowAt(toque.Folha, new FlyoutShowOptions { Position = toque.Ponto });
        else fly.ShowAt(Folhas);
        ultimoToque = null;
    }

    /// <summary>O editor aberto agora (captura do roteiro); null = nenhum.</summary>
    internal EditorTextoDespacho? editorAberto;

    /// <summary>Captura (--captura): abre o editor no primeiro trecho de texto formatável da folha, como se o usuário clicasse nele (num
    /// grupo, a janela do grupo com o editor completo).</summary>
    internal bool AbrirEditorParaCaptura()
    {
        foreach (var p in previa)
            foreach (var t in p.TrechosOuTexto)
                if (t.Chave is { } c && ConteudoDespacho.AceitaFormatacao(c) && layout is { } l)
                {
                    ultimoToque = null; // abre preso à prévia, como no clique sem ponto
                    if (p.Grupo is { } g) AbrirGrupo(g, c);
                    else EditarFormatado(t, l.Formato(p.Modelo));
                    return true;
                }
        return false;
    }

    /// <summary>O "Ajustar com IA" logo abaixo da caixa: manda o texto à IA e põe a resposta na caixa, selecionada (Enter grava;
    /// Ctrl+Z ou Esc desfaz). Enquanto espera: anel, "Ajustando…" e o botão vira "Cancelar". O erro aparece ali mesmo, em português.
    /// Devolve o que cancela a espera (ao fechar o cartão).</summary>
    Action AdicionarAjusteComIa(StackPanel painel, FrameworkElement caixa, string chave, Func<string, string, CancellationToken, Task<string>> ajustar,
        Func<string> ler, Action<string> escrever, Action<bool> somenteLeitura)
    {
        const string Rotulo = "Ajustar com IA", Dica = "A IA deixa o texto mais claro e formal, com o mesmo sentido e sem fatos novos. " +
            "A resposta fica selecionada. Enter aplica, Ctrl+Z desfaz e Esc descarta a edição.";
        var rotulo = new TextBlock { Text = Rotulo };
        var icone = new FontIcon { Glyph = Glifos.Ia, FontSize = 16 };
        AutomationProperties.SetAccessibilityView(icone, AccessibilityView.Raw);
        var botao = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { icone, rotulo } },
        };
        AutomationProperties.SetName(botao, Rotulo);
        Dicas.Aplicar(botao, Rotulo, Dica);
        var anel = new ProgressRing { IsActive = false, Width = 16, Height = 16, Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(anel, "Ajustando a exigência com IA");
        var estado = new TextBlock
        {
            Text = "Ajustando…", VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed,
            Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"],
        };
        var linha = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { botao, anel, estado } };
        var erro = new TextBlock { Visibility = Visibility.Collapsed, Style = (Style)Application.Current.Resources["PmvniTextoErroStyle"] };
        AutomationProperties.SetLiveSetting(estado, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(erro, AutomationLiveSetting.Polite);
        var depois = painel.Children.IndexOf(caixa) + 1;
        painel.Children.Insert(depois, linha);
        painel.Children.Insert(depois + 1, erro);

        CancellationTokenSource? espera = null;
        void Esperando(bool sim)
        {
            anel.IsActive = sim;
            anel.Visibility = estado.Visibility = sim ? Visibility.Visible : Visibility.Collapsed;
            rotulo.Text = sim ? "Cancelar" : Rotulo;
            AutomationProperties.SetName(botao, sim ? "Cancelar o ajuste com IA" : Rotulo);
            icone.Glyph = sim ? Glifos.Fechar : Glifos.Ia;
            Dicas.Aplicar(botao, rotulo.Text, sim ? "Interrompe o ajuste com IA." : Dica);
            somenteLeitura(sim); // a resposta substitui o texto: nada de editar no meio da espera
        }
        botao.Click += async (_, _) =>
        {
            if (espera is { } atual) { atual.Cancel(); return; }
            var texto = ler();
            if (texto.Trim().Length == 0)
            {
                erro.Text = "Escreva o texto da exigência antes de pedir o ajuste.";
                erro.Visibility = Visibility.Visible;
                return;
            }
            erro.Visibility = Visibility.Collapsed;
            using var cts = new CancellationTokenSource();
            espera = cts;
            Esperando(true);
            try
            {
                var novo = IaAjusteTexto.Ler(await ajustar(chave, texto, cts.Token));
                cts.Token.ThrowIfCancellationRequested();
                if (novo is null)
                {
                    erro.Text = "A IA não devolveu texto; nada mudou.";
                    erro.Visibility = Visibility.Visible;
                    return;
                }
                Esperando(false);
                escrever(novo);
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                // As falhas do programa da IA já vêm em português (IaDespacho); as demais passam pela tradução (e vão para o registro).
                var motivo = MensagensDeErro.ParaUsuario(e);
                erro.Text = (e is InvalidOperationException ? motivo : "A chamada à IA falhou: " + motivo) + (motivo.EndsWith('.') ? "" : ".");
                erro.Visibility = Visibility.Visible;
            }
            finally
            {
                espera = null;
                Esperando(false);
            }
        };
        return () =>
        {
            try { espera?.Cancel(); } catch (ObjectDisposedException) { }
        };
    }
}
