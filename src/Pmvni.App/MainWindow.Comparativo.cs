using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>2026-12-06: Relatórios › Comparar projetos. Um formulário escolhe os arquivos dos projetos A e B, a IA do plugin do comparativo
/// (Ajustes › Modelos da análise › Comparativo de projetos) compara e o Editor monta o relatório comparativo, que é importado e aberto.
/// A comparação roda em segundo plano: o diálogo de andamento pode ser fechado e reaberto pelo mesmo cartão; nada impede o relatório.</summary>
public sealed partial class MainWindow
{
    /// <summary>A comparação em curso (uma de cada vez).</summary>
    ComparativoEmCurso? comparativo;
    bool preparandoComparativo;
    bool entregandoComparativo;

    sealed class ComparativoEmCurso
    {
        public required CancellationTokenSource Cancelamento { get; init; }
        public string Linha { get; set; } = "Preparando a comparação.";
        public ContentDialog? Dialogo { get; set; }
        public TextBlock? Texto { get; set; }
    }

    void IniciarComparativo()
    {
        // Fora da fila de comandos: o formulário e o andamento são diálogos, e a comparação leva minutos.
        manipuladores[ComandosApp.RelatoriosComparar] = async () => await TentarAsync(CompararProjetosAsync);
    }

    async Task CompararProjetosAsync()
    {
        if (comparativo is { } emCurso) { await MostrarAndamentoComparativoAsync(emCurso); return; }
        if (preparandoComparativo || entregandoComparativo) return;
        preparandoComparativo = true;
        try
        {
        var raizDados = PastaDados.Raiz;
        if (await Task.Run(() => EntregaDoComparativo.Pendente(raizDados)) is { } entrega)
        {
            var pendente = new ContentDialog
            {
                Title = "Comparativo pendente de abertura",
                Content = VisualDialogos.Texto("Você pode concluir a entrega sem repetir a comparação com a IA.\n\n" + entrega.Destino, "PmvniAjusteTitulo"),
                PrimaryButtonText = "Retomar entrega", SecondaryButtonText = "Nova comparação",
                CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Primary,
            };
            var escolha = await filaDialogos.MostrarAsync(pendente, Glifos.Comparar);
            if (escolha == ContentDialogResult.Primary) await EntregarComparativoAsync(entrega);
            if (escolha != ContentDialogResult.Secondary) return;
        }
        var provedor = AjustesDoComparativo.Plugin(raizDados);
        var pecas = await LerPecasAsync();
        var perfil = PerfilDoComparativo(provedor);
        var raizProcessos = ajustes.PastaProcessosEfetiva;
        IReadOnlyList<Processo> processos;
        try { processos = await Task.Run(() => Directory.Exists(raizProcessos) ? Processos.Listar(raizProcessos, CancellationToken.None).Itens : (IReadOnlyList<Processo>)[]); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { processos = []; }

        var motivo = OrquestradorComparativo.MotivoDoPlugin(provedor, pecas);
        var (d, f) = MontarFormularioComparativo(provedor, perfil, motivo, processos);
        async Task Escolher(bool a)
        {
            var arquivos = await Perguntas.Atual.AbrirArquivosAsync();
            if (arquivos is { Count: > 0 }) f.Acrescentar(a, arquivos);
        }
        f.BotaoArquivosA.Click += async (_, _) => await TentarAsync(() => Escolher(true));
        f.BotaoArquivosB.Click += async (_, _) => await TentarAsync(() => Escolher(false));
        if (await filaDialogos.MostrarAsync(d, Glifos.Comparar) != ContentDialogResult.Primary || !f.Completo || motivo is not null) return;

        // O destino: na etapa do processo (RELATÓRIO NN - data), ou onde o usuário escolher.
        var hoje = DateOnly.FromDateTime(DateTime.Now);
        var processo = f.Processo;
        var (protocolo, nomeArquivo) = FluxoNovoRelatorio.IdentificacaoDoComparativo(processo);
        string? destino;
        if (processo is not null)
        {
            var etapa = Etapas.SugerirPastaRelatorio(processo.Pasta, hoje);
            destino = NomesArquivo.Livre(etapa, nomeArquivo);
        }
        else
        {
            destino = await Perguntas.Atual.SalvarArquivoAsync(nomeArquivo, ".rpmvni");
            if (destino is null || !DestinoNovo(destino)) return;
        }

        var (ladoA, ladoB) = await PrepararLadosComparativoAsync(f);
        var dados = new DadosDoComparativo(protocolo, processo?.Requerente, f.Tipo, f.Pedido, ladoA, ladoB,
            Pmvni.Composicao.Profissional.Atual?.NomeLinha, Pmvni.Composicao.Profissional.Atual?.Cargo(), hoje);
        var pedido = new PedidoComparativo(provedor, pecas, raizDados, dados)
        {
            RotaCodex = ajustes.RotaCodex, PastaKitSessao = ajustes.PastaKitEfetiva, Perfil = perfil,
            Destino = destino,
        };
        var c = new ComparativoEmCurso { Cancelamento = new CancellationTokenSource() };
        comparativo = c;
        var progresso = new Progress<string>(linha =>
        {
            c.Linha = linha;
            if (c.Texto is { } t) t.Text = linha;
        });
        var tarefa = Task.Run(() => new OrquestradorComparativo().ExecutarAsync(pedido, progresso, c.Cancelamento.Token));
        _ = ConcluirComparativoAsync(c, tarefa);
        preparandoComparativo = false;
        await MostrarAndamentoComparativoAsync(c);
        }
        finally { preparandoComparativo = false; }
    }

    static Task<(LadoComparado A, LadoComparado B)> PrepararLadosComparativoAsync(FormularioComparativo f)
    {
        // Rotulo lê TextBox.Text. Só a leitura dos arquivos e o cálculo dos hashes saem da thread da janela.
        var rotuloA = f.Rotulo(true);
        var rotuloB = f.Rotulo(false);
        var arquivosA = f.ArquivosA.ToArray();
        var arquivosB = f.ArquivosB.ToArray();
        return Task.Run(() => (OrquestradorComparativo.Lado(rotuloA, arquivosA), OrquestradorComparativo.Lado(rotuloB, arquivosB)));
    }

    /// <summary>O diálogo do formulário: o plugin e o modelo dos Ajustes, o aviso quando não pode começar e "Comparar" só com os dois lados.</summary>
    (ContentDialog Dialogo, FormularioComparativo Formulario) MontarFormularioComparativo(Provedor provedor, PerfilComparativo perfil, string? motivo,
        IReadOnlyList<Processo> processos)
    {
        var f = new FormularioComparativo();
        f.DefinirProcessos(processos, processoNR);
        f.TextoPlugin.Text = $"Plugin {Provedores.Nome(provedor)} ({OrquestradorComparativo.NomeDoPlugin(provedor)}), modelo {CatalogoIa.NomeDe(perfil.Modelo)}, "
            + $"nível de inteligência {CatalogoIa.NomeNivel(perfil.Esforco).ToLowerInvariant()}. Para trocar, abra Ajustes › Modelos da análise › Comparativo de projetos.";
        if (motivo is not null) { f.AvisoPlugin.Title = "O comparativo não pode começar"; f.AvisoPlugin.Message = motivo; f.AvisoPlugin.IsOpen = true; }
        var d = new ContentDialog
        {
            Title = "Comparar projetos", Content = new ScrollViewer { Content = f, MaxHeight = 640 },
            PrimaryButtonText = "Comparar", CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Primary,
        };
        d.Resources["ContentDialogMaxWidth"] = 820.0;
        void Habilitar() => d.IsPrimaryButtonEnabled = f.Completo && motivo is null;
        f.Mudou += Habilitar;
        Habilitar();
        return (d, f);
    }

    /// <summary>Desenvolvimento (modo --captura): o formulário do Comparar projetos com o par fictício de tests\corpus\comparativo
    /// (comparativo-formulario.png). O diálogo abre, é capturado e fecha; nada é comparado.</summary>
    internal async Task CapturarComparativoAsync(string pasta)
    {
        await MudarModuloAsync(Modulo.Relatorios);
        await LerPecasAsync();
        var provedor = AjustesDoComparativo.Plugin(PastaDados.Raiz);
        var (d, f) = MontarFormularioComparativo(provedor, PerfilDoComparativo(provedor), OrquestradorComparativo.MotivoDoPlugin(provedor, pecasAgentes), []);
        var corpus = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "tests", "corpus", "comparativo"));
        f.CaixaTipo.SelectedIndex = f.CaixaTipo.Items.Cast<ComboBoxItem>().ToList().FindIndex(i => Equals(i.Tag, TiposDeComparacao.Disciplinas));
        f.Acrescentar(true, [Path.Combine(corpus, "arquitetura.pdf")]);
        f.Acrescentar(false, [Path.Combine(corpus, "bombeiros.pdf")]);
        var mostrando = filaDialogos.MostrarAsync(d, Glifos.Comparar);
        try
        {
            await Task.Delay(1500);
            await CapturaXaml.CapturarXamlAsync(f, Path.Combine(pasta, "comparativo-formulario.png"));
        }
        finally { d.Hide(); }
        await mostrando;
    }

    /// <summary>O andamento: a última linha da IA, "Segundo plano" (fecha e continua) e "Cancelar comparação".</summary>
    async Task MostrarAndamentoComparativoAsync(ComparativoEmCurso c)
    {
        if (c.Dialogo is not null) return;
        var texto = VisualDialogos.Texto(c.Linha, "PmvniAjusteTitulo");
        var painel = new StackPanel { Spacing = 12, MinWidth = Math.Clamp(Raiz.ActualWidth - 112, 0, 420) };
        painel.Children.Add(new ProgressRing { Width = 44, Height = 44, IsActive = true, IsIndeterminate = true });
        painel.Children.Add(texto);
        painel.Children.Add(new TextBlock
        {
            Text = "Você pode continuar trabalhando. O relatório abrirá ao final da comparação. Para acompanhar o progresso, volte a Comparar projetos.",
            TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"],
        });
        var d = new ContentDialog
        {
            Title = "Comparando projetos", Content = painel, PrimaryButtonText = "Segundo plano", CloseButtonText = "Cancelar comparação",
            DefaultButton = ContentDialogButton.Primary,
        };
        c.Dialogo = d;
        c.Texto = texto;
        var resposta = await filaDialogos.MostrarAsync(d, Glifos.Comparar);
        c.Dialogo = null;
        c.Texto = null;
        if (resposta == ContentDialogResult.None && ReferenceEquals(comparativo, c) && !c.Cancelamento.IsCancellationRequested
            && await Perguntas.Atual.ConfirmarAsync("Cancelar a comparação?", "A sessão da IA é encerrada e nenhum relatório é criado.", "Cancelar comparação", "Continuar")
            && ReferenceEquals(comparativo, c))
        {
            try { c.Cancelamento.Cancel(); }
            catch (ObjectDisposedException) { }
        }
    }

    void EncerrarComparativoAoFechar()
    {
        if (comparativo is not { } c) return;
        try { c.Cancelamento.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    async Task ConcluirComparativoAsync(ComparativoEmCurso c, Task<FimComparativo> tarefa)
    {
        FimComparativo? fim = null;
        Exception? erro = null;
        try { fim = await tarefa; }
        catch (Exception e) { erro = e; }
        if (ReferenceEquals(comparativo, c)) comparativo = null;
        c.Dialogo?.Hide();
        c.Cancelamento.Dispose();
        if (fechada) return;
        if (erro is not null)
        {
            MostrarMensagem(InfoBarSeverity.Error, "O comparativo não pôde ser concluído", Erro(erro));
            return;
        }
        if (fim?.Entrega is not { } entrega)
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Comparação cancelada", "Nenhum relatório foi criado.");
            return;
        }
        await EntregarComparativoAsync(entrega);
    }

    async Task EntregarComparativoAsync(EntregaDoComparativo fim)
    {
        entregandoComparativo = true;
        try { await NaFilaAsync(() => TentarAsync(async () =>
        {
            void AvisarPendencia() => MostrarMensagem(InfoBarSeverity.Informational, "Comparativo aguardando abertura",
                "Volte a Comparar projetos e escolha Retomar entrega. A análise está salva.");
            if (!await Task.Run(fim.PodeAbrir))
            {
                if (await Task.Run(() => fim.DestinoOcupado))
                {
                    if (!await Perguntas.Atual.ConfirmarAsync("O destino já está ocupado",
                        "Escolha outro arquivo para salvar o comparativo. O arquivo existente será preservado.", "Escolher arquivo", "Agora não"))
                    { AvisarPendencia(); return; }
                    var novo = await Perguntas.Atual.SalvarArquivoAsync(Path.GetFileName(fim.Destino), ".rpmvni");
                    if (novo is null || !DestinoNovo(novo)) { AvisarPendencia(); return; }
                    fim = await Task.Run(() => fim.MudarDestino(novo));
                }
                await Task.Run(() =>
                {
                    fim.ConferirDados();
                    Directory.CreateDirectory(Path.GetDirectoryName(fim.Destino)!);
                });
                if (!await ImportarParaAsync(fim.Dados, fim.Destino, abrir: false, entrega: true)) { AvisarPendencia(); return; }
                fim = await Task.Run(fim.Publicado);
            }
            if (!await AbrirPacoteAsync(fim.Destino)) { AvisarPendencia(); return; }
            await Task.Run(fim.Concluir);
            var (titulo, severidade) = fim.Resultado switch
            {
                ModeloComparativo.Iguais => ("Comparativo pronto: projetos iguais", InfoBarSeverity.Success),
                ModeloComparativo.Diferentes => ("Comparativo pronto: projetos diferentes", InfoBarSeverity.Warning),
                _ => ("Comparativo pronto: comparação inconclusiva", InfoBarSeverity.Warning),
            };
            NotificacoesWindows.Mostrar(AssuntoAviso.Comparativo, titulo, fim.Situacao != "concluida"
                ? "A IA não concluiu a comparação. Revise a pendência no relatório."
                : fim.Resultado == ModeloComparativo.Diferentes ? "Confira as diferenças apontadas entre as folhas."
                : fim.Resultado == ModeloComparativo.Iguais ? "A comparação não apontou diferenças entre os projetos."
                : "Confira no relatório quais folhas ficaram sem verificação.", fim.Protocolo);
            MostrarMensagem(severidade, titulo, fim.Situacao == "concluida"
                ? "Confira as diferenças no relatório. " + Path.GetFileName(fim.Destino) + "."
                : "A IA não entregou o resultado: " + (fim.Mensagem ?? "motivo não informado.") + " O relatório traz a pendência para conferir.");
        })); }
        finally { entregandoComparativo = false; }
    }
}
