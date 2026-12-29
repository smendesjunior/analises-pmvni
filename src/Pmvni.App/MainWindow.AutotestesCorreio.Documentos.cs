using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Pmvni.App.Correio.Composicao;
using Pmvni.Composicao.Web;
using Pmvni.Correio.Composicao;
using Pmvni.Correio;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    async Task ConferirVisoresEmailAsync()
    {
        if (!Autoteste.Ativo || LaboratorioEmail.CarregarSeAutoteste() is not { } lab)
            throw new InvalidOperationException("Visores fora do laboratório.");
        await MudarModuloAsync(Modulo.Correio);
        var pagina = await AguardarPaginaAsync();
        var central = await CentralAsync();
        var sessao = central.Sessao("ana");
        var ct = vidaCorreio.Token;
        var entrada = await sessao.PaginaAsync("INBOX", null, 75, ct);
        if (sessao.Conta.Endereco != lab.Contas[0] || entrada.Total is not (>= 64 and <= 300))
            throw new InvalidOperationException("Amostra inválida.");
        var original = entrada.Itens.Single(m => m.MessageId == "parecer@laboratorio.invalid");
        var pasta = Directory.CreateDirectory(Path.Combine(PastaDados.Raiz, "visores-" + Guid.NewGuid().ToString("N"))).FullName;
        await ConferirAnexosDaEscritaAsync(central, original, pasta, ct);
        await ConferirDocumentosDoCorreioAsync(central, pagina, original, pasta, ct);
    }

    // Apenas no cenário sintético correio-documentos. O painel exercita a seleção real
    // de anexos, sem salvar no IMAP, enviar e-mail ou alterar a conta do laboratório.
    async Task ConferirAnexosDaEscritaAsync(CentralCorreio central, Resumo original, string pasta, CancellationToken ct)
    {
        var remoto = central.Sessao("ana");
        if (!Autoteste.Ativo || LaboratorioEmail.CarregarSeAutoteste() is not { } lab ||
            remoto.Conta.Endereco != lab.Contas[0] || original.MessageId != "parecer@laboratorio.invalid" ||
            original.Chave.ContaId != "ana") throw new InvalidOperationException("Composição fora do ensaio.");

        async Task<string> CopiarAsync(string nome)
        {
            var caminho = Path.Combine(pasta, nome);
            await using var saida = new FileStream(caminho, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await remoto.SalvarAnexoAsync(original.Chave, original.Anexos.Single(a => a.Nome == nome).Parte, saida, ct);
            return caminho;
        }

        var pdf = await CopiarAsync("parecer.pdf");
        var png = await CopiarAsync("croqui.png");
        var homonimo = Path.Combine(Directory.CreateDirectory(Path.Combine(pasta, "revisao")).FullName, "parecer.pdf");
        File.Copy(pdf, homonimo);
        var lote = Path.Combine(pasta, "lote.png");
        File.Copy(png, lote);
        await File.AppendAllTextAsync(homonimo, "\n", ct);
        uint revisao = 0;
        var local = ComposicaoEmail(central).Servicos with
        {
            SalvarRascunhoAsync = (id, _, _, _, _) => Task.FromResult(new Chave(id, "Ensaio", 1, ++revisao)),
            ProtegerAsync = (_, _, _, _) => Task.CompletedTask,
            ApagarAsync = (_, _, _) => Task.CompletedTask,
            EnviarAsync = (_, _, _, _, _) => throw new InvalidOperationException("Envio fora do ensaio.")
        };
        using var sessao = new SessaoDeEscrita(local, new MensagemEmEdicao(remoto.Conta)
        {
            Assunto = "Processo 3210/2026 · Parecer e croqui", Para = lab.Contas[1]
        });
        var remetente = sessao.Edicao.Identidade;
        var assinatura = new CartaoInstitucional("Ana Ribeiro", "Ana Ribeiro\nEquipe de projetos");
        await PadraoDeAssinatura.SalvarAsync(local.Cofre, remoto.Conta, remetente, assinatura, false, ct);
        await sessao.Edicao.SelecionarRemetenteAsync(local.Cofre, remetente, null, ct);
        var pedidosDeProcesso = new List<string>();
        var editor = new Compositor(this, local)
        {
            // A interação é nativa. O destino fica no laboratório, sem abrir processos da estação.
            AbrirProcesso = (assunto, token) =>
            {
                token.ThrowIfCancellationRequested();
                pedidosDeProcesso.Add(assunto);
                return Task.FromResult(true);
            }
        };
        var painel = new PainelDeEscrita(editor, sessao, false, new())
            { MaxWidth = 1100, MaxHeight = 640, RequestedTheme = ElementTheme.Light };
        async Task AguardarAsync(Func<bool> condicao, string erro)
        {
            for (int i = 0; i < 160; i++)
            {
                if (condicao()) return;
                await Task.Delay(50, ct);
            }
            throw new InvalidOperationException(erro);
        }
        static void Acionar(Button botao) => ((IInvokeProvider)new ButtonAutomationPeer(botao)).Invoke();
        static Button Remover(Border cartao) => NosDe(cartao).OfType<Button>().Single();
        static Image? Imagem(Border cartao) =>
            cartao.Child is Grid item && item.Children[0] is Border { Child: Grid previa }
                ? previa.Children.OfType<Image>().SingleOrDefault() : null;
        ContentDialog? dialogo = null;
        try
        {
            await painel.PreencherAsync(ct);
            var documento = ((RichEditBox)painel.FindName("Corpo")).Document;
            documento.GetText(Microsoft.UI.Text.TextGetOptions.None, out var inicial);
            if (!inicial.Contains("Ana Ribeiro") || documento.Selection.StartPosition != 0 ||
                documento.Selection.EndPosition != 0 || sessao.Alterada)
                throw new InvalidOperationException("A assinatura padrão não abriu no corpo com o cursor acima dela.");
            await painel.AnexarAsync([pdf, png, homonimo], false);
            using var impedirPdf = File.Open(pdf, FileMode.Open, FileAccess.Read, FileShare.None);
            using var impedirPng = File.Open(png, FileMode.Open, FileAccess.Read, FileShare.None);
            using var impedirOutro = File.Open(homonimo, FileMode.Open, FileAccess.Read, FileShare.None);
            Grid.SetColumnSpan(painel, Raiz.ColumnDefinitions.Count);
            Grid.SetRowSpan(painel, Math.Max(1, Raiz.RowDefinitions.Count));
            Raiz.Children.Add(painel);
            var lista = (ListView)painel.FindName("Anexos");
            var cartoes = lista.Items.Cast<Border>().ToArray();
            if (cartoes.Length != 3) throw new InvalidOperationException("Faltam os anexos do ensaio.");
            Raiz.UpdateLayout();
            await AguardarAsync(() => painel.IsLoaded && painel.ActualWidth > 0, "A janela de escrita não abriu.");
            var de = (Border)painel.FindName("Remetente");
            var para = (AutoSuggestBox)painel.FindName("Para");
            if (de.Parent != para.Parent || de.ActualHeight <= 0 || Grid.GetRow(de) + 1 != Grid.GetRow(para) ||
                Grid.GetColumn(de) != Grid.GetColumn(para))
                throw new InvalidOperationException("O remetente ficou fora do grupo de destinatários.");
            documento.Selection.TypeText("Olá, Beatriz.\r\rSeguem as duas versões do parecer e o croqui para conferência.");
            for (int i = 0; i < cartoes.Length; i++)
            {
                lista.ScrollIntoView(cartoes[i]);
                await AguardarAsync(() => Imagem(cartoes[i]) is { } imagem &&
                    (i == 1 && original.Anexos.Length < 6
                        ? imagem.Source is Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap { PixelWidth: 1, PixelHeight: 1 }
                        : MiniaturaDoEnsaio(imagem, i != 1)),
                    $"A miniatura {i + 1} não reproduziu o conteúdo da cópia protegida.");
                if (i != 1 && Imagem(cartoes[i])?.Tag is not Border
                    { Visibility: Visibility.Visible, Child: TextBlock { Text: "PDF" } })
                    throw new InvalidOperationException("A miniatura de página perdeu a identificação de PDF.");
                var botao = Remover(cartoes[i]);
                var arquivo = sessao.Edicao.Arquivos[i];
                if (AutomationProperties.GetPositionInSet(botao) != i + 1 ||
                    !AutomationProperties.GetName(botao).Contains($"{i + 1} · {arquivo.Tamanho:N0} bytes · {arquivo.Nome}"))
                    throw new InvalidOperationException("Faltam a posição, tamanho ou nome do anexo na automação.");
            }
            var assunto = (TextBox)painel.FindName("Assunto");
            var destino = (Grid)painel.FindName("DestinoAssunto");
            var textoOriginal = assunto.Text;
            await AguardarAsync(() => destino.Children.Count == 1 && destino.Visibility == Visibility.Visible,
                "Falta o processo do assunto na janela de escrita.");
            var abrir = (Button)destino.Children.Single();
            if (AutomationProperties.GetAutomationId(abrir) != "Correio.ProcessoAssunto" ||
                !AutomationProperties.GetName(abrir).Contains("3210/2026", StringComparison.Ordinal))
                throw new InvalidOperationException("O atalho não identifica o processo do assunto.");
            Acionar(abrir);
            await AguardarAsync(() => pedidosDeProcesso.Count > 0, "O processo do assunto não foi acionado.");
            if (pedidosDeProcesso.Single() != textoOriginal) throw new InvalidOperationException("O atalho abriu outro assunto.");
            assunto.Text = "Informação sem protocolo";
            await AguardarAsync(() => destino.Children.Count == 0 && destino.Visibility == Visibility.Collapsed,
                "A troca de assunto conservou o processo anterior.");
            assunto.Text = textoOriginal;
            await AguardarAsync(() => destino.Children.Count == 1 && destino.Visibility == Visibility.Visible,
                "O processo não voltou com o assunto.");
            await Task.Delay(180, ct);
            var cc = (Button)painel.FindName("MostrarCc");
            var cco = (Button)painel.FindName("MostrarCco");
            if (destino.Children.Single() is not Button { Content: Border selo } || cc.ActualHeight <= 0 ||
                Math.Abs(cc.ActualWidth - cco.ActualWidth) > 1 || Math.Abs(cc.ActualHeight - cco.ActualHeight) > 1 ||
                Math.Abs(cc.ActualHeight - selo.ActualHeight) > 1 || Math.Abs(selo.CornerRadius.TopLeft * 2 - selo.ActualHeight) > 1)
                throw new InvalidOperationException("As cápsulas de cópia e do número de processo perderam o alinhamento.");
            await CapturaXaml.CapturarXamlAsync(painel, Path.Combine(pasta, "novo-email-claro.png"));
            if (!await sessao.SalvarAsync(ct))
                throw new InvalidOperationException("Não foi possível salvar o rascunho com a assinatura.");
            var corpoSalvo = sessao.Edicao.Corpo.Texto;
            if (!corpoSalvo.StartsWith("Olá, Beatriz.") || corpoSalvo.Contains("Ana Ribeiro"))
                throw new InvalidOperationException($"Corpo separado da assinatura incorretamente ({corpoSalvo.Length} caracteres).");
            if (sessao.Edicao.Assinatura?.Texto != assinatura.Texto)
                throw new InvalidOperationException($"Assinatura alterada ao escrever acima ({sessao.Edicao.Assinatura?.Texto.Length} em vez de {assinatura.Texto.Length}).");
            using (var salvo = sessao.Edicao.Montar(true))
            {
                if (salvo.TextBody?.Split("Ana Ribeiro").Length != 2 || salvo.HtmlBody?.Split("Ana Ribeiro").Length != 2)
                    throw new InvalidOperationException("A assinatura foi omitida ou duplicada no rascunho.");
            }
            painel.RequestedTheme = ElementTheme.Dark;
            await Task.Delay(300, ct);
            await CapturaXaml.CapturarXamlAsync(painel, Path.Combine(pasta, "novo-email-escuro.png"));
            // Troque a conta pelo ComboBox real. O transporte local acima só
            // emite chaves sintéticas e rejeita qualquer submissão ao SMTP.
            var seletor = (ComboBox)painel.FindName("De");
            var anexosOriginais = sessao.Edicao.Anexos.ToArray();
            foreach (var conta in new[] { central.Sessao("bia").Conta, remoto.Conta })
            {
                var idAnterior = sessao.Edicao.Id;
                seletor.SelectedItem = seletor.Items.Cast<string>().Single(i => i.StartsWith(conta.Endereco + " ·"));
                await AguardarAsync(() => !painel.Ocupado && sessao.Edicao.Conta.Id == conta.Id,
                    "O seletor De não aplicou a conta de envio escolhida.");
                var rodape = conta.Id == "ana" ? assinatura.Texto : conta.Identidades[0].Assinatura;
                documento.GetText(Microsoft.UI.Text.TextGetOptions.None, out var exibido);
                if (!exibido.ReplaceLineEndings("\n").Contains(rodape) ||
                    conta.Id != "ana" && exibido.Contains("Ana Ribeiro") ||
                    sessao.Edicao.Id == idAnterior || !await sessao.SalvarAsync(ct) ||
                    sessao.Edicao.Rascunho?.ContaId != conta.Id || sessao.Edicao.Assunto != textoOriginal ||
                    sessao.Edicao.Para != lab.Contas[1] || sessao.Edicao.Corpo.Texto != corpoSalvo ||
                    !sessao.Edicao.Anexos.SequenceEqual(anexosOriginais))
                    throw new InvalidOperationException("A troca de conta perdeu a assinatura ou os dados da mensagem.");
                using var copia = sessao.Edicao.Montar(true);
                if (copia.From.Mailboxes.Single().Address != conta.Endereco ||
                    copia.TextBody?.ReplaceLineEndings("\n").Split(rodape).Length != 2)
                    throw new InvalidOperationException("O rascunho não corresponde ao remetente escolhido.");
            }
            ((InfoBar)painel.FindName("Aviso")).IsOpen = false;
            // Remover pelo próprio cartão e depois pela conferência, nos dois
            // sentidos. A posição não basta para identificar um clique atrasado.
            var removerOutro = Remover(cartoes[2]);
            Acionar(removerOutro);
            await AguardarAsync(() => lista.Items.Count == 2, "A remoção por cartão não foi aplicada.");
            if (!ReferenceEquals(cartoes[0].Tag, sessao.Edicao.Arquivos[0]) ||
                sessao.Edicao.Arquivos[0].Tamanho != impedirPdf.Length || Imagem(cartoes[2]) != null)
                throw new InvalidOperationException("O cartão do segundo PDF removeu o primeiro.");
            impedirOutro.Dispose();
            await painel.AnexarAsync([homonimo], false);
            using var conferirOutro = File.Open(homonimo, FileMode.Open, FileAccess.Read, FileShare.None);
            cartoes[2] = (Border)lista.Items[2];
            await AguardarAsync(() => NosDe(cartoes[2]).OfType<Button>().Any(),
                "O cartão reposto não apresentou o botão de remoção.");
            if (ReferenceEquals(Remover(cartoes[2]), removerOutro) || !ReferenceEquals(cartoes[0], lista.Items[0]) ||
                !ReferenceEquals(cartoes[1], lista.Items[1]))
                throw new InvalidOperationException("A reposição de um anexo trocou cartões.");
            var resumo = (Button)painel.FindName("ConferirArquivos");
            resumo.Focus(FocusState.Keyboard);
            Acionar(resumo);
            dialogo = await EsperarDialogoAsync() ?? throw new InvalidOperationException("A conferência não abriu.");
            // A abertura do popup antecede a criação dos controles na árvore visual.
            await AguardarAsync(() => dialogo.IsLoaded && NosDe(dialogo).OfType<ListView>().Any() &&
                NosDe(dialogo).OfType<Button>().Any(b => b.Name == "PrimaryButton"),
                "A conferência de anexos não apresentou a lista e o botão de confirmação.");
            var escolha = NosDe(dialogo).OfType<ListView>().Single();
            if (escolha.Items.Count != 3 || escolha.Items.Select(o => o.ToString()).Distinct().Count() != 3 ||
                escolha.Items.Where((o, i) => o.ToString() != $"{i + 1} · {sessao.Edicao.Arquivos[i].Tamanho:N0} bytes · {sessao.Edicao.Arquivos[i].Nome}").Any())
                throw new InvalidOperationException("O diálogo não distinguiu anexos homônimos.");
            escolha.SelectedIndex = 0;
            await Task.Delay(250, ct);
            await CapturaXaml.CapturarXamlAsync(dialogo, Path.Combine(pasta, "remocao-homonimos.png"));
            Acionar(NosDe(dialogo).OfType<Button>().First(b => b.Name == "PrimaryButton"));
            await AguardarAsync(() => lista.Items.Count == 2, "A remoção de um anexo não foi aplicada.");
            if (!ReferenceEquals(lista.Items[0], cartoes[1]) || !ReferenceEquals(lista.Items[1], cartoes[2]) ||
                !ReferenceEquals(sessao.Edicao.Arquivos[1], cartoes[2].Tag) || Imagem(cartoes[0]) != null ||
                AutomationProperties.GetPositionInSet(Remover(cartoes[2])) != 2)
                throw new InvalidOperationException("A remoção recriou cartões ou manteve a prévia retirada.");
            using var mime = sessao.Edicao.Montar(rascunho: true);
            var partes = mime.Attachments.OfType<MimeKit.MimePart>().ToArray();
            if (partes.Length != 2 || partes[0].FileName != "croqui.png" || partes[1].FileName != "parecer.pdf" ||
                partes[1].Content?.Stream?.Length != conferirOutro.Length)
                throw new InvalidOperationException("O MIME selecionou a versão incorreta do anexo.");
            var primeiro = Remover(cartoes[1]);
            var segundo = Remover(cartoes[2]);
            if (!primeiro.Focus(FocusState.Keyboard)) throw new InvalidOperationException("O anexo não recebeu o foco.");
            Acionar(primeiro);
            await AguardarAsync(() => lista.Items.Count == 1 && segundo.FocusState != FocusState.Unfocused,
                "A exclusão perdeu o foco do próximo anexo.");
            using var parar = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var pedido = PaginaCorreio.MiniaturaLocalAsync(sessao.Edicao.Arquivos[0], parar.Token);
            parar.Cancel();
            try { await pedido; throw new InvalidOperationException("A prévia não foi cancelada."); }
            catch (OperationCanceledException) when (parar.IsCancellationRequested) { }
            using var dados = new MemoryStream(new byte[32]);
            using var invalido = await ArquivoDaMensagem.CopiarAsync(local.Cofre, dados, "falha.png", "image/png", null, null, ct);
            if (await PaginaCorreio.MiniaturaLocalAsync(invalido, ct) != null)
                throw new InvalidOperationException("O formato inválido gerou uma prévia.");
            await using (var excesso = local.Cofre.Temporario())
            {
                excesso.SetLength(ICorreioRemoto.LimiteMiniatura + 1);
                using var grande = await ArquivoDaMensagem.CopiarAsync(local.Cofre, excesso, "grande.pdf", "application/pdf", null, null, ct);
                if (PaginaCorreio.AdmiteMiniatura(grande))
                    throw new InvalidOperationException("Um arquivo acima do limite entrou na fila de prévias.");
            }

            await painel.AnexarAsync(Enumerable.Repeat(lote, 24).ToArray(), false);
            var itens = lista.Items.Cast<Border>().ToArray();
            if (itens.Length != 25 || !ReferenceEquals(itens[0], cartoes[2]) ||
                !ReferenceEquals(segundo, Remover(itens[0]))) throw new InvalidOperationException("O lote recriou cartões.");
            // A faixa precisa receber as novas linhas antes de deslocá-las. Evite que
            // o foco de teclado no primeiro anexo faça o ScrollViewer voltar ao topo.
            resumo.Focus(FocusState.Keyboard);
            lista.UpdateLayout();
            await AguardarAsync(() => NosDe(lista).OfType<ScrollViewer>().Any(s => s.ScrollableHeight > 0) &&
                Imagem(itens[1])?.Source != null, "A faixa não recebeu a primeira linha do lote.");
            lista.ScrollIntoView(itens[^1]);
            await AguardarAsync(() => Imagem(itens[^1])?.Source != null && Imagem(itens[0]) == null,
                "A rolagem manteve prévias ocultas ou não carregou o último anexo.");
            foreach (var item in itens.Where(a => Imagem(a)?.Source != null))
            {
                var y = item.TransformToVisual(lista).TransformPoint(new()).Y;
                if (y + item.ActualHeight <= 0 || y >= lista.ActualHeight)
                    throw new InvalidOperationException("Um cartão fora da faixa manteve a miniatura.");
            }
            lista.ScrollIntoView(itens[0]);
            await Task.Delay(45, ct);
            painel.Desconectar();
            await Task.Delay(220, ct);
            if (lista.Items.Count > 0 || itens.Any(a => Imagem(a) != null || a.Tag != null))
                throw new InvalidOperationException("Anexos retidos ou recarregados após desconexão.");
        }
        finally
        {
            if (dialogo?.IsLoaded == true) dialogo.Hide();
            painel.Desconectar();
            Raiz.Children.Remove(painel);
            await PadraoDeAssinatura.SalvarAsync(local.Cofre, remoto.Conta, remetente, null, true, default);
            await new IndiceDeEdicao(local.Cofre).RemoverAsync(sessao.Edicao.Conta.Id, sessao.Edicao.Id);
        }
    }

    async Task<int> ConferirDocumentosDoCorreioAsync(CentralCorreio central, PaginaCorreio pagina,
        Resumo original, string pasta, CancellationToken ct)
    {
        if (!Autoteste.Ativo || LaboratorioEmail.CarregarSeAutoteste() == null || original.Chave.ContaId != "ana" ||
            original.MessageId != "parecer@laboratorio.invalid") throw new InvalidOperationException("Documento fora do ensaio.");
        var pdf = original.Anexos.Single(a => a.Nome == "parecer.pdf");
        var auxiliar = (Grid)pagina.FindName("Auxiliar");
        var lista = (ListView)pagina.FindName("Lista");
        void ConferirComandosDaMensagem(bool disponiveis, string etapa)
        {
            if (disponiveis && (lista.SelectedItem is not LinhaMensagemEmail linha || !linha.Conversa.Contem(original.Chave)))
                throw new InvalidOperationException($"A mensagem esperada não está selecionada {etapa}.");
            if (!disponiveis && auxiliar.Visibility != Visibility.Visible)
                throw new InvalidOperationException($"O visor não está visível {etapa}.");
            foreach (var id in new[] { ComandosApp.CorreioExcluir, ComandosApp.CorreioResponder, "correio.salvar" })
                if (pagina.Habilitado(id) != disponiveis || Faixa.Habilitado(id) != disponiveis)
                    throw new InvalidOperationException($"Estado incorreto do comando {id} {etapa}.");
        }
        await pagina.AbrirAlvoAsync(original.Chave);
        ConferirComandosDaMensagem(true, "antes de abrir a imagem");
        var (_, abrirImagem) = await ConferirAcoesCartaoAsync(pagina, original.Chave, ct);
        ((IInvokeProvider)new ButtonAutomationPeer(abrirImagem)).Invoke();
        for (int tentativa = 0; tentativa < 100 && !NosDe(auxiliar).OfType<Image>().Any(i => i.Source != null); tentativa++)
            await Task.Delay(80, ct);
        Raiz.UpdateLayout();
        if (!NosDe(auxiliar).OfType<Image>().Any(i => i.Source != null))
            throw new InvalidOperationException("O visor da imagem está vazio.");
        ConferirComandosDaMensagem(false, "no visor da imagem");
        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, "imagem.png"));
        if (original.Anexos.Count(a => a.Tipo.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) == 2)
        {
            async Task AcionarImagemAsync(string titulo, string contador)
            {
                Raiz.UpdateLayout();
                var botao = NosDe(auxiliar).OfType<Button>().Single(b => AutomationProperties.GetName(b) == titulo);
                var grupo = (FrameworkElement)botao.Parent;
                var posicao = botao.TransformToVisual(grupo).TransformPoint(new());
                if (!botao.IsEnabled || botao.ActualWidth <= 0 || botao.ActualHeight <= 0 ||
                    posicao.X + botao.ActualWidth > grupo.ActualWidth + 1 ||
                    posicao.Y + botao.ActualHeight > grupo.ActualHeight + 1)
                    throw new InvalidOperationException($"O botão {titulo} ficou fora da faixa do visor de imagens.");
                ((IInvokeProvider)new ButtonAutomationPeer(botao)).Invoke();
                for (int tentativa = 0; tentativa < 100; tentativa++)
                {
                    await Task.Delay(80, ct);
                    if (NosDe(auxiliar).OfType<TextBlock>().Any(t => t.Text == contador) &&
                        NosDe(auxiliar).OfType<Image>().Any(i => i.Source != null)) return;
                }
                throw new InvalidOperationException($"O botão {titulo} não exibiu a imagem {contador}.");
            }
            await AcionarImagemAsync("Próxima", "2 de 2");
            await AcionarImagemAsync("Anterior", "1 de 2");
        }
        await pagina.VoltarAsync();
        ConferirComandosDaMensagem(true, "ao voltar da imagem");
        await pagina.AbrirAnexoAsync(original, pdf);
        Raiz.UpdateLayout();
        var visor = NosDe(auxiliar).OfType<WebView2>().Single();
        if (visor.CoreWebView2 == null) await visor.EnsureCoreWebView2Async();
        var leitor = visor.CoreWebView2 ?? throw new InvalidOperationException("O leitor do PDF não iniciou.");
        if (leitor.Settings.AreHostObjectsAllowed || leitor.Settings.IsWebMessageEnabled)
            throw new InvalidOperationException("A leitura de PDF tem acesso ao aplicativo.");
        for (int i = 0; ; i++)
        {
            await Task.Delay(150, ct);
            if (Uri.TryCreate(leitor.Source, UriKind.Absolute, out var uri) && uri.Host.EndsWith(".pmvni.invalid") &&
                uri.AbsolutePath == "/leitura.html" && await leitor.ExecuteScriptAsync(
                    "(()=>{const c=document.querySelector('canvas');return !!c && !c.hidden && c.hasAttribute('aria-label') && Math.abs(c.clientWidth - document.querySelector('main').clientWidth + 14)<3})()") == "true")
                break;
            if (i < 100) continue;
            var medidas = await leitor.ExecuteScriptAsync(
                "(()=>{const c=document.querySelector('canvas');return [document.readyState,document.querySelector('main')?.clientWidth,c?.clientWidth,c?.hidden,document.querySelector('#estado')?.textContent]})()");
            throw new InvalidOperationException("O PDF não abriu ajustado à largura. " + medidas);
        }
        await Task.Delay(500, ct);
        ConferirComandosDaMensagem(false, "no visor do PDF");
        await using (var captura = File.Create(Path.Combine(pasta, "visor-pdf.png")))
            await leitor.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, captura.AsRandomAccessStream());
        await pagina.VoltarAsync();
        ConferirComandosDaMensagem(true, "ao voltar do PDF");

        var sessao = central.Sessao(original.Chave.ContaId);
        var raiz = Directory.CreateDirectory(Path.Combine(pasta, "processos")).FullName;
        await ConferirEscolhaDeDocumentosAsync(raiz, original.Chave.ContaId, ct);
        var processo = Directory.CreateDirectory(Path.Combine(raiz, "3210-2026 - Ensaio")).FullName;
        var destino = AnexosDoCorreio.CaminhoDaSubpasta(processo, "Documentos recebidos");
        Directory.CreateDirectory(destino);
        var arquivo = new ArquivoRecebido(pdf.Nome, (s, token) => sessao.SalvarAnexoAsync(original.Chave, pdf.Parte, s, token));
        async Task<ArquivoSalvo> SalvarAsync()
        {
            var resultado = await AnexosMunicipais.SalvarAsync(raiz, () => raiz, processo, destino, [arquivo], ct);
            var copia = resultado.Salvos.Single();
            if (resultado.Falhas.Count > 0 || !AnexosDoCorreio.Dentro(destino, copia.Caminho) ||
                !File.ReadAllBytes(copia.Caminho).AsSpan().StartsWith("%PDF-"u8))
                throw new InvalidOperationException("O PDF não foi salvo na subpasta.");
            return copia;
        }
        var intacto = await SalvarAsync();
        if (AnexosDoCorreio.Desfazer([intacto]).Apagados != 1 || File.Exists(intacto.Caminho))
            throw new InvalidOperationException("A cópia intacta não foi desfeita.");
        var editado = await SalvarAsync();
        var bytes = await File.ReadAllBytesAsync(editado.Caminho, ct);
        bytes[^1] ^= 1;
        await File.WriteAllBytesAsync(editado.Caminho, bytes, ct);
        File.SetLastWriteTimeUtc(editado.Caminho, editado.AlteradoUtc);
        var desfeito = AnexosDoCorreio.Desfazer([editado]);
        var preservado = await File.ReadAllBytesAsync(editado.Caminho, ct);
        if (desfeito.Apagados != 0 || !bytes.SequenceEqual(preservado))
            throw new InvalidOperationException("A revisão posterior com mesmo tamanho e data não foi preservada.");
        int esperado = 0;
        foreach (var conta in central.Ativas)
            foreach (var p in (await conta.PastasAsync(ct)).Where(p => p.Selecionavel))
                esperado += (await conta.PaginaAsync(p.Nome, null, 1, ct)).Total ?? throw new InvalidOperationException("Total ausente.");
        var historico = Path.Combine(pasta, "historico.pdf");
        int total = await Exportacao.ExportarAsync(central.Ativas, central.Cofre, historico, null, ct);
        if (total != esperado || total < 200 || new FileInfo(historico).Length < 5000)
            throw new InvalidOperationException($"Histórico incompleto. Exportadas {total} de {esperado} mensagens.");
        return total;
    }

    // O diálogo e a lista são os de produção. Apenas o seletor de arquivos do Windows recebe respostas fixas.
    async Task ConferirEscolhaDeDocumentosAsync(string raiz, string contaId, CancellationToken ct)
    {
        var pasta = Directory.CreateDirectory(Path.Combine(raiz, "4321-2026 - Laboratório"));
        var processo = new Processo(pasta.FullName, pasta.Name, 4321, 2026, "Laboratório");
        var projeto = pasta.CreateSubdirectory("PROJETO");
        var documentos = pasta.CreateSubdirectory("DOCUMENTOS");
        var escolhido = Path.Combine(documentos.FullName, "Memorial.txt");
        var ausente = Path.Combine(documentos.FullName, "Ausente.txt");
        var homonimo = Path.Combine(raiz, "Memorial.txt");
        await File.WriteAllTextAsync(Path.Combine(projeto.FullName, "Planta.txt"), "Projeto fictício", ct);
        await File.WriteAllTextAsync(escolhido, "Memorial fictício", ct);
        await File.WriteAllTextAsync(homonimo, "Outro memorial fictício", ct);

        IReadOnlyList<string>? resposta = null;
        int pedidos = 0;
        var tarefa = MostrarPreparoDeDocumentosAsync(Modulo.Processos, contaId, processo, null, () =>
        {
            pedidos++;
            return Task.FromResult<IReadOnlyList<string>?>(resposta);
        });
        var dialogo = await EsperarDialogoAsync();
        try
        {
            if (dialogo == null) throw new InvalidOperationException("A preparação de documentos não abriu.");
            // O Popup entra na árvore antes do fim da animação de entrada.
            // Use os controles realizados, inclusive o botão Cancelar do usuário.
            await Task.Delay(500, ct);
            dialogo.UpdateLayout();
            if (!dialogo.IsLoaded) throw new InvalidOperationException("A preparação de documentos não terminou de abrir.");
            T Campo<T>(string nome) where T : FrameworkElement => NosDe(dialogo).OfType<T>().Single(c =>
                AutomationProperties.GetAutomationId(c) == "Correio.Documentos." + nome);
            var lista = Campo<ListView>("Lista");
            var assunto = Campo<TextBox>("Assunto");
            var botao = Campo<Button>("Escolher");
            async Task EscolherAsync(params string[] caminhos)
            {
                int antes = pedidos;
                resposta = caminhos;
                ((IInvokeProvider)new ButtonAutomationPeer(botao)).Invoke();
                for (int i = 0; i < 50; i++)
                {
                    await Task.Delay(40, ct);
                    if (pedidos == antes + 1 && botao.IsEnabled) return;
                }
                throw new InvalidOperationException("O botão de escolha de arquivos não concluiu a seleção.");
            }

            if (lista.Items.Count != 2 || lista.SelectedItems.Count != 0 || dialogo.IsPrimaryButtonEnabled)
                throw new InvalidOperationException("Os dois documentos devem começar desmarcados.");
            var memorial = lista.Items[1];
            assunto.Text = "";
            await EscolherAsync(ausente);
            if (assunto.Text.Length != 0 || dialogo.IsPrimaryButtonEnabled || lista.SelectedItems.Count != 0)
                throw new InvalidOperationException("O arquivo inexistente gerou uma proposta de e-mail.");
            await EscolherAsync(ausente, escolhido, escolhido);
            if (lista.Items.Count != 2 || lista.SelectedItems.Count != 1 || !lista.SelectedItems.Contains(memorial) ||
                !dialogo.IsPrimaryButtonEnabled || assunto.Text != "Memorial")
                throw new InvalidOperationException("Escolher o memorial listado deve marcá-lo uma vez, sugerir o nome dele e liberar a revisão.");
            const string digitado = "Assunto escolhido pelo usuário";
            assunto.Text = digitado;
            await EscolherAsync(escolhido, homonimo);
            if (assunto.Text != digitado || lista.Items.Count != 3 || lista.SelectedItems.Count != 2 ||
                !lista.SelectedItems.Contains(memorial) || !lista.SelectedItems.Contains(lista.Items[2]) || !dialogo.IsPrimaryButtonEnabled)
                throw new InvalidOperationException("O assunto digitado e os dois memoriais de pastas distintas devem ser preservados.");
            var cancelar = NosDe(dialogo).OfType<Button>().Single(b => b.Name == "CloseButton");
            if (!cancelar.IsEnabled || !cancelar.IsLoaded)
                throw new InvalidOperationException("O botão Cancelar da preparação não ficou disponível.");
            ((IInvokeProvider)new ButtonAutomationPeer(cancelar)).Invoke();
            await tarefa.WaitAsync(TimeSpan.FromSeconds(5), ct);
        }
        finally
        {
            // Não ocultar uma falha da seleção com outro erro ao fechar.
            if (!tarefa.IsCompleted && dialogo?.IsLoaded == true) dialogo.Hide();
        }
    }
}
