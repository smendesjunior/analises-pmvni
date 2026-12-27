using System.Text.Json;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Modo --captura (desenvolvimento): o editor de texto do despacho aberto em cada um dos cinco tipos, com um texto formatado
/// de exemplo; a folha depois de aplicar; e o DOCX e o PDF gerados (sem assinatura), para conferir que a formatação chega ao arquivo.</summary>
public sealed partial class MainWindow
{
    // --captura com PMVNI_CAPTURA_APENAS=progresso. Sem abrir processo, gerar arquivo ou assinar.
    async Task ConferirProgressoAsync(string pasta)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR")))
            throw new InvalidOperationException("Use uma pasta de dados de teste.");
        var pagina = new PaginaNovoDespacho { MaxHeight = 480 };
        Grid.SetRowSpan(pagina, Raiz.RowDefinitions.Count);
        Grid.SetColumnSpan(pagina, Raiz.ColumnDefinitions.Count);
        Canvas.SetZIndex(pagina, 100);
        Raiz.Children.Add(pagina);
        try
        {
            foreach (var espera in new[] { pagina.Espera, R.Espera })
                if (espera.Background is not SolidColorBrush { Color.A: 0 } || !espera.IsHitTestVisible)
                    throw new InvalidOperationException("A espera precisa interceptar o clique sem cobrir a folha.");
            var cartao = pagina.JanelaProgresso;
            var botao = pagina.BotaoInterromper;
            pagina.MostrarEspera(OperacaoEditor.Assinar);
            foreach (var nome in new[] { "claro", "escuro", "solido" })
            {
                pagina.RequestedTheme = nome == "escuro" ? ElementTheme.Dark : ElementTheme.Light;
                await Task.Delay(250);
                if (nome == "solido")
                {
                    cartao.MaxWidth = 296;
                    if (cartao.Background is AcrylicBrush vidro)
                        cartao.Background = new AcrylicBrush { AlwaysUseFallback = true, FallbackColor = vidro.FallbackColor };
                }
                Raiz.UpdateLayout();
                var sombra = NosDe(cartao).OfType<Border>().FirstOrDefault(b => b.Shadow is ThemeShadow);
                if (cartao.CornerRadius.TopLeft < 24 || sombra is null || sombra.Translation.Z < 64 || sombra.Opacity > .65 ||
                    (Movimento.TransparenciaPermitida && cartao.Background is not AcrylicBrush))
                    throw new InvalidOperationException("Confira o acrílico, os cantos e a sombra da janela de andamento.");
                ConferirCantoDoRodape(cartao, cartao.CornerRadius, botao);
                var centro = botao.TransformToVisual(Raiz).TransformPoint(new Windows.Foundation.Point(botao.ActualWidth / 2, botao.ActualHeight / 2));
                var alvo = VisualTreeHelper.FindElementsInHostCoordinates(centro, Raiz).FirstOrDefault();
                if (alvo is null || !DentroDe(alvo, botao) || !botao.IsEnabled || pagina.TextoEspera.IsTextTrimmed || pagina.TituloEspera.IsTextTrimmed)
                    throw new InvalidOperationException("A mensagem foi cortada ou o botão de cancelamento ficou inacessível.");
                await CapturaXaml.CapturarXamlAsync(pagina, Path.Combine(pasta, $"progresso-{nome}.png"));
            }
            if (!botao.Focus(FocusState.Keyboard)) throw new InvalidOperationException("Cancelar geração não recebeu foco.");
            pagina.MostrarEspera(OperacaoEditor.Gravar);
            if (botao.Visibility != Visibility.Collapsed) throw new InvalidOperationException("Gravação com cancelamento indevido.");
            pagina.MostrarEspera(null);
            if (pagina.Espera.Visibility != Visibility.Collapsed || pagina.Anel.IsActive)
                throw new InvalidOperationException("A janela de andamento não saiu.");
        }
        finally { Raiz.Children.Remove(pagina); }
        await File.WriteAllTextAsync(Path.Combine(pasta, "progresso.ok"), "Temas, largura estreita, foco e cancelamento conferidos.");
    }

    async Task ConferirGeracaoComJanelaAbertaAsync(string pasta)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PMVNI_KIT_RAIZ")))
            throw new InvalidOperationException("Use pastas de dados e kit de teste para esta captura.");
        var raiz = Path.Combine(pasta, "processos");
        var pastaProcesso = Path.Combine(raiz, "2099", "0001 - 2099 - TESTE FICTICIO");
        Directory.CreateDirectory(pastaProcesso);
        DefinirPastaProcessos(raiz);
        await AbrirNovoDespachoAsync(TipoDespacho.Correcao);
        var s = novo ?? throw new InvalidOperationException("O modelo de correção não abriu.");
        await TrocarProcessoNaVezAsync(s.Processos.Single());
        var r = s.Rascunho ?? throw new InvalidOperationException("O processo fictício não abriu.");
        var id = r.AdicionarExigencia("Texto inicial fictício.", "", "GRUPO TESTE");
        AtualizarPrevia();
        var chave = "exigencia:" + id + ":texto";
        N.PedirAIaNoEditor = (_, _, _, _) => Task.FromResult("Conferir a **medida fictícia**.");
        await FocarNaFolhaParaCapturaAsync(chave);
        await N.DocumentoEditavel.ExecuteScriptAsync("""
            ativo.textContent = "Texto manual fictício."; gravar(ativo);
            document.querySelector('#instrucao').value = 'Ajuste o texto fictício.'; pedirIa();
            """);
        for (var i = 0; i < 100 && r.Pendencias.Single().Texto != "Conferir a medida fictícia."; i++) await Task.Delay(50);
        var estadoRevisado = r.Salvar();
        DesfazerDespacho(desfazer: true);
        if (r.Pendencias.Single().Texto != "Texto manual fictício.")
            throw new InvalidOperationException("Desfazer o ajuste da IA não recuperou o texto manual.");
        DesfazerDespacho(desfazer: false);
        if (!r.Salvar().Igual(estadoRevisado))
            throw new InvalidOperationException("Refazer o ajuste da IA perdeu conteúdo ou formatação.");

        if (s.Relatorios.Count != 0) throw new InvalidOperationException("A pasta fictícia deve estar sem relatórios.");
        await AutomaticoNoPainelNaVezAsync();
        var guardado = RascunhosGuardados.Ler(RaizRascunhos, pastaProcesso, s.Tipo);
        if (!ReferenceEquals(s.Rascunho, r) || !r.Salvar().Igual(estadoRevisado) || guardado?.Estado.Igual(estadoRevisado) != true)
            throw new InvalidOperationException("A tentativa sem relatório perdeu o texto revisado ou o rascunho guardado.");
        await ConferirListaRascunhosAsync(pasta, pastaProcesso, guardado);
        s = novo ?? throw new InvalidOperationException("A retomada não abriu a edição.");
        r = s.Rascunho ?? throw new InvalidOperationException("Não há texto na edição retomada.");
        await GerarEConferirAsync();
        if (r.Pendencias.Single().Texto != "Conferir a medida fictícia." || s.Preparacao is not { Erros.Count: 0, Pdf: { } pdf } prep)
            throw new InvalidOperationException("A edição não chegou ao preparo. " + s.Preparacao?.MensagemSemPdf);
        await File.WriteAllBytesAsync(Path.Combine(pasta, "despacho-ficticio.docx"), prep.Docx);
        await File.WriteAllBytesAsync(Path.Combine(pasta, "despacho-ficticio.pdf"), pdf);
        VoltarParaEdicao();
        await TrocarTipoNaVezAsync(TipoDespacho.Aprovacao);
        await TrocarTipoNaVezAsync(TipoDespacho.Correcao);
        if (s.Rascunho?.Pendencias.SingleOrDefault()?.Texto != "Conferir a medida fictícia.")
            throw new InvalidOperationException("A troca de tipo perdeu o rascunho de correção.");
        await File.WriteAllTextAsync(Path.Combine(pasta, "janela-despacho.ok"), "Voltar, validar ajuste da IA, gerar Word e PDF e recuperar o rascunho por tipo conferidos.");
    }

    // Só usa o processo sintético desta captura. Nunca aciona um botão por posição na lista.
    async Task ConferirListaRascunhosAsync(string pasta, string processo, RascunhoGuardado original)
    {
        async Task<ContentDialog> Esperar(string titulo, ContentDialog? anterior = null)
        {
            for (var i = 0; i < 100; i++)
            {
                await Task.Delay(80);
                var dlg = VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot).Select(p => p.Child).OfType<ContentDialog>()
                    .FirstOrDefault(d => d != anterior && d.IsLoaded && Equals(d.Title, titulo));
                if (dlg is not null && NosDe(dlg).OfType<Button>().Any(b => b.IsLoaded && b.ActualWidth > 0))
                {
                    await Task.Delay(300);
                    return dlg;
                }
            }
            throw new InvalidOperationException("O diálogo não abriu. " + titulo + " " + N.AvisoMensagem.Message);
        }
        void Acionar(ContentDialog d, TipoDespacho tipo, string acao)
        {
            var botao = NosDe(d).OfType<Button>().Single(b => b.Tag is LinhaRascunho l && l.Ficha.PastaProcesso == processo
                && l.Ficha.Tipo == tipo && Equals(b.Content, acao));
            if (botao.ActualWidth < 30 || !botao.IsEnabled) throw new InvalidOperationException("Ação inacessível. " + acao);
            new ButtonAutomationPeer(botao).Invoke();
        }
        static void Responder(ContentDialog d, bool sim)
        {
            if (d.DefaultButton != ContentDialogButton.Close) throw new InvalidOperationException("O descarte não pode ser a opção padrão.");
            new ButtonAutomationPeer(NosDe(d).OfType<Button>().Single(b => b.Name == (sim ? "PrimaryButton" : "CloseButton"))).Invoke();
        }
        void ConferirOriginal()
        {
            if (RascunhosGuardados.Ler(RaizRascunhos, processo, TipoDespacho.Correcao)?.Ficha != original.Ficha)
                throw new InvalidOperationException("O rascunho de correção mudou durante a consulta.");
        }
        const TipoDespacho aprovacao = TipoDespacho.Aprovacao;
        await TrocarTipoNaVezAsync(aprovacao);
        Editar(r => r.DefinirArea("100,00"));
        if (novo?.Tipo != aprovacao) throw new InvalidOperationException("Tipo da edição incorreto.");
        var arquivo = RascunhosGuardados.Caminho(RaizRascunhos, processo, aprovacao);
        using (File.Open(arquivo, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Editar(r => r.DefinirArea("125,00"));
            if (!N.AvisoRascunho.IsOpen || await ResolverJanelaDoDespachoAsync(novo))
                throw new InvalidOperationException("A gravação bloqueada não protegeu a edição.");
        }
        if (!await ResolverJanelaDoDespachoAsync(novo) || N.AvisoRascunho.IsOpen)
            throw new InvalidOperationException("O Editor não tentou salvar após liberar o arquivo.");
        var outro = RascunhosGuardados.Ler(RaizRascunhos, processo, aprovacao) ?? throw new InvalidOperationException("A área não foi salva.");
        if (!outro.Estado.Igual(novo.Rascunho!.Salvar())) throw new InvalidOperationException("A segunda edição da área não foi salva.");
        var painel = new ListaRascunhos();
        painel.Carregar([new(original.Ficha, false, false), new(outro.Ficha, true, false)], false, " correcao ");
        if (painel.FindName("Lista") is not ListView { ItemsSource: IReadOnlyList<LinhaRascunho> filtrados }
            || filtrados.Count != 1 || filtrados[0].Ficha != original.Ficha)
            throw new InvalidOperationException("A pesquisa sem acentos não encontrou o rascunho de correção.");
        await FocarNaFolhaParaCapturaAsync("cabecalho:protocolo");
        await N.DocumentoEditavel.ExecuteScriptAsync("document.querySelector('[data-tab=despacho]').click(); document.querySelector('[data-action=rascunhos]').click()");
        var lista = await Esperar("Rascunhos");
        await CapturaXaml.CapturarXamlAsync(lista, Path.Combine(pasta, "rascunhos.png"));
        Acionar(lista, aprovacao, "Descartar");
        var pergunta = await Esperar("Descartar este rascunho?");
        Responder(pergunta, false);
        lista = await Esperar("Rascunhos", lista);
        if (RascunhosGuardados.Ler(RaizRascunhos, processo, aprovacao)?.Ficha != outro.Ficha || novo?.Tipo != aprovacao)
            throw new InvalidOperationException("Cancelar alterou o rascunho.");
        Acionar(lista, aprovacao, "Descartar");
        Responder(await Esperar("Descartar este rascunho?", pergunta), true);
        lista = await Esperar("Rascunhos", lista);
        if (novo is not null || RascunhosGuardados.Ler(RaizRascunhos, processo, aprovacao) is not null)
            throw new InvalidOperationException("O descarte não encerrou a aprovação aberta.");
        ConferirOriginal();
        lista.Hide();
        await NaFilaAsync(() => Task.CompletedTask);
        await Task.Delay(500);
        Raiz.UpdateLayout();
        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, "barra-rascunhos.png"));
        var botao = NosDe(Faixa).OfType<AppBarButton>().SingleOrDefault(b => Equals(b.Tag, ComandosApp.DespachosRascunhos));
        if (botao is not { IsEnabled: true, Label: "Rascunhos", ActualHeight: > 20, ActualWidth: > 24 } || Faixa.Visibility != Visibility.Visible)
            throw new InvalidOperationException($"Botão de rascunhos indisponível. Faixa {Faixa.ActualHeight}, {Faixa.Visibility}. Botão {botao?.Label} {botao?.ActualWidth} x {botao?.ActualHeight}.");
        new ButtonAutomationPeer(botao).Invoke();
        lista = await Esperar("Rascunhos", lista);
        Acionar(lista, TipoDespacho.Correcao, "Retomar");
        for (var i = 0; i < 300 && novo?.Recuperado is null; i++) await Task.Delay(100);
        await NaFilaAsync(() => Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(30));
        if (novo?.Processo?.Pasta != processo || novo.Recuperado?.Ficha != original.Ficha || novo.Rascunho?.Salvar().Igual(original.Estado) != true)
            throw new InvalidOperationException("A retomada perdeu a origem, o texto ou a formatação.");
        ConferirOriginal();
        await File.WriteAllTextAsync(Path.Combine(pasta, "rascunhos.ok"), "Gravação automática, falha e nova tentativa, duas barras, cancelamento, descarte individual e retomada com formatação conferidos.");
    }

    async Task FocarNaFolhaParaCapturaAsync(string chave)
    {
        var json = JsonSerializer.Serialize(chave);
        for (var i = 0; i < 100; i++)
        {
            if (N.DocumentoEditavel.CoreWebView2 is not null &&
                await N.DocumentoEditavel.ExecuteScriptAsync($"typeof buscar === 'function' && !!buscar({json})") == "true")
            {
                await N.DocumentoEditavel.ExecuteScriptAsync($"escolher({json})");
                return;
            }
            await Task.Delay(100);
        }
        throw new InvalidOperationException("O campo fictício não carregou na folha.");
    }

    static readonly TipoDespacho[] TiposDaCaptura =
        [TipoDespacho.Aprovacao, TipoDespacho.Correcao, TipoDespacho.Entrega, TipoDespacho.Devolucao, TipoDespacho.Generico];

    /// <summary>Negrito, itálico + sublinhado em 14 pt, marca-texto amarelo, justificado e uma lista com marcadores centralizada no fim.</summary>
    static TextoRico ExemploDaCaptura(string texto) => new([
        new ParagrafoRico([new("Texto de exemplo com "), new("negrito", Negrito: true), new(", "), new("itálico sublinhado", Italico: true, Sublinhado: true, TamanhoPt: 14),
            new(", "), new("tachado", Tachado: true), new(" e "), new("marca-texto", Marca: CorMarcaTexto.Amarelo), new(". " + texto)], AlinhamentoRico.Justificado),
        new ParagrafoRico([new("primeiro item da lista")], Lista: ListaRica.Marcadores),
        new ParagrafoRico([new("segundo item", Marca: CorMarcaTexto.Verde)], AlinhamentoRico.Centro, ListaRica.Marcadores),
    ]);

    /// <summary>Os grupos do despacho (2026-12-06): a folha com um grupo fora, a janela do cabeçalho, a de uma exigência, a da exigência
    /// nova (pela faixa), a de um parágrafo da aprovação (tipo de obra) e a de um bloco da devolução.</summary>
    async Task CapturarGruposDoDespachoAsync(string pasta)
    {
        async Task<SessaoNovoDespacho?> Abrir(TipoDespacho t)
        {
            foreach (var d in VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot).Select(p => p.Child).OfType<Microsoft.UI.Xaml.Controls.ContentDialog>()) d.Hide();
            await MudarModuloAsync(Modulo.Despachos);
            if (novo is not null) FecharNovoDespacho();
            // Sem pasta de processos a página fica no passo 1 ("Escolha o processo"): segue pelo "Sem processo".
            if (!await AbrirNovoDespachoAsync(t) && novo is null) return null;
            await DespachoSemProcessoAsync();
            await Task.Delay(1500);
            return novo is { Rascunho: not null } s ? s : null;
        }
        async Task Foto(FrameworkElement e, string nome)
        {
            await Task.Delay(900);
            try { await CapturaXaml.CapturarXamlAsync(e, Path.Combine(pasta, nome)); } catch (ArgumentException ex) { RegistroErros.Gravar("captura", ex); }
        }

        if (await Abrir(TipoDespacho.Correcao) is { Rascunho: { } r } s)
        {
            r.AdicionarExigencia("Apresentar a planta de situação com as cotas do lote e os afastamentos.", "LC 70/1990, art. 10", "GERAL E DOCUMENTAÇÃO");
            r.AdicionarExigencia("Indicar a área permeável mínima no quadro de áreas.", "LC 70/1990, art. 45", "GERAL E DOCUMENTAÇÃO");
            var terceira = r.AdicionarExigencia("Corrigir a largura da escada para 1,20 m.", "LC 70/1990, art. 95", "ACESSIBILIDADE");
            MudarPeloGrupo(x => x.DefinirGrupoVisivel(GruposDespacho.Exigencia(terceira), false));
            PreencherConteudo(s);
            await Foto(Raiz, "despacho-grupos.png");
            N.AbrirGrupo(GruposDespacho.Cabecalho, "cabecalho:protocolo");
            await Foto(Raiz, "despacho-janela-cabecalho.png");
            await N.DocumentoEditavel.ExecuteScriptAsync("document.activeElement?.blur()");
            N.AbrirGrupo(GruposDespacho.Exigencia(r.Pendencias[0].ItemId), "exigencia:" + r.Pendencias[0].ItemId + ":texto");
            await Foto(Raiz, "despacho-janela-exigencia.png");
            await Foto(Raiz, "despacho-janela-exigencia-so.png");
            await N.DocumentoEditavel.ExecuteScriptAsync("document.activeElement?.blur()");
            N.AbrirGrupo(GruposDespacho.Exigencia(terceira), null);
            await Foto(Raiz, "despacho-janela-exigencia-fora.png");
            await N.DocumentoEditavel.ExecuteScriptAsync("document.activeElement?.blur()");
            await ExecutarComandoAsync(ComandosApp.DespachosAdicionarExigencia);
            await Foto(Raiz, "despacho-janela-nova.png");
            await N.DocumentoEditavel.ExecuteScriptAsync("document.activeElement?.blur()");
        }
        if (await Abrir(TipoDespacho.Aprovacao) is { } a)
        {
            var grupo = a.Previa(comOcultos: true).FirstOrDefault(p => p.TrechosOuTexto.Any(x => x.Chave == ConteudoDespacho.ChaveIntervencao))?.Grupo;
            if (grupo is not null) { N.AbrirGrupo(grupo, ConteudoDespacho.ChaveIntervencao); await Foto(Raiz, "despacho-janela-aprovacao.png"); await N.DocumentoEditavel.ExecuteScriptAsync("document.activeElement?.blur()"); }
        }
        if (await Abrir(TipoDespacho.Devolucao) is { } d)
        {
            var grupo = d.Previa(comOcultos: true).Select(p => p.Grupo).FirstOrDefault(g => g is not null && GruposDespacho.IndiceDoBloco(g) is not null);
            if (grupo is not null) { N.AbrirGrupo(grupo, null); await Foto(Raiz, "despacho-janela-bloco.png"); await N.DocumentoEditavel.ExecuteScriptAsync("document.activeElement?.blur()"); }
        }
        if (novo is not null) FecharNovoDespacho();
    }

    async Task CapturarEditorDeTextoAsync(string pasta)
    {
        var relato = new Dictionary<string, object?>();
        foreach (var t in TiposDaCaptura)
        {
            var nome = t.ToString().ToLowerInvariant();
            var item = new Dictionary<string, object?>();
            relato[nome] = item;
            try
            {
                // Uma pergunta deixada aberta por um quadro anterior não pode bloquear este.
                foreach (var d in VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot).Select(p => p.Child).OfType<Microsoft.UI.Xaml.Controls.ContentDialog>()) d.Hide();
                await MudarModuloAsync(Modulo.Despachos);
                if (novo is not null) FecharNovoDespacho(); // sem a pergunta "Descartar o despacho em edição?"
                var abriu = await AbrirNovoDespachoAsync(t);
                if (!abriu) { await Task.Delay(1500); if (novo is not null) FecharNovoDespacho(); abriu = await AbrirNovoDespachoAsync(t); }
                if (!abriu && novo is null) { item["erro"] = "não abriu: " + InfoMensagemAtual.Title + " " + InfoMensagemAtual.Message; continue; }
                await DespachoSemProcessoAsync();
                await Task.Delay(1500);
                if (novo is not { Rascunho: { } r } s) { item["erro"] = "sem rascunho"; continue; }
                // Sem relatório não há exigências: a correção ganha uma escrita à mão, como pelo botão "Adicionar exigência".
                if (t == TipoDespacho.Correcao && r.Pendencias.Count == 0) { r.AdicionarExigencia("Apresentar a planta de situação.", "LC 70/1990, art. 10"); PreencherConteudo(s); }
                // Os campos a preencher do formulário e da aprovação recebem valores fictícios (o texto formatado entra depois).
                var editado = s.Previa().SelectMany(p => p.TrechosOuTexto).FirstOrDefault(x => x.Chave is { } k && ConteudoDespacho.AceitaFormatacao(k))?.Chave;
                foreach (var c in s.Previa().SelectMany(p => p.TrechosOuTexto).Where(x => x.Faltando is not null && x.Chave is { } k && k != editado).ToList())
                    ConteudoDespacho.AplicarEdicao(r, c.Chave!, c.Chave == ConteudoDespacho.ChaveArea ? "210,52" : c.Chave == ConteudoDespacho.ChaveIntervencao ? "obra nova" : "Valor fictício");
                PreencherConteudo(s);
                await Task.Delay(800);

                if (editado is null) { item["erro"] = "nenhum trecho formatável"; continue; }
                await FocarNaFolhaParaCapturaAsync(editado);
                var exemplo = ExemploDaCaptura(await N.DocumentoEditavel.ExecuteScriptAsync("ativo.textContent"));
                var exemploJson = TextoRicoJson.Escrever(exemplo).ToJsonString();
                await N.DocumentoEditavel.ExecuteScriptAsync($"rico(ativo, {exemploJson}); gravar(ativo);");
                await N.DocumentoEditavel.ExecuteScriptAsync("getSelection().collapse(ativo, ativo.childNodes.length); document.querySelector('[data-action=table]').click()");
                item["lido"] = await N.DocumentoEditavel.ExecuteScriptAsync("ler(ativo)");
                await FotoDaFolhaAsync($"editor-texto-{nome}.png");
                if (t == TipoDespacho.Generico)
                {
                    await N.DocumentoEditavel.ExecuteScriptAsync("document.querySelector('#instrucao').value='Ponha a palavra exemplo em negrito.'; pedirIa()");
                    for (var i = 0; i < 300 && await N.DocumentoEditavel.ExecuteScriptAsync("!!pendenteIA") == "true"; i++) await Task.Delay(1000);
                    item["ia_texto"] = await N.DocumentoEditavel.ExecuteScriptAsync("ativo.textContent");
                    await FotoDaFolhaAsync($"editor-texto-{nome}-ia.png");
                }

                async Task FotoDaFolhaAsync(string arquivo) =>
                    await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, arquivo));
                await Task.Delay(1200);
                await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, $"editor-texto-{nome}-folha.png"));
                await File.WriteAllTextAsync(Path.Combine(pasta, "editor-texto.json"), JsonSerializer.Serialize(relato, new JsonSerializerOptions { WriteIndented = true }));
                item["faltando"] = r.Faltando();

                // DOCX e PDF como no "Gerar e conferir" (sem assinatura).
                var prep = await s.PrepararAsync(Conversor, null);
                item["erros"] = prep.Erros;
                item["paginas"] = prep.Paginas;
                await File.WriteAllBytesAsync(Path.Combine(pasta, $"editor-texto-{nome}.docx"), prep.Docx);
                if (prep.Pdf is { } pdf) await File.WriteAllBytesAsync(Path.Combine(pasta, $"editor-texto-{nome}.pdf"), pdf);
                s.Descartar();
            }
            catch (Exception e) { item["erro"] = e.ToString(); }
        }
        await File.WriteAllTextAsync(Path.Combine(pasta, "editor-texto.json"), JsonSerializer.Serialize(relato, new JsonSerializerOptions { WriteIndented = true }));
    }
}
