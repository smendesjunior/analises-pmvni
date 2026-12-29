using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Executa a edição da janela sobre uma cópia de um relatório de teste no modo --captura.</summary>
public sealed partial class MainWindow
{
    async Task ConferirJanelaMapaAsync(string pasta)
    {
        var dados = Environment.GetEnvironmentVariable("PMVNI_CAPTURA_DADOS")
            ?? throw new InvalidOperationException("Informar o dados.json fictício com a localização do lote.");
        var baseQgis = Environment.GetEnvironmentVariable("PMVNI_CAPTURA_QGIS");
        if (!Directory.Exists(baseQgis)) throw new DirectoryNotFoundException("Informar a base em PMVNI_CAPTURA_QGIS.");
        var pacote = Path.Combine(pasta, "janela-mapa.rpmvni");
        var pastaAnterior = ajustes.PastaQgisRede;
        ajustes.PastaQgisRede = baseQgis;
        try
        {
            if (!await ImportarParaAsync(dados, pacote) || sessao is not { } s)
                throw new InvalidOperationException("O relatório de teste não abriu: " + InfoMensagemAtual.Message);
            await SelecionarAsync(MapaDoRelatorio.Linha);
            AbrirJanelaGrupo();
            if (semQgis is not null || pedidoDoMapa is null || ajustarMapa is null)
                throw new InvalidOperationException("A janela de localização não abriu para ajuste: " + semQgis);
            var anterior = MapaDoRelatorio.Imagem(s.Revisao.Projeto);
            var inicial = escolhasDoMapa;

            async Task<VersaoDoMapa> PedirAsync(string pedido)
            {
                var numero = versoesDoMapa!.Todas.Count;
                pedidoDoMapa!.Text = pedido;
                new ButtonAutomationPeer(ajustarMapa!).Invoke();
                var tempo = System.Diagnostics.Stopwatch.StartNew();
                do
                {
                    await Task.Delay(100);
                    if (versoesDoMapa is { Pendente: true } v && v.Todas.Count == numero + 1 && validarMapa?.IsEnabled == true)
                        return v.Escolhida;
                } while (tempo.Elapsed < TimeSpan.FromMinutes(2));
                throw new InvalidOperationException($"O botão Ajustar não gerou a versão para «{pedido}»: {estadoDoPedidoDoMapa?.Text} {InfoMensagemAtual.Message}");
            }

            var perto = await PedirAsync("Aproxime o lote");
            if (perto.Png is not { Length: > 8 } pngPerto || escolhasDoMapa.AproximacaoEfetiva <= inicial.AproximacaoEfetiva)
                throw new InvalidOperationException("O primeiro pedido não aproximou o lote.");
            var semCotas = await PedirAsync("Tire as cotas");
            if (semCotas.Png is not { Length: > 8 } png || escolhasDoMapa.Cotas ||
                escolhasDoMapa.AproximacaoEfetiva <= inicial.AproximacaoEfetiva || pngPerto.AsSpan().SequenceEqual(png))
                throw new InvalidOperationException("Retirar as cotas não preservou o enquadramento ou não gerou outro PNG.");
            var ultima = semCotas;
            var testarProvedor = Environment.GetEnvironmentVariable("PMVNI_CAPTURA_MAPA_PROVEDOR") == "1";
            if (testarProvedor)
            {
                const string livre = "Para ver mais do entorno, gostaria que a aproximação ficasse em 0,75 e as cotas continuassem desligadas.";
                if (MapaDaJanela.ResolverPedido(livre, escolhasDoMapa) is not null)
                    throw new InvalidOperationException("O pedido de teste precisa passar pelo provedor externo.");
                ultima = await PedirAsync(livre);
                if (escolhasDoMapa.AproximacaoEfetiva != 0.75 || escolhasDoMapa.Cotas ||
                    ultima.Png is not { Length: > 8 } livrePng || png.AsSpan().SequenceEqual(livrePng))
                    throw new InvalidOperationException("O pedido ao provedor não gerou o mapa solicitado.");
                png = livrePng;
            }
            var quantidade = versoesDoMapa!.Todas.Count;
            foreach (var marca in marcasDoQuadro.Values.Where(m => m.IsChecked == true).ToList())
                new CheckBoxAutomationPeer(marca).Toggle();
            await Task.Yield();
            if (validarMapa?.IsEnabled != false || imagemDaPreviaDoMapa is not null || ComandoDaVersaoDoMapa() is not null)
                throw new InvalidOperationException("Uma prévia anterior ficou disponível após desmarcar o quadro.");
            await Task.WhenAll(previaDoQuadro, gerandoPrevia).WaitAsync(TimeSpan.FromMinutes(2));
            ultima = versoesDoMapa.Escolhida;
            if (versoesDoMapa.Todas.Count != quantidade + 1 || escolhasDoMapa.Quadro != Imoveis.CamposDoQuadro.Nenhum ||
                validarMapa?.IsEnabled != true || imagemDaPreviaDoMapa is null || ultima.Png is not { Length: > 8 } semQuadro ||
                png.AsSpan().SequenceEqual(semQuadro))
                throw new InvalidOperationException("A seleção vazia não produziu uma nova prévia única. " + mensagemDoMapa);
            png = semQuadro;
            if (MapaDoRelatorio.Imagem(s.Revisao.Projeto) != anterior)
                throw new InvalidOperationException("A prévia mudou o relatório antes da validação.");
            var imagem = ultima.Mapa!["imagem"]!.GetValue<string>();
            var opcoes = escolhasDoMapa;
            new ButtonAutomationPeer(validarMapa!).Invoke();
            var espera = System.Diagnostics.Stopwatch.StartNew();
            while ((versoesDoMapa?.Pendente != false || MapaDoRelatorio.Imagem(s.Revisao.Projeto) != imagem) && espera.Elapsed < TimeSpan.FromSeconds(30))
                await Task.Delay(100);
            if (versoesDoMapa?.Pendente != false || MapaDoRelatorio.Imagem(s.Revisao.Projeto) != imagem)
                throw new InvalidOperationException("O botão de validação não aplicou a versão escolhida: " + InfoMensagemAtual.Message);
            await SalvarAsync();
            if (!await FecharSessaoAsync() || !await AbrirPacoteAsync(pacote))
                throw new InvalidOperationException("Não foi possível reabrir o relatório de teste.");
            await SelecionarAsync(MapaDoRelatorio.Linha);
            AbrirJanelaGrupo();
            if (MapaDoRelatorio.Imagem(sessao!.Revisao.Projeto) != imagem || escolhasDoMapa.Cotas ||
                escolhasDoMapa.Quadro != Imoveis.CamposDoQuadro.Nenhum || marcasDoQuadro.Values.Any(m => m.IsChecked != false) ||
                escolhasDoMapa.AproximacaoEfetiva != opcoes.AproximacaoEfetiva || imagemDaPreviaDoMapa is not { } caminho ||
                !(await File.ReadAllBytesAsync(caminho)).SequenceEqual(png))
                throw new InvalidOperationException("A imagem ou as opções do mapa mudaram após reabrir o pacote.");
            var origem = testarProvedor ? "Duas sugestões locais e pedido livre ao provedor verificados." : "Duas sugestões locais verificadas.";
            await File.WriteAllTextAsync(Path.Combine(pasta, "janela-mapa.ok"), $"{origem} Aproximação {opcoes.AproximacaoEfetiva}, cotas e quadro desativados. Imagem validada e reaberta: {imagem}.");
        }
        finally { ajustes.PastaQgisRede = pastaAnterior; }
    }

