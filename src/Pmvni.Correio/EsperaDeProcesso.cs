using System.Globalization;
using MimeKit;
using Pmvni.Revisao;

namespace Pmvni.Correio;

internal sealed record EsperaDeProcesso(PreferenciaConversa Vinculo, DateTimeOffset Envio, DateTimeOffset Vencimento)
{
    // As etiquetas podem estar só em mensagens anteriores da conversa.
    internal static bool Candidato(Resumo mensagem, Conta conta, string pastaEnviados)
    {
        if (mensagem.Chave.ContaId != conta.Id || mensagem.Chave.Pasta != pastaEnviados ||
            string.IsNullOrEmpty(pastaEnviados) || pastaEnviados.Equals("INBOX", StringComparison.OrdinalIgnoreCase) ||
            mensagem.Rascunho || mensagem.Automatica || mensagem.Data <= DateTimeOffset.UnixEpoch ||
            mensagem.Data.Year == 9999 || AnexosDoCorreio.DoAssunto(mensagem.Assunto) == null) return false;

        var id = Conversas.Id(mensagem.MessageId);
        if (mensagem.GmailThreadId is not > 0 && (id.Length is 0 or > 998 || id.Any(char.IsControl))) return false;
        return MailboxAddress.TryParse(mensagem.De, out var de) && conta.Minha(de.Address) &&
            !Aviso(de, mensagem.Assunto) && (TemTerceiro(mensagem.Para) || TemTerceiro(mensagem.Cc));

        bool TemTerceiro(string texto) => InternetAddressList.TryParse(texto, out var lista) &&
            lista.Mailboxes.Any(m => !string.IsNullOrEmpty(m.Domain) && !conta.Minha(m.Address));
    }

    internal static EsperaDeProcesso? Calcular(Conversa conversa, Conta conta, Preferencias opcoes, string pastaEnviados)
    {
        // Conversas.Agrupar já ordena e une cópias por IDs. Uma cópia da Entrada
        // pode estar em destaque mesmo quando a ocorrência de Enviados existe.
        for (int i = conversa.Cartoes.Count - 1; i >= 0; i--)
        {
            var cartao = conversa.Cartoes[i];
            var envio = cartao.Ocorrencias.FirstOrDefault(m => m.Chave.Pasta == pastaEnviados);
            if (envio == null)
            {
                if (Resposta(conta, cartao.Mensagem)) return null;
                continue;
            }
            if (!Candidato(envio, conta, pastaEnviados)) continue;
            var filtro = new Pesquisa(new(), Processo: "*") { Analistas = opcoes.AnalistasDosProcessos };
            if (!filtro.Aceita(cartao)) return null;
            var vinculo = PreferenciaConversa.Criar(conversa) with { Referencia = envio.Chave };
            return new(vinculo, envio.Data, CalendarioDoCorreio.Vencimento(envio.Data));
        }
        return null;
    }

    // O vínculo por referência ou thread é conferido por quem localiza a conversa.
    internal static bool Resposta(Conta conta, Resumo mensagem) =>
        mensagem.Chave.ContaId == conta.Id && !mensagem.Rascunho && !mensagem.Automatica &&
        MailboxAddress.TryParse(mensagem.De, out var de) && !string.IsNullOrEmpty(de.Domain) &&
        !conta.Minha(de.Address) && !Aviso(de, mensagem.Assunto);

    static readonly string[] prefixosAutomaticos = ["Resposta automática", "Automatic reply", "Auto-reply",
        "Out of office", "Fora do escritório", "Delivery status notification", "Undeliverable:",
        "Confirmação de leitura", "Read receipt"];

    static bool Aviso(MailboxAddress de, string assunto)
    {
        if (de.LocalPart.Split('+', 2)[0].ToLowerInvariant() is "mailer-daemon" or "postmaster" or
            "no-reply" or "noreply" or "nao-responda" or "naoresponda") return true;
        var comparador = CultureInfo.GetCultureInfo("pt-BR").CompareInfo;
        var texto = assunto.TrimStart();
        return prefixosAutomaticos.Any(p => comparador.IsPrefix(texto, p,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace));
    }
}
