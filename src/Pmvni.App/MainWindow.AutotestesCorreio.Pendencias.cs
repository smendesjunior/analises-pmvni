using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using MimeKit;
using Pmvni.Composicao.Web;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // O servidor local recusa um RCPT e encerra a conexão após receber DATA.
    // A outra conta confirma o recebimento antes de qualquer decisão manual.
    async Task ConferirPendenciaCorreioAsync(bool reinicio)
    {
        var lab = LaboratorioEmail.CarregarSeAutoteste() ?? throw new InvalidOperationException("Laboratório ausente.");
        var ct = vidaCorreio.Token;
        var pasta = Directory.CreateDirectory(Path.Combine(PastaDados.Raiz, "pendencias")).FullName;
        await MudarModuloAsync(Modulo.Correio);
        var pagina = await AguardarPaginaAsync();
        var central = await CentralAsync();
        var entrega = central.Entrega;
        const string remetente = "ana", id = "conferencia-parcial@laboratorio.invalid";
        const string rejeitado = "recusado@laboratorio.invalid";
        await using var origem = lab.Criar(central.Sessao(remetente).Conta);
        await using var destino = lab.Criar(central.Sessao("bia").Conta);
        if (origem.Conta.Endereco != lab.Contas[0] || destino.Conta.Endereco != lab.Contas[1] ||
            navegacaoEmail.ContaId != remetente || central.Ativas.Count() != 2)
            throw new InvalidOperationException("As duas contas precisam ser as do laboratório.");

        if (!reinicio)
        {
            if ((await entrega.PendentesAsync(remetente, ct)).Count != 0 ||
                await destino.ProcurarMessageIdAsync("INBOX", id, ct) != null ||
                await origem.ProcurarMessageIdAsync("Sent", id, ct) != null)
                throw new InvalidOperationException("O ensaio de envio precisa de uma sessão nova.");
            using var mensagem = new MimeMessage
            {
                MessageId = id, Subject = "Conferência de entrega · INDEFINIDO", Date = DateTimeOffset.Now,
                Body = new TextPart("plain") { Text = "Parecer de teste para dois destinatários fictícios." }
            };
            mensagem.From.Add(MailboxAddress.Parse(lab.Contas[0]));
            mensagem.To.Add(MailboxAddress.Parse(lab.Contas[1]));
            mensagem.Cc.Add(MailboxAddress.Parse(rejeitado));
            var rascunho = await entrega.SalvarRascunhoAsync(remetente, mensagem, null, 1, ct);
            var resultado = await entrega.EnviarAsync(remetente, mensagem, rascunho, null, ct);
            var pendente = (await entrega.PendentesAsync(remetente, ct)).Single();
            if (resultado.Estado != EstadoEnvio.AConfirmar || pendente.Aceite != AceiteSmtp.Incerto ||
                pendente.Recusados is not [rejeitado] || pendente.Rascunho != rascunho ||
                await destino.ProcurarMessageIdAsync("INBOX", id, ct) == null ||
                await origem.ProcurarMessageIdAsync("Sent", id, ct) != null)
                throw new InvalidOperationException("Não se confirmou a interrupção depois do envio parcial.");

            await RevisarAsync(false);
            if ((await entrega.PendentesAsync(remetente, ct)).Single().Aceite != AceiteSmtp.Incerto ||
                await origem.ProcurarMessageIdAsync("Sent", id, ct) != null)
                throw new InvalidOperationException("Cancelar a conferência não pode alterar o resultado.");
            await RevisarAsync(true);
        }

        var atual = (await entrega.PendentesAsync(remetente, ct)).Single();
        var recebidas = await destino.BuscarAsync("INBOX", new(MessageId: id), null, 10, ct);
        var enviadas = await origem.BuscarAsync("Sent", new(MessageId: id), null, 10, ct);
        using var recuperacao = await entrega.LerPendenteAsync(remetente, id, ct);
        if (atual.Id != id || atual.Aceite != AceiteSmtp.Parcial || !atual.CopiaConfirmada ||
            !atual.ConfirmadoManualmente || atual.Recusados is not [rejeitado] ||
            recuperacao?.MessageId != id || atual.Rascunho is not { } chave ||
            !(await origem.ResumoAsync(chave, ct)).Rascunho || recebidas.Itens.Count != 1 ||
            enviadas.Itens.Count != 1 || recebidas.HaMais || enviadas.HaMais)
            throw new InvalidOperationException("A confirmação precisa preservar a pendência e o rascunho, sem repetir a entrega.");
        await File.WriteAllTextAsync(Path.Combine(pasta, reinicio ? "reinicio.txt" : "conferencia.txt"),
            "Recebida uma vez. Uma cópia em Enviados. Recusa, rascunho e recuperação parcial preservados.", ct);

        async Task RevisarAsync(bool registrar)
        {
            var tarefa = pagina.ExecutarAsync("correio.pendencias");
            foreach (var (botao, foto) in new[] { ("Revisar", "pendencias"), ("Conferir", "revisao"),
                ("Recebido", "escolha"), ("Registrar cópia", "confirmacao") })
            {
                ContentDialog? dialogo = null;
                for (int i = 0; i < 200 && !tarefa.IsCompleted; i++)
                {
                    await Task.Delay(60, ct);
                    dialogo = VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot)
                        .Select(p => p.Child).OfType<ContentDialog>().FirstOrDefault(d => d.PrimaryButtonText == botao && d.IsLoaded);
                    if (dialogo != null) break;
                }
                if (dialogo == null)
                {
                    if (tarefa.IsCompleted) await tarefa;
                    throw new InvalidOperationException($"Faltou a etapa de conferência {botao}.");
                }
                await Task.Delay(310, ct);
                dialogo.UpdateLayout();
                if (registrar) await CapturaXaml.CapturarXamlAsync(dialogo, Path.Combine(pasta, foto + ".png"));
                if (foto is "revisao" or "escolha" && !NosDe(dialogo).OfType<TextBlock>().Any(t => t.Text.Contains("recusou") && t.Text.Contains(rejeitado)))
                    throw new InvalidOperationException("A revisão precisa indicar as recusas antes de oferecer a confirmação.");
                if (foto == "confirmacao")
                {
                    if (!NosDe(dialogo).OfType<TextBlock>().Any(t => t.Text.Contains(rejeitado) && t.Text.Contains("rascunho")))
                        throw new InvalidOperationException("Falta identificar a recusa e o destino do rascunho.");
                    if (!registrar) { dialogo.Hide(); break; }
                }
                var primario = NosDe(dialogo).OfType<Button>().First(b => b.Name == "PrimaryButton");
                if (!primario.IsEnabled) throw new InvalidOperationException($"Comando indisponível em {botao}.");
                ((IInvokeProvider)new ButtonAutomationPeer(primario)).Invoke();
            }
            await tarefa.WaitAsync(TimeSpan.FromSeconds(25), ct);
        }
    }
}
