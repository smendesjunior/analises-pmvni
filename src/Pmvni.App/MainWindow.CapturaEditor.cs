using System.Text.Json;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Modo --captura (desenvolvimento): o editor de texto do despacho aberto em cada um dos cinco tipos, com um texto formatado
/// de exemplo; a folha depois de aplicar; e o DOCX e o PDF gerados (sem assinatura), para conferir que a formatação chega ao arquivo.</summary>
public sealed partial class MainWindow
{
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
        N.AbrirGrupo(GruposDespacho.Exigencia(id), chave);
        var editor = N.EditorDaJanela ?? throw new InvalidOperationException("A janela da exigência não abriu.");
        for (var i = 0; i < 50 && (!editor.Caixa.IsLoaded || editor.TextoPuro != "Texto inicial fictício."); i++) await Task.Delay(100);
        if (editor.TextoPuro != "Texto inicial fictício.") throw new InvalidOperationException("O texto da exigência não carregou.");
        editor.Carregar(TextoRico.DeTexto("Texto manual fictício."));

        async Task GerarEscolhendoAsync(string botao)
        {
            var geracao = GerarEConferirAsync();
            var dialogo = await EsperarDialogoAsync() ?? throw new InvalidOperationException("O Editor avançou sem consultar as edições da janela.");
            var acao = NosDe(dialogo).OfType<Microsoft.UI.Xaml.Controls.Button>().First(b => b.Name == botao);
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(acao)).Invoke();
            await geracao;
        }

        await GerarEscolhendoAsync("CloseButton");
        if (!N.JanelaGrupoAberta || s.Preparacao is not null || editor.TextoPuro != "Texto manual fictício.")
            throw new InvalidOperationException("Voltar não manteve a edição aberta.");
        if (await editor.PedirIaParaCapturaAsync("Ajuste o texto fictício.") is { } erro) throw new InvalidOperationException(erro);
        await GerarEscolhendoAsync("PrimaryButton");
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
            N.FecharJanelaGrupo();
            N.AbrirGrupo(GruposDespacho.Exigencia(r.Pendencias[0].ItemId), "exigencia:" + r.Pendencias[0].ItemId + ":texto");
            await Foto(Raiz, "despacho-janela-exigencia.png");
            await Foto(N.JanelaGrupo, "despacho-janela-exigencia-so.png");
            N.FecharJanelaGrupo();
            N.AbrirGrupo(GruposDespacho.Exigencia(terceira), null);
            await Foto(N.JanelaGrupo, "despacho-janela-exigencia-fora.png");
            N.FecharJanelaGrupo();
            await ExecutarComandoAsync(ComandosApp.DespachosAdicionarExigencia);
            await Foto(Raiz, "despacho-janela-nova.png");
            N.FecharJanelaGrupo();
        }
        if (await Abrir(TipoDespacho.Aprovacao) is { } a)
        {
            var grupo = a.Previa(comOcultos: true).FirstOrDefault(p => p.TrechosOuTexto.Any(x => x.Chave == ConteudoDespacho.ChaveIntervencao))?.Grupo;
            if (grupo is not null) { N.AbrirGrupo(grupo, ConteudoDespacho.ChaveIntervencao); await Foto(Raiz, "despacho-janela-aprovacao.png"); N.FecharJanelaGrupo(); }
        }
        if (await Abrir(TipoDespacho.Devolucao) is { } d)
        {
            var grupo = d.Previa(comOcultos: true).Select(p => p.Grupo).FirstOrDefault(g => g is not null && GruposDespacho.IndiceDoBloco(g) is not null);
            if (grupo is not null) { N.AbrirGrupo(grupo, null); await Foto(Raiz, "despacho-janela-bloco.png"); N.FecharJanelaGrupo(); }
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

                if (!N.AbrirEditorParaCaptura()) { item["erro"] = "nenhum trecho formatável"; continue; }
                for (var espera = 0; espera < 20 && N.editorAberto is null; espera++) await Task.Delay(200);
                if (N.editorAberto is null) { N.AbrirEditorParaCaptura(); for (var espera = 0; espera < 20 && N.editorAberto is null; espera++) await Task.Delay(200); }
                if (N.editorAberto is not { } editor) { item["erro"] = "editor não abriu"; continue; }
                await Task.Delay(400);
                editor.Carregar(ExemploDaCaptura(editor.TextoPuro));
                // Uma tabela 2 × 3 no fim, como pelo botão "Inserir tabela"; o texto bruto mostra como o RichEdit a guarda.
                editor.Caixa.Document.Selection.SetRange(TextConstants.MaxUnitCount, TextConstants.MaxUnitCount);
                editor.InserirTabela(2, 3);
                await Task.Delay(300);
                item["bruto"] = editor.TextoBruto;
                await File.WriteAllTextAsync(Path.Combine(pasta, "editor-texto.json"), JsonSerializer.Serialize(relato, new JsonSerializerOptions { WriteIndented = true }));
                // Seleciona "negrito" para a barra mostrar o estado do trecho.
                editor.Caixa.Document.Selection.SetRange(21, 28);
                await Task.Delay(500);
                // Na janela do grupo (2026-12-06), a janela inteira; no cartão da data e do destinatário, o editor.
                FrameworkElement quadro = N.JanelaGrupoAberta ? N.JanelaGrupo : editor.Painel;
                try { await CapturaXaml.CapturarXamlAsync(quadro, Path.Combine(pasta, $"editor-texto-{nome}.png")); }
                catch (ArgumentException e) { item["captura do editor"] = e.Message; }
                var lido = editor.Ler();
                item["lido"] = lido.ToString();
                // Um pedido de verdade ao Luna 6 (esforço alto), só no uso geral: confere a ida e a volta do texto formatado.
                if (t == TipoDespacho.Generico)
                {
                    var relogio = System.Diagnostics.Stopwatch.StartNew();
                    item["ia_erro"] = await editor.PedirIaParaCapturaAsync("Ponha a palavra \"exemplo\" em negrito e acrescente no fim um parágrafo curto pedindo a devolução em 24 horas.");
                    item["ia_segundos"] = (int)relogio.Elapsed.TotalSeconds;
                    item["ia_texto"] = editor.Ler().ToString();
                    try { await CapturaXaml.CapturarXamlAsync(quadro, Path.Combine(pasta, $"editor-texto-{nome}-ia.png")); } catch (ArgumentException) { }
                }
                editor.ConfirmarParaCaptura(); // como clicar em ✓
                for (var espera = 0; espera < 20 && N.editorAberto is not null; espera++) await Task.Delay(200);
                await Task.Delay(1200);
                await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, $"editor-texto-{nome}-folha.png"));
                item["realces"] = N.UltimosRealces.Select(x => $"{x.Inicio}+{x.Tamanho}/{x.Total} {x.Texto}").ToList();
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
