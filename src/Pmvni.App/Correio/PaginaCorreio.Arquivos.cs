using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;
using Pmvni.App.Correio.Agenda;
using Pmvni.App.Correio.Composicao;
using MimeKit;
using Pmvni.Correio.Composicao;
using Pmvni.Revisao;
using Windows.ApplicationModel.DataTransfer;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    Task PrepararEmailAsync() => ((MainWindow)janela).PrepararDocumentosAsync(Modulo.Correio, ContaId);

    internal Task ProcessoAsync(Resumo m, IReadOnlyList<AnexoRemoto>? anexos) => TrabalharAsync(async ct =>
    {
        var verificada = await ConferirAsync(m, ct);
        if (anexos != null && anexos.Any(anexo => !verificada.Anexos.Contains(anexo)))
            throw new InvalidOperationException("A lista de anexos mudou. Atualize a mensagem.");
        var transferencias = anexos?.Select(a => new ArquivoRecebido(a.Nome, (fluxo, cancelar) =>
            Sessao(m.Chave).SalvarAnexoAsync(m.Chave, a.Parte, fluxo, cancelar))).ToArray();
        await processo(verificada.Assunto, transferencias, ct);
    });

    internal async Task EscolherAnexosAsync(Resumo m)
    {
        if (m.Anexos.Length <= 1)
        {
            if (m.Anexos.Length == 1) await ProcessoAsync(m, m.Anexos);
            return;
        }
        var lista = new ListView { MaxHeight = 300, SelectionMode = ListViewSelectionMode.Multiple };
        var ordinais = EstiloEmailAnexos.Ordinais(m);
        foreach (var anexo in m.Anexos)
        {
            var rotulo = ordinais.TryGetValue(anexo.Parte, out var ordem) ? $"{anexo.Nome} · {ordem}" : anexo.Nome;
            var nome = new TextBlock { Text = rotulo, TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetName(nome, rotulo);
            ToolTipService.SetToolTip(nome, $"{anexo.Tipo} · seção {anexo.Parte}");
            lista.Items.Add(nome);
        }
        var cabecalho = new Grid { ColumnSpacing = 8 };
        cabecalho.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        cabecalho.ColumnDefinitions.Add(new());
        if (AnexosDoCorreio.DoAssunto(m.Assunto) is { } protocolo)
            cabecalho.Children.Add(CoresEmail.Protocolo(protocolo.Numero, protocolo.Ano));
        var assunto = Legenda(m.Assunto);
        assunto.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(assunto, 1);
        cabecalho.Children.Add(assunto);
        var d = new ContentDialog { Title = "Salvar no processo", XamlRoot = XamlRoot, Content = Campos(cabecalho, lista),
            IsPrimaryButtonEnabled = false, PrimaryButtonText = "Selecionados", SecondaryButtonText = "Todos", CloseButtonText = "Cancelar" };
        lista.SelectionChanged += (_, _) => d.IsPrimaryButtonEnabled = lista.SelectedItems.Count > 0;
        var resposta = await dialogos.MostrarAsync(d, Glifos.Pasta);
        if (resposta == ContentDialogResult.None) return;
        await ProcessoAsync(m, resposta == ContentDialogResult.Secondary ? m.Anexos :
            lista.SelectedItems.Select(i => m.Anexos[lista.Items.IndexOf(i)]).ToArray());
    }

    internal void MenuAnexo(FrameworkElement elemento, Resumo m, AnexoRemoto a, RightTappedRoutedEventArgs? e = null)
    {
        var menu = new MenuFlyout();
        if (Imagem(a) || Pdf(a)) menu.Items.Add(Item("Abrir em aba", Glifos.Visualizar, () => AbrirAnexoAsync(m, a)));
        menu.Items.Add(Item("Salvar como…", Glifos.SalvarComo, () => SalvarAnexoAsync(m, a)));
        menu.Items.Add(Item("Salvar no processo", Glifos.Pasta, () => ProcessoAsync(m, [a])));
        if (m.Anexos.Length > 1) menu.Items.Add(Item("Escolher vários", Glifos.SelecionarTudo, () => EscolherAnexosAsync(m)));
        if (Importavel(a)) menu.Items.Add(Item("Revisar e importar", Glifos.Importar, () => ImportarAnexoAsync(m, a)));
        MostrarMenu(menu, elemento, e);
    }

    static bool Importavel(AnexoRemoto a) => Path.GetExtension(a.Nome).ToLowerInvariant() is ".ics" or ".vcf" or ".eml" or ".csv";
    static bool Imagem(AnexoRemoto a) => a.Tipo is "image/jpeg" or "image/png" or "image/gif" or "image/bmp" or "image/webp" ||
        Path.GetExtension(a.Nome).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp";
    static bool Pdf(AnexoRemoto a) => a.Tipo == "application/pdf" || a.Nome.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

    async Task ImportarAnexoAsync(Resumo m, AnexoRemoto a)
    {
        await TrabalharAsync(async ct =>
        {
            await ConferirAsync(m, ct);
            await using var tmp = central.Cofre.Temporario();
            await Sessao(m.Chave).SalvarAnexoAsync(m.Chave, a.Parte, tmp, ct);
            tmp.Position = 0;
            if (a.Nome.EndsWith(".eml", StringComparison.OrdinalIgnoreCase)) await LerEmlAsync(tmp, ct);
            else
            {
                var agenda = new PainelAgenda(janela, central, compositor, s => Informar(s));
                await agenda.ImportarAsync(m.Chave.ContaId, AnexosDoCorreio.NomeDeArquivo(a.Nome), tmp, ct);
            }
        });
    }

    Task SalvarAnexoAsync(Resumo m, AnexoRemoto a) => TrabalharAsync(async ct =>
    {
        var atual = await ConferirAsync(m, ct);
        if (!atual.Anexos.Contains(a)) throw new InvalidOperationException("O anexo foi alterado. Atualize a mensagem.");
        await SalvarArquivoAsync(a.Nome, (s, token) => Sessao(m.Chave).SalvarAnexoAsync(m.Chave, a.Parte, s, token), ct);
    });

    async Task SalvarArquivoAsync(string nome, Func<Stream, CancellationToken, Task> escrever, CancellationToken ct)
    {
        var seguro = AnexosDoCorreio.NomeDeArquivo(nome);
        var extensao = Path.GetExtension(seguro);
        if (extensao.Length is < 2 or > 18 || extensao.Skip(1).Any(x => !char.IsAsciiLetterOrDigit(x)))
        {
            extensao = ".bin";
            seguro += extensao;
        }
        var caminho = await dialogos.SalvarArquivoAsync(seguro, extensao);
        if (string.IsNullOrEmpty(caminho)) return;
        ct.ThrowIfCancellationRequested();
        if (File.Exists(caminho)) throw new InvalidOperationException("Esse nome já existe. Escolha outro arquivo para preservar o anterior.");
        var temporario = Path.Combine(Path.GetDirectoryName(caminho)!, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await using (var destino = new FileStream(temporario, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                await escrever(destino, ct);
                await destino.FlushAsync(ct);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temporario, caminho, false);
            Informar("Arquivo salvo · " + Path.GetFileName(caminho), InfoBarSeverity.Success);
        }
        finally { if (File.Exists(temporario)) File.Delete(temporario); }
    }

    Task SalvarEmlAsync(Resumo m) => TrabalharAsync(async ct =>
    {
        await ConferirAsync(m, ct);
        var nome = string.IsNullOrWhiteSpace(m.Assunto) ? "Mensagem" : m.Assunto[..Math.Min(100, m.Assunto.Length)];
        await SalvarArquivoAsync(nome + ".eml", (s, token) => Sessao(m.Chave).OriginalAsync(m.Chave, s, token), ct);
    });

    Task AbrirEmlAsync() => TrabalharAsync(async ct =>
    {
        if (await dialogos.AbrirArquivoAsync(".eml") is not { } arquivo) return;
        await using var fluxo = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        await LerEmlAsync(fluxo, ct);
    });

    async Task LerEmlAsync(Stream fluxo, CancellationToken ct)
    {
        using var mime = await MimeMessage.LoadAsync(fluxo, MimeContentStorage.Source, ct);
        var dados = Campos(Legenda(mime.Subject ?? "(Sem assunto)", true), Legenda($"De {mime.From}\nPara {mime.To}\n{mime.Date.LocalDateTime:g}"));
        var texto = await Task.Run(() => CorpoMensagem.ExtrairTexto(mime), ct);
        dados.Children.Add(new TextBlock { Text = texto, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        foreach (var anexo in mime.Attachments.OfType<MimePart>())
            dados.Children.Add(Legenda("Anexo · " + (anexo.FileName ?? anexo.ContentType.MimeType)));
        var contas = Opcoes.Contas.Where(c => central.Ativa(c.Id)).ToArray();
        var escolher = Escolha("Importar para a conta", contas, -1);
        dados.Children.Add(escolher);
        if (await PerguntarAsync("Arquivo EML", dados, "Importar", "Fechar", Glifos.Despacho))
        {
            if (escolher.SelectedItem is not Conta selecionada) { Informar("Escolha uma conta para importar a mensagem."); return; }
            await ImportarMensagemAsync(selecionada, mime);
        }
    }

    Task DetalhesAsync(Resumo m, bool original = false) => TrabalharAsync(async ct =>
    {
        await ConferirAsync(m, ct);
        string texto;
        if (original)
        {
            await using var fluxo = central.Cofre.Temporario();
            await Sessao(m.Chave).OriginalAsync(m.Chave, fluxo, ct);
            fluxo.Position = 0;
            using var leitor = new StreamReader(fluxo, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
            const int limite = 512 * 1024;
            char[] buffer = new char[limite + 1];
            int n = await leitor.ReadBlockAsync(buffer.AsMemory(), ct);
            texto = new string(buffer, 0, Math.Min(n, limite)) + (n <= limite ? "" : "\n\nPrévia limitada. Salve o EML para ver o restante.");
        }
        else
        {
            var corpo = await Sessao(m.Chave).CorpoAsync(m.Chave, ct);
            texto = $"De {m.De}\nResposta para {m.ResponderPara}\nPara {m.Para}\nCc {m.Cc}\n" +
                $"Data {m.Data:g}\nConta {Sessao(m.Chave).Conta.Endereco}\nPasta {m.Chave.Pasta}\nUID {m.Chave.Uid}\n\n{corpo.Cabecalhos}";
        }
        var campo = new TextBlock { Text = texto, FontFamily = Tipografia.RegistroMono, FontSize = Tipografia.Legenda,
            TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        if (await PerguntarAsync(original ? "Original" : "Cabeçalhos da mensagem", campo, "Salvar EML", "Fechar"))
            await SalvarArquivoAsync("Mensagem.eml", (s, token) => Sessao(m.Chave).OriginalAsync(m.Chave, s, token), ct);
    });

    Task VerificarAssinaturaAsync(Resumo m) => TrabalharAsync(async ct =>
    {
        using var mime = await OriginalAsync(m, ct);
        bool pgp = SegurancaMime.OpenPgp(mime);
        if (!pgp && !SegurancaMime.Protegida(mime)) { Informar("A mensagem não possui proteção S/MIME ou OpenPGP reconhecida."); return; }
        var estado = pgp ? await OpenPgpMime.AbrirAsync(central.Cofre, m.Chave.ContaId, mime,
            (pedido, token) => AutorizacaoOpenPgp.PedirAsync(XamlRoot, pedido, token), ct) : await SegurancaMime.AbrirAsync(mime, ct);
        var texto = CorpoMensagem.ExtrairTexto(mime);
        var caixa = Campos(Legenda(estado, true), new TextBlock { Text = texto, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        var anexos = mime.Attachments.OfType<MimePart>().Where(p => p.Content != null).ToArray();
        var seletor = Escolha("Salvar um anexo", anexos.Select(a => a.FileName ?? "Anexo"), -1);
        if (anexos.Length > 0) caixa.Children.Add(seletor);
        if (await PerguntarAsync("Assinatura e criptografia", caixa, anexos.Length > 0 ? "Salvar anexo" : "", "Fechar", Glifos.Certificado) &&
            seletor.SelectedIndex >= 0)
        {
            var anexo = anexos[seletor.SelectedIndex];
            await SalvarArquivoAsync(anexo.FileName ?? "Anexo", (s, token) => anexo.Content!.DecodeToAsync(s, token), ct);
        }
    });

    Task CopiarTextoAsync(Resumo m) => TrabalharAsync(async ct =>
    {
        await ConferirAsync(m, ct);
        var corpo = await Sessao(m.Chave).CorpoAsync(m.Chave, ct);
        var pacote = new DataPackage();
        pacote.SetText(corpo.Texto);
        if (!Clipboard.SetContentWithOptions(pacote, new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false }))
        {
            Informar("O Windows não conseguiu copiar o texto. Tente novamente.", InfoBarSeverity.Warning);
            return;
        }
        Informar(corpo.Truncado ? "Copiado o trecho disponível. Salve o EML para preservar o original." : "Texto copiado.");
    });

    Task ImprimirAsync(Resumo m) => TrabalharAsync(async ct =>
    {
        await ConferirAsync(m, ct);
        await ((MainWindow)janela).ImprimirEmailAsync(central, m.Chave, ct);
    });

    Task ExportarAsync() => TrabalharAsync(async ct =>
    {
        if (Opcoes.Contas.Any(c => !central.Ativa(c.Id)))
            throw new InvalidOperationException("Autentique todas as contas antes de exportar o histórico completo.");
        if (!await ConfirmarAsync("Exportar todo o histórico em PDF?", "As mensagens de todas as pastas de " +
            $"{Opcoes.Contas.Length} conta(s) serão impressas em ordem cronológica, sem incorporar os anexos. A operação pode levar tempo.", "Exportar")) return;
        if (await dialogos.SalvarArquivoAsync("Histórico de e-mails.pdf", ".pdf") is not { } destino) return;
        if (File.Exists(destino)) throw new InvalidOperationException("Escolha um novo nome para o PDF.");
        var progresso = new Progress<ProgressoHistorico>(p =>
        {
            if (operacao?.Token == ct && Ativa) Situacao.Text = $"Exportando · {p.Pasta} · {p.Impressas} mensagens";
        });
        var contas = Opcoes.Contas.Select(c => central.Sessao(c.Id)).ToArray();
        var total = await Exportacao.ExportarAsync(contas, central.Cofre, destino, progresso, ct);
        Informar($"Histórico exportado. {total} mensagens em {Path.GetFileName(destino)}.", InfoBarSeverity.Success);
    });
}
