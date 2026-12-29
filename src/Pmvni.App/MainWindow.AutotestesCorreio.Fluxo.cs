using System.Text.Json;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.App.Correio.Composicao;
using Pmvni.Composicao.Web;
using Pmvni.Correio;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    sealed record ReciboEnsaioEmail(Chave Original, Chave Resposta, string IdEnviado, string Token, int Total);

    // Invocar direto o método da página não detecta um contêiner sobre os botões.
    async Task<(Button Responder, Button Arquivo)> ConferirAcoesCartaoAsync(PaginaCorreio pagina, Chave chave, CancellationToken ct)
    {
        var historico = (ListView)pagina.FindName("Historico");
        var raiz = Raiz.XamlRoot.Content;
        string impedimento = "A faixa de anexos não apareceu no cartão.";
        bool RecebeClique(Button botao)
        {
            var centro = botao.TransformToVisual(raiz).TransformPoint(new(botao.ActualWidth / 2, botao.ActualHeight / 2));
            var alvo = VisualTreeHelper.FindElementsInHostCoordinates(centro, raiz).FirstOrDefault();
            if (botao.IsEnabled && alvo != null && DentroDe(alvo, botao)) return true;
            impedimento = $"O clique em {AutomationProperties.GetName(botao)} foi para {alvo?.GetType().Name}.";
            return false;
        }
        for (int i = 0; i < 100; i++)
        {
            await Task.Delay(40, ct);
            Raiz.UpdateLayout();
            var cartao = NosDe(historico).OfType<CartaoEmail>().FirstOrDefault(c => c.IsLoaded && c.Visual.Mensagem.Chave == chave);
            if (cartao == null) continue;
            var arquivo = NosDe(cartao).OfType<Button>().FirstOrDefault(b =>
                AutomationProperties.GetName(b).StartsWith("Abrir croqui.png", StringComparison.Ordinal) && b.ActualWidth > 0);
            if (arquivo == null) continue;
            var responder = (Button)cartao.FindName("Responder");
            // A realização das células e a animação de entrada podem acabar em quadros distintos.
            if (RecebeClique(arquivo) && RecebeClique((Button)cartao.FindName("Encaminhar")) && RecebeClique(responder))
                return (responder, arquivo);
        }
        throw new InvalidOperationException(impedimento);
    }

    async Task ConferirFluxoCorreioAsync(bool reinicio)
    {
        if (!Autoteste.Ativo || LaboratorioEmail.CarregarSeAutoteste() is not { } lab)
            throw new InvalidOperationException("O ensaio exige o laboratório isolado.");
        var dados = Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente)!;
        var pai = Directory.GetParent(dados)!.FullName;
        var controle = Path.GetFullPath(lab.Controle);
        var servidor = Directory.GetParent(controle)!;
        if (!string.Equals(servidor.Parent?.FullName, pai, StringComparison.OrdinalIgnoreCase) ||
            !servidor.Name.StartsWith("pmvni-lab-", StringComparison.Ordinal) || Path.GetFileName(controle) != "controle.json" ||
            (servidor.Attributes & FileAttributes.ReparsePoint) != 0 ||
            (File.GetAttributes(dados) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Pasta inválida para o ensaio isolado.");
        var pasta = Directory.CreateDirectory(Path.Combine(dados, "fluxo")).FullName;
        var registro = Path.Combine(pasta, "resultado.json");
        var log = Path.Combine(pasta, reinicio ? "reinicio.txt" : "ensaio.txt");
        void Registrar(string texto) => File.AppendAllText(log, texto + Environment.NewLine);
        void Conferir(bool valido, string erro)
        {
            if (!valido) throw new InvalidOperationException(erro);
        }

        using var limite = CancellationTokenSource.CreateLinkedTokenSource(vidaCorreio.Token);
        limite.CancelAfter(TimeSpan.FromMinutes(5));
        var ct = limite.Token;
        await MudarModuloAsync(Modulo.Correio);
        var pagina = await AguardarPaginaAsync();
        var central = await CentralAsync();
        var sessao = central.Sessao("ana");
        var bia = central.Sessao("bia");
        await using var independente = lab.Criar(sessao.Conta);
        await using var destino = lab.Criar(bia.Conta);
        Conferir(sessao.Conta.Endereco == lab.Contas[0] && bia.Conta.Endereco == lab.Contas[1] &&
            central.Ativas.Count() == 2 && sessao.Conta.Imap.Host == "127.0.0.1", "As contas do ensaio são inválidas.");
        var lista = (ListView)pagina.FindName("Lista");
        IEnumerable<LinhaMensagemEmail> Linhas() => lista.Items.OfType<LinhaMensagemEmail>();
        async Task EsperarAsync(Func<bool> pronto, string erro)
        {
            using var tempo = CancellationTokenSource.CreateLinkedTokenSource(ct);
            tempo.CancelAfter(TimeSpan.FromSeconds(105));
            try { while (!pronto()) await Task.Delay(80, tempo.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new InvalidOperationException(erro); }
        }

        await EsperarAsync(() => central.NaoLidas != null, "As duas contas não entraram em monitoramento.");
        var entrada = await sessao.PaginaAsync("INBOX", null, 75, ct);
        var original = entrada.Itens.Single(m => m.MessageId == "parecer@laboratorio.invalid");
        var mesmoAssunto = entrada.Itens.Single(m => m.MessageId == "homonimo@laboratorio.invalid");
        Conferir(entrada.Total is >= 64 and <= 300 && original.Assunto == mesmoAssunto.Assunto &&
            original.Chave != mesmoAssunto.Chave && AnexosDoCorreio.DoAssunto(original.Assunto) == (3210, 2026),
            "A amostra não contém o processo correto ou está fora dos limites.");
        Registrar("Duas contas TLS em loopback, pasta paginada, assuntos homônimos e processo conferidos.");
        string id;
        Chave retorno;
        string token;
        if (!reinicio)
        {
            Conferir(!File.Exists(registro) && entrada.Itens.All(m => m.EmRespostaA != original.MessageId),
                "Este laboratório já foi usado. Não repetir a submissão.");
            await pagina.AbrirAlvoAsync(original.Chave);
            await EsperarAsync(() => Linhas().Any(l => l.Mensagem.Chave == original.Chave && l.Mensagem.Lida),
                "A leitura não foi confirmada.");
            Conferir(pagina.TotalHistorico == 1, "A conversa uniu mensagens somente pelo assunto.");
            await ConferirAcoesCartaoAsync(pagina, original.Chave, ct);
            Registrar("Botões de anexo, encaminhar e responder acessíveis ao ponteiro.");
            var lida = await independente.ResumoAsync(original.Chave, ct);
            await pagina.AlterarAsync([lida], new(Adicionar: ["equipeA", "urgente"]));
            var marcada = await independente.ResumoAsync(original.Chave, ct);
            Conferir(new[] { "equipeA", "urgente", "keyword-legada" }.All(marcada.Etiquetas.Contains),
                "A atribuição não foi confirmada pelo segundo cliente.");
            await independente.AlterarAsync(original.Chave, new(Estrela: true, Adicionar: ["outra-marca"]), ct);
            await EsperarAsync(() => Linhas().Any(l => l.Mensagem.Chave == original.Chave && l.Mensagem.Estrela &&
                l.Mensagem.Etiquetas.Contains("outra-marca")), "A mudança remota não chegou ao controle WinUI.");
            Registrar("Responsável, categoria e chave anterior confirmados. Alteração de estrela e marca em outra sessão reconhecida na lista.");
            var (responder, _) = await ConferirAcoesCartaoAsync(pagina, original.Chave, ct);
            ((IInvokeProvider)new ButtonAutomationPeer(responder)).Invoke();
            await EsperarAsync(() => NosDe(pagina).OfType<PainelDeEscrita>().Any(p => p.IsLoaded),
                "O botão Responder não abriu o editor.");
            Raiz.UpdateLayout();
            id = await ComposicaoEmail(central).EnsaiarRespostaAsync(original.Chave, "Parecer recebido. Seguiremos com a análise.", ct);
            await EsperarAsync(() => pagina.TotalHistorico == 2, "A resposta arquivada não entrou no histórico em tempo real.");
            Registrar("Resposta pelo RichEditBox em linha e assinatura institucional sintética.");
            var aviso = new TaskCompletionSource<Chegada>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Chegou(Chegada c)
            {
                if (c.Mensagem.Chave.ContaId == "ana" && c.Mensagem.EmRespostaA == original.MessageId) aviso.TrySetResult(c);
            }
            central.Chegou += Chegou;
            try
            {
                var ordem = Path.Combine(servidor.FullName, Guid.NewGuid().ToString("N") + ".tmp");
                await File.WriteAllBytesAsync(ordem, JsonSerializer.SerializeToUtf8Bytes(new { acao = "receber" }), ct);
                File.Move(ordem, controle);
                var chegada = await aviso.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
                retorno = chegada.Mensagem.Chave;
                token = chegada.Token;
                Conferir(!string.IsNullOrEmpty(token) && !chegada.MostrarPrevia, "O aviso não preservou a privacidade.");
            }
            finally { central.Chegou -= Chegou; }
            await EsperarAsync(() => pagina.TotalHistorico == 3, "A resposta recebida não entrou na conversa.");
            await AbrirAvisoCorreioAsync(token);
            var m = await sessao.ResumoAsync(retorno, ct);
            await pagina.AlterarAsync([m], new(Adicionar: ["equipeB"]));
            if (!(await independente.ResumoAsync(retorno, ct)).Etiquetas.Contains("equipeB"))
                throw new InvalidOperationException("Reatribuição não confirmada. " + ((InfoBar)pagina.FindName("Aviso")).Message);
            Registrar("Nova resposta por IDLE, destino do aviso e atribuição explícita à Equipe B.");
        }
        else
        {
            var anterior = JsonSerializer.Deserialize<ReciboEnsaioEmail>(await File.ReadAllBytesAsync(registro, ct))!;
            Conferir(anterior.Original == original.Chave && anterior.Total > 0 &&
                File.Exists(Path.Combine(pasta, "historico.pdf")), "O registro do ensaio anterior mudou.");
            (id, retorno, token) = (anterior.IdEnviado, anterior.Resposta, anterior.Token);
            await AbrirAvisoCorreioAsync(token);
            Registrar("Conta, etiquetas, histórico e destino do aviso restaurados no novo processo.");
        }

        Conferir(await central.ResolverAvisoAsync(token, ct) == retorno, "O aviso não resolve a chave original.");
        var enviadas = await independente.BuscarAsync("Sent", new(MessageId: id), null, 10, ct);
        var recebidas = await destino.BuscarAsync("INBOX", new(MessageId: id), null, 10, ct);
        var enviada = enviadas.Itens.Single();
        Conferir(recebidas.Itens.Count == 1 && enviada.EmRespostaA == original.MessageId &&
            recebidas.Itens.Single().EmRespostaA == original.MessageId && !enviadas.HaMais && !recebidas.HaMais &&
            !(await independente.BuscarAsync("Drafts", new(MessageId: id), null, 10, ct)).Itens.Any(),
            "O número de cópias, o rascunho ou a referência da resposta mudou.");
        var corpo = await destino.CorpoAsync(recebidas.Itens.Single().Chave, ct);
        var texto = corpo.Texto + "\n" + HtmlSeguro.Texto(corpo.Html ?? "");
        Conferir(texto.Contains("Analista de laboratório") && texto.Contains("Parecer recebido") &&
            (await central.Entrega.PendentesAsync("ana", ct)).Count == 0, "Assinatura, texto ou estado da entrega inválido.");
        Registrar("Uma cópia em Enviados e uma recebida. Assinatura e referências confirmadas por outras duas sessões IMAP.");

        var primeira = await independente.ResumoAsync(original.Chave, ct);
        var segunda = await independente.ResumoAsync(retorno, ct);
        var outra = await destino.ResumoAsync(original.Chave with { ContaId = "bia" }, ct);
        Conferir(outra.MessageId == original.MessageId && !outra.Etiquetas.Contains("urgente") &&
            primeira.Etiquetas.Contains("equipeA") && primeira.Etiquetas.Contains("urgente") &&
            !primeira.Etiquetas.Contains("equipeB") && segunda.Etiquetas.Contains("equipeB") &&
            !segunda.Etiquetas.Contains("equipeA") && !segunda.Etiquetas.Contains("urgente"),
            "O servidor não preservou as marcas explícitas ou o isolamento da outra conta.");
        var grupo = Conversas.Agrupar([primeira, enviada, segunda, mesmoAssunto, outra], central.Opcoes.Etiquetas)
            .Single(c => c.Contem(retorno));
        var marcas = grupo.Cartoes.Single(c => c.Mensagem.Chave == retorno).Marcas;
        Conferir(grupo.Cartoes.Count == 3 && marcas.Any(m => m.Etiqueta.Chave == "urgente" && m.Herdada) &&
            marcas.Any(m => m.Etiqueta.Chave == "equipeB" && !m.Herdada) && marcas.All(m => m.Etiqueta.Chave != "equipeA"),
            "A herança não corresponde ao responsável da resposta.");
        await pagina.PesquisarAsync("de:bia tem:anexo etiqueta:Urgente processo:3210/2026 arquivo:parecer.pdf");
        Conferir(Linhas().Single().Mensagem.Chave == original.Chave, "O filtro composto abriu outra mensagem.");
        Registrar("Busca composta e etiqueta herdada. Original, homônimo e outra conta intactos.");
        if (!reinicio)
        {
            int total = await ConferirDocumentosDoCorreioAsync(central, pagina, primeira, pasta, ct);
            await File.WriteAllBytesAsync(registro, JsonSerializer.SerializeToUtf8Bytes(new ReciboEnsaioEmail(
                original.Chave, retorno, id, token, total)), ct);
            Registrar($"Anexo PDF e imagem no visor, gravação, desfazer, edição preservada e {total} mensagens exportadas.");
        }
        await MudarModuloAsync(Modulo.Relatorios);
        Conferir(paginaEmail == null, "A área de leitura ficou carregada.");
        Registrar("Fluxo concluído em Relatórios, sem painel de E-mail retido.");
    }
}
