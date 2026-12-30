using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Windows.Storage.Pickers;
using Pmvni.Correio.Composicao;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Profissional = Pmvni.Composicao.Profissional;

namespace Pmvni.App.Correio.Composicao;

public sealed partial class PainelDeEscrita
{
    FileOpenPicker Seletor(params string[] extensoes)
    {
        var seletor = new FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
        { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        foreach (var extensao in extensoes) seletor.FileTypeFilter.Add(extensao);
        return seletor;
    }

    async Task EscolherArquivosAsync(bool incorporar)
    {
        var seletor = incorporar ? Seletor(".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp") : Seletor("*");
        var arquivos = await seletor.PickMultipleFilesAsync();
        if (arquivos != null) await AnexarAsync([.. arquivos.Select(i => i.Path)], incorporar);
    }

    internal async Task AnexarAsync(IReadOnlyList<string> caminhos, bool incorporar)
    {
        if (caminhos.Count == 0 || encerrado || Ocupado || sessao.Bloqueada) return;
        if (incorporar && Edicao.Simples)
            throw new AvisoComposicao("Desative o modo de texto simples para incorporar imagens ou use Anexar.");
        var ct = IniciarOperacao("Preparando anexos…");
        int inseridos = 0;
        try
        {
            foreach (string caminho in caminhos)
            {
                ct.ThrowIfCancellationRequested();
                var indice = inseridos;
                var progresso = new Progress<double>(f =>
                {
                    if (operacao == null || operacao.Token != ct) return;
                    Progresso.IsIndeterminate = false;
                    Progresso.Value = (indice + f) / caminhos.Count;
                    Situacao.Text = $"Preparando arquivo {indice + 1} de {caminhos.Count} · {f:P0}";
                });
                var arquivo = await Task.Run(() => ArquivoDaMensagem.AbrirAsync(Servicos.Cofre, caminho, incorporar,
                    Edicao.Conta.LimiteBytes, progresso, ct), ct);
                await IncorporarAsync(arquivo, ct);
                inseridos++;
            }
        }
        catch (OperationCanceledException)
        {
            Avisar($"Inclusão cancelada. Foram incluídos {inseridos} de {caminhos.Count} arquivos.", InfoBarSeverity.Informational);
        }
        catch (Exception erro)
        {
            string detalhe = erro is AvisoComposicao aviso ? aviso.Message : "Verifique o acesso ao arquivo e tente novamente.";
            Avisar($"Foram incluídos {inseridos} de {caminhos.Count} arquivos. " + detalhe);
        }
        finally { FinalizarOperacao(); }
    }

    async Task IncorporarAsync(ArquivoDaMensagem arquivo, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            Edicao.Arquivos.Add(arquivo);
            if (arquivo.Cid != null)
            {
                await editor.InserirImagemAsync(arquivo, ct);
                corpoAlterado = true;
            }
            else Anexos.Items.Add(CriarCartaoDeAnexo(arquivo, Anexos.Items.Count));
            Alterar();
        }
        catch
        {
            if (Anexos.Items.Count > 0 && Anexos.Items[Anexos.Items.Count - 1] is Border ultimo && ReferenceEquals(ultimo.Tag, arquivo))
                RemoverCartao(Anexos.Items.Count - 1);
            Edicao.Arquivos.Remove(arquivo);
            arquivo.Dispose();
            throw;
        }
    }

    static string DescricaoDoAnexo(ArquivoDaMensagem arquivo, int indice) =>
        $"{indice + 1} · {arquivo.Tamanho:N0} {(arquivo.Tamanho == 1 ? "byte" : "bytes")} · {arquivo.Nome}";

    static void NumerarAnexo(Button botao, ArquivoDaMensagem arquivo, int indice)
    {
        if (AutomationProperties.GetPositionInSet(botao) == indice + 1) return;
        var acao = arquivo.Cid == null ? "Remover anexo" : "Retirar do envio em texto simples";
        var descricao = acao + " " + DescricaoDoAnexo(arquivo, indice);
        AutomationProperties.SetPositionInSet(botao, indice + 1);
        AutomationProperties.SetName(botao, descricao);
        if (ToolTipService.GetToolTip(botao) is TextBlock dica) dica.Text = descricao;
        else ToolTipService.SetToolTip(botao, Texto(descricao));
    }

