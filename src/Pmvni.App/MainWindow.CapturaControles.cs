using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // --captura janela-relatorio. O arquivo inicial é importado para a pasta do teste.
    async Task ConferirControlesDoRelatorioAsync(string pasta, string item)
    {
        var s = sessao!;
        var projeto = s.Revisao.Projeto;
        var log = Path.Combine(pasta, "controles.txt");
        Task CapturarGrupo(string nome) =>
            CapturaXaml.CapturarXamlAsync(R.JanelaGrupo, Path.Combine(pasta, nome + ".png"), R.FundoDaJanelaGrupo);
        void Conferir(bool passou, string acao)
        {
            if (!passou) throw new InvalidOperationException(acao + " — " + InfoMensagemAtual.Message);
            File.AppendAllText(log, acao + Environment.NewLine);
        }
        async Task Esperar(Func<bool> pronto, string acao)
        {
            var inicio = Environment.TickCount64;
            do
            {
                await Task.Delay(30);
                if (!Aplicando && pronto()) { Conferir(true, acao); return; }
            } while (Environment.TickCount64 - inicio < 12000);
            Conferir(false, acao);
        }
        void Clicar(Button botao)
        {
            Raiz.UpdateLayout();
            if (!botao.IsEnabled || botao.Visibility != Visibility.Visible)
                throw new InvalidOperationException("Botão indisponível: " + Rotulo(botao));
            new ButtonAutomationPeer(botao).Invoke();
        }
        async Task Responder(string nome)
        {
            var dialogo = await EsperarDialogoAsync() ?? throw new InvalidOperationException("Faltou a pergunta ao fechar.");
            // O popup pode existir antes de o WinUI carregar os botões do ContentDialog.
            Button? Botao() => NosDe(dialogo).OfType<Button>().SingleOrDefault(b => b.Name == nome);
            await Esperar(() => Botao() is { IsLoaded: true, IsEnabled: true, Visibility: Visibility.Visible },
                "Botão de fechamento disponível " + nome);
            Clicar(Botao()!);
            // O popup pode sair da árvore antes de o grupo terminar de processar a resposta.
            await Esperar(() => !dialogo.IsLoaded && !perguntandoPendencias, "Resposta ao fechamento " + nome);
        }
        LinhaDeCampo Linha(string chave = "titulo") => camposNoPainel[chave].Linha;

        // Invoke não detecta quando o clique atravessa a janela e vai para a folha de trás.
        bool PonteiroAlcanca(FrameworkElement controle, out string posicao)
        {
            var raiz = controle.XamlRoot.Content;
            var ponto = controle.TransformToVisual(raiz).TransformPoint(new Windows.Foundation.Point(
                controle.ActualWidth / 2, controle.ActualHeight / 2));
            var alvo = VisualTreeHelper.FindElementsInHostCoordinates(ponto, raiz).FirstOrDefault();
            posicao = $"{ponto} (alvo {alvo?.GetType().Name})";
            return alvo is not null && DentroDe(alvo, controle);
        }

        void ConferirAlvo(FrameworkElement controle, string? nome = null) =>
            Conferir(PonteiroAlcanca(controle, out var posicao), $"Ponteiro alcança {nome ?? controle.Name} em {posicao}");

        async Task ConferirJanelaAsync()
        {
            ConferirAlvo(R.BotaoFecharPropriedades);
            ConferirAlvo(R.JanelaGrupoConcluir);
            var rolagem = R.PropRolagem;
            ConferirAlvo(rolagem);
            if (rolagem.ScrollableHeight <= 1) return;
            R.BotaoFecharPropriedades.Focus(FocusState.Programmatic);
            rolagem.ChangeView(null, 0, null, true);
            await Esperar(() => rolagem.VerticalOffset < 1, "Início da janela do grupo");
            rolagem.ChangeView(null, Math.Min(100, rolagem.ScrollableHeight), null, true);
            await Esperar(() => rolagem.VerticalOffset >= 1, "Rolar a janela do grupo");
            ConferirAlvo(rolagem);
            rolagem.ChangeView(null, 0, null, true);
            await Esperar(() => rolagem.VerticalOffset < 1, "Voltar ao início da janela do grupo");
        }

        void ConferirCanto(FrameworkElement painel, double raio, Button botao, bool inferior)
        {
            var origem = botao.TransformToVisual(painel).TransformPoint(default);
            var direita = painel.ActualWidth - origem.X - botao.ActualWidth;
            var vertical = inferior ? painel.ActualHeight - origem.Y - botao.ActualHeight : origem.Y;
            var recuo = raio - (inferior ? botao.CornerRadius.BottomRight : botao.CornerRadius.TopRight);
            Conferir(Math.Abs(direita - recuo) <= 1.5 && Math.Abs(vertical - recuo) <= 1.5 &&
                botao.ActualWidth >= MotorInterface.Altura - 1 && botao.ActualHeight >= MotorInterface.Altura - 1,
                $"Canto de {Rotulo(botao)} em {painel.ActualWidth:F0} DIP, recuos {direita:F1} e {vertical:F1}, esperado {recuo:F1}");
        }

        await Task.Delay(250);
        Raiz.UpdateLayout();
        await ConferirJanelaAsync();
        foreach (var comando in Faixas.Comandos(Faixas.Para(Modulo.Relatorios)))
            Conferir(comando.Tipo == TipoComando.Menu || manipuladores.ContainsKey(comando.Id),
                "Vínculo da faixa ou menu: " + comando.Id);
        R.JanelaGrupoConcluir.Focus(FocusState.Programmatic);
        foreach (var (largura, altura) in new[] { (350, 354), (500, 480), (720, 660) })
        {
            var titulo = R.PropTitulo.Text;
            R.PropTitulo.Text = titulo + " — Verificação de acessibilidade e circulação nas áreas de uso comum, inclusive acessos externos e passagem de pedestres";
            R.AreaCentral.MaxWidth = largura;
            R.AreaCentral.MaxHeight = altura;
            Raiz.UpdateLayout();
            await Task.Delay(180);
            R.PropRolagem.ChangeView(null, 0, null, true);
            Raiz.UpdateLayout();
            Conferir(!R.PropTitulo.IsTextTrimmed && R.PropTitulo.ActualHeight > 32 && Linha().Caixa.ActualWidth > largura * 0.60,
                $"Título longo e largura da caixa em {largura}");
            R.PropTitulo.Text = titulo;
            Raiz.UpdateLayout();
            R.PropRolagem.ChangeView(null, 0, null, true);
            // O foco inicial do campo também agenda rolagem quando o painel termina de abrir.
            await Task.Delay(240);
            R.BotaoFecharPropriedades.Focus(FocusState.Programmatic);
            R.PropRolagem.ChangeView(null, 0, null, true);
            await Esperar(() => R.PropRolagem.VerticalOffset < 1, "Início do conteúdo acessível em " + largura);
            var moldura = R.JanelaGrupo.Children.OfType<Border>().Single(b => b.BorderThickness.Top > 0);
            ConferirCanto(R.JanelaGrupo, moldura.CornerRadius.TopRight, R.BotaoFecharPropriedades, inferior: false);
            ConferirCanto(R.JanelaGrupo, moldura.CornerRadius.BottomRight, R.JanelaGrupoConcluir, inferior: true);
            var cartao = (Border)Linha().Content;
            ConferirCanto(cartao, cartao.CornerRadius.TopRight, Linha().Ia, inferior: false);
            await CapturarGrupo($"item-{largura}");
            Conferir(R.PropRolagem.ViewportHeight >= 90 && R.PropRolagem.ScrollableWidth < 1 &&
                Canvas.GetLeft(R.JanelaGrupo) >= 0 && Canvas.GetTop(R.JanelaGrupo) >= 0 &&
                Canvas.GetTop(R.JanelaGrupo) + R.JanelaGrupo.ActualHeight <= R.AreaCentral.ActualHeight + 1 &&
                Canvas.GetLeft(R.JanelaGrupo) + R.JanelaGrupo.ActualWidth <= R.AreaCentral.ActualWidth + 1,
                $"Janela e rolagem em {largura} × {altura}");
        }
        R.AreaCentral.MaxWidth = R.AreaCentral.MaxHeight = double.PositiveInfinity;
        Raiz.UpdateLayout();
        await Task.Delay(300);
        foreach (var chave in Campos.Editaveis)
        {
            var campo = Linha(chave);
            var texto = campo.Caixa.Text;
            campo.Caixa.Text = "Texto provisório";
            Conferir(pendentes.Texto(chave) == "Texto provisório", "Digitação imediata em " + chave);
            campo.Caixa.Text = texto;
            Conferir(!pendentes.Pendente(chave), "Reversão em " + chave);
            Clicar(campo.Validar);
            await Task.Delay(50);
            Conferir(!pendentes.Pendente(chave) && campo.Caixa.Text == texto, "Validar sem alteração em " + chave);
        }
        var original = Linha().Caixa.Text;
        Linha().Caixa.Text = "Título provisório";
        Clicar(R.BotaoFecharPropriedades);
        await Responder("CloseButton");
        Conferir(JanelaGrupoAberta && pendentes.Texto("titulo") == "Título provisório", "Voltar preserva a edição");
        Clicar(R.JanelaGrupoConcluir);
        await Responder("SecondaryButton");
        await Esperar(() => !JanelaGrupoAberta && pendentes.Quantidade == 0, "Descartar e fechar");
        await ExecutarComandoAsync(ComandosApp.ExibirPropriedades);
        Conferir(JanelaGrupoAberta && Linha().Caixa.Text == original, "Reabrir pelo comando da faixa");
        Linha().Caixa.Text = "Título da conferência";
        Clicar(Linha().Validar);
        await Esperar(() => !pendentes.Pendente("titulo") && Linha().Restaurar.Visibility == Visibility.Visible, "Validar título");
        Clicar(R.JanelaGrupoDesfazer);
        await Esperar(() => Linha().Caixa.Text == original, "Desfazer na janela");
        Clicar(R.JanelaGrupoRefazer);
        await Esperar(() => Linha().Caixa.Text == "Título da conferência", "Refazer na janela");
        Clicar(R.JanelaGrupoHistorico);
        await Esperar(() => R.JanelaGrupoHistorico.Flyout.IsOpen && R.PropHistorico.Children.Count > 0, "Histórico do grupo");
        R.JanelaGrupoHistorico.Flyout.Hide();
        await Task.Delay(200);
        Clicar(Linha().Restaurar);
        await Esperar(() => Linha().Caixa.Text == original, "Restaurar campo");
        Linha().Caixa.Text = "Título em lote";
        Clicar(R.JanelaGrupoConcluir);
        await Responder("PrimaryButton");
        await Esperar(() => !JanelaGrupoAberta && pendentes.Quantidade == 0, "Validar tudo e fechar");
        AbrirJanelaGrupo();
        Conferir(Linha().Caixa.Text == "Título em lote", "Título salvo após Validar tudo");
        Clicar(R.PropRestaurarOriginal);
        await Esperar(() => Linha().Caixa.Text == original, "Restaurar original do grupo");

        if (R.PropSituacao.Visibility == Visibility.Visible)
        {
            Clicar(R.PropSituacao);
            await Esperar(() => UltimoMenuEtiqueta?.Items.Count == Faixas.OrdemSituacoes.Count, "Menu de situações");
            UltimoMenuEtiqueta!.Hide();
        }
        var visivel = Linha("referencia").Visivel!;
        foreach (var incluir in new[] { false, true })
        {
            new CheckBoxAutomationPeer(visivel).Toggle();
            await Esperar(() => TextosRevisados.CampoVisivel(projeto, item, "referencia") == incluir, "Exibir referência: " + incluir);
        }
        await ExecutarComandoAsync(ComandosApp.InicioOriginal);
        Conferir(mostrarOriginal, "Exibir original");
        await ExecutarComandoAsync(ComandosApp.InicioOriginal);
        Conferir(!mostrarOriginal, "Ocultar original");
        foreach (var ativo in new[] { true, false })
        {
            await ExecutarComandoAsync(ComandosApp.RevisaoSomenteAlterados);
            Conferir(somenteAlterados == ativo, "Somente alterados: " + ativo);
        }
        R.CaixaFiltroSecoes.Text = "zzzzSemCorrespondenciazzzz";
        await Esperar(() => !itensNavegacao.Any(i => !i.Secao), "Pesquisar seções");
        R.CaixaFiltroSecoes.Text = "";
        await Esperar(() => itensNavegacao.Any(i => i.Ref == item), "Limpar pesquisa");

        // A largura mínima do painel e uma janela baixa fazem os filtros ocupar mais que a área das seções.
        var painelSecoes = R.PainelNavegacao;
        var limites = (painelSecoes.MaxWidth, painelSecoes.MaxHeight, R.ExpansorSituacoes.IsExpanded);
        try
        {
            painelSecoes.MaxWidth = 220;
            painelSecoes.MaxHeight = 340;
            R.ExpansorSituacoes.IsExpanded = true;
            var filtros = R.PainelFiltros;
            // A expansão ainda pode alterar a altura enquanto a transição termina.
            Raiz.UpdateLayout();
            await Task.Delay(300);
            await Esperar(() => filtros.ViewportHeight > 0 && filtros.ScrollableHeight > R.ListaNavegacao.ActualHeight &&
                R.ListaNavegacao.ActualHeight >= MotorInterface.Altura, "A lista continua visível com os filtros abertos");
            File.AppendAllText(log, $"Filtros {filtros.ExtentHeight:F0} DIP, área visível {filtros.ViewportHeight:F0} DIP, " +
                $"lista {R.ListaNavegacao.ActualHeight:F0} DIP.{Environment.NewLine}");
            filtros.ChangeView(null, filtros.ScrollableHeight, null, true);
            await Esperar(() => filtros.VerticalOffset >= filtros.ScrollableHeight - 1, "Rolar até o último filtro de situação");
            // O ScrollViewer informa o deslocamento antes de atualizar o recorte usado no teste de clique.
            var ultimoFiltro = (FrameworkElement)R.BotoesFiltro.Children.Last();
            await Esperar(() => PonteiroAlcanca(ultimoFiltro, out _), "Último filtro de situação acessível após a rolagem");
            ConferirAlvo(ultimoFiltro, "último filtro de situação");
        }
        finally
        {
            (painelSecoes.MaxWidth, painelSecoes.MaxHeight, R.ExpansorSituacoes.IsExpanded) = limites;
            R.PainelFiltros.ChangeView(null, 0, null, true);
            Raiz.UpdateLayout();
        }

        Clicar(R.BotaoPagina);
        await Esperar(() => modoZoom == "pagina", "Página inteira");
        Raiz.UpdateLayout();
        var barra = R.BarraRodape;
        var quebrou = R.BotaoPagina.TransformToVisual(barra).TransformPoint(default).Y >
            R.BotaoMenos.TransformToVisual(barra).TransformPoint(default).Y + MotorInterface.Altura / 2;
        var linhas = Grid.GetRow(R.PainelFolha) + (quebrou ? 2 : 1);
        var alturaComandos = barra.ActualHeight - barra.Padding.Top - barra.Padding.Bottom - barra.BorderThickness.Top;
        var recuoZoom = MolduraBarras.CornerRadius.BottomLeft - R.BotaoMenos.CornerRadius.BottomLeft;
        var posicaoZoom = R.BotaoMenos.TransformToVisual(MolduraBarras).TransformPoint(default);
        var baseZoom = MolduraBarras.ActualHeight - posicaoZoom.Y - R.BotaoMenos.ActualHeight;
        Conferir(Math.Abs(posicaoZoom.X - recuoZoom) <= 1.5 && (linhas != 1 || Math.Abs(baseZoom - recuoZoom) <= 1.5),
            $"Recuo do zoom de {posicaoZoom.X:F1} DIP à esquerda e {baseZoom:F1} na base");
        Conferir(R.PainelFolha.Visibility == Visibility.Visible && alturaComandos > 0 &&
            alturaComandos <= MotorInterface.Altura * linhas + barra.RowSpacing * (linhas - 1) + 2,
            $"Barra do relatório com {linhas} linha(s): {barra.ActualHeight:F1} DIP");
        await CapturaXaml.CapturarXamlAsync(barra, Path.Combine(pasta, "barra-relatorio.png"));

        // A captura do Chromium não inclui a camada nativa do WinUI. Confira as duas após a recomposição.
        var web = R.Navegador;
        var core = web.CoreWebView2 ?? throw new InvalidOperationException("O relatório não carregou.");
        if (await core.ExecuteScriptAsync("matchMedia('(forced-colors: active)').matches") == "false")
        {
            Conferir(web.Resources.TryGetValue("BrushForThemeBackgroundColor", out var fundo) &&
                fundo is SolidColorBrush { Color.A: 0 } && web.DefaultBackgroundColor.A == 0,
                "Fundo nativo transparente nas margens do relatório");
            var (margem, papel) = await CapturaXaml.MedirAlfaDaFolhaAsync(core);
            Conferir(margem == 255 && papel == 255, $"Alfa da margem do relatório {margem}, papel {papel}");
        }
        Clicar(R.BotaoLargura);
        await Esperar(() => modoZoom == "largura", "Ajustar largura");
        R.ControleZoom.Value = 110;
        await Esperar(() => Math.Abs(zoom - 1.1) < 0.01, "Controle de zoom");
        Clicar(R.BotaoMais);
        await Esperar(() => zoom > 1.1, "Aumentar");
        var ampliado = zoom;
        Clicar(R.BotaoMenos);
        await Esperar(() => zoom < ampliado, "Diminuir");
        if (totalFolhas > 1)
        {
            R.CaixaFolha.Value = 2;
            await Esperar(() => folhaAtual == 2, "Ir à folha 2");
        }

        foreach (var id in TabelasRevisao.Ids(projeto).GroupBy(x => x.Split('/')[0]).Select(g => g.First()).ToList())
        {
            await SelecionarAsync(id);
            AbrirJanelaGrupo();
            await Task.Delay(200);
            Raiz.UpdateLayout();
            Conferir(grupoNaJanela == id && JanelaGrupoAberta && R.PropRolagem.ViewportHeight > 0, "Abrir " + id);
            await ConferirJanelaAsync();
            if (id.StartsWith("localizacao/") && camposNoPainel.Values.FirstOrDefault()?.Caixa is { } caixaLocal)
            {
                caixaLocal.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
                await Task.Delay(150);
                ConferirAlvo(caixaLocal, "campo da localização");
                Conferir(caixaLocal.Focus(FocusState.Pointer), "Foco no campo da localização");
            }
            var nomeGrupo = id.Replace('/', '-');
            await CapturarGrupo(nomeGrupo);
            if (id == MapaDoRelatorio.Linha)
            {
                // Compare os temas sobre a mesma folha, com a mesma rolagem e sem mudar o Windows.
                var tema = R.JanelaGrupo.RequestedTheme;
                try
                {
                    foreach (var modo in new[] { ElementTheme.Light, ElementTheme.Dark })
                    {
                        R.JanelaGrupo.RequestedTheme = modo;
                        Raiz.UpdateLayout();
                        await Task.Delay(240);
                        await CapturarGrupo(nomeGrupo + (modo == ElementTheme.Light ? "-claro" : "-escuro"));
                    }
                }
                finally { R.JanelaGrupo.RequestedTheme = tema; }
            }
            if (id == Capa)
            {
                const string cor = "quadros/0/cor", titulo = "quadros/0/titulo";
                var quadro = R.PropCapa.Children.OfType<Expander>().First();
                quadro.IsExpanded = true;
                Raiz.UpdateLayout();
                var botoes = NosDe(quadro).OfType<Button>().Where(b => b.Tag is "g" or "y").ToList();
                Conferir(botoes.Count == 2 && !NosDe(quadro).OfType<ComboBox>().Any(), "Duas ações diretas de conferência no quadro");
                var verde = botoes.Single(b => Equals(b.Tag, "g"));
                var amarelo = botoes.Single(b => Equals(b.Tag, "y"));
                var cabecalho = (Grid)quadro.Header;
                Conferir(cabecalho.Margin.Top >= 8 && cabecalho.Margin.Bottom >= 8, "Respiro vertical no cabeçalho dos quadros");
                quadro.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0 });
                await Task.Delay(250);
                string? Valor(string chave) => TabelasRevisao.TextoEfetivo(s.Revisao.Projeto, Capa, chave);
                var caixa = caixasDosQuadros[titulo];
                var antes = caixa.Text;
                var registros = s.Revisao.HistoricoCompleto.Count;
                caixa.Text = "TÍTULO EM DIGITAÇÃO";
                Clicar(amarelo);
                await Esperar(() => Valor(cor) == "y", "Um clique aplica a situação A conferir");
                Conferir(!pendentes.Pendente(cor) && pendentes.Texto(titulo) == caixa.Text && Valor(titulo) == antes &&
                    s.Revisao.HistoricoCompleto.Count == registros + 1, "Só a cor foi confirmada");
                Conferir(cabecalhosDosQuadros[0].Titulo.Text == antes &&
                    Microsoft.UI.Xaml.Automation.AutomationProperties.GetItemStatus(amarelo) == "Selecionado",
                    "Cabeçalho preserva o título confirmado e a seleção acompanha a cor");
                Clicar(amarelo);
                await Task.Delay(120);
                Conferir(s.Revisao.HistoricoCompleto.Count == registros + 1, "Repetir a situação não duplica o histórico");
                await ExecutarHistoricoAsync(false);
                Conferir(Valor(cor) == "g" && pendentes.Texto(titulo) == caixa.Text, "Desfazer a cor preserva o rascunho");
                await ExecutarHistoricoAsync(true);
                Conferir(Valor(cor) == "y", "Refazer a cor do quadro");
                caixa.Text = antes;
                quadro.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0 });
                await Task.Delay(200);
                await CapturarGrupo("quadro-amarelo");
                Clicar(verde);
                await Esperar(() => Valor(cor) == "g" && !pendentes.Pendente(cor), "Um clique aplica a situação Confere");
                Conferir(Microsoft.UI.Xaml.Automation.AutomationProperties.GetItemStatus(verde) == "Selecionado" &&
                    Microsoft.UI.Xaml.Automation.AutomationProperties.GetItemStatus(amarelo) != "Selecionado",
                    "Apenas uma situação fica selecionada");
                await Task.Delay(150);
                await CapturarGrupo("quadro-verde");

                const string apoio = "quadros/1/apoio", titulo2 = "quadros/1/titulo";
                var segundo = R.PropCapa.Children.OfType<Expander>().ElementAt(1);
                segundo.IsExpanded = true;
                await Task.Delay(200);
                var extra = caixasDosQuadros[apoio];
                Conferir(extra.Text.Length > 0 && extra.Focus(FocusState.Keyboard), "Apoio preenchido no segundo quadro");
                extra.Text = "";
                Clicar(R.JanelaGrupoConcluir);
                await Responder("PrimaryButton");
                await Esperar(() => !JanelaGrupoAberta && pendentes.Quantidade == 0, "Validar tudo fecha com o apoio vazio");
                AbrirJanelaGrupo();
                await Task.Delay(200);
                Conferir(Valor(apoio) == "" && caixasDosQuadros[apoio].Text == "" && ultimosErros.Count == 0 &&
                    cabecalhosDosQuadros[1].Resumo.Text == Valor("quadros/1/destaque"), "Reabrir quadro sem apoio nem separador");

                var obrigatorio = caixasDosQuadros[titulo2];
                obrigatorio.Text = "";
                segundo.IsExpanded = false;
                var fechar = FecharJanelaGrupoAsync();
                var repetido = FecharJanelaGrupoAsync();
                Conferir(repetido.IsCompletedSuccessfully && !repetido.Result, "Um segundo fechamento não enfileira outro diálogo");
                await Responder("PrimaryButton");
                Conferir(!await fechar && JanelaGrupoAberta && pendentes.Texto(titulo2) == "", "Título obrigatório mantém o rascunho");
                await Esperar(() => segundo.IsExpanded && TemFoco(obrigatorio), "Volta ao título recusado sem prender a janela");
                obrigatorio.Text = Valor(titulo2)!;
                await Esperar(() => pendentes.Quantidade == 0 && !R.AvisoMensagem.IsOpen, "Corrigir o título retira o aviso anterior");
            }
            foreach (var (chave, campo) in camposNoPainel)
            {
                var antes = campo.Caixa.Text;
                campo.Caixa.Text = "Provisório";
                Conferir(pendentes.Pendente(chave), "Editar " + id + " " + chave);
                campo.Caixa.Text = antes;
            }
            foreach (var (chave, caixa) in caixasDosQuadros)
            {
                var antes = caixa.Text;
                caixa.Text = "Quadro fictício";
                Conferir(pendentes.Pendente(chave), "Quadro " + chave);
                caixa.Text = antes;
            }
            if (tipoDaCapa is { SelectedIndex: >= 0, Items.Count: > 1 } menu)
            {
                var antes = menu.SelectedIndex;
                menu.SelectedIndex = (antes + 1) % menu.Items.Count;
                Conferir(pendentes.Pendente("rotulo_data"), "Menu do tipo de relatório");
                menu.SelectedIndex = antes;
            }
            if (dataDaCapa?.Date is { } data)
            {
                dataDaCapa.Date = data.AddDays(1);
                Conferir(pendentes.Pendente("data"), "Calendário da capa");
                dataDaCapa.Date = data;
            }
            void Numero(TextBox caixa, Button validar, string chave)
            {
                caixa.Text = "abc";
                Conferir(!validar.IsEnabled && pendentes.EhIlegivel(chave), "Recusar número inválido: " + chave);
            }
            foreach (var (campo, conta) in contasNoPainel)
            {
                Numero(conta.CaixaA.Caixa, conta.Validar, campo);
                conta.Descartar();
                if (conta.CaixaB is { } b)
                {
                    if (conta.MenuDoOperador?.Content is "÷")
                    {
                        b.Caixa.Text = "0";
                        Conferir(!conta.Validar.IsEnabled && pendentes.EhIlegivel(campo), "Recusar divisor zero: " + campo);
                        conta.Descartar();
                    }
                    Numero(b.Caixa, conta.Validar, campo);
                    conta.Descartar();
                }
                pendentes.Validado(campo);
                Conferir(conta.Validar.IsEnabled, "Reativar validação: " + campo);
            }
            foreach (var vao in vaosNaJanela.Values)
            {
                foreach (var medida in new[] { vao.Largura, vao.Altura }.OfType<LinhaDeConta.CaixaDeValor>())
                {
                    Numero(medida.Caixa, vao.Validar, vao.CampoMedidas);
                    vao.Descartar();
                }
                if (vao.Largura is { } l && vao.Altura is { } a)
                {
                    l.Caixa.Text = a.Caixa.Text = "1000000000000000000";
                    Conferir(!vao.Validar.IsEnabled, "Impedir estouro da área da esquadria");
                    vao.Descartar();
                }
                vao.Codigo.Text = "JJ";
                vao.Descricao.Text = "Esquadria fictícia";
                Conferir(pendentes.Pendente(vao.CampoCodigo) && pendentes.Pendente(vao.CampoTipo), "Código e descrição de " + vao.Caminho);
                vao.Descartar();
            }
            if (iguaisNaJanela is { } iguais)
            {
                if (iguais.Quantidade is { } quantidade)
                {
                    Numero(quantidade.Caixa, iguais.Validar, iguais.Campo);
                    iguais.Descartar();
                }
                Numero(iguais.Piso.Caixa, iguais.Validar, iguais.Campo);
                iguais.Descartar();
            }
            await Task.Delay(100);
            Conferir(pendentes.Quantidade == 0, "Sair sem alterações em " + id + " " + string.Join(",", pendentes.Todas().Select(t => t.Campo)));
        }
        void ConferirCaixas(string grupo)
        {
            foreach (var (chave, campo) in camposNoPainel)
            {
                if (campo.Linha.Menu is not null) continue;
                var antes = campo.Caixa.Text;
                campo.Caixa.Text = "Texto provisório";
                Conferir(pendentes.Pendente(chave), "Digitação em " + grupo + " " + chave);
                campo.Caixa.Text = antes;
            }
            Conferir(pendentes.Quantidade == 0, "Reverter " + grupo);
        }
        await ConferirFaixaRelatorioAsync(pasta, item);
        if (TextosDoRelatorio is { } textos)
        {
            // Um representante por bloco abre todas as caixas, inclusive conclusão e referências.
            var blocos = textos.Where(t => !t.Key.StartsWith("grupo-", StringComparison.Ordinal)
                    && !GruposEspeciais.NaCapa(textos, t.Key) && !GruposEspeciais.NaLocalizacao(textos, t.Key))
                .GroupBy(t => GruposEspeciais.GrupoParaAbrir(textos, t.Value.Grupo ?? t.Key)).ToList();
            foreach (var bloco in blocos)
            {
                SelecionarTextoDoModelo(bloco.First().Key, focar: true);
                Conferir(JanelaGrupoAberta && textoModeloSelecionado == bloco.Key, "Abrir " + bloco.Key);
                ConferirCaixas(bloco.Key);
            }
        }
        async Task CapturarJanela(Window janela, string nome)
        {
            var raiz = (FrameworkElement)janela.Content;
            await Task.Delay(250);
            raiz.UpdateLayout();
            await CapturaXaml.CapturarXamlAsync(raiz, Path.Combine(pasta, nome + ".png"));
            raiz.MaxWidth = 560;
            raiz.UpdateLayout();
            await Task.Delay(200);
            await CapturaXaml.CapturarXamlAsync(raiz, Path.Combine(pasta, nome + "-estreita.png"));
        }
        if (FigurasDoMenu(projeto).FirstOrDefault().Id is { } figura)
        {
            SelecionadoNaPagina(figura, null);
            await ExecutarComandoAsync(ComandosApp.InicioEditarTexto);
            await Esperar(() => JanelaGrupoAberta && figuraSelecionada == figura, "Selecionar figura");
            ConferirCaixas("figura");
            await ExecutarComandoAsync(ComandosApp.FigurasEditar);
            await Esperar(() => janelaFigura?.Content is FrameworkElement { IsLoaded: true }, "Abrir editor de figuras");
            try
            {
                janelaFigura!.ConferirFerramentasParaCaptura();
                await janelaFigura.ConferirMiniaturasAsync();
                var abas = NosDe(janelaFigura.Content).OfType<SelectorBar>().Single(b => b.Items.Any(i => i.Text == "Marcações"));
                abas.SelectedItem = abas.Items.Single(i => i.Text == "Exibir");
                await CapturarJanela(janelaFigura, "figura-exibir");
                ((FrameworkElement)janelaFigura.Content).ClearValue(FrameworkElement.MaxWidthProperty);
                abas.SelectedItem = abas.Items.Single(i => i.Text == "Marcações");
                await CapturarJanela(janelaFigura, "figura");
                var editor = janelaFigura;
                ((FrameworkElement)editor.Content).ClearValue(FrameworkElement.MaxWidthProperty);
                Button AcaoFigura(string texto) => NosDe(editor.Content).OfType<Button>().Single(b => Equals(b.Content, texto));
                var quantidade = FigurasDoMenu(s.Revisao.Projeto).Count;
                var duplicar = AcaoFigura("Duplicar");
                Clicar(AcaoFigura("Posição e moldura"));
                ContentDialog? Modal() => VisualTreeHelper.GetOpenPopupsForXamlRoot(editor.Content.XamlRoot)
                    .Select(x => x.Child).OfType<ContentDialog>().FirstOrDefault(d => d.IsLoaded);
                await Esperar(() => Modal() is { } d && NosDe(d).OfType<Button>().Any(b => b.Name == "PrimaryButton" && b.IsLoaded),
                    "Abrir posição e moldura da figura");
                var modal = Modal()!;
                NumberBox Medida(string texto) => NosDe(modal).OfType<NumberBox>().Single(n => Equals(n.Header, texto));
                Medida("Largura (%)").Value = 72;
                Medida("À esquerda (%)").Value = 12;
                Medida("Acima (mm)").Value = 6;
                Medida("Espessura (px)").Value = 3;
                NosDe(modal).OfType<ComboBox>().Single(c => c.Items.Contains("Tracejado")).SelectedIndex = 1;
                await Task.Delay(300);
                await CapturaXaml.CapturarXamlAsync(modal, Path.Combine(pasta, "figura-posicao.png"));
                Clicar(NosDe(modal).OfType<Button>().Single(b => b.Name == "PrimaryButton"));
                await Esperar(() => duplicar.IsEnabled && !editor.TemEdicoesPendentes &&
                    s.Revisao.Projeto.Figuras?.Single(f => f.Id == figura).Aparencia is
                    { Largura: 72, Esquerda: 12, Recuo: 6, Espessura: 3, Traco: "dashed" }, "Aplicar posição e moldura");
                Clicar(duplicar);
                await Esperar(() => editor.Figura != figura && duplicar.IsEnabled && !editor.TemEdicoesPendentes &&
                    FigurasDoMenu(s.Revisao.Projeto).Count == quantidade + 1, "Abrir a cópia da figura");
                var arquivoFigura = Path.Combine(pasta, "figura-formatada.pdf");
                await SalvarAsync();
                await s.ExportarAsync(arquivoFigura);
                Conferir(new FileInfo(arquivoFigura).Length > 0, "Gerar o PDF com a figura e a cópia");
                await editor.HistoricoAsync(false);
                Conferir(editor.Figura == figura && FigurasDoMenu(s.Revisao.Projeto).Count == quantidade,
                    "Desfazer a cópia e voltar para a original");
                await editor.HistoricoAsync(true);
                Conferir(FigurasDoMenu(s.Revisao.Projeto).Count == quantidade + 1, "Refazer a duplicação");
                await editor.HistoricoAsync(false);
                await editor.HistoricoAsync(false);
                await janelaFigura.ConferirFechamentoParaCapturaAsync(FecharSessaoAsync);
                Conferir(sessao == s, "Preservar a sessão durante uma edição de figura pendente");
                var painel = janelaFigura.Content;
                var dados = NosDe(painel).OfType<Expander>().Single(e => e.Header is TextBlock { Text: "Dados e legenda da figura" });
                dados.IsExpanded = true;
                var titulo = ((StackPanel)dados.Content).Children.OfType<TextBox>().Single(c => Equals(c.Header, "Título da figura"));
                await Esperar(() => titulo.IsLoaded && titulo.ActualWidth > 0, "Abrir os dados da figura");
                var concluir = NosDe(painel).OfType<Button>().Single(b => Equals(b.Content, "Concluir"));
                await janelaFigura.ConferirRetomadaDoTituloAsync();
                Conferir(titulo.Focus(FocusState.Programmatic), "Focar o título da figura");
                const string novoTitulo = "Entrada do pavimento térreo";
                titulo.Text = novoTitulo;
                // Sem espera entre editar e concluir. O histórico deve receber o título antes de a janela fechar.
                new ButtonAutomationPeer(concluir).Invoke();
                await Esperar(() => janelaFigura is null, "Concluir a edição da figura");
                Conferir(s.Revisao.Projeto.Figuras?.Single(f => f.Id == figura).TextoBase("titulo") == novoTitulo,
                    "Preservar o último texto digitado ao concluir a edição da figura");
            }
            finally { janelaFigura?.Close(); }
            var cancelado = await ((IHostFiguras)this).AplicarFiguraAsync(() => null);
            Conferir(cancelado.Count > 0 && sessao == s, "Cancelar a inclusão antes de criar o comando da figura");
        }
        await ExecutarComandoAsync(ComandosApp.FigurasInserirRegiao);
        await Esperar(() => janelaPrancha?.Content is FrameworkElement { IsLoaded: true }, "Abrir recorte de prancha");
        try
        {
            if (File.Exists(Path.Combine(pasta, "prancha-ficticia.pdf")))
            {
                await Esperar(() => janelaPrancha!.PranchaParaCaptura, "Carregar PDF da prancha fictícia");
                await janelaPrancha!.ConferirPaginasParaCapturaAsync();
            }
            janelaPrancha!.ConferirFerramentasParaCaptura();
            await CapturarJanela(janelaPrancha, "prancha");
            if (janelaPrancha.PranchaParaCaptura)
            {
                janelaPrancha.EnquadrarParaCaptura();
                await Task.Delay(450);
                await CapturaXaml.CapturarXamlAsync((FrameworkElement)janelaPrancha.Content, Path.Combine(pasta, "prancha-inteira.png"));
            }
        }
        finally { janelaPrancha?.Close(); }
        await SelecionarAsync(item);
        AbrirJanelaGrupo("titulo");
        await File.WriteAllTextAsync(Path.Combine(pasta, "controles.ok"), "Controles conferidos");
    }
}
