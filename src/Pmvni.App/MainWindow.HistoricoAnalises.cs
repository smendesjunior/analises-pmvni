using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    IReadOnlyList<AnaliseHistorica> historicoAnalises = [];
    int geracaoHistorico;

    async Task CarregarHistoricoAsync()
    {
        var geracao = ++geracaoHistorico;
        var raiz = ajustes.PastaProcessosEfetiva;
        var itens = await Task.Run(() => AnaliseHistorica.Listar(raiz));
        if (fechada || geracao != geracaoHistorico) return;
        historicoAnalises = itens;
        AtualizarRecentes();
    }

    static bool RetomadaSalva(AnaliseHistorica item, IEnumerable<ExecucaoClaudePendente> pendentes) =>
        item.Situacao == "em_andamento" && pendentes.Any(x => MesmoRegistro(x.Registro, item.Registro)
            && MesmoRegistro(x.Processo, item.Processo.Pasta));

    static string IdentificacaoDescarte(AnaliseHistorica item) =>
        item.Situacao == "em_andamento" ? (item with { Situacao = "interrompida" }).Identificacao : item.Identificacao;

    async Task EscolherDescarteAsync()
    {
        await CarregarHistoricoAsync();
        var historico = historicoAnalises;
        var pendentes = ajustes.ExecucoesChatGpt.ToArray();
        var itens = await Task.Run(() => historico.Where(h => h.PodeDescartar(RetomadaSalva(h, pendentes))).ToList());
        if (fechada) return;
        itens.RemoveAll(h => sessaoNR.EmAndamento(h.Processo.Pasta));
        if (itens.Count == 0)
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Descartar análise", "Nenhuma análise interrompida disponível para descarte.");
            return;
        }
        var alvo = itens[0];
        if (itens.Count > 1)
        {
            var escolha = await Perguntas.Atual.EscolherNaListaAsync("Descartar análise interrompida",
                "Escolha a análise que deseja retirar da lista de retomada.", itens.Select(IdentificacaoDescarte).ToArray(), -1, "Continuar");
            if (escolha is not int i || i < 0 || i >= itens.Count) return;
            alvo = itens[i];
        }
        await ConfirmarDescarteAsync(alvo);
    }

    async Task EscolherHistoricoPendenteAsync()
    {
        await CarregarHistoricoAsync();
        var itens = historicoAnalises.Where(h => h.Situacao is not ("concluida" or "para_revisao" or "descartada") &&
            OrquestradorAnalise.RegistroAnaliseChatGpt(h.Registro)).ToList();
        if (itens.Count == 0)
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Retomar análise", "Nenhuma análise pendente foi encontrada na pasta de processos.");
            return;
        }
        var indice = await Perguntas.Atual.EscolherNaListaAsync("Retomar análise", "Selecione a análise pendente que deseja abrir.",
            itens.Select(h => h.Identificacao).ToArray(), 0, "Abrir");
        if (indice is int i && i >= 0 && i < itens.Count) await AbrirHistoricoAsync(itens[i]);
    }

    Task AbrirHistoricoAsync(AnaliseHistorica selecionada) => AbrirHistoricoAsync(selecionada.Processo, selecionada.Registro);

    async Task AbrirHistoricoAsync(Processo processo, string registro)
    {
        var item = await Task.Run(() => AnaliseHistorica.Ler(processo, registro));
        if (item is null)
        {
            await CarregarHistoricoAsync();
            MostrarMensagem(InfoBarSeverity.Warning, "Registro indisponível", "Confira se a pasta da análise está acessível.");
            return;
        }
        if (item.Provedor is not { } provedor)
        {
            // Análise antiga da rota Google/Gemini, que saiu do editor: o relatório já gravado abre; nada é importado, acompanhado nem retomado.
            if (item.Situacao is "concluida" or "para_revisao" && item.Pacote is { } antigo) await NaFilaAsync(async () => { await AbrirPacoteAsync(antigo); });
            else MostrarMensagem(InfoBarSeverity.Informational, "Análise histórica", Provedores.RotaDesativada);
            return;
        }
        var conferencia = await Task.Run(() => ConferenciaNumerica.Ler(item.Processo.Pasta, provedor, item.Registro));
        if (item.Situacao is "concluida" or "para_revisao")
        {
            if (item.Pacote is { } pacote)
            {
                if (!await NaFilaAsync(() => AbrirPacoteAsync(pacote))) return;
            }
            else if (item.Documento is { } doc)
            {
                if (!await ImportarPendenteAsync(new(provedor, item.Processo, item.Registro, doc, item.Pdf, item.Situacao == "para_revisao"))) return;
            }
            else { MostrarMensagem(InfoBarSeverity.Warning, "Relatório indisponível", item.Registro); return; }
            if (conferencia is not null && !(AvisoDoModulo.IsOpen && AvisoDoModulo.Severity == InfoBarSeverity.Error))
                MostrarConferenciaDoHistorico(conferencia, item.Processo.Pasta, item.Registro, preservarAbertura: true);
            return;
        }
        if (item.Situacao == "descartada")
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Análise descartada", item.Registro);
            return;
        }
        if (!await NovoRelatorioAsync()) return;
        if (sessaoNR.Execucoes.FirstOrDefault(e => !e.Fim.IsCompleted && !e.Abandonada && MesmoRegistro(e.Registro.Pasta, item.Registro)) is { } ativa)
        {
            MostrarExecucaoNR(ativa);
            return;
        }
        if (conferencia is not null) MostrarConferenciaDoHistorico(conferencia, item.Processo.Pasta, item.Registro);
        var (escolha, _) = await PerguntarRetomadaAsync(item.Processo, item.Registro, provedor, item.Situacao.Replace('_', ' '));
        if (escolha is null) return;
        await ContinuarComOutraIaAsync(escolha.Value, item.Processo, item.Registro);
    }

    async void ExibirEvidenciaDaParcela(string origem, string registro, ConferenciaNumerica.Evidencia evidencia, bool recorte)
    {
        await TentarAsync(async () =>
        {
            using var arquivo = await Task.Run(() => AreaAnaliseLocal.AbrirAtiva(origem, registro).AbrirEvidencia(evidencia, recorte));
            using var fluxo = arquivo.AsRandomAccessStream();
            var imagem = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
            if (recorte)
                await imagem.SetSourceAsync(fluxo);
            else
            {
                var pdf = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(fluxo);
                if (evidencia.Pagina < 1 || evidencia.Pagina > pdf.PageCount) throw new InvalidDataException("A página não existe na peça validada.");
                using var pagina = pdf.GetPage((uint)evidencia.Pagina - 1);
                using var pixels = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                var escala = 2300 / Math.Max(1, Math.Max(pagina.Size.Width, pagina.Size.Height));
                await pagina.RenderizarNoEditorAsync(pixels, new Windows.Data.Pdf.PdfPageRenderOptions
                {
                    DestinationWidth = (uint)Math.Max(1, Math.Round(pagina.Size.Width * escala)),
                    DestinationHeight = (uint)Math.Max(1, Math.Round(pagina.Size.Height * escala))
                });
                pixels.Seek(0);
                await imagem.SetSourceAsync(pixels);
            }
            var detalhes = new StackPanel { Spacing = 8 };
            detalhes.Children.Add(new TextBlock { Text = evidencia.Titulo + Environment.NewLine + evidencia.Regiao,
                TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap, IsTextSelectionEnabled = true });
            detalhes.Children.Add(new Image { Source = imagem, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform });
            var janela = new Microsoft.UI.Xaml.Window { Title = recorte ? "Recorte da parcela" : "Página da parcela",
                Content = new ScrollViewer { Content = detalhes, ZoomMode = ZoomMode.Enabled,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
            GuardarJanelaSolta(janela); // 2026-11-28: fecha junto com a janela principal
            janela.Activate();
        });
    }

    void MostrarConferenciaDoHistorico(ConferenciaNumerica conferencia, string origem, string registro, bool preservarAbertura = false)
    {
        var titulo = conferencia.Titulo;
        // A conferência numérica complementa o aviso de abertura e mantém a ação de consultar as fontes.
        if (preservarAbertura && AvisoDoModulo is { IsOpen: true, Severity: InfoBarSeverity.Warning or InfoBarSeverity.Informational } aviso)
            aviso.Message += Environment.NewLine + conferencia.Resumo;
        else MostrarMensagem(InfoBarSeverity.Informational, titulo, conferencia.Resumo);
        var botao = new Button { Content = "Ver índices e fontes" };
        botao.Click += async (_, _) => await TentarAsync(() => MostrarDialogoAsync(titulo, new ScrollViewer
        {
            MaxHeight = 420,
            Content = PaginaNovoRelatorio.MemoriaDeCalculo(conferencia, (evidencia, recorte) => ExibirEvidenciaDaParcela(origem, registro, evidencia, recorte)),
        }));
        AvisoDoModulo.ActionButton = botao;
    }
}