    async Task ConferirAnexosAsync()
    {
        Capturar();
        var arquivos = Edicao.Anexos.ToArray();
        if (arquivos.Length == 0) { Avisar("A mensagem não tem anexos.", InfoBarSeverity.Informational); return; }
        var lista = new ListView { MaxHeight = Math.Clamp((XamlRoot?.Size.Height ?? 540) - 220, 120, 320),
            ItemTemplate = (DataTemplate)Resources["TextoDaLista"], SelectionMode = ListViewSelectionMode.Single,
            ItemsSource = arquivos.Select(DescricaoDoAnexo).ToArray(), SelectedIndex = 0 };
        AutomationProperties.SetName(lista, "Arquivos anexados");
        var pedido = await PerguntarAsync("Anexos da mensagem", lista, "Remover", "Voltar", configurar: d =>
        {
            d.IsPrimaryButtonEnabled = lista.SelectedIndex >= 0;
            lista.SelectionChanged += (_, _) => d.IsPrimaryButtonEnabled = lista.SelectedIndex >= 0;
        });
        if (pedido != ContentDialogResult.Primary || lista.SelectedIndex < 0) return;
        var retirado = arquivos[lista.SelectedIndex];
        if (!Edicao.RetirarAnexo(retirado)) return;
        AtualizarAnexos();
        Alterar();
    }

    void AtualizarAnexos()
    {
        // Texto simples também pode mostrar imagens CID como anexos. A ordem segue
        // Edicao.Arquivos, preservando a instância e o foco dos cartões ainda visíveis.
        var visiveis = Edicao.Anexos.ToArray();
        if (Anexos.Items.Count > 0)
        {
            var manter = visiveis.ToHashSet();
            for (int i = Anexos.Items.Count - 1; i >= 0; i--)
                if (Anexos.Items[i] is not Border { Tag: ArquivoDaMensagem arquivo } || !manter.Contains(arquivo))
                    RemoverCartao(i);
        }
        for (int i = 0; i < visiveis.Length; i++)
        {
            if (i < Anexos.Items.Count && Anexos.Items[i] is Border { Child: Grid { Tag: Button botao } } atual &&
                ReferenceEquals(atual.Tag, visiveis[i]))
                NumerarAnexo(botao, visiveis[i], i);
            else Anexos.Items.Insert(i, CriarCartaoDeAnexo(visiveis[i], i));
        }
        AtualizarResumo();
        Dimensionar();
    }

    void RemoverCartao(int indice)
    {
        if (Anexos.Items[indice] is Border cartao) LiberarCartao(cartao);
        Anexos.Items.RemoveAt(indice);
    }

