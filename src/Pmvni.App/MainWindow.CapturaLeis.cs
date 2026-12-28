using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Pmvni.Composicao.Web;
using Pmvni.Legislacao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // --captura com PMVNI_CAPTURA_APENAS=leis. O perfil abaixo da captura contém cópias para o teste.
    async Task ConferirNavegacaoLeisAsync(string pasta)
    {
        var perfil = Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente);
        if (string.IsNullOrWhiteSpace(perfil) ||
            !PastaDados.Itinerante.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(pasta)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            !Directory.Exists(Path.Combine(PastaDados.Itinerante, "legislacao")))
            throw new InvalidOperationException("O teste de leis requer um acervo isolado dentro da pasta de captura.");

        var log = Path.Combine(pasta, "leis.txt");
        void Conferir(bool ok, string etapa)
        {
            if (!ok || ultimoErroInesperado != default || P.AvisoErro.IsOpen ||
                P.AvisoMensagem is { IsOpen: true, Severity: InfoBarSeverity.Error })
                throw new InvalidOperationException($"{etapa} — {P.AvisoErro.Message} {P.AvisoMensagem.Message}");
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

        var municipal = Path.Combine(pasta, "lei-municipal-ficticia.pdf");
        var federal = Path.Combine(pasta, "lei-federal-ficticia.pdf");
        if (File.Exists(municipal) && File.Exists(federal) && (await Task.Run(legislacao.Acervo.Listar)).Count == 0)
        {
            using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var (anexos, recusas) = await legislacao.AnexarAsync([municipal, federal], null, prazo.Token);
            if (recusas.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, recusas));
            Conferir(anexos.Count == 2, "Anexar e indexar dois PDFs fictícios no perfil isolado");
        }
        await MudarModuloAsync(Modulo.Legislacao);
        await NaFilaAsync(() => Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(70));
        Conferir(P.Leitor.CoreWebView2 is null && R.Navegador.CoreWebView2 is null,
            "A lista de legislação não abriu leitores de lei ou de relatório.");
        var indice = await legislacao.IndiceAsync().WaitAsync(TimeSpan.FromSeconds(30));
        await lendoEmentas.WaitAsync(TimeSpan.FromSeconds(30));
        await Task.Yield();
        var ids = await Task.Run(() => legislacao.Acervo.Listar()
            .Where(a => a.TemTexto && a.Paginas > 0)
            .OrderByDescending(a => a.Paginas > 1).ThenBy(a => a.Paginas)
            .Where(a => legislacao.Acervo.TextoDaVersao(a) is { } texto &&
                LeituraPadronizada.Estruturar(texto).Any(b => b.Tipo == TipoBlocoLei.Artigo))
            .Select(a => a.Id).Take(2).ToArray());
        Conferir(ids.Length == 2, "Duas leis com artigos no perfil do teste");
        MostrarAbaDaLegislacao(P.AbaLeis);

        async Task ConferirLei(string id)
        {
            await Aguardar(() => figurasLeitura is null && documentoLei is { IsLoaded: true } && topicosLei.Count > 0,
                "Leitura e tópicos prontos");
            Raiz.UpdateLayout();
            Conferir(leiAberta?.Id == id && navegacaoLeis.Documento is not null && NaLeituraPadronizada &&
                P.ListaLeis.SelectedItem is Grid selecionado && Equals(selecionado.Tag, id) &&
                topicosNoCartao?.Parent == selecionado && topicosNoCartao.Children.Count == topicosLei.Count &&
                !selecaoNaLei && !IntervalosDaLei().Any(), "Um único cartão selecionado, com tópicos e sem seleção herdada");
        }

        // Exercita a mesma troca de vista do portal sem abrir uma conexão com o Leis.org.
        P.ConsultaVisivel = true;
        Conferir(await AbrirLeiAsync(ids[0]).WaitAsync(TimeSpan.FromSeconds(60)), "Abrir a primeira lei");
        Conferir(!P.ConsultaVisivel && Faixa.Habilitado(ComandosApp.ArquivoImprimir),
            "Abrir uma lei pela pesquisa geral volta ao acervo e permite imprimir");
        await ConferirLei(ids[0]);
        if (File.Exists(municipal) && File.Exists(federal))
            Conferir(topicosLei.Any(t => t.Bloco is { Tipo: TipoBlocoLei.Titulo, Rotulo: "ANEXO I", Pagina: 3 }) &&
                topicosLei.All(t => t.Bloco.Tipo != TipoBlocoLei.Artigo || !t.Bloco.Texto.Contains("QUADRO FICTÍCIO")),
                "Anexo no sumário da página 3, separado do último artigo");
        var cartoes = P.ListaLeis.Items.OfType<Grid>().ToArray();
        async Task ConferirEventoDeLeituraAsync(string controle, FrameworkElement esperado)
        {
            var id = leiAberta!.Id;
            var pagina = paginaLei;
            // Focus() pode aceitar a solicitação antes da conclusão da troca de foco.
            // Injete o evento só na leitura em repouso que RecuperarLeituraNativa trata.
            await Aguardar(() => !ocupado && !aplicando && naFila == 0 && !verificandoLeitura &&
                Raiz.XamlRoot is { } raiz && ReferenceEquals(FocusManager.GetFocusedElement(raiz), esperado) &&
                Baloes.LeituraSemSobreposicao(raiz, esperado),
                "Foco confirmado sem sobreposição interativa em " + controle);
            if (Raiz.XamlRoot is { } atual && Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(atual).Count > 0)
                Conferir(!Baloes.LeituraSemSobreposicao(atual, null), "Dica restrita ao botão que recebeu o foco");
            Conferir(leiAberta?.Id == id && paginaLei == pagina, "Foco preserva a lei e a página em " + controle);
            for (int n = 0; n < 3; ++n)
                AvisarErroInesperado(new System.Runtime.InteropServices.COMException("", unchecked((int)0x8000FFFF)));
            await Aguardar(() => !verificandoLeitura && leiAberta?.Id == id && paginaLei == pagina,
                "Avisos nativos preservam a lei e a página com foco em " + controle);
        }
        var anterior = documentoLei!;
        var trecho = topicosLei.First(t => t.Bloco.Tipo == TipoBlocoLei.Artigo).Alvo;
        await FocusManager.TryFocusAsync(anterior, FocusState.Keyboard);
        anterior.Select(trecho.Posicao(0), trecho.Posicao(Math.Min(6, trecho.Texto.Length)));
        await Aguardar(() => selecaoNaLei && SelecaoPadronizada().Texto.Length > 0, "Selecionar texto na primeira lei");
        await ConferirEventoDeLeituraAsync("texto", anterior);
        Conferir(SelecaoPadronizada().Texto.Length > 0, "Preservar a seleção durante o aviso nativo");
        P.ConsultaVisivel = true;
        Conferir(!Faixa.Habilitado(ComandosApp.ArquivoImprimir) && !Faixa.Habilitado(ComandosApp.LegislacaoCopiar) &&
            !Faixa.Habilitado(ComandosApp.LegislacaoCopiarCitacao) && !Faixa.Ligado(ComandosApp.LegislacaoLista),
            "O portal não oferece impressão ou cópia da lei oculta");
        await ExecutarComandoAsync(ComandosApp.LegislacaoLista);
        Conferir(!P.ConsultaVisivel && P.AbasPainel.SelectedItem == P.AbaLeis &&
            P.Painel.Visibility == Visibility.Visible && Faixa.Ligado(ComandosApp.LegislacaoLista),
            "Lista de leis retorna à lista visível a partir do portal");

        // Aguarde com a fila ocupada para reproduzir dois cliques rápidos e um comando da página anterior.
        var liberar = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var espera = NaFilaAsync(() => liberar.Task);
        var superado = AbrirLeiAsync(ids[0]);
        var desejado = AbrirLeiAsync(ids[1]);
        var atrasado = IrPaginaLegislacaoAsync(2);
        liberar.SetResult(true);
        await Task.WhenAll(espera, superado, desejado, atrasado).WaitAsync(TimeSpan.FromSeconds(65));
        Conferir(!superado.Result && desejado.Result && paginaLei == 1 && documentoLei != anterior,
            "Abrir a última lei solicitada e ignorar a página do PDF anterior");
        await ConferirLei(ids[1]);
        Conferir(cartoes.SequenceEqual(P.ListaLeis.Items.OfType<Grid>()), "Trocar leis preserva os cartões da lista");

        P.ListaLeis.ScrollIntoView(P.ListaLeis.SelectedItem);
        var numero = topicosLei.FindIndex(t => t.Bloco.Tipo == TipoBlocoLei.Artigo);
        var botao = (Button)topicosNoCartao!.Children[numero];
        await Aguardar(() => botao.IsLoaded, "Botão do artigo disponível");
        Conferir(botao.Focus(FocusState.Keyboard), "Focar o artigo no sumário");
        await ConferirEventoDeLeituraAsync("botão do artigo", botao);
        new ButtonAutomationPeer(botao).Invoke();
        await Aguardar(() => trechoAtivo == topicosLei[numero].Alvo && paginaLei == trechoAtivo.Bloco.Pagina, "Ir ao artigo pelo botão");
        Conferir(await AbrirLeiAsync(ids[0]).WaitAsync(TimeSpan.FromSeconds(60)), "Voltar à primeira lei com foco no botão anterior");
        await ConferirLei(ids[0]);
        var termo = topicosLei.Where(t => t.Bloco.Tipo == TipoBlocoLei.Artigo)
            .SelectMany(t => Regex.Matches(t.Bloco.Texto, @"\p{L}{5,}").Select(m => m.Value))
            .First(t => indice.LeisComTexto(t).Contains(ids[0]));
        await ProcurarNaVezAsync(termo, 0);
        Conferir(ocorrenciasLeitor.Count > 0 && trechoAtivo is not null, "Localizar na leitura uma palavra indexada");
        await CapturaXaml.CapturarXamlAsync(P, Path.Combine(pasta, "leis.png"));
        var anexoFinal = topicosLei.FindIndex(t => t.Bloco.Pagina == totalPaginasLei && t.Bloco.Pagina > 1);
        if (anexoFinal >= 0)
        {
            var irAoFinal = (Button)topicosNoCartao!.Children[anexoFinal];
            await Aguardar(() => irAoFinal.IsLoaded, "Botão do último tópico disponível");
            new ButtonAutomationPeer(irAoFinal).Invoke();
            await Aguardar(() => paginaLei == totalPaginasLei && Faixa.Habilitado(ComandosApp.LegislacaoPaginaAnterior) &&
                !Faixa.Habilitado(ComandosApp.LegislacaoPaginaProxima), "A faixa acompanha a página do último tópico");
            P.ModoLeitura.SelectedItem = P.ModoPdf;
            await NaFilaAsync(() => Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(35));
            var core = P.Leitor.CoreWebView2 ?? throw new InvalidOperationException("Leitor da lei não iniciado.");
            var paginaVisivel = await core.ExecuteScriptAsync(
                $"document.querySelector('.page[data-page-number=\"{totalPaginasLei}\"]').getBoundingClientRect().top < document.querySelector('#container').clientHeight");
            Conferir(paginaVisivel == "true" && paginaLei == totalPaginasLei, "A troca para o PDF original acompanha a página do tópico");
            P.ModoLeitura.SelectedItem = P.ModoPadronizado;
        }
        await IrPaginaLegislacaoAsync(2).WaitAsync(TimeSpan.FromSeconds(35));
        Conferir(!NaLeituraPadronizada && paginaLei == 2, "Ir à página 2 do PDF original");
        P.ConsultaVisivel = true;
        await ExecutarComandoAsync(ComandosApp.LegislacaoPaginaAnterior).WaitAsync(TimeSpan.FromSeconds(35));
        Conferir(!P.ConsultaVisivel && paginaLei == 1, "Voltar à primeira página do PDF a partir do portal");
        P.ModoLeitura.SelectedItem = P.ModoPadronizado;
        await Aguardar(() => NaLeituraPadronizada && topicosLei.Count > 0, "Voltar à leitura com o sumário");
        P.ConsultaVisivel = true;
        await PesquisarNaLegislacaoAsync(termo, 0);
        Conferir(P.ConsultaVisivel, "Atualizar a pesquisa em segundo plano mantém o portal");
        await PesquisarNaLegislacaoAsync(termo, 1);
        Conferir(!P.ConsultaVisivel, "Enter na pesquisa da legislação revela o acervo");
        if (anexosDoModulo.Any(a => !a.TemTexto))
        {
            await Aguardar(() => !legislacao.PreparandoOcr, "Pesquisa das páginas digitalizadas concluída");
            var ocr = indice.Pesquisar("Artigo 1").Resultados.First(r => r.Ocr);
            Conferir(await AbrirResultadoAsync(ocr, "Artigo 1") && !NaLeituraPadronizada &&
                leiAberta?.Id == ocr.AnexoId && paginaLei == ocr.Pagina, "Resultado de OCR leva à página do PDF original");
            Conferir(!escopoTodas && CaixaPesquisa.Text == "Artigo 1", "Preservar a consulta ao abrir a página digitalizada");
            var paginas = indice.Pesquisar("de", somenteAnexo: ocr.AnexoId).Resultados;
            if (paginas.Count >= 2)
            {
                Conferir(await AbrirResultadoAsync(paginas[0], "de"), "Abrir a primeira página encontrada");
                await ExecutarComandoAsync(ComandosApp.LegislacaoOcorrenciaProxima);
                Conferir(paginaLei == paginas[1].Pagina, "Avançar à próxima página com o termo por OCR");
                await ExecutarComandoAsync(ComandosApp.LegislacaoOcorrenciaAnterior);
                Conferir(paginaLei == paginas[0].Pagina, "Voltar à página anterior com o termo por OCR");
            }
        }
        await File.WriteAllTextAsync(Path.Combine(pasta, "leis.ok"), "Seleção, troca de leis, sumário, pesquisa e navegação conferidos.");
    }
}
