using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Acompanhamento;

namespace Pmvni.App;

/// <summary>Modo --captura com PMVNI_CAPTURA_APENAS=editar-processo (desenvolvimento): abre "Editar processo" numa cópia da planilha de
/// PMVNI_CAPTURA_PLANILHA, grava o diálogo em PNG (claro e escuro, em dois tamanhos de janela) e um relato em JSON com o estado de cada
/// campo; depois muda Status, Aprovação e uma data, grava, relê a cópia do disco e reabre o diálogo para conferir a ida e a volta.</summary>
public sealed partial class MainWindow
{
    // --captura com PMVNI_CAPTURA_APENAS=acompanhamento e a planilha fictícia dos testes.
    async Task ConferirListaAcompanhamentoAsync(string pasta)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR")) ||
            Environment.GetEnvironmentVariable("PMVNI_CAPTURA_PLANILHA") is not { Length: > 0 } xlsx || !File.Exists(xlsx))
            throw new InvalidOperationException("Informe o perfil e a planilha de teste.");
        var copia = Path.Combine(pasta, "lista-acompanhamento.xlsx");
        File.Copy(xlsx, ArquivoGerado.Caminho(copia), true);
        ajustes.PlanilhaAcompanhamento = copia;
        ajustes.PlanilhaAba = null;
        ajustes.AcompanhamentoDetectar = false;
        ajustes.PastaProcessos = Path.Combine(pasta, "processos");
        await MudarModuloAsync(Modulo.Acompanhamento);
        await EntrarNoAcompanhamentoAsync();
        if (planilha is not { Linhas.Count: > 0 } p) throw new InvalidOperationException("A amostra deve ter processos.");
        if (!ColunasVisiveis.Take(8).Select(c => c.Chave).SequenceEqual(Planilha.ColunasIniciais))
            throw new InvalidOperationException("Confira as oito primeiras colunas, inclusive Recebido sem dados.");

        // Mesma amostra, tema e dimensões em cada medição. O teste verifica a quantidade de controles,
        // sem impor um limite de tempo que dependa da máquina em uso.
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1366, 768));
        Raiz.RequestedTheme = ElementTheme.Light;
        await Task.Delay(500);
        var tempos = new List<double>();
        var alocacoes = new List<long>();
        for (var rodada = 0; rodada < 3; rodada++)
        {
            var memoria = GC.GetAllocatedBytesForCurrentThread();
            var relogio = System.Diagnostics.Stopwatch.StartNew();
            PreencherLista();
            Raiz.UpdateLayout();
            tempos.Add(relogio.Elapsed.TotalMilliseconds);
            alocacoes.Add(GC.GetAllocatedBytesForCurrentThread() - memoria);
            await Task.Delay(100);
        }
        int LinhasConstruidas() => celulasFixas.Count(b => !ReferenceEquals(b.Parent, Ac.CabecalhoTabela)) / Math.Max(1, ColunasFixas);
        await File.WriteAllTextAsync(Path.Combine(pasta, "medicao-lista.txt"),
            $"Processos {p.Linhas.Count}, linhas montadas {LinhasConstruidas()}, mediana {tempos.Order().ElementAt(1):F2} ms. " +
            $"Mediana de alocações gerenciadas na thread da interface {alocacoes.Order().ElementAt(1)} bytes.");
        if (LinhasConstruidas() < 1 || p.Linhas.Count > 128 && LinhasConstruidas() >= p.Linhas.Count)
            throw new InvalidOperationException("A lista deve montar as linhas visíveis e a reserva do ListView.");
        Ac.RolagemTabela.ChangeView(290, null, null, disableAnimation: true);
        await ConferirReciclagemAcompanhamentoAsync(pasta);
        Ac.RolagemTabela.ChangeView(0, null, null, disableAnimation: true);

        async Task Capturar(string nome)
        {
            await Task.Delay(450);
            Raiz.UpdateLayout();
            await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, "acompanhamento-" + nome + ".png"));
            if (Ac.Visibility != Visibility.Visible || Ac.ActualWidth < 1 || Ac.ActualHeight < 1)
                throw new InvalidOperationException($"A página não está visível. Módulo {moduloAtual}, área {Ac.ActualWidth} × {Ac.ActualHeight}.");
        }
        // O último comando pode voltar do menu sem o recuo ao alternar os dois modos.
        foreach (var (largura, altura, tema, captura) in new[]
        {
            (1920, 1080, ElementTheme.Light, "claro"), (1366, 768, ElementTheme.Dark, "escuro"),
            (1920, 1080, ElementTheme.Dark, "restaurada"), (1366, 768, ElementTheme.Light, "compacta")
        })
        {
            AppWindow.Resize(new Windows.Graphics.SizeInt32(largura, altura));
            Raiz.RequestedTheme = tema;
            await Capturar(captura);
            // O WinUI mede cada comando pelo rótulo e pode recolhê-lo. Em ambos os modos
            // a linha dos glifos deve coincidir com o centro dos botões, até um pixel de ajuste.
            var centros = new List<double>();
            foreach (var b in NosDe(Faixa).OfType<AppBarButton>().Where(b => b.IsLoaded && b.ActualWidth > 0 && b.ActualHeight > 0))
            {
                var icone = NosDe(b).OfType<FrameworkElement>().FirstOrDefault(e =>
                    e.Name == "ContentViewbox" && e.ActualWidth > 0 && e.ActualHeight > 0);
                if (icone is null) continue;
                if (!b.IsInOverflow && b.LabelPosition == CommandBarLabelPosition.Collapsed &&
                    NosDe(b).OfType<TextBlock>().Any(t => t.Name == "TextLabel" && t.Visibility == Visibility.Visible))
                    throw new InvalidOperationException($"Rótulo de {b.Label} visível na faixa compacta.");
                var meio = new Windows.Foundation.Point(icone.ActualWidth / 2, icone.ActualHeight / 2);
                var desvio = icone.TransformToVisual(b).TransformPoint(meio).Y - b.ActualHeight / 2;
                if (Math.Abs(desvio) > 1)
                    throw new InvalidOperationException($"Ícone de {b.Label} deslocado {desvio:F2} DIP em {largura} × {altura}.");
                centros.Add(icone.TransformToVisual(Faixa).TransformPoint(meio).Y);
            }
            if (centros.Count < 2 || centros.Max() - centros.Min() > 1)
                throw new InvalidOperationException($"Confira a linha de ícones da faixa em {largura} × {altura}.");
            if (captura == "claro")
            {
                var menu = (MenuFlyout)Ac.BotaoExportar.Flyout;
                menu.ShowAt(Ac.BotaoExportar);
                try
                {
                    await Task.Delay(450);
                    var painel = VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot)
                        .Where(p => p.Child is not null).SelectMany(p => NosDe(p.Child).Prepend(p.Child))
                        .OfType<MenuFlyoutPresenter>().First(m => m.IsLoaded);
                    await CapturaXaml.CapturarXamlAsync(painel, Path.Combine(pasta, "menu-exportar.png"));
                }
                finally { menu.Hide(); }
                await Task.Delay(200);
            }
            if (Ac.Lista.Items.Count != p.Linhas.Count || Ac.Lista.ContainerFromIndex(0) is not ListViewItem { ContentTemplateRoot: Border { Child: Grid linha } } ||
                !ReferenceEquals(linha.Tag, Ac.Lista.Items[0]) ||
                Ac.TextoContagem.Text.Length == 0 || linha.ColumnDefinitions.Count != Ac.CabecalhoTabela.ColumnDefinitions.Count ||
                linha.ColumnSpacing != Ac.CabecalhoTabela.ColumnSpacing || linha.Padding.Left != Ac.CabecalhoTabela.Padding.Left ||
                !NosDe(linha).OfType<Border>().Any(b => b.Style == Estilo("PmvniSeloProcesso")) ||
                !NosDe(linha).OfType<TextBlock>().Any(t => t.Style == Estilo("PmvniRequerenteProcesso")))
                throw new InvalidOperationException("Confira contagem, colunas, processo e requerente da listagem.");
        }
        Ac.RolagemTabela.ChangeView(290, null, null, disableAnimation: true);
        await Capturar("rolada");
        if (Ac.RolagemTabela.HorizontalOffset < 1 || ColunasFixas == 0 ||
            celulasFixas.Any(b => b.RenderTransform is not TranslateTransform t || Math.Abs(t.X - Ac.RolagemTabela.HorizontalOffset) > 1))
            throw new InvalidOperationException("As colunas fixas não acompanharam a rolagem.");
        var primeira = celulasFixas.Where(b => Grid.GetColumn(b) == 0).ToList();
        bool Alinhadas(double arraste, int camada) => primeira.Count > 1 && primeira.All(b =>
            b.RenderTransform is TranslateTransform t && Math.Abs(t.X - Ac.RolagemTabela.HorizontalOffset - arraste) < 1 &&
            Canvas.GetZIndex(b) == camada);
        try
        {
            origemMovimento = (ChaveColunaAjustes(ColunasVisiveis[0]), 0, 100);
            MostrarArraste(124);
            if (!Alinhadas(24, 4)) throw new InvalidOperationException("O arraste desalinhou a primeira coluna fixa.");
            FixarColunas();
            if (!Alinhadas(24, 4)) throw new InvalidOperationException("A rolagem apagou o arraste da coluna fixa.");
        }
        finally { EncerrarArraste(); }
        if (!Alinhadas(0, 2)) throw new InvalidOperationException("Cancelar o arraste não restaurou a coluna fixa.");
        Ac.RolagemTabela.ChangeView(0, null, null, disableAnimation: true);
        Ac.CaixaBusca.Focus(FocusState.Programmatic);
        Ac.CaixaBusca.Text = "Fulano";
        await Capturar("pesquisa");
        await CapturaXaml.CapturarXamlAsync(Ac.BarraBusca, Path.Combine(pasta, "pesquisa.png"));
        Ac.CaixaBusca.Text = "processo inexistente na amostra";
        await Capturar("sem-resultados");
        if (Ac.SemResultado.Visibility != Visibility.Visible || Ac.Lista.Items.Count != 0)
            throw new InvalidOperationException("A pesquisa não limpou a listagem.");
        LimparFiltrosAcompanhamento();
        RevelarProcesso(processosNaTela[^1]);
        await Capturar("selecao");
        bool JanelaAberta() => VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot).Any(x => x.Child is ContentDialog);
        if (!Ac.Lista.IsItemClickEnabled || Ac.Lista.Items.Count != p.Linhas.Count || LinhaEscolhida is not { } alvo ||
            JanelaAberta() || Math.Abs(Ac.RolagemTabela.ActualWidth - Ac.GradeTabela.ActualWidth) > 4)
            throw new InvalidOperationException("A seleção por código deve conservar a tabela inteira sem abrir a edição.");

        // A automação invoca o número da linha já selecionada, sem depender da posição do mouse.
        var rolagem = NosDe(Ac.Lista).OfType<ScrollViewer>().First();
        var posicao = rolagem.VerticalOffset;
        var antes = Carimbo(copia);
        if (Ac.Lista.ContainerFromItem(alvo) is not ListViewItem selecionado ||
            selecionado.ContentTemplateRoot is not Border { Child: Grid grade } || !ReferenceEquals(grade.Tag, alvo) ||
            AutomationProperties.GetName(selecionado) != NomeAcessivelDaLinha(alvo))
            throw new InvalidOperationException($"A última linha não apareceu corretamente após o filtro. Posição {posicao} de {rolagem.ScrollableHeight}.");
        var editar = NosDe(selecionado).OfType<Button>()
            .Single(b => AutomationProperties.GetName(b) == "Editar processo " + alvo.Processo);
        ((IInvokeProvider)new ButtonAutomationPeer(editar)).Invoke();
        var dlg = await EsperarDialogoAsync();
        if (dlg is null) throw new InvalidOperationException($"O clique no processo {alvo.Processo} não abriu a edição.");
        var repetido = EditarLinhaDoAcompanhamentoAsync(alvo);
        if (!repetido.IsCompletedSuccessfully || AutomationProperties.GetName(dlg) != "Editar processo " + alvo.Processo)
            throw new InvalidOperationException($"O comando da linha {alvo.Processo} abriu {AutomationProperties.GetName(dlg)}. Segunda ativação: {repetido.Status}.");
        await Task.Delay(350);
        await CapturaXaml.CapturarXamlAsync(dlg, Path.Combine(pasta, "acompanhamento-edicao.png"));
        dlg.Hide();
        await Capturar("retorno");
        if (JanelaAberta() || linhaEmEdicao is not null || LinhaEscolhida?.ProcessoNormalizado != alvo.ProcessoNormalizado ||
            Math.Abs(rolagem.VerticalOffset - posicao) > 1 || Carimbo(copia) != antes)
            throw new InvalidOperationException($"Confira o cancelamento: aberta={JanelaAberta()}, editando={linhaEmEdicao?.Processo}, seleção={LinhaEscolhida?.Processo}, rolagem={posicao} → {rolagem.VerticalOffset}, arquivo intacto={Carimbo(copia) == antes}.");
        await File.WriteAllTextAsync(Path.Combine(pasta, "acompanhamento.ok"), "Temas, colunas fixas, busca, seleção, edição e retorno conferidos.");

        // Só na cópia e no perfil de testes. O Excel prende o arquivo e altera a célula antes da nova tentativa.
        PararVigiaPlanilha();
        var coluna = p.Coluna(ChaveColuna.Status)!;
        var origem = p.Linhas.First(l => l.Status is not ("FINALIZADO" or "DESPACHADO"));
        using (new FileStream(copia, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            // Simula rede lenta e, em seguida, indisponibilidade da cópia local.
            Directory.CreateDirectory(Path.GetDirectoryName(ArquivoPendentes)!);
            using (new FileStream(ArquivoPendentes + ".tmp", FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await filaPlanilha.WaitAsync();
                Task gravacao;
                Task<bool> saida;
                try
                {
                    gravacao = MudarCampoAsync(origem, coluna, "DESPACHADO");
                    saida = PodeFecharComPlanilhaAsync();
                    if (!ConferirPlanilhaAoFechar || saida.IsCompleted)
                        throw new InvalidOperationException("O fechamento não aguardou a alteração da tabela.");
                }
                finally { filaPlanilha.Release(); }
                await gravacao;
                var pergunta = await EsperarDialogoAsync() ?? throw new InvalidOperationException("Faltou avisar da fila sem cópia.");
                if (pergunta.DefaultButton != ContentDialogButton.Close || pergunta.PrimaryButtonText != "Fechar mesmo assim")
                    throw new InvalidOperationException("A saída com risco de perda precisa de confirmação explícita.");
                await Task.Delay(350);
                ConferirRodapeDoDialogo(pergunta);
                pergunta.Hide();
                if (await saida.WaitAsync(TimeSpan.FromSeconds(15)) || !pendenciasSemCopia || pendentesPlanilha.Count != 1)
                    throw new InvalidOperationException("Voltar deve manter a fila em memória e cancelar a saída.");
            }
            if (!await PodeFecharComPlanilhaAsync() || ConferirPlanilhaAoFechar)
                throw new InvalidOperationException("O fechamento não recuperou a cópia local depois da liberação.");
        }
        if (pendentesPlanilha.Count != 1 || !File.Exists(ArquivoPendentes))
            throw new InvalidOperationException("A alteração com a planilha bloqueada não foi guardada.");
        pendentesPlanilha.Clear();
        CarregarPendentes();
        if (pendentesPlanilha.Count != 1 || pendentesPlanilha[0].Alteracoes[0].Originais?.ContainsKey(coluna.Indice) != true)
            throw new InvalidOperationException("A fila não recuperou os valores originais.");
        GravadorPlanilha.Gravar(copia, [new(origem.Linha, origem.Processo, new Dictionary<int, ValorNovo> { [coluna.Indice] = new("FINALIZADO") })]);
        await GravarPendentesAsync(manual: false);
        if (conflitoCelula is null || pendentesPlanilha.Count != 1 || !Ac.AvisoPendentes.IsOpen)
            throw new InvalidOperationException("O conflito não ficou visível e pendente.");
        await Capturar("conflito");
        var conferencia = ConferirConflitoDaPlanilhaAsync();
        var conflito = await EsperarDialogoAsync() ?? throw new InvalidOperationException("Faltou o diálogo de conflito.");
        await Task.Delay(350);
        await CapturaXaml.CapturarXamlAsync(conflito, Path.Combine(pasta, "acompanhamento-conferir.png"));
        var manter = NosDe(conflito).OfType<Button>().Single(b => b.Name == "SecondaryButton");
        ((IInvokeProvider)new ButtonAutomationPeer(manter)).Invoke();
        await conferencia.WaitAsync(TimeSpan.FromSeconds(15));
        if (conflitoCelula is not null || pendentesPlanilha.Count > 0 || File.Exists(ArquivoPendentes) ||
            LeitorPlanilha.Ler(copia).Linhas.Single(l => l.Linha == origem.Linha).Status != "FINALIZADO")
            throw new InvalidOperationException("Manter planilha não preservou a edição externa ou não liberou a fila.");
        await File.WriteAllTextAsync(Path.Combine(pasta, "fila-planilha.ok"), "Bloqueio, fechamento durante a gravação, falha e recuperação da cópia local, conflito e decisão conferidos.");
    }

    async Task CapturarEditarProcessoAsync(string pasta)
    {
        var relato = new JsonObject();
        void Gravar() => File.WriteAllText(Path.Combine(pasta, "editar-processo.json"), relato.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        try
        {
            if (Environment.GetEnvironmentVariable("PMVNI_CAPTURA_PLANILHA") is not { Length: > 0 } xlsx || !File.Exists(xlsx)) { relato["erro"] = "sem PMVNI_CAPTURA_PLANILHA"; return; }
            var copia = Path.Combine(pasta, "editar-processo.xlsx");
            File.Copy(xlsx, ArquivoGerado.Caminho(copia), true);
            // Preenchimento automático: o processo escolhido fica sem Local e Profissional na cópia, e uma pasta de processo fictícia com
            // uma prancha em PDF (carimbo com autor, endereço e inscrição) é a fonte.
            var lidaAntes = LeitorPlanilha.Ler(copia);
            var escolhido = lidaAntes.Linhas.FirstOrDefault(x => x.Aprovacao.Length == 0 && x.Status.Length > 0) ?? lidaAntes.Linhas[0];
            var limpar = new Dictionary<int, ValorNovo>();
            foreach (var k in new[] { ChaveColuna.Local, ChaveColuna.Profissional })
                if (lidaAntes.Coluna(k) is { } ck) limpar[ck.Indice] = ValorNovo.Vazio;
            GravadorPlanilha.Gravar(copia, [new Alteracao(escolhido.Linha, escolhido.Processo, limpar)]);
            var raizProcessos = Path.Combine(pasta, "processos");
            if (Directory.Exists(raizProcessos)) raizProcessos = Path.Combine(pasta, "processos-" + Guid.NewGuid().ToString("N"));
            if (NumeroAno(escolhido.Processo) is { } na)
            {
                var dirProc = Path.Combine(raizProcessos, na.Ano.ToString(System.Globalization.CultureInfo.InvariantCulture), $"{na.Numero} - {na.Ano} - REQUERENTE TESTE");
                Directory.CreateDirectory(Path.Combine(dirProc, "PROJETO"));
                var pdf = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
                var pagina = pdf.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
                var fonte = pdf.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
                var y = 200.0;
                foreach (var t in new[] { "PROJETO ARQUITETONICO - RESIDENCIA UNIFAMILIAR", "RESPONSAVEL TECNICO PELA EXECUCAO: PESSOA DE EXEMPLO",
                             "AUTOR DO PROJETO: MARIA HELENA COSTA - CAU A12345-6",
                             "ENDERECO: RUA DAS PALMEIRAS, 120, CENTRO", "INSCRICAO IMOBILIARIA: 01.01.118.0077.001", "PRANCHA 01/03" })
                {
                    pagina.AddText(t, 10, new UglyToad.PdfPig.Core.PdfPoint(60, y), fonte);
                    y -= 18;
                }
                File.WriteAllBytes(Path.Combine(dirProc, "PROJETO", "PRANCHA 01.pdf"), pdf.Build());
            }
            ajustes.PastaProcessos = raizProcessos;
            // A inscrição fictícia pode coincidir com uma chave do cadastro da estação. Isolar as duas fontes.
            ajustes.PastaQgisRede = ajustes.PastaQgis = Path.Combine(pasta, "qgis-ficticio");
            ajustes.PastaAlfrescoRede = ajustes.PastaAlfrescoAlternativa = Path.Combine(pasta, "alfresco-ficticio");
            ajustes.PlanilhaAcompanhamento = copia;
            ajustes.PlanilhaAba = lidaAntes.Aba;
            ajustes.AcompanhamentoDetectar = false;
            planilha = null;
            await MudarModuloAsync(Modulo.Acompanhamento);
            await EntrarNoAcompanhamentoAsync();
            await Task.Delay(1500);
            if (planilha is not { } p) { relato["erro"] = "planilha não lida"; return; }
            // Testa o preenchimento no diálogo sem executar a detecção em lote ao reativar a janela.
            planilhasJaDetectadas.Add((p.Caminho, p.Aba, raizProcessos));
            ajustes.AcompanhamentoDetectar = true;
            // Um processo com Aprovação em branco, como o da queixa (senão o primeiro).
            var alvo = p.Linhas.FirstOrDefault(x => x.Aprovacao.Length == 0 && x.Status.Length > 0) ?? p.Linhas[0];
            var processo = alvo.ProcessoNormalizado;
            relato["processo"] = alvo.Processo;

            var tamanhoOriginal = AppWindow.Size;
            var temaOriginal = Raiz.RequestedTheme;
            ContentDialog? dlg = null;
            // Conferir o estado sem preenchimento automático e a mudança de largura sem perder o rascunho.
            ajustes.AcompanhamentoDetectar = false;
            AppWindow.Resize(new Windows.Graphics.SizeInt32(1920, 1080));
            Raiz.RequestedTheme = ElementTheme.Light;
            await Task.Delay(400);
            var semDeteccao = EditarProcessoAsync(alvo);
            dlg = await EsperarDialogoAsync() ?? throw new InvalidOperationException("A edição sem detecção não abriu.");
            await Task.Delay(450);
            await CapturaXaml.CapturarXamlAsync(dlg, Path.Combine(pasta, "editar-processo-inicial.png"));
            var botaoData = NosDe(dlg).OfType<Button>().First(b => b.Flyout is Flyout { Content: CalendarView } && b.IsEnabled && b.ActualWidth > 0);
            var seletor = (Flyout)botaoData.Flyout;
            var calendario = (CalendarView)seletor.Content;
            botaoData.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
            await Task.Delay(200);
            seletor.ShowAt(botaoData);
            try
            {
                await Task.Delay(550);
                await CapturaXaml.CapturarXamlAsync(calendario, Path.Combine(pasta, "calendario.png"));
            }
            finally { seletor.Hide(); }
            await Task.Delay(200);
            if (dlg.IsPrimaryButtonEnabled) throw new InvalidOperationException("Gravar deve iniciar desabilitado.");
            var rascunho = NosDe(dlg).OfType<TextBox>().First(t => Rotulo(t) == "Requerente");
            rascunho.Text = "REQUERENTE TESTE DE REDIMENSIONAMENTO";
            AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(750 * Raiz.XamlRoot.RasterizationScale), 900));
            await Task.Delay(500);
            await CapturaXaml.CapturarXamlAsync(dlg, Path.Combine(pasta, "editar-processo-estreito.png"));
            if (!dlg.IsPrimaryButtonEnabled || rascunho.Text != "REQUERENTE TESTE DE REDIMENSIONAMENTO")
                throw new InvalidOperationException("A mudança de largura perdeu o rascunho.");
            AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(400 * Raiz.XamlRoot.RasterizationScale), 900));
            await Task.Delay(450);
            await CapturaXaml.CapturarXamlAsync(dlg, Path.Combine(pasta, "editar-processo-compacto.png"));
            ConferirRodapeDoDialogo(dlg);
            dlg.Hide();
            await semDeteccao;
            ajustes.AcompanhamentoDetectar = true;
            foreach (var (largura, altura) in new[] { (1366, 768), (1920, 1080) })
                foreach (var tema in new[] { ElementTheme.Light, ElementTheme.Dark })
                {
                    AppWindow.Resize(new Windows.Graphics.SizeInt32(largura, altura));
                    Raiz.RequestedTheme = tema;
                    await Task.Delay(400);
                    var abrindo = EditarProcessoAsync(planilha!.Linhas.First(x => x.ProcessoNormalizado == processo));
                    dlg = await EsperarDialogoAsync();
                    if (dlg is null) { relato["erro"] = "o diálogo não abriu: " + abrindo.Exception; return; }
                    await Task.Delay(2000); // o preenchimento automático lê a pasta do processo
                    var nome = $"editar-processo-{(tema == ElementTheme.Dark ? "escuro" : "claro")}-{largura}x{altura}";
                    await CapturaXaml.CapturarXamlAsync(dlg, Path.Combine(pasta, nome + ".png"));
                    relato[nome] = EstadoDoDialogo(dlg);
                    var comandos = NosDe(dlg).OfType<Grid>().Single(g => g.Name == "CommandSpace");
                    var cancelar = comandos.Children.OfType<Button>().Single(b => b.Name == "CloseButton");
                    var salvar = comandos.Children.OfType<Button>().Single(b => b.Name == "PrimaryButton");
                    ConferirRodapeDoDialogo(dlg);
                    if (!comandos.Children.OfType<TextBlock>().Any(t => t.Name == "AlteracoesProcesso" && t.ActualWidth > 0) ||
                        Grid.GetColumn(cancelar) >= Grid.GetColumn(salvar) || salvar.ActualWidth > comandos.ActualWidth / 2)
                        throw new InvalidOperationException("Confira contador, ordem e tamanho dos botões no rodapé.");
                    dlg.Hide();
                    await Task.Delay(500);
                }

            // Ida e volta: muda os menus e uma data, grava, relê o disco e reabre.
            AppWindow.Resize(new Windows.Graphics.SizeInt32(1920, 1080));
            Raiz.RequestedTheme = ElementTheme.Light;
            await Task.Delay(400);
            Ac.Lista.SelectedItem = processosNaTela.First(linha => linha.ProcessoNormalizado == processo);
            var edicao = EditarLinhaDoAcompanhamentoAsync(LinhaEscolhida!);
            dlg = await EsperarDialogoAsync();
            if (dlg is null) return;
            await Task.Delay(2000);
            var passos = new JsonArray();
            relato["passos"] = passos;
            passos.Add("gravar habilitado ao abrir: " + dlg.IsPrimaryButtonEnabled);
            foreach (var nome in new[] { "Status: Despachado", "Aprovação: Aprovado", "Prioridade: Alta" })
                if (NosDe(dlg).OfType<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>().FirstOrDefault(t => AutomationProperties.GetName(t) == nome) is { } tb)
                {
                    tb.IsChecked = true;
                    passos.Add($"{nome} ligado; no cabeçalho: {string.Join(" | ", NosDe(dlg.Title as DependencyObject ?? dlg).OfType<TextBlock>().Select(t => t.Text))}");
                }
                else passos.Add("NÃO ACHOU " + nome);
            await Task.Delay(300);
            passos.Add("gravar habilitado depois de mudar: " + dlg.IsPrimaryButtonEnabled);
            // Datas: texto inválido, data digitada curta e data apagada; Observação em duas linhas; a marca da coluna de "x".
            TextBox? Caixa(string rotulo) => NosDe(dlg).OfType<TextBox>().FirstOrDefault(t => Rotulo(t) == rotulo);
            if (Caixa("Recebido") is { } recebido)
            {
                recebido.Text = "31/02/2026";
                await Task.Delay(200);
                passos.Add($"Recebido \"31/02/2026\": gravar habilitado {dlg.IsPrimaryButtonEnabled}, aviso {NosDe(dlg).OfType<TextBlock>().Any(t => t.Text.StartsWith("Data inválida") && t.Visibility == Visibility.Visible)}");
                await CapturaXaml.CapturarXamlAsync(dlg, Path.Combine(pasta, "editar-processo-data-invalida.png"));
                recebido.Text = "5/11/26";
                await Task.Delay(200);
                passos.Add($"Recebido \"5/11/26\": gravar habilitado {dlg.IsPrimaryButtonEnabled}");
            }
            if (Caixa("Data inicial") is { } inicial) { inicial.Text = ""; passos.Add("Data inicial apagada"); }
            if (Caixa("Observação") is { } obs) { obs.Text = "enviado em 05/11/2026" + (char)13 + "correção 01"; passos.Add("Observação em duas linhas"); }
            foreach (var k in NosDe(dlg).OfType<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>().Where(k => AutomationProperties.GetName(k) == "Coluna1").ToList())
            {
                k.IsChecked = !(k.IsChecked == true);
                passos.Add("Coluna1 marcada: " + k.IsChecked);
            }
            await Task.Delay(300);
            await CapturaXaml.CapturarXamlAsync(dlg, Path.Combine(pasta, "editar-processo-mudado.png"));
            await GravarPeloBotaoAsync(dlg);
            await edicao.WaitAsync(TimeSpan.FromSeconds(25));
            if (LinhaEscolhida?.ProcessoNormalizado != processo)
                throw new InvalidOperationException("A lista perdeu o processo selecionado após a gravação.");
            var relida = LeitorPlanilha.Ler(copia);
            var linha = relida.Linhas.First(x => x.ProcessoNormalizado == processo);
            var amostra = Path.GetFileName(xlsx).Equals("acompanhamento-ficticio.xlsx", StringComparison.OrdinalIgnoreCase);
            if (amostra && (linha.Texto(ChaveColuna.Local) != "RUA DAS PALMEIRAS, 120, CENTRO" ||
                linha.Texto(ChaveColuna.Profissional) != "MARIA HELENA COSTA" ||
                linha.Texto(ChaveColuna.Inscricao) != "01.01.118.0077.001"))
                throw new InvalidOperationException("O autor do projeto, o endereço ou a inscrição da prancha divergiram na planilha.");
            relato["gravado"] = new JsonObject
            {
                ["Status"] = linha.Status, ["Aprovação"] = linha.Aprovacao, ["Prioridade"] = linha.Texto(ChaveColuna.Prioridade),
                ["Atualização"] = linha.Texto(ChaveColuna.Atualizacao), ["Recebido"] = linha.Texto(ChaveColuna.Recebido),
                ["Observação"] = linha.Texto(ChaveColuna.Observacao), ["Data inicial"] = linha.Texto(ChaveColuna.DataInicial),
                ["Coluna1"] = relida.Colunas.FirstOrDefault(c => c.Titulo == "Coluna1") is { } c1 ? linha.Celula(c1.Indice).Texto : "(sem coluna)",
                ["Local"] = linha.Texto(ChaveColuna.Local), ["Profissional"] = linha.Texto(ChaveColuna.Profissional),
                ["Inscrição"] = relida.Coluna(ChaveColuna.Inscricao) is { } ci ? $"{ci.Letra} \"{ci.Titulo}\": {linha.Texto(ChaveColuna.Inscricao)}" : "(sem coluna)",
                ["colunas"] = relida.Colunas.Count, ["linhas"] = relida.Linhas.Count,
            };
            var correcao = EditarProcessoAsync(planilha!.Linhas.First(x => x.ProcessoNormalizado == processo));
            dlg = await EsperarDialogoAsync();
            if (dlg is null) return;
            await Task.Delay(900);
            relato["reaberto"] = EstadoDoDialogo(dlg);
            await CapturaXaml.CapturarXamlAsync(dlg, Path.Combine(pasta, "editar-processo-reaberto.png"));
            if (dlg.IsPrimaryButtonEnabled) throw new InvalidOperationException("O processo reaberto não deveria ter alterações.");
            // Uma correção no número também deve voltar à linha gravada, agora em outra posição.
            if (Caixa("Processo") is { } numero && relida.Linhas.All(l => l.ProcessoNormalizado != "99999/2026"))
            {
                numero.Text = "99999/2026";
                await GravarPeloBotaoAsync(dlg);
                await correcao.WaitAsync(TimeSpan.FromSeconds(25));
                for (var i = 0; i < 80 && LinhaEscolhida?.ProcessoNormalizado != numero.Text; i++) await Task.Delay(100);
                if (LinhaEscolhida?.ProcessoNormalizado != "99999/2026") throw new InvalidOperationException("A correção do número perdeu a seleção.");
                relato["numero_corrigido"] = LinhaEscolhida.ProcessoNormalizado;
            }
            else dlg.Hide();
            AppWindow.Resize(tamanhoOriginal);
            Raiz.RequestedTheme = temaOriginal;
            if (amostra && relato["numero_corrigido"] is not null)
                await File.WriteAllTextAsync(Path.Combine(pasta, "editar-processo.ok"), "Preenchimento, gravação, reabertura e seleção conferidos.");
        }
        catch (Exception e) { relato["excecao"] = e.ToString(); RegistroErros.Gravar("captura.editar-processo", e); }
        finally { Gravar(); }

        static async Task GravarPeloBotaoAsync(ContentDialog dialogo)
        {
            // TextChanged, a validação e o botão do template podem atualizar em ciclos diferentes.
            var limite = Environment.TickCount64 + 5000;
            do
            {
                if (dialogo.IsPrimaryButtonEnabled && NosDe(dialogo).OfType<Button>().SingleOrDefault(
                    b => b.Name == "PrimaryButton") is { IsLoaded: true, IsEnabled: true } botao)
                {
                    ((IInvokeProvider)new ButtonAutomationPeer(botao)).Invoke();
                    return;
                }
                await Task.Delay(50);
            } while (Environment.TickCount64 < limite);
            throw new InvalidOperationException("O botão de gravar não foi habilitado após a edição do processo.");
        }
    }

    static void ConferirRodapeDoDialogo(ContentDialog dialogo)
    {
        dialogo.UpdateLayout();
        var fundo = NosDe(dialogo).OfType<Border>().First(b => b.Name == "BackgroundElement");
        var comandos = NosDe(dialogo).OfType<Grid>().Single(g => g.Name == "CommandSpace");
        var ultimo = comandos.Children.OfType<Button>().Where(b => b.Visibility == Visibility.Visible && b.ActualWidth > 0)
            .OrderByDescending(b => b.TransformToVisual(fundo).TransformPoint(new(b.ActualWidth, 0)).X).First();
        ConferirCantoDoRodape(fundo, fundo.CornerRadius, ultimo);
    }

    // Medir depois do layout inclui o traço da moldura e eventuais recuos do template do WinUI.
    static void ConferirCantoDoRodape(FrameworkElement fundo, CornerRadius raio, Button botao)
    {
        var canto = botao.TransformToVisual(fundo).TransformPoint(new(botao.ActualWidth, botao.ActualHeight));
        var direita = fundo.ActualWidth - canto.X;
        var baseBotao = fundo.ActualHeight - canto.Y;
        var interno = Math.Min(botao.CornerRadius.BottomRight, Math.Min(botao.ActualWidth, botao.ActualHeight) / 2);
        var esperado = raio.BottomRight - interno;
        if (esperado <= 0 || Math.Abs(direita - esperado) > 1 || Math.Abs(baseBotao - esperado) > 1)
            throw new InvalidOperationException($"Canto de {botao.Name} com raios {raio.BottomRight:F1} e {interno:F1} DIP. " +
                $"Recuos à direita e na base de {direita:F1} e {baseBotao:F1} DIP, esperados {esperado:F1} DIP.");
    }

    async Task<ContentDialog?> EsperarDialogoAsync()
    {
        for (var i = 0; i < 40; i++)
        {
            await Task.Delay(100);
            if (VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot).Select(x => x.Child).OfType<ContentDialog>().FirstOrDefault() is { } d) return d;
        }
        return null;
    }

    static string Rotulo(FrameworkElement e) =>
        AutomationProperties.GetName(e) is { Length: > 0 } n ? n
        : e switch { ComboBox c => c.Header as string, TextBox t => t.Header as string, CalendarDatePicker d => d.Header as string, CheckBox k => k.Content as string, _ => null } ?? e.Name;

    static string TextoDoItem(object? item) => item switch { null => "(nada)", string s => s, ComboBoxItem { Content: var c } => c?.ToString() ?? "", _ => item.ToString() ?? "" };

    JsonObject EstadoDoDialogo(ContentDialog dlg)
    {
        var campos = new JsonArray();
        foreach (var e in NosDe(dlg).OfType<FrameworkElement>())
        {
            JsonObject? o = e switch
            {
                ComboBox cb => new JsonObject
                {
                    ["tipo"] = "menu", ["rotulo"] = Rotulo(cb), ["editavel"] = cb.IsEditable, ["itens"] = new JsonArray(cb.Items.Select(i => (JsonNode)TextoDoItem(i)).ToArray()),
                    ["indice"] = cb.SelectedIndex, ["escolhido"] = TextoDoItem(cb.SelectedItem), ["texto"] = cb.Text,
                },
                CalendarDatePicker d => new JsonObject { ["tipo"] = "data", ["rotulo"] = Rotulo(d), ["data"] = d.Date?.ToString("dd/MM/yyyy") ?? "(vazia)" },
                TextBox t when t.Parent is not ComboBox && FindParent<ComboBox>(t) is null && FindParent<CalendarDatePicker>(t) is null =>
                    new JsonObject { ["tipo"] = "texto", ["rotulo"] = Rotulo(t), ["texto"] = t.Text, ["linhas"] = t.AcceptsReturn, ["largura"] = Math.Round(t.ActualWidth) },
                TextBlock n when n.Text.StartsWith("Preenchido sozinho", StringComparison.Ordinal) =>
                    new JsonObject { ["tipo"] = "nota", ["texto"] = n.Text, ["visivel"] = FindParent<Grid>(n)?.Visibility == Visibility.Visible },
                CheckBox k => new JsonObject { ["tipo"] = "marca", ["rotulo"] = Rotulo(k), ["marcada"] = k.IsChecked },
                Microsoft.UI.Xaml.Controls.Primitives.ToggleButton t when t.IsChecked == true => new JsonObject { ["tipo"] = "etiqueta ligada", ["rotulo"] = AutomationProperties.GetName(t) },
                ScrollViewer s when s.ScrollableHeight > 0.5 || s.Name == "ContentScrollViewer" =>
                    new JsonObject { ["tipo"] = "rolagem", ["nome"] = s.Name, ["visivel"] = Math.Round(s.ViewportHeight), ["total"] = Math.Round(s.ExtentHeight), ["sobra"] = Math.Round(s.ScrollableHeight) },
                _ => null,
            };
            if (o is not null) campos.Add(o);
        }
        var foco = FocusManager.GetFocusedElement(dlg.XamlRoot) as FrameworkElement;
        var sombra = NosDe(dlg).OfType<Border>().FirstOrDefault(b => b.Name == "BackgroundElement" && b.Shadow != null);
        if (NosDe(dlg).OfType<Border>().Any(b => b.Background is DesfoqueDoFundo && b.Shadow != null))
            throw new InvalidOperationException("A camada de desfoque está projetando uma segunda sombra.");
        return new JsonObject
        {
            ["titulo"] = AutomationProperties.GetName(dlg), ["gravar_habilitado"] = dlg.IsPrimaryButtonEnabled,
            ["acrilico"] = dlg.Background is AcrylicBrush, ["raio"] = dlg.CornerRadius.TopLeft,
            ["sombra_altura"] = sombra?.Translation.Z, ["sombra_opacidade"] = sombra?.Opacity,
            ["foco"] = foco is null ? "(nenhum)" : $"{foco.GetType().Name} {Rotulo(foco)}",
            ["alteracoes"] = NosDe(dlg).OfType<TextBlock>().FirstOrDefault(t => t.Name == "AlteracoesProcesso")?.Text,
            ["janela"] = $"{Raiz.ActualWidth:0}x{Raiz.ActualHeight:0}",
            ["campos"] = campos,
        };
    }

    static IEnumerable<DependencyObject> NosDe(DependencyObject raiz)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(raiz); i++)
        {
            var filho = VisualTreeHelper.GetChild(raiz, i);
            yield return filho;
            foreach (var neto in NosDe(filho)) yield return neto;
        }
    }

    static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        for (var p = VisualTreeHelper.GetParent(d); p is not null; p = VisualTreeHelper.GetParent(p))
            if (p is T t) return t;
        return null;
    }
}
