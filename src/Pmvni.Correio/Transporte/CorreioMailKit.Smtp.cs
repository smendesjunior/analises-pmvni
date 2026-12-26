using MailKit;
using MailKit.Net.Smtp;
using MimeKit;

namespace Pmvni.Correio.Transporte;

public sealed partial class CorreioMailKit
{
    internal Action<Conta, string, FuncaoPasta>? ConferirIdentidade { private get; set; }

    sealed class ClienteSmtp(long? limite) : SmtpClient
    {
        protected override async Task<long> GetSizeAsync(FormatOptions opcoes, MimeMessage mensagem, CancellationToken ct)
        {
            // O MailKit mede depois de preparar o MIME para as capacidades reais, antes do MAIL FROM.
            var bytes = await base.GetSizeAsync(opcoes, mensagem, ct).ConfigureAwait(false);
            if ((MaxSize > 0 && bytes > MaxSize) || (limite > 0 && bytes > limite))
                throw new InvalidOperationException("A mensagem ultrapassa o limite de tamanho da conta ou do servidor.");
            return bytes;
        }
    }

    sealed class Transferencia(IProgress<double>? observador) : ITransferProgress
    {
        int _ultimo = -1;
        public void Report(long bytesTransferred) { }
        public void Report(long bytesTransferred, long totalSize)
        {
            if (observador is null || totalSize <= 0) return;
            int percentual = (int)Math.Clamp(100.0 * bytesTransferred / totalSize, 0, 100);
            if (percentual <= _ultimo) return;
            _ultimo = percentual;
            observador.Report(percentual / 100.0);
        }
    }

    sealed class PedidoSmtp(MimeMessage mensagem, MailboxAddress de, MailboxAddress[] para)
        : SmtpSendRequest(mensagem, de, para)
    {
        public bool Iniciou { get; private set; }
        public SendResult? Confirmacao { get; private set; }
        public List<string> Recusados { get; } = [];

        // RCPT TO aceito não implica aceite da mensagem. O servidor ainda pode rejeitar DATA.
        public override void OnRecipientNotAccepted(MailboxAddress recipient, SmtpResponse response) =>
            Recusados.Add(recipient.Address);

        public override void OnStarted(IMailTransport transport) => Iniciou = true;
        public override void OnCompleted(IMailTransport transport, SendResult result) => Confirmacao = result;
    }

    async Task<T> NoSmtpAsync<T>(Func<ClienteSmtp, CancellationToken, Task<T>> operacao, CancellationToken ct)
    {
        using var vida = CancellationTokenSource.CreateLinkedTokenSource(ct, _vida.Token);
        await _smtp.WaitAsync(vida.Token).ConfigureAwait(false);
        try
        {
            using var prazo = CancellationTokenSource.CreateLinkedTokenSource(vida.Token);
            prazo.CancelAfter(TimeSpan.FromMinutes(30));
            using var cliente = new ClienteSmtp(Conta.LimiteBytes);
            try
            {
                await AutenticarAsync(cliente, smtp: true, prazo.Token).ConfigureAwait(false);
                return await operacao(cliente, prazo.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                vida.Token.ThrowIfCancellationRequested();
                var erro = Traduzir(ex);
                if (ReferenceEquals(erro, ex)) throw;
                throw erro;
            }
            finally { await DesconectarAsync(cliente).ConfigureAwait(false); }
        }
        finally { _smtp.Release(); }
    }

    internal static FormatOptions OpcoesDeEnvio()
    {
        var opcoes = FormatOptions.Default.Clone();
        opcoes.HiddenHeaders.Add(HeaderId.Bcc);
        opcoes.HiddenHeaders.Add(HeaderId.ResentBcc);
        return opcoes;
    }

    public async Task<ReciboSmtp> EnviarAsync(MimeMessage mensagem, IProgress<double>? progresso, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(mensagem);
        if (string.IsNullOrWhiteSpace(mensagem.MessageId))
            throw new ArgumentException("O envio precisa de um Message-ID estável.");
        var remetentes = mensagem.From.Mailboxes.ToArray();
        if (remetentes.Length != 1 || !Conta.Minha(remetentes[0].Address) ||
            (mensagem.Sender is not null && !Conta.Minha(mensagem.Sender.Address)))
            throw new ArgumentException("Escolha uma identidade da conta remetente.");
        ConferirIdentidade?.Invoke(Conta, remetentes[0].Address, FuncaoPasta.Enviados);
        if (mensagem.Sender != null) ConferirIdentidade?.Invoke(Conta, mensagem.Sender.Address, FuncaoPasta.Enviados);
        var destinatarios = mensagem.To.Mailboxes.Concat(mensagem.Cc.Mailboxes).Concat(mensagem.Bcc.Mailboxes)
            .DistinctBy(x => x.Address, StringComparer.OrdinalIgnoreCase).ToArray();
        if (destinatarios.Length == 0 || (_certificadoDeTeste is not null && destinatarios.Any(x => !Ficticio(x.Address))))
            throw new ArgumentException("Confira os destinatários do envio.");
        var pedido = new PedidoSmtp(mensagem, mensagem.Sender ?? remetentes[0], destinatarios)
        {
            // Garante a medição mesmo se a extensão SIZE estiver ausente.
            TransferProgress = new Transferencia(progresso)
        };
        try
        {
            var recibo = await NoSmtpAsync((cliente, token) =>
            {
                if (mensagem.Headers.Contains(HeaderId.ReturnReceiptTo) && cliente.Capabilities.Contains(SmtpCapability.Dsn))
                {
                    pedido.DeliveryStatusNotifications = DeliveryStatusNotification.Success |
                        DeliveryStatusNotification.Failure | DeliveryStatusNotification.Delay;
                    pedido.DeliveryStatusNotificationType = DeliveryStatusNotificationType.HeadersOnly;
                }
                return cliente.SendAsync(OpcoesDeEnvio(), pedido, token);
            }, ct).ConfigureAwait(false);
            return Confirmado(recibo);
        }
        catch (Exception ex)
        {
            if (pedido.Confirmacao is not null) return Confirmado(pedido.Confirmacao);
            if (pedido.Iniciou && ex is not RecusaExplicita)
                return new ReciboSmtp(AceiteSmtp.Incerto, [], [.. pedido.Recusados]) { Detalhe = "Envio a confirmar" };
            if (ex is OperationCanceledException) throw;
            return new ReciboSmtp(AceiteSmtp.Recusado, [], [.. pedido.Recusados])
            {
                Detalhe = ex is InvalidOperationException or TimeoutException or IOException
                    ? ex.Message : "O servidor não aceitou a mensagem. Revise a conta e os destinatários."
            };
        }

        static ReciboSmtp Confirmado(SendResult resultado) => new(
            resultado.RejectedRecipients.Count == 0 ? AceiteSmtp.Aceito : AceiteSmtp.Parcial,
            resultado.AcceptedRecipients.Select(x => x.Address).ToArray(),
            resultado.RejectedRecipients.Select(x => x.Address).ToArray());
    }

    sealed class RecusaExplicita() : InvalidOperationException("O servidor SMTP recusou a mensagem.");
}
