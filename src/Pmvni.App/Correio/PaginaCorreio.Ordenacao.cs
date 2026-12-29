using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    OrdemMensagens ordemMensagens;
    bool ordemInversa;
    bool UsarPrioridade => pesquisa == null && navegacao.Pasta == "INBOX";

    void MudarPrioridade(SelectorBar sender, SelectorBarSelectionChangedEventArgs e)
    {
        if (!Ativa || carregando || !UsarPrioridade || sender.SelectedItem == null) return;
        Reagrupar();
        RolarLista(false);
    }

    static string FaixaDeData(DateTime data, DateTime hoje)
    {
        if (data == hoje) return "Hoje";
        if (data == hoje.AddDays(-1)) return "Ontem";
        if (data < hoje && data >= hoje.AddDays(-6)) return "Últimos sete dias";
        if (data.Year == hoje.Year && data.Month == hoje.Month) return "Este mês";
        return Formatos.Cultura.TextInfo.ToTitleCase(data.ToString("MMMM 'de' yyyy", Formatos.Cultura));
    }

    LinhaMensagemEmail[] OrdenarLista(List<LinhaMensagemEmail> novas)
    {
        if (UsarPrioridade && Prioridades.SelectedItem is { } atual && Prioridades.Items.IndexOf(atual) is 1 or 2)
        {
            bool destaques = atual == Prioridades.Items[1];
            novas.RemoveAll(l => l.Destaque != destaques);
        }
        // O grupo segue o mesmo indicador da linha: mensagem na busca e em Enviados, conversa nas demais pastas.
        // Na fila de espera, não lidas e fixadas não podem ultrapassar os
        // envios antigos. Prazos manuais sem espera ficam em um grupo próprio.
        bool porEspera = ordemMensagens == OrdemMensagens.Espera;
        var ordem = porEspera ? novas.OrderBy(l => l.Espera == null) :
            novas.OrderByDescending(l => l.TemNaoLidas).ThenByDescending(l => l.Opcoes.Fixada);
        var invertida = ordemMensagens == OrdemMensagens.Data ? navegacao.AntigasPrimeiro : ordemInversa;
        var resultado = (ordemMensagens switch
        {
            OrdemMensagens.Espera => invertida ? ordem.ThenByDescending(l => l.Espera?.Desde).ThenBy(l => l.Opcoes.Prazo)
                : ordem.ThenBy(l => l.Espera?.Desde).ThenBy(l => l.Opcoes.Prazo),
            OrdemMensagens.Remetente => invertida ? ordem.ThenByDescending(l => l.Autor, StringComparer.CurrentCultureIgnoreCase)
                : ordem.ThenBy(l => l.Autor, StringComparer.CurrentCultureIgnoreCase),
            OrdemMensagens.Assunto => invertida ? ordem.ThenByDescending(l => l.Assunto, StringComparer.CurrentCultureIgnoreCase)
                : ordem.ThenBy(l => l.Assunto, StringComparer.CurrentCultureIgnoreCase),
            _ => invertida ? ordem.ThenBy(l => l.Mensagem.Data) : ordem.ThenByDescending(l => l.Mensagem.Data)
        }).ToArray();

        var hoje = DateTime.Today;
        string? anterior = null;
        bool temNaoLidos = resultado.FirstOrDefault()?.TemNaoLidas == true;
        foreach (var linha in resultado)
        {
            var periodo = porEspera ? linha.Espera is { } tempo ? FaixaDeData(tempo.Desde.LocalDateTime.Date, hoje) :
                    ListaDeEspera ? "Prazos manuais" : "Sem espera" :
                linha.TemNaoLidas ? "Não lidos" :
                ordemMensagens != OrdemMensagens.Data ? (temNaoLidos ? "Lidos" : "") :
                linha.Opcoes.Fixada ? "Fixadas" : FaixaDeData(linha.Mensagem.Data.LocalDateTime.Date, hoje);
            if (anterior != periodo) linha.Periodo = periodo;
            anterior = periodo;
        }
        RotuloOrdem.Text = ordemMensagens switch
        {
            OrdemMensagens.Remetente => ListaDeEspera ? "Por contato" : ListaDeEnviados ? "Por destinatário" : "Por remetente",
            OrdemMensagens.Assunto => "Por assunto",
            OrdemMensagens.Espera => invertida ? "Menor espera" : "Maior espera",
            _ => "Por data"
        };
        SentidoRemetente.Visibility = Ver(ordemMensagens == OrdemMensagens.Remetente);
        SentidoAssunto.Visibility = Ver(ordemMensagens == OrdemMensagens.Assunto);
        SentidoAssunto.Glyph = SentidoRemetente.Glyph = ordemInversa ? Glifos.Proximo : Glifos.Anterior;
        SentidoData.Visibility = Ver(ordemMensagens == OrdemMensagens.Data);
        SentidoData.Glyph = navegacao.AntigasPrimeiro ? Glifos.Anterior : Glifos.Proximo;
        SentidoEspera.Visibility = Ver(porEspera);
        SentidoEspera.Glyph = invertida ? Glifos.Anterior : Glifos.Proximo;
        IrParaData.IsEnabled = resultado.Length > 0 && (porEspera || ordemMensagens == OrdemMensagens.Data);
        return resultado;
    }

    void OrdenarPorData(object sender, RoutedEventArgs e) => OrdenarPor(OrdemMensagens.Data);
    void OrdenarPorEspera(object sender, RoutedEventArgs e) => OrdenarPor(OrdemMensagens.Espera);
    void OrdenarPorRemetente(object sender, RoutedEventArgs e) => OrdenarPor(OrdemMensagens.Remetente);
    void OrdenarPorAssunto(object sender, RoutedEventArgs e) => OrdenarPor(OrdemMensagens.Assunto);

    void OrdenarPor(OrdemMensagens ordem)
    {
        if (ordem == OrdemMensagens.Data)
            navegacao.AntigasPrimeiro = ordemMensagens == ordem && !navegacao.AntigasPrimeiro;
        else ordemInversa = ordemMensagens == ordem && !ordemInversa;
        ordemMensagens = ordem;
        Reagrupar();
        RolarLista(false);
    }

    void EscolherOrdem(object sender, RoutedEventArgs e)
    {
        var menu = PartesDoMotor.CriarMenu();
        foreach (var tipo in Enum.GetValues<OrdemMensagens>())
        {
            bool mesma = tipo == ordemMensagens;
            var rotulo = tipo switch
            {
                OrdemMensagens.Data => mesma && !navegacao.AntigasPrimeiro ? "Data · mais antigas primeiro" : "Data · mais recentes primeiro",
                OrdemMensagens.Remetente => ListaDeEspera ? "Contato" : ListaDeEnviados ? "Destinatário" : "Remetente",
                OrdemMensagens.Espera => mesma && !ordemInversa ? "Sem resposta · menor espera primeiro" : "Sem resposta · maior espera primeiro",
                _ => "Assunto"
            };
            if (tipo is OrdemMensagens.Assunto or OrdemMensagens.Remetente) rotulo += mesma && !ordemInversa ? " · Z a A" : " · A a Z";
            menu.Items.Add(Item(rotulo, Glifos.Ordenar, () => { OrdenarPor(tipo); return Task.CompletedTask; }));
        }
        MostrarMenu(menu, OrdenarMensagens);
    }

    void EscolherPeriodo(object sender, RoutedEventArgs e)
    {
        var menu = PartesDoMotor.CriarMenu();
        foreach (var linha in linhas.Where(m => m.Periodo.Length > 0))
            menu.Items.Add(Item(linha.Periodo, Glifos.Ano, () =>
            {
                if (linhas.Contains(linha)) Lista.ScrollIntoView(linha, ScrollIntoViewAlignment.Leading);
                return Task.CompletedTask;
            }));
        if (menu.Items.Count > 0) MostrarMenu(menu, IrParaData);
    }

    void ConterDuploCliqueDaMarca(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e) => e.Handled = true;

    void MarcarMensagem(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: LinhaMensagemEmail linha } caixa || !Ativa) return;
        // Durante a reciclagem, uma caixa ainda pode exibir a mensagem anterior.
        // Não aplique comandos a outra mensagem que passou a ocupar a mesma posição.
        if (alvo != null || PainelLista.Visibility != Visibility.Visible ||
            LinhaDoEvento(Lista, caixa) is not { } item || !ReferenceEquals(item.Content, linha) ||
            !ReferenceEquals(Lista.ItemFromContainer(item), linha) || !linhas.Contains(linha))
        {
            caixa.IsChecked = linha.SelecionadaEmLote;
            return;
        }
        var marcar = caixa.IsChecked == true;
        if (marcar)
        {
            if (Lista.SelectionMode != ListViewSelectionMode.Multiple) ModoMultiplo(true);
            if (!Lista.SelectedItems.Contains(linha)) Lista.SelectedItems.Add(linha);
        }
        else
        {
            Lista.SelectedItems.Remove(linha);
            if (Lista.SelectedItems.Count == 0) ModoMultiplo(false);
        }
    }

    void MarcarListaInteira(object sender, RoutedEventArgs e)
    {
        bool todas = Lista.SelectionMode != ListViewSelectionMode.Multiple || Lista.SelectedItems.Count < linhas.Count;
        ModoMultiplo(todas);
        if (todas) Lista.SelectAll();
        AtualizarMarcacao();
    }

    void AtualizarMarcacao()
    {
        MarcarLista.IsEnabled = linhas.Count > 0;
        var lote = Lista.SelectionMode == ListViewSelectionMode.Multiple
            ? Lista.SelectedItems.OfType<LinhaMensagemEmail>().ToHashSet() : null;
        var quantidade = lote?.Count ?? 0;
        var estrelas = lote is { Count: > 1 } && lote.All(l => l.Mensagem.Estrela);
        var mesmaConta = lote is not { Count: > 1 } || lote.Select(l => l.Conta.Id).Distinct().Take(2).Count() == 1;
        foreach (var linha in linhas)
            linha.MostrarSelecao(lote?.Contains(linha) == true ? quantidade : 0, estrelas, mesmaConta);
        MarcarLista.IsChecked = quantidade == 0 ? false : quantidade == linhas.Count ? true : null;
    }
}
