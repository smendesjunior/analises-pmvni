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
/// links sem sublinhado: clicar abre a caixa de edição ali mesmo; o texto volta ao rascunho por <see cref="GrupoEditado"/>.</summary>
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
    bool redesenhoPendente;
    bool vigiando;

    /// <summary>Os realces (marca-texto) do bloco em montagem: cada run realçado e a cor; viram <see cref="TextHighlighter"/> no bloco.</summary>
    readonly List<(Run Run, CorMarcaTexto Cor)> realcesPendentes = [];

    /// <summary>Os realces do último bloco desenhado (início, tamanho, total do bloco, texto): a captura confere as posições.</summary>
    internal List<(int Inicio, int Tamanho, int Total, string Texto)> UltimosRealces { get; } = [];

    /// <summary>"Ajustar com IA" do editor de texto formatado (2026-12-02): chave do trecho, instrução livre e texto em Markdown simples;
    /// devolve a resposta crua (a janela liga ao Luna 6, esforço alto). null = o editor abre sem a faixa da IA.</summary>
    internal Func<string, string, string, CancellationToken, Task<string>>? PedirAIaNoEditor { get; set; }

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
        if (modelo is not null && paragrafos.Count > 0 && GrupoAberto != IdExigenciaNova)
        {
            ExibirDocumento();
            return;
        }
        AgendarRedesenho();
    }

    void LimparFolhas()
    {
        OcultarDocumento();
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
        if (DocumentoEditavel.Visibility == Visibility.Visible || redesenhoPendente) return;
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
        if (DocumentoEditavel.Visibility == Visibility.Visible || Visibility != Visibility.Visible || PainelEdicao.Visibility != Visibility.Visible) return;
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
        SoltarCampo();
        Folhas.Children.Clear();
        UltimosRealces.Clear();
        if (layout is not { } l || previa.Count == 0)
        {
            if (chaveAtiva is not null) CampoAdicional.Content = GrupoCampos;
            return;
        }
        var ancora = previa.FirstOrDefault(p => p.TrechosOuTexto.Any(t => t.Chave == chaveAtiva && chaveAtiva is not null))
            ?? previa.FirstOrDefault(p => p.Grupo == GrupoAberto && GrupoAberto is not null)
            ?? previa.LastOrDefault(p => p.Estilo == EstiloPrevia.Corpo);
        paragrafoAtivo = chaveAtiva is null ? null : ancora ?? previa[^1];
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
    ParagrafoPrevia? paragrafoAtivo;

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
        bool editaAqui = ReferenceEquals(paragrafoAtivo, p) && chaveAtiva is not null;
        void InserirCampo()
        {
            GrupoCampos.Width = Math.Max(100, (l.LarguraUtilPt - f.RecuoEsquerdoPt) * K - 4);
            campoNaFolha = new InlineUIContainer { Child = GrupoCampos };
            par.LineStackingStrategy = LineStackingStrategy.MaxHeight;
            par.Inlines.Add(campoNaFolha);
        }
        if (editaAqui && !trechos.Any(t => t.Chave == chaveAtiva && t.Texto.Length > 0)) InserirCampo();
        if (p.Estilo == EstiloPrevia.Vazio || trechos.All(t => t.Texto.Length == 0))
        {
            par.Inlines.Add(new Run { Text = " " });
            return par;
        }
        foreach (var t in trechos.Where(t => t.Texto.Length > 0))
        {
            if (editaAqui && t.Chave == chaveAtiva)
            {
                if (campoNaFolha is null) InserirCampo();
                continue;
            }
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
                Dicas.Aplicar(abrir, "Abrir " + nome, p.Oculto ? "Fora do despacho. Use a faixa de ferramentas para incluí-lo."
                    : "Clique para editar na folha.");
                var chaveDoTrecho = t.Chave ?? trechos.FirstOrDefault(t => t.Chave is not null)?.Chave;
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
            link.Click += (_, _) => AbrirGrupo("campo:" + t.Chave, t.Chave);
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

    internal EditorTextoDespacho? editorAberto;

    internal bool AbrirEditorParaCaptura()
    {
        foreach (var p in previa)
            foreach (var t in p.TrechosOuTexto)
                if (t.Chave is { } c && ConteudoDespacho.AceitaFormatacao(c))
                {
                    AbrirGrupo(p.Grupo ?? "campo:" + c, c);
                    return true;
                }
        return false;
    }
}