    async Task ConferirJanelaRelatorioAsync(string pasta)
    {
        var json = Environment.GetEnvironmentVariable("PMVNI_CAPTURA_DADOS")
            ?? throw new InvalidOperationException("Informe o caminho do dados.json fictício em PMVNI_CAPTURA_DADOS.");
        var pacote = Path.Combine(pasta, "janela-relatorio.rpmvni");
        if (documento is not null || R.Navegador.CoreWebView2 is not null)
            throw new InvalidOperationException("O Editor abriu as folhas antes do primeiro relatório.");
        if (!await ImportarParaAsync(json, pacote) || sessao is not { } s)
            throw new InvalidOperationException("O relatório de teste não abriu: " + InfoMensagemAtual.Message);
        var item = itensNavegacao.First(i => !i.Secao && i.Ref is not null && s.Revisao.Projeto.Item(i.Ref)?.Incluido == true).Ref!;
        const string campo = "titulo";
        await SelecionarAsync(item);
        AbrirJanelaGrupo(campo);
        await ConferirControlesDoRelatorioAsync(pasta, item);
        await ConferirIaDoRelatorioAsync(pasta);
        var conclusao = await ConferirTextosDaFolhaAsync(item);
        LinhaDeCampo Linha() => camposNoPainel[campo].Linha;
        var original = Linha().Caixa.Text;
        var vizinho = camposNoPainel.First(par => par.Key != campo);
        var salvo = vizinho.Value.Caixa.Text;
        const string textoVizinho = "Medida ainda em revisão: 3,25 m.";
        vizinho.Value.Caixa.Text = textoVizinho;
        var prompt = PromptDoCampo(s.Revisao.Projeto, item, campo, "Conferir título", original);
        using var dados = JsonDocument.Parse(prompt[(prompt.IndexOf('\n') + 1)..]);
        var contexto = dados.RootElement.GetProperty("contexto");
        if (string.IsNullOrWhiteSpace(R.PropTitulo.Text) || contexto.GetProperty("titulo").GetString() != R.PropTitulo.Text ||
            !contexto.GetProperty("campos_relacionados").EnumerateArray().Any(c =>
                c.GetProperty("chave").GetString() == vizinho.Key && c.GetProperty("texto").GetString() == textoVizinho))
            throw new InvalidOperationException("O pedido perdeu o título do grupo ou a edição atual de um campo vizinho.");
        vizinho.Value.Caixa.Text = salvo;
        await ConferirAcoesDaLinhaAsync();
        var linha = Linha();
        linha.Caixa.Focus(FocusState.Programmatic);
        var resposta = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pedido = PedirIaParaCampoAsync(campo, linha, _ => resposta.Task);
        // Uma atualização da mesma janela pode recriar os controles enquanto o agente trabalha.
        assinaturaCampos = "";
        AtualizarPropriedades();
        const string revisado = "Conferência do projeto";
        resposta.SetResult(revisado);
        await pedido;
        if (Linha().Caixa.Text != revisado || !pendentes.Pendente(campo))
            throw new InvalidOperationException("A sugestão de IA não chegou à caixa recriada.");
        await Linha().ValidarAsync();
        string? Gravado() => DadosEfetivos.TextoEfetivo(sessao!.Revisao.Projeto, sessao.Revisao.Projeto.Item(item)!, campo);
        if (Gravado() != revisado) throw new InvalidOperationException("O ✓ não aplicou a sugestão: " + string.Join(" ", ultimosErros));
        await ExecutarComandoAsync(ComandosApp.EditarDesfazer);
        if (Linha().Caixa.Text != original) throw new InvalidOperationException("Desfazer não restaurou o texto na caixa.");
        await ExecutarComandoAsync(ComandosApp.EditarRefazer);
        if (Linha().Caixa.Text != revisado) throw new InvalidOperationException("Refazer não restaurou o texto ajustado.");
        // Exercitar a caixa e a marca reais. Um PDF oculto por engano não pode
        // passar pelo teste só porque a camada de revisão diz que o campo está ativo.
        const string referencia = "referencia", sentinela = "REFPMVNI85341";
        LinhaDeCampo Referencia() => camposNoPainel[referencia].Linha;
        bool Visivel() => TextosRevisados.CampoVisivel(sessao!.Revisao.Projeto, item, referencia);
        async Task AlternarReferenciaAsync(bool incluir)
        {
            if (Referencia().Visivel is not { IsEnabled: true } marca || marca.IsChecked != !incluir)
                throw new InvalidOperationException("A marca da referência não acompanha a visibilidade do campo.");
            new CheckBoxAutomationPeer(marca).Toggle();
            var inicio = Environment.TickCount64;
            do
            {
                await Task.Delay(30);
                if (!Aplicando && Visivel() == incluir && Referencia().Visivel?.IsChecked == incluir) return;
            } while (Environment.TickCount64 - inicio < 15000);
            throw new InvalidOperationException("A marca da referência não alterou a folha. " + InfoMensagemAtual.Message);
        }
        async Task ConferirPdfAsync(string nome, bool incluir)
        {
            await SalvarAsync();
            var caminho = Path.Combine(pasta, nome + ".pdf");
            var saida = await sessao!.ExportarAsync(caminho);
            var texto = await Task.Run(() =>
            {
                using var pdf = UglyToad.PdfPig.PdfDocument.Open(caminho);
                if (pdf.NumberOfPages != saida.Folhas || pdf.NumberOfPages == 0)
                    throw new InvalidOperationException("O PDF não corresponde à paginação do relatório.");
                return string.Concat(Enumerable.Range(1, pdf.NumberOfPages).Select(n => pdf.GetPage(n).Text));
            });
            var letras = string.Concat(texto.Where(char.IsLetterOrDigit));
            if (!letras.Contains("Conferênciadoprojeto", StringComparison.OrdinalIgnoreCase) ||
                letras.Contains(sentinela, StringComparison.OrdinalIgnoreCase) != incluir)
                throw new InvalidOperationException($"O PDF {nome} perdeu o título editado ou divergiu da visibilidade da referência.");
        }
        Referencia().Caixa.Text = sentinela;
        await Referencia().ValidarAsync();
        if (pendentes.Pendente(referencia) || !Visivel()) throw new InvalidOperationException("A referência editada não foi validada.");
        await ConferirPdfAsync("referencia-visivel", true);
        await AlternarReferenciaAsync(false);
        await SalvarAsync();
        if (!await FecharSessaoAsync()) throw new InvalidOperationException("Falha ao fechar o pacote de teste.");
        if (hostComposicao is not null || documento is not null || R.Navegador.CoreWebView2 is not null)
            throw new InvalidOperationException("O relatório fechado continuou carregado na tela ou no host de composição.");
        if (!await AbrirPacoteAsync(pacote)) throw new InvalidOperationException("Falha ao reabrir o pacote de teste.");
        if (TextosDoRelatorio?.GetValueOrDefault(conclusao.Chave)?.Atual != conclusao.Texto)
            throw new InvalidOperationException("O relatório reaberto perdeu a edição da conclusão.");
        await SelecionarAsync(item);
        AbrirJanelaGrupo(campo);
        if (Gravado() != revisado || Linha().Caixa.Text != revisado) throw new InvalidOperationException("O ajuste da IA não sobreviveu à reabertura.");
        if (Visivel() || Referencia().Visivel?.IsChecked != false || Referencia().Caixa.Text != sentinela)
            throw new InvalidOperationException("Reabrir perdeu o texto ou a ocultação da referência.");
        await ConferirPdfAsync("referencia-oculta", false);
        await AlternarReferenciaAsync(true);
        await ConferirPdfAsync("referencia-restaurada", true);
        resposta = new(TaskCreationOptions.RunContinuationsAsynchronously);
        pedido = PedirIaParaCampoAsync(campo, Linha(), _ => resposta.Task);
        Linha().Caixa.Text = "Texto em digitação";
        resposta.SetResult("Resposta atrasada");
        await pedido;
        if (Linha().Caixa.Text != "Texto em digitação") throw new InvalidOperationException("A resposta atrasada apagou a digitação.");
        Linha().Caixa.Text = revisado;
        if (sessao is { } aberta && MapaDoRelatorio.Existe(aberta.Revisao.Projeto))
            await ConferirHistoricoDaFichaAsync(aberta.Revisao, pasta);
        await ConferirProtocoloAsync(pacote);
        await ConferirRecargaAsync(pacote);
        await ConferirCancelamentoDaPartidaAsync(pasta);
        await File.WriteAllTextAsync(Path.Combine(pasta, "janela-relatorio.ok"), "Menu da folha, F2, conclusão, legendas, validação, histórico, reabertura, campo visível, oculto e restaurado nos PDFs, edição concorrente e protocolo conferidos.");
    }

