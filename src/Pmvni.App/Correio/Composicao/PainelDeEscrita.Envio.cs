using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;
using Pmvni.Correio.Composicao;

namespace Pmvni.App.Correio.Composicao;

public sealed partial class PainelDeEscrita
{
    CancellationToken IniciarOperacao(string titulo, CancellationToken cancelamento = default)
    {
        if (operacao != null) throw new AvisoComposicao("Aguarde a operação em andamento.");
        operacao = CancellationTokenSource.CreateLinkedTokenSource(vida.Token, cancelamento);
        Habilitar(false);
        Aviso.IsOpen = false;
        Situacao.Text = titulo;
        Rodape.Visibility = Progresso.Visibility = Cancelar.Visibility = Visibility.Visible;
        Cancelar.Content = "Cancelar";
        Cancelar.IsEnabled = true;
        Progresso.Value = 0;
        Progresso.IsIndeterminate = true;
        Dimensionar();
        return operacao.Token;
    }

    void FinalizarOperacao()
    {
        operacao?.Dispose();
        operacao = null;
        if (encerrado) return;
        Progresso.IsIndeterminate = false;
        Progresso.Visibility = Cancelar.Visibility = Visibility.Collapsed;
        Habilitar(!sessao.Bloqueada);
        AtualizarRodape();
    }

    void Habilitar(bool habilitar)
    {
        Campos.IsEnabled = Comandos.IsEnabled = Formatacao.IsEnabled = Anexos.IsEnabled = habilitar;
        Corpo.IsReadOnly = !habilitar;
        Enviar.IsEnabled = Agendar.IsEnabled = Expandir.IsEnabled = Citacao.IsEnabled = habilitar;
        if (habilitar) EstadoDaFormatacao();
    }

