using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;
using Pmvni.Correio.Composicao;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Pmvni.App.Correio.Composicao;

/// <summary>Um único RichEditBox WinUI, inclusive para tabelas, listas, links e imagens inseridas.</summary>
internal sealed class EditorNativo(RichEditBox caixa, MensagemEmEdicao edicao)
{
    RichEditTextDocument Documento => caixa.Document;
    PaletaDeEdicao? paleta;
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
        Selecao.SetRange(0, 0);
        Documento.ClearUndoRedoHistory();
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
        using var png = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, png);
        encoder.SetSoftwareBitmap(miniatura);
        await encoder.FlushAsync();
        ct.ThrowIfCancellationRequested();
        png.Seek(0);
        ComEscrita(() =>
        {
            var alvo = intervalo ?? Selecao;
            int inicio = alvo.StartPosition, fim = alvo.EndPosition;
            Documento.BeginUndoGroup();
            try
            {
                // A seleção original só é removida após o WinUI aceitar a imagem.
                var inserir = Documento.GetRange(inicio, inicio);
                inserir.InsertImage(w, h, 0, VerticalCharacterAlignment.Baseline, "cid:" + arquivo.Cid, png);
                if (fim > inicio) Documento.GetRange(inicio + 1, fim + 1).Text = "";
                if (intervalo == null) Selecao.SetRange(inicio + 1, inicio + 1);
            }
            finally { Documento.EndUndoGroup(); }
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
        // A unidade CharacterFormat evita uma chamada COM para cada caractere. Os controles
        // de tabela vêm do próprio RichEdit. A parte oculta do link nunca entra no texto.
        var resultado = new DocumentoRico();
        int limite = Math.Max(0, Documento.GetRange(0, 0).StoryLength - 1);
        var padrao = Documento.GetDefaultCharacterFormat();
        var automatica = TintaAutomatica;
        for (int pos = 0; pos < limite;)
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
            if (!texto.Contains('\uFFFC'))
                resultado.Adicionar(formato);
            else
            {
                int a = 0;
                for (int i = 0; i < texto.Length; i++)
                {
                    if (texto[i] != '\uFFFC') continue;
                    if (i != a) resultado.Adicionar(formato with { Texto = texto[a..i] });
                    Documento.GetRange(pos + i, pos + i + 1).GetText(TextGetOptions.UseObjectText, out string alt);
                    var arquivo = edicao.Arquivos.Find(f => f.Cid != null && alt == "cid:" + f.Cid)
                        ?? throw new AvisoComposicao("Uma imagem não está disponível. Remova-a e insira o arquivo novamente.");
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
