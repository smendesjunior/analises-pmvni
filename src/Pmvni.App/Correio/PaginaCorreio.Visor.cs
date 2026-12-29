using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;
using Windows.Graphics.Imaging;
namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    WebView2? leitorEmail;
    readonly List<Stream> leiturasAbertas = [];
    Image? foto;
    readonly SemaphoreSlim filaImagens = new(2);
    const string ParteHtml = ":html";

    void LiberarVisor()
    {
        if (foto != null) foto.Source = null;
        foto = null;
        var antigo = leitorEmail;
        leitorEmail = null;
        antigo?.Close();
        foreach (var arquivo in leiturasAbertas) arquivo.Dispose();
        leiturasAbertas.Clear();
    }

    AbaEmail NovaAbaAnexo(Resumo m, string nome, string parte) =>
        navegacao.Abrir(new(TipoAbaEmail.Anexo, nome, m.Chave.ContaId, m.Chave.Pasta, m.Chave, parte)
        { Origem = aba?.Tipo == TipoAbaEmail.Anexo ? aba.Origem : aba });

    static bool UsaVisor(AnexoRemoto a) => Pdf(a) || Imagem(a);

    internal static string AcaoAnexo(AnexoRemoto a) =>
        UsaVisor(a) ? "Abrir" : Importavel(a) ? "Revisar e importar" : "Salvar como";

    internal Task AbrirAnexoAsync(Resumo m, AnexoRemoto a)
    {
        if (!UsaVisor(a)) return Importavel(a) ? ImportarAnexoAsync(m, a) : SalvarAnexoAsync(m, a);
        return NavegarAsync(ct => ExibirAnexoAsync(NovaAbaAnexo(m, a.Nome, a.Parte), m, a, ct));
    }

    Button BotaoVisor(string titulo, string glifo, Func<Task> executar, bool simples = true)
    {
        var botao = Botao(titulo, glifo, executar, simples);
        // Mantenha a altura mínima do estilo quando o Windows ampliar o texto.
        botao.Height = double.NaN;
        return botao;
    }

    EstiloEmailFaixa PrepararVisor(AbaEmail a, string descricao, FrameworkElement conteudo)
    {
        aba = a;
        Titulo = a.Titulo;
        ResumoTopo = descricao;
        MontarAbas();
        Paineis.Visibility = Visibility.Collapsed;
        Auxiliar.Visibility = Visibility.Visible;
        var layout = new Grid { RowSpacing = 6 };
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        var barra = new EstiloEmailFaixa { Espaco = 6, Margin = new(6, 3, 6, 7) };
        barra.Children.Add(BotaoVisor("Voltar", Glifos.Voltar, VoltarAsync));
        // As ações quebram em linhas sem esconder o zoom na lateral nem ocupar todo o visor.
        layout.Children.Add(new ScrollViewer { Content = barra, MaxHeight = 4 * MotorInterface.Altura,
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Grid.SetRow(conteudo, 1);
        layout.Children.Add(conteudo);
        Auxiliar.Children.Add(layout);
        AutomationProperties.SetName(conteudo, a.Titulo);
        return barra;
    }

    async Task ExibirAnexoAsync(AbaEmail a, Resumo m, AnexoRemoto anexo, CancellationToken ct)
    {
        var atual = await ConferirAsync(m, ct);
        if (!atual.Anexos.Contains(anexo)) throw new InvalidOperationException("O anexo mudou. Atualize a mensagem.");
        ct.ThrowIfCancellationRequested();
        bool pdf = Pdf(anexo);
        var painel = new Grid();
        var barra = PrepararVisor(a, atual.Assunto, painel);
        if (Pmvni.Revisao.AnexosDoCorreio.DoAssunto(atual.Assunto) is { } protocolo)
        {
            var abrir = Botao("Abrir processo", "", () => ProcessoAsync(atual, null), true);
            CoresEmail.Processo(abrir, protocolo.Numero, protocolo.Ano);
            barra.Children.Add(abrir);
        }
        barra.Children.Add(BotaoVisor("Salvar no processo", Glifos.Pasta, () => ProcessoAsync(atual, [anexo]), simples: false));
        barra.Children.Add(BotaoVisor("Salvar como…", Glifos.SalvarComo, () => SalvarAnexoAsync(atual, anexo)));
        FileStream? tmp = central.Cofre.Temporario();
        try
        {
            await Sessao(m.Chave).SalvarAnexoAsync(m.Chave, anexo.Parte, tmp, ct);
            ct.ThrowIfCancellationRequested();
            tmp.Position = 0;
            if (pdf)
            {
                var arquivo = tmp;
                leiturasAbertas.Add(arquivo);
                tmp = null;
                await MostrarWebAsync(painel, arquivo, null, m, ct);
            }
            else await MostrarImagemAsync(painel, barra, tmp, atual, anexo, ct);
        }
        finally { tmp?.Dispose(); }
    }

    async Task MostrarImagemAsync(Grid painel, EstiloEmailFaixa barra, Stream arquivo, Resumo mensagem, AnexoRemoto anexo, CancellationToken ct)
    {
        var imagens = mensagem.Anexos.Where(Imagem).ToArray();
        int indice = Array.IndexOf(imagens, anexo);
        using var bytes = arquivo.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(bytes);
        ct.ThrowIfCancellationRequested();
        double fator = Math.Min(1, 2400d / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        var transformar = new BitmapTransform { ScaledWidth = (uint)Math.Max(1, decoder.PixelWidth * fator),
            ScaledHeight = (uint)Math.Max(1, decoder.PixelHeight * fator) };
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            transformar, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
        ct.ThrowIfCancellationRequested();
        var fonte = CopiarPixels(bitmap);
        ct.ThrowIfCancellationRequested();
        var imagem = foto = new Image { Source = fonte, Stretch = Stretch.Uniform };
        AutomationProperties.SetName(imagem, anexo.Nome);
        var area = new ScrollViewer { Content = imagem, ZoomMode = ZoomMode.Enabled, MinZoomFactor = 1, MaxZoomFactor = 10,
            HorizontalScrollMode = ScrollMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        area.SizeChanged += (_, e) =>
        {
            imagem.Width = Math.Max(1, e.NewSize.Width);
            imagem.Height = Math.Max(1, e.NewSize.Height);
        };
        Windows.Foundation.Point? inicio = null;
        double x = 0, y = 0;
        imagem.PointerPressed += (_, e) =>
        {
            var p = e.GetCurrentPoint(area);
            if (p.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse || !p.Properties.IsLeftButtonPressed) return;
            if (!imagem.CapturePointer(e.Pointer)) return;
            inicio = p.Position;
            (x, y) = (area.HorizontalOffset, area.VerticalOffset);
            e.Handled = true;
        };
        imagem.PointerMoved += (_, e) =>
        {
            if (inicio is not { } origem) return;
            var p = e.GetCurrentPoint(area).Position;
            area.ChangeView(x + origem.X - p.X, y + origem.Y - p.Y, null, true);
            e.Handled = true;
        };
        imagem.PointerReleased += (_, e) => { inicio = null; imagem.ReleasePointerCapture(e.Pointer); };
        imagem.PointerCaptureLost += (_, _) => inicio = null;
        painel.Children.Add(area);
        Task Zoom(float multiplicador)
        {
            var novoZoom = Math.Clamp(area.ZoomFactor * multiplicador, area.MinZoomFactor, area.MaxZoomFactor);
            var razao = novoZoom / area.ZoomFactor;
            area.ChangeView((area.HorizontalOffset + area.ViewportWidth / 2) * razao - area.ViewportWidth / 2,
                (area.VerticalOffset + area.ViewportHeight / 2) * razao - area.ViewportHeight / 2, novoZoom, true);
            return Task.CompletedTask;
        }
        if (imagens.Length > 1)
        {
            var passos = new EstiloEmailFaixa { Espaco = barra.Espaco };
            passos.Children.Add(BotaoVisor("Anterior", Glifos.Voltar, () => AbrirAnexoAsync(mensagem, imagens[(indice + imagens.Length - 1) % imagens.Length])));
            passos.Children.Add(new TextBlock { Text = $"{indice + 1} de {imagens.Length}", VerticalAlignment = VerticalAlignment.Center });
            passos.Children.Add(BotaoVisor("Próxima", Glifos.Avancar, () => AbrirAnexoAsync(mensagem, imagens[(indice + 1) % imagens.Length])));
            barra.Children.Add(passos);
        }
        barra.Children.Add(BotaoVisor("Reduzir", Glifos.Diminuir, () => Zoom(.8f)));
        barra.Children.Add(BotaoVisor("Ajustar", Glifos.Ajustar, () => Zoom(0)));
        barra.Children.Add(BotaoVisor("Ampliar", Glifos.Aumentar, () => Zoom(1.25f)));
    }

    internal Task ExibirHtmlAsync(Resumo m) => NavegarAsync(ct =>
        ExibirHtmlAsync(NovaAbaAnexo(m, "Mensagem formatada", ParteHtml), m, false, ct));

    async Task ExibirHtmlAsync(AbaEmail a, Resumo m, bool permitir, CancellationToken ct)
    {
        m = await ConferirAsync(m, ct);
        var corpo = await Sessao(m.Chave).CorpoAsync(m.Chave, ct);
        if (string.IsNullOrWhiteSpace(corpo.Html)) throw new InvalidOperationException("Esta mensagem não contém uma versão formatada.");
        var remetente = MimeKit.MailboxAddress.TryParse(m.De, out var endereco) ? endereco.Address : null;
        var chave = m.Chave.ContaId + "\n" + remetente;
        var autorizado = remetente != null && Opcoes.RemetentesComImagens.Contains(chave, StringComparer.OrdinalIgnoreCase);
        // Os comandos de autorização permanecem na barra. Não capture o corpo original com eles.
        static Task<LeituraFormatada> PrepararHtmlAsync(string html, string texto, AnexoRemoto[] anexos, bool externas, CancellationToken token) =>
            Task.Run(() => LeituraFormatada.Preparar(html, anexos, externas, texto), token);
        var leitura = await PrepararHtmlAsync(corpo.Html, corpo.Texto, m.PartesParaLeitura, permitir || autorizado, ct);
        ct.ThrowIfCancellationRequested();
        var painel = new Grid();
        var barra = PrepararVisor(a, m.Assunto, painel);
        if (corpo.Truncado)
            barra.Children.Add(Legenda("Prévia limitada. Salve o EML para consultar o original."));
        async Task Autorizar(bool sempre)
        {
            if (!await ConfirmarAsync(sempre ? "Permitir imagens deste remetente?" : "Carregar imagens externas?",
                (sempre ? remetente + " · " + Sessao(m.Chave).Conta.Endereco + "\nO endereço do remetente pode ser falsificado. " : "") +
                "O servidor da imagem pode identificar seu IP e registrar a leitura. Apenas imagens HTTPS compatíveis serão carregadas.", "Permitir") ||
                ct.IsCancellationRequested) return;
            if (sempre) await central.AlterarAsync(p => p with
                { RemetentesComImagens = p.RemetentesComImagens.Append(chave).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() }, ct);
            if (!ct.IsCancellationRequested) await NavegarAsync(t => ExibirHtmlAsync(a, m, true, t));
        }
        if (leitura.Bloqueadas > 0)
        {
            barra.Children.Add(Legenda($"Imagens bloqueadas · {leitura.Bloqueadas}"));
            if (leitura.PodeAutorizarExternas)
            {
                barra.Children.Add(BotaoVisor("Permitir uma vez", Glifos.Figuras, () => Autorizar(false)));
                if (remetente != null) barra.Children.Add(BotaoVisor("Permitir deste remetente", Glifos.Conta, () => Autorizar(true)));
            }
        }
        if (autorizado) barra.Children.Add(BotaoVisor("Rever permissões", Glifos.Figuras, RevisarImagensAsync));
        await MostrarWebAsync(painel, null, leitura, m, ct);
    }

    async Task RevisarImagensAsync()
    {
        var aceitos = Opcoes.RemetentesComImagens;
        var itens = new StackPanel { Spacing = 6 };
        itens.Children.Add(Legenda(aceitos.Length == 0 ? "Imagens externas estão bloqueadas para todos os remetentes." :
            "Selecione as permissões a retirar. As mudanças valem a partir da próxima leitura formatada."));
        foreach (var chave in aceitos)
        {
            var partes = chave.Split('\n');
            var conta = Opcoes.Contas.FirstOrDefault(c => c.Id == partes[0]);
            itens.Children.Add(new CheckBox { Content = Legenda(partes[^1] + " · " + (conta?.Endereco ?? "Conta inativa")), Tag = chave });
        }
        if (!await PerguntarAsync("Imagens externas", itens, aceitos.Length > 0 ? "Revogar selecionadas" : "OK", glifo: Glifos.Figuras)) return;
        var remover = itens.Children.OfType<CheckBox>().Where(b => b.IsChecked == true).Select(b => (string)b.Tag).ToHashSet();
        if (remover.Count > 0) await central.AlterarAsync(p => p with
            { RemetentesComImagens = p.RemetentesComImagens.Where(x => !remover.Contains(x)).ToArray() }, vida.Token);
    }
}
