using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Legislacao;
using System.Text.Json;
using TravaDeProgramas = Pmvni.Revisao.TravaDeProgramas;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // A abertura e a primeira navegação já ocorreram. Só inicia os cenários pedidos para este pacote.
    async Task ExecutarAutotestesAsync(string versaoWebView2)
    {
        var pedidos = Environment.GetEnvironmentVariable("PMVNI_CENARIOS") ?? "abertura";
        var executados = new List<string>();
        foreach (var nome in pedidos.Split(',', StringSplitOptions.TrimEntries))
        {
            try
            {
                switch (nome)
                {
                    case "abertura": break;
                    case "comandos": ConferirComandos(); break;
                    case "imoveis": await ConferirRelatorioImoveisAsync(); break;
                    case "rx": await ConferirRxAsync(); break;
                    case "avisos": await AreaDeAvisos.ConferirAsync(); break;
                    case "baloes":
                        await Baloes.ConferirAsync(TrilhoModulos.Botao(Modulo.Relatorios)!);
                        await Baloes.ConferirTrocaDeAbaAsync(Faixa);
                        break;
                    case "sites":
                        ExigirSucesso(await AutotesteJanelas.ConferirAsync(PaginaDeSites));
                        await ConferirNavegadoresDeConsultaAsync();
                        break;
                    case "agentes": ExigirSucesso(AutotesteDosAgentes()); break;
                    case "consumo": await AutotesteConsumo.ConferirAsync(); break;
                    case "edicao": await ConferirJanelasDeEdicaoAsync(); break;
                    case "despacho":
                        ConferirMolduraDoDespacho();
                        await AutotesteGrupoDespacho.ConferirAsync();
                        break;
                    case "correio":
                        await ConferirComandosDoCorreioAsync();
                        ConferirBuscaCorreio();
                        break;
                    case "correio-integracao": await ConferirArranqueDoCorreioAsync(); break;
                    case "cad": ConferirHistoricoCad(); break;
                    case "pdfjs": Autoteste.ConferirPdfJs(); ConferirSelecaoDaLei(); await ConferirLinhaDaLeiAsync(); break;
                    case "pdf": await ConferirPdfIsoladoAsync(); break;
                    default: throw new ArgumentException("Cenário desconhecido.");
                }
                executados.Add(nome);
            }
            catch (Exception e) { throw new InvalidOperationException($"Falha no cenário {nome}.", e); }
        }
        Autoteste.GravarSucesso(versaoWebView2, executados);

        static void ExigirSucesso(Dictionary<string, object?> dados)
        {
            if (dados.GetValueOrDefault("ok") is not true)
                throw new InvalidOperationException(JsonSerializer.Serialize(dados));
        }
    }

    async Task ConferirNavegadoresDeConsultaAsync()
    {
        // A validação usa o perfil temporário e não navega aos portais.
        if (!Autoteste.Ativo) throw new InvalidOperationException("Fora do autoteste.");
        try
        {
            var antiga = GpiOcultoAsync();
            LimparConsultaGpi();
            var nova = GpiOcultoAsync();
            try { await antiga.WaitAsync(TimeSpan.FromSeconds(15)); }
            catch (Exception e) when (e is OperationCanceledException or InvalidOperationException or System.Runtime.InteropServices.COMException) { }
            var core = await nova.WaitAsync(TimeSpan.FromSeconds(15));
            if (gpiOculto is null || !ReferenceEquals(criandoGpiOculto, nova) || !ReferenceEquals(await GpiOcultoAsync(), core))
                throw new InvalidOperationException("A consulta anterior invalidou o GPI da sessão seguinte.");
            await filaFicha.WaitAsync();
            try
            {
                EncerrarGpiOcioso();
                if (gpiOculto is null) throw new InvalidOperationException("O GPI fechou durante a consulta.");
            }
            finally { LiberarFilaGpi(); }
            EncerrarGpiOcioso();
            if (gpiOculto is not null || criandoGpiOculto is not null || ociosoGpi?.IsEnabled == true)
                throw new InvalidOperationException("O GPI ficou aberto sem consultas.");
            await GedOcultoAsync().WaitAsync(TimeSpan.FromSeconds(15));
            FecharGedOculto();
            if (gedOculto is not null || criandoGedOculto is not null)
                throw new InvalidOperationException("O GED ficou aberto.");
        }
        finally { LimparConsultaGpi(); FecharGedOculto(); }
    }

    void ConferirMolduraDoDespacho()
    {
        var anterior = moduloAtual;
        var visibilidade = PaginaDeNovoDespacho.Visibility;
        var faixa = Faixa.Visibility;
        try
        {
            moduloAtual = Modulo.Despachos;
            PaginaDeNovoDespacho.Visibility = Visibility.Visible;
            Faixa.Visibility = Visibility.Collapsed;
            AtualizarMolduraDasPaginas();
            Raiz.UpdateLayout();
            var origem = AreaPaginas.TransformToVisual(MolduraBarras).TransformPoint(default);
            if (MolduraBarras.Opacity != 1 || MolduraBarras.BorderBrush is null || MolduraBarras.Background is not null ||
                Grid.GetRowSpan(MolduraBarras) != 2 || origem.X <= 0 || origem.X + AreaPaginas.ActualWidth >= MolduraBarras.ActualWidth ||
                origem.Y + AreaPaginas.ActualHeight >= MolduraBarras.ActualHeight)
                throw new InvalidOperationException("A moldura deve envolver o despacho inteiro e deixar o Mica visível.");

            PaginaDeNovoDespacho.Visibility = Visibility.Collapsed;
            AtualizarMolduraDasPaginas();
            if (MolduraBarras.Background is null)
                throw new InvalidOperationException("A lista de despachos perdeu o fundo do tema.");
        }
        finally
        {
            moduloAtual = anterior;
            PaginaDeNovoDespacho.Visibility = visibilidade;
            Faixa.Visibility = faixa;
            AtualizarMolduraDasPaginas();
        }
    }

    // O teste de PDF monta a faixa e o navegador diretamente, fora da navegação normal do módulo.
    // Não deixe a última aba, a rolagem da conversa ou a troca de foco interferirem no cenário seguinte.
    async Task ConferirPdfIsoladoAsync()
    {
        var painel = PainelPdf.Visibility;
        var vazio = VazioPdf.Visibility;
        var definicao = Faixa.Definicao;
        var aba = Faixa.AbaAtual;
        try { await ConferirPaginaPdfAsync(); }
        finally
        {
            PainelPdf.Visibility = painel;
            VazioPdf.Visibility = vazio;
            if (definicao is not null) Faixa.Montar(definicao, Faixas.IndiceDaAba(definicao, aba));
            Raiz.UpdateLayout();
        }
        var fim = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => fim.TrySetResult()))
            await fim.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    // Usa o modelo real do ItemsRepeater sem associá-lo ao acervo da estação.
    async Task ConferirLinhaDaLeiAsync()
    {
        var pagina = new PaginaAjustes();
        var lei = new LinhaAnexo("teste", "Lei A", Esfera.Federal, "lei.pdf", "1 KB", "1 página", "hoje", null);
        pagina.ListaAnexos.ItemsSource = new[] { lei };
        pagina.MostrarCategoria(CategoriasAjustes.Legislacao);
        AreaPaginas.Children.Add(pagina);
        try
        {
            Raiz.UpdateLayout();
            var linha = (Grid)pagina.ListaAnexos.GetOrCreateElement(0);
            var comandos = NosDe(linha).OfType<Button>().Where(b => b.Content is "Excluir" or "Substituir arquivo…").ToList();
            if (comandos.Count != 2 || comandos.Any(b => !ReferenceEquals(b.DataContext, lei)))
                throw new InvalidOperationException("Os botões da lista não identificaram a lei exibida.");
            var titulo = linha.Children.OfType<TextBox>().Single();
            var esfera = linha.Children.OfType<ComboBox>().Single();
            await pagina.ConferirEdicaoDaLeiAsync(titulo, esfera);
        }
        finally { AreaPaginas.Children.Remove(pagina); }
    }

    void ConferirSelecaoDaLei()
    {
        var lei = new Anexo("teste", "", "Lei fictícia", Esfera.Municipal, "lei.pdf", 0, 2, [], DateTimeOffset.Now, null);
        var blocos = LeituraPadronizada.Estruturar(["Art. 1º Primeira regra.\n§ 1º Detalhe do parágrafo.", "Art. 2º Segunda regra."]);
        try
        {
            P.Visibility = Visibility.Visible;
            // A abertura real desenha a folha antes de selecionar o modo e antes do primeiro layout.
            Desenhar(lei, blocos, EstadoFiguras.Prontas);
            leituraPadronizadaLigada = true;
            P.ModoLeitura.SelectedItem = P.ModoPadronizado;
            AplicarModoLeitura();
            if (selecaoNaLei || IntervalosDaLei().Any() || SelecaoPadronizada().Texto.Length != 0)
                throw new InvalidOperationException("A lei recém-aberta deve começar sem texto selecionado.");
            P.UpdateLayout();
            var texto = P.TextoPadronizado.Children.OfType<RichTextBlock>().SingleOrDefault();
            if (texto is not { IsTextSelectionEnabled: true })
                throw new InvalidOperationException("A seleção da lei não atravessa os artigos.");
            texto.Focus(FocusState.Programmatic);
            if (BuscarNaLeitura("Segunda", 0, 1) is not { Total: 1, Pagina: 2 } ||
                texto.TextHighlighters.Single().Ranges.Single() is not { StartIndex: var inicio, Length: 7 } ||
                inicio != "Art. 1º Primeira regra.§ 1º Detalhe do parágrafo.Art. 2º ".Length)
                throw new InvalidOperationException("A busca realçou o trecho errado depois de um resumo.");
            LimparRealce();
            texto.SelectAll();
            if (!texto.SelectedText.Contains("Primeira regra.") || !texto.SelectedText.Contains("Detalhe do parágrafo.") ||
                !texto.SelectedText.Contains("Segunda regra."))
                throw new InvalidOperationException($"Seleção incompleta na lei ({texto.ActualWidth} x {texto.ActualHeight}, {texto.Blocks.Count} blocos). {texto.SelectedText}");
            var total = SelecaoPadronizada();
            if (total.PaginaInicial != 1 || total.PaginaFinal != 2 ||
                total.Texto != "Art. 1º Primeira regra.\r\n§ 1º Detalhe do parágrafo.\r\nArt. 2º Segunda regra.")
                throw new InvalidOperationException("Cópia da lei com páginas, rótulos ou resumos indevidos. " + total);
            var de = blocosDoLeitor.First().Paragrafo.Inlines.Last().ContentStart;
            var ate = blocosDoLeitor.Last().Paragrafo.Inlines.Last().ContentStart;
            texto.Select(de.GetPositionAtOffset(9, Microsoft.UI.Xaml.Documents.LogicalDirection.Forward),
                ate.GetPositionAtOffset(7, Microsoft.UI.Xaml.Documents.LogicalDirection.Forward));
            var parcial = SelecaoPadronizada();
            if (parcial.Texto != "regra.\r\n§ 1º Detalhe do parágrafo.\r\nArt. 2º Segunda")
                throw new InvalidOperationException("A seleção parcial da lei cortou o texto. " + parcial);
            var intervalos = IntervalosDaLei().ToArray();
            var figura = new FiguraPdf(1, 1, 0, 0, 1, 1, OrigemFigura.Falhou, "", [], 0);
            Desenhar(lei, [blocos[0], new BlocoLei(TipoBlocoLei.Figura, "Figura", "", 1, figura), .. blocos.Skip(1)], EstadoFiguras.Prontas);
            P.UpdateLayout();
            RestaurarSelecaoDaLei(intervalos);
            if (!selecaoNaLei || SelecaoPadronizada() != parcial)
                throw new InvalidOperationException("A carga das figuras alterou a seleção.");
            Desenhar(lei, LeituraPadronizada.Estruturar(["Art. 1º Início", "continuação do artigo."]), EstadoFiguras.Prontas);
            P.UpdateLayout();
            var trecho = blocosDoLeitor.Single();
            documentoLei!.Select(trecho.Posicao(trecho.Texto.IndexOf("continuação", StringComparison.Ordinal)), trecho.Paragrafo.ContentEnd);
            if (SelecaoPadronizada() is not { PaginaInicial: 2, PaginaFinal: 2, Texto: "continuação do artigo." } ||
                BuscarNaLeitura("continuação", 0, 1) is not { Total: 1, Pagina: 2 })
                throw new InvalidOperationException("A cópia ou a busca perdeu a página do trecho selecionado.");
        }
        finally
        {
            P.Visibility = Visibility.Collapsed;
            EsconderLeituraPadronizada();
            P.Leitor.Visibility = Visibility.Visible;
            selecaoNaLei = false;
        }
    }

    async Task ConferirComandosDoCorreioAsync()
    {
        // Uma janela vazia recebe os comandos no lugar do Thunderbird. Só o perfil de teste publica o estado.
        if (!Autoteste.Ativo || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR")) ||
            processoCorreio is not null || preparandoCorreio || janelaCorreio != 0 || File.Exists(CaminhoEstadoCorreio))
            throw new InvalidOperationException("Use uma pasta de dados de autoteste sem sessão de e-mail.");
        var anterior = moduloAtual;
        var permitidos = TravaDeProgramas.Permitidos;
        var painel = new Window();
        var perfil = Path.GetDirectoryName(CaminhoEstadoCorreio)!;
        var perfilExistia = Directory.Exists(perfil);
        var raizExistia = Directory.Exists(RaizCorreio);
        try
        {
            TravaDeProgramas.Permitidos = [];
            janelaCorreio = WinRT.Interop.WindowNative.GetWindowHandle(painel);
            // A janela de teste representa o HWND do Thunderbird: associada ao Editor como janela proprietária.
            CorreioWin.SetWindowLongPtr(janelaCorreio, -8, WinRT.Interop.WindowNative.GetWindowHandle(this));
            var funcoes = PesquisaGeral.Funcoes();
            var comandos = new[] { ComandosApp.CorreioPesquisar, ComandosApp.CorreioNovo, ComandosApp.CorreioAtualizar };
            async Task EscolherAsync(string id)
            {
                await MudarModuloAsync(Modulo.Relatorios);
                LimparEstadoDoCorreio();
                await EscolherResultadoGeralAsync(funcoes.Single(f => Equals(f.Dado, id)));
                if (moduloAtual != Modulo.Correio || destinoCorreioPendente != null)
                    throw new InvalidOperationException($"Ctrl+K não entrou no E-mail ou deixou uma ação pendente para {id}.");
            }

            inicioSessaoCorreio = DateTime.UtcNow;
            foreach (var id in comandos)
            {
                await EscolherAsync(id);
                if (interfaceCorreioPronta || contextoDaBuscaAberta != null || !AvisoDoModulo.IsOpen)
                    throw new InvalidOperationException($"Ctrl+K aceitou {id} sem estado da sessão.");
            }

            Directory.CreateDirectory(perfil);
            using var estado = new FileStream(CaminhoEstadoCorreio, FileMode.CreateNew, FileAccess.Write,
                FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.DeleteOnClose);
            estado.Write("""
                {"version":1,"folder":"Caixa de entrada","context":{"kind":"mail-list","token":"teste"},"toolbar":[],
                 "commands":{"globalSearch":true,"compose":true,"refresh":true}}
                """u8);
            estado.Flush();
            // Use o próprio relógio do arquivo para distinguir o estado antigo do publicado nesta sessão.
            var gravado = File.GetLastWriteTimeUtc(CaminhoEstadoCorreio);
            inicioSessaoCorreio = gravado.AddTicks(1);
            await EscolherAsync(ComandosApp.CorreioPesquisar);
            if (interfaceCorreioPronta || contextoDaBuscaAberta != null || !AvisoDoModulo.IsOpen)
                throw new InvalidOperationException("Ctrl+K usou o estado de uma sessão de e-mail anterior.");

            inicioSessaoCorreio = gravado;
            foreach (var id in comandos)
            {
                await EscolherAsync(id);
                if (!exibindoCorreio || !Faixa.Habilitado(id) || AvisoDoModulo.IsOpen ||
                    (id == ComandosApp.CorreioPesquisar) != (contextoDaBuscaAberta == "teste" && PesquisaCorreio.Visibility == Visibility.Visible))
                    throw new InvalidOperationException($"Ctrl+K não executou {id} na primeira entrada no E-mail. " +
                        $"Pronto={interfaceCorreioPronta}, habilitado={Faixa.Habilitado(id)}, painel={exibindoCorreio}, " +
                        $"área={AreaDeLeituraCorreio.ActualWidth}x{AreaDeLeituraCorreio.ActualHeight}, " +
                        $"encoberto={CorreioEncoberto}, busca={contextoDaBuscaAberta}, aviso={AvisoDoModulo.Message}, " +
                        $"espera={motivoEsperaCorreio}.");
            }
            ConferirBarraSobreCorreio();
            await ConferirSobreposicaoSobreCorreioAsync();

            // O complemento pode publicar a central da conta enquanto monta a lista.
            // O Editor deve manter o painel oculto até receber a Entrada da mesma sessão.
            void Publicar(string json)
            {
                estado.SetLength(0);
                estado.Write(System.Text.Encoding.UTF8.GetBytes(json));
                estado.Flush();
                ultimaGravacaoEstadoCorreio = default;
            }
            const string conta = """{"version":1,"context":{"kind":"account","token":"conta"},"toolbar":[],"commands":{}}""";
            await MudarModuloAsync(Modulo.Relatorios);
            Publicar(conta);
            await MudarModuloAsync(Modulo.Correio);
            LerEstadoDoCorreio();
            AjustarGeometriaCorreio();
            if (interfaceCorreioPronta || exibindoCorreio || categoriaDoCorreio == "account")
                throw new InvalidOperationException("O Editor exibiu a central da conta antes da Entrada.");
            Publicar("""{"version":1,"folder":"Caixa de entrada","context":{"kind":"mail-list","token":"entrada"},"toolbar":[],"commands":{}}""");
            LerEstadoDoCorreio();
            AreaDeLeituraCorreio.UpdateLayout();
            AjustarGeometriaCorreio();
            if (!exibindoCorreio || contextoDoCorreio != "entrada")
                throw new InvalidOperationException("A caixa de entrada não foi exibida.");
            Publicar("{");
            if (LerEstadoDoCorreio())
                throw new InvalidOperationException("A leitura incompleta foi aceita para executar comandos.");
            AjustarGeometriaCorreio();
            if (!exibindoCorreio || contextoDoCorreio != "entrada")
                throw new InvalidOperationException("Uma leitura incompleta apagou o painel já visível.");
            Publicar(conta);
            LerEstadoDoCorreio();
            if (!exibindoCorreio || contextoDoCorreio != "conta")
                throw new InvalidOperationException("A abertura interferiu na navegação manual entre pastas.");
            await MudarModuloAsync(Modulo.Relatorios);
            await MudarModuloAsync(Modulo.Correio);
            LerEstadoDoCorreio();
            inicioEsperaEntrada = DateTime.UtcNow.AddSeconds(-3);
            if (!LerEstadoDoCorreio() || categoriaDoCorreio != "account")
                throw new InvalidOperationException("Um perfil sem Entrada ficou bloqueado na configuração inicial.");
        }
        finally
        {
            janelaCorreio = 0;
            inicioSessaoCorreio = default;
            sessaoDoCorreioJaExibida = false;
            painel.Close();
            LimparEstadoDoCorreio();
            TravaDeProgramas.Permitidos = permitidos;
            await MudarModuloAsync(anterior);
            if (!perfilExistia && Directory.Exists(perfil) && !Directory.EnumerateFileSystemEntries(perfil).Any()) Directory.Delete(perfil);
            if (!raizExistia && Directory.Exists(RaizCorreio) && !Directory.EnumerateFileSystemEntries(RaizCorreio).Any()) Directory.Delete(RaizCorreio);
        }
    }

    // A região de recorte pode estar correta e o HWND ainda cobrir os nomes na composição do Gecko.
    // Confira a área física da janela de teste, inclusive depois de devolver o espaço ao e-mail.
    void ConferirBarraSobreCorreio()
    {
        var trilho = TrilhoModulos;
        var fixado = trilho.Expandido;
        (int X, int Direita) Medir()
        {
            Raiz.UpdateLayout();
            AjustarGeometriaCorreio();
            var inicio = new CorreioWin.Ponto();
            var editor = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var fim = trilho.TransformToVisual(Raiz).TransformPoint(new Windows.Foundation.Point(trilho.ActualWidth, 0));
            var borda = new CorreioWin.Ponto { X = (int)Math.Round(fim.X * Raiz.XamlRoot.RasterizationScale) };
            if (!exibindoCorreio || !CorreioWin.ClientToScreen(editor, ref borda) ||
                !CorreioWin.ClientToScreen(janelaCorreio, ref inicio) || !CorreioWin.GetClientRect(janelaCorreio, out var area) ||
                inicio.X < borda.X || area.Right <= 0)
                throw new InvalidOperationException($"E-mail cobrindo a barra de módulos (início {inicio.X}, borda {borda.X}).");
            return (inicio.X, inicio.X + area.Right);
        }
        try
        {
            trilho.FecharPrevia();
            trilho.Expandido = false;
            var compacta = Medir();
            trilho.AbrirPrevia();
            var aberta = Medir();
            if (aberta.X <= compacta.X || Math.Abs(aberta.Direita - compacta.Direita) > 1)
                throw new InvalidOperationException($"A barra não preservou a borda direita do e-mail: {compacta} para {aberta}.");
            trilho.FecharPrevia();
            if (Medir() != compacta) throw new InvalidOperationException("O e-mail não voltou ao tamanho original.");
        }
        finally
        {
            trilho.FecharPrevia();
            trilho.Expandido = fixado;
            Raiz.UpdateLayout();
        }
    }

    async Task ConferirSobreposicaoSobreCorreioAsync()
    {
        // A aba "Arquivo" (ou a primeira aba da faixa) gera um balão que desce sobre a área do E-mail.
        // Mesmo elevando o HWND do correio antes, o balão deve abrir em janela flutuante, transparente a cliques e acima dele.
        var abas = (SelectorBar)Faixa.FindName("Abas");
        var alvoAba = abas.Items.FirstOrDefault(i => (string?)i.Tag == "Arquivo") ?? abas.Items.First();
        CorreioWin.SetWindowPos(janelaCorreio, 0, 0, 0, 0, 0, 0x413); // HWND_TOP sem ativar
        await Baloes.ConferirSobreCamadaNativaAsync(alvoAba, janelaCorreio, CorreioWin.EstaAcimaNaOrdem);

        // Um menu flutuante (ShouldConstrainToRootBounds = false) já aberto sobre o E-mail não pode receber WS_EX_TRANSPARENT
        // quando um balão de dica abre simultaneamente, e ambos devem ficar acima do HWND do E-mail.
        var menuFlutuante = new Microsoft.UI.Xaml.Controls.Primitives.Popup
        {
            XamlRoot = Raiz.XamlRoot,
            ShouldConstrainToRootBounds = false,
            Child = new Border { Width = 180, Height = 80, Background = new SolidColorBrush(Microsoft.UI.Colors.White) },
            PlacementTarget = alvoAba,
            DesiredPlacement = Microsoft.UI.Xaml.Controls.Primitives.PopupPlacementMode.Bottom,
        };
        try
        {
            menuFlutuante.IsOpen = true;
            Raiz.UpdateLayout();
            await Task.Delay(40);
            GarantirOrdemDoCorreio();
            var popupsAntes = CorreioWin.PopupsDoEditor(WinRT.Interop.WindowNative.GetWindowHandle(this), janelaCorreio, Environment.ProcessId, out _);
            if (popupsAntes.Count == 0)
                throw new InvalidOperationException("O menu flutuante de teste sobre o E-mail não abriu.");
            var hwndMenu = popupsAntes[0];
            if (!CorreioWin.EstaAcimaNaOrdem(hwndMenu, janelaCorreio))
                throw new InvalidOperationException("O menu flutuante ficou atrás da janela embutida do E-mail.");
            await Baloes.ConferirSobreCamadaNativaAsync(alvoAba, janelaCorreio, CorreioWin.EstaAcimaNaOrdem);
            if ((CorreioWin.GetWindowLong(hwndMenu, -20) & 0x00000020) != 0)
                throw new InvalidOperationException("A dica flutuante aplicou WS_EX_TRANSPARENT no menu flutuante já aberto.");
        }
        finally
        {
            menuFlutuante.IsOpen = false;
            Raiz.UpdateLayout();
        }

        // Um popup interno restrito à janela que intercepta a área do E-mail deve suspender o HWND nativo com prévia.
        var popupInterno = new Microsoft.UI.Xaml.Controls.Primitives.Popup
        {
            XamlRoot = Raiz.XamlRoot,
            ShouldConstrainToRootBounds = true,
            Child = new Border { Width = 240, Height = 120, Background = new SolidColorBrush(Microsoft.UI.Colors.White) },
            PlacementTarget = alvoAba,
            DesiredPlacement = Microsoft.UI.Xaml.Controls.Primitives.PopupPlacementMode.Bottom,
        };
        try
        {
            popupInterno.IsOpen = true;
            Raiz.UpdateLayout();
            AjustarGeometriaCorreio();
            if (!CorreioEncoberto || exibindoCorreio || CorreioWin.IsWindowVisible(janelaCorreio))
                throw new InvalidOperationException("O HWND do E-mail ficou visível sobre um popup interno da janela.");
        }
        finally
        {
            popupInterno.IsOpen = false;
            Raiz.UpdateLayout();
            AjustarGeometriaCorreio();
        }
        if (CorreioEncoberto || !exibindoCorreio || !CorreioWin.IsWindowVisible(janelaCorreio) || PreviaCorreio.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("O painel do E-mail não voltou limpo após fechar o popup interno.");
    }

    void ConferirBuscaCorreio()
    {
        // A faixa deve medir o campo depois de já ter sido exibida com ele recolhido.
        // O foco sozinho também funciona em um campo de tamanho zero.
        var definicao = Faixa.Definicao;
        var aba = Faixa.AbaAtual;
        var larguraAnterior = Faixa.Width;
        try
        {
            Faixa.Montar(Faixas.Para(Modulo.Correio), 0);
            Faixa.ApresentarTopo(TopoCorreio);
            foreach (var largura in new[] { 760, 1280 })
            {
                Faixa.Width = largura;
                Raiz.UpdateLayout();
                var alturaFechada = Faixa.ActualHeight;
                for (int i = 0; i < 2; i++)
                {
                    MostrarCampoDeBuscaDoCorreio();
                    Raiz.UpdateLayout();
                    var campo = TermoDeBuscaCorreio;
                    var posicao = campo.TransformToVisual(Faixa).TransformPoint(default);
                    if (campo.ActualWidth < 240 || campo.ActualHeight < 20 || posicao.X < -1 || posicao.Y < -1 ||
                        posicao.X + campo.ActualWidth > Faixa.ActualWidth + 1 ||
                        posicao.Y + campo.ActualHeight > Faixa.ActualHeight + 1 ||
                        !ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Raiz.XamlRoot), campo))
                        throw new InvalidOperationException($"Pesquisa sem espaço ou foco na abertura {i + 1}. " +
                            $"Campo {campo.ActualWidth}x{campo.ActualHeight} em {posicao}, faixa {largura}, foco {campo.FocusState}.");
                    campo.Text = "teste";
                    FecharBuscaDoCorreio();
                    Raiz.UpdateLayout();
                    if (campo.Text.Length > 0 || PesquisaCorreio.Visibility != Visibility.Collapsed ||
                        Math.Abs(Faixa.ActualHeight - alturaFechada) > 1)
                        throw new InvalidOperationException("A pesquisa não limpou o termo ou não devolveu o espaço à caixa de entrada.");
                }
            }
        }
        finally
        {
            FecharBuscaDoCorreio();
            Faixa.Width = larguraAnterior;
            if (definicao is not null) Faixa.Montar(definicao, Faixas.IndiceDaAba(definicao, aba));
            SelecionarCabecalho();
            Raiz.UpdateLayout();
        }
        // Exercita o cabeçalho nativo sem abrir uma caixa postal ou o Thunderbird.
        foreach (var largura in new[] { 320, 480, 559, 560, 768, 1280, 1920 })
        {
            AjustarBuscaDoCorreio(largura);
            if (!double.IsFinite(PesquisaCorreio.Width) || PesquisaCorreio.Width < 240 ||
                PesquisaCorreio.Width > Math.Min(largura - 24, 400))
                throw new InvalidOperationException("Busca de e-mail com largura inconsistente.");
        }
        FecharBuscaDoCorreio();
    }

    static void ConferirHistoricoCad()
    {
        using var historico = JsonDocument.Parse("""
            {"historico":[{"modelo":"a","pergunta":"x","resposta":"y"},{"modelo":"b"},{"pergunta":"sem modelo"}]}
            """);
        if (HistoricoDaConversaCad(historico.RootElement, "a").Length != 1 ||
            HistoricoDaConversaCad(historico.RootElement, "c").Length != 0)
            throw new InvalidOperationException("Histórico CAD misturou modelos.");
    }

    void ConferirSeloWhatsApp()
    {
        var expandido = TrilhoModulos.Expandido;
        try
        {
            foreach (var largo in new[] { false, true })
            {
                TrilhoModulos.Expandido = largo;
                pendenciasWhatsApp.Reiniciar(Environment.TickCount64);
                foreach (var (geral, visiveis, esperado) in new (int, int, string?)[]
                    { (17, 2, "17"), (0, 4, "4"), (120, 0, "99+"), (0, 0, null) })
                {
                    AplicarContagemWhatsApp("WhatsApp", geral, visiveis);
                    TrilhoModulos.UpdateLayout();
                    if (TrilhoModulos.TextoDoSelo(Modulo.WhatsApp) != esperado ||
                        (esperado != null && !TrilhoModulos.SeloComEspaco(Modulo.WhatsApp)))
                        throw new InvalidOperationException($"Selo do WhatsApp sem espaço ou incorreto (expandido={largo}, esperado={esperado}).");
                }
            }
        }
        finally
        {
            LimparPendenciasWhatsApp();
            TrilhoModulos.Expandido = expandido;
        }
    }

    // Cenário opcional e isolado de primeira abertura. Não reutilizar uma conta ou uma instalação existente.
    async Task ConferirArranqueDoCorreioAsync()
    {
        var temporario = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())) + Path.DirectorySeparatorChar;
        if (!Autoteste.Ativo || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PMVNI_KIT_RAIZ")) ||
            !DadosLocaisCorreio.StartsWith(temporario, StringComparison.OrdinalIgnoreCase) ||
            Directory.Exists(RaizCorreio) || processoCorreio is not null || preparandoCorreio)
            throw new InvalidOperationException("Informe PMVNI_KIT_RAIZ e uma PMVNI_DADOS_DIR nova sob TEMP, sem pasta do correio.");
        async Task EsperarPainelAsync()
        {
            var limite = DateTime.UtcNow.AddMinutes(4);
            while (DateTime.UtcNow < limite)
            {
                if (AbrirCorreio.Visibility == Visibility.Visible && !preparandoCorreio)
                    throw new InvalidOperationException(EstadoDoCorreio.Text);
                if (interfaceCorreioPronta && contextoDoCorreio.Length > 0 && faixaContextual != null &&
                    janelaCorreio != 0 && exibindoCorreio && CorreioWin.IsWindowVisible(janelaCorreio) &&
                    File.GetLastWriteTimeUtc(CaminhoEstadoCorreio) >= inicioSessaoCorreio)
                    return;
                await Task.Delay(150);
            }
            throw new TimeoutException("O perfil limpo não exibiu o painel personalizado. " + EstadoDoCorreio.Text);
        }
        try
        {
            await MudarModuloAsync(Modulo.Correio);
            await EsperarPainelAsync();
            // A estação já tem uma sessão oculta quando o usuário atualiza pelo painel do kit.
            await MudarModuloAsync(Modulo.Relatorios);
            var kit = ajustes.PastaKitEfetiva;
            var inicio = inicioSessaoCorreio;
            if (await AplicarPacoteDoCorreioAsync(kit) || inicio != inicioSessaoCorreio)
                throw new InvalidOperationException("O pacote em dia reiniciou a sessão.");
            var testemunho = Path.Combine(RaizCorreio, "Perfil", "teste-de-atualizacao.txt");
            File.WriteAllText(testemunho, "perfil original");
            var marcador = Path.Combine(RaizCorreio, "correio-pmvni-v1.json");
            File.WriteAllText(marcador, """{"pacoteSha256":"anterior"}""");
            if (!await AplicarPacoteDoCorreioAsync(kit) || inicioSessaoCorreio <= inicio ||
                File.ReadAllText(testemunho) != "perfil original" || InstalacaoCorreio.PrecisaPreparar(kit, DadosLocaisCorreio))
                throw new InvalidOperationException("A atualização não reabriu a sessão com o perfil existente.");
            await MudarModuloAsync(Modulo.Correio);
            await EsperarPainelAsync();
        }
        finally
        {
            using var emExecucao = processoCorreio is { HasExited: false } p ? System.Diagnostics.Process.GetProcessById(p.Id) : null;
            LiberarCorreio();
            if (emExecucao != null) await emExecucao.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }
    }

    void ConferirSeletorDeModelos()
    {
        // Exercita o ComboBox real sem aplicar um perfil na estação.
        var aplicar = aplicarPreDefinicao;
        var pagina = PaginaDeAjustes;
        var caixa = pagina.CaixaPreDefinicao;
        var chamadas = new List<string>();
        aplicarPreDefinicao = chamadas.Add;
        try
        {
            MontarPreDefinicoes(pagina, Pmvni.Agentes.Provedor.ChatGpt, CatalogoIa.Reserva(FonteIa.Codex).Modelos, "astra", "Sem cópia salva.");
            if (caixa.SelectedItem is not ComboBoxItem { Content: "Astra" } || !pagina.SalvarPreDefinicao.IsEnabled)
                throw new InvalidOperationException("A pré-definição Astra não foi reconhecida.");
            MarcarPreDefinicao(caixa, PreDefinicoesModelos.Personalizada);
            if (caixa.SelectedIndex != -1 || caixa.PlaceholderText != "Personalizado" || chamadas.Count > 0)
                throw new InvalidOperationException("A edição manual deve indicar Personalizado sem reaplicar a família.");
            caixa.SelectedItem = caixa.Items.OfType<ComboBoxItem>().Single(i => Equals(i.Tag, "sol"));
            MontarPreDefinicoes(pagina, Pmvni.Agentes.Provedor.Antigravity, CatalogoIa.ModelosAntigravity, PreDefinicoesModelos.Padrao, null);
            caixa.SelectedItem = caixa.Items.OfType<ComboBoxItem>().Single(i => Equals(i.Tag, PreDefinicoesModelos.Salva));
            if (!chamadas.SequenceEqual(new[] { "sol", PreDefinicoesModelos.Salva }))
                throw new InvalidOperationException("A troca do plugin disparou uma escolha inesperada.");
        }
        finally { aplicarPreDefinicao = aplicar; }
    }

    void ConferirPreviaDoTrilho()
    {
        var trilho = TrilhoModulos;
        var fixado = trilho.Expandido;
        var emPrevia = trilho.EmPrevia;
        (double Largura, double X, double Y) Pagina()
        {
            Raiz.UpdateLayout();
            var origem = AreaPaginas.TransformToVisual(Raiz).TransformPoint(default);
            return (AreaPaginas.ActualWidth, origem.X, origem.Y);
        }

        try
        {
            trilho.FecharPrevia();
            trilho.Expandido = false;
            var pagina = Pagina();
            var compacta = trilho.ActualWidth;
            trilho.AbrirPrevia();
            if (Pagina() != pagina || !trilho.EmPrevia || trilho.Expandido || trilho.ActualWidth <= compacta)
                throw new InvalidOperationException("A prévia da barra não abriu sobre a página ou alterou a posição dela.");

            var botao = trilho.Botao(moduloAtual) ?? throw new InvalidOperationException("Módulo ativo sem botão na barra.");
            var nome = NosDe(botao).OfType<TextBlock>().Single(t => t.Text == Modulos.Rotulo(moduloAtual));
            var icone = NosDe(botao).OfType<IconeDeModulo>().Single();
            var raiz = Raiz.XamlRoot.Content;
            var centro = nome.TransformToVisual(raiz).TransformPoint(new Windows.Foundation.Point(nome.ActualWidth / 2, nome.ActualHeight / 2));
            var alvo = VisualTreeHelper.FindElementsInHostCoordinates(centro, raiz).FirstOrDefault();
            if (nome.Visibility != Visibility.Visible || nome.ActualWidth <= 0 ||
                nome.TransformToVisual(icone).TransformPoint(default).X < icone.ActualWidth ||
                centro.X <= trilho.TransformToVisual(raiz).TransformPoint(default).X + compacta ||
                alvo is null || !DentroDe(alvo, botao))
                throw new InvalidOperationException("O nome do módulo ativo deve aparecer ao lado do ícone e receber o clique na prévia.");

            if (!trilho.FecharPrevia() || Pagina() != pagina || trilho.ActualWidth != compacta || nome.Visibility != Visibility.Collapsed)
                throw new InvalidOperationException("A barra não voltou ao modo compacto com a página no mesmo lugar.");
            trilho.AbrirPrevia();
            trilho.Expandido = true;
            trilho.AbrirPrevia();
            if (trilho.FecharPrevia() || Pagina().Largura >= pagina.Largura || !trilho.Expandido || trilho.ActualWidth <= compacta)
                throw new InvalidOperationException("Sair da barra fixada deve manter os nomes e o espaço reservado.");
        }
        finally
        {
            trilho.FecharPrevia();
            trilho.Expandido = fixado;
            if (emPrevia) trilho.AbrirPrevia();
            Raiz.UpdateLayout();
        }
    }

    void ConferirComandos()
    {
        foreach (var (botao, glifo) in new[]
        {
            (BotaoPesquisaAnterior, Glifos.Voltar), (BotaoPesquisaProxima, Glifos.Avancar),
            (BotaoDesfazer, Glifos.Desfazer), (BotaoRefazer, Glifos.Refazer),
        })
        {
            if (botao.Content is not StackPanel painel || !painel.Children.OfType<FontIcon>().Any(i => i.Glyph == glifo))
                throw new InvalidOperationException($"O botão {botao.Name} abriu sem o ícone do comando.");
        }
        ConferirPreviaDoTrilho();
        ConferirSeloWhatsApp();
        ConferirSeletorDeModelos();
        var faltantes = Faixas.Disponiveis.SelectMany(m => Faixas.Comandos(Faixas.Para(m)).Concat(Faixas.CartoesDaTelaInicial(m)))
            .Where(c => c.Tipo != TipoComando.Menu && !manipuladores.ContainsKey(c.Id)).Select(c => c.Id).Distinct().ToList();
        if (faltantes.Count > 0) throw new InvalidOperationException("Comandos sem ação: " + string.Join(", ", faltantes));
        foreach (var m in Faixas.Disponiveis)
        {
            var botao = TrilhoModulos.Botao(m);
            if (botao is null || Baloes.Conteudo(botao) is not { } dica ||
                dica.Titulo != (Modulos.TemAtalho(m) ? Modulos.Dica(m) : Modulos.Rotulo(m)) ||
                string.IsNullOrWhiteSpace(dica.Descricao) || ToolTipService.GetToolTip(botao) is not null)
                throw new InvalidOperationException($"Balão de {m} ausente, incompleto ou duplicado.");
        }
    }
}

public sealed partial class PaginaAjustes
{
    internal async Task ConferirEdicaoDaLeiAsync(TextBox titulo, ComboBox esfera)
    {
        var gravados = new List<string>();
        TituloEditado = (_, texto) => { gravados.Add(texto); return Task.FromResult<string?>(null); };
        titulo.Text = "Lei B";
        await AplicarTituloAsync(titulo);
        await AplicarTituloAsync(titulo);
        titulo.Text = "Lei A";
        await AplicarTituloAsync(titulo);
        if (!gravados.SequenceEqual(["Lei B", "Lei A"]))
            throw new InvalidOperationException("A confirmação repetida ou a volta ao título original falhou.");
        EsferaEscolhida = (_, _) => Task.FromResult(false);
        esfera.SelectedIndex = IndiceDaEsfera(Esfera.Municipal);
        if (esfera.SelectedIndex != IndiceDaEsfera(Esfera.Federal))
            throw new InvalidOperationException("A lista manteve uma esfera recusada pelo acervo.");
    }
}
