using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    internal async Task ImprimirEmailAsync(CentralCorreio central, Chave chave, CancellationToken ct)
    {
        string pasta = CofreCorreio.PastaPrivada(Path.Combine(Path.GetTempPath(), "Pmvni.Impressao", Guid.NewGuid().ToString("N")));
        string arquivo = Path.Combine(pasta, "Mensagem.pdf");
        try
        {
            await Exportacao.ExportarAsync([central.Sessao(chave.ContaId)], central.Cofre, arquivo, null, ct, chave);
            ct.ThrowIfCancellationRequested();
            await AbrirJanelaImpressaoAsync(arquivo, "E-mail", pasta);
        }
        catch { ApagarPastaDeImpressao(pasta); throw; }
    }

    internal Task PrepararDocumentosAsync(Modulo origem, string? contaId = null) =>
        MostrarPreparoDeDocumentosAsync(origem, contaId, origem == Modulo.Processos ? processoEscolhido : null,
            origem == Modulo.Processos ? entradaEscolhida?.Caminho : null, filaDialogos.AbrirArquivosAsync);

    async Task MostrarPreparoDeDocumentosAsync(Modulo origem, string? contaId, Processo? processo, string? arquivoInicial,
        Func<Task<IReadOnlyList<string>?>> abrirArquivos)
    {
        CentralCorreio central;
        try { central = await CentralAsync(); }
        catch (CorreioEmUsoException e)
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Enviar por e-mail", e.Message);
            return;
        }
        var contas = central.Opcoes.Contas.Where(c => central.Ativa(c.Id)).ToList();
        if (contas.Count == 0)
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Conecte uma conta", "Abra E-mail e configure o acesso antes de preparar os documentos.");
            return;
        }
        var ct = vidaCorreio.Token;
        var conta = new ComboBox { Header = "Conta", ItemsSource = contas, HorizontalAlignment = HorizontalAlignment.Stretch,
            SelectedIndex = Math.Max(0, contas.FindIndex(c => c.Id == contaId)) };
        var assunto = new TextBox { Header = "Assunto" };
        var lista = new ListView { SelectionMode = ListViewSelectionMode.Multiple, MaxHeight = 275 };
        AutomationProperties.SetAutomationId(assunto, "Correio.Documentos.Assunto");
        AutomationProperties.SetAutomationId(lista, "Correio.Documentos.Lista");
        AutomationProperties.SetName(lista, "Arquivos para anexar");
        var documentos = new Dictionary<string, TextBlock>(StringComparer.OrdinalIgnoreCase);
        var escolher = new Button { Content = "Escolher outros arquivos…" };
        AutomationProperties.SetAutomationId(escolher, "Correio.Documentos.Escolher");
        IconeDeAcao.SetGlifo(escolher, Glifos.Anexar);
        bool Incluir(string caminho, string titulo, bool marcar)
        {
            if (!File.Exists(caminho)) return false;
            caminho = Path.GetFullPath(caminho);
            if (!documentos.TryGetValue(caminho, out var texto))
            {
                texto = new TextBlock { Text = titulo, Tag = caminho, TextTrimming = TextTrimming.CharacterEllipsis };
                ToolTipService.SetToolTip(texto, caminho);
                documentos.Add(caminho, texto);
                lista.Items.Add(texto);
            }
            if (marcar && !lista.SelectedItems.Contains(texto)) lista.SelectedItems.Add(texto);
            return true;
        }
        var painel = PaginaCorreio.Campos(conta, assunto,
            PaginaCorreio.Legenda("Marque os documentos que deseja anexar. Confira o remetente, os destinatários e a mensagem na próxima janela."), lista, escolher);
        var d = new ContentDialog { Title = "Preparar e-mail", XamlRoot = Raiz.XamlRoot, Content = painel,
            PrimaryButtonText = "Revisar e-mail", CloseButtonText = "Cancelar", IsPrimaryButtonEnabled = false };
        lista.SelectionChanged += (_, _) => d.IsPrimaryButtonEnabled = lista.SelectedItems.Count > 0;
        escolher.Click += async (_, _) =>
        {
            escolher.IsEnabled = false;
            try
            {
                if (await abrirArquivos() is not { } escolhidos) return;
                foreach (var caminho in escolhidos)
                    if (Incluir(caminho, Path.GetFileName(caminho), true) && assunto.Text.Length == 0)
                        assunto.Text = Path.GetFileNameWithoutExtension(caminho);
            }
            catch (Exception) { MostrarMensagem(InfoBarSeverity.Warning, "Arquivos", "Não foi possível abrir o seletor de documentos."); }
            finally { escolher.IsEnabled = true; }
        };
        string? temporaria = null;
        try
        {
            if (origem == Modulo.Relatorios && sessao?.Atual is { } relatorio)
            {
                var nome = relatorio.Dados.Processo is { } numero ? "Relatório " + NomeDeArquivo(numero) : "Relatório";
                temporaria = CofreCorreio.PastaPrivada(Path.Combine(Path.GetTempPath(), "Pmvni.Impressao", Guid.NewGuid().ToString("N")));
                var (ok, x, _, _) = await PrepararPdfDoRelatorioAsync(Path.Combine(temporaria, nome + ".pdf"), DestinoPdfRelatorio.Anexo);
                if (!ok || x == null) return;
                Incluir(x.CaminhoPdf, nome + ".pdf", true);
                assunto.Text = "Relatório · " + relatorio.Dados.Processo;
            }
            else if (origem == Modulo.Despachos && PdfDoDespachoParaImprimir() is { } despacho)
            {
                Incluir(despacho, Path.GetFileName(despacho), true);
                assunto.Text = Path.GetFileNameWithoutExtension(despacho);
            }
            else
            {
                if (processo == null)
                {
                    var forma = await filaDialogos.MostrarAsync(new ContentDialog { XamlRoot = Raiz.XamlRoot,
                        Title = "De onde vêm os documentos?", PrimaryButtonText = "Processo", SecondaryButtonText = "Outros arquivos",
                        CloseButtonText = "Cancelar", Content = "Escolha um processo para localizar os despachos, documentos e pranchas aprovadas, ou selecione arquivos avulsos." }, Glifos.Pasta);
                    if (forma == ContentDialogResult.None) return;
                    if (forma == ContentDialogResult.Primary)
                    {
                        processo = await EscolherProcessoCorreioAsync(await PastasDeProcessoAsync(), false);
                        if (processo == null) return;
                    }
                }
                if (processo != null)
                {
                    var detalhe = await Task.Run(() => Processos.Detalhar(processo, ct), ct);
                    assunto.Text = processo.Protocolo is { } protocolo ? "Processo " + protocolo : processo.NomePasta;
                    foreach (var caminho in detalhe.Despachos.SelectMany(p => p.Arquivos)
                        .Concat(detalhe.Projeto.Concat(detalhe.Documentos).Select(f => f.Caminho)))
                    {
                        if (!AnexosDoCorreio.Dentro(processo.Pasta, caminho)) continue;
                        Incluir(caminho, Path.GetRelativePath(processo.Pasta, caminho),
                            string.Equals(arquivoInicial, caminho, StringComparison.OrdinalIgnoreCase));
                    }
                    if (detalhe.Avisos.Count > 0) painel.Children.Add(PaginaCorreio.Legenda("Alguns arquivos não puderam ser listados. Confira os anexos antes de enviar."));
                }
            }
            if (await filaDialogos.MostrarAsync(d, Glifos.Despacho) != ContentDialogResult.Primary || conta.SelectedItem is not Conta c) return;
            var arquivos = lista.SelectedItems.OfType<TextBlock>().Select(t => (string)t.Tag).ToList();
            if (arquivos.Count == 0) return;
            await ComposicaoEmail(central).NovaAsync(c.Id, assunto.Text.Trim(), arquivos, ct: ct);
        }
        finally { if (temporaria != null) ApagarPastaDeImpressao(temporaria); }
    }
}
