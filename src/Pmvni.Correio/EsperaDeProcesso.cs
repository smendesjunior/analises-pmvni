using System.Globalization;
using MimeKit;
using Pmvni.Revisao;

namespace Pmvni.Correio;

internal sealed record EsperaDeProcesso(PreferenciaConversa Vinculo, DateTimeOffset Envio, DateTimeOffset Vencimento)
{
    // A lista geral também mostra a idade do último pedido recebido. Isso não
    // cadastra uma pendência de processo nem dispara lembrete para o usuário.
    internal static DateTimeOffset? DesdeNaLista(Conversa conversa, Cartao alvo, Conta conta,
        PreferenciaConversa preferencia, FuncaoPasta pasta, string? enviados, DateTimeOffset agora,
        bool somenteAcompanhadas)
    {
        var mensagem = alvo.Mensagem;
        if (pasta is FuncaoPasta.Rascunhos or FuncaoPasta.Modelos or FuncaoPasta.Spam or FuncaoPasta.Lixeira ||
            mensagem.Chave.ContaId != conta.Id || mensagem.Rascunho || mensagem.Automatica) return null;

        bool Apta(DateTimeOffset data) => data > DateTimeOffset.UnixEpoch && data <= agora && data.Year != 9999;
        if (preferencia.EmEspera)
        {
            // Várias linhas de uma pesquisa podem pertencer à mesma conversa.
            // Uma espera marcada acompanha seu envio, inclusive se houver cópia.
            if (!somenteAcompanhadas && preferencia.Referencia is { } chave &&
                !alvo.Ocorrencias.Any(m => m.Chave == chave)) return null;
            var desde = preferencia.EnvioAutomatico ?? mensagem.Data;
            if (!Apta(desde)) return null;
            if (preferencia.EnvioAutomatico == null && alvo.Ocorrencias.Any(m => m.Respondida)) return null;
            foreach (var outro in conversa.Cartoes)
                if ((preferencia.EnvioAutomatico != null || !ReferenceEquals(outro, alvo)) &&
                    outro.Mensagem.Data >= desde && Resposta(conta, outro.Mensagem) &&
                    !outro.Saida(conta, enviados)) return null;
            return desde;
        }

        // A vista de prazos pode conter tarefas manuais que não aguardam resposta.
        if (somenteAcompanhadas || pasta == FuncaoPasta.Enviados || !Apta(mensagem.Data) ||
            alvo.Ocorrencias.Any(m => m.Respondida)) return null;
        // Os cartões são cronológicos. Uma resposta enviada encerra a contagem
        // e um novo pedido do remetente inicia outra, somente na linha mais recente.
        for (int i = conversa.Cartoes.Count - 1; i >= 0; i--)
        {
            var outro = conversa.Cartoes[i];
            if (ReferenceEquals(outro, alvo))
                return Resposta(conta, mensagem) && !alvo.Saida(conta, enviados) ? mensagem.Data : null;
            if (!outro.Mensagem.Rascunho && !outro.Mensagem.Automatica &&
                (outro.Saida(conta, enviados) || Resposta(conta, outro.Mensagem))) break;
        }
        return null;
    }

    // Só consulte um envio sem número se houver vínculo com uma espera automática.
    // A leitura do histórico ainda precisa confirmar o processo e o analista.
    internal static bool Candidato(Resumo mensagem, Conta conta, string pastaEnviados, Preferencias? opcoes = null) =>
        (AnexosDoCorreio.DoAssunto(mensagem.Assunto) != null || Vinculada(mensagem, opcoes)) &&
        EnvioValido(mensagem, conta, pastaEnviados, opcoes);

    static bool Vinculada(Resumo mensagem, Preferencias? opcoes)
    {
        if (opcoes == null || opcoes.Conversas.Length == 0) return false;
        if (mensagem.GmailThreadId is { } thread)
            return opcoes.Conversas.Any(p => p.PrazoAutomatico != null && p.Referencia?.ContaId == mensagem.Chave.ContaId &&
                p.GmailThreadId == thread);
        if (mensagem.Referencias.Length == 0 && string.IsNullOrEmpty(mensagem.EmRespostaA)) return false;
        var referencias = Conversas.Referencias(mensagem).ToHashSet();
        return opcoes.Conversas.Any(p => p.PrazoAutomatico != null && p.Referencia?.ContaId == mensagem.Chave.ContaId &&
            p.Vinculos != null && referencias.Overlaps(p.Vinculos));
    }

