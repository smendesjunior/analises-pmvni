using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    IReadOnlyList<RetornoOperacao>? desfazer;
    // O IDLE usa a fila do transporte. Esta seção cobre também o intervalo entre conferir o alvo
    // e aplicar a alteração, para que a leitura automática não invalide uma etiqueta em andamento.
    readonly SemaphoreSlim gravacoes = new(1, 1);

    Task ModificarAsync(Func<CancellationToken, Task> acao) => TrabalharAsync(async ct =>
    {
        await gravacoes.WaitAsync(ct);
        try { await acao(ct); }
        finally { gravacoes.Release(); }
    });
    Operacoes Operador => new(central.Sessao);
    internal async Task NaConversaInteiraAsync(Resumo origem, Func<Resumo[], Task> aplicar)
    {
        // Uma linha de busca ou a primeira etapa da leitura podem conter só parte
        // da conversa. Delimite o lote no servidor antes da confirmação do usuário.
        var contexto = aba;
        var rota = transicao;
        Resumo[]? mensagens = null;
        await TrabalharAsync(async ct =>
        {
            var atual = await ConferirAsync(origem, ct);
            var remoto = Sessao(atual.Chave);
            var historico = await Buscador.HistoricoAsync(remoto, atual, await remoto.PastasAsync(ct), ct,
                verificarTodaConversa: true);
            ct.ThrowIfCancellationRequested();
            if (!Ativa || rota != transicao || !ReferenceEquals(aba, contexto)) return;
            if (historico.Parcial)
            {
                Informar("Histórico parcial. Atualize a conversa antes de alterar as mensagens em conjunto.", InfoBarSeverity.Warning);
                return;
            }
            var grupo = Conversas.Agrupar(historico.Itens, Opcoes.Etiquetas, atual.Chave, referencias: Opcoes.ReferenciasEtiquetas).Single(c => c.Contem(atual.Chave));
            mensagens = grupo.Cartoes.Select(c => c.Mensagem).ToArray();
        });
        if (Ativa && mensagens is { Length: > 0 } && rota == transicao && ReferenceEquals(aba, contexto))
            await aplicar(mensagens);
    }

    Task<Resumo> ConferirAsync(Resumo antes, CancellationToken ct) => Operador.ConferirAsync(antes, ct);

    internal Task AlterarAsync(IReadOnlyList<Resumo> mensagens, Alteracao alteracao, bool revisada = false) =>
        ModificarAsync(async ct =>
        {
            if (mensagens.Count > 1 && !revisada && !await ConfirmarAsync("Atualizar as mensagens?",
                $"{mensagens.Count} mensagens selecionadas. As marcas serão alteradas no servidor.", "Aplicar")) return;
            var resultado = await Operador.AlterarAsync(mensagens, alteracao, ct);
            await ExibirResultadoAsync(resultado);
        });

    Task DesfazerAsync() => ModificarAsync(async ct =>
    {
        var anterior = desfazer;
        if (anterior == null) return;
        desfazer = null;
        var resultado = await Operador.DesfazerAsync(anterior, ct);
        await ExibirResultadoAsync(resultado, desfazendo: true);
        if (resultado.Removidas.Count > 0 && resultado.Falhas.Count == 0) await AtualizarAsync();
    });

    async Task ExibirResultadoAsync(BalancoOperacao resultado, bool desfazendo = false, bool sincronizando = false)
    {
        if (!Ativa) return;
        var removidas = resultado.Removidas.ToHashSet();
        var confirmadas = resultado.Confirmadas.ToDictionary(r => r.Chave);
        foreach (var id in confirmadas.Keys.Concat(removidas).Select(k => k.ContaId).Distinct())
            AgendarContagem(id);
        if (!sincronizando) desfazer = !desfazendo && resultado.Retornos.Count > 0 ? resultado.Retornos : null;
        var gmail = confirmadas.Values.Where(r => r.GmailMessageId.HasValue)
            .GroupBy(r => (r.Chave.ContaId, r.GmailMessageId)).ToDictionary(g => g.Key, g => g.First());
        Resumo Aplicar(Resumo m)
        {
            if (confirmadas.TryGetValue(m.Chave, out var atual)) return atual;
            return m.GmailMessageId != null && gmail.TryGetValue((m.Chave.ContaId, m.GmailMessageId), out var mesma)
                ? m with { Etiquetas = mesma.Etiquetas, Lida = mesma.Lida, Estrela = mesma.Estrela } : m;
        }
        foreach (var removida in removidas) contextoMensagens.Remove(removida);
        foreach (var r in contextoMensagens.Values.ToArray()) contextoMensagens[r.Chave] = Aplicar(r);
        resumos.RemoveAll(m => removidas.Contains(m.Chave));
        for (int i = 0; i < resumos.Count; i++) resumos[i] = Aplicar(resumos[i]);
        if (alvo is { } chave && removidas.Contains(chave) || aba?.Chave is { } aberta && removidas.Contains(aberta))
        {
            var atual = aba;
            if (atual != null) await FecharAbaAsync(atual);
        }
        else if (conversa != null && alvo is { } c)
        {
            var lista = conversa.Cartoes.SelectMany(a => a.Ocorrencias).Where(m => !removidas.Contains(m.Chave))
                .Select(Aplicar);
            conversa = Conversas.Agrupar(lista, Opcoes.Etiquetas, c, referencias: Opcoes.ReferenciasEtiquetas).FirstOrDefault(g => g.Contem(c));
            primeiro = Math.Min(primeiro, Math.Max(0, (conversa?.Cartoes.Count ?? 0) - 1));
            InserirBloco();
        }
        if (!Ativa) return;
        navegacao.Abas.RemoveAll(a => a.Chave is { } k && removidas.Contains(k));
        MontarAbas();
        Reagrupar();
        if (sincronizando)
        {
            if (removidas.Count > 0) Informar("Uma ou mais mensagens foram movidas ou removidas em outro dispositivo.");
            return;
        }
        int feitas = Math.Max(resultado.Removidas.Except(resultado.Falhas).Count(), resultado.Confirmadas.Count);
        if (resultado.Interrompida || resultado.Falhas.Count > 0 || resultado.Aviso != null)
            Informar($"{feitas} confirmadas · {resultado.Falhas.Count} sem confirmação. " +
                (resultado.Aviso ?? "Operação interrompida. Confira o servidor."), InfoBarSeverity.Warning);
        else if (desfazendo) Informar("Alteração desfeita no servidor.");
        else if (feitas > 1 || removidas.Count > 0) Informar((feitas == 1 ? "Uma alteração confirmada." : $"{feitas} alterações confirmadas.") +
            (desfazer != null ? " Use Desfazer para reverter." : ""));
    }

    async Task EscolherDestinoAsync(IReadOnlyList<Resumo> mensagens, bool copiar)
    {
        var id = mensagens[0].Chave.ContaId;
        var candidatas = PastasDe(id).Where(p => p.Selecionavel && mensagens.All(m => m.Chave.Pasta != p.Nome))
            .Select(p => p.Nome).ToArray();
        if (candidatas.Length == 0) { Informar("Não há outra pasta disponível nesta conta."); return; }
        var destino = Escolha("Pasta de destino", candidatas);
        var verbo = copiar ? "Copiar" : "Mover";
        if (!await PerguntarAsync(verbo + " mensagens", Campos(Legenda(central.Sessao(id).Conta.Endereco),
            Legenda(mensagens.Count == 1 ? mensagens[0].Assunto : $"{mensagens.Count} mensagens selecionadas"), destino),
            verbo, glifo: copiar ? Glifos.Copiar : Glifos.Mover)) return;
        await MoverAsync(mensagens, (string)destino.SelectedItem, copiar, true);
    }

    Task EspecialAsync(IReadOnlyList<Resumo> mensagens, FuncaoPasta tipo) =>
        MoverAsync(mensagens, PastaEspecial(mensagens[0].Chave.ContaId, tipo), false);

    Task MoverAsync(IReadOnlyList<Resumo> mensagens, string pasta, bool copiar, bool revisada = false) =>
        ModificarAsync(async ct =>
        {
            if (mensagens.Select(m => m.Chave.ContaId).Distinct().Count() != 1)
                throw new InvalidOperationException("Escolha mensagens de uma só conta.");
            if (mensagens.Count > 1 && !revisada && !await ConfirmarAsync(copiar ? "Copiar mensagens?" : "Mover mensagens?",
                $"{mensagens.Count} mensagens para {pasta}\n{Sessao(mensagens[0].Chave).Conta.Endereco}", copiar ? "Copiar" : "Mover")) return;
            var resultado = await Operador.MoverAsync(mensagens, pasta, copiar, ct);
            await ExibirResultadoAsync(resultado);
        });

    async Task ExcluirAsync(IReadOnlyList<Resumo> mensagens)
    {
        bool lixeira = mensagens.Any(m => Funcao(m.Chave) == FuncaoPasta.Lixeira);
        if (!lixeira) { await EspecialAsync(mensagens, FuncaoPasta.Lixeira); return; }
        if (mensagens.Any(m => Funcao(m.Chave) != FuncaoPasta.Lixeira))
        {
            Informar("Separe os itens da Lixeira para confirmar o que será excluído definitivamente.");
            return;
        }
        if (!await ConfirmarAsync("Excluir definitivamente?", Sessao(mensagens[0].Chave).Conta.Endereco + "\n" +
            (mensagens.Count == 1 ? mensagens[0].Assunto : $"{mensagens.Count} mensagens da Lixeira") +
            "\nEsta operação não pode ser desfeita.", "Excluir")) return;
        await ModificarAsync(async ct => await ExibirResultadoAsync(await Operador.ExcluirAsync(mensagens, ct)));
    }

    void EtiquetaRapida(object sender, RoutedEventArgs e) => AcaoDaLinha(sender, "correio.etiquetas");
    void EstrelaRapida(object sender, RoutedEventArgs e) => AcaoDaLinha(sender, "correio.estrela");

    void AcaoDaLinha(object sender, string id)
    {
        if (!Ativa || alvo != null || !DestinoDaFaixaVisivel() ||
            sender is not FrameworkElement { DataContext: LinhaMensagemEmail linha } ||
            !ReferenceEquals(LinhaDoEvento(Lista, sender)?.Content, linha)) return;
        var itens = MensagensDaLista(linha.Mensagem);
        Fazer(() => ExecutarComSelecaoAsync(id, itens));
    }

    void AtalhoDireto(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: LinhaMensagemEmail { Acao: { } rapida } l }) return;
        var mensagem = l.Mensagem;
        var mudanca = rapida.Preparar(Opcoes, mensagem, resumos, ChavesDaEntrada(l.Conta.Id));
        if (mudanca == null) { Informar("Confira as etiquetas da ação rápida."); return; }
        Fazer(() => AlterarAsync([mensagem], mudanca));
    }

    MenuFlyoutSubItem MenuOpcoesConversa(Conversa c)
    {
        var sub = new MenuFlyoutSubItem { Text = "Conversa neste computador", Icon = new FontIcon { Glyph = Glifos.Comentario } };
        var p = Opcoes.DaConversa(c);
        void Opcao(string texto, string glifo, Func<PreferenciaConversa, PreferenciaConversa> mudar) =>
            sub.Items.Add(Item(texto, glifo, () => PreferirAsync(c, mudar)));
        Opcao(p.Fixada ? "Desafixar" : "Fixar no topo", Glifos.Favoritar, x => x with { Fixada = !p.Fixada });
        Opcao(p.Silenciada ? "Reativar avisos" : "Silenciar avisos", Glifos.Avisos, x => x with { Silenciada = !p.Silenciada });
        Opcao(p.EmEspera ? "Não aguardo resposta" : "Aguardando resposta", Glifos.Responder,
            x => p.EmEspera ? x with { Aguardando = false, PrazoAutomatico = null } : x with { Aguardando = true });
        if (p.PrazoAutomatico != null)
            Opcao("Encerrar acompanhamento automático", Glifos.Pausado, x => x with { PrazoAutomatico = null });
        sub.Items.Add(Item("Acompanhar com prazo", Glifos.Ano, () => PrazoAsync(c, false)));
        if (p.Prazo != null) Opcao(p.PrazoAutomatico == null ? "Remover prazo" : "Remover prazo manual", Glifos.Excluir, x => x with { Prazo = null });
        sub.Items.Add(Item("Adiar até…", Glifos.Pausado, () => PrazoAsync(c, true)));
        if (p.Adiada != null) Opcao("Cancelar adiamento", Glifos.Restaurar, x => x with { Adiada = null });
        return sub;
    }

    async Task PreferirAsync(Conversa c, Func<PreferenciaConversa, PreferenciaConversa> mudar)
    {
        await ConferirAsync(c.Ultima.Mensagem, vida.Token);
        await central.AlterarAsync(p => p.Alterar(c, mudar, encerramentoManual: true), vida.Token);
        Reagrupar();
    }

    async Task PrazoAsync(Conversa c, bool adiar)
    {
        var p = Opcoes.DaConversa(c);
        var atual = adiar ? p.Adiada : p.PrazoEfetivo;
        var agora = DateTimeOffset.Now;
        var sugestao = (atual is { } salvo && salvo > agora ? salvo : agora.AddDays(1)).LocalDateTime;
        var data = new CalendarDatePicker { Header = "Data", Date = sugestao, MinDate = DateTime.Today };
        var horario = new TimePicker { Header = "Hora local", ClockIdentifier = "24HourClock", Time = sugestao.TimeOfDay };
        var prioridade = !adiar && p.PrazoAutomatico != null ? "O prazo escolhido terá prioridade sobre o automático. " : "";
        if (!await PerguntarAsync(adiar ? "Adiar conversa" : "Acompanhar com prazo", Campos(data, horario,
            Legenda($"{prioridade}Fuso {TimeZoneInfo.Local.DisplayName}. O lembrete é local. Mantenha o Editor aberto para recebê-lo.")),
            adiar ? "Adiar" : "Acompanhar", glifo: Glifos.Ano, destacarAplicar: !adiar) || data.Date is not { } dia) return;
        var alvo = new DateTimeOffset(dia.LocalDateTime.Date + horario.Time);
        if (alvo <= DateTimeOffset.Now) throw new ArgumentException("Escolha uma data e hora futuras.");
        await PreferirAsync(c, x => adiar ? x with { Adiada = alvo } : x with { Prazo = alvo });
        if (!adiar)
        {
            var vista = Opcoes.Vistas.FirstOrDefault(v => v.Consulta == "estado:prazo");
            var onde = vista == null ? "" : $" Veja a conversa em Favoritos → {vista.Nome}.";
            Informar($"Prazo salvo para {alvo:dd/MM/yyyy} às {alvo:HH:mm}.{onde}", InfoBarSeverity.Success);
        }
    }
}