    Border CriarCartaoDeAnexo(ArquivoDaMensagem arquivo, int indice)
    {
        var tamanho = arquivo.Tamanho switch
        {
            1 => "1 byte",
            < 1024 => $"{arquivo.Tamanho} bytes",
            < 1_048_576 => $"{arquivo.Tamanho / 1024d:N1} KiB",
            _ => $"{arquivo.Tamanho / 1048576d:N1} MiB"
        };
        var item = new Grid { ColumnSpacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch };
        item.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        item.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        item.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        item.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        item.Children.Add(PreviaDoAnexo(arquivo));
        var nome = new TextBlock { Text = arquivo.Nome, TextAlignment = TextAlignment.Left,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(nome, arquivo.Nome);
        var bytes = Texto(tamanho);
        bytes.Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"];
        var excluir = new Button { Content = Icone(Glifos.Fechar),
            Style = (Style)Application.Current.Resources["PmvniVarRemoverAnexoEscrita"] };
        item.Tag = excluir;
        NumerarAnexo(excluir, arquivo, indice);
        Movimento.SetPressao(excluir, true);
        excluir.Click += RetirarDoCartao;
        Grid.SetColumn(nome, 1);
        Grid.SetColumn(bytes, 2);
        Grid.SetColumn(excluir, 3);
        item.Children.Add(nome);
        item.Children.Add(bytes);
        item.Children.Add(excluir);
        return new Border { Child = item, Tag = arquivo, Style = (Style)Resources["CartaoDeAnexo"] };
    }

    void RetirarDoCartao(object sender, RoutedEventArgs e)
    {
        if (encerrado || Ocupado || sessao.Bloqueada || sender is not Button excluir) return;
        var posicao = AutomationProperties.GetPositionInSet(excluir) - 1;
        // Um clique atrasado nunca deve remover o arquivo que ocupou a mesma posição.
        if (posicao < 0 || posicao >= Anexos.Items.Count || Anexos.Items[posicao] is not Border
            { Tag: ArquivoDaMensagem arquivo, Child: Grid { Tag: Button botao } } ||
            !ReferenceEquals(botao, excluir) || !Edicao.RetirarAnexo(arquivo)) return;
        var foco = excluir.FocusState;
        AtualizarAnexos();
        Alterar();
        if (foco == FocusState.Unfocused) return;
        if (Anexos.Items.Count > 0 && Anexos.Items[Math.Min(posicao, Anexos.Items.Count - 1)]
            is Border { Child: Grid { Tag: Button proximo } } && proximo.Focus(foco)) return;
        Corpo.Focus(FocusState.Programmatic);
    }

    // Os itens da faixa conservam identidade e foco. A imagem só existe durante
    // a interseção com a área visível e não há um segundo cache em cada editor.
    sealed class PreviaAnexo(ArquivoDaMensagem arquivo, FontIcon reserva, CancellationToken vida)
    {
        CancellationTokenSource? pedido;
        bool emTela;
        Image? exibida;

        internal void Ocultar(object sender, RoutedEventArgs e) => Cancelar((Border)sender);

        internal void Cancelar(Border suporte)
        {
            emTela = false;
            pedido?.Cancel();
            pedido = null;
            if (exibida == null) return;
            exibida.Source = null;
            exibida = null;
            suporte.Child = reserva;
        }

        internal async void Verificar(FrameworkElement sender, EffectiveViewportChangedEventArgs e)
        {
            if (sender is not Border suporte || suporte.Tag != this) return;
            var v = e.EffectiveViewport;
            bool visivel = !vida.IsCancellationRequested && suporte.IsLoaded && v.Width > 0 && v.Height > 0 &&
                v.Right > 0 && v.Bottom > 0 && v.Left < suporte.ActualWidth && v.Top < suporte.ActualHeight;
            if (emTela == visivel) return;
            if (!visivel) { Cancelar(suporte); return; }
            emTela = true;
            using var fonte = CancellationTokenSource.CreateLinkedTokenSource(vida);
            pedido = fonte;
            try
            {
                var previa = await PaginaCorreio.MiniaturaLocalAsync(arquivo, fonte.Token);
                if (previa == null || pedido != fonte || fonte.IsCancellationRequested || !suporte.IsLoaded) return;
                var nome = arquivo.Tipo == "application/pdf" ? "arquivo.pdf" : arquivo.Nome;
                var quadro = CoresEmail.QuadroDeAnexo(nome, out var imagem, compacto: true);
                quadro.CornerRadius = suporte.CornerRadius;
                CoresEmail.Miniatura(imagem, previa);
                AutomationProperties.SetName(imagem, "Miniatura de " + arquivo.Nome);
                exibida = imagem;
                suporte.Child = quadro;
            }
            catch (OperationCanceledException) { }
            catch (Exception) { /* O anexo continua disponível com o ícone de tipo. */ }
            finally { if (pedido == fonte) pedido = null; }
        }
    }

    FrameworkElement PreviaDoAnexo(ArquivoDaMensagem arquivo)
    {
        if (!PaginaCorreio.AdmiteMiniatura(arquivo)) return Icone(Glifos.Anexar);
        var icone = Icone(arquivo.Imagem ? Glifos.Figuras : Glifos.Documento);
        var previa = new PreviaAnexo(arquivo, icone, vida.Token);
        var lado = 2 * MotorInterface.RaioRotulo.TopLeft;
        var suporte = new Border { Tag = previa, Child = icone, Width = lado, Height = lado,
            CornerRadius = MotorInterface.RaioRotulo, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
        suporte.EffectiveViewportChanged += previa.Verificar;
        suporte.Unloaded += previa.Ocultar;
        return suporte;
    }

    void LiberarCartao(Border cartao)
    {
        cartao.Tag = null;
        if (cartao.Child is not Grid item) return;
        if (item.Tag is Button botao) botao.Click -= RetirarDoCartao;
        item.Tag = null;
        if (item.Children[0] is not Border { Tag: PreviaAnexo previa } suporte) return;
        suporte.EffectiveViewportChanged -= previa.Verificar;
        suporte.Unloaded -= previa.Ocultar;
        previa.Cancelar(suporte);
        suporte.Tag = null;
    }

    void AoArrastar(object sender, DragEventArgs args)
    {
        if (Ocupado || encerrado || sessao.Bloqueada || !args.DataView.Contains(StandardDataFormats.StorageItems)) return;
        args.AcceptedOperation = DataPackageOperation.Copy;
        args.Handled = true;
    }

    async void AoSoltar(object sender, DragEventArgs args)
    {
        if (Ocupado || encerrado || sessao.Bloqueada || !args.DataView.Contains(StandardDataFormats.StorageItems)) return;
        args.Handled = true;
        var espera = args.GetDeferral();
        try { await ExecutarAsync(() => AnexarItensAsync(args.DataView)); }
        finally { espera.Complete(); }
    }

    async Task AnexarItensAsync(DataPackageView dados)
    {
        var itens = await dados.GetStorageItemsAsync();
        var arquivos = itens.OfType<StorageFile>().Where(i => !string.IsNullOrWhiteSpace(i.Path)).Select(i => i.Path).ToList();
        if (itens.Count != arquivos.Count)
            throw new AvisoComposicao("Escolha arquivos individuais disponíveis no disco. Pastas inteiras não podem ser anexadas.");
        await AnexarAsync(arquivos, false);
    }

    async Task ColarArquivosAsync()
    {
        var dados = Clipboard.GetContent();
        if (dados.Contains(StandardDataFormats.StorageItems)) await AnexarItensAsync(dados);
        else if (dados.Contains(StandardDataFormats.Bitmap)) await ColarImagemAsync(dados);
        else throw new AvisoComposicao("Copie arquivos ou uma imagem para a área de transferência.");
    }

    async void AoColar(object sender, TextControlPasteEventArgs args)
    {
        args.Handled = true;
        if (Ocupado || encerrado || sessao.Bloqueada) return;
        await ExecutarAsync(async () =>
        {
            var dados = Clipboard.GetContent();
            if (dados.Contains(StandardDataFormats.StorageItems)) await AnexarItensAsync(dados);
            else if (dados.Contains(StandardDataFormats.Bitmap)) await ColarImagemAsync(dados);
            else if (!Edicao.Simples && dados.Contains(StandardDataFormats.Html))
                await ColarTrechoAsync(async () => HtmlFormatHelper.GetStaticFragment(await dados.GetHtmlFormatAsync()), html: true);
            else if (dados.Contains(StandardDataFormats.Text))
                await ColarTrechoAsync(async () => await dados.GetTextAsync(), html: false);
        });
    }

    async Task ColarTrechoAsync(Func<Task<string>> ler, bool html)
    {
        // O modo de leitura ainda deixa mover o cursor durante a conversão.
        // Cole sempre no intervalo escolhido no momento do comando.
        var selecao = Corpo.Document.Selection;
        var destino = (Inicio: selecao.StartPosition, Fim: selecao.EndPosition);
        var ct = IniciarOperacao("Colando texto…");
        try
        {
            var trecho = await ler().WaitAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (html) await editor.InserirHtmlAsync(trecho, false, ct, destino);
            else editor.InserirTexto(trecho, destino);
            corpoAlterado = true;
            Alterar();
        }
        finally { FinalizarOperacao(); }
    }

    async Task ColarImagemAsync(DataPackageView dados)
    {
        var ct = IniciarOperacao("Preparando imagem…");
        try
        {
            using var origem = await (await dados.GetBitmapAsync()).OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(origem);
            if ((long)decoder.PixelWidth * decoder.PixelHeight > 16_000_000)
                throw new AvisoComposicao("Esta imagem é grande demais para colar. Anexe o arquivo diretamente.");
            ct.ThrowIfCancellationRequested();
            using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
            await using var arquivo = Servicos.Cofre.Temporario();
            using var destino = arquivo.AsRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, destino);
            encoder.SetSoftwareBitmap(bitmap);
            await encoder.FlushAsync();
            arquivo.Position = 0;
            var anexo = await ArquivoDaMensagem.CopiarAsync(Servicos.Cofre, arquivo, "imagem.png", "image/png",
                Edicao.Simples ? null : ArquivoDaMensagem.NovoCid(), null, ct);
            await IncorporarAsync(anexo, ct);
        }
        finally { FinalizarOperacao(); }
    }

    async Task EscolherCartaoAsync()
    {
        while (!encerrado && !Ocupado)
            if (!await MostrarCartoesAsync()) return;
    }

    async Task<string?> EscolherArquivoDeAssinaturaAsync()
    {
        string? raiz = Autoteste.Ativo ? null : dono.PastaKit?.Invoke();
        if (!string.IsNullOrWhiteSpace(raiz) && Path.IsPathFullyQualified(raiz))
        {
            var caminho = Path.Combine(raiz, "06 - COMPLEMENTOS", "Assinaturas", "assinaturas.zip");
            var detalhe = Texto($"O pacote do kit adiciona os cartões institucionais neste computador. Os existentes serão preservados.\n\n{caminho}\n\nTambém é possível escolher um PNG ou outro pacote de assinaturas.");
            var pedido = await PerguntarAsync("Importar assinaturas", detalhe, "Usar kit", "Voltar", "Procurar");
            if (pedido == ContentDialogResult.Primary) return caminho;
            if (pedido != ContentDialogResult.Secondary) return null;
        }
        return (await Seletor(".png", ".zip").PickSingleFileAsync())?.Path;
    }

    async Task ImportarPacoteAsync(string caminho)
    {
        int novos;
        var ct = IniciarOperacao("Conferindo cartões institucionais…");
        try
        {
            novos = await Task.Run(async () =>
            {
                await using var arquivo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read,
                    65536, FileOptions.Asynchronous | FileOptions.RandomAccess);
                return await CartoesInstitucionais.ImportarPacoteAsync(Servicos.Cofre, arquivo, ct);
            }, ct);
        }
        catch (InvalidDataException) { throw new AvisoComposicao("Escolha um pacote de assinaturas do kit em formato ZIP, de até 32 MiB."); }
        catch (IOException) { throw new AvisoComposicao("O pacote não está disponível. Confira o caminho do kit ou escolha o arquivo."); }
        finally { FinalizarOperacao(); }
        Avisar(novos switch
        {
            0 => "Os cartões desse pacote já estavam disponíveis.",
            1 => "Um novo cartão foi importado neste computador.",
            _ => $"{novos} novos cartões foram importados neste computador."
        }, InfoBarSeverity.Informational);
    }

