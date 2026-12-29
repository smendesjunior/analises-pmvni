using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Pmvni.Correio;
using Pmvni.Correio.Composicao;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Pmvni.App.Correio.Composicao;

/// <summary>Um único RichEditBox WinUI, inclusive para tabelas, listas, links e imagens inseridas.</summary>
internal sealed class EditorNativo(RichEditBox caixa, MensagemEmEdicao edicao, CofreCorreio cofre)
{
    RichEditTextDocument Documento => caixa.Document;
    PaletaDeEdicao? paleta;
    ITextRange? divisao;
    CartaoInstitucional? assinatura;
    ConteudoEditado? previa;
    bool herdada;
    bool aplicandoAssinatura;
    Canvas? camada;
    ScrollViewer? rolagem;
    ITextRange? objeto;
    bool agendada;
    const char ObjetoIncorporado = '\uFFFC';
    // O RichEdit pode restaurar outro cartão ao desfazer a troca de remetente.
    readonly Dictionary<string, Image> cartoes = [];

    internal void LigarPrevia(Canvas alvo)
    {
        camada = alvo;
        caixa.CopyingToClipboard += (_, e) =>
        {
            // Apenas o cartão isolado precisa trocar o marcador pelo arquivo.
            // As seleções de texto permanecem sob controle do RichEdit.
            if (cartoes.Count == 0 || Cartao(Selecao)?.Tag is not ArquivoDaMensagem arquivo) return;
            e.Handled = true;
            try
            {
                using var leitura = arquivo.AbrirLeitura();
                var original = new MemoryStream();
                leitura.CopyTo(original);
                original.Position = 0;
                var dados = new DataPackage();
                dados.SetBitmap(RandomAccessStreamReference.CreateFromStream(original.AsRandomAccessStream()));
                Clipboard.SetContent(dados);
            }
            catch (Exception erro) when (erro is IOException or ObjectDisposedException or
                UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                System.Diagnostics.Debug.WriteLine(erro.Message);
            }
        };
        caixa.TextChanged += (_, _) => AgendarPrevia();
        caixa.SelectionChanged += (_, _) => AgendarPrevia();
        alvo.SizeChanged += (_, _) => AgendarPrevia();
        caixa.SizeChanged += (_, _) => AgendarPrevia();
        caixa.Loaded += (_, _) =>
        {
            rolagem = Rolagem(caixa);
            if (rolagem != null) rolagem.ViewChanged += AoRolar;
            AgendarPrevia();
        };
        caixa.Unloaded += (_, _) =>
        {
            if (rolagem != null) rolagem.ViewChanged -= AoRolar;
            rolagem = null;
        };

        static ScrollViewer? Rolagem(DependencyObject pai)
        {
            if (pai is ScrollViewer barra) return barra;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(pai); ++i)
                if (Rolagem(VisualTreeHelper.GetChild(pai, i)) is { } filho) return filho;
            return null;
        }
    }

    void AoRolar(object? sender, ScrollViewerViewChangedEventArgs args) => AgendarPrevia();

    void AgendarPrevia()
    {
        if (agendada || cartoes.Count == 0 || camada == null) return;
        agendada = caixa.DispatcherQueue.TryEnqueue(PosicionarPrevia);
    }

    Image? Cartao(ITextRange? intervalo)
    {
        if (intervalo == null || intervalo.EndPosition - intervalo.StartPosition != 1) return null;
        intervalo.GetText(TextGetOptions.UseObjectText, out string alt);
        return cartoes.GetValueOrDefault(alt);
    }

    Image? LocalizarCartao()
    {
        if (Cartao(objeto) is { } atual) return atual;
        // Após desfazer/refazer, o intervalo TOM pode ter sido recolhido.
        var busca = Documento.GetRange(0, 0);
        while (busca.FindText(ObjetoIncorporado.ToString(), TextConstants.MaxUnitCount, FindOptions.None) > 0)
        {
            if (Cartao(busca) is { } encontrado)
            {
                objeto = busca;
                return encontrado;
            }
            busca.Collapse(false);
        }
        return null;
    }

    void PosicionarPrevia()
    {
        agendada = false;
        if (camada == null || !caixa.IsLoaded || caixa.XamlRoot == null) return;
        try
        {
            if (LocalizarCartao() is not { } imagem || objeto == null)
            {
                camada.Children.Clear();
                return;
            }
            // TOM fornece coordenadas do conteúdo editável. A margem, a borda e o
            // padding do RichEditBox ficam fora desse espaço, assim como a rolagem.
            objeto.GetRect(PointOptions.ClientCoordinates | PointOptions.AllowOffClient, out var r, out _);
            var p = caixa.Padding;
            var b = caixa.BorderThickness;
            var origem = caixa.TransformToVisual(camada).TransformPoint(new(p.Left + b.Left, p.Top + b.Top));
            var largura = Math.Max(0, caixa.ActualWidth - p.Left - p.Right - b.Left - b.Right);
            var altura = Math.Max(0, caixa.ActualHeight - p.Top - p.Bottom - b.Top - b.Bottom);
            camada.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(origem.X, origem.Y, largura, altura) };
            double dpi = caixa.XamlRoot.RasterizationScale;
            double Pixel(double v) => Math.Round(v * dpi) / dpi;
            // O cartão pode ter sido inserido na janela destacada ou antes da
            // primeira medida. Ajuste só a prévia quando a conversa ficar estreita.
            var disponivel = Math.Max(0, largura - Math.Max(0, r.X));
            if (imagem.MaxWidth != disponivel)
            {
                imagem.MaxWidth = disponivel;
                imagem.MaxHeight = disponivel * imagem.Height / imagem.Width;
            }
            Canvas.SetLeft(imagem, Pixel(origem.X + r.X - (rolagem?.HorizontalOffset ?? 0)));
            Canvas.SetTop(imagem, Pixel(origem.Y + r.Y - (rolagem?.VerticalOffset ?? 0)));
            imagem.Opacity = Selecao.StartPosition < objeto.EndPosition && Selecao.EndPosition > objeto.StartPosition ? .7 : 1;
            if (camada.Children.Count != 1 || camada.Children[0] != imagem)
            {
                camada.Children.Clear();
                camada.Children.Add(imagem);
            }
        }
        catch (System.Runtime.InteropServices.COMException) { camada.Children.Clear(); }
    }

    readonly HashSet<string> imagensDosCartoes = [];
    string textoDaPrevia = "";
    int Fim => Math.Max(0, Documento.GetRange(0, 0).StoryLength - 1);
    static int Rgb(Windows.UI.Color cor) => cor.R << 16 | cor.G << 8 | cor.B;
    static Windows.UI.Color Cor(int rgb) => Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    internal Windows.UI.Color TintaAutomatica => paleta == null ? Documento.GetDefaultCharacterFormat().ForegroundColor : Cor(paleta.Automatica);
    internal Windows.UI.Color CorOriginal(Windows.UI.Color cor) =>
        paleta == null || cor.A == 0 ? cor : Cor(paleta.Original(Rgb(cor)));
    internal Windows.UI.Color CorNaTela(Windows.UI.Color cor) =>
        Cor((paleta ??= new(Rgb(TintaAutomatica))).Exibir(Rgb(cor)));
    ITextSelection Selecao => Documento.Selection;
    int LarguraTabela => caixa.ActualWidth > 0 ? (int)caixa.ActualWidth - 40 : 252;
    // O RichEdit usa azul escuro fixo para hyperlinks, inclusive ao trocar o tema.
    // O fundo de leitura é local ao controle e não entra no conteúdo enviado.
    static bool DestacarLinks => !new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;

    internal async Task PreencherAsync(CancellationToken ct)
    {
        if (edicao.Corpo.Html is { Length: > 0 } html)
            await InserirHtmlAsync(html, substituir: true, ct);
        else Documento.SetText(TextSetOptions.None, edicao.Corpo.Texto);
        await AplicarAssinaturaAsync(ct);
        Selecao.SetRange(0, 0);
        Documento.ClearUndoRedoHistory();
    }

    // A segunda quebra acompanha as edições acima dela pelo próprio TOM. Não
    // há marcadores invisíveis que possam vazar para a área de transferência.
    int? FimDoCorpo()
    {
        if (divisao == null) return null;
        int fim = Fim;
        bool Separador(int p) => p >= 2 && p <= fim && Documento.GetRange(p - 2, p).Text == "\r\r";
        int pos = fim - textoDaPrevia.Length;
        if (Separador(pos) && Documento.GetRange(pos, fim).Text == textoDaPrevia) return pos - 2;
        pos = divisao.StartPosition + 1;
        return divisao.Text == "\r" && Separador(pos) ? pos - 2 : null;
    }

    internal async Task AplicarAssinaturaAsync(CancellationToken ct)
    {
        if (edicao.Assinatura == null && divisao == null) return;
        int inicio = FimDoCorpo() ?? Fim;
        int a = Math.Min(Selecao.StartPosition, inicio), b = Math.Min(Selecao.EndPosition, inicio);
        ct.ThrowIfCancellationRequested();
        // A remoção, o RTF e a substituição dos marcadores de imagem formam
        // uma única operação de desfazer. As esperas mantêm o painel bloqueado.
        Documento.BeginUndoGroup();
        aplicandoAssinatura = true;
        try
        {
            await edicao.PrepararImagensDaAssinaturaAsync(cofre, ct);
            ct.ThrowIfCancellationRequested();
            camada?.Children.Clear();
            objeto = null;
            assinatura = edicao.Assinatura;
            herdada = edicao.AssinaturaHerdada;
            divisao = null;
            previa = null;
            ComEscrita(() => Documento.GetRange(inicio, Fim).Text = assinatura == null ? "" : "\r\r");
            if (assinatura != null)
            {
                int pos = Fim;
                if (edicao.Simples)
                    ComEscrita(() => Documento.GetRange(pos, pos).Text = assinatura.Texto);
                else
                    await InserirHtmlAsync(assinatura.CorpoHtml(assinatura.Cid), false, ct, (pos, pos));
                divisao = Documento.GetRange(pos - 1, pos);
                textoDaPrevia = Documento.GetRange(pos, Fim).Text;
                previa = CapturarTrecho(pos, Fim);
                if (assinatura.Cid is { } cid) imagensDosCartoes.Add(cid);
            }
        }
        catch (Exception erro)
        {
            // Apague também as marcas de imagem antes de encerrar o grupo.
            // Desfazer e refazer nunca devem expor o RTF parcialmente inserido.
            assinatura = null;
            divisao = null;
            previa = null;
            textoDaPrevia = "";
            herdada = true;
            edicao.FalhaNaAssinatura(erro as AvisoComposicao);
            if (inicio < Fim) ComEscrita(() => Documento.GetRange(inicio, Fim).Text = "");
            if (erro is OperationCanceledException) throw;
            ct.ThrowIfCancellationRequested();
        }
        finally
        {
            aplicandoAssinatura = false;
            Documento.EndUndoGroup();
        }
        Selecao.SetRange(a, b);
    }

    internal async Task InserirHtmlAsync(string html, bool substituir, CancellationToken ct, (int Inicio, int Fim)? destino = null)
    {
        int largura = LarguraTabela;
        bool destacar = DestacarLinks;
        int tinta = Rgb(TintaAutomatica);
        var existente = substituir ? null : paleta ??= new(tinta);
        var rtf = await Task.Run(() => RtfDeEdicao.Ler(html, largura, destacar, tinta, existente), ct);
        ct.ThrowIfCancellationRequested();
        if (substituir)
        {
            Documento.SetText(TextSetOptions.FormatRtf, rtf.Rtf);
            paleta = rtf.Paleta;
        }
        else ComEscrita(() =>
        {
            if (destino is { } d) Selecao.SetRange(d.Inicio, d.Fim);
            Selecao.SetText(TextSetOptions.FormatRtf, rtf.Rtf);
        });
        foreach (var (marca, cid) in rtf.Imagens)
        {
            ct.ThrowIfCancellationRequested();
            var intervalo = Documento.GetRange(0, 0);
            if (intervalo.FindText(marca, TextConstants.MaxUnitCount, FindOptions.None) <= 0) continue;
            var arquivo = edicao.Arquivos.Find(a => a.Cid == cid && a.Imagem);
            if (arquivo == null)
            {
                ComEscrita(() => intervalo.Text = "[imagem não disponível]");
                continue;
            }
            await InserirImagemAsync(arquivo, ct, intervalo);
        }
        // SetText em RTF deixa o bloco colado selecionado. A próxima tecla deve
        // continuar a escrita após o bloco, inclusive depois das imagens CID.
        if (!substituir) Selecao.Collapse(false);
    }

    internal async Task InserirImagemAsync(ArquivoDaMensagem arquivo, CancellationToken ct, ITextRange? intervalo = null)
    {
        if (arquivo.Cid == null || !arquivo.Imagem) throw new AvisoComposicao("O arquivo não é uma imagem incorporada.");
        if (edicao.Arquivos.Count(i => i.Imagem && i.Cid != null) > 48)
            throw new AvisoComposicao("O limite do editor é de 48 imagens incorporadas. Use anexos para as demais.");
        using var origem = arquivo.AbrirLeitura();
        using var stream = origem.AsRandomAccessStream();
        using var png = new InMemoryRandomAccessStream();
        if (arquivo.Cid == assinatura?.Cid && CartoesInstitucionais.DimensoesPng(arquivo) is { } cartao)
        {
            // A primeira carga acontece antes de o painel ganhar largura. Nesse
            // momento use a altura de referência completa, sem reduzir a imagem à miniatura.
            double espaco = caixa.ActualWidth - caixa.Padding.Left - caixa.Padding.Right - 8;
            var medida = CartaoInstitucional.Medida(cartao.Largura, cartao.Altura, espaco);
            if (camada == null)
            {
                await RandomAccessStream.CopyAsync(stream, png);
                ct.ThrowIfCancellationRequested();
                Colocar(medida.Largura, medida.Altura);
                return;
            }

            // Apenas a camada XAML desenha o original. O objeto transparente mantém
            // a altura da linha, o cursor e o CID. O MIME usa o arquivo intacto do cofre.
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            var reserva = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, png);
            reserva.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, 1, 1, 96, 96, new byte[4]);
            await reserva.FlushAsync();
            ct.ThrowIfCancellationRequested();
            int posicao = (intervalo ?? Selecao).StartPosition;
            Colocar(medida.Largura, medida.Altura);
            objeto = Documento.GetRange(posicao, posicao + 1);
            cartoes["cid:" + arquivo.Cid] = new Image { Source = bitmap, Tag = arquivo, Width = medida.Largura, Height = medida.Altura,
                Stretch = Stretch.Fill, IsHitTestVisible = false };
            AgendarPrevia();
            return;
        }
        var decoder = await BitmapDecoder.CreateAsync(stream);
        ct.ThrowIfCancellationRequested();
        var original = (W: decoder.OrientedPixelWidth, H: decoder.OrientedPixelHeight);
        if (original.W == 0 || original.H == 0 || (long)original.W * original.H > 100_000_000)
            throw new AvisoComposicao("Esta imagem é grande demais para incorporar. Anexe o arquivo.");
        double largura = Math.Clamp(caixa.ActualWidth - 28, 164, 420);
        double escala = Math.Min(1d, Math.Min(largura / original.W, 220d / original.H));
        int w = Math.Max(1, (int)(original.W * escala)), h = Math.Max(1, (int)(original.H * escala));
        using var miniatura = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            new BitmapTransform { ScaledWidth = (uint)w, ScaledHeight = (uint)h, InterpolationMode = BitmapInterpolationMode.Fant },
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, png);
        encoder.SetSoftwareBitmap(miniatura);
        await encoder.FlushAsync();
        ct.ThrowIfCancellationRequested();
        Colocar(w, h);

        void Colocar(int larguraDip, int alturaDip) => ComEscrita(() =>
        {
            png.Seek(0);
            var alvo = intervalo ?? Selecao;
            int inicio = alvo.StartPosition, fim = alvo.EndPosition;
            if (!aplicandoAssinatura) Documento.BeginUndoGroup();
            try
            {
                // A seleção original só é removida após o WinUI aceitar a imagem.
                var inserir = Documento.GetRange(inicio, inicio);
                inserir.InsertImage(larguraDip, alturaDip, 0, VerticalCharacterAlignment.Baseline, "cid:" + arquivo.Cid, png);
                if (fim > inicio) Documento.GetRange(inicio + 1, fim + 1).Text = "";
                if (intervalo == null) Selecao.SetRange(inicio + 1, inicio + 1);
            }
            finally { if (!aplicandoAssinatura) Documento.EndUndoGroup(); }
        });
    }

    // Enquanto há E/S o painel trava a edição. Libere somente a operação
    // síncrona do RichEdit, na thread da janela, sem uma espera intermediária.
    void ComEscrita(Action aplicar)
    {
        var leitura = caixa.IsReadOnly;
        try
        {
            if (leitura) caixa.IsReadOnly = false;
            aplicar();
        }
        finally { if (leitura) caixa.IsReadOnly = true; }
    }

    internal void InserirLink(string titulo, string endereco)
    {
        var alvo = DocumentoRico.LinkPermitido(endereco) ?? throw new AvisoComposicao("Informe um link HTTP, HTTPS ou mailto válido.");
        titulo = string.IsNullOrWhiteSpace(titulo) ? alvo : titulo.Trim();
        Documento.BeginUndoGroup();
        try
        {
            var inicio = Selecao.StartPosition;
            Selecao.Text = titulo;
            var link = Documento.GetRange(inicio, inicio + titulo.Length);
            if (DestacarLinks) link.CharacterFormat.BackgroundColor = Windows.UI.Color.FromArgb(255, 196, 219, 207);
            link.Link = "\"" + alvo + "\"";
            link.EndOf(TextRangeUnit.Link, true);
            Selecao.SetRange(link.EndPosition, link.EndPosition);
        }
        finally { Documento.EndUndoGroup(); }
        caixa.Focus(FocusState.Programmatic);
    }

    internal void InserirTexto(string valor, (int Inicio, int Fim) destino) =>
        ComEscrita(() =>
        {
            Selecao.SetRange(destino.Inicio, destino.Fim);
            InserirTexto(valor);
        });

    internal void InserirTexto(string valor)
    {
        Selecao.SetText(TextSetOptions.None, valor);
        Selecao.Collapse(false);
        caixa.Focus(FocusState.Programmatic);
    }

    internal void InserirTabela(int linhas, int colunas)
    {
        var alvo = Selecao;
        alvo.SetText(TextSetOptions.FormatRtf, RtfDeEdicao.Tabela(linhas, colunas, LarguraTabela, Rgb(TintaAutomatica)));
        // A primeira célula vazia começa no delimitador de célula do RichEdit.
        // Não deixe a tabela selecionada para a próxima tecla substituí-la.
        alvo.GetText(TextGetOptions.None, out string trecho);
        int indice = trecho.IndexOf('\a');
        if (indice >= 0)
        {
            int primeira = alvo.StartPosition + indice;
            alvo.SetRange(primeira, primeira);
        }
        else alvo.Collapse(false);
        caixa.Focus(FocusState.Programmatic);
    }

    internal void Lista(MarkerType tipo)
    {
        var formato = Selecao.ParagraphFormat;
        formato.ListType = formato.ListType == tipo ? MarkerType.None : tipo;
        if (formato.ListType != MarkerType.None)
        {
            formato.SetIndents(-14, 18, 0);
            formato.ListTab = 18;
            if (tipo == MarkerType.Arabic) formato.ListStart = 1;
        }
        else formato.SetIndents(0, 0, 0);
    }

    internal void Limpar()
    {
        var formato = Documento.GetDefaultCharacterFormat();
        formato.ForegroundColor = TintaAutomatica;
        Selecao.CharacterFormat = formato;
        Selecao.ParagraphFormat = Documento.GetDefaultParagraphFormat();
    }

    internal void Recuar(int sentido)
    {
        var p = Selecao.ParagraphFormat;
        bool lista = p.ListType is not (MarkerType.None or MarkerType.Undefined);
        float minimo = lista ? 18 : 0;
        float recuo = Math.Clamp(p.LeftIndent + 18 * sentido, minimo, minimo + 144);
        p.SetIndents(lista ? -14 : 0, recuo, 0);
        if (lista) p.ListTab = recuo;
    }

    internal ConteudoEditado Capturar()
    {
        if (assinatura == null) return CapturarTrecho(0, Fim);
        if (FimDoCorpo() is not int fim)
        {
            // O autor substituiu tudo ou uniu os dois blocos manualmente.
            // O texto visível é a mensagem inteira, sem um segundo rodapé.
            var tudo = CapturarTrecho(0, Fim);
            edicao.EditarAssinatura(null, false);
            return tudo;
        }
        var corpo = CapturarTrecho(0, fim);
        var atual = CapturarTrecho(fim + 2, Fim);
        // O PNG, a versão alternativa e o HTML original sobrevivem intactos
        // enquanto o autor editar somente a parte superior da mensagem.
        if (atual == previa) edicao.EditarAssinatura(assinatura, herdada);
        else if (string.IsNullOrWhiteSpace(atual.Texto)) edicao.EditarAssinatura(null, false);
        else
        {
            var cid = imagensDosCartoes.FirstOrDefault(id => ArquivoDaMensagem.Referido(atual.Html, id));
            edicao.EditarAssinatura(new(assinatura.Nome, atual.Texto, Html: atual.Html, Cid: cid, Pronto: true), herdada);
        }
        return corpo;
    }

    ConteudoEditado CapturarTrecho(int inicio, int limite)
    {
        // A unidade CharacterFormat evita uma chamada COM para cada caractere. Os controles
        // de tabela vêm do próprio RichEdit. A parte oculta do link nunca entra no texto.
        var resultado = new DocumentoRico();
        var padrao = Documento.GetDefaultCharacterFormat();
        var automatica = TintaAutomatica;
        for (int pos = inicio; pos < limite;)
        {
            var faixa = Documento.GetRange(pos, pos + 1);
            faixa.EndOf(TextRangeUnit.CharacterFormat, true);
            var link = faixa.Link;
            if (!string.IsNullOrEmpty(link)) faixa.EndOf(TextRangeUnit.Link, true);
            if (faixa.EndPosition > limite) faixa.EndPosition = limite;
            int proxima = faixa.EndPosition;
            if (proxima <= pos) throw new AvisoComposicao("Não foi possível ler um trecho da mensagem. Revise a formatação.");
            string texto = faixa.Text;
            if (!string.IsNullOrEmpty(link)) faixa.GetText(TextGetOptions.NoHidden, out texto);
            var caractere = faixa.CharacterFormat;
            var paragrafo = faixa.ParagraphFormat;
            var cor = caractere.ForegroundColor;
            var realce = caractere.BackgroundColor;
            bool lista = paragrafo.ListType is not (MarkerType.None or MarkerType.Undefined);
            int recuo = Math.Clamp((int)Math.Round(paragrafo.LeftIndent) - (lista ? 18 : 0), 0, 144);
            var formato = new Trecho(texto,
                caractere.Bold == FormatEffect.On, caractere.Italic == FormatEffect.On,
                caractere.Underline is not (UnderlineType.None or UnderlineType.Undefined),
                caractere.Strikethrough == FormatEffect.On, link, Lista: paragrafo.ListType switch
                {
                    MarkerType.None or MarkerType.Undefined => TipoLista.Nenhum,
                    MarkerType.Bullet => TipoLista.Marcadores,
                    _ => TipoLista.Numeros
                },
                Alinhamento: paragrafo.Alignment switch
                {
                    ParagraphAlignment.Center => AlinhamentoTexto.Centro,
                    ParagraphAlignment.Right => AlinhamentoTexto.Direita,
                    ParagraphAlignment.Justify => AlinhamentoTexto.Justificado,
                    _ => AlinhamentoTexto.Esquerda
                },
                Tamanho: Math.Abs(caractere.Size - padrao.Size) < 0.1 ? 0 : (int)Math.Round(caractere.Size),
                Cor: cor == automatica || cor.A == 0 || !string.IsNullOrEmpty(link) ? null : $"#{Rgb(CorOriginal(cor)):X6}",
                Familia: caractere.Name == padrao.Name ? null : HtmlSeguro.Familia(caractere.Name),
                Realce: realce == padrao.BackgroundColor || realce.A == 0 || !string.IsNullOrEmpty(link)
                    ? null : $"#{realce.R:X2}{realce.G:X2}{realce.B:X2}",
                Recuo: recuo, Sobrescrito: caractere.Superscript == FormatEffect.On, Subscrito: caractere.Subscript == FormatEffect.On);
            if (!texto.Contains(ObjetoIncorporado))
                resultado.Adicionar(formato);
            else
            {
                int a = 0;
                for (int i = 0; i < texto.Length; i++)
                {
                    if (texto[i] != ObjetoIncorporado) continue;
                    if (i != a) resultado.Adicionar(formato with { Texto = texto[a..i] });
                    Documento.GetRange(pos + i, pos + i + 1).GetText(TextGetOptions.UseObjectText, out string alt);
                    if (!alt.StartsWith("cid:", StringComparison.Ordinal) ||
                        edicao.ImagemDoEditor(alt[4..]) is not { } arquivo)
                        throw new AvisoComposicao("Uma imagem não está disponível. Remova-a e insira o arquivo novamente.");
                    resultado.Adicionar(formato with { Texto = arquivo.Nome, Cid = arquivo.Cid });
                    a = i + 1;
                }
                if (a < texto.Length) resultado.Adicionar(formato with { Texto = texto[a..] });
            }
            pos = proxima;
        }
        return resultado.Concluir();
    }
}