    // O RichEdit entrega TextChanged de forma assíncrona, inclusive ao
    // aplicar apenas formatação. Deixe os eventos pendentes atualizarem a
    // revisão antes de gravar ou montar a mensagem, sem atrasos fixos.
    Task AguardarEdicaoAsync(CancellationToken ct)
    {
        var pronto = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            () => pronto.TrySetResult()))
            throw new AvisoComposicao("Não foi possível conferir o texto. Mantenha o rascunho aberto.");
        return pronto.Task.WaitAsync(ct);
    }

    Task SalvarAsync() => GravarAsync(modelo: false);

    async Task GravarAsync(bool modelo)
    {
        if (encerrado || Ocupado || sessao.Bloqueada) return;
        var ct = IniciarOperacao(modelo ? "Salvando o modelo no servidor…" : "Salvando no servidor…");
        try
        {
            await AguardarEdicaoAsync(ct);
            if (encerrado) return;
            if (modelo) await sessao.SalvarModeloAsync(ct);
            else if (!await sessao.SalvarAsync(ct)) Avisar(sessao.Situacao);
        }
        finally { FinalizarOperacao(); }
    }

    async Task DescartarAsync()
    {
        if (Ocupado || sessao.Bloqueada) return;
        string local = Edicao.Rascunho != null ? "O rascunho também será excluído do servidor." : "As alterações serão perdidas.";
        if (await PerguntarAsync("Descartar este rascunho?", local, "Descartar", "Voltar à edição") != ContentDialogResult.Primary) return;
        var ct = IniciarOperacao("Descartando rascunho…");
        try { await sessao.DescartarAsync(ct); }
        finally { FinalizarOperacao(); }
        await dono.FecharAsync(sessao, concluida: true);
    }

    // O último TextChanged pode ser a única indicação de que há um rascunho.
    // Aguarde com o painel ainda conectado, sem aceitar outro comando nesse intervalo.
    internal async Task<bool> ConferirSaidaAsync()
    {
        if (encerrado || Ocupado) return false;
        if (sessao.Bloqueada) return true;
        confirmando = true;
        try
        {
            Habilitar(false);
            await AguardarEdicaoAsync(vida.Token);
            return !encerrado;
        }
        catch (AvisoComposicao aviso)
        {
            Avisar(aviso.Message);
            return false;
        }
        finally
        {
            confirmando = false;
            if (!encerrado) Habilitar(!sessao.Bloqueada);
        }
    }

    internal async Task<bool> PodeFecharAsync()
    {
        if (Ocupado)
        {
            Avisar(sessao.Agendado != null ? "Cancele o agendamento antes de fechar a janela." :
                "Aguarde ou cancele a operação antes de fechar.");
            return false;
        }
        if (!await ConferirSaidaAsync()) return false;
        if (sessao.Bloqueada || !sessao.Alterada) return true;
        var titulo = string.IsNullOrWhiteSpace(Edicao.Assunto) ? "Mensagem sem assunto" : Edicao.Assunto;
        var resultado = await PerguntarAsync("Salvar o rascunho?", titulo + "\n" + Edicao.Conta.Endereco +
            "\n\nDescartar também exclui o rascunho desta mensagem no servidor.",
            "Salvar", "Voltar", "Descartar");
        switch (resultado)
        {
            case ContentDialogResult.None:
                return false;
            case ContentDialogResult.Secondary:
                var ct = IniciarOperacao("Descartando rascunho…");
                try { await sessao.DescartarAsync(ct); return true; }
                finally { FinalizarOperacao(); }
            default:
                await SalvarAsync();
                if (!sessao.Alterada) return true;
                if (!sessao.Protegida) return false;
                return await PerguntarAsync("Manter rascunho pendente?", "O servidor não confirmou esta versão. " +
                    "O Editor guardou uma recuperação protegida neste computador. Abra Rascunhos pendentes para concluir o salvamento.",
                    "Manter e fechar", "Voltar à edição") == ContentDialogResult.Primary;
        }
    }

    async Task<DateTimeOffset?> EscolherHorarioAsync()
    {
        var sugestao = DateTimeOffset.Now.AddHours(1);
        var data = new CalendarDatePicker { Header = "Data", Date = sugestao, MinDate = DateTimeOffset.Now.Date,
            HorizontalAlignment = HorizontalAlignment.Stretch };
        var hora = new TimePicker { Header = "Hora", ClockIdentifier = "24HourClock", Time = sugestao.TimeOfDay,
            HorizontalAlignment = HorizontalAlignment.Stretch };
        var painel = new StackPanel { Spacing = 10, Children = { data, hora, Texto(TimeZoneInfo.Local.DisplayName),
            Texto("Mantenha o Editor e a janela de escrita abertos, com conexão à internet. Pode minimizar a janela. Se o horário passar durante uma interrupção, revise antes de enviar.") } };
        if (await PerguntarAsync("Agendar envio", painel, "Continuar") != ContentDialogResult.Primary || data.Date == null) return null;
        var prazo = SessaoDeEscrita.ConverterHorario(data.Date.Value.Date.Add(hora.Time), TimeZoneInfo.Local);
        if (prazo <= DateTimeOffset.Now) throw new AvisoComposicao("Escolha um horário futuro.");
        return prazo;
    }

    async Task<bool> RevisarAsync(Enderecamento enderecos, DateTimeOffset? prazo, bool solicitarCopia)
    {
        List<string> lembretes = [];
        if (string.IsNullOrWhiteSpace(Edicao.Assunto)) lembretes.Add("A mensagem está sem assunto.");
        if (preferencias.AvisarAnexo && !Edicao.TemAnexo &&
            Enderecamento.MencionaAnexo(Edicao.Assunto + "\n" + Edicao.Corpo.Texto))
            lembretes.Add("O texto menciona um anexo, mas nenhum arquivo foi anexado.");
        if (preferencias.RevisarExternos)
        {
            var externos = enderecos.Externos(Edicao.Conta, out var dominio);
            if (externos.Length > 0)
                lembretes.Add((dominio == null
                    ? "Não foi possível conferir o domínio da conta. Revise todos os destinatários."
                    : $"Confira os endereços fora do domínio da conta (@{dominio}).") + "\n" + string.Join('\n', externos));
        }
        if (prazo is { } agendado)
            lembretes.Add($"Envio em {agendado:dd/MM/yyyy HH:mm zzz} · {TimeZoneInfo.Local.DisplayName}\nMantenha o Editor aberto e conectado.");
        if (prazo != null && Edicao.UsaOpenPgp && (Edicao.Assinar || Edicao.Criptografar))
            lembretes.Add("Confirme o uso da chave OpenPGP na janela de escrita no horário agendado. Sem confirmação, o envio ficará pendente.");
        if (solicitarCopia)
            lembretes.Add("O Editor vai conferir Enviados e salvar uma cópia se ela ainda não existir. O rascunho só sai depois da confirmação.");
        if (lembretes.Count == 0) return true;
        var detalhe = Texto($"De {Edicao.Identidade.Endereco}\n\n" + string.Join("\n\n", lembretes));
        return await PerguntarAsync("Revisar mensagem", new ScrollViewer { Content = detalhe, MaxHeight = 390 },
            prazo.HasValue ? "Agendar" : solicitarCopia ? "Enviar e salvar" : "Enviar", "Voltar à edição") == ContentDialogResult.Primary;
    }

    async Task<ResultadoEnvio?> EnviarMensagemAsync(bool agendar, CancellationToken cancelamento = default)
    {
        if (Ocupado || encerrado || sessao.Bloqueada) return null;
        confirmando = true;
        try
        {
            await AguardarEdicaoAsync(cancelamento);
            if (encerrado || sessao.Bloqueada) return null;
            Capturar();
            var enderecos = Edicao.Conferir();
            DateTimeOffset? prazo = agendar ? await EscolherHorarioAsync() : null;
            if (agendar && !prazo.HasValue) return null;
            bool solicitarCopia = Edicao.Conta.Copia == CopiaEnviados.Confirmar && Servicos.EnviarComCopiaAsync != null;
            if (!await RevisarAsync(enderecos, prazo, solicitarCopia)) return null;
            if (agendar && emLinha) await dono.ExpandirAsync(sessao);
            var ct = IniciarOperacao("Preparando envio…", cancelamento);
            ResultadoEnvio resultado;
            try
            {
                var progresso = new Progress<ProgressoDeEnvio>(p =>
                {
                    if (encerrado || operacao == null || operacao.Token != ct) return;
                    Progresso.IsIndeterminate = p.Etapa is EtapaEnvio.Preparando or EtapaEnvio.Finalizando;
                    Progresso.Value = p.Fracao;
                    Cancelar.IsEnabled = p.Etapa != EtapaEnvio.Finalizando;
                    Cancelar.Content = p.Etapa == EtapaEnvio.Aguardando ? (agendar ? "Cancelar agendamento" : "Desfazer envio") : "Cancelar";
                    Situacao.Text = p.Etapa switch
                    {
                        EtapaEnvio.Aguardando when prazo.HasValue => $"Agendado para {prazo:dd/MM/yyyy HH:mm zzz} · mantenha o Editor aberto",
                        EtapaEnvio.Aguardando => $"O envio começa em {p.Segundos} s",
                        EtapaEnvio.Transmitindo => $"Enviando… {p.Fracao:P0}",
                        EtapaEnvio.Finalizando => "Conferindo a entrega e a cópia em Enviados…",
                        _ => "Preparando envio…"
                    };
                });
                resultado = await sessao.EnviarAsync(preferencias.Atraso, prazo, progresso, ct,
                    (pedido, token) => AutorizacaoOpenPgp.PedirAsync(XamlRoot, pedido, token), solicitarCopia);
            }
            finally { FinalizarOperacao(); }

            if (resultado.Estado == EstadoEnvio.Concluido)
            {
                Servicos.Avisar(resultado.Mensagem);
                await dono.FecharAsync(sessao, concluida: true);
                return resultado;
            }
            string detalhe = resultado.Recusados.Length == 0 ? "" : "\nRecusados\n" + string.Join('\n', resultado.Recusados);
            if (resultado.Estado == EstadoEnvio.CopiaPendente)
                detalhe += " A mensagem já foi aceita. Em Arquivo › Pendências, confira a cópia sem reenviar.";
            Avisar(resultado.Mensagem + detalhe, resultado.Estado == EstadoEnvio.Recusado ? InfoBarSeverity.Error : InfoBarSeverity.Warning);
            if (sessao.Bloqueada) Servicos.Avisar(resultado.Mensagem);
            return resultado;
        }
        finally { confirmando = false; }
    }
}