    async Task<(string Chave, string Texto)> ConferirTextosDaFolhaAsync(string item)
    {
        if (sessao is not { } s || TextosDoRelatorio is not { } textos ||
            GruposEspeciais.Grupo(textos, GruposEspeciais.Conclusao) is not { } grupo || !await FecharJanelaGrupoAsync())
            throw new InvalidOperationException("A conclusão do relatório de teste não está disponível.");
        var chave = GruposEspeciais.Campos(textos, grupo).First().Chave;
        var anterior = UltimoMenuContexto;
        await AoEventoDaPaginaAsync(new(1, "menuContexto", "evento-1", JsonSerializer.SerializeToElement(new { textoModelo = chave, x = 80, y = 80 })));
        if (UltimoMenuContexto is not { } menu || menu == anterior)
            throw new InvalidOperationException("O botão direito na conclusão não abriu o menu.");
        try
        {
            if (JanelaGrupoAberta || textoModeloSelecionado != grupo || navegacaoCompleta.Any(i => i.Selecionado) ||
                Faixa.Habilitado(ComandosApp.InicioExcluirRestaurar) || Faixa.Habilitado(ComandosApp.InicioSituacao) ||
                !menu.Items.OfType<MenuFlyoutItem>().Any(i => i.Text == "Editar texto" && i.IsEnabled))
                throw new InvalidOperationException("O menu da conclusão manteve as ações do item anterior ou abriu o grupo antes da escolha.");
        }
        finally { menu.Hide(); }
        await AoEventoDaPaginaAsync(new(1, "atalho", "evento-2", JsonSerializer.SerializeToElement(new { tecla = "F2" })));
        if (!JanelaGrupoAberta || !camposNoPainel.TryGetValue(chave, out var campo) || campo.Caixa.IsReadOnly)
            throw new InvalidOperationException("F2 não abriu a edição da conclusão.");
        const string revisado = "Conclusão revista na janela do relatório.";
        campo.Caixa.Text = revisado;
        await campo.Linha.ValidarAsync();
        if (TextosDoRelatorio?.GetValueOrDefault(chave)?.Atual != revisado || pendentes.Quantidade != 0)
            throw new InvalidOperationException("A edição da conclusão não foi aplicada.");

        var projeto = s.Revisao.Projeto;
        var figura = (projeto.Figuras ?? CamadaFiguras.Inicial(projeto)).First(f => f.Incluida && f.Marcacoes.Count > 0);
        var nota = "marcacao/" + figura.Marcacoes.First().Id;
        await FecharJanelaGrupoAsync();
        await AoEventoDaPaginaAsync(new(1, "selecionado", "evento-3", JsonSerializer.SerializeToElement(new { @ref = figura.Id })));
        if (!JanelaGrupoAberta || figuraSelecionada != figura.Id || !Faixa.Habilitado(ComandosApp.InicioEditarTexto))
            throw new InvalidOperationException("O clique na figura não abriu a edição dos textos.");
        bool Incluida() => ((StackPanel)camposNoPainel[nota + "/texto"].Linha.Parent).Children.OfType<CheckBox>().Single().IsChecked == true;
        if (!Incluida() || !await AplicarAsync(new DefinirVisibilidadeDoCampo(figura.Id, nota, false)) || Incluida())
            throw new InvalidOperationException("Ocultar a legenda não atualizou o cartão da figura.");
        foreach (var incluir in new[] { true, false, true })
        {
            await ExecutarComandoAsync(incluir ? ComandosApp.EditarDesfazer : ComandosApp.EditarRefazer);
            if (Incluida() != incluir || TextosRevisados.CampoVisivel(projeto, figura.Id, nota) != incluir)
                throw new InvalidOperationException("A legenda do cartão e a do relatório divergiram ao desfazer ou refazer.");
        }
        await SelecionarAsync(item);
        AbrirJanelaGrupo("titulo");
        return (chave, revisado);
    }

