using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Agentes;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // Só consultado em --captura. A janela e os comandos são os mesmos da edição normal.
    Func<string, CancellationToken, Task<string>>? respostaIaDeTeste;

    async Task ConferirIaDoRelatorioAsync(string pasta)
    {
        if (Argumentos.Atual.Captura is null || sessao is not { } s || ItemSelecionado is not { } item ||
            !JanelaGrupoAberta || grupoNaJanela != item.Id || pendentes.Quantidade != 0)
            throw new InvalidOperationException("O roteiro de IA precisa de um item de teste aberto, sem pendências.");
        var id = item.Id;
        var projeto = s.Revisao.Projeto;
        var antes = ProjetoJson.Escrever(projeto);
        var expandida = R.JanelaGrupoIaDoGrupo.IsExpanded;
        var passos = new List<string>();
        async Task EsperarAsync(Func<bool> pronto, string acao)
        {
            var limite = System.Diagnostics.Stopwatch.StartNew();
            while (!pronto())
            {
                if (limite.Elapsed > TimeSpan.FromSeconds(20))
                    throw new InvalidOperationException("Tempo excedido ao testar " + acao + ". " + InfoMensagemAtual.Message);
                await Task.Delay(25);
            }
        }
        void Clicar(Button botao)
        {
            R.JanelaGrupo.UpdateLayout();
            if (!botao.IsEnabled || botao.Visibility != Visibility.Visible)
                throw new InvalidOperationException("Ação de IA indisponível. " + botao.Name);
            new ButtonAutomationPeer(botao).Invoke();
        }
        void ConferirOriginal(string acao)
        {
            if (!ProjetoJson.Escrever(projeto).AsSpan().SequenceEqual(antes) || ajustandoComIa || R.PropAjustarAnel.IsActive ||
                R.PropAjustarProgresso.Visibility != Visibility.Collapsed)
                throw new InvalidOperationException("O roteiro alterou o relatório ou manteve a espera após " + acao);
            passos.Add(acao);
        }
        try
        {
            foreach (var campo in Campos.Editaveis)
            {
                var linha = camposNoPainel[campo].Linha;
                var texto = linha.Caixa.Text;
                var sugestao = "Sugestão de teste para " + campo;
                var pedido = "Melhorar " + campo;
                string? enviado = null;
                respostaIaDeTeste = (prompt, _) =>
                {
                    enviado = prompt;
                    return Task.FromResult(JsonSerializer.Serialize(new { texto = sugestao }));
                };
                Clicar(linha.Ia);
                await Task.Yield();
                linha.UpdateLayout();
                var caixa = NosDe(linha).OfType<TextBox>().Single(t => t != linha.Caixa);
                caixa.Text = pedido;
                Clicar(NosDe(linha).OfType<Button>().Single(b => Equals(b.Content, "Melhorar")));
                await EsperarAsync(() => enviado is not null && !ajustandoComIa, "Melhorar " + campo);
                using var dados = JsonDocument.Parse(enviado![(enviado!.IndexOf('\n') + 1)..]);
                if (dados.RootElement.GetProperty("pedido").GetString() != pedido ||
                    dados.RootElement.GetProperty("texto_atual").GetString() != texto ||
                    pendentes.Texto(campo) != sugestao || camposNoPainel[campo].Caixa.Text != sugestao)
                    throw new InvalidOperationException("Pedido ou sugestão incorreta para " + campo);
                camposNoPainel[campo].Caixa.Text = texto;
                await EsperarAsync(() => !pendentes.Pendente(campo), "desfazer a digitação de " + campo);
                ConferirOriginal("Melhorar " + campo + " com instrução e conferir pendência");
            }

            R.JanelaGrupoIaDoGrupo.IsExpanded = true;
            await Task.Yield();
            var chamadas = 0;
            const string instrucao = "Conferir o texto do grupo";
            var titulo = camposNoPainel["titulo"].Caixa.Text;
            R.PropJustificativa.Text = instrucao;
            if (pendentes.Texto(CampoJustificativa) != instrucao)
                throw new InvalidOperationException("A instrução não ficou pendente ao digitar.");
            respostaIaDeTeste = (prompt, _) =>
            {
                if (prompt.Contains(instrucao)) chamadas++;
                return Task.FromResult(JsonSerializer.Serialize(new { titulo }));
            };
            Clicar(R.PropAjustarTexto);
            await EsperarAsync(() => chamadas == 1 && !ajustandoComIa, "enviar a instrução do grupo");
            if (JustificativaGravada(projeto, id) != instrucao || pendentes.Pendente(CampoJustificativa))
                throw new InvalidOperationException("A instrução não foi aplicada uma única vez.");
            await ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            ConferirOriginal("Registrar, enviar e desfazer a instrução de IA do grupo");

            chamadas = 0;
            respostaIaDeTeste = (prompt, _) => Task.FromResult(++chamadas == 1
                ? JsonSerializer.Serialize(new { titulo = new string('a', 5000) })
                : prompt.Contains("RECUSADA") ? """{"titulo":"Título conferido"}""" : "{}");
            Clicar(R.PropAjustarTexto);
            await EsperarAsync(() => chamadas > 0 && !ajustandoComIa, "ajustar o grupo");
            if (chamadas != 2 || DadosEfetivos.TextoEfetivo(projeto, projeto.Item(id)!, "titulo") != "Título conferido")
                throw new InvalidOperationException("O segundo pedido não corrigiu o título. " + InfoMensagemAtual.Message);
            await ExecutarComandoAsync(ComandosApp.EditarDesfazer);
            ConferirOriginal("Ajustar o item, encurtar a resposta excessiva e desfazer o lote");

            respostaIaDeTeste = (_, _) => Task.FromResult("""{"verificacao":null,"situacao":"ATENDE"}""");
            await AjustarTextoComIaAsync();
            if (InfoMensagemAtual.Severity != InfoBarSeverity.Warning)
                throw new InvalidOperationException("A resposta inválida não produziu aviso.");
            ConferirOriginal("Recusar resposta sem nenhum texto válido");

            var tardia = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            chamadas = 0;
            respostaIaDeTeste = (_, _) => { chamadas++; return tardia.Task; };
            Clicar(R.PropAjustarTexto);
            await EsperarAsync(() => chamadas > 0 && ajustandoComIa, "iniciar a consulta");
            await AjustarTextoComIaAsync();
            if (chamadas != 1) throw new InvalidOperationException("A janela iniciou consultas simultâneas.");
            Clicar(R.PropAjustarCancelar);
            await EsperarAsync(() => cancelamentoIa?.IsCancellationRequested == true, "cancelar");
            tardia.SetResult("""{"titulo":"Ignorar resposta cancelada"}""");
            await EsperarAsync(() => !ajustandoComIa, "encerrar a espera");
            ConferirOriginal("Impedir envio duplo e ignorar resposta após Cancelar");

            tardia = new(TaskCreationOptions.RunContinuationsAsynchronously);
            chamadas = 0;
            var espera = AjustarTextoComIaAsync();
            await EsperarAsync(() => chamadas > 0, "consultar antes de fechar");
            if (!await FecharJanelaGrupoAsync()) throw new InvalidOperationException("Não foi possível fechar a janela em consulta.");
            AbrirJanelaGrupo("titulo");
            tardia.SetResult("""{"titulo":"Ignorar após reabrir"}""");
            await espera;
            ConferirOriginal("Descartar resposta ao fechar e reabrir o mesmo grupo");
            if (grupoNaJanela != id || !JanelaGrupoAberta || !R.PropAjustarTexto.IsEnabled || !camposNoPainel["titulo"].Linha.Ia.IsEnabled)
                throw new InvalidOperationException("As ações de IA não voltaram com o grupo.");

            tardia = new(TaskCreationOptions.RunContinuationsAsynchronously);
            chamadas = 0;
            espera = AjustarTextoComIaAsync();
            await EsperarAsync(() => chamadas > 0, "aguardar uma edição concorrente");
            var anterior = camposNoPainel["titulo"].Caixa.Text;
            camposNoPainel["titulo"].Caixa.Text = "Edição mais nova";
            await EsperarAsync(() => pendentes.Pendente("titulo"), "registrar a edição concorrente");
            tardia.SetResult("""{"titulo":"Não aplicar sobre a edição"}""");
            await espera;
            if (camposNoPainel["titulo"].Caixa.Text != "Edição mais nova")
                throw new InvalidOperationException("A resposta da IA substituiu a edição mais nova.");
            camposNoPainel["titulo"].Caixa.Text = anterior;
            await EsperarAsync(() => !pendentes.Pendente("titulo"), "repor o título original");
            ConferirOriginal("Preservar digitação posterior à consulta do grupo");

            foreach (var bloco in new[] { TabelasRevisao.Indices, TabelasRevisao.Ambientes })
            {
                var linha = TabelasRevisao.Ids(projeto).FirstOrDefault(x => x.StartsWith(bloco + "/", StringComparison.Ordinal));
                if (linha is null) continue;
                await SelecionarAsync(linha);
                AbrirJanelaGrupo();
                R.JanelaGrupoIaDoGrupo.IsExpanded = true;
                string? enviado = null;
                respostaIaDeTeste = (prompt, _) => { enviado = prompt; return Task.FromResult("{}"); };
                Clicar(R.PropAjustarTexto);
                await EsperarAsync(() => enviado is not null && !ajustandoComIa, "rever " + linha);
                if (!enviado!.Contains(linha) || InfoMensagemAtual.Severity != InfoBarSeverity.Success)
                    throw new InvalidOperationException("A revisão da tabela falhou. " + InfoMensagemAtual.Message);
                ConferirOriginal("Rever a tabela " + bloco + " sem mudanças");
                respostaIaDeTeste = (_, _) => Task.FromResult(JsonSerializer.Serialize(new Dictionary<string, object> { [linha] = new { nome = 42 } }));
                await AjustarTextoComIaAsync();
                if (InfoMensagemAtual.Severity != InfoBarSeverity.Warning)
                    throw new InvalidOperationException("Valor ilegível na tabela aceito como conferido.");
                ConferirOriginal("Rejeitar resposta inválida para " + bloco);

                var nome = bloco == TabelasRevisao.Indices ? "Índice de teste" : "Ambiente de teste";
                respostaIaDeTeste = (_, _) => Task.FromResult(JsonSerializer.Serialize(
                    new Dictionary<string, object> { [linha] = new { nome } }));
                await AjustarTextoComIaAsync();
                if (TabelasRevisao.TextoEfetivo(projeto, linha, "nome") != nome || camposNoPainel["nome"].Caixa.Text != nome)
                    throw new InvalidOperationException("O ajuste da tabela não chegou à linha " + linha + ". " + InfoMensagemAtual.Message);
                await ExecutarComandoAsync(ComandosApp.EditarDesfazer);
                ConferirOriginal("Aplicar e desfazer um ajuste da IA em " + bloco);
            }
            if (TabelasRevisao.Existe(projeto, MapaDoRelatorio.Linha))
            {
                await SelecionarAsync(MapaDoRelatorio.Linha);
                AbrirJanelaGrupo();
                if (pedidoDoMapa is null || ajustarMapa is null || versoesDoMapa is null)
                    throw new InvalidOperationException("Os controles do mapa não foram montados.");
                foreach (var botao in sugestoesDoMapa)
                {
                    Clicar(botao);
                    await EsperarAsync(() => pedidoDoMapa.Text == botao.Content as string, "sugestão do mapa");
                }
                if (sugestoesDoMapa.Count != MapaDaJanela.Sugestoes.Count)
                    throw new InvalidOperationException("As sugestões do mapa não estão completas.");
                var indisponivel = semQgis;
                try
                {
                    // Os pedidos terminam antes da geração, sem consultar a base.
                    semQgis = "Base de teste indisponível.";
                    var quadroAntes = escolhasDoMapa.Quadro;
                    var imagemAntes = imagemDaPreviaDoMapa;
                    var (campo, marca) = marcasDoQuadro.First();
                    new CheckBoxAutomationPeer(marca).Toggle();
                    await EsperarAsync(() => escolhasDoMapa.Quadro != quadroAntes, "mudar a seleção do quadro do terreno");
                    AtualizarMapaNaJanela(projeto);
                    if (versoesDoMapa.QuadroPendente is null || !pendentes.Pendente(VersoesDoMapa.Campo) ||
                        imagemDaPreviaDoMapa is not null || previaDoMapa?.Source is not null || ampliarMapa?.IsEnabled != false ||
                        validarMapa?.IsEnabled != false || ComandoDaVersaoDoMapa() is not null ||
                        avisoDaPreviaDoMapa?.Text != semQgis || R.PropSituacaoMapa.Visibility != Visibility.Visible)
                        throw new InvalidOperationException("Com a base indisponível, a imagem antiga não pode representar a seleção nova.");
                    var opcoes = MapaDaJanela.Gravar(escolhasDoMapa).ToJsonString();
                    semQgis = null;
                    const string pedido = "Mudar a cor do rio fictício";
                    const string motivo = "Cor indisponível no mapa de teste.";
                    string? enviado = null;
                    respostaIaDeTeste = (prompt, _) =>
                    {
                        enviado = prompt;
                        return Task.FromResult(JsonSerializer.Serialize(new { nao_atendido = motivo }));
                    };
                    pedidoDoMapa.Text = pedido;
                    Clicar(ajustarMapa);
                    await EsperarAsync(() => enviado is not null && !ajustandoComIa, "traduzir o pedido do mapa");
                    if (!enviado!.Contains("Mudar a cor do rio") || !enviado.Contains(opcoes) || mensagemDoMapa != motivo || versoesDoMapa.Pendente ||
                        pedidoDoMapa.IsReadOnly || !ajustarMapa.IsEnabled)
                        throw new InvalidOperationException("O mapa não preservou a versão e as ações após a recusa.");
                    ConferirOriginal("Todas as sugestões, seleção do quadro e pedido de mapa não atendido");

                    var composto = (escolhasDoMapa.Cotas ? "Tire" : "Mostre") + " as cotas e altere a cor da quadra";
                    var parcial = JsonSerializer.Serialize(new { nomes_vizinhos = !escolhasDoMapa.NomesDosVizinhos });
                    if (MapaDaJanela.ResolverPedido(composto, escolhasDoMapa) is not null ||
                        MapaDaJanela.InterpretarResposta(parcial, escolhasDoMapa, composto) is not { Novas: null, Motivo: { } recusa })
                        throw new InvalidOperationException("O pedido parcial do teste precisa ser recusado antes do QGIS.");
                    enviado = null;
                    semQgis = null;
                    respostaIaDeTeste = (prompt, _) => { enviado = prompt; return Task.FromResult(parcial); };
                    pedidoDoMapa.Text = composto;
                    Clicar(ajustarMapa);
                    await EsperarAsync(() => enviado is not null && !ajustandoComIa, "pedido composto do mapa");
                    if (mensagemDoMapa != recusa || !recusa.Contains("cotas") || versoesDoMapa.Pendente)
                        throw new InvalidOperationException("A resposta que ignorou as cotas não foi bloqueada.");
                    ConferirOriginal("Recusar resposta que ignora parte do pedido do mapa");

                    semQgis = null;
                    tardia = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    respostaIaDeTeste = (_, _) => tardia.Task;
                    pedidoDoMapa.Text = pedido;
                    Clicar(ajustarMapa);
                    await EsperarAsync(() => ajustandoComIa && cancelarMapa?.Visibility == Visibility.Visible, "mostrar Cancelar no mapa");
                    if (!pedidoDoMapa.IsReadOnly || ajustarMapa.IsEnabled || sugestoesDoMapa.Any(b => b.IsEnabled) ||
                        marcasDoQuadro.Values.Any(b => b.IsEnabled))
                        throw new InvalidOperationException("A espera do mapa não bloqueou alterações do pedido.");
                    Clicar(cancelarMapa!);
                    await EsperarAsync(() => cancelamentoIa?.IsCancellationRequested == true, "cancelar o pedido do mapa");
                    tardia.SetResult(JsonSerializer.Serialize(new { nao_atendido = motivo }));
                    await EsperarAsync(() => !ajustandoComIa, "terminar o cancelamento do mapa");
                    if (versoesDoMapa.Pendente || pedidoDoMapa.IsReadOnly || !ajustarMapa.IsEnabled || mensagemDoMapa == motivo ||
                        cancelarMapa!.Visibility != Visibility.Collapsed || sugestoesDoMapa.Any(b => !b.IsEnabled))
                        throw new InvalidOperationException("O mapa não descartou a resposta tardia ou manteve os controles bloqueados.");
                    new CheckBoxAutomationPeer(marcasDoQuadro[campo]).Toggle();
                    await EsperarAsync(() => escolhasDoMapa.Quadro == quadroAntes, "restaurar a seleção do quadro do terreno");
                    if (versoesDoMapa.QuadroPendente is not null || pendentes.Pendente(VersoesDoMapa.Campo) || imagemDaPreviaDoMapa != imagemAntes)
                        throw new InvalidOperationException("Voltar à seleção original não recuperou a prévia do relatório.");
                    ConferirOriginal("Cancelar pelo mapa, ignorar a resposta tardia e reativar os controles");
                }
                finally { semQgis = indisponivel; }
            }
            await SelecionarAsync(id);
            AbrirJanelaGrupo("titulo");
            await ConferirDialogoReauditoriaAsync();
            ConferirOriginal("Reauditar o relatório com e sem instrução, trocar os três provedores e cancelar a reauditoria do item");
            await File.WriteAllLinesAsync(Path.Combine(pasta, "janela-ia.ok"), passos);
        }
        finally
        {
            respostaIaDeTeste = null;
            R.JanelaGrupoIaDoGrupo.IsExpanded = expandida;
        }
    }

    async Task ConferirDialogoReauditoriaAsync()
    {
        static (IReadOnlyList<ModeloIa>, PerfilDoPlugin?, string?) Catalogo(Provedor p)
        {
            var nome = Provedores.Sufixo(p);
            return ([new ModeloIa(nome, nome, ["low", "high"], "low"),
                new ModeloIa(nome + "-2", nome + " 2", ["medium"], "medium")],
                new PerfilDoPlugin(nome, "low"), null);
        }

        static async Task AguardarAsync(Func<bool> pronto, Func<string> falha)
        {
            var limite = System.Diagnostics.Stopwatch.StartNew();
            while (!pronto())
            {
                if (limite.Elapsed > TimeSpan.FromSeconds(5)) throw new InvalidOperationException(falha());
                await Task.Delay(35);
            }
        }

        // Usar apenas o diálogo de escolha. Seu resultado fica neste teste, sem iniciar uma execução.
        foreach (var (inicial, itens, comInstrucao) in new[]
        {
            (Provedor.Antigravity, 0, true),
            (Provedor.Claude, 1, false),
            (Provedor.ChatGpt, 0, false),
        })
        {
            var cancelar = itens > 0;
            var escolha = DialogoReauditoriaAsync(inicial, EtapaRefeita.Auditoria, itens, itens > 0 ? "01" : null,
                comInstrucao, Catalogo);
            // A animação de fechamento da escolha anterior ainda pode estar na lista de popups.
            var titulo = comInstrucao ? FluxoReauditoria.TituloInstrucao : FluxoReauditoria.TituloDa(EtapaRefeita.Auditoria, itens);
            ContentDialog? aberto = null;
            await AguardarAsync(() => (aberto = VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot)
                .Select(x => x.Child).OfType<ContentDialog>().FirstOrDefault(d => d.IsLoaded && Equals(d.Title, titulo) &&
                    NosDe(d).OfType<RadioButtons>().Any(f => f.IsLoaded))) is not null,
                () => "O diálogo de reauditoria não abriu. " + titulo);
            var dlg = aberto!;
            try
            {
                var fontes = NosDe(dlg).OfType<RadioButtons>().Single();
                await AguardarAsync(() => fontes.SelectedItem is RadioButton { Tag: Provedor ativo } && ativo == inicial &&
                    fontes.Items.Count == Provedores.DaAnalise.Count && dlg.IsPrimaryButtonEnabled != comInstrucao,
                    () => $"A reauditoria abriu com provedor ou comando incorreto. Diálogo {titulo}, esperado {inicial}, " +
                        $"seleção {fontes.SelectedIndex}, opções {fontes.Items.Count}, comando habilitado {dlg.IsPrimaryButtonEnabled}.");
                if (comInstrucao)
                {
                    var caixa = NosDe(dlg).OfType<TextBox>().Single(t => Equals(t.Header, FluxoReauditoria.RotuloInstrucao));
                    caixa.Text = "   ";
                    await Task.Yield();
                    if (dlg.IsPrimaryButtonEnabled) throw new InvalidOperationException("Reauditar aceitou instrução em branco.");
                    caixa.Text = "  Conferir a área.  ";
                    await AguardarAsync(() => dlg.IsPrimaryButtonEnabled, () => "A instrução válida não habilitou a reauditoria.");
                    for (var i = 0; i < fontes.Items.Count; i++)
                    {
                        fontes.SelectedIndex = i;
                        var escolhido = Provedores.Sufixo(Provedores.DaAnalise[i]);
                        List<Button> seletores = [];
                        await AguardarAsync(() =>
                        {
                            seletores = NosDe(dlg).OfType<SeletoresPerfilPlugin>().Where(s => s.IsLoaded)
                                .SelectMany(NosDe).OfType<Button>().Where(b => b.Flyout is MenuFlyout).ToList();
                            return fontes.SelectedIndex == i && seletores.Count == 2 &&
                                seletores.SelectMany(NosDe).OfType<TextBlock>().Any(t => t.Text == escolhido);
                        }, () => $"Os seletores não acompanharam a escolha de {escolhido}. Seleção {fontes.SelectedIndex}, menus {seletores.Count}.");
                        // Os menus atualizam sua seleção somente quando abertos.
                        List<MenuFlyout> menus = [];
                        foreach (var seletor in seletores)
                        {
                            var menu = (MenuFlyout)seletor.Flyout;
                            new ButtonAutomationPeer(seletor).Invoke();
                            await AguardarAsync(() => menu.IsOpen && menu.Items.Count > 0, () => "O menu de " + seletor.Name + " não abriu.");
                            menus.Add(menu);
                            menu.Hide();
                            await AguardarAsync(() => !menu.IsOpen, () => "O menu de " + seletor.Name + " não fechou.");
                        }
                        if (!dlg.IsPrimaryButtonEnabled || menus.Count != 2 ||
                            !menus.All(menu => menu.Items.Count == 2 && menu.Items.OfType<RadioMenuFlyoutItem>().Count(o => o.IsChecked) == 1) ||
                            !menus.Any(menu => menu.Items.OfType<RadioMenuFlyoutItem>().Any(o => o.IsChecked && o.Text == escolhido)))
                        {
                            var opcoes = menus.SelectMany(m => m.Items.OfType<RadioMenuFlyoutItem>()).Select(o => $"{o.Text}={o.IsChecked}");
                            throw new InvalidOperationException($"Modelo ou inteligência da reauditoria incorreto para {escolhido}. " +
                                $"Seleção {fontes.SelectedIndex}, comando habilitado {dlg.IsPrimaryButtonEnabled}, menus {menus.Count}, opções {string.Join(", ", opcoes)}.");
                        }
                    }
                }
                var botao = NosDe(dlg).OfType<Button>().Single(b => b.Name == (cancelar ? "CloseButton" : "PrimaryButton"));
                await AguardarAsync(() => botao.IsLoaded && botao.IsEnabled, () => "Comando indisponível. " + botao.Name);
                new ButtonAutomationPeer(botao).Invoke();
                var resposta = await escolha.WaitAsync(TimeSpan.FromSeconds(5));
                var ultimo = comInstrucao ? Provedores.DaAnalise[^1] : inicial;
                if (cancelar ? resposta is not null : resposta is not { } r || r.Instrucao != (comInstrucao ? "Conferir a área." : null) ||
                    r.Perfil != new PerfilReauditoria(ultimo, Provedores.Sufixo(ultimo), "low"))
                    throw new InvalidOperationException("A escolha ou o cancelamento não foi respeitado. " + titulo);
            }
            finally { if (!escolha.IsCompleted) dlg.Hide(); }
        }
    }
}
