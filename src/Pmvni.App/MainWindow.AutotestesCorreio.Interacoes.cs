using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Composicao.Web;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    async Task ConferirEntradaUnificadaAsync()
    {
        _ = LaboratorioEmail.CarregarSeAutoteste() ?? throw new InvalidOperationException("Laboratório ausente.");
        var ct = vidaCorreio.Token;
        var central = await CentralAsync();
        var anterior = central.Opcoes.Unificada;
        var etapas = new List<string>();
        void Medir(string evento)
        {
            etapas.Add($"{DateTimeOffset.UtcNow:O} · {evento}");
            File.WriteAllLines(Path.Combine(Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente)!, "unificada.txt"), etapas);
        }
        try
        {
            if (moduloAtual == Modulo.Correio) await MudarModuloAsync(Modulo.Relatorios);
            await central.AlterarAsync(p => p with { Unificada = true }, ct);
            Medir("Solicitada a Entrada unificada");
            await MudarModuloAsync(Modulo.Correio);
            for (int i = 0; i < 300; i++)
            {
                if (paginaEmail?.FindName("Lista") is ListView { Items.Count: > 0 }) break;
                await Task.Delay(50, ct);
            }
            if (paginaEmail is not { } pagina || pagina.FindName("Lista") is not ListView { Items.Count: > 0 } lista)
                throw new InvalidOperationException("Nenhuma conta apresentou a primeira página.");
            var primeira = lista.Items.Cast<LinhaMensagemEmail>().First(l => l.Mensagem.MessageId == "homonimo@laboratorio.invalid");
            Medir($"Lista disponível · {lista.Items.Count} linhas · conta {primeira.Conta.Id}");
            if (!primeira.Unificada) throw new InvalidOperationException("Falta a identificação da conta.");
            var outra = lista.Items.Cast<LinhaMensagemEmail>().First(l => l.Mensagem.Chave != primeira.Mensagem.Chave);
            var pendente = new TaskCompletionSource<Chave?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var aberturaAntiga = pagina.AbrirAvisoAsync(pendente.Task);
            await pagina.AbrirAlvoAsync(primeira.Mensagem.Chave);
            pendente.SetResult(outra.Mensagem.Chave);
            await aberturaAntiga;
            if (navegacaoEmail.Selecionada != primeira.Mensagem.Chave)
                throw new InvalidOperationException("Um aviso resolvido com atraso mudou a conversa escolhida.");
            Medir("A escolha manual prevaleceu sobre um aviso anterior que terminou de carregar depois.");
            if (pagina.TotalHistorico != 1) throw new InvalidOperationException("O homônimo de outra conta entrou no histórico.");
            Medir("Mensagem aberta sem cruzar contas");
            await MudarModuloAsync(Modulo.Relatorios);
            await MudarModuloAsync(Modulo.Correio);
            var reaberta = await AguardarPaginaAsync();
            var linhas = ((ListView)reaberta.FindName("Lista")).Items.Cast<LinhaMensagemEmail>().ToArray();
            if (linhas.Any(l => l.TemNaoLidas) && (linhas[0].Periodo != "Não lidos" ||
                linhas.Count(l => l.Periodo == "Não lidos") != 1 ||
                linhas.SkipWhile(l => l.TemNaoLidas).Any(l => l.TemNaoLidas)))
                throw new InvalidOperationException("As mensagens não lidas das duas contas devem formar um único grupo no topo.");
            var duplicadas = linhas.Where(l => l.Mensagem.MessageId == "homonimo@laboratorio.invalid").ToArray();
            if (duplicadas.Length != 2 || duplicadas.Select(l => l.Mensagem.Chave.ContaId).Distinct().Count() != 2 ||
                linhas.Any(l => !l.Unificada || l.Conversa.Cartoes.Any(c => c.Ocorrencias.Any(m => m.Chave.ContaId != l.Conta.Id))))
                throw new InvalidOperationException("As duas contas não foram mantidas separadas após a retomada.");
            Medir($"Entrada retomada · {linhas.Length} linhas · dois homônimos independentes");
            var pastas = (ListView)reaberta.FindName("Pastas");
            // A LIST do laboratório não oferece STATUS. O monitor pode completar
            // antes da montagem da página, depois dela ou durante o retorno.
            for (int i = 0; i < 400; i++)
            {
                if (central.NaoLidas.HasValue && pastas.Items.OfType<LinhaPastaEmail>()
                    .Where(l => l.Pasta?.Funcao == FuncaoPasta.Enviados).Select(l => l.ContaId).Distinct().Count() == 2) break;
                await Task.Delay(50, ct);
            }
            var entradas = pastas.Items.OfType<LinhaPastaEmail>().Where(l => l.Pasta?.Funcao == FuncaoPasta.Entrada).ToArray();
            var unificada = entradas.Single(l => l.Unificada);
            var individuais = entradas.Where(l => !l.Unificada).DistinctBy(l => l.ContaId).ToArray();
            if (individuais.Length != 2 || central.NaoLidas is not int total || unificada.Pasta?.NaoLidas != total ||
                individuais.Any(l => l.Pasta?.NaoLidas is not int n || n != central.EstadoAtual(l.ContaId)?.Aviso.NaoLidas) ||
                individuais.Sum(l => l.Pasta!.NaoLidas) != total)
                throw new InvalidOperationException("Os números das duas entradas não correspondem ao contador geral.");
            var selecionada = pastas.SelectedItem;
            var origem = individuais[0];
            var inicial = central.EstadoAtual(origem.ContaId)!;
            var originais = inicial.Aviso.NaoLidas!.Value;
            reaberta.EstadoDaCaixa(inicial with { Aviso = inicial.Aviso with { NaoLidas = 1 }, TotalNaoLidas = total - originais + 1 });
            if (origem.Contagem != "1" || !origem.Acessivel.EndsWith("1 não lida", StringComparison.Ordinal) ||
                unificada.Pasta?.NaoLidas != total - originais + 1 || !ReferenceEquals(pastas.SelectedItem, selecionada) ||
                !pastas.Items.OfType<LinhaPastaEmail>().Any(l => ReferenceEquals(l, origem)))
                throw new InvalidOperationException("Ao atualizar o contador, a pasta perdeu a indicação ou a seleção.");
            reaberta.EstadoDaCaixa(inicial);
            if (origem.Pasta?.NaoLidas != originais || unificada.Pasta?.NaoLidas != total)
                throw new InvalidOperationException("Os totais da Entrada não foram restaurados.");
            Medir($"Contadores · {individuais[0].Contagem} + {individuais[1].Contagem} = {total} · mesma seleção, texto acessível e instâncias preservadas");
            var painel = (ListView)reaberta.FindName("Lista");
            var abas = (TabView)reaberta.FindName("Abas");
            var progresso = (ProgressBar)reaberta.FindName("Progresso");
            var listaVisivel = (FrameworkElement)reaberta.FindName("PainelLista");
            var leitura = (FrameworkElement)reaberta.FindName("Leitura");
            bool NaLista() => listaVisivel.Visibility == Visibility.Visible && leitura.Visibility == Visibility.Collapsed;
            bool Lendo(Chave chave) => listaVisivel.Visibility == Visibility.Collapsed && leitura.Visibility == Visibility.Visible &&
                abas.SelectedItem is TabViewItem { Tag: AbaEmail { Tipo: TipoAbaEmail.Mensagem } a } && a.Chave == chave &&
                navegacaoEmail.Selecionada == chave && !progresso.IsIndeterminate;
            var principal = navegacaoEmail.ContaId;
            // A restauração da aba e a medida das linhas virtuais terminam
            // depois da primeira página, antes de o usuário começar a rolar.
            var rolarLista = NosDe(painel).OfType<ScrollViewer>().First();
            for (int i = 0; i < 200 && (!reaberta.PaginacaoPreparada || rolarLista.ScrollableHeight <= 0); i++)
                await Task.Delay(50, ct);
            if (!reaberta.PaginacaoPreparada || rolarLista.ScrollableHeight <= 0)
                throw new InvalidOperationException("A Entrada não habilitou a paginação após a restauração.");
            var tamanhoInicial = painel.Items.Count;
            rolarLista.ChangeView(null, rolarLista.ScrollableHeight / 2, null, true);
            for (int i = 0; i < 100 && (rolarLista.VerticalOffset <= 0 ||
                rolarLista.VerticalOffset >= rolarLista.ScrollableHeight * .85); i++) await Task.Delay(30, ct);
            reaberta.RolarLista(true);
            await Task.Delay(250, ct);
            Medir($"Chegada ao fim · posição {rolarLista.VerticalOffset:0} de {rolarLista.ScrollableHeight:0} · {painel.Items.Count} linhas");
            for (int i = 0; i < 200 && (painel.Items.Count <= tamanhoInicial || progresso.IsIndeterminate); i++)
            {
                // A medida das linhas virtuais pode deslocar o fim após ScrollIntoView.
                // Complete o gesto sem acionar o botão nem solicitar páginas diretamente.
                if (i < 20 && i % 5 == 0 && painel.Items.Count == tamanhoInicial && !progresso.IsIndeterminate &&
                    rolarLista.ScrollableHeight > rolarLista.VerticalOffset + 1)
                    rolarLista.ChangeView(null, rolarLista.ScrollableHeight, null, true);
                await Task.Delay(50, ct);
            }
            int distintas = painel.Items.OfType<LinhaMensagemEmail>().Select(l => l.Mensagem.Chave).Distinct().Count();
            if (painel.Items.Count <= tamanhoInicial || progresso.IsIndeterminate || distintas != painel.Items.Count)
                throw new InvalidOperationException($"Falha ao paginar. Início={tamanhoInicial}, final={painel.Items.Count}, distintas={distintas}, " +
                    $"carregando={progresso.IsIndeterminate}, preparada={reaberta.PaginacaoPreparada}, posição={rolarLista.VerticalOffset}/{rolarLista.ScrollableHeight}.");
            Medir($"Rolagem até o fim sem clicar em Carregar mais · {tamanhoInicial} para {painel.Items.Count} linhas");
            rolarLista.ChangeView(null, 0, null, true);
            await Task.Delay(100, ct);
            var filtro = new FiltroRapido(ComAnexos: true);
            reaberta.AplicarFiltro(filtro);
            LinhaMensagemEmail Parecer(bool segunda) => painel.Items.OfType<LinhaMensagemEmail>().Single(l =>
                (l.Conta.Id != principal) == segunda && l.Mensagem.MessageId == "parecer@laboratorio.invalid");
            var secundario = Parecer(true).Mensagem;
            var contaSecundaria = Parecer(true).Conta.Endereco;
            await reaberta.AbrirAlvoAsync(secundario.Chave);
            if (ResumoPastaCorreio.Text != contaSecundaria || navegacaoEmail.ContaId != principal)
                throw new InvalidOperationException("O cabeçalho não identificou a conta da mensagem aberta na Entrada unificada.");
            if (!Lendo(secundario.Chave) || abas.SelectedItem is not TabViewItem abaSecundaria ||
                !reaberta.Habilitado(ComandosApp.CorreioExcluir))
                throw new InvalidOperationException("A mensagem aberta da segunda conta está sem ações.");
            // Mesmo uma seleção programática na lista oculta deve manter as ações
            // na mensagem da aba de leitura, sem mudar a conta ou o destino.
            painel.SelectedItem = Parecer(false);
            if (!Lendo(secundario.Chave) || !reaberta.Habilitado(ComandosApp.CorreioExcluir) ||
                !reaberta.Habilitado(ComandosApp.CorreioResponder) || !reaberta.Habilitado("correio.etiquetas"))
                throw new InvalidOperationException("A lista oculta tomou o destino de uma ação da leitura.");
            painel.SelectedItem = Parecer(true);
            bool visor = false;
            if (!secundario.Anexos.Any(a => a.Nome == "croqui.png") || !secundario.Anexos.Any(a => a.Nome == "parecer.pdf"))
                throw new InvalidOperationException("Faltam os dois anexos do parecer da segunda conta.");
            foreach (var arquivo in secundario.Anexos.Where(a => a.Nome is "croqui.png" or "parecer.pdf"))
            {
                await reaberta.AbrirAnexoAsync(secundario, arquivo);
                if (ResumoPastaCorreio.Text != contaSecundaria)
                    throw new InvalidOperationException("A prévia do anexo perdeu a conta da mensagem.");
                visor |= reaberta.Habilitado(ComandosApp.CorreioExcluir) || reaberta.Habilitado(ComandosApp.CorreioResponder) ||
                    reaberta.Habilitado("correio.etiquetas") || reaberta.Habilitado("correio.salvar");
                await reaberta.FecharAbaAtualAsync();
                if (!navegacaoEmail.ListaUnificada || navegacaoEmail.ContaId != principal || navegacaoEmail.Filtro != filtro ||
                    navegacaoEmail.Selecionada != secundario.Chave || painel.SelectedItem is not LinhaMensagemEmail l ||
                    l.Mensagem.Chave != secundario.Chave || !l.Unificada || !reaberta.Habilitado(ComandosApp.CorreioResponder))
                    throw new InvalidOperationException($"Voltar de {arquivo.Nome} mudou a origem da Entrada unificada.");
                Medir($"Voltar de {arquivo.Nome} preservou filtro, seleção e Entrada unificada");
            }
            if (visor) throw new InvalidOperationException("Ação disponível com uma prévia de anexo aberta.");
            await reaberta.VoltarAsync();
            if (!NaLista() || !navegacaoEmail.ListaUnificada || navegacaoEmail.Filtro != filtro ||
                !ReferenceEquals(painel.SelectedItem, Parecer(true)) || !Parecer(false).Unificada)
                throw new InvalidOperationException("A volta da conversa perdeu a origem ou a seleção da segunda conta.");
            Medir("Ações restritas à leitura ativa e bloqueadas nas duas prévias");

            var primeiraConta = Parecer(false).Mensagem.Chave;
            await reaberta.AbrirAlvoAsync(primeiraConta);
            if (!Lendo(primeiraConta) || ReferenceEquals(abas.SelectedItem, abaSecundaria) ||
                !abas.TabItems.Contains(abaSecundaria))
                throw new InvalidOperationException("A abertura do outro parecer substituiu a aba da segunda conta.");
            abas.SelectedItem = abaSecundaria;
            for (int i = 0; i < 200 && !Lendo(secundario.Chave); i++) await Task.Delay(50, ct);
            if (!Lendo(secundario.Chave) || !reaberta.Habilitado(ComandosApp.CorreioResponder))
                throw new InvalidOperationException("A aba de leitura não restaurou o parecer da segunda conta.");
            abas.SelectedItem = abas.TabItems[0];
            for (int i = 0; i < 200 && (!NaLista() || progresso.IsIndeterminate); i++) await Task.Delay(50, ct);
            if (!NaLista() || progresso.IsIndeterminate || navegacaoEmail.Filtro != filtro ||
                !ReferenceEquals(painel.SelectedItem, Parecer(true)))
                throw new InvalidOperationException("A aba da lista perdeu a seleção ou o filtro da Entrada unificada.");
            Medir("Dois pareceres em abas de leitura independentes e retorno à aba da lista com o mesmo filtro");

            var geral = (CheckBox)reaberta.FindName("MarcarLista");
            async Task MarcarLinhaAsync(Chave chave)
            {
                // Após restaurar a aba, o contêiner pode ainda exibir os dados da
                // linha anterior. Só acione a caixa ligada à mensagem solicitada.
                LinhaMensagemEmail? Atual() => painel.Items.OfType<LinhaMensagemEmail>().SingleOrDefault(l => l.Mensagem.Chave == chave);
                CheckBox? Caixa(LinhaMensagemEmail linha) =>
                    painel.ContainerFromItem(linha) is ListViewItem { ContentTemplateRoot: Grid raiz } item &&
                    ReferenceEquals(item.Content, linha) &&
                    raiz.FindName("SelecionarMensagem") is CheckBox { IsLoaded: true, Visibility: Visibility.Visible } caixa &&
                    ReferenceEquals(caixa.DataContext, linha) ? caixa : null;
                var inicial = Atual() ?? throw new InvalidOperationException("A mensagem saiu da lista antes da seleção.");
                bool marcada = inicial.SelecionadaEmLote;
                bool valor = !marcada;
                painel.ScrollIntoView(inicial);
                bool acionada = false;
                for (int i = 0; i < 100; i++)
                {
                    await Task.Delay(40, ct);
                    if (!NaLista()) throw new InvalidOperationException("A marca da linha abriu a leitura.");
                    if (progresso.IsIndeterminate || Atual() is not { } linha) continue;
                    if (Caixa(linha) is not { } caixa)
                    {
                        if (i % 10 == 9) painel.ScrollIntoView(linha);
                        continue;
                    }
                    if (!acionada)
                    {
                        if (caixa.IsChecked != marcada || linha.SelecionadaEmLote != marcada) continue;
                        ((IToggleProvider)new CheckBoxAutomationPeer(caixa)).Toggle();
                        acionada = true;
                    }
                    else if (caixa.IsChecked == valor && linha.SelecionadaEmLote == valor &&
                        painel.SelectedItems.Contains(linha) == valor) return;
                }
                throw new InvalidOperationException(acionada ? $"A marca da linha divergiu do lote. Esperado={valor}, modo={painel.SelectionMode}, total={painel.SelectedItems.Count}."
                    : "A caixa de seleção não recebeu os dados da mensagem na lista restaurada.");
            }
            var dupla = painel.Items.Cast<LinhaMensagemEmail>().GroupBy(l => l.Conta.Id)
                .First(g => g.Count() >= 2).Take(2).Select(l => l.Mensagem.Chave).ToArray();
            foreach (var linha in dupla) await MarcarLinhaAsync(linha);
            if (painel.SelectedItems.Count != 2 || geral.IsChecked != null ||
                !reaberta.Habilitado("correio.lida") || !reaberta.Habilitado("correio.etiquetas") ||
                !reaberta.Habilitado("correio.mover") || reaberta.Habilitado(ComandosApp.CorreioResponder))
                throw new InvalidOperationException("Os comandos da faixa não acompanharam o lote.");
            foreach (var linha in dupla) await MarcarLinhaAsync(linha);
            if (painel.SelectionMode != ListViewSelectionMode.Single || geral.IsChecked != false || painel.IsItemClickEnabled)
                throw new InvalidOperationException("Desmarcar o lote não restaurou a seleção simples sem leitura.");
            Medir("Seleção pelas caixas sem abrir a leitura, comandos em lote e retorno à seleção simples");

            var varios = (Button)reaberta.FindName("Varios");
            ((IInvokeProvider)new ButtonAutomationPeer(varios)).Invoke();
            for (int i = 0; i < 60 && painel.SelectionMode != ListViewSelectionMode.Multiple; i++) await Task.Delay(30, ct);
            if (painel.SelectionMode != ListViewSelectionMode.Multiple)
                throw new InvalidOperationException("A seleção múltipla não foi ativada.");
            painel.SelectedItems.Add(Parecer(false));
            painel.SelectedItems.Add(Parecer(true));
            await reaberta.AbrirAlvoAsync(secundario.Chave);
            if (!Lendo(secundario.Chave) || !reaberta.Habilitado(ComandosApp.CorreioResponder) ||
                !reaberta.Habilitado("correio.etiquetas"))
                throw new InvalidOperationException("O lote oculto interferiu nos comandos da mensagem.");
            await reaberta.FecharAbaAtualAsync();
            if (!NaLista() || abas.TabItems.Contains(abaSecundaria) || painel.SelectedItems.Count != 2 ||
                reaberta.Habilitado(ComandosApp.CorreioResponder) || reaberta.Habilitado("correio.etiquetas"))
                throw new InvalidOperationException("Fechar a aba perdeu o lote ou misturou ações de duas contas.");
            Medir("Lote de duas contas mantido apenas na lista ao abrir e fechar a leitura");

            var localizar = Parecer(false).Mensagem;
            var prioridades = (SelectorBar)reaberta.FindName("Prioridades");
            prioridades.SelectedItem = prioridades.Items[2];
            await reaberta.LocalizarNaPastaAsync(Task.FromResult(localizar));
            if (prioridades.SelectedItem != prioridades.Items[0] || painel.SelectionMode != ListViewSelectionMode.Single ||
                painel.SelectedItem is not LinhaMensagemEmail encontrada || encontrada.Mensagem.Chave != localizar.Chave)
                throw new InvalidOperationException("Localizar na pasta deixou o destino oculto ou perdeu a seleção ao encerrar o lote.");
            Medir("Localizar na pasta mostrou o parecer mesmo com a categoria Outros e a seleção múltipla ativas.");

            const string termo = "processo:3210/2026";
            var conferencia = new TaskCompletionSource<Resumo>(TaskCreationOptions.RunContinuationsAsynchronously);
            var localizacaoAntiga = reaberta.LocalizarNaPastaAsync(conferencia.Task);
            navegacaoEmail.Alcance = AlcancePesquisa.Conta;
            await reaberta.PesquisarAsync(termo);
            conferencia.SetResult(secundario);
            await localizacaoAntiga;
            if (navegacaoEmail.ContaId != principal || abas.SelectedItem is not TabViewItem { Tag: AbaEmail { Tipo: TipoAbaEmail.Pesquisa } })
                throw new InvalidOperationException("Uma localização antiga substituiu a pesquisa mais recente.");
            Medir("Pesquisa da conta");
            var destaConta = Parecer(false);
            if (destaConta.Unificada || !destaConta.PorMensagem ||
                painel.Items.OfType<LinhaMensagemEmail>().Any(l => l.Conta.Id != principal))
                throw new InvalidOperationException("A primeira pesquisa deveria consultar apenas a conta ativa.");
            await reaberta.AbrirAlvoAsync(destaConta.Mensagem.Chave);
            await reaberta.AbrirAnexoAsync(destaConta.Mensagem, destaConta.Mensagem.Anexos.Single(a => a.Nome == "croqui.png"));
            if (abas.SelectedItem is not TabViewItem { Tag: AbaEmail { Tipo: TipoAbaEmail.Anexo } } imagem)
                throw new InvalidOperationException("A imagem do resultado não abriu em aba.");
            navegacaoEmail.Alcance = AlcancePesquisa.Todas;
            await reaberta.PesquisarAsync(termo);
            if (ResumoPastaCorreio.Text != "Todas as contas ativas" || !Parecer(true).Unificada || !Parecer(false).Unificada ||
                abas.TabItems.OfType<TabViewItem>().Count(t => t.Tag is AbaEmail { Tipo: TipoAbaEmail.Pesquisa, Termo: termo }) != 2)
                throw new InvalidOperationException("Consultas de alcance diferente devem ter abas independentes.");
            Medir("Pesquisa nas duas contas e retorno ao anexo");
            abas.SelectedItem = imagem;
            var paineis = (Grid)reaberta.FindName("Paineis");
            for (int i = 0; i < 200 && (paineis.Visibility == Visibility.Visible || progresso.IsIndeterminate); i++)
                await Task.Delay(50, ct);
            if (paineis.Visibility == Visibility.Visible || progresso.IsIndeterminate)
                throw new InvalidOperationException("A aba do anexo não voltou a exibir a imagem.");
            await reaberta.VoltarAsync();
            if (navegacaoEmail.Selecionada != destaConta.Mensagem.Chave || !reaberta.Habilitado(ComandosApp.CorreioResponder))
                throw new InvalidOperationException("Perdeu a mensagem original ao voltar da aba do anexo.");
            await reaberta.VoltarAsync();
            if (!NaLista() || navegacaoEmail.Alcance != AlcancePesquisa.Conta || reaberta.ResumoTopo != destaConta.Conta.Endereco ||
                abas.SelectedItem is not TabViewItem { Tag: AbaEmail { Tipo: TipoAbaEmail.Pesquisa, Alcance: AlcancePesquisa.Conta } } ||
                painel.Items.OfType<LinhaMensagemEmail>().Any(l => l.Conta.Id != principal || l.Unificada) ||
                painel.SelectedItem is not LinhaMensagemEmail marcada || marcada.Mensagem.Chave != destaConta.Mensagem.Chave)
                throw new InvalidOperationException("Voltar pela conversa misturou os resultados de duas pesquisas iguais em contas distintas.");
            Medir("Duas pesquisas iguais · o retorno pela imagem e pela mensagem restaurou o alcance, a seleção e a conta originais");
            // Deixe aberturas anteriores em voo e termine em outro módulo. Nenhuma
            // continuação pode recriar a página por cima do destino mais recente.
            var preservadas = navegacaoEmail.Abas.ToArray();
            var aberturas = new List<Task>();
            for (int i = 0; i < 6; i++)
            {
                await MudarModuloAsync(Modulo.Relatorios);
                await MudarModuloAsync(Modulo.Correio);
                aberturas.Add(aberturaEmail ?? throw new InvalidOperationException("Abertura rápida ausente."));
                Medir($"Troca imediata {i + 1}");
            }
            await MudarModuloAsync(Modulo.Relatorios);
            await Task.WhenAll(aberturas).WaitAsync(TimeSpan.FromSeconds(30), ct);
            if (moduloAtual != Modulo.Relatorios || paginaEmail != null || AreaDeLeituraCorreio.Children.Count != 0)
                throw new InvalidOperationException("Uma abertura antiga restaurou o correio sobre Relatórios.");
            await MudarModuloAsync(Modulo.Correio);
            Medir("Solicitada restauração após as trocas");
            var final = await AguardarPaginaAsync();
            if (AreaDeLeituraCorreio.Children.Count != 1 || !ReferenceEquals(AreaDeLeituraCorreio.Children[0], final) ||
                !navegacaoEmail.ListaUnificada || !preservadas.SequenceEqual(navegacaoEmail.Abas) ||
                final.FindName("Lista") is not ListView { Items.Count: > 0 })
                throw new InvalidOperationException("O retorno rápido perdeu as abas ou duplicou a página.");
            Medir("Seis aberturas interrompidas · uma página na Entrada, abas preservadas");

        }
        finally
        {
            await central.AlterarAsync(p => p with { Unificada = anterior }, ct);
        }
    }

    // Teste optativo com a UI real. Não há destino externo, nem conta de usuário.
    async Task ConferirInteracoesCorreioAsync(bool reinicio = false)
    {
        var lab = LaboratorioEmail.CarregarSeAutoteste() ?? throw new InvalidOperationException("Laboratório ausente.");
        var raiz = Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente)!;
        var pasta = Directory.CreateDirectory(Path.Combine(raiz, "interacoes")).FullName;
        var ct = vidaCorreio.Token;
        await MudarModuloAsync(Modulo.Correio);
        var pagina = await AguardarPaginaAsync();
        var central = await CentralAsync();
        var conta = central.Sessao("ana");
        await using var prova = lab.Criar(conta.Conta);
        var dados = await prova.PaginaAsync("INBOX", null, 75, ct);
        var original = dados.Itens.Single(m => m.MessageId == "parecer@laboratorio.invalid");
        var alvo = dados.Itens.Single(m => m.MessageId == "homonimo@laboratorio.invalid");
        var lista = (ListView)pagina.FindName("Lista");
        IEnumerable<LinhaMensagemEmail> Linhas() => lista.Items.OfType<LinhaMensagemEmail>();
        IEnumerable<DependencyObject> Popups() => VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot)
            .Where(p => p.Child != null).SelectMany(p => NosDe(p.Child).Prepend(p.Child));
        async Task Aguardar(Func<bool> pronto, string falha)
        {
            for (int i = 0; i < 150; i++)
            {
                if (pronto()) return;
                await Task.Delay(60, ct);
            }
            throw new InvalidOperationException(falha);
        }
        async Task Foto(FrameworkElement alvoFoto, string nome)
        {
            // Os menus já foram medidos por AguardarMenu. Um atraso extra pode
            // deixar o apresentador sem a âncora se a lista for reconstruída.
            if (alvoFoto is not MenuFlyoutPresenter) await Task.Delay(310, ct);
            alvoFoto.UpdateLayout();
            await CapturaXaml.CapturarXamlAsync(alvoFoto, Path.Combine(pasta, nome + ".png"));
        }
        async Task<MenuFlyoutPresenter> AguardarMenu(Func<MenuFlyoutItem, bool> contem, string falha)
        {
            MenuFlyoutPresenter? painel = null;
            await Aguardar(() =>
            {
                painel = Popups().OfType<MenuFlyoutPresenter>().FirstOrDefault(m => m.IsLoaded &&
                    m.ActualWidth > 0 && m.ActualHeight > 0 && NosDe(m).OfType<MenuFlyoutItem>().Any(contem));
                return painel != null;
            }, falha);
            return painel!;
        }
        static void Aplicar(ContentDialog d)
        {
            var primario = NosDe(d).OfType<Button>().FirstOrDefault(b => b.Name == "PrimaryButton") ??
                NosDe(d).OfType<Button>().First(b => b.Content?.ToString() == d.PrimaryButtonText);
            if (!primario.IsEnabled) throw new InvalidOperationException("A confirmação não está disponível.");
            ((IInvokeProvider)new ButtonAutomationPeer(primario)).Invoke();
        }

        bool MostraFiltro() => NosDe(pagina).OfType<Button>().Any(b =>
            AutomationProperties.GetAutomationId(b) == "EmailAnalistaAtual" &&
            AutomationProperties.GetName(b).Contains(lab.Contas[0]) && AutomationProperties.GetName(b).Contains("Equipe A"));
        if (reinicio)
        {
            if (central.Opcoes.AnalistasDosProcessos is not [{ ContaId: "ana", Chave: "equipeA" }])
                throw new InvalidOperationException("O analista selecionado não foi restaurado.");
            await pagina.AbrirVistaAsync(central.Opcoes.Vistas.Single(v => v.PorAnalista));
            await Aguardar(MostraFiltro, "O filtro não apareceu após reiniciar.");
            if (!Linhas().Any(l => l.Mensagem.Chave == alvo.Chave) || Linhas().Any(l => !l.MeusProcessos ||
                l.Mensagem.Chave.ContaId != "ana" || !l.Alvo.Marcas.Any(m => m.Etiqueta.Chave == "equipeA")))
                throw new InvalidOperationException("O filtro não foi aplicado após reiniciar.");
            await pagina.PesquisarAsync("processo:*");
            if (MostraFiltro() || !Linhas().Any(l => l.Mensagem.Chave.ContaId == "bia"))
                throw new InvalidOperationException("A busca livre manteve o filtro do analista.");
            await File.WriteAllTextAsync(Path.Combine(pasta, "reinicio.txt"),
                "Analista, conta e chave conferidos após reinício. Pesquisa livre continua independente.", ct);
            return;
        }
        // O mesmo menu recebe Shift+F10 e o clique secundário. Confira a ocorrência
        // com foco, a precedência da pasta especial e a marca efetiva do servidor.
        await ConferirMenuPastasAsync();
        await ConferirResponsaveisAsync();
        await ConferirEdicaoAsync("Drafts", false, EdicaoMensagemEmail.Rascunho);
        await ConferirEdicaoAsync("Templates", true, EdicaoMensagemEmail.Modelo);
        await ConferirMovimentoEmLoteAsync();
        await pagina.ExecutarAsync(ComandosApp.CorreioEmail);

        static void Invocar(MenuFlyoutItem item) => ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(item)).Invoke();

        async Task ConferirMenuPastasAsync()
        {
            var pastas = (ListView)pagina.FindName("Pastas");
            if (!pagina.Ligado("correio.pastas")) await pagina.ExecutarAsync("correio.pastas");
            // Rascunhos já existe na lista provisória. As respostas de LIST e
            // do catálogo podem trocar a origem e reciclar a célula do menu.
            object? origem = null;
            int estavel = 0;
            await Aguardar(() =>
            {
                if (!ReferenceEquals(origem, pastas.ItemsSource))
                {
                    origem = pastas.ItemsSource;
                    estavel = 0;
                }
                return central.NaoLidas.HasValue && pastas.Items.OfType<LinhaPastaEmail>().Any(l =>
                    l.ContaId == "ana" && l.Pasta?.Funcao == FuncaoPasta.Rascunhos) && ++estavel >= 6;
            }, "A lista de pastas com Rascunhos não estabilizou.");
            var item = pastas.Items.OfType<LinhaPastaEmail>().Last(l =>
                l.ContaId == "ana" && l.Pasta?.Funcao == FuncaoPasta.Rascunhos);
            pastas.ScrollIntoView(item);
            pastas.UpdateLayout();
            if (pastas.ContainerFromItem(item) is not ListViewItem celulaPasta || !pagina.AbrirMenuDoFoco(celulaPasta))
                throw new InvalidOperationException("Não abriu o menu da pasta pelo foco.");
            var contexto = await AguardarMenu(m => m.Text == "Atualizar pastas", "Falta o menu de pastas.");
            var opcoes = NosDe(contexto).OfType<MenuFlyoutItem>().ToArray();
            if (!opcoes.Any(m => m.Text == "Fixar nos favoritos" && m.IsEnabled) ||
                !opcoes.Any(m => m.Text == "Excluir pasta vazia" && !m.IsEnabled) || !Movimento.GetMenu(contexto))
                throw new InvalidOperationException("O menu de teclado não respeitou a pasta especial ou a animação.");
            await Foto(contexto, "menu-pastas");
            Invocar(opcoes.Single(m => m.Text == "Atualizar pastas"));
            await Aguardar(() => !Popups().OfType<MenuFlyoutPresenter>().Any() &&
                pagina.Habilitado("correio.filtros"), "Atualizar pastas não foi concluído.");
        }

        async Task ConferirResponsaveisAsync()
        {
            // As vinte etiquetas do submenu pertencem à conta de ensaio. Conferir a
            // publicação em outra sessão e a restauração das mesmas chaves no reinício.
            var novos = LaboratorioEmail.EquipeDeApoio();
            await central.AlterarAsync(p => p with { Etiquetas = [.. p.Etiquetas, .. novos] }, ct);
            await central.SincronizarCatalogoAsync("ana", ct, []);
            var remoto = await CatalogoCompartilhado.SincronizarAsync(new Preferencias(), "ana", (ICatalogoRemoto)prova, ct);
            if (remoto.Etiquetas.Length != 23 || novos.Any(e => !remoto.Etiquetas.Any(r =>
                r.Chave == e.Chave && r.Nome == e.Nome && r.Cor == e.Cor && r.Tipo == e.Tipo && r.ContaId == "ana")))
                throw new InvalidOperationException("O segundo computador não recebeu a equipe completa.");
            try
            {
                var inicial = new FiltroRapido(ComAnexos: true);
                pagina.AplicarFiltro(inicial);
                async Task SubmenuAsync()
                {
                    await pagina.ExecutarAsync("correio.filtros");
                    await Aguardar(() => Popups().OfType<MenuFlyoutSubItem>().Any(m => m.Text == "Responsável"), "Submenu de responsáveis ausente.");
                    var responsavel = Popups().OfType<MenuFlyoutSubItem>().First(m => m.Text == "Responsável");
                    var peer = FrameworkElementAutomationPeer.CreatePeerForElement(responsavel);
                    if (peer?.GetPattern(PatternInterface.ExpandCollapse) is not IExpandCollapseProvider abrir)
                        throw new InvalidOperationException("O submenu de responsáveis não oferece expansão por acessibilidade.");
                    abrir.Expand();
                    await Aguardar(() => Popups().OfType<MenuFlyoutItem>().Any(m => m.Text == "Pesquisar responsável…"),
                        "Falta o comando para localizar um responsável fora das primeiras opções.");
                }
                await SubmenuAsync();
                Invocar(Popups().OfType<MenuFlyoutItem>().First(m => m.Text == "Pesquisar responsável…"));
                var escolher = await EsperarDialogoAsync() ?? throw new InvalidOperationException("A lista de responsáveis não abriu.");
                await Aguardar(() => NosDe(escolher).OfType<ListView>().Any(), "Não houve lista de responsáveis.");
                var nomes = NosDe(escolher).OfType<ListView>().Single();
                var busca = NosDe(escolher).OfType<TextBox>().Single();
                busca.Text = "Equipe de apoio";
                await Aguardar(() => nomes.Items.Count == 20, "Faltam opções homônimas.");
                if (escolher.IsPrimaryButtonEnabled || nomes.Items.Select(t => t.ToString()).Distinct().Count() != 20)
                    throw new InvalidOperationException("Homônimos sem chave ou confirmação habilitada sem seleção.");
                busca.Text = "pessoa20";
                await Aguardar(() => nomes.Items.Count == 1, "O último responsável não é localizável pela chave.");
                nomes.SelectedIndex = 0;
                await Foto(escolher, "filtro-responsavel");
                Aplicar(escolher);
                await Aguardar(() => navegacaoEmail.Filtro == inicial with { Responsavel = "pessoa20" },
                    "O responsável escolhido substituiu o filtro de anexos.");
                await Aguardar(() => !Popups().OfType<ContentDialog>().Any(), "A lista de responsáveis ficou aberta.");
                await SubmenuAsync();
                var outras = Popups().OfType<ToggleMenuFlyoutItem>().ToArray();
                if (!outras.Any(m => m.Text.Contains("pessoa20") && m.IsChecked))
                    throw new InvalidOperationException("Falta o responsável atual no submenu.");
                var todas = outras.Single(m => m.Text == "Todas");
                var padrao = FrameworkElementAutomationPeer.CreatePeerForElement(todas);
                if (padrao?.GetPattern(PatternInterface.Invoke) is IInvokeProvider limpar) limpar.Invoke();
                else if (padrao?.GetPattern(PatternInterface.Toggle) is IToggleProvider alternar) alternar.Toggle();
                else throw new InvalidOperationException("Falta a opção acessível de limpar o responsável.");
                await Aguardar(() => navegacaoEmail.Filtro == inicial, "Todas não conservou o filtro de anexos.");
            }
            finally
            {
                pagina.AplicarFiltro(new());
            }
        }

        async Task ConferirEdicaoAsync(string nome, bool flag, EdicaoMensagemEmail edicao)
        {
            using var mime = new MimeKit.MimeMessage
            {
                MessageId = $"ensaio-{nome}@laboratorio.invalid",
                Subject = "Conferência de edição · " + edicao.Rotulo, Date = DateTimeOffset.Now,
                Body = new MimeKit.TextPart("plain") { Text = "Versão para revisão da equipe de ensaio." }
            };
            mime.From.Add(MimeKit.MailboxAddress.Parse(lab.Contas[0]));
            mime.To.Add(MimeKit.MailboxAddress.Parse(lab.Contas[1]));
            var chave = await prova.AnexarAsync(nome, mime, flag, ct) ?? throw new InvalidOperationException("O laboratório não confirmou a ocorrência.");
            await pagina.AbrirPastaAsync("ana", nome, reiniciar: true);
            var registro = Linhas().Single(l => l.Mensagem.Chave == chave);
            lista.UpdateLayout();
            if (registro.Edicao != edicao || registro.Mensagem.Rascunho != flag ||
                !registro.Acessivel.Contains(edicao.Rotulo) || lista.ContainerFromItem(registro) is not ListViewItem item ||
                !pagina.AbrirMenuDoFoco(item)) throw new InvalidOperationException("Indicador de edição incorreto em " + nome);
            await Aguardar(() => Popups().OfType<MenuFlyoutItem>().Any(m => m.Text == edicao.Menu),
                "Menu sem a ação " + edicao.Menu);
            Invocar(Popups().OfType<MenuFlyoutItem>().First(m => m.Text == "Abrir conversa"));
            await Aguardar(() => NosDe(pagina).OfType<Button>().Any(b =>
                AutomationProperties.GetAutomationId(b) == "EmailRespostaRapida" && AutomationProperties.GetName(b) == edicao.Rodape),
                "Rodapé sem a ação " + edicao.Rodape);
            await Foto(Raiz, "edicao-" + nome);
            if (!(await prova.ResumoAsync(chave, ct)).Rascunho.Equals(flag))
                throw new InvalidOperationException("A visualização regravou a marca de rascunho.");
            await pagina.FecharAbaAtualAsync();
        }

        async Task ConferirMovimentoEmLoteAsync()
        {
            // Duas pastas inicialmente vazias do laboratório. A segunda sessão confere
            // os IDs após mover e desfazer, pois os UIDs mudam a cada transferência.
            const string origem = "Junk", destino = "Archives";
            string[] ids = ["lote-1@laboratorio.invalid", "lote-2@laboratorio.invalid", "lote-3@laboratorio.invalid"];
            foreach (var id in ids)
            {
                using var mime = new MimeKit.MimeMessage
                {
                    MessageId = id, Subject = "Ensaio " + id.Split('@')[0], Date = DateTimeOffset.Now,
                    Body = new MimeKit.TextPart("plain") { Text = "Movimentação em lote." }
                };
                mime.From.Add(MimeKit.MailboxAddress.Parse(lab.Contas[1]));
                mime.To.Add(MimeKit.MailboxAddress.Parse(lab.Contas[0]));
                if (await prova.AnexarAsync(origem, mime, false, ct) == null)
                    throw new InvalidOperationException("O laboratório não confirmou a mensagem do lote.");
            }
            async Task ConferirPastaAsync(string nome, params string[] esperadas)
            {
                var atuais = await prova.PaginaAsync(nome, null, 10, ct);
                if (atuais.HaMais || !atuais.Itens.Select(r => r.MessageId).Order().SequenceEqual(esperadas.Order()))
                    throw new InvalidOperationException($"O servidor não confirmou as {esperadas.Length} mensagens em {nome}.");
            }
            async Task<ContentDialog> ConferirDestinoAsync(string esperado)
            {
                var d = await EsperarDialogoAsync() ?? throw new InvalidOperationException("O destino da operação não abriu.");
                await Aguardar(() => NosDe(d).OfType<ComboBox>().Any() &&
                    NosDe(d).OfType<TextBlock>().Any(t => t.Text.Contains(esperado)),
                    $"A escolha do destino não indicou o alvo correto ({esperado}).");
                return d;
            }
            async Task<ContentDialog> PeloMenuAsync(string id, string esperado, bool copiar = false)
            {
                var registro = Linhas().Single(l => l.Mensagem.MessageId == id);
                lista.ScrollIntoView(registro);
                lista.UpdateLayout();
                if (lista.ContainerFromItem(registro) is not ListViewItem item || !pagina.AbrirMenuDoFoco(item))
                    throw new InvalidOperationException("O menu da linha não abriu com a seleção múltipla.");
                await Aguardar(() => Popups().OfType<MenuFlyoutSubItem>().Any(m => m.Text == "Mover ou copiar"),
                    "Falta o submenu de movimentação.");
                var submenu = Popups().OfType<MenuFlyoutSubItem>().First(m => m.Text == "Mover ou copiar");
                Baloes.ConferirSubmenu(submenu);
                if (FrameworkElementAutomationPeer.CreatePeerForElement(submenu)?.GetPattern(PatternInterface.ExpandCollapse)
                    is not IExpandCollapseProvider expandir)
                    throw new InvalidOperationException("O submenu de movimentação não permite expansão por acessibilidade.");
                expandir.Expand();
                string comando = copiar ? "EmailMenuCopiar" : "EmailMenuMover";
                bool Acao(MenuFlyoutItem m) => AutomationProperties.GetAutomationId(m) == comando && m.IsEnabled;
                var painel = await AguardarMenu(Acao, "Não foi possível acionar " + comando);
                Invocar(NosDe(painel).OfType<MenuFlyoutItem>().Single(Acao));
                return await ConferirDestinoAsync(esperado);
            }
            async Task CancelarAsync(ContentDialog d)
            {
                d.Hide();
                await Aguardar(() => !Popups().OfType<ContentDialog>().Any(), "A escolha do destino ficou aberta.");
            }

            await pagina.AbrirPastaAsync("ana", origem, reiniciar: true);
            var geral = (CheckBox)pagina.FindName("MarcarLista");
            ((IToggleProvider)new CheckBoxAutomationPeer(geral)).Toggle();
            await Aguardar(() => geral.IsChecked == true && lista.SelectedItems.Count == 3 &&
                Linhas().All(l => l.SelecionadaEmLote) && pagina.Habilitado("correio.mover"),
                "A caixa do cabeçalho não selecionou as três mensagens.");
            var faixa = pagina.ExecutarAsync("correio.mover");
            await CancelarAsync(await ConferirDestinoAsync("3 mensagens selecionadas"));
            await faixa;
            var todas = await PeloMenuAsync(ids[0], "3 mensagens selecionadas");
            await Foto(todas, "mover-todas");
            await CancelarAsync(todas);
            await CancelarAsync(await PeloMenuAsync(ids[1], "3 mensagens selecionadas", copiar: true));

            // O menu de uma linha fora do lote atua só nela e não muda as duas seleções.
            var fora = Linhas().Single(l => l.Mensagem.MessageId == ids[2]);
            lista.SelectedItems.Remove(fora);
            await CancelarAsync(await PeloMenuAsync(ids[2], fora.Assunto));
            if (geral.IsChecked != null || lista.SelectedItems.Count != 2 || Linhas().Any(l =>
                l.SelecionadaEmLote != (l.Mensagem.MessageId != ids[2])))
                throw new InvalidOperationException("O menu de uma linha desmarcada mudou o lote.");
            var mover = await PeloMenuAsync(ids[0], "2 mensagens selecionadas");
            var escolha = NosDe(mover).OfType<ComboBox>().Single();
            escolha.SelectedItem = destino;
            if (!Equals(escolha.SelectedItem, destino)) throw new InvalidOperationException("Destino de ensaio indisponível.");
            await Foto(mover, "mover-lote");
            Aplicar(mover);
            await Aguardar(() => Linhas().ToArray() is [var restante] && restante.Mensagem.MessageId == ids[2] &&
                pagina.Habilitado("correio.desfazer"), "Mover não deixou só a mensagem desmarcada.");
            await ConferirPastaAsync(origem, ids[2]);
            await ConferirPastaAsync(destino, ids[0], ids[1]);
            await pagina.ExecutarAsync("correio.desfazer");
            await ConferirPastaAsync(origem, ids);
            await ConferirPastaAsync(destino);
            if (Linhas().Count() != 3) throw new InvalidOperationException("Desfazer não restaurou as três linhas.");
        }

        await prova.AlterarAsync(alvo.Chave, new(Remover: ["equipeA", "equipeB"]), ct);
        await prova.AlterarAsync(original.Chave, new(Adicionar: ["equipeB"], Remover: ["equipeA"]), ct);
        await pagina.ExecutarAsync(ComandosApp.CorreioAtualizar);
        await Aguardar(() => Linhas().Any(l => l.Mensagem.Chave == alvo.Chave), "O homônimo não apareceu na lista.");
        lista.SelectedItem = Linhas().First(l => l.Mensagem.Chave != alvo.Chave);
        var linha = Linhas().Single(l => l.Mensagem.Chave == alvo.Chave);
        lista.ScrollIntoView(linha);
        lista.UpdateLayout();
        var celula = (ListViewItem)lista.ContainerFromItem(linha);
        if (celula.ContentTemplateRoot is not Grid raizLinha ||
            raizLinha.FindName("AutorNaLista") is not TextBlock autor ||
            autor.FontWeight.Weight != linha.Peso.Weight || autor.FontSize != Tipografia.Subtitulo ||
            raizLinha.FindName("ProtocoloNaLista") is not Grid { Children.Count: 1 } selo ||
            selo.Children[0] is not Button abrirPasta || AutomationProperties.GetName(abrirPasta) != "Abrir processo 3210/2026" ||
            abrirPasta.Content is not Border { Child: TextBlock numero } ||
            numero.Inlines.First().FontSize != Tipografia.Corpo || numero.Inlines.Last().FontSize != Tipografia.Legenda ||
            numero.Inlines.First().FontSize >= autor.FontSize ||
            abrirPasta.ActualHeight <= 0 || Grid.GetColumn(selo) != 1 ||
            abrirPasta.TransformToVisual(autor).TransformPoint(default).X < autor.ActualWidth - 1)
            throw new InvalidOperationException("Confira o peso do contato conforme a leitura e a coluna Processo ao lado dele na Entrada.");
        pagina.MenuMensagem(celula, linha.Alvo, grupo: linha.Conversa);
        var menu = await AguardarMenu(m => AutomationProperties.GetAutomationId(m) == "EmailMenuEtiquetas",
            "Etiqueta ausente no menu do resultado.");
        var itens = NosDe(menu).OfType<MenuFlyoutItem>().ToArray();
        if (itens.Length == 0 || AutomationProperties.GetAutomationId(itens[0]) != "EmailMenuEtiquetas")
            throw new InvalidOperationException("Etiquetas não é a primeira ação do menu de contexto.");
        if (!Movimento.GetMenu(menu) || (Movimento.TransparenciaPermitida &&
            menu.Background is not DesfoqueDoFundo { AmostraDaJanelaAtiva: true }))
            throw new InvalidOperationException("O menu não recebeu o estilo compartilhado do Editor.");
        await Foto(menu, "menu-mensagem");
        ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(itens[0])).Invoke();
        var dialogo = await EsperarDialogoAsync() ?? throw new InvalidOperationException("O seletor não abriu pelo menu.");
        await Aguardar(() => NosDe(dialogo).OfType<CheckBox>().Any(c => Rotulo(c).Contains("Equipe A")), "Opção não realizada.");
        var caixa = NosDe(dialogo).OfType<CheckBox>().First(c => Rotulo(c).Contains("Equipe A"));
        ((IToggleProvider)new CheckBoxAutomationPeer(caixa)).Toggle();
        if (caixa.IsChecked != true) throw new InvalidOperationException("A responsável não foi selecionada.");
        await Foto(dialogo, "etiquetas");
        Aplicar(dialogo);
        await Aguardar(() => Linhas().Any(l => l.Mensagem.Chave == alvo.Chave &&
            l.Alvo.Marcas.Any(m => !m.Herdada && m.Etiqueta.Chave == "equipeA")), "A etiqueta não apareceu no resultado clicado.");
        if (!(await prova.ResumoAsync(alvo.Chave, ct)).Etiquetas.Contains("equipeA") ||
            (await prova.ResumoAsync(original.Chave, ct)).Etiquetas.Contains("equipeA"))
            throw new InvalidOperationException("A alteração não atingiu exclusivamente o item do menu.");

        await central.AlterarAsync(p => p with { AnalistasDosProcessos = [] }, ct);
        var acompanhar = central.Opcoes.Vistas.Single(v => v.Consulta == "estado:prazo");
        await pagina.AbrirVistaAsync(acompanhar);
        if (pagina.FindName("AnalistaDoPrazo") is not Button { Visibility: Visibility.Visible } escolherAnalista)
            throw new InvalidOperationException("Falta o acesso ao seletor de analista em Acompanhar.");
        await Foto(Raiz, "acompanhar-configurar");
        ((IInvokeProvider)new ButtonAutomationPeer(escolherAnalista)).Invoke();
        var tela = await EsperarDialogoAsync() ?? throw new InvalidOperationException("A escolha do analista não abriu.");
        await Aguardar(() => NosDe(tela).OfType<ListView>().Any(), "Lista de analistas ausente.");
        var opcoes = NosDe(tela).OfType<ListView>().Single(l => AutomationProperties.GetAutomationId(l) == "EmailAnalistaEtiquetas");
        var campo = NosDe(tela).OfType<TextBox>().Single(t => AutomationProperties.GetAutomationId(t) == "EmailAnalistaBusca");
        campo.Text = "Equipe A";
        var opcoesA = opcoes.Items.Where(t => t.ToString()!.Contains("Equipe A")).ToArray();
        if (opcoesA.Length != 2) throw new InvalidOperationException("A opção homônima precisa aparecer para as duas contas.");
        opcoes.SelectedItems.Add(opcoesA.Single(t => t.ToString()!.Contains(lab.Contas[0])));
        campo.Text = "";
        await Foto(tela, "escolher-analista");
        Aplicar(tela);
        await Aguardar(() => escolherAnalista.Visibility == Visibility.Collapsed &&
            ((TextBlock)pagina.FindName("ListaVazia")).Text.Contains("5 dias úteis"),
            "Acompanhar não indicou a ativação do lembrete após selecionar o analista.");
        if (central.Opcoes.AnalistasDosProcessos is not [{ ContaId: "ana", Chave: "equipeA" }])
            throw new InvalidOperationException("O filtro de conta e chave não foi conservado.");
        await pagina.AbrirVistaAsync(central.Opcoes.Vistas.Single(v => v.PorAnalista));
        await Foto(Raiz, "meus-processos");
        if (!MostraFiltro()) throw new InvalidOperationException("O filtro ativo de Meus processos não está visível.");
        if (!Linhas().Any(l => l.Mensagem.Chave == alvo.Chave) ||
            Linhas().Any(l => l.Mensagem.Chave == original.Chave || l.Mensagem.Chave.ContaId != "ana" ||
                !l.Alvo.Marcas.Any(m => m.Etiqueta.Chave == "equipeA")) ||
            !NosDe(lista).Any(c => AutomationProperties.GetAutomationId(c) == "EmailProcessoLista"))
            throw new InvalidOperationException("Confira o filtro de Meus processos e o selo verde na lista.");
        await pagina.AbrirAlvoAsync(alvo.Chave);
        await Foto(Raiz, "conversa-processo");
        await pagina.VoltarAsync();
        if (!Linhas().Any(l => l.MeusProcessos && l.Mensagem.Chave == alvo.Chave))
            throw new InvalidOperationException("A navegação não restaurou o filtro.");
        await pagina.PesquisarAsync("processo:*");
        if (!Linhas().Any(l => l.Mensagem.Chave.ContaId == "bia") || Linhas().Any(l => l.MeusProcessos))
            throw new InvalidOperationException("A pesquisa livre foi contaminada pelo filtro do analista.");
        await pagina.AbrirAlvoAsync(alvo.Chave);
        await pagina.FecharAbaAtualAsync();
        if (MostraFiltro() || !Linhas().Any(l => l.Mensagem.Chave.ContaId == "bia"))
            throw new InvalidOperationException("A mensagem reaberta não voltou à pesquisa mais recente.");

        var espera = central.Opcoes.Vistas.Single(v => v.Consulta == "estado:aguardando");
        async Task ConferirVaziaAsync(VistaSalva vista, string acao)
        {
            await pagina.AbrirVistaAsync(vista);
            var aviso = (TextBlock)pagina.FindName("ListaVazia");
            if (Linhas().Any() || !(central.ConferindoHistorico && aviso.Text.Contains("Conferindo envios")) &&
                (!aviso.Text.Contains("botão direito") || !aviso.Text.Contains(acao)))
                throw new InvalidOperationException($"Falta a orientação para marcar uma conversa em {vista.Nome}.");
            if (!aviso.Text.Contains("Meus processos") || !aviso.Text.Contains("5 dias úteis"))
                throw new InvalidOperationException($"Falta a orientação do acompanhamento automático em {vista.Nome}.");
        }
        await ConferirVaziaAsync(espera, "Conversa neste computador → Aguardando resposta");
        await ConferirVaziaAsync(acompanhar, "Acompanhar com prazo");
        if (pagina.FindName("EntradaDoPrazo") is not Button { Visibility: Visibility.Visible } abrirEntrada)
            throw new InvalidOperationException("Falta o acesso à Entrada na vista Acompanhar vazia.");
        await Foto(Raiz, "acompanhar-vazio");
        ((IInvokeProvider)new ButtonAutomationPeer(abrirEntrada)).Invoke();
        await Aguardar(() => abrirEntrada.Visibility == Visibility.Collapsed && pagina.PaginacaoPreparada &&
            Linhas().Any(l => l.Mensagem.Chave == alvo.Chave), "A vista Acompanhar não levou à Entrada.");

        // A seleção e o clique secundário apontam para assuntos iguais, mas conversas diferentes.
        lista.SelectedItem = Linhas().Single(l => l.Mensagem.Chave == original.Chave);
        var paraPrazo = Linhas().Single(l => l.Mensagem.Chave == alvo.Chave);
        lista.ScrollIntoView(paraPrazo);
        lista.UpdateLayout();
        if (lista.ContainerFromItem(paraPrazo) is not ListViewItem itemPrazo || !pagina.AbrirMenuDoFoco(itemPrazo))
            throw new InvalidOperationException("O menu da mensagem para acompanhar não abriu.");
        var menuPrazo = await AguardarMenu(m => AutomationProperties.GetAutomationId(m) == "EmailMenuAcompanhar",
            "Falta Acompanhar com prazo no primeiro nível do menu da mensagem.");
        var marcarPrazo = NosDe(menuPrazo).OfType<MenuFlyoutItem>()
            .Single(m => AutomationProperties.GetAutomationId(m) == "EmailMenuAcompanhar");
        await Foto(menuPrazo, "acompanhar-menu");
        Invocar(marcarPrazo);
        var formulario = await EsperarDialogoAsync() ?? throw new InvalidOperationException("A escolha do prazo não abriu.");
        await Aguardar(() => NosDe(formulario).OfType<CalendarDatePicker>().Any() && NosDe(formulario).OfType<TimePicker>().Any(),
            "Faltam a data ou a hora do acompanhamento.");
        var prazo = new DateTimeOffset(DateTime.Today.AddDays(2).AddHours(14).AddMinutes(30));
        NosDe(formulario).OfType<CalendarDatePicker>().Single().Date = prazo;
        NosDe(formulario).OfType<TimePicker>().Single().Time = prazo.LocalDateTime.TimeOfDay;
        await Foto(formulario, "acompanhar-prazo");
        Aplicar(formulario);
        var conversa = paraPrazo.Conversa;
        await Aguardar(() => central.Opcoes.DaConversa(conversa).Prazo == prazo &&
            pagina.FindName("Aviso") is InfoBar { IsOpen: true, Severity: InfoBarSeverity.Success } avisoPrazo &&
            avisoPrazo.Message.Contains("14:30"), "O prazo escolhido não foi confirmado na conversa clicada.");
        await central.AlterarAsync(p => p.Alterar(conversa, x => x with { Aguardando = true }), ct);
        await pagina.AbrirVistaAsync(espera);
        if (Linhas().ToArray() is not [var aguardando] || aguardando.Mensagem.Chave != alvo.Chave ||
            !aguardando.Complemento.Contains("Aguardando resposta") || !aguardando.Acessivel.Contains("Aguardando resposta"))
            throw new InvalidOperationException("A conversa marcada não indicou a espera pela resposta.");
        await central.AlterarAsync(p => p.Alterar(conversa, x => x with { Aguardando = false }), ct);
        await ConferirVaziaAsync(espera, "Conversa neste computador → Aguardando resposta");
        await pagina.AbrirVistaAsync(acompanhar);
        if (abrirEntrada.Visibility != Visibility.Collapsed || Linhas().ToArray() is not [var comPrazo] ||
            comPrazo.Mensagem.Chave != alvo.Chave || comPrazo.Opcoes.Prazo != prazo ||
            !comPrazo.Complemento.Contains("Prazo") || comPrazo.Complemento.Contains("Aguardando resposta"))
            throw new InvalidOperationException("Remover a espera deve preservar somente o prazo da conversa.");
        await Foto(Raiz, "acompanhar-lista");
        await central.AlterarAsync(p => p.Alterar(conversa, x => x with { Prazo = null }), ct);
        await ConferirVaziaAsync(acompanhar, "Acompanhar com prazo");

        // Entregas do monitor em ordem inversa, inclusive duplicata e uma
        // mensagem não lida mais recente. A fila usa o último envio como base.
        var hoje = DateTimeOffset.Now;
        Resumo Saida(uint uid, int dias, string para, string assunto) =>
            new(new("ana", "Sent", 4, uid), assunto, conta.Conta.Endereco, hoje.AddDays(-dias))
            {
                MessageId = $"contador-{uid}@laboratorio.invalid", Para = para, Lida = dias > 0,
                Etiquetas = ["equipeA"]
            };
        var envios = new[]
        {
            Saida(451, 0, "Lia Souza <lia@laboratorio.invalid>", "Processo 451/2026 · Aprovação de projeto"),
            Saida(427, 1, "Marcos Lima <marcos@laboratorio.invalid>", "Processo 427/2026 · Documentação complementar"),
            Saida(318, 12, "Ana Costa <ana.costa@laboratorio.invalid>", "Processo 318/2026 · Revisão da planta")
        };
        var pendencias = Conversas.Agrupar(envios, central.Opcoes.Etiquetas);
        await central.AlterarAsync(p => pendencias.Aggregate(p, (atual, grupo) =>
        {
            var data = grupo.Ultima.Mensagem.Data;
            var limite = CalendarioDoCorreio.Vencimento(data);
            return atual.Alterar(grupo, x => x with { PrazoAutomatico = limite, EnvioAutomatico = data });
        }), ct);
        pagina.AtualizarAcompanhamento([.. envios, envios[0]]);
        await Aguardar(() => Linhas().Count() == 3, "Faltam pendências do monitor ou houve duplicação.");
        var ordemEsperada = envios.Reverse().Select(m => m.Chave);
        if (!Linhas().Select(l => l.Mensagem.Chave).SequenceEqual(ordemEsperada) ||
            !Linhas().First().Acessivel.Contains("12 dias sem resposta") || !Linhas().Last().Acessivel.Contains("0 dias sem resposta"))
            throw new InvalidOperationException("A fila precisa mostrar os dias sem resposta com os envios mais antigos primeiro.");
        var lateral = (ListView)pagina.FindName("Pastas");
        bool Totais(string total) => ((TextBlock)pagina.FindName("TotalPesquisa")).Text == total &&
            new[] { acompanhar, espera }.All(v => lateral.Items.OfType<LinhaPastaEmail>().Single(i => i.Vista == v).Contagem == total);
        if (!Totais("3")) throw new InvalidOperationException("Contagem incorreta nos favoritos ou no cabeçalho.");
        await Foto(Raiz, "acompanhar-contadores");
        // O total da primeira vista pode fazê-la ocupar duas linhas. A pílula
        // de seleção precisa acompanhar a posição da vista que está abaixo.
        if (lateral.ContainerFromItem(lateral.SelectedItem) is ListViewItem { ContentTemplateRoot: Grid grade } &&
            grade.FindName("FundoDaPasta") is Border fundo && pagina.FindName("DestaqueDaPasta") is Border destaque &&
            pagina.FindName("CamadaDasPastas") is Canvas camada)
        {
            var y = fundo.TransformToVisual(camada).TransformPoint(default).Y;
            if (Math.Abs(destaque.Translation.Y - y) > 1 || Math.Abs(destaque.Height - fundo.ActualHeight) > 1)
                throw new InvalidOperationException($"Seleção de Acompanhar fora da linha após atualizar os totais ({destaque.Translation.Y} / {y}).");
        }
        if (!NosDe(lista).OfType<TextBlock>().Any(t => t.Name == "DiasNaLista" && t.Text == "1 dia" && t.ActualWidth > 0))
            throw new InvalidOperationException("O contador de dias não aparece na linha da mensagem.");
        var ordenarEspera = (Button)pagina.FindName("OrdenarEspera");
        var paineis = (Grid)pagina.FindName("Paineis");
        var painelLista = (Border)pagina.FindName("PainelLista");
        var topoLista = (Grid)pagina.FindName("CabecalhoLista");
        if (topoLista.Parent is not Grid topo || ((Grid)pagina.FindName("BarraPesquisa")).Visibility == Visibility.Visible ||
            ((TextBlock)pagina.FindName("ColunaContato")).Text != "Contato" || ordenarEspera.Visibility != Visibility.Visible)
            throw new InvalidOperationException("O cabeçalho deve distinguir as colunas e os comandos de acompanhamento.");
        await Foto(topo, "acompanhar-cabecalho");
        var temaDaPagina = pagina.RequestedTheme;
        try
        {
            pagina.RequestedTheme = ElementTheme.Dark;
            await Foto(painelLista, "acompanhar-escuro");
        }
        finally { pagina.RequestedTheme = temaDaPagina; }
        paineis.Width = 510;
        await Foto(painelLista, "acompanhar-compacta");
        if (!NosDe(lista).OfType<TextBlock>().Any(t => t.Name == "RotuloSemResposta" && t.ActualWidth > 0 &&
                t.Visibility == Visibility.Visible) ||
            ((Grid)pagina.FindName("ColunasMensagens")).Visibility == Visibility.Visible)
            throw new InvalidOperationException("A largura estreita deve identificar a espera na própria linha.");
        paineis.ClearValue(FrameworkElement.WidthProperty);
        Raiz.UpdateLayout();
        lista.SelectedItem = Linhas().Last();
        pagina.AtualizarDiasSemResposta(hoje.AddDays(1));
        if (lista.SelectedItem is not LinhaMensagemEmail selecionada || selecionada.Mensagem.Chave != envios[0].Chave ||
            selecionada.DiasSemResposta != "1 dia" || Linhas().First().DiasSemResposta != "13 dias")
            throw new InvalidOperationException("A passagem do dia perdeu a seleção ou deixou os contadores parados.");
        pagina.AtualizarDiasSemResposta(hoje);
        ((IInvokeProvider)new ButtonAutomationPeer(ordenarEspera)).Invoke();
        await Aguardar(() => Linhas().First().Mensagem.Chave == envios[0].Chave, "A coluna Sem resposta não inverteu a ordem.");
        await central.AlterarAsync(p => pendencias.Aggregate(p, (atual, grupo) =>
            atual.Alterar(grupo, x => x with { PrazoAutomatico = null })), ct);
        pagina.AtualizarAcompanhamento([]);
        await Aguardar(() => !Linhas().Any() && lateral.Items.OfType<LinhaPastaEmail>().Single(i => i.Vista == acompanhar).Contagem == "",
            "As conversas respondidas ainda estão no contador.");

        var vencido = prazo.AddDays(-3);
        var automatica = new LinhaMensagemEmail(conversa, paraPrazo.Alvo, paraPrazo.Conta, false, true,
            central.Opcoes.DaConversa(conversa) with { PrazoAutomatico = vencido }, null);
        foreach (var trecho in new[] { "automático", "5 dias úteis", "atrasado", $"{vencido:dd/MM HH:mm}", "Aguardando resposta" })
            if (!automatica.Complemento.Contains(trecho) || !automatica.Acessivel.Contains(trecho))
                throw new InvalidOperationException($"Falta a indicação de {trecho} no prazo automático.");

        // Simule uma atualização do monitor enquanto a vista já está aberta.
        await central.AlterarAsync(p => p.Alterar(conversa, x => x with { PrazoAutomatico = prazo, EnvioAutomatico = alvo.Data }), ct);
        pagina.AtualizarAcompanhamento([alvo, alvo]);
        await Aguardar(() => Linhas().ToArray() is [var nova] && nova.Mensagem.Chave == alvo.Chave &&
            nova.Complemento.Contains("Prazo automático"), "O prazo automático não entrou uma única vez na vista aberta.");
        await pagina.AbrirAlvoAsync(alvo.Chave);
        await central.AlterarAsync(p => p.Alterar(conversa, x => x with { PrazoAutomatico = null }), ct);
        pagina.AtualizarAcompanhamento([]);
        await Aguardar(() => !Linhas().Any(), "A resposta não retirou a pendência da vista aberta.");
        if (navegacaoEmail.Selecionada != alvo.Chave || pagina.TotalHistorico == 0)
            throw new InvalidOperationException("A baixa do prazo interrompeu a leitura.");
        await pagina.VoltarAsync();

        await pagina.ExecutarAsync("correio.contas");
        await Foto(Raiz, "acompanhar-ajustes");
        var controle = NosDe(pagina).OfType<ToggleSwitch>().Single(t =>
            AutomationProperties.GetAutomationId(t) == "EmailAcompanhamentoAutomatico");
        if (!controle.IsOn || !AutomationProperties.GetHelpText(controle).Contains("5 dias úteis"))
            throw new InvalidOperationException("Ajustes não indicou o acompanhamento automático de Meus processos.");
        foreach (bool ativar in new[] { false, true })
        {
            controle.IsOn = ativar;
            await Aguardar(() => controle.IsEnabled && central.Opcoes.AcompanhamentoAutomatico == ativar,
                "Os ajustes não salvaram a preferência de acompanhamento automático.");
        }
        await File.WriteAllTextAsync(Path.Combine(pasta, "ensaio.txt"),
            "Menus de pastas e mensagens, responsável entre 20 homônimos, filtro de anexos, Rascunhos, Modelos, movimentação em lote e Desfazer, seletor, segunda sessão IMAP, duas contas, Meus processos, selo, voltar, pesquisa livre, Aguardando resposta, Acompanhar, prazo automático e ajustes conferidos.", ct);
    }
}