    static bool EnvioValido(Resumo mensagem, Conta conta, string pastaEnviados, Preferencias? opcoes)
    {
        if (mensagem.Chave.ContaId != conta.Id || mensagem.Chave.Pasta != pastaEnviados ||
            string.IsNullOrEmpty(pastaEnviados) || pastaEnviados.Equals("INBOX", StringComparison.OrdinalIgnoreCase) ||
            mensagem.Rascunho || mensagem.Automatica || mensagem.Data <= DateTimeOffset.UnixEpoch ||
            mensagem.Data.Year == 9999) return false;

        var id = Conversas.Id(mensagem.MessageId);
        if (mensagem.GmailThreadId is not > 0 && (id.Length is 0 or > 998 || id.Any(char.IsControl))) return false;
        // Remover um alias não altera a autoria do envio que já originou uma espera.
        // Uma mensagem qualquer copiada para Enviados não ganha essa autorização.
        bool Historico() => opcoes?.Conversas.Any(p => p.PrazoAutomatico != null &&
            p.Referencia?.ContaId == conta.Id && p.EnvioAutomatico == mensagem.Data &&
            (p.Referencia == mensagem.Chave || p.IdentidadeEnvio != null &&
                p.IdentidadeEnvio == Conversas.Impressao(mensagem))) == true;
        return MailboxAddress.TryParse(mensagem.De, out var de) && (conta.Minha(de.Address) || Historico()) &&
            !Aviso(de, mensagem.Assunto) && (TemTerceiro(mensagem.Para) || TemTerceiro(mensagem.Cc));

        bool TemTerceiro(string texto) => InternetAddressList.TryParse(texto, out var lista) &&
            lista.Mailboxes.Any(m => !string.IsNullOrEmpty(m.Domain) && !conta.Minha(m.Address));
    }

    internal static EsperaDeProcesso? Calcular(Conversa conversa, Conta conta, Preferencias opcoes, string pastaEnviados)
    {
        // Conversas.Agrupar já ordena e une cópias por IDs. Uma cópia da Entrada
        // pode estar em destaque mesmo quando a ocorrência de Enviados existe.
        Resumo? ultimo = null;
        var filtro = new Pesquisa(new()) { Analistas = opcoes.AnalistasDosProcessos };
        for (int i = conversa.Cartoes.Count - 1; i >= 0; i--)
        {
            var cartao = conversa.Cartoes[i];
            var envio = cartao.Ocorrencias.FirstOrDefault(m => m.Chave.Pasta == pastaEnviados);
            if (envio == null || !EnvioValido(envio, conta, pastaEnviados, opcoes))
            {
                if (Resposta(conta, cartao, pastaEnviados, opcoes)) return null;
                continue;
            }
            if (!filtro.Aceita(cartao)) return null;
            // Uma reiteração pode mudar o assunto. Só use sua data se houver
            // envio do processo na mesma conversa, sem resposta entre os dois.
            ultimo ??= envio;
            if (cartao.Processo == null) continue;
            var vinculo = PreferenciaConversa.Criar(conversa) with { Referencia = ultimo.Chave };
            return new(vinculo, ultimo.Data, CalendarioDoCorreio.Vencimento(ultimo.Data));
        }
        return null;
    }

    // Uma resposta externa também pode ter sido copiada para Enviados. Só
    // descarte a ocorrência recebida se a autoria da saída foi estabelecida.
    internal static bool Resposta(Conta conta, Cartao cartao, string pastaEnviados, Preferencias opcoes) =>
        cartao.Ocorrencias.Any(m => m.Chave.Pasta != pastaEnviados && Resposta(conta, m)) &&
        !cartao.Ocorrencias.Any(m => m.Chave.Pasta == pastaEnviados && EnvioValido(m, conta, pastaEnviados, opcoes));

    // O vínculo por referência ou thread é conferido por quem localiza a conversa.
    internal static bool Resposta(Conta conta, Resumo mensagem) =>
        mensagem.Chave.ContaId == conta.Id && !mensagem.Rascunho && !mensagem.Automatica &&
        (mensagem.Chave.Pasta.Equals("INBOX", StringComparison.OrdinalIgnoreCase) ||
            mensagem.Chave.Pasta != conta.Pastas.GetValueOrDefault(FuncaoPasta.Enviados)) &&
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
