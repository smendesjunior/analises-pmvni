using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    // A conta do menu vem primeiro na prévia. O plano sempre cobre todas as contas.
    internal Task OrganizarPorEtiquetasAsync(string id) => TrabalharAsync(async ct =>
    {
        var inicio = transicao;
        var contas = Opcoes.Contas;
        Situacao.Text = "Consultando as pastas de todas as contas…";
        var plano = await central.PrepararOrganizacaoAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (!Ativa || inicio != transicao) return;
        if (plano.Pastas.Any(p => !contas.Any(c => c.Id == p.Conta.Id && c.Endereco == p.Conta.Endereco)))
        {
            Informar("As contas mudaram durante a consulta. Abra uma nova prévia.", InfoBarSeverity.Warning);
            return;
        }
        Situacao.Text = "Revise as pastas antes de confirmar.";
        if (!await RevisarOrganizacaoAsync(plano, contas, id) || plano.Pastas.Count == 0 || !Ativa || inicio != transicao) return;
        ct.ThrowIfCancellationRequested();

        bool recebendo = true;
        var progresso = new Progress<string>(texto =>
        {
            if (recebendo && Ativa && operacao?.Token == ct && !ct.IsCancellationRequested)
                Situacao.Text = texto;
        });
        Situacao.Text = "Organizando as mensagens por etiquetas…";
        string resumo;
        var avisos = new List<string>();
        try
        {
            var resultado = await central.OrganizarPorEtiquetasAsync(plano, progresso, ct);
            resumo = $"{QuantidadeOrganizacao(resultado.Movidas, "mensagem movida", "mensagens movidas")} para a Entrada. " +
                $"{QuantidadeOrganizacao(resultado.Removidas, "pasta vazia removida", "pastas vazias removidas")}.";
            avisos.AddRange(resultado.Avisos);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            resumo = "Organização interrompida.";
            avisos.Add("O que o servidor já confirmou pode ter sido aplicado. Confira a Entrada e as pastas antes de tentar novamente.");
            avisos.AddRange(plano.Avisos);
        }
        finally
        {
            recebendo = false;
            // Uma interrupção também pode acontecer após a confirmação de um lote.
            // Só releia o estado. Não reenvie a operação com outro token.
            if (Ativa) await RecarregarOrganizacaoAsync(plano, inicio, avisos, ct);
        }
        if (!Ativa) return;
        Informar(resumo, avisos.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        if (avisos.Count > 0)
        {
            var detalhes = avisos.Distinct().Select(a => new LinhaOrganizacao(a)).ToArray();
            await DialogoOrganizacaoAsync(resumo, detalhes, "", "EmailResultadoOrganizacao");
        }
    });

    static string QuantidadeOrganizacao(long n, string singular, string plural) =>
        $"{n:N0} {(n == 1 ? singular : plural)}";

    sealed record LinhaOrganizacao(string Texto, PastaOrganizacao? Pasta = null, bool Titulo = false, bool Alerta = false);

    async Task<bool> RevisarOrganizacaoAsync(PlanoOrganizacao plano, IReadOnlyList<Conta> contas, string primeira)
    {
        var porConta = plano.Pastas.ToLookup(p => p.Conta.Id);
        var total = plano.Pastas.Sum(p => (long)p.Quantidade);
        var quantidade = QuantidadeOrganizacao(total, "mensagem", "mensagens");
        var pastasAlvo = QuantidadeOrganizacao(plano.Pastas.Count, "pasta", "pastas");
        bool vazio = plano.Pastas.Count == 0;
        var origem = vazio ? "Nenhuma pasta para organizar" : $"Entrada · {quantidade} em {pastasAlvo}";
        if (plano.Avisos.Count > 0) origem += $"    ·    {QuantidadeOrganizacao(plano.Avisos.Count, "aviso", "avisos")}";
        var detalhes = new List<LinhaOrganizacao>
        {
            new(vazio
                ? "Nenhuma pasta pessoal de analista com etiqueta correspondente foi encontrada nas contas consultadas. Nada foi alterado."
                : "Ao mover para a Entrada de cada conta, o Editor mantém as etiquetas e adiciona a do analista. Só remove a pasta se o servidor confirmar que está vazia.")
        };
        if (plano.Avisos.Count > 0)
        {
            detalhes.Add(new("As contas inacessíveis serão preservadas. Confira os avisos antes de continuar.", Alerta: true));
            detalhes.AddRange(plano.Avisos.Select(a => new LinhaOrganizacao(a)));
        }
        foreach (var conta in contas.OrderByDescending(c => c.Id == primeira))
        {
            detalhes.Add(new(string.IsNullOrWhiteSpace(conta.Nome) ? conta.Endereco : $"{conta.Nome} · {conta.Endereco}", Titulo: true));
            if (!porConta.Contains(conta.Id))
                detalhes.Add(new(central.Ativa(conta.Id) ? "Nenhuma pasta incluída. Conta preservada." : "Conta pausada. As pastas serão preservadas."));
            foreach (var item in porConta[conta.Id])
                detalhes.Add(new(QuantidadeOrganizacao(item.Quantidade, "mensagem", "mensagens"), item));
        }
        return await DialogoOrganizacaoAsync(origem, detalhes,
            vazio ? "" : total == 0 ? "Remover pastas vazias" : "Mover e remover pastas vazias", "EmailPreviaOrganizacao");
    }

    static void MontarLinhaOrganizacao(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.ItemContainer.ContentTemplateRoot is not Border suporte) return;
        suporte.Child = null;
        suporte.Tag = null;
        if (args.InRecycleQueue || args.Item is not LinhaOrganizacao linha) return;
        var nome = linha.Texto;
        if (linha.Pasta is { } item)
        {
            // Caminho completo, inclusive o prefixo e o delimitador do servidor.
            var faixa = new EstiloEmailFaixa { Espaco = 8 };
            faixa.Children.Add(Legenda(item.Pasta.Nome, true));
            faixa.Children.Add(CoresEmail.Amostra(item.Etiqueta));
            faixa.Children.Add(Legenda(linha.Texto));
            suporte.Child = faixa;
            suporte.Tag = item;
            nome = $"{item.Conta.Endereco} · {item.Pasta.Nome} · {item.Etiqueta.Nome} · {linha.Texto}";
        }
        else if (linha.Alerta)
        {
            var alerta = new InfoBar { IsClosable = false, Severity = InfoBarSeverity.Warning, Message = linha.Texto };
            alerta.AbrirAviso();
            AutomationProperties.SetAutomationId(alerta, "EmailOrganizacaoAlertas");
            suporte.Child = alerta;
        }
        else
        {
            var texto = Legenda(linha.Texto, linha.Titulo);
            if (linha.Titulo) AutomationProperties.SetHeadingLevel(texto, AutomationHeadingLevel.Level2);
            suporte.Child = texto;
        }
        AutomationProperties.SetName(args.ItemContainer, nome);
    }

    async Task<bool> DialogoOrganizacaoAsync(string resumo, IReadOnlyList<LinhaOrganizacao> detalhes, string confirmar, string identificador)
    {
        if (!Ativa || XamlRoot == null) return false;
        bool aplicar = confirmar.Length > 0;
        var cabecalho = Legenda(resumo, true);
        AutomationProperties.SetAutomationId(cabecalho, "EmailOrganizacaoDestino");
        var lista = new ListView
        {
            SelectionMode = ListViewSelectionMode.None,
            Style = EstiloEmailRecursos.Obter("PainelSeletorEmail"),
            // Neste diálogo a linha recebe o foco. No seletor o foco é da caixa de marcação.
            ItemContainerStyle = VisualDialogos.Estilo("PmvniVarLinhaConversa"),
            ItemTemplate = EstiloEmailRecursos.Modelo("LinhaSeletorEmail")
        };
        lista.ContainerContentChanging += MontarLinhaOrganizacao;
        lista.ItemsSource = detalhes;
        AutomationProperties.SetAutomationId(lista, "EmailOrganizacaoDetalhes");
        AutomationProperties.SetName(lista, "Avisos e pastas por conta");
        if (aplicar) AutomationProperties.SetHelpText(lista, "Percorra os avisos até ver as pastas para habilitar a confirmação.");
        var corpo = new Grid { RowSpacing = 10 };
        corpo.RowDefinitions.Add(new() { Height = GridLength.Auto });
        corpo.RowDefinitions.Add(new());
        corpo.Children.Add(cabecalho);
        Grid.SetRow(lista, 1);
        corpo.Children.Add(lista);
        var d = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Organizar por etiquetas", Content = corpo,
            PrimaryButtonText = confirmar, IsPrimaryButtonEnabled = false, CloseButtonText = aplicar ? "Cancelar" : "Fechar",
            DefaultButton = ContentDialogButton.Close, Style = VisualDialogos.Estilo("PmvniDialogoAcrilico"),
            BorderThickness = MotorInterface.Borda
        };
        if (aplicar)
        {
            // O botão padrão já recebe o verde do WinUI. Reserve o destaque para Cancelar.
            d.PrimaryButtonStyle = VisualDialogos.Estilo("PmvniBaseButton");
            d.CloseButtonStyle = VisualDialogos.Estilo("PmvniBaseButton");
        }
        d.Resources["ContentDialogMaxWidth"] = 704d;
        AutomationProperties.SetAutomationId(d, identificador);
        void Identificar(DependencyObject elemento)
        {
            if (ReferenceEquals(elemento, corpo)) return;
            if (elemento is Button { Name: "PrimaryButton" or "CloseButton" } botao)
            {
                AutomationProperties.SetAutomationId(botao, botao.Name == "PrimaryButton" ? "EmailConfirmarOrganizacao" :
                    aplicar ? "EmailCancelarOrganizacao" : "EmailFecharOrganizacao");
                return;
            }
            for (int i = 0, n = VisualTreeHelper.GetChildrenCount(elemento); i < n; i++)
                Identificar(VisualTreeHelper.GetChild(elemento, i));
        }
        // Um item pode ter sido realizado somente na reserva de rolagem.
        // Exija que uma pasta real já tenha aparecido na área de leitura.
        bool viuPasta = false;
        void ConferirLista(object? sender, object? args)
        {
            if (!aplicar || !lista.IsLoaded) return;
            bool cabe = lista.ActualWidth > 0 && lista.ActualHeight >= MotorInterface.Altura;
            if (cabe && !viuPasta && lista.ItemsPanelRoot is Panel painel)
            {
                foreach (var item in painel.Children.OfType<ListViewItem>())
                {
                    if (item.ContentTemplateRoot is not Border { Tag: PastaOrganizacao } linha || linha.ActualHeight <= 0) continue;
                    double y = linha.TransformToVisual(lista).TransformPoint(new(0, 0)).Y;
                    double altura = Math.Min(y + linha.ActualHeight, lista.ActualHeight) - Math.Max(0, y);
                    if (altura < Math.Min(linha.ActualHeight, MotorInterface.Altura) - 1) continue;
                    viuPasta = true;
                    break;
                }
            }
            if (d.IsPrimaryButtonEnabled != (cabe && viuPasta)) d.IsPrimaryButtonEnabled = cabe && viuPasta;
        }
        ScrollViewer? rolagem = null;
        void AoRolar(object? sender, ScrollViewerViewChangedEventArgs e) => ConferirLista(sender, e);
        d.Opened += (_, _) =>
        {
            Identificar(d);
            rolagem = Rolagem(lista);
            if (rolagem != null) rolagem.ViewChanged += AoRolar;
            ConferirLista(null, null);
        };
        void Dimensionar(object? sender, SizeChangedEventArgs? args)
        {
            if (XamlRoot == null) return;
            corpo.Width = Math.Clamp(XamlRoot.Size.Width - 112, 224, 640);
            corpo.MaxHeight = Math.Clamp(XamlRoot.Size.Height - 232, 200, 610);
            if (aplicar) d.PrimaryButtonText = corpo.Width >= 506 ? confirmar : "Organizar";
        }
        Dimensionar(null, null);
        RaizCorreio.SizeChanged += Dimensionar;
        lista.LayoutUpdated += ConferirLista;
        try { return await dialogos.MostrarAsync(d, Glifos.Etiqueta) == ContentDialogResult.Primary && aplicar && viuPasta && Ativa; }
        finally
        {
            RaizCorreio.SizeChanged -= Dimensionar;
            lista.LayoutUpdated -= ConferirLista;
            if (rolagem != null) rolagem.ViewChanged -= AoRolar;
        }
    }

    async Task RecarregarOrganizacaoAsync(PlanoOrganizacao plano, CancellationTokenSource? inicio,
        List<string> avisos, CancellationToken ct)
    {
        Situacao.Text = "Atualizando as pastas…";
        var afetadas = plano.Pastas.Select(p => p.Conta).DistinctBy(c => c.Id).ToArray();
        foreach (var conta in afetadas) consultadas.Remove(conta.Id);
        // A leitura pode terminar em segundo plano após Cancelar. Espere apenas
        // pelas contas afetadas, sem prender o usuário às contas inacessíveis.
        await CarregarPastasAsync(vida.Token, false, aguardarRede: false);
        var pendentes = afetadas.Select(c => consultadas.GetValueOrDefault(c.Id)?.Tarefa ?? Task.CompletedTask);
        try { await Task.WhenAll(pendentes).WaitAsync(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        if (!Ativa) return;
        foreach (var conta in afetadas)
            if (!consultadas.TryGetValue(conta.Id, out var consulta) || !consulta.Tarefa.IsCompletedSuccessfully)
                avisos.Add($"{conta.Endereco} · Lista de pastas sem confirmação. Atualize as pastas para conferir.");
        var removidas = plano.Pastas.Where(p => consultadas.TryGetValue(p.Conta.Id, out var retorno) &&
            retorno.Tarefa.IsCompletedSuccessfully && !PastasDe(p.Conta.Id).Any(atual => atual.Nome == p.Pasta.Nome))
            .Select(p => (p.Conta.Id, p.Pasta.Nome)).ToHashSet();
        bool Removida(Chave chave) => removidas.Contains((chave.ContaId, chave.Pasta));
        navegacao.Abas.RemoveAll(a => a.Chave is { } c && Removida(c) ||
            a.Tipo == TipoAbaEmail.Pesquisa && a.Alcance == AlcancePesquisa.Pasta && removidas.Contains((a.ContaId, a.Pasta)));
        if (desfazer?.Any(r => Removida(r.Confirmada.Chave) || r.Origem is { } c && Removida(c)) == true) desfazer = null;
        if (inicio != transicao && !removidas.Contains((ContaId, navegacao.Pasta))) { MontarAbas(); return; }
        if (somenteAjustes) await AreaAsync(5);
        else await EntradaAsync();
    }
}
