using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Agentes;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // --captura com PMVNI_CAPTURA_APENAS=aprendizado (desenvolvimento): só o bloco «Aprendizado do analista» dos Ajustes, com vereditos
    // fictícios gravados na pasta de dados isolada da captura. Não abre processo, não chama IA e não usa os seletores do Windows.
    async Task ConferirAprendizadoAsync(string pasta)
    {
        var raiz = PastaDados.Raiz;
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente)) ||
            !raiz.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(pasta)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("O teste do aprendizado requer uma pasta de dados isolada dentro da pasta de captura.");

        var p = PaginaDeAjustes;
        var log = Path.Combine(pasta, "aprendizado.txt");
        File.Delete(log);
        void Conferir(bool ok, string etapa)
        {
            if (!ok || ultimoErroInesperado != default) throw new InvalidOperationException(etapa);
            File.AppendAllText(log, etapa + Environment.NewLine);
        }
        async Task Aguardar(Func<bool> pronto, string etapa)
        {
            var limite = Environment.TickCount64 + 15000;
            do
            {
                await Task.Delay(50);
                if (pronto()) { Conferir(true, etapa); return; }
            } while (Environment.TickCount64 < limite);
            Conferir(false, etapa);
        }
        async Task Fotografar(string nome)
        {
            p.BotaoApagarAprendizado.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 1.0, AnimationDesired = false });
            await Task.Delay(700);
            await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, nome));
        }

        // Exercita a tela real sem acessar o servidor IMAP ou abrir arquivos do usuário.
        await MudarModuloAsync(Modulo.Relatorios);
        Pmvni.Correio.ProjetoImap Exemplo(uint uid, int n, string processo, string nome, char grupo) =>
            new($"teste{grupo}", $"{processo} - 2026-12-30 - {nome}.pdf", n, new string((char)('a' + uid), 64),
                new string(grupo, 64), uid, 9, 823_000 + uid, new DateTimeOffset(2026, 12, 30, 10, (int)uid, 0, TimeSpan.FromHours(-3)));
        MostrarProjetosImap(true, [Exemplo(1,1,"3210-2026","Marina do Vale",'b'),Exemplo(2,2,"3210-2026","Marina do Vale",'b'),
            Exemplo(3,1,"2814-2026","Renata Nunes",'d'), Exemplo(4,1,"1729-2025","José da Silva",'e'),
            Exemplo(5,1,"3210-2026","Marina do Vale",'f') with
            {
                Id = "pmvni_desp_teste", Processo = "3210-2026 - Marina do Vale", AnoProcesso = 2026,
                Etapa = "DESPACHO 01 - 2026-12-30", Nome = "DESPACHO_APROVACAO_3210_2026.pdf",
                Pasta = "PROCESSOS/2026/3210-2026 - Marina do Vale/DESPACHOS/DESPACHO 01 - 2026-12-30"
            }]);
        await Task.Delay(450);
        var painelImap = PaginaDeProjetosImap;
        Raiz.UpdateLayout();
        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, "projetos-aprovados.png"));
        // Integrar transfere o título e os comandos para o cartão da faixa. TopoDaFaixa fica vazio.
        static bool VisivelImap(FrameworkElement elemento) => elemento.IsLoaded && elemento.ActualWidth > 0 &&
            elemento.ActualHeight > 0 && Trabalhando.VisivelDeFato(elemento);
        await Aguardar(() =>
        {
            if (!projetosImapAbertos || !VisivelImap(painelImap) || !VisivelImap(Faixa.CartaoFaixa) ||
                !Faixa.TemTitulo || !ReferenceEquals(Faixa.Definicao, Faixas.ProjetosAprovados)) return false;
            var topo = NosDe(Faixa.CartaoFaixa).OfType<FrameworkElement>().ToArray();
            var botoes = topo.OfType<Button>().Where(VisivelImap)
                .Select(b => Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(b)).ToHashSet(StringComparer.Ordinal);
            return topo.OfType<TextBlock>().Any(t => t.Text == "Processos aprovados" && VisivelImap(t)) &&
                botoes.IsSupersetOf(["ProjetosImapVoltar", "ProjetosImapAtualizar", "ProjetosImapAbrir", "ProjetosImapSalvar"]);
        }, "Relatórios abre Processos aprovados com faixa própria");
        T ControleImap<T>(string id) where T:FrameworkElement => NosDe(painelImap).OfType<T>().Single(x =>
            Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(x) == "ProjetosImap" + id);
        var buscaImap = ControleImap<TextBox>("Busca");
        var viasImap = ControleImap<ListView>("Vias");
        var despachosImap = ControleImap<ListView>("Despachos");
        var processosImap = ControleImap<ListView>("Processos");
        static bool TextoNaLista(ListView lista, string texto) => NosDe(lista).OfType<TextBlock>()
            .Any(t => t.Text == texto && VisivelImap(t));
        await Aguardar(() => TextoNaLista(viasImap, "3210-2026 - 2026-12-30 - Marina do Vale.pdf") &&
            (!VisivelImap(processosImap) || TextoNaLista(processosImap, "Marina do Vale")) &&
            (!VisivelImap(despachosImap) || TextoNaLista(despachosImap, "DESPACHO_APROVACAO_3210_2026.pdf")),
            "As linhas visíveis mostram o requerente e os nomes dos PDFs");
        buscaImap.Text = "3210";
        await Aguardar(() => viasImap.Items.Count == 2, "Primeira via e coassinatura agrupadas por processo");
        await Aguardar(() => despachosImap.Items.Count == 1, "Despacho do mesmo processo na coluna própria");
        buscaImap.Text = "Renata";
        await Aguardar(() => viasImap.Items.Count == 1 && despachosImap.Items.Count == 0 &&
            TextoNaLista(viasImap, "2814-2026 - 2026-12-30 - Renata Nunes.pdf"), "Filtro de projetos por requerente");
        buscaImap.Text = "";
        MostrarProjetosImap(false);
        Conferir(!projetosImapAbertos, "Voltar de Processos aprovados preserva a página de Relatórios");

        ArmazemDeVereditos.Apagar(raiz);
        ArmazemDeVereditos.DefinirUsarLicoes(raiz, true);
        await MudarModuloAsync(Modulo.Ajustes);
        p.MostrarCategoria(CategoriasAjustes.Sobre);
        await Task.Delay(500);
        if (p.Menu.IsPaneOpen && NosDe(p.Menu).OfType<Grid>().FirstOrDefault(g => g.Name == "PaneContentGrid") is { } barra)
        {
            await CapturaXaml.CapturarXamlAsync(barra, Path.Combine(pasta, "ajustes-barra.png"));
            Conferir(barra.Margin.Top >= 0 && barra.Padding.Bottom >= 2,
                "Configurações com contorno superior e recuo sob Sistema");
            var pastas = p.Menu.MenuItems.OfType<NavigationViewItem>().Single(i => (string)i.Tag == CategoriasAjustes.Pastas);
            var titulo = NosDe(pastas).OfType<TextBlock>().FirstOrDefault(t => t.Text == (string)pastas.Content);
            if (titulo != null)
                Conferir(!titulo.IsTextTrimmed, "Pastas e fontes de dados sem corte na barra de Configurações");
        }
        p.MostrarCategoria(CategoriasAjustes.Geral);
        await Task.Delay(350);
        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, "ajustes-gerais.png"));
        // A pasta desta captura é isolada. Não alterar as preferências do perfil em uso.
        var interruptor = p.AlternarJanela;
        var inicial = interruptor.IsOn;
        try
        {
            foreach (var ligado in new[] { false, true })
            {
                interruptor.IsOn = ligado;
                await Task.Delay(300);
                await CapturaXaml.CapturarXamlAsync(interruptor, Path.Combine(pasta, ligado ? "ligado.png" : "desligado.png"));
            }
        }
        finally { interruptor.IsOn = inicial; }
        p.MostrarCategoria(CategoriasAjustes.Ia);
        await Aguardar(() => p.TextoResumoAprendizado.Text == TextosDoAprendizado.SemRegistro, "Sem registro: o bloco avisa que ainda não há nada");
        Conferir(p.AlternarUsarLicoes.IsOn && !p.BotaoExportarAprendizado.IsEnabled && !p.BotaoApagarAprendizado.IsEnabled
            && p.TextoRetiradosAprendizado.Visibility == Visibility.Collapsed && p.TextoAcrescentadosAprendizado.Visibility == Visibility.Collapsed
            && p.TextoGabaritoAprendizado.Visibility == Visibility.Collapsed, "Sem registro: lições ligadas, botões desligados e listas ocultas");
        await Fotografar("aprendizado-vazio.png");

        foreach (var v in VereditosFicticios()) ArmazemDeVereditos.Gravar(raiz, v);
        await MostrarAprendizadoAsync();
        var resumo = LicoesDoAnalista.Resumir(ArmazemDeVereditos.Ler(raiz));
        Conferir(resumo.Relatorios == 3 && p.TextoResumoAprendizado.Text == TextosDoAprendizado.Resumo(resumo), "Com registro: os números aparecem em frases");
        Conferir(p.TextoRetiradosAprendizado.Visibility == Visibility.Visible && p.TextoRetiradosAprendizado.Text == TextosDoAprendizado.Retirados(resumo)
            && p.TextoAcrescentadosAprendizado.Visibility == Visibility.Visible && p.TextoAcrescentadosAprendizado.Text == TextosDoAprendizado.Acrescentados(resumo),
            "Com registro: os itens mais retirados e os acrescentados aparecem em listas curtas");
        Conferir(p.BotaoExportarAprendizado.IsEnabled && p.BotaoApagarAprendizado.IsEnabled, "Com registro: exportar e apagar ficam disponíveis");
        var proposta = CentralDeConhecimento.Propor(raiz, "OF-COTAS", "leitura",
            "Somar cotas parciais entre as mesmas faces antes de comparar com o total.", DateTimeOffset.UtcNow);
        await MostrarAprendizadoAsync();
        Conferir(p.BotaoConhecimento.IsEnabled && p.TextoConhecimento.Text.Contains("1 pendente"),
            "Uma proposta fica disponível para revisão.");
        await Fotografar("aprendizado.png");
        async Task FotografarDialogo(ContentDialog dialogo, string nome, Func<Task>? testar = null)
        {
            var exibicao = filaDialogos.MostrarAsync(dialogo, Glifos.Livro);
            try
            {
                await Aguardar(() => dialogo.IsLoaded && dialogo.ActualWidth > 0, "Diálogo visível · " + nome);
                if (testar is not null) await testar();
                await Task.Delay(450);
                await CapturaXaml.CapturarXamlAsync(dialogo, Path.Combine(pasta, nome + ".png"));
            }
            finally { dialogo.Hide(); }
            await exibicao;
        }
        var f = FormularioDeOrientacao("OF-COTAS", "leitura", null, []);
        Conferir(!f.Dialogo.IsPrimaryButtonEnabled, "Sem orientação, o envio da proposta fica desabilitado.");
        f.Texto.Text = "Conferir o processo 0001/2099.";
        await Task.Delay(100);
        Conferir(!f.Dialogo.IsPrimaryButtonEnabled, "O formulário bloqueia o número do processo.");
        f.Texto.Text = proposta.Texto;
        await FotografarDialogo(f.Dialogo, "ensinar", async () =>
        {
            await Aguardar(() => f.Dialogo.IsPrimaryButtonEnabled, "O formulário aceita um método geral com tema e motivo.");
            f.Texto.Text = "Citar a matrícula nº 123456.";
            await Aguardar(() => !f.Dialogo.IsPrimaryButtonEnabled, "A edição com identificador bloqueia o botão.");
            f.Texto.Text = proposta.Texto;
            await Aguardar(() => f.Dialogo.IsPrimaryButtonEnabled, "O botão volta após corrigir a frase.");
        });
        var revisao = DialogoDeOrientacoes(CentralDeConhecimento.Ler(raiz), true);
        await FotografarDialogo(revisao.Dialogo, "revisar");
        Conferir(revisao.Dialogo.PrimaryButtonText == "Aprovar" && revisao.Dialogo.SecondaryButtonText == "Recusar",
            "A Central permite decidir sobre uma proposta.");
        CentralDeConhecimento.Decidir(raiz, proposta, true, DateTimeOffset.UtcNow);
        var historico = new RevisaoHistorica(new string('f', 64), DateTimeOffset.UtcNow, true, 2, 1, 2, 3, 7, 1, 2, 1, 2,
            1, [new("NAO_COMPROVADO", "ATENDE", 1), new("NAO_COMPROVADO", "NAO_ATENDE", 1)], ["OF-COTAS"], ["OF-COTAS"], 0, 1);
        HistoricoDasRevisoes.Gravar(raiz, new([historico], 1, 1, 0, 0, DateTimeOffset.UtcNow));
        await MostrarAprendizadoAsync();
        Conferir(p.BotaoIndicadoresRevisoes.IsEnabled && p.TextoEstadoDasRevisoes.Text.Contains("2 de 11") &&
            p.TextoConhecimento.Text.Contains("1 aprovada"), "O painel reúne histórico e revisões locais e separa a orientação aprovada.");
        var indicadores = DialogoDeIndicadores(PainelDoConhecimento.Ler(raiz, ArmazemDeVereditos.Ler(raiz)), false,
            [new(Provedor.ChatGpt, new Version(1, 0, 0), 4, 4, 13800, 3, 2.3, 3, 6, 0)]);
        await FotografarDialogo(indicadores.Dialogo, "indicadores", async () =>
        {
            var versoes = NosDe(indicadores.Dialogo).OfType<Expander>().Single(x => x.Header as string == "Consumo e revisões por versão");
            versoes.IsExpanded = true;
            await Task.Delay(400);
            versoes.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 1.0, AnimationDesired = false });
            Conferir(versoes.IsExpanded, "A consulta por provedor e versão expande no painel.");
        });
        await Fotografar("aprendizado-com-historico.png");

        p.AlternarUsarLicoes.IsOn = false;
        await Aguardar(() => !ArmazemDeVereditos.UsarLicoes(raiz), "Desligar «Usar as lições» guarda a escolha");
        var references = Path.Combine(pasta, "copia-ficticia", "references");
        Conferir(!LicoesDoAnalista.Entregar(raiz, references, DateTimeOffset.UtcNow) && !File.Exists(Path.Combine(references, LicoesDoAnalista.NomeDoArquivo)),
            "Desligado: a cópia do plugin não recebe o arquivo de lições");
        await MostrarAprendizadoAsync();
        Conferir(!p.AlternarUsarLicoes.IsOn, "Desligado: a chave continua desligada ao reler");
        p.AlternarUsarLicoes.IsOn = true;
        await Aguardar(() => ArmazemDeVereditos.UsarLicoes(raiz), "Ligar de novo guarda a escolha");
        Conferir(LicoesDoAnalista.Entregar(raiz, references, DateTimeOffset.UtcNow) && File.Exists(Path.Combine(references, LicoesDoAnalista.NomeDoArquivo)),
            "Ligado: a cópia do plugin recebe o arquivo de lições");

        await Task.Run(() => ArmazemDeVereditos.Apagar(raiz));
        await MostrarAprendizadoAsync();
        Conferir(p.TextoResumoAprendizado.Text == TextosDoAprendizado.SemRegistro && !p.BotaoApagarAprendizado.IsEnabled && p.AlternarUsarLicoes.IsOn,
            "Apagado: o bloco volta ao começo e a preferência fica");
        Conferir(!p.BotaoConhecimento.IsEnabled && !p.BotaoIndicadoresRevisoes.IsEnabled, "Apagar também limpa orientações e histórico.");
        await ConferirMonitorDeAnaliseAsync(pasta, Conferir);
        FecharPaginaNovoRelatorio();
        var recusas = Enumerable.Range(1, 29).Select(i =>
            $"Linha {i} · Ambiente de teste · Vão J{i:00}. A área não pôde ser incorporada sem alterar a estrutura da linha.").ToArray();
        MostrarResultadoDaMescla("Reauditoria", EtapaRefeita.Auditoria,
            new ResultadoDaIa.Mescla(null, 2, [], recusas.Length) { LinhasIncompativeis = recusas },
            AvisoDaEntrega.CoberturaDaReauditoria(true, false, 32, 33, 28, 8, false));
        Conferir(AvisoDoModulo.Message.Contains("32/33") && AvisoDoModulo.Message.Contains("29 linhas"),
            "A cobertura parcial e as linhas preservadas aparecem no mesmo aviso.");
        await Aguardar(() => AvisoDoModulo is { IsOpen: true, Severity: InfoBarSeverity.Warning, ActionButton: Button
            { IsLoaded: true, ActualWidth: > 0, Content: "Conferir linhas" } }, "As linhas mantidas têm um aviso com botão acessível.");
        ((IInvokeProvider)new ButtonAutomationPeer((Button)AvisoDoModulo.ActionButton)).Invoke();
        ContentDialog? detalhe = null;
        await Aguardar(() => (detalhe = VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot)
            .Select(x => x.Child).OfType<ContentDialog>().FirstOrDefault(d => d.IsLoaded && d.ActualWidth > 0 &&
                Equals(d.Title, "Linhas mantidas na reauditoria"))) is not null, "O botão abre a lista de diferenças.");
        try
        {
            await Task.Delay(450);
            Conferir(detalhe!.Content is ScrollViewer { ScrollableHeight: > 0, Content: TextBlock { IsTextSelectionEnabled: true } linhas }
                && linhas.Text == string.Join(Environment.NewLine + Environment.NewLine, recusas),
                "A lista permite rolar e copiar todas as linhas preservadas.");
            await CapturaXaml.CapturarXamlAsync(detalhe, Path.Combine(pasta, "linhas-mantidas.png"));
        }
        finally { detalhe!.Hide(); }
        await Aguardar(() => !detalhe.IsLoaded, "A lista de diferenças fecha.");
        foreach (var junto in new[] { false, true })
        {
            const string alerta = "Índices, linha 2 (TO). O resultado escrito não reproduz a operação. Confira a conta e os operandos.";
            var mescla = junto ? new ResultadoDaIa.Mescla(null, 2, [], recusas.Length) { LinhasIncompativeis = recusas }
                : new ResultadoDaIa.Mescla(null, 0, [], 0);
            MostrarResultadoDaMescla("Reauditoria", EtapaRefeita.Auditoria, mescla, junto ? "32/33 itens." : null, [alerta]);
            var rotulo = junto ? "Conferir linhas" : "Conferir índices";
            await Aguardar(() => AvisoDoModulo is { IsOpen: true, Severity: InfoBarSeverity.Warning,
                ActionButton: Button { IsLoaded: true, ActualWidth: > 0 } botao } && Equals(botao.Content, rotulo)
                && AvisoDoModulo.Message.Contains("índices da proposta") && AvisoDoModulo.Message.Contains("32/33") == junto,
                "A ressalva da tabela permanece separada da cobertura e das linhas preservadas.");
            ((IInvokeProvider)new ButtonAutomationPeer((Button)AvisoDoModulo.ActionButton)).Invoke();
            ContentDialog? dialogoIndices = null;
            await Aguardar(() => (dialogoIndices = VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot)
                .Select(x => x.Child).OfType<ContentDialog>().FirstOrDefault(d => d.IsLoaded && d.ActualWidth > 0 &&
                    Equals(d.Title, "Conferência da proposta da IA"))) is not null, "O botão abre os índices para conferência.");
            try
            {
                await Task.Delay(450);
                Conferir(dialogoIndices!.Content is ScrollViewer { Content: TextBlock { IsTextSelectionEnabled: true } lista }
                    && lista.Text.Contains(alerta) && lista.Text.Contains(recusas[^1]) == junto,
                    "Os avisos da proposta e as linhas preservadas ficam disponíveis na mesma janela.");
                if (!junto) await CapturaXaml.CapturarXamlAsync(dialogoIndices, Path.Combine(pasta, "indices-proposta.png"));
            }
            finally { dialogoIndices!.Hide(); }
            await Aguardar(() => !dialogoIndices.IsLoaded, "A conferência dos índices fecha.");
        }
        MostrarResultadoDaMescla("Reauditoria", EtapaRefeita.Auditoria, new ResultadoDaIa.Mescla(null, 0, [], 0));
        Conferir(AvisoDoModulo is { Severity: InfoBarSeverity.Success, ActionButton: null },
            "O resultado seguinte limpa o botão e os detalhes anteriores.");
        File.WriteAllText(Path.Combine(pasta, "aprendizado.ok"), "ok");
    }

    // Dados inventados da execução. O modo de captura nunca inicia um provedor.
    async Task ConferirMonitorDeAnaliseAsync(string pasta, Action<bool, string> conferir)
    {
        await MudarModuloAsync(Modulo.Relatorios);
        novoRelatorioAberto = true;
        AtualizarPaginasDeRelatorios();
        var grupos = new[] { "Documentos", "Matrícula", "Passeios e terreno", "Zona", "Cotas e compatibilização",
            "Áreas e índices", "Afastamentos", "Ambientes", "Circulações", "Rota acessível", "Vagas e manobra",
            "Cobertura", "Incêndio", "Regularização", "Consolidação" };
        int[][] secoes = [[1, 2], [3], [4, 19], [5, 23], [6, 7, 25], [8, 9], [10, 11], [12, 13, 14],
            [15, 16], [17], [18], [20, 21], [22], [24], [26, 27, 28]];
        var rodadas = grupos.Select((nome, i) => new RodadaDoMonitorChatGpt(new(i + 1, "modelo de teste", "medium"),
            [new(i + 1, nome, secoes[i])], true)
        {
            Plano = secoes[i].Select(n => new PassoDoPlanoChatGpt(n, "concluida",
                n is 22 or 24 ? "NÃO APLICÁVEL" : n == 9 ? "NÃO VERIFICÁVEL" : "ANALISADO")).ToArray(),
            PerfilConfirmado = true, Vinculadas = 6, Registradas = 5
        }).ToList();
        var monitor = new MonitorAnaliseChatGpt(rodadas, "CONSULTADA", 1)
        {
            Evidencias = 75, Vinculadas = 63, Auditoria = new(20, 35, false), Revisao = new(14, 5),
            Resultados = new(16, 10, 6, 2, 1, 35)
        };
        NR.MostrarIdentificacao("Processo de teste", "Dados fictícios");
        NR.ProvedorDoMonitor = Provedor.ChatGpt;
        NR.MonitorChatGpt = monitor;
        NR.MostrarExecucao(true);
        var etapas = FluxoNovoRelatorio.Etapas("auditar_relatorio", "EM_ANDAMENTO", OrquestradorAnalise.EtapasAnaliseChatGpt);
        NR.MostrarResumo(true, null, etapas, "ChatGPT", "Conferindo as evidências do relatório");
        NR.MostrarRelogios(TimeSpan.FromMinutes(14), DateTimeOffset.Now);
        await Task.Delay(850);
        conferir(NR.MonitorNativo.ActualWidth > 0 && NR.PercentualExibido == $"{monitor.PercentualDoFluxo(true, false, Provedor.ChatGpt):0.#}%",
            "O andamento considera o preparo, os resultados, as confirmações de grupos e a revisão parcial.");
        await CapturaXaml.CapturarXamlAsync(NR.MonitorNativo, Path.Combine(pasta, "monitor-resumo.png"));
        NR.MenuMonitor.SelectedItem = NR.MenuMonitor.MenuItems.OfType<NavigationViewItem>().Single(i => Equals(i.Content, "Etapas"));
        await Task.Delay(800);
        await CapturaXaml.CapturarXamlAsync(NR.MonitorNativo, Path.Combine(pasta, "monitor-etapas.png"));
        NR.MonitorChatGpt = monitor with { Auditoria = new(35, 35, true), Revisao = new(28, 8, true) };
        conferir(NR.PercentualExibido != "100%", "A revisão completa ainda aguarda a entrega.");
        NR.MostrarResumo(false, null, etapas.Select(e => (e.Nome, EstadoEtapa.Feita)).ToArray(), "ChatGPT", resultado: "concluida");
        conferir(NR.PercentualExibido == "100%", "A entrega confirmada conclui o indicador.");
        conferir(NR.SituacaoExibida == "Análise concluída", "A entrega integral mostra a conclusão.");
        NR.MonitorChatGpt = monitor;
        NR.MostrarResumo(false, null, etapas.Select(e => (e.Nome, EstadoEtapa.Feita)).ToArray(), "ChatGPT", resultado: "concluida");
        conferir(NR.SituacaoExibida == "Entrega com conferência pendente" && NR.PercentualExibido == "100%",
            "A entrega com lacunas informa que falta conferir a cobertura técnica.");
        NR.MenuMonitor.SelectedItem = NR.MenuMonitor.MenuItems.OfType<NavigationViewItem>().Single(i => Equals(i.Content, "Resumo"));
        await Task.Delay(800);
        conferir(NosDe(NR.MonitorNativo).OfType<TextBlock>().Any(t => t.Text == "03 Auditar relatório · Conferir"),
            "A auditoria com lacunas mantém o aviso próprio na trilha da entrega.");
        await CapturaXaml.CapturarXamlAsync(NR.MonitorNativo, Path.Combine(pasta, "monitor-pendente.png"));
        NR.MostrarExecucao(false);
    }

    /// <summary>Três relatórios fictícios revistos (nenhum dado de processo real).</summary>
    static IEnumerable<VereditoDoRelatorio> VereditosFicticios()
    {
        static ItemDoVeredito Item(string id, string titulo, string destino, int grupo, int secao, string? redacao = null, bool noDespacho = false) => new()
        {
            Item = "it_" + Guid.NewGuid().ToString("N"), Id = id, IdOriginal = id, Titulo = titulo, Grupo = grupo, Secao = secao, Destino = destino,
            SituacaoOriginal = "NAO_ATENDE", SituacaoFinal = "NAO_ATENDE", NoDespacho = noDespacho,
            Providencia = redacao is null ? ItemDoVeredito.Original : ItemDoVeredito.AMao, TextoDaProvidencia = redacao,
            CamposAlterados = redacao is null ? [] : ["providencia"],
        };
        var acrescentado = new ItemAcrescentado("Falta o projeto de drenagem (fictício)", "Apresentar o projeto de drenagem pluvial.", "NAO_ATENDE", 7, 10,
            ItemAcrescentado.DoAnalista);
        for (var n = 1; n <= 3; n++)
            yield return new VereditoDoRelatorio
            {
                Relatorio = new string((char)('a' + n), 64), Em = new DateTimeOffset(2099, 3, n, 12, 0, 0, TimeSpan.Zero),
                Origem = VereditoDoRelatorio.DoDespacho, Despacho = new DespachoDoVeredito("Correcao", new DateTimeOffset(2099, 3, n, 12, 0, 0, TimeSpan.Zero)),
                Itens =
                [
                    Item("OF-EXEMPLO-A", "Afastamento lateral (exemplo fictício)", n == 1 ? ItemDoVeredito.Editado : ItemDoVeredito.Removido, 7, 10,
                        n == 1 ? "Cotar o afastamento lateral na implantação." : null, noDespacho: n == 1),
                    Item("OF-EXEMPLO-B", "Titularidade do imóvel (exemplo fictício)", ItemDoVeredito.Mantido, 1, 1, noDespacho: true),
                    Item("GT-EXEMPLO-C", "Faixa não edificável (exemplo fictício)", n == 3 ? ItemDoVeredito.Removido : ItemDoVeredito.Mantido, 3, 5),
                ],
                Acrescentados = n == 2 ? [] : [acrescentado],
            };
    }
}