    async Task<bool> MostrarCartoesAsync()
    {
        await AguardarEdicaoAsync(vida.Token);
        Capturar();
        var cartoes = new List<CartaoInstitucional?> { null };
        var assinatura = CartaoInstitucional.DaIdentidade(Edicao.Identidade);
        if (assinatura != null) cartoes.Add(assinatura);
        var profissional = Profissional.Atual;
        var nome = profissional?.Nome ?? Edicao.Identidade.Nome;
        if (!string.IsNullOrWhiteSpace(nome))
        {
            var dados = new[] { nome, profissional?.Cargo(), profissional?.MatriculaLinha, "Setor de Aprovação de Projetos",
                "Prefeitura Municipal de Venda Nova do Imigrante", Edicao.Identidade.Endereco };
            cartoes.Add(new(nome, string.Join('\n', dados.Where(d => !string.IsNullOrWhiteSpace(d)))));
        }
        var locais = await CartoesInstitucionais.ListarAsync(Servicos.Cofre, vida.Token);
        cartoes.AddRange(CartoesInstitucionais.ParaEscolha(locais, Edicao.Assinatura));
        int indice = Edicao.Assinatura == null ? 0 :
            cartoes.FindIndex(c => c != null && (c.Imagem != null ? c.Imagem == Edicao.Assinatura.Imagem :
                Edicao.Assinatura.Imagem == null && c.Texto == Edicao.Assinatura.Texto &&
                (!ReferenceEquals(c, assinatura) || Edicao.AssinaturaHerdada)));
        if (indice < 0 && Edicao.Assinatura is { } escolhida)
        {
            // Um cartão de rascunho pode ter saído da biblioteca. Preserve a imagem em uso.
            if (escolhida.Imagem != null)
                cartoes.RemoveAll(c => c?.Imagem != null && string.Equals(c.Nome.Trim(), escolhida.Nome.Trim(), StringComparison.OrdinalIgnoreCase));
            cartoes.Add(escolhida);
            indice = cartoes.Count - 1;
        }
        var escolha = new ComboBox { Header = "Analista ou identidade", HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = cartoes.Select(c => CartoesInstitucionais.RotuloParaEscolha(c, assinatura, Edicao.Conta)).ToArray() };
        var descricao = Texto("");
        var padrao = new CheckBox { Content = Texto($"Usar como padrão de {Edicao.Identidade.Endereco} neste computador") };
        var imagem = new Image { MaxHeight = CartaoInstitucional.AlturaCartao, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform };
        escolha.SelectionChanged += async (_, _) =>
        {
            var atual = escolha.SelectedIndex;
            imagem.Source = null;
            if (atual < 0) return;
            var cartao = cartoes[atual];
            padrao.IsEnabled = cartao?.Pronto != true || ReferenceEquals(cartao, assinatura);
            if (!padrao.IsEnabled) padrao.IsChecked = false;
            descricao.Text = cartao?.Texto ?? "A mensagem será enviada sem assinatura visual.";
            if (cartao == null) return;
            try
            {
                using var abrir = cartao.Imagem != null ? await CartoesInstitucionais.AbrirAsync(Servicos.Cofre, cartao, vida.Token) : null;
                var original = abrir ?? Edicao.Arquivos.Find(f => f.Imagem && cartao.Pertence(f.Cid));
                using var fluxo = original?.AbrirLeitura() ?? (cartao.Imagens.FirstOrDefault() is { } i ?
                    new MemoryStream(i.Dados, writable: false) : null);
                if (fluxo == null) return;
                var previa = new BitmapImage();
                if (original != null && CartoesInstitucionais.DimensoesPng(original) is { } dimensoes)
                    imagem.MaxWidth = CartaoInstitucional.Medida(dimensoes.Largura, dimensoes.Altura).Largura;
                else
                {
                    imagem.MaxWidth = 380;
                    previa.DecodePixelWidth = 440;
                }
                using var entrada = fluxo.AsRandomAccessStream();
                await previa.SetSourceAsync(entrada);
                if (escolha.SelectedIndex == atual) imagem.Source = previa;
            }
            catch (Exception) { if (escolha.SelectedIndex == atual) descricao.Text = "Não foi possível abrir a prévia."; }
        };
        escolha.SelectedIndex = indice;
        var conteudo = new StackPanel { Spacing = 10,
            Children = { escolha, imagem, descricao, padrao,
                Texto("A assinatura aparece antes do histórico. Importe um cartão PNG ou o pacote ZIP do kit. A assinatura digital usa S/MIME ou OpenPGP.") } };
        var pedido = await PerguntarAsync("Assinatura visual", new ScrollViewer { Content = conteudo, MaxHeight = 420 },
            "Aplicar", "Voltar", "Importar");
        CartaoInstitucional? selecionado;
        bool usarComoPadrao;
        if (pedido == ContentDialogResult.Secondary)
        {
            var caminho = await EscolherArquivoDeAssinaturaAsync();
            if (caminho == null) return false;
            if (Path.GetExtension(caminho).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                await ImportarPacoteAsync(caminho);
                return true;
            }
            var analista = new TextBox { Header = "Nome do analista", MaxLength = 256, Text = nome ?? "" };
            var alternativa = new TextBox { Header = "Texto alternativo do cartão", MaxLength = 4096,
                MinHeight = 96, MaxHeight = 240, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
                Text = string.Join('\n', new[] { nome, profissional?.Cargo(), Edicao.Identidade.Endereco }.Where(s => !string.IsNullOrWhiteSpace(s))) };
            var usar = new CheckBox { Content = Texto($"Usar como padrão de {Edicao.Identidade.Endereco} neste computador") };
            if (await PerguntarAsync("Importar cartão", new StackPanel { Spacing = 8, Children = { analista, alternativa, usar } },
                "Importar") != ContentDialogResult.Primary) return false;
            await using var png = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous);
            if (png.Length > 2 * 1024 * 1024) throw new AvisoComposicao("Escolha um cartão PNG de até 2 MiB.");
            var bytes = new byte[(int)png.Length];
            await png.ReadExactlyAsync(bytes, vida.Token);
            selecionado = await CartoesInstitucionais.GuardarAsync(Servicos.Cofre, analista.Text, alternativa.Text, bytes, vida.Token);
            usarComoPadrao = usar.IsChecked == true;
        }
        else if (pedido == ContentDialogResult.Primary && escolha.SelectedIndex >= 0 &&
            (escolha.SelectedIndex != indice || padrao.IsChecked == true || Edicao.AvisoAssinatura != null))
        {
            selecionado = cartoes[escolha.SelectedIndex];
            usarComoPadrao = padrao.IsChecked == true;
        }
        else return false;
        bool identidade = selecionado != null && ReferenceEquals(selecionado, assinatura);
        var ct = IniciarOperacao("Preparando assinatura…");
        ArquivoDaMensagem? arquivo = null;
        try
        {
            arquivo = selecionado == null ? null : await CartoesInstitucionais.AbrirAsync(Servicos.Cofre, selecionado, ct);
            if (usarComoPadrao)
                await PadraoDeAssinatura.SalvarAsync(Servicos.Cofre, Edicao.Conta, Edicao.Identidade,
                    selecionado, identidade, ct);
            Edicao.DefinirAssinatura(selecionado, arquivo, herdada: usarComoPadrao || identidade);
            arquivo = null;
            await AtualizarAssinaturaAsync();
            if (Edicao.AvisoAssinatura != null) Avisar(Edicao.AvisoAssinatura);
            else Aviso.IsOpen = false;
        }
        finally
        {
            arquivo?.Dispose();
            FinalizarOperacao();
        }
        AtualizarRodape();
        Alterar();
        return false;
    }

    async Task ExibirCitacaoAsync()
    {
        if (Edicao.Citacao == null) return;
        var citacao = Texto(Edicao.Citacao.Texto);
        citacao.IsTextSelectionEnabled = true;
        if (await PerguntarAsync("Histórico citado", new ScrollViewer { Content = citacao, MaxHeight = 410 },
            "Remover", "Manter") != ContentDialogResult.Primary) return;
        RemoverCitacao();
    }

    void RemoverCitacao()
    {
        Edicao.Citacao = null;
        // No modo simples as imagens da citação estavam na faixa de anexos.
        if (Edicao.Simples) AtualizarAnexos();
        AtualizarRodape();
        Alterar();
    }
}