    async Task ConferirCancelamentoDaPartidaAsync(string pasta)
    {
        // Nenhum plugin ou processo real. Exercita a ação de cancelar enquanto a preparação está em curso.
        var entrada = new AnexoNovo(Path.Combine(pasta, "prancha-ficticia.pdf"), 1, DestinoAnexo.Documento);
        var andamento = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var parou = false;
        var inicio = PartirAsync(async ct =>
        {
            andamento.SetResult();
            try { await Task.Delay(TimeSpan.FromSeconds(10), ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { parou = true; throw; }
            throw new InvalidOperationException("O comando de cancelamento não chegou à preparação.");
        }, [entrada]);
        await andamento.Task.WaitAsync(TimeSpan.FromSeconds(3));
        if (!NR.AnelPartida.IsActive || NR.BotaoCancelarPartida.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Falta a opção de cancelar a preparação.");
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(NR.BotaoCancelarPartida)).Invoke();
        if (await inicio.WaitAsync(TimeSpan.FromSeconds(4)) is not null || !parou || partindoNR ||
            NR.AnelPartida.IsActive || NR.BotaoCancelarPartida.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("O formulário não foi liberado depois de cancelar.");
    }

    async Task ConferirRecargaAsync(string pacote)
    {
        var atual = sessao ?? throw new InvalidOperationException("Sessão de teste ausente.");
        if (!string.Equals(atual.Caminho, Path.GetFullPath(pacote), StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR")))
            throw new InvalidOperationException("A recarga exige o pacote isolado da captura.");
        var movido = pacote + ".movido";
        var perguntas = Perguntas.Atual;
        File.Move(pacote, movido);
        try
        {
            Perguntas.Atual = new PerguntasDaFaixaDeTeste { ConfirmarRecarga = true };
            try { await atual.GravarAsync(); }
            catch (ConflitoNoDiscoException) { }
            if (atual.Estado != EstadoGravacao.Conflito || File.Exists(pacote) || await RecarregarAsync() ||
                !ReferenceEquals(sessao, atual) || !atual.DiarioAtivo)
                throw new InvalidOperationException("Um arquivo movido deve manter a sessão e a recuperação disponíveis.");
            await File.WriteAllTextAsync(pacote, "pacote incompleto");
            if (await RecarregarAsync() || !ReferenceEquals(sessao, atual) || !atual.DiarioAtivo)
                throw new InvalidOperationException("Um pacote ilegível não pode fechar a sessão atual.");
        }
        finally
        {
            File.Move(movido, pacote, overwrite: true);
            Perguntas.Atual = perguntas;
        }
        try
        {
            Perguntas.Atual = new PerguntasDaFaixaDeTeste { ConfirmarRecarga = true, Fechamento = RespostaFechamento.Descartar };
            await SelecionarAsync(Capa);
            AbrirJanelaGrupo();
            if (Faixa.Habilitado(ComandosApp.InicioSituacao) || !Faixa.Habilitado(ComandosApp.InicioEditarTexto))
                throw new InvalidOperationException("A capa deve permitir edição dos textos, sem menu de situação.");
            caixasDosQuadros["quadros/1/destaque"].Text = "Destaque descartado";
            caixasDosQuadros["quadros/1/apoio"].Text = "Apoio descartado";
            if (pendentes.Quantidade != 2) throw new InvalidOperationException("O quadro não registrou os dois campos.");
            // A recarga já está na fila quando chega o Enter. O lote descartado pertence à sessão anterior.
            var liberar = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var bloqueio = NaFilaAsync(() => liberar.Task);
            var recarga = RecarregarAsync();
            var lote = ValidarLinhaDaCapaAsync("quadros/1");
            liberar.SetResult();
            await Task.WhenAll(bloqueio, recarga, lote);
            if (!await recarga || sessao is null || ReferenceEquals(sessao, atual) || !sessao.DiarioAtivo)
                throw new InvalidOperationException("O pacote restaurado não voltou à edição.");
            if (sessao.TemAlteracoesNaoGravadas || TabelasRevisao.TextoEfetivo(sessao.Revisao.Projeto, Capa, "quadros/1/destaque") != "Destaque de teste" ||
                TabelasRevisao.TextoEfetivo(sessao.Revisao.Projeto, Capa, "quadros/1/apoio") != "")
                throw new InvalidOperationException("Um lote da sessão anterior alterou a capa após a recarga.");
        }
        finally { Perguntas.Atual = perguntas; }
    }

    async Task ConferirProtocoloAsync(string pacote)
    {
        await SelecionarAsync(Capa);
        AbrirJanelaGrupo("protocolo");
        await Task.Yield();
        var linha = camposNoPainel["protocolo"].Linha;
        const string data = "17/03/2026";
        if (!linha.Caixa.Focus(FocusState.Keyboard)) throw new InvalidOperationException("O protocolo não recebeu foco.");
        linha.Caixa.SelectAll();
        var estilo = linha.Validar.Style;
        var rodape = R.JanelaGrupoEstado.Text;
        linha.Caixa.SelectedText = data;
        linha.Caixa.Select(data.Length, 0);
        if (pendentes.Texto("protocolo") != data)
            throw new InvalidOperationException("A pendência precisa estar registrada antes do próximo comando.");
        if (linha.Validar.Style != estilo || R.JanelaGrupoEstado.Text != rodape)
            throw new InvalidOperationException("A digitação do protocolo alterou outros controles dentro de TextChanging.");
        await Task.Yield();
        if (linha.Validar.Style == estilo || R.JanelaGrupoEstado.Text == rodape || !TemFoco(linha.Caixa))
            throw new InvalidOperationException("O destaque e o rodapé devem aparecer após a digitação sem perder o foco.");
        await linha.ValidarAsync();
        var s = sessao!;
        if (pendentes.Pendente("protocolo") || TabelasRevisao.TextoEfetivo(s.Revisao.Projeto, Capa, "protocolo") != data ||
            !s.TemAlteracoesNaoGravadas || ultimoErroInesperado != default)
            throw new InvalidOperationException("A edição do protocolo não terminou corretamente.");

        // Simula a notificação do WinUI, não uma falha na validação ou na gravação.
        static Exception Nativa(uint codigo) => new System.Runtime.InteropServices.COMException("", unchecked((int)codigo));
        // Os cenários anteriores provocam recusas de edição na ficha do mapa.
        if (R.AvisoMensagem.Severity != InfoBarSeverity.Error) R.AvisoMensagem.IsOpen = false;
        string? falha = null;
        void Notificar(uint codigo, bool duranteAmostragem)
        {
            var estado = s.Estado;
            // Exercita as duas ordens de conclusão da captura do acrílico, sem depender da velocidade do WebView.
            var anterior = amostrandoCores;
            try
            {
                amostrandoCores = duranteAmostragem;
                AvisarErroInesperado(Nativa(codigo));
                if (R.AvisoMensagem.IsOpen || ultimoErroInesperado != default)
                    falha ??= $"{codigo:X8} em {estado}, foco {TemFoco(linha.Caixa)}, amostragem {amostrandoCores}, " +
                        $"erros {ultimosErros.Count}, popups {Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot).Count}, aviso {R.AvisoMensagem.Title}";
            }
            finally { amostrandoCores = anterior; }
        }
        var gravacoes = 0;
        void DuranteGravacao()
        {
            if (s.Estado != EstadoGravacao.Salvando) return;
            gravacoes++;
            Notificar(0x8000FFFF, duranteAmostragem: true);
        }
        s.Mudou += DuranteGravacao;
        try
        {
            Notificar(0x80040154, duranteAmostragem: true);
            Notificar(0x8000FFFF, duranteAmostragem: false);
            var limite = Environment.TickCount64 + 8000;
            while (s.Estado != EstadoGravacao.Salvo && Environment.TickCount64 < limite) await Task.Delay(30);
        }
        finally { s.Mudou -= DuranteGravacao; }
        if (falha is not null || gravacoes != 1 || s.Estado != EstadoGravacao.Salvo || s.TemAlteracoesNaoGravadas || R.AvisoMensagem.IsOpen || !TemFoco(linha.Caixa))
            throw new InvalidOperationException($"Recuperação do protocolo, {gravacoes} gravação(ões), {s.Estado}, foco {TemFoco(linha.Caixa)}. {falha}");
        AvisarErroInesperado(Nativa(0x8000FFFF));
        if (R.AvisoMensagem.IsOpen || ultimoErroInesperado != default)
            throw new InvalidOperationException("O evento nativo repetido virou erro com o campo já salvo.");
        linha.Caixa.Text = "Rascunho";
        AvisarErroInesperado(Nativa(0x80040154));
        if (R.AvisoMensagem.IsOpen || ultimoErroInesperado == default || pendentes.Texto("protocolo") != "Rascunho" || s.TemAlteracoesNaoGravadas)
            throw new InvalidOperationException("A falha deve manter o rascunho pendente, sem exibir a faixa nem aplicar o texto.");
        linha.Caixa.Text = data;
        R.AvisoMensagem.IsOpen = false;
        ultimoErroInesperado = default;

        const string apoio = "quadros/1/apoio";
        var extra = caixasDosQuadros[apoio];
        if (extra.Text != "" || !extra.Focus(FocusState.Keyboard)) throw new InvalidOperationException("Apoio do quadro reaberto.");
        extra.Text = "Fonte de teste";
        await ValidarLinhaDaCapaAsync("quadros/1");
        AvisarErroInesperado(Nativa(0x80004005));
        if (R.AvisoMensagem.IsOpen || ultimoErroInesperado == default || extra.Text != "Fonte de teste")
            throw new InvalidOperationException("A falha interferiu na edição do quadro ou abriu uma faixa.");
        ultimoErroInesperado = default;
        var primeira = Environment.TickCount64 + 8000;
        while (s.Estado != EstadoGravacao.Salvo && Environment.TickCount64 < primeira) await Task.Delay(30);
        if (s.Estado != EstadoGravacao.Salvo) throw new InvalidOperationException("O aviso não preservou a gravação do quadro.");
        caixasDosQuadros["quadros/1/destaque"].Text = "Destaque de teste";
        extra.Text = "";
        await ValidarLinhaDaCapaAsync("quadros/1");
        AvisarErroInesperado(Nativa(0x80040154));
        var fim = Environment.TickCount64 + 8000;
        while (s.Estado != EstadoGravacao.Salvo && Environment.TickCount64 < fim) await Task.Delay(30);
        if (s.Estado != EstadoGravacao.Salvo || R.AvisoMensagem.IsOpen || pendentes.Quantidade != 0 || !TemFoco(extra))
            throw new InvalidOperationException("O apoio apagado não foi recuperado.");
        if (!await FecharSessaoAsync() || !await AbrirPacoteAsync(pacote) ||
            TabelasRevisao.TextoEfetivo(sessao!.Revisao.Projeto, Capa, apoio) != "" ||
            TabelasRevisao.TextoEfetivo(sessao!.Revisao.Projeto, Capa, "quadros/1/destaque") != "Destaque de teste" ||
            TabelasRevisao.TextoEfetivo(sessao!.Revisao.Projeto, Capa, "protocolo") != data || ultimoErroInesperado != default)
            throw new InvalidOperationException("A data validada não foi preservada após a reabertura.");
        // A confirmação da gravação não garante que a prévia já foi
        // apresentada. Injete o erro de foco só depois da reabertura efetiva.
        // A amostra anterior do WebView pode terminar depois da gravação. A leitura só
        // está em repouso quando não houver captura nem edição em andamento.
        bool LeituraPronta() => !ocupado && !aplicando && naFila == 0 && !verificandoLeitura &&
            ContextoDaEdicao() is { AmostrandoCores: false, EdicaoPendente: false } &&
            sessao is { Estado: EstadoGravacao.Salvo, Atual: not null, Desatualizada: false, TemAlteracoesNaoGravadas: false } &&
            R.Navegador is { IsLoaded: true, CoreWebView2: not null } && R.AbaSecoes.IsLoaded &&
            Raiz.XamlRoot is { } raiz && Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(raiz).Count == 0;
        // O ponteiro pode estar sobre um comando da janela de teste. Dispense só
        // a dica passiva, sem aceitar menus ou diálogos durante a prova de leitura.
        var limiteLeitura = Environment.TickCount64 + 18000;
        bool pronto = false;
        do
        {
            Baloes.Fechar(Raiz);
            await Task.Delay(40);
            if (ultimoErroInesperado != default) break;
            if (!LeituraPronta()) continue;
            await Microsoft.UI.Xaml.Input.FocusManager.TryFocusAsync(R.AbaSecoes, FocusState.Keyboard);
            await Task.Yield();
            pronto = TemFoco(R.AbaSecoes) && LeituraPronta();
        } while (!pronto && Environment.TickCount64 < limiteLeitura);
        if (!pronto || ultimoErroInesperado != default)
            throw new InvalidOperationException($"Reabertura do relatório. Foco {TemFoco(R.AbaSecoes)}, aba {R.AbaSecoes.IsLoaded}, " +
                $"ocupado {ocupado}, aplicando {aplicando}, fila {naFila}, verificação {verificandoLeitura}, " +
                $"edição {ContextoDaEdicao()}, gravação {sessao?.Estado}, prévia {sessao?.Atual != null}, " +
                $"popups {Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot).Count}, erro {ultimoErroInesperado}.");
        AvisarErroInesperado(Nativa(0x8000FFFF));
        await Task.Delay(120);
        if (ultimoErroInesperado != default || sessao.Estado != EstadoGravacao.Salvo)
            throw new InvalidOperationException($"Aviso nativo de foco em relatório salvo. Estado {sessao.Estado}, " +
                $"amostra {amostrandoCores}, pendências {pendentes.Quantidade}, erros {ultimosErros.Count}.");
        AvisarErroInesperado(Nativa(0x80004005));
        if (R.AvisoMensagem.IsOpen || ultimoErroInesperado == default)
            throw new InvalidOperationException("Uma exceção desconhecida deve ser detectada sem abrir uma faixa.");
        R.AvisoMensagem.IsOpen = false;
        ultimoErroInesperado = default;
    }

    // Reutiliza a imagem do relatório fictício. O teste da ficha não depende de uma instalação do QGIS.
    async Task ConferirHistoricoDaFichaAsync(SessaoRevisao revisao, string pasta)
    {
        var p = revisao.Projeto;
        var campo = MapaDoRelatorio.CampoDoValor(1);
        var original = MapaDoRelatorio.RotuloDoValor(p, campo);
        await SelecionarAsync(MapaDoRelatorio.Linha);
        AbrirJanelaGrupo(campo);
        var ficha = MapaDoRelatorio.Dados(p);
        const string lote = "Lote de teste / quadra";
        ficha.Insert(1, new JsonObject { ["grupo"] = "Identificação", ["rotulo"] = lote, ["valor"] = "L-1 / Q-2" });
        var mapa = MapaDoRelatorio.Novo(MapaDoRelatorio.Imagem(p)!, MapaDoRelatorio.Legenda(p), ficha, null, null);
        var versao = versoesDoMapa!.Adicionar("Ficha de teste", mapa, []);
        EscolherVersaoDoMapa(versao.Numero);
        if (!await ValidarVersaoDoMapaAsync() || MapaDoRelatorio.RotuloDoValor(p, campo) != lote)
            throw new InvalidOperationException("A ficha de teste não foi aplicada. " + string.Join(" ", ultimosErros));

        async Task ConferirAsync(string comando, string? rotulo, string texto, string? destino)
        {
            var registros = revisao.HistoricoCompleto.Count;
            camposNoPainel[campo].Caixa.Text = texto;
            await ExecutarComandoAsync(comando);
            if (ultimosErros.Count == 0 || revisao.HistoricoCompleto.Count != registros ||
                MapaDoRelatorio.RotuloDoValor(p, campo) != rotulo || pendentes.Texto(campo) != texto || camposNoPainel[campo].Caixa.Text != texto)
                throw new InvalidOperationException("O histórico deslocou ou perdeu uma edição pendente na ficha do mapa.");
            DescartarPendenciasDoGrupo(pendentes.Todas());
            await ExecutarComandoAsync(comando);
            if (MapaDoRelatorio.RotuloDoValor(p, campo) != destino || pendentes.Pendente(campo))
                throw new InvalidOperationException("O histórico não voltou a trocar a ficha após o descarte.");
        }
        await ConferirAsync(ComandosApp.EditarDesfazer, lote, "L-2 / Q-5", original);
        await ConferirAsync(ComandosApp.EditarRefazer, original, "360 m²", lote);
        await File.WriteAllTextAsync(Path.Combine(pasta, "historico-mapa.ok"), "Desfazer e refazer preservaram a edição pendente e funcionaram após o descarte.");
    }

    async Task ConferirAcoesDaLinhaAsync()
    {
        var linha = new LinhaDeCampo("teste", "Título extenso para conferir a quebra do cabeçalho da janela", "", true, true)
            { Width = 270 };
        R.PropCampos.Children.Insert(0, linha);
        try
        {
            linha.Mostrar("Texto fictício", true, true, true);
            R.PropCampos.UpdateLayout();
            double Topo(FrameworkElement controle) => controle.TransformToVisual(linha).TransformPoint(default).Y;
            if (linha.Caixa.ActualWidth < linha.ActualWidth - 30 || new FrameworkElement[] { linha.Validar, linha.Ia, linha.Visivel! }
                .Any(controle => Topo(controle) + controle.ActualHeight > Topo(linha.Caixa) + 1))
                throw new InvalidOperationException("O cabeçalho ocupa o espaço da caixa ou as ações se sobrepõem ao texto.");
            var enviado = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            linha.AoPedirIa += (_, instrucao) => { enviado.TrySetResult(instrucao); return Task.CompletedTask; };
            new ButtonAutomationPeer(linha.Ia).Invoke();
            R.PropCampos.UpdateLayout();
            var melhorar = NosDe(linha).OfType<Button>().Single(b => Equals(b.Content, "Melhorar"));
            new ButtonAutomationPeer(melhorar).Invoke();
            var instrucao = await enviado.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (!instrucao.Contains("infinitivo") || !instrucao.Contains("linguagem simples"))
                throw new InvalidOperationException("Melhorar sem instrução não iniciou a revisão geral do texto.");
        }
        finally { R.PropCampos.Children.Remove(linha); }
    }

}
