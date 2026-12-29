using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using MimeKit;
using Pmvni.Composicao.Web;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // Usado apenas em --autoteste, com o servidor local e as duas contas fictícias.
    async Task ConferirHistoricoCorreioAsync()
    {
        var lab = LaboratorioEmail.CarregarSeAutoteste() ?? throw new InvalidOperationException("Laboratório ausente.");
        var ct = vidaCorreio.Token;
        var pasta = Directory.CreateDirectory(Path.Combine(Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente)!, "historico")).FullName;
        var cronometro = System.Diagnostics.Stopwatch.StartNew();
        await MudarModuloAsync(Modulo.Correio);
        var pagina = await AguardarPaginaAsync();
        var entrada = (ListView)pagina.FindName("Lista");
        if (entrada.Items.Count == 0) throw new InvalidOperationException("A entrada não trouxe mensagens do laboratório.");
        var marca = $"Entrada · {cronometro.ElapsedMilliseconds} ms · {entrada.Items.Count} linhas · {DateTimeOffset.UtcNow:O}";
        await File.WriteAllTextAsync(Path.Combine(pasta, "entrada.txt"), marca, ct);
        var central = await CentralAsync();
        var ordemInicial = central.Opcoes.RecentesPrimeiro;
        var lista = (ListView)pagina.FindName("Historico");
        var registros = new List<string> { marca };
        CartaoEmail[] Cartoes() => NosDe(lista).OfType<CartaoEmail>().Where(c => c.IsLoaded && c.ActualHeight > 0).ToArray();
        CartaoEmail? CartaoDe(Chave chave) => Cartoes().FirstOrDefault(c => c.Visual.Mensagem.Chave == chave);
        static void Acionar(Button botao) => ((IInvokeProvider)new ButtonAutomationPeer(botao)).Invoke();
        async Task Esperar(Func<bool> pronto, string erro)
        {
            for (int i = 0; i < 150; i++)
            {
                await Task.Delay(60, ct);
                lista.UpdateLayout();
                if (pronto()) return;
            }
            throw new InvalidOperationException(erro);
        }
        async Task ConferirTela(string nome)
        {
            await Task.Delay(350, ct);
            lista.UpdateLayout();
            var cartoes = Cartoes();
            if (cartoes.Length == 0 || cartoes.Length >= 100 || cartoes.Length > lista.Items.Count || cartoes.Any(c =>
                c.Parent is not FrameworkElement celula || celula.ActualHeight > c.ActualHeight + 1))
                throw new InvalidOperationException($"Verifique a realização e os espaços dos cartões em {nome}.");
            foreach (var cartao in cartoes)
            {
                var balao = (Border)cartao.FindName("Moldura");
                var x = balao.TransformToVisual(cartao).TransformPoint(new()).X;
                var direita = cartao.ActualWidth - x - balao.ActualWidth;
                var (junto, livre) = cartao.Visual.Saida ? (direita, x) : (x, direita);
                if (Math.Abs(junto - 12) > 2 || balao.Margin.Bottom < 16 || livre < cartao.ActualWidth / 7 - 2)
                    throw new InvalidOperationException($"Posição do balão {cartao.Visual.Direcao} incorreta em {nome}.");
                double fim = balao.TransformToVisual(lista).TransformPoint(new()).X + balao.ActualWidth;
                if (lista.ActualWidth - fim < 14)
                    throw new InvalidOperationException($"O balão invadiu a faixa da barra de rolagem em {nome}.");
                var cabecalho = (FrameworkElement)cartao.FindName("CabecalhoCartao");
                var horario = (TextBlock)cartao.FindName("Horario");
                var direcao = (TextBlock)cartao.FindName("Direcao");
                var menu = (Button)cartao.FindName("Opcoes");
                if (horario.Text != cartao.Visual.Mensagem.Data.LocalDateTime.ToString("dd/MM/yyyy HH:mm", Formatos.Cultura) ||
                    horario.IsTextTrimmed || horario.ActualWidth <= 0 || direcao.Text != cartao.Visual.Direcao ||
                    direcao.ActualWidth <= 0 || menu.ActualWidth <= 0 || !menu.IsHitTestVisible ||
                    horario.TransformToVisual(cabecalho).TransformPoint(new()).X < -1 ||
                    menu.TransformToVisual(cabecalho).TransformPoint(new()).X + menu.ActualWidth > cabecalho.ActualWidth + 1)
                    throw new InvalidOperationException($"Data, hora, direção ou menu incompleto em {nome}.");
                if (balao.Shadow is not ThemeShadow || balao.Translation.Z < (double)Application.Current.Resources["PmvniElevacaoFlutuante"])
                    throw new InvalidOperationException($"Balão {cartao.Visual.Direcao} sem sombra em {nome}.");
                var etiquetas = (Panel)cartao.FindName("Etiquetas");
                foreach (var selo in etiquetas.Children.OfType<FrameworkElement>().Where(s => s.Visibility == Visibility.Visible))
                {
                    var inicio = selo.TransformToVisual(cabecalho).TransformPoint(new());
                    if (inicio.X < -1 || inicio.Y < -1 || inicio.X + selo.ActualWidth > cabecalho.ActualWidth + 1 ||
                        inicio.Y + selo.ActualHeight > cabecalho.ActualHeight + 1)
                        throw new InvalidOperationException($"Etiqueta ou protocolo saiu do cabeçalho em {nome}.");
                }
            }
            registros.Add($"{nome} · mensagens {lista.Items.Count} · cartões realizados {cartoes.Length}");
            // A transição nativa de inserção ainda pode estar em curso quando
            // a geometria já está pronta. Só a fotografia aguarda o fim visual.
            if (nome == "ramo-confirmado" || nome.StartsWith("chegada-", StringComparison.Ordinal))
                await Task.Delay(650, ct);
            await CapturaXaml.CapturarXamlAsync(lista, Path.Combine(pasta, nome + ".png"));
        }
        try
        {
            foreach (bool acima in new[] { false, true })
            {
                string ordem = acima ? "topo" : "fim";
                await central.AlterarAsync(p => p with { RecentesPrimeiro = acima }, ct);
                var sessao = central.Sessao(acima ? "bia" : "ana");
                await using var prova = lab.Criar(sessao.Conta);
                var dados = await prova.PaginaAsync("INBOX", null, 75, ct);
                var alvo = dados.Itens.Single(m => m.MessageId == "conversa-109@laboratorio.invalid");
                if (!acima)
                {
                    // Exercite o primeiro comando sobre uma conversa longa antes de
                    // reaproveitar o painel em qualquer outra leitura.
                    await pagina.AbrirAlvoAsync(alvo.Chave);
                    var conferindo = (ProgressBar)pagina.FindName("ConferindoHistorico");
                    await Esperar(() => pagina.TotalHistorico == 110 && !conferindo.IsIndeterminate &&
                        CartaoDe(alvo.Chave) is { } inicial && ((TextBlock)inicial.FindName("Texto")).Text.Contains("110"),
                        "O primeiro histórico de 110 mensagens ficou incompleto.");
                    var rolagem = NosDe(lista).OfType<ScrollViewer>().First();
                    await pagina.ExpandirLeituraAsync();
                    bool ComecouNaPrimeira() => lista.Items.Count == 110 &&
                        lista.Items[0] is CartaoVisual item && item.Mensagem.MessageId == "conversa-0@laboratorio.invalid" &&
                        CartaoDe(item.Mensagem.Chave) is { } primeira && primeira.Visual.Expandido &&
                        Math.Abs(primeira.TransformToVisual(rolagem).TransformPoint(new()).Y) <= 1 &&
                        ((TextBlock)primeira.FindName("Texto")).Text.Contains("Revisão da planta") &&
                        ((Panel)primeira.FindName("Complementos")).Children.Count > 0;
                    await Esperar(ComecouNaPrimeira, "Expandir todas não foi ao início na abertura a frio.");
                    await ConferirTela("primeira-expansao");
                    if (!ComecouNaPrimeira()) throw new InvalidOperationException("O primeiro cartão saiu do topo depois da expansão.");
                    await pagina.FecharAbaAtualAsync();

                    var curta = dados.Itens.Single(m => m.MessageId == "homonimo@laboratorio.invalid");
                    await pagina.AbrirAlvoAsync(curta.Chave);
                    await Esperar(() => CartaoDe(curta.Chave) != null, "Mensagem curta ausente.");
                    await ConferirTela("curta");
                    await pagina.FecharAbaAtualAsync();
                }
                await pagina.AbrirAlvoAsync(alvo.Chave);
                await Esperar(() => CartaoDe(alvo.Chave) != null, $"Mensagem inicial ausente em {ordem}.");
                var visor = NosDe(lista).OfType<ScrollViewer>().First();
                double Y(FrameworkElement item) => item.TransformToVisual(visor).TransformPoint(new()).Y;
                bool Inteira(Chave chave) => CartaoDe(chave) is { } c && Y(c) >= -1 &&
                    Y(c) + Math.Min(visor.ViewportHeight, c.ActualHeight) <= visor.ViewportHeight + 1;
                await Esperar(() => Inteira(alvo.Chave) &&
                    ((TextBlock)CartaoDe(alvo.Chave)!.FindName("Texto")).Text.Contains("110"),
                    $"Mensagem inicial fora da área de leitura em {ordem}.");
                if (lista.Items.OfType<CartaoVisual>().Any(item => !item.Expandido))
                    throw new InvalidOperationException($"Uma mensagem abriu recolhida em {ordem}.");
                await ConferirTela($"abertura-{ordem}");
                if (!acima && lista.ActualWidth > 610)
                {
                    try
                    {
                        lista.Width = 490;
                        await ConferirTela("estreita");
                    }
                    finally { lista.ClearValue(FrameworkElement.WidthProperty); }
                    await ConferirTela("restaurada");
                }
                var alternar = (Button)CartaoDe(alvo.Chave)!.FindName("Expandir");
                alternar.Focus(FocusState.Keyboard);
                Acionar(alternar);
                await Esperar(() => CartaoDe(alvo.Chave)?.Visual.Expandido == false, "Falha ao recolher a mensagem.");
                await ConferirTela($"recolhida-{ordem}");
                Acionar(alternar);
                await Esperar(() => CartaoDe(alvo.Chave)?.Visual.Expandido == true && Inteira(alvo.Chave), "Falha ao expandir a mensagem.");
                if (!ReferenceEquals(FocusManager.GetFocusedElement(lista.XamlRoot), alternar))
                    throw new InvalidOperationException("O foco saiu do botão de expansão.");

                // O APPEND no laboratório fornece uma chave válida para o corpo.
                // Entregue o resumo ao mesmo caminho usado na chegada de mensagens.
                using var resposta = new MimeMessage
                {
                    Subject = "Re: " + alvo.Assunto, InReplyTo = alvo.MessageId, Date = alvo.Data.AddMinutes(5),
                    MessageId = $"leitura-{Guid.NewGuid():N}@laboratorio.invalid",
                    Body = new TextPart("plain") { Text = "Resposta adicional de laboratório.\n\nConferência da posição de leitura." }
                };
                resposta.From.Add(new MailboxAddress("Equipe", sessao.Conta.Endereco));
                resposta.To.Add(new MailboxAddress("Projetos", lab.Contas[acima ? 0 : 1]));
                resposta.References.Add("conversa-0@laboratorio.invalid");
                resposta.References.Add(alvo.MessageId);
                var chave = await prova.AnexarAsync("Sent", resposta, false, ct) ??
                    throw new InvalidOperationException("O servidor de ensaio não forneceu a chave da resposta.");
                pagina.Receber(await prova.ResumoAsync(chave, ct));
                await Esperar(() => Inteira(chave) && ((TextBlock)CartaoDe(chave)!.FindName("Texto")).Text.Contains("Resposta adicional"),
                    $"A nova mensagem ficou fora da área de leitura em {ordem}.");
                await ConferirTela($"chegada-{ordem}");
                if (!Inteira(chave) || ((CartaoVisual)lista.Items[acima ? 0 : lista.Items.Count - 1]).Mensagem.Chave != chave)
                    throw new InvalidOperationException($"A posição mudou após carregar a resposta em {ordem}.");

                if (!acima)
                {
                    int total = lista.Items.Count;
                    var primeira = (CartaoVisual)lista.Items[0];
                    visor.ChangeView(null, 0, null, true);
                    await Esperar(() => Inteira(primeira.Mensagem.Chave), "Início do histórico não alcançado.");
                    var foco = (Button)CartaoDe(primeira.Mensagem.Chave)!.FindName("Expandir");
                    foco.Focus(FocusState.Keyboard);
                    Acionar((Button)pagina.FindName("Anteriores"));
                    await Esperar(() => lista.Items.Count > total && Inteira(primeira.Mensagem.Chave), "Falha ao trazer as anteriores.");
                    if (lista.Items.OfType<CartaoVisual>().Any(item => !item.Expandido))
                        throw new InvalidOperationException("Uma mensagem anterior abriu recolhida.");
                    await ConferirTela("anteriores");
                    if (CartaoDe(primeira.Mensagem.Chave) is not { } ancora || Math.Abs(Y(ancora)) > 1 ||
                        !ReferenceEquals(FocusManager.GetFocusedElement(lista.XamlRoot), foco))
                        throw new InvalidOperationException("O ponto de leitura ou o foco mudou ao trazer as anteriores.");
                    await pagina.ExpandirLeituraAsync();
                    // A lista aumenta antes de o IMAP fornecer os corpos. Espere apenas
                    // os cartões no visor para não obrigar a leitura das 111 mensagens.
                    bool InicioCarregado()
                    {
                        if (lista.Items.Count < 111 || lista.Items[0] is not CartaoVisual inicio ||
                            inicio.Mensagem.MessageId != "conversa-0@laboratorio.invalid" || !Inteira(inicio.Mensagem.Chave))
                            return false;
                        return Cartoes().Where(c => Y(c) < visor.ViewportHeight && Y(c) + c.ActualHeight > 0)
                            .All(c => c.Visual.Expandido && ((TextBlock)c.FindName("Texto")).Text.Contains("Revisão da planta") &&
                                ((Panel)c.FindName("Complementos")).Children.Count > 0);
                    }
                    await Esperar(InicioCarregado, "A primeira tela da conversa não terminou de carregar.");
                    await ConferirTela("historico-completo");
                    if (!InicioCarregado()) throw new InvalidOperationException("A conversa saiu do início após a chegada dos corpos.");
                }
                // Uma chegada distante deve preservar a leitura. Só o comando do
                // indicador pode trocar o bloco e mostrar o novo corpo na íntegra.
                if (acima)
                {
                    // A virtualização estima o fim até conhecer a altura das linhas.
                    // Aguarde a mensagem escolhida, no meio do bloco, antes da entrega.
                    var antiga = (CartaoVisual)lista.Items[lista.Items.Count / 2];
                    lista.ScrollIntoView(antiga, ScrollIntoViewAlignment.Leading);
                    await Esperar(() => visor.VerticalOffset > 50 && Inteira(antiga.Mensagem.Chave),
                        "Não foi possível ler mensagens anteriores na ordem inversa.");
                    await ConferirTela("leitura-anterior-topo");
                }
                resposta.MessageId = $"distante-{Guid.NewGuid():N}@laboratorio.invalid";
                resposta.Date = alvo.Data.AddMinutes(10);
                resposta.Body = new TextPart("plain") { Text = "Chegada durante a leitura de uma mensagem anterior." };
                var chegada = await prova.AnexarAsync("Sent", resposta, false, ct) ??
                    throw new InvalidOperationException("A segunda resposta ficou sem chave.");
                var resumo = await prova.ResumoAsync(chegada, ct);
                var lendo = Cartoes().Where(c => Y(c) < visor.ViewportHeight && Y(c) + c.ActualHeight > 0)
                    .MinBy(c => Math.Abs(Y(c))) ?? throw new InvalidOperationException("Não há cartão no visor.");
                var referencia = lendo.Visual.Mensagem.Chave;
                double ponto = Y(lendo);
                pagina.Receber(resumo);
                var aviso = (Button)pagina.FindName("Novas");
                await Esperar(() => aviso.Visibility == Visibility.Visible && aviso.Content as string == "Novas mensagens",
                    $"Faltou o aviso durante a leitura em {ordem}.");
                await ConferirTela($"aviso-{ordem}");
                if (CartaoDe(referencia) is not { } mantido || Math.Abs(Y(mantido) - ponto) > 1)
                    throw new InvalidOperationException($"A chegada alterou a posição de leitura em {ordem}. De {ponto} para " +
                        (CartaoDe(referencia) is { } atual ? Y(atual).ToString() : "fora do visor"));
                Acionar(aviso);
                bool ChegouAoCorpo() => aviso.Content as string != "Novas mensagens" && Inteira(chegada) &&
                    ((TextBlock)CartaoDe(chegada)!.FindName("Texto")).Text.Contains("Chegada durante a leitura");
                await Esperar(ChegouAoCorpo, $"Novas mensagens não levou à resposta em {ordem}.");
                await ConferirTela($"recebida-{ordem}");
                if (!ChegouAoCorpo()) throw new InvalidOperationException($"A resposta saiu de vista em {ordem}.");
                await pagina.FecharAbaAtualAsync();
            }
            await central.AlterarAsync(p => p with { RecentesPrimeiro = false }, ct);
            await using (var controle = lab.Criar(central.Sessao("ana").Conta))
            {
                // Um ramo perde o cabeçalho References a partir da quarta mensagem.
                // As quatro ocorrências ficam fora da pasta exibida na lista.
                var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid().ToString("N") + "@laboratorio.invalid").ToArray();
                var serie = new List<Resumo>();
                for (int i = 0; i < ids.Length; i++)
                {
                    using var m = new MimeMessage
                    {
                        MessageId = ids[i], Date = DateTimeOffset.UtcNow.AddMinutes(i - 8),
                        Subject = "Série incompleta " + i,
                        Body = new TextPart("plain") { Text = "Resposta de ensaio " + i }
                    };
                    m.From.Add(MailboxAddress.Parse(lab.Contas[1]));
                    m.To.Add(MailboxAddress.Parse(lab.Contas[0]));
                    if (i != 0) m.InReplyTo = ids[i - 1];
                    if (i == 2) { m.References.Add(ids[0]); m.References.Add(ids[1]); }
                    var chave = await controle.AnexarAsync("Sent", m, false, ct) ??
                        throw new InvalidOperationException("O laboratório não atribuiu UID ao ramo.");
                    serie.Add(await controle.ResumoAsync(chave, ct));
                }
                await pagina.AbrirAlvoAsync(serie[0].Chave);
                var status = (ProgressBar)pagina.FindName("ConferindoHistorico");
                if (pagina.TotalHistorico != 3 || !status.IsIndeterminate)
                    throw new InvalidOperationException($"O histórico inicial não ficou disponível para leitura ({pagina.TotalHistorico}).");
                // O clique precisa atravessar o histórico enquanto a outra fila
                // consulta o servidor. Chamar RespostaRapidaAsync não testa isso.
                bool Clicavel(Button botao)
                {
                    if (!botao.IsEnabled || !botao.IsLoaded || botao.ActualWidth <= 0) return false;
                    var raiz = Raiz.XamlRoot.Content;
                    var centro = botao.TransformToVisual(raiz).TransformPoint(new(botao.ActualWidth / 2, botao.ActualHeight / 2));
                    return VisualTreeHelper.FindElementsInHostCoordinates(centro, raiz).FirstOrDefault() is { } atingido &&
                        DentroDe(atingido, botao);
                }
                if (!pagina.Habilitado(ComandosApp.CorreioResponder))
                    throw new InvalidOperationException("A conferência do histórico bloqueou a faixa de comandos.");
                await Esperar(() => CartaoDe(serie[1].Chave) is { } cartao &&
                    Clicavel((Button)cartao.FindName("Responder")) && Clicavel((Button)cartao.FindName("Opcoes")) &&
                    Clicavel((Button)pagina.FindName("BotaoVoltar")), "O histórico bloqueou Responder, Opções ou Voltar.");
                var rodape = (Grid)pagina.FindName("RodapeResposta");
                Acionar((Button)CartaoDe(serie[1].Chave)!.FindName("Responder"));
                await Esperar(() => NosDe(rodape).OfType<RichEditBox>().Any(),
                    "O botão Responder não abriu o editor no histórico.");
                registros.Add("Voltar, Opções e Responder acessíveis ao ponteiro. Resposta aberta pelo botão do cartão.");
                var editor = NosDe(rodape).OfType<RichEditBox>().Single();
                var respostaVisual = NosDe(rodape).OfType<Border>().Single(b => b.Name == "Balao");
                if (respostaVisual.Shadow is not ThemeShadow || respostaVisual.Translation.Z <= 0 || respostaVisual.IsHitTestVisible)
                    throw new InvalidOperationException("A moldura da resposta deve projetar sombra sem interceptar os cliques.");
                var inicioDaResposta = rodape.TransformToVisual(lista).TransformPoint(default).X;
                if (rodape.ActualWidth <= 0 || inicioDaResposta <= 0 || inicioDaResposta + rodape.ActualWidth > lista.ActualWidth - 14 ||
                    editor.ActualHeight < 100 || !DentroDe(rodape, lista))
                    throw new InvalidOperationException("A resposta deve abrir à direita dentro do histórico, sem cobrir a barra de rolagem.");
                const string resposta = "Em edição durante a conferência.";
                editor.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, resposta);
                editor.Focus(FocusState.Keyboard);
                Resumo[]? lote = null;
                await pagina.NaConversaInteiraAsync(serie[0], itens =>
                {
                    lote = itens;
                    return Task.CompletedTask;
                });
                if (lote is not { Length: 4 } || !lote.Select(m => m.Chave).ToHashSet().SetEquals(serie.Select(m => m.Chave)))
                    throw new InvalidOperationException("A ação em conjunto incluiu só uma parte da conversa ou outro alvo.");
                registros.Add("Ação na conversa durante a conferência · as quatro chaves foram confirmadas antes de oferecer a alteração");
                await Esperar(() => pagina.TotalHistorico == 4 && !status.IsIndeterminate,
                    $"A verificação terminou com {pagina.TotalHistorico} de quatro mensagens ou o indicador ficou preso.");
                var novas = (Button)pagina.FindName("Novas");
                if (novas.Visibility != Visibility.Visible || !ReferenceEquals(FocusManager.GetFocusedElement(lista.XamlRoot), editor))
                    throw new InvalidOperationException("A resposta perdeu o foco ou o novo ramo ficou inacessível.");
                Acionar(novas);
                await Esperar(() => lista.Items.Count == 4 && CartaoDe(serie[3].Chave) != null, "O último ramo não foi exibido.");
                editor.Document.GetText(Microsoft.UI.Text.TextGetOptions.None, out var texto);
                if (!texto.Contains(resposta, StringComparison.Ordinal) || !ReferenceEquals(editor, NosDe(rodape).OfType<RichEditBox>().Single()))
                    throw new InvalidOperationException("O editor foi recriado ou o texto da resposta se perdeu.");
                registros.Add("Ramo 3 → 4 · foco, instância do editor, alvo da resposta e texto preservados");
                await ConferirTela("ramo-confirmado");
                await pagina.FecharAbaAtualAsync();
            }
            await File.WriteAllLinesAsync(Path.Combine(pasta, "ensaio.txt"), registros, ct);
        }
        finally
        {
            if (central.Opcoes.RecentesPrimeiro != ordemInicial)
                await central.AlterarAsync(p => p with { RecentesPrimeiro = ordemInicial }, ct);
        }
    }
}
