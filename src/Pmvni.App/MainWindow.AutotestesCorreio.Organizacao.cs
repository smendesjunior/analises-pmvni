using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using MimeKit;
using Pmvni.Composicao.Web;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    async Task ConferirOrganizacaoCorreioAsync(PaginaCorreio pagina, CentralCorreio central, Resumo parecer,
        Func<string, Task> fotoAsync, string imagens, List<string> medidas, CancellationToken ct)
    {
        // Verifique as DUAS sessões antes de criar a primeira pasta. A central
        // processará todas as contas, inclusive as que não iniciaram o comando.
        if (!Autoteste.Ativo || LaboratorioEmail.CarregarSeAutoteste() is not { } lab ||
            Environment.GetEnvironmentVariable("PMVNI_CENARIOS")?.Split(',', StringSplitOptions.TrimEntries)
                .Contains("correio-visual") != true ||
            Environment.GetEnvironmentVariable("PMVNI_LAB_CORREIO") is not { } configuracao ||
            lab.Host != "127.0.0.1" || lab.Contas is not ["ana@laboratorio.invalid", "bia@laboratorio.invalid"] ||
            central.Opcoes.Contas.Length != 2)
            throw new InvalidOperationException("A organização exige as duas contas do laboratório visual.");
        var sessoes = new[] { central.Sessao("ana"), central.Sessao("bia") };
        foreach (var sessao in sessoes)
        {
            var c = sessao.Conta;
            if (!central.Opcoes.Contas.Any(ativa => ativa.Id == c.Id && ativa.Endereco == c.Endereco &&
                ativa.Imap == c.Imap && ativa.Smtp == c.Smtp) || !lab.Contas.Contains(c.Endereco) ||
                c.Endereco != c.Id + "@laboratorio.invalid" ||
                c.Imap.Host != lab.Host || c.Imap.Porta != lab.Imap || c.Imap.Usuario != c.Endereco ||
                c.Smtp.Host != lab.Host || c.Smtp.Porta != lab.Smtp || c.Smtp.Usuario != c.Endereco ||
                c.Identidades.Any(i => !i.Endereco.EndsWith("@laboratorio.invalid", StringComparison.Ordinal)))
                throw new InvalidOperationException("Sessão externa ao laboratório de organização.");
        }

        var inicial = await sessoes[0].BuscarAsync("INBOX", new(MessageId: "informe-0@laboratorio.invalid"), null, 1, ct);
        var antiga = inicial.Itens.SingleOrDefault(m => m.MessageId == "informe-0@laboratorio.invalid");
        if (antiga != null)
        {
            await sessoes[0].AlterarAsync(antiga.Chave, new(Lida: false, Adicionar: ["equipeA"]), ct);
            await pagina.ExecutarAsync(ComandosApp.CorreioAtualizar);
        }
        await pagina.ExecutarAsync(ComandosApp.CorreioEmail);
        await Task.Delay(300, ct);
        Raiz.UpdateLayout();
        var lateral = (Grid)pagina.FindName("Lateral");
        var area = (Grid)pagina.FindName("Paineis");
        var pastas = (ListView)pagina.FindName("Pastas");
        var abas = (TabView)pagina.FindName("Abas");
        var lista = (ListView)pagina.FindName("Lista");
        if (lateral.Visibility != Visibility.Visible || Math.Abs(lateral.ActualHeight - area.ActualHeight) > 2 ||
            pastas.ActualHeight < lateral.ActualHeight - 80 || pastas.ActualHeight <= 0)
            throw new InvalidOperationException("A lateral de pastas não aproveitou a altura da área de e-mail.");
        var alvo = pastas.Items.OfType<LinhaPastaEmail>().Single(p =>
            p.ContaId == "ana" && p.Etiqueta?.Chave == "equipeA");
        pastas.ScrollIntoView(alvo);
        var abertura = pagina.AbrirEtiquetaAsync(alvo);
        pagina.CancelarEmAndamento();
        await abertura;
        pagina.AplicarFiltro(new(Estrela: true));
        if (pagina.FindName("ListaVazia") is not TextBlock vazio || !vazio.Text.Contains("interrompida") ||
            !vazio.Text.Contains("Atualizar"))
            throw new InvalidOperationException("Alterar o filtro ocultou a interrupção da consulta de etiqueta.");
        pagina.AplicarFiltro(new());
        await pagina.ExecutarAsync(ComandosApp.CorreioAtualizar);
        medidas.Add("Consulta de etiqueta interrompida, filtro alterado e consulta retomada com Atualizar.");
        if (antiga != null)
        {
            if (pagina.FindName("Mais") is not Button { Visibility: Visibility.Collapsed } ||
                !lista.Items.OfType<LinhaMensagemEmail>().Any(l => l.Mensagem.Chave == antiga.Chave))
                throw new InvalidOperationException("A etiqueta não alcançou a primeira mensagem sem paginação manual.");
            async Task ConferirIndicadorAsync()
            {
                var total = lista.Items.OfType<LinhaMensagemEmail>().Count(l => !l.Mensagem.Lida);
                for (int tentativa = 0; tentativa < 150; tentativa++)
                {
                    if (pastas.SelectedItem is LinhaPastaEmail { Etiqueta.Chave: "equipeA" } atual &&
                        atual.Contagem == (total == 0 ? "" : total.ToString()) &&
                        atual.TemContagem == (total > 0 ? Visibility.Visible : Visibility.Collapsed))
                    {
                        medidas.Add($"Equipe A · {lista.Items.Count} resultados · mensagens não lidas no contador e na lista = {total}.");
                        return;
                    }
                    await Task.Delay(100, ct);
                }
                throw new InvalidOperationException($"A lateral não confirmou {total} mensagens não lidas da etiqueta.");
            }
            LinhaMensagemEmail ConferirRemetente(bool lida)
            {
                var item = lista.Items.OfType<LinhaMensagemEmail>().Single(l => l.Mensagem.Chave == antiga.Chave);
                lista.ScrollIntoView(item);
                lista.UpdateLayout();
                if (item.Mensagem.Lida != lida ||
                    lista.ContainerFromItem(item) is not ListViewItem { ContentTemplateRoot: Grid raiz } ||
                    raiz.FindName("AutorNaLista") is not TextBlock autor ||
                    autor.FontWeight.Weight != (lida ? Tipografia.PesoNormal : Tipografia.PesoForte).Weight)
                    throw new InvalidOperationException("O remetente da mesma mensagem precisa acompanhar a mudança de leitura.");
                return item;
            }
            await ConferirIndicadorAsync();
            await fotoAsync("etiqueta-nao-lidas");
            var antes = ConferirRemetente(lida: false);
            await pagina.AlterarAsync([antes.Mensagem], new(Lida: true));
            await ConferirIndicadorAsync();
            ConferirRemetente(lida: true);
        }
        await fotoAsync("etiqueta-claro");
        if (abas.SelectedItem is not TabViewItem { Tag: AbaEmail { EtiquetaExata: { ContaId: "ana", Chave: "equipeA" } } } ||
            pastas.SelectedItem is not LinhaPastaEmail { ContaId: "ana", Etiqueta.Chave: "equipeA" } ||
            !lista.Items.OfType<LinhaMensagemEmail>().Any(l => l.Conversa.Contem(parecer.Chave)) ||
            lista.Items.OfType<LinhaMensagemEmail>().Any(l => l.Mensagem.Chave.ContaId != "ana"))
            throw new InvalidOperationException("A etiqueta da lateral não abriu a consulta exata da primeira conta.");
        if (pastas.ContainerFromItem(pastas.SelectedItem) is not ListViewItem linha ||
            linha.ActualHeight < (central.Opcoes.Compacta ? 27 : 32) - 0.8)
            throw new InvalidOperationException("A etiqueta selecionada perdeu o espaçamento da barra lateral.");
        medidas.Add($"Lateral · {lateral.ActualHeight:0.#} DIP, pastas {pastas.ActualHeight:0.#} DIP · Equipe A, linha {linha.ActualHeight:0.#} DIP.");
        var marcada = lista.Items.OfType<LinhaMensagemEmail>().Single(l => l.Mensagem.Chave == parecer.Chave).Mensagem;
        var resposta = new Resumo(marcada.Chave with { Uid = uint.MaxValue - 1 }, "Resposta ao parecer",
            "origem@laboratorio.invalid", marcada.Data.AddMinutes(1))
        {
            MessageId = "chegada-etiqueta@laboratorio.invalid", EmRespostaA = marcada.MessageId, Lida = true, ModSeq = 1
        };
        var atualizar = pagina.ExecutarAsync(ComandosApp.CorreioAtualizar);
        pagina.Receber(marcada);
        pagina.Receber(resposta);
        await atualizar;
        var quantidade = lista.Items.Count;
        if (lista.Items.OfType<LinhaMensagemEmail>().Count(l => l.Mensagem.Chave == marcada.Chave) != 1 ||
            !lista.Items.OfType<LinhaMensagemEmail>().Any(l => l.Mensagem.Chave == resposta.Chave &&
                l.Alvo.Marcas.Any(m => m.Herdada && m.Etiqueta.Chave == "equipeA")))
            throw new InvalidOperationException("A consulta perdeu a resposta recebida durante a busca ou duplicou a origem.");
        pagina.Receber(resposta with { Estrela = true, ModSeq = 2 });
        pagina.Receber(resposta);
        pagina.Receber(resposta with { Chave = resposta.Chave with { ContaId = "bia" }, Etiquetas = ["equipeA"] });
        var chegada = resposta with { Chave = resposta.Chave with { Uid = uint.MaxValue },
            MessageId = "nova-etiqueta@laboratorio.invalid", EmRespostaA = "", Etiquetas = ["equipeA"] };
        pagina.Receber(chegada);
        if (lista.Items.Count != quantidade + 1 ||
            !lista.Items.OfType<LinhaMensagemEmail>().Single(l => l.Mensagem.Chave == resposta.Chave).Mensagem.Estrela ||
            !lista.Items.OfType<LinhaMensagemEmail>().Any(l => l.Mensagem.Chave == chegada.Chave))
            throw new InvalidOperationException("A etiqueta não distinguiu uma chegada nova de uma repetição ou de outra conta.");
        medidas.Add("Chegadas na etiqueta durante e depois da consulta, incluindo herança, repetição e isolamento por conta.");
        await pagina.FecharAbaAtualAsync();

        using var config = JsonDocument.Parse(await File.ReadAllBytesAsync(configuracao, ct));
        if (!config.RootElement.TryGetProperty("incremental", out var incremental) || incremental.ValueKind != JsonValueKind.True ||
            config.RootElement.GetProperty("gmail").GetBoolean() || parecer.Anexos.Length < 6)
        {
            medidas.Add("Organização não solicitada neste simulador. Use --visual --incremental sem Gmail.");
            return;
        }
        var etiquetas = pastas.Items.OfType<LinhaPastaEmail>().Select(l => l.Etiqueta).OfType<Etiqueta>().ToArray();
        if (etiquetas.Where(e => e.Chave == "Processos=20=C3=81rea=20TI").ToArray() is not
                [{ ContaId: "ana", Nome: "Processos Área TI", Tipo: TipoEtiqueta.Responsavel }] ||
            etiquetas.Where(e => e.Chave == "Equipe=20Norte").ToArray() is not
                [{ ContaId: "bia", Nome: "Equipe Norte", Tipo: TipoEtiqueta.Categoria }])
            throw new InvalidOperationException("A lateral perdeu ou misturou etiquetas anunciadas só pela Entrada.");
        medidas.Add("Etiquetas sem mensagens · uma por conta, sem duplicação.");
        const string nome = "PROCESSOS Equipe A";
        foreach (var sessao in sessoes)
            if ((await sessao.PastasAsync(ct)).Any(p => p.Nome == nome))
                throw new InvalidOperationException("O cenário de organização requer duas caixas novas.");
        var ids = new Dictionary<string, string>();
        foreach (var sessao in sessoes)
        {
            var conta = sessao.Conta;
            await sessao.CriarPastaAsync(null, nome, ct);
            await sessao.AssinarAsync(nome, true, ct);
            using var mensagem = new MimeMessage
            {
                MessageId = $"organizacao-{conta.Id}-{Guid.NewGuid():N}@laboratorio.invalid",
                Subject = "Organização por etiquetas",
                Body = new TextPart("plain") { Text = "Mensagem sintética para conferir a Entrada." }
            };
            mensagem.From.Add(new MailboxAddress("Laboratório", "origem@laboratorio.invalid"));
            mensagem.To.Add(new MailboxAddress(conta.Nome, conta.Endereco));
            ids.Add(conta.Id, mensagem.MessageId);
            var origem = await sessao.AnexarAsync(nome, mensagem, false, ct)
                ?? throw new InvalidOperationException("O simulador não confirmou a mensagem de origem.");
            await sessao.AlterarAsync(origem, new(Adicionar: ["urgente"]), ct);
        }
        var tarefa = pagina.OrganizarPorEtiquetasAsync("ana");
        var d = await EsperarDialogoAsync() ?? throw new InvalidOperationException("A prévia de organização não abriu.");
        try
        {
            await Task.Delay(500, ct);
            d.UpdateLayout();
            var fundo = NosDe(d).OfType<Border>().First(b => b.Name == "BackgroundElement");
            await CapturaXaml.CapturarXamlAsync(fundo, Path.Combine(imagens, "organizacao.png"));
            var exibidas = NosDe(d).OfType<Border>().Select(b => b.Tag).OfType<PastaOrganizacao>().ToArray();
            if (AutomationProperties.GetAutomationId(d) != "EmailPreviaOrganizacao" ||
                d.DefaultButton != ContentDialogButton.Close || exibidas.Length != 2 ||
                !sessoes.All(s => exibidas.Any(p => p.Conta.Id == s.Conta.Id && p.Pasta.Nome == nome &&
                    p.Etiqueta.Chave == "equipeA" && p.Quantidade == 1)))
                throw new InvalidOperationException("A prévia não mostrou as duas pastas sintéticas e as etiquetas esperadas.");
            var confirmar = NosDe(d).OfType<Button>().Single(b =>
                AutomationProperties.GetAutomationId(b) == "EmailConfirmarOrganizacao");
            if (!confirmar.IsEnabled) throw new InvalidOperationException("A prévia não liberou a confirmação com a lista visível.");
            ((IInvokeProvider)new ButtonAutomationPeer(confirmar)).Invoke();
            await tarefa.WaitAsync(TimeSpan.FromSeconds(45), ct);
        }
        finally { if (d.IsLoaded) d.Hide(); }
        foreach (var sessao in sessoes)
        {
            if ((await sessao.PastasAsync(ct)).Any(p => p.Nome == nome || p.Nome.StartsWith("PMVNI-recuperar-", StringComparison.Ordinal)))
                throw new InvalidOperationException("A pasta sintética permaneceu no servidor.");
            var entrada = await sessao.PaginaAsync("INBOX", null, 20, ct);
            var movida = entrada.Itens.SingleOrDefault(m => m.MessageId == ids[sessao.Conta.Id]);
            if (movida == null || !movida.Etiquetas.Contains("equipeA") || !movida.Etiquetas.Contains("urgente"))
                throw new InvalidOperationException("A mensagem não chegou à Entrada com as duas etiquetas.");
        }
        medidas.Add("Organização · duas pastas removidas, duas mensagens na Entrada com Equipe A e Urgente.");
    }
}
