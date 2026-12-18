using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Acompanhamento;
using Pmvni.Agentes;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // Usa os construtores e a fila da interface. Nunca confirma uma operação ou consulta contas e processos reais.
    async Task CapturarGaleriaAsync(string pasta)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR")))
            throw new InvalidOperationException("Galeria requer perfil de teste.");
        var exemplo = Directory.CreateDirectory(Path.Combine(pasta, "amostra-" + Guid.NewGuid().ToString("N"))).FullName;
        var processo = new Processo(Path.Combine(exemplo, "0001"), "0001 - 2099 - REQUERENTE DE EXEMPLO", 1, 2099, "Requerente de exemplo");
        using (var diario = new DiarioAnaliseChatGpt(exemplo, "0001/2099", _ => { }))
        {
            diario.Registrar("exemplo", "Preparando documentos de exemplo");
            diario.Registrar("exemplo", "Leitura concluída", "Planta de demonstração.pdf");
            diario.Encerrar("Demonstração", null);
        }
        var estado = new EstadoAtualizacao(EtapaAtualizacao.Pronta,
            "Editor 8.0.2 instalado. Clique em Reiniciar agora para usar a nova versão.",
            "- **Janelas do Editor.** Títulos, avisos e ações mais fáceis de identificar nos temas claro e escuro.\n- **Despachos e PDF.** A janela de geração identifica a operação em andamento e quando é possível cancelar.");
        foreach (var tema in new[] { ElementTheme.Light, ElementTheme.Dark })
        {
            var dir = Path.Combine(pasta, tema == ElementTheme.Dark ? "Escuro" : "Claro");
            Directory.CreateDirectory(dir);
            await MudarModuloAsync(Modulo.Relatorios);
            Raiz.RequestedTheme = tema;
            await Task.Delay(150);

            async Task Foto(string nome, Func<Task> mostrar)
            {
                // O popup anterior ainda pode estar fechando. Não o capture nem oculte outra vez.
                var anteriores = VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot)
                    .Select(p => p.Child).OfType<ContentDialog>().ToHashSet();
                var tarefa = mostrar();
                ContentDialog? atual = null;
                for (var i = 0; i < 120 && !tarefa.IsCompleted; i++)
                {
                    await Task.Delay(45);
                    atual = VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot).Select(p => p.Child)
                        .OfType<ContentDialog>().FirstOrDefault(d => d.IsLoaded && !anteriores.Contains(d));
                    if (atual is not null && NosDe(atual).OfType<Button>().Any(b => b.ActualWidth > 0)) break;
                }
                if (atual is null)
                {
                    if (tarefa.IsCompleted) await tarefa;
                    throw new InvalidOperationException("Faltou o diálogo " + nome);
                }
                try
                {
                    await Task.Delay(270);
                    var painel = NosDe(atual).OfType<Border>().First(b => b.Name == "BackgroundElement");
                    if (atual.Background is AcrylicBrush vidro)
                        atual.Background = new AcrylicBrush { AlwaysUseFallback = true, FallbackColor = vidro.FallbackColor };
                    atual.UpdateLayout();
                    await Task.Delay(80);
                    if (atual.Resources.TryGetValue(EmblemaDialogo.Chave, out var valor) && valor is string esperado)
                    {
                        var icone = NosDe(painel).OfType<FontIcon>().FirstOrDefault(i => i.Name == "IconeDoDialogo");
                        var visivel = icone is not null && VisualTreeHelper.GetParent(icone) is Border { Visibility: Visibility.Visible };
                        if (string.IsNullOrWhiteSpace(esperado) ? visivel : !visivel || icone!.Glyph != esperado || icone.ActualWidth <= 0)
                            throw new InvalidOperationException("O emblema do diálogo não corresponde ao glifo em " + nome);
                    }
                    if (nome is "30-verificacoes" or "32-anexos-pdf" or "34-segunda-opiniao")
                    {
                        if (atual.IsPrimaryButtonEnabled)
                            throw new InvalidOperationException("O diálogo permite confirmar sem seleção em " + nome);
                        var seletor = NosDe(atual).OfType<Microsoft.UI.Xaml.Controls.Primitives.Selector>()
                            .First(c => c is ListView or ComboBox);
                        seletor.SelectedIndex = 0;
                        if (!atual.IsPrimaryButtonEnabled) throw new InvalidOperationException("Seleção sem ação em " + nome);
                        seletor.SelectedIndex = -1;
                        if (atual.IsPrimaryButtonEnabled) throw new InvalidOperationException("Seleção não foi limpa em " + nome);
                        await Task.Delay(180);
                    }
                    if (atual.Content is ConsultaUsosPdm consulta)
                    {
                        // Dê tempo à animação de entrada do SelectorBar na primeira abertura.
                        await Task.Delay(520);
                        await CapturaXaml.CapturarXamlAsync(painel, Path.Combine(dir, nome + ".png"));
                        var abas = (SelectorBar)consulta.FindName("Abas");
                        var filtro = (ComboBox)consulta.FindName("Filtro");
                        var busca = (TextBox)consulta.FindName("Busca");
                        var resultados = (ListView)consulta.FindName("Resultados");
                        abas.SelectedItem = abas.Items[1];
                        await Task.Delay(160);
                        if (resultados.Items.Count != 729) throw new InvalidOperationException("Anexo III incompleto.");
                        abas.SelectedItem = abas.Items[0];
                        await Task.Delay(160);
                        var cs1 = NosDe(consulta).OfType<HyperlinkButton>().Single(b =>
                            Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b).Contains("CS1"));
                        ((IInvokeProvider)new HyperlinkButtonAutomationPeer(cs1)).Invoke();
                        await Task.Delay(200);
                        if (abas.SelectedItem != abas.Items[1] || resultados.Items.Count != 231)
                            throw new InvalidOperationException("O atalho de CS1 não filtrou as atividades.");
                        busca.Text = "mercados 47";
                        await Task.Delay(160);
                        if (resultados.Items.Count != 1 || resultados.Items[0] is not LinhaAtividadePdm { Item.Grupo: "CS1" })
                            throw new InvalidOperationException("Falha ao combinar busca e grupo no Anexo III.");
                        filtro.SelectedIndex = 0;
                        await Task.Delay(200);
                        if (resultados.Items.Count != 3 || resultados.ActualHeight <= 0)
                            throw new InvalidOperationException("Faltou um tipo de mercado no Anexo III.");
                        await CapturaXaml.CapturarXamlAsync(painel, Path.Combine(dir, "99-cnae.png"));
                        consulta.Width = Math.Min(consulta.Width, 660);
                        busca.Text = "55.10-8/01";
                        await Task.Delay(160);
                        var sugestao = (HyperlinkButton)consulta.FindName("Sugestao");
                        if (resultados.Items.Count != 0 || sugestao.ActualWidth <= 0)
                            throw new InvalidOperationException("A subclasse ausente requer uma referência separada.");
                        ((IInvokeProvider)new HyperlinkButtonAutomationPeer(sugestao)).Invoke();
                        await Task.Delay(180);
                        if (resultados.Items.Count != 1 || resultados.Items[0] is not LinhaAtividadePdm { Item.Cnae: "55.10-8" })
                            throw new InvalidOperationException("A sugestão não abriu a classe do Anexo III.");
                        busca.Text = "AP";
                        await Task.Delay(200);
                        if (resultados.Items.Count != 23) throw new InvalidOperationException("A sigla AP não filtrou o grupo.");
                        await CapturaXaml.CapturarXamlAsync(painel, Path.Combine(dir, "100-cnae-compacto.png"));
                    }
                    else await CapturaXaml.CapturarXamlAsync(painel, Path.Combine(dir, nome + ".png"));
                    var botoes = NosDe(atual).OfType<Button>().Where(b => b.IsLoaded && b.ActualWidth > 0 &&
                        b.Name is "PrimaryButton" or "SecondaryButton" or "CloseButton").ToList();
                    if (botoes.Any(b => NosDe(b).OfType<TextBlock>().Any(t => t.IsTextTrimmed)))
                        throw new InvalidOperationException("Ação cortada em " + nome);
                }
                finally { atual.Hide(); }
                await tarefa.WaitAsync(TimeSpan.FromSeconds(12));
            }
            async Task FotoDeEspera(string nome, ContentControl cartao)
            {
                // RenderTargetBitmap não registra o efeito do compositor. O cartão de Relatórios e a
                // abertura são reutilizados nos dois temas, por isso restaure o recurso ao final da foto.
                await Task.Delay(180);
                var vidro = cartao.Background as AcrylicBrush;
                try
                {
                    if (vidro is not null)
                        cartao.Background = new AcrylicBrush { AlwaysUseFallback = true, FallbackColor = vidro.FallbackColor };
                    cartao.UpdateLayout();
                    await Task.Delay(120);
                    if (cartao.ActualWidth <= 0 || cartao.ActualHeight <= 0 ||
                        NosDe(cartao).OfType<TextBlock>().Any(t => t.IsTextTrimmed))
                        throw new InvalidOperationException("Cartão ausente ou texto cortado em " + nome);
                    await CapturaXaml.CapturarXamlAsync(cartao, Path.Combine(dir, nome + ".png"));
                }
                finally { if (vidro is not null) cartao.ClearValue(Control.BackgroundProperty); }
            }

            MostrarAbertura(true);
            try { await FotoDeEspera("24-abertura", AberturaEditor); }
            finally { MostrarAbertura(false); }
            var despacho = new PaginaNovoDespacho { MaxHeight = 480, RequestedTheme = tema };
            Grid.SetColumnSpan(despacho, Raiz.ColumnDefinitions.Count);
            Grid.SetRowSpan(despacho, Raiz.RowDefinitions.Count);
            Raiz.Children.Add(despacho);
            try
            {
                foreach (var (nome, operacao) in new (string, OperacaoEditor)[] {
                    ("14-ler-processo", OperacaoEditor.Ler), ("15-gerar-despacho", OperacaoEditor.Emitir),
                    ("16-assinar-despacho", OperacaoEditor.Assinar), ("17-gravar-despacho", OperacaoEditor.Gravar),
                    ("18-pdf-despacho", OperacaoEditor.Converter) })
                {
                    despacho.MostrarEspera(operacao);
                    await FotoDeEspera(nome, despacho.JanelaProgresso);
                    if ((despacho.BotaoInterromper.Visibility == Visibility.Visible) != operacao.Cancelavel)
                        throw new InvalidOperationException("Cancelamento de " + nome);
                }
            }
            finally { despacho.MostrarEspera(null); Raiz.Children.Remove(despacho); }
            try
            {
                foreach (var (nome, operacao) in new (string, OperacaoEditor)[] {
                    ("19-importar", OperacaoEditor.Importar), ("20-abrir-relatorio", OperacaoEditor.Abrir),
                    ("21-compor", OperacaoEditor.Compor), ("22-imprimir", OperacaoEditor.Imprimir), ("23-exportar-pdf", OperacaoEditor.Exportar) })
                {
                    Ocupar(operacao);
                    await FotoDeEspera(nome, R.JanelaProgresso);
                }
            }
            finally { Liberar(); }

            await Foto("01-atualizacao", () => filaDialogos.MostrarAsync(VisualDialogos.Atualizacao(estado), Glifos.Atualizar));
            await Foto("02-atualizacao-sem-notas", () => filaDialogos.MostrarAsync(VisualDialogos.Atualizacao(estado with { Notas = null }), Glifos.Atualizar));
            await Foto("03-novo-processo", () => filaDialogos.PedirNovoProcessoAsync("Requerente de exemplo"));
            await Foto("04-confirmar-descarte", () => filaDialogos.ConfirmarAsync("Descartar este rascunho?",
                "Correção · 0001/2099\nRequerente de exemplo\n\nSó esta cópia local será apagada. Os arquivos do processo serão mantidos.", "Descartar", "Cancelar"));
            await Foto("05-recuperacao", () => filaDialogos.RecuperarAsync(DateTimeOffset.Now, 3));
            await Foto("06-falha-ao-gravar", () => filaDialogos.FecharSemGravarAsync("A pasta está temporariamente indisponível.", false, true));
            await Foto("07-conflito", () => filaDialogos.FecharSemGravarAsync("O arquivo mudou em outra janela.", true, false));
            await Foto("08-texto-pendente", () => filaDialogos.FecharSemOTextoAsync("Preencha o título desta exigência."));
            await Foto("09-validar", () => filaDialogos.PerguntarFechamentoAsync(2));
            await Foto("10-senha", () => filaDialogos.PedirSenhaAsync("Assinar o despacho", "Certificado digital de demonstração", false));
            await Foto("11-lista", () => filaDialogos.EscolherNaListaAsync("Escolher certificado", "Selecione o certificado que vai assinar o documento.", ["Certificado de exemplo · A1","Certificado de exemplo · A3"], 0, "Usar este"));
            await Foto("12-texto", () => filaDialogos.PedirTextoAsync("Criar pasta", "Nome da pasta", "Documentos complementares"));
            await Foto("13-informacao", () => filaDialogos.InformarAsync("O rascunho mudou", "Confira a lista atualizada antes de retomar."));
            await Foto("25-atalhos", MostrarAtalhosAsync);
            await Foto("26-licencas", MostrarLicencaPdfJsAsync);
            await Foto("27-calibrar", () => ValoresPdfAsync("Calibrar escala", "Comprimento conhecido (m)"));
            await Foto("28-gabarito", () => ValoresPdfAsync("Gabarito · Vaga acessível", "Largura (m)", "Comprimento (m)"));
            await Foto("29-categorias", PersonalizarPdfAsync);
            await Foto("30-verificacoes", EscolherVarreduraPdfAsync);
            await Foto("31-busca-pdf", () => PedirBuscaPdfAsync("Texto ou elemento livre", "Planta baixa"));
            await Foto("32-anexos-pdf", () => PerguntarAnexosPdfAsync("Projeto completo", ["Planta.pdf", "Fachadas.pdf", "Cortes.pdf"]));
            await Foto("33-favorito-pdf", () => EditarFavoritaPdfAsync("Quais são as dimensões da vaga acessível?"));
            await Foto("34-segunda-opiniao", () => SegundaOpiniaoPdfAsync(ModeloPrancha.Ler(ModeloPrancha.Padrao).Nome,
                [new ModeloPrancha(Provedor.Claude, AjustesDoComparativo.Padrao(Provedor.Claude).Modelo)]));
            await Foto("35-fonte-pdf", () => MostrarFontePdfAsync(new FontePrancha(1, "kit/exemplo", "Memorial de exemplo", 2,
                "O acesso principal está indicado na planta do pavimento térreo.")));
            await Foto("36-cad-salvar", () => filaDialogos.MostrarAsync(DialogoSalvarDesenho("Planta de exemplo.dwg"), Glifos.SalvarComo));
            await Foto("37-processo-email", () => EscolherProcessoCorreioAsync([processo], true));
            await Foto("38-email-sem-processo", () => EscolherProcessoCorreioAsync([], true));
            await Foto("39-pasta-email", () => EscolherSubpastaDoCorreioAsync(processo, ["DOCUMENTOS", "PROJETOS"]));
            await Foto("40-anexos-salvos", () => filaDialogos.MostrarAsync(
                DialogoAnexosSalvos(2, Path.Combine(processo.NomePasta, "DOCUMENTOS"), []), Glifos.Concluido));
            var alvara = new LinhaAlvara(new Alvara(2018, "Exemplo", "0001/2018", "Residência", "", "", ""), ["Alvará.pdf", "Projeto.pdf"]);
            await Foto("41-documentos-alvara", () => filaDialogos.MostrarAsync(PaginaAlvaras.DialogoArquivosAlvara(alvara), Glifos.Documento));
            await Foto("42-imovel-alvara", () => EscolherImovelDoAlvaraAsync(alvara,
                ["Rua de exemplo, 10 · Lote 01", "Rua de exemplo, 12 · Lote 02"]));
            await Foto("43-conflito-planilha", () => PerguntarConflitoPlanilhaAsync(
                "A situação de 0001/2099 mudou desde a última leitura da planilha.", false));
            await Foto("44-extensoes", () => filaDialogos.MostrarAsync(DialogoExtensoesWhatsApp(true, false).Dialogo, Glifos.Gerenciar));

            var perfil = AjustesDoComparativo.Padrao(Provedor.ChatGpt);
            var (escolha, formulario) = MontarFormularioComparativo(Provedor.ChatGpt, perfil, null, [processo]);
            formulario.Acrescentar(true, ["Projeto original.pdf"]);
            formulario.Acrescentar(false, ["Projeto revisado.pdf"]);
            await Foto("45-comparativo", () => filaDialogos.MostrarAsync(escolha, Glifos.Comparar));
            using var cancelamento = new CancellationTokenSource();
            await Foto("46-comparando", () => MostrarAndamentoComparativoAsync(new ComparativoEmCurso {
                Cancelamento = cancelamento, Destino = exemplo, Linha = "Conferindo as duas versões do projeto."
            }));
            (IReadOnlyList<ModeloIa>, PerfilDoPlugin?, string?) Catalogo(Provedor _) =>
                ([new ModeloIa(perfil.Modelo, perfil.Modelo, ["medium", "high"], perfil.Esforco)], new PerfilDoPlugin(perfil.Modelo, perfil.Esforco), null);
            await Foto("47-reauditoria", () => DialogoReauditoriaAsync(Provedor.ChatGpt, EtapaRefeita.Auditoria, 0, null, false, Catalogo));
            await Foto("48-reauditoria-instrucao", () => DialogoReauditoriaAsync(Provedor.ChatGpt, EtapaRefeita.Auditoria, 0, null, true, Catalogo));
            await Foto("49-reauditoria-item", () => DialogoReauditoriaAsync(Provedor.ChatGpt, EtapaRefeita.Auditoria, 1, "01", false, Catalogo));

            Task Rascunhos(IReadOnlyList<LinhaRascunho> itens)
            {
                var painel = new ListaRascunhos();
                painel.Carregar(itens, false, "");
                return filaDialogos.MostrarAsync(DialogoRascunhos(painel), Glifos.Recentes);
            }
            var ficha = new FichaRascunho(processo.Pasta, TipoDespacho.Correcao, DateTimeOffset.Now, "Análise.rpmvni",
                "0001/2099", "Requerente de exemplo", "");
            await Foto("90-rascunhos", () => Rascunhos([new LinhaRascunho(ficha, true, false),
                new LinhaRascunho(ficha with { Tipo = TipoDespacho.Aprovacao, GravadoEm = ficha.GravadoEm.AddHours(-1) }, false, false)]));
            await Foto("91-rascunhos-vazios", () => Rascunhos([]));
            await Foto("92-consumo", () => ConsultarMonitorSalvoAsync(exemplo));
            await Foto("93-sem-consumo", () => ConsultarMonitorSalvoAsync(processo.Pasta));
            var conferencia = new ConferenciaNumerica("preparo", "Exemplo", "Área de projeção de 150 m² em lote de 300 m². Taxa de ocupação calculada de 50%.");
            await Foto("94-memoria", () => MostrarDialogoAsync(conferencia.Titulo, new ScrollViewer {
                Content = PaginaNovoRelatorio.MemoriaDeCalculo(conferencia, (_, _) => { }), MaxHeight = 420
            }));
            await Foto("95-evidencia", () => filaDialogos.MostrarAsync(
                PaginaNovoRelatorio.DialogoDoMonitor("01 · Área do lote", "Em análise · Preliminar"), Glifos.Grafico));
            await Foto("96-etapa", () => filaDialogos.MostrarAsync(
                PaginaNovoRelatorio.DialogoDoMonitor("Auditoria · Codex", "Sem medição."), Glifos.Grafico));
            await Foto("98-grupos-uso", () => ConsultarUsosAsync(Imoveis.ZonasPdm.Consultar("ZCC1")!));
            await CapturarPaineisAsync(dir);
        }
        await File.WriteAllTextAsync(Path.Combine(pasta, "galeria.ok"), "Diálogos, temas e comandos verificados.");
    }
}
