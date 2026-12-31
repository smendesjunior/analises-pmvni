using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Pmvni.Correio;
using Pmvni.Correio.Agenda;
using Pmvni.Correio.Composicao;
using Pmvni.Correio.Migracao;

namespace Pmvni.App.Correio.Agenda;

public sealed partial class PainelAgenda
{
    ContentDialog Dialogo(string titulo, FrameworkElement conteudo, string confirmar = "", string voltar = "Cancelar") => new()
    {
        XamlRoot = XamlRoot ?? janela.Content.XamlRoot,
        RequestedTheme = XamlRoot == null ? ((FrameworkElement)janela.Content).ActualTheme : ActualTheme,
        Title = titulo, PrimaryButtonText = confirmar, CloseButtonText = voltar,
        Content = new ScrollViewer
        {
            Content = conteudo, MaxHeight = Math.Clamp((XamlRoot ?? janela.Content.XamlRoot).Size.Height - 230, 120, 570),
            Style = VisualDialogos.Estilo("PmvniRolagemFlutuante"), Padding = MotorInterface.RecuoRolagemPainel,
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        }
    };

    static async Task<ContentDialogResult> MostrarAsync(ContentDialog dialogo, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var fila = dialogo.DispatcherQueue;
        VisualDialogos.Preparar(dialogo, dialogo.Title switch
        {
            string titulo when titulo.StartsWith("Excluir", StringComparison.Ordinal) => Glifos.Avisos,
            "Novo contato" or "Editar contato" or "Grupo" => Glifos.Pessoas,
            "Novo compromisso" or "Editar compromisso" or "Responder ao convite" => Glifos.Ano,
            "Nova tarefa" or "Editar tarefa" => Glifos.Conferir,
            "Provedores" or "Adicionar provedor" or "Configurar provedor" => Glifos.Engrenagem,
            _ => Glifos.Sobre
        });
        using var fechar = ct.Register(() => fila.TryEnqueue(() => dialogo.Hide()));
        var resultado = await dialogo.ShowAsync();
        ct.ThrowIfCancellationRequested();
        return resultado;
    }

    async Task<bool> ConfirmarAsync(string titulo, string mensagem, string acao, CancellationToken ct) =>
        await MostrarAsync(Dialogo(titulo, Texto(mensagem), acao), ct) == ContentDialogResult.Primary;

    async Task<bool> FormularioAsync(string titulo, StackPanel campos, string rotulo, Action validar, CancellationToken ct)
    {
        var erro = new InfoBar { Severity = InfoBarSeverity.Warning, IsClosable = true };
        campos.Children.Add(erro);
        var dialogo = Dialogo(titulo, campos, rotulo);
        dialogo.PrimaryButtonClick += (_, e) =>
        {
            try { validar(); }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException or ArgumentException)
            {
                e.Cancel = true;
                erro.Message = ex.Message;
                erro.AbrirAviso();
                erro.StartBringIntoView();
            }
        };
        return await MostrarAsync(dialogo, ct) == ContentDialogResult.Primary;
    }

    async Task DetalhesAsync(CancellationToken ct)
    {
        if (Selecionada is not { } item) return;
        var ficha = new StackPanel { Spacing = 14, MinWidth = 260 };
        PreencherFicha(ficha, item);
        var dialogo = Dialogo(item.Pessoa?.Grupo == true ? "Grupo" : "Detalhes", ficha,
            editar.IsEnabled ? "Editar" : "", "Fechar");
        if (escrever.IsEnabled && item.Pessoa != null) dialogo.SecondaryButtonText = "Escrever";
        var resultado = await MostrarAsync(dialogo, ct);
        if (resultado == ContentDialogResult.Primary) await EditarAsync(item, ct);
        else if (resultado == ContentDialogResult.Secondary && item.Pessoa is { } p) await EscreverParaAsync(p, ct);
    }

    Task EscreverAsync(CancellationToken ct) => Selecionada?.Pessoa is { } pessoa
        ? EscreverParaAsync(pessoa, ct) : Task.CompletedTask;

    async Task ResponderConviteAsync(CancellationToken ct)
    {
        if (Selecionada?.Compromisso is not { FusoPendente: false } evento || ConviteAgenda.Ler(evento) is not { } convite) return;
        if (evento.Remoto?.Ausente == true && !await ConfirmarAsync("Usar uma cópia antiga?",
            "Este convite está ausente no servidor. Confira o organizador e a data antes de preparar a resposta.",
            "Usar cópia preservada", ct)) return;
        var destino = central.Opcoes.Contas.Single(c => c.Id == conta && c.Ativa);
        var identidades = convite.Convidados(destino);
        if (identidades.Length == 0 || evento.ContaId != conta) return;
        var remetente = new ComboBox
        {
            Header = "Convidado", ItemsSource = identidades.Select(i => i.Endereco).ToArray(),
            SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var resposta = new ComboBox
        {
            Header = "Resposta", PlaceholderText = "Escolher resposta",
            ItemsSource = new[] { "Aceitar", "Talvez", "Recusar" }, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var painel = Formulario();
        painel.Children.Add(Texto($"{evento.Titulo}\n{CatalogoAgenda.Quando(evento)}\nOrganizador · {convite.Organizador}"));
        painel.Children.Add(remetente);
        painel.Children.Add(resposta);
        painel.Children.Add(Texto("Confira o endereço do organizador. A resposta será aberta como e-mail para revisão e envio manual."));
        var dialogo = Dialogo("Responder ao convite", painel, "Revisar e-mail");
        dialogo.IsPrimaryButtonEnabled = false;
        resposta.SelectionChanged += (_, _) => dialogo.IsPrimaryButtonEnabled = resposta.SelectedIndex >= 0;
        if (await MostrarAsync(dialogo, ct) != ContentDialogResult.Primary || remetente.SelectedIndex < 0 || resposta.SelectedIndex < 0) return;
        if (!central.Opcoes.Agenda.Contains(evento)) throw CatalogoAgenda.Conflito();
        var revisao = convite.Preparar(destino, evento, identidades[remetente.SelectedIndex], (Participacao)resposta.SelectedIndex);
        await compositor.RevisarConviteAsync(revisao, ct);
    }

    async Task EscreverParaAsync(PessoaCorreio pessoa, CancellationToken ct)
    {
        if (!CatalogoAgenda.DaConta(pessoa.ContaId, conta) || !Enderecamento.TentarLer(pessoa.Enderecos, out var lista) || lista.Length == 0)
            throw new FormatException("Este contato não tem um endereço disponível para a conta.");
        if (pessoa.Remoto?.Ausente == true && !await ConfirmarAsync("Usar uma cópia antiga?",
            $"O contato está ausente no servidor. Confira os endereços antes de usar a cópia preservada.\n{pessoa.Enderecos}",
            "Usar cópia preservada", ct)) return;
        string para = pessoa.Enderecos, cco = "";
        if (pessoa.Grupo)
        {
            var ocultos = new CheckBox { Content = "Ocultar endereços dos demais membros (Cco)", IsChecked = true };
            var painel = new StackPanel { Spacing = 12, Children = { Texto(pessoa.Enderecos), ocultos } };
            if (await MostrarAsync(Dialogo(pessoa.Nome, painel, "Escrever"), ct) != ContentDialogResult.Primary) return;
            if (ocultos.IsChecked == true) (para, cco) = ("", para);
        }
        else if (lista.Length > 1)
        {
            var emails = new ListView { ItemsSource = lista.Select(a => a.Address).ToArray(), SelectedIndex = 0, MaxHeight = 300 };
            AutomationProperties.SetName(emails, "Endereço do contato");
            if (await MostrarAsync(Dialogo(pessoa.Nome, emails, "Escrever"), ct) != ContentDialogResult.Primary ||
                emails.SelectedIndex < 0) return;
            para = lista[emails.SelectedIndex].Address;
        }
        // O diretório LDAP também permite escrever sem importar o contato.
        if (pessoa.Remoto != null && !central.Opcoes.Pessoas.Contains(pessoa)) throw CatalogoAgenda.Conflito();
        await compositor.NovaAsync(conta, para: para, cco: cco, ct: ct);
    }

    async Task EscolherArquivoAsync(CancellationToken ct)
    {
        if (!ContaDisponivel) throw new InvalidOperationException("Escolha uma conta para importar.");
        var seletor = new FileOpenPicker(janela.AppWindow.Id) { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        foreach (string extensao in Pessoas ? new[] { ".vcf", ".vcard", ".csv", ".tsv" } : [".ics"])
            seletor.FileTypeFilter.Add(extensao);
        var arquivo = await seletor.PickSingleFileAsync();
        ct.ThrowIfCancellationRequested();
        if (arquivo == null) return;
        using var fluxo = new FileStream(arquivo.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 32768,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        await ImportarAsync(conta, Path.GetFileName(arquivo.Path), fluxo, ct);
    }

    internal async Task ImportarAsync(string contaId, string nome, Stream arquivo, CancellationToken ct)
    {
        var destino = central.Opcoes.Contas.FirstOrDefault(c => c.Id == contaId)
            ?? throw new InvalidOperationException("Escolha a conta que receberá os dados.");
        var lote = await Task.Run(async () =>
        {
            var lido = await LoteAgenda.LerAsync(contaId, nome, arquivo, ct).ConfigureAwait(false);
            return lido.Preparar(central.Opcoes);
        }, ct);
        ct.ThrowIfCancellationRequested();
        if (lote.Total == 0 && lote.Revisoes.Length == 0)
        {
            avisar("Os itens já aparecem nesta conta. Nenhuma versão existente foi substituída.");
            return;
        }
        var resumo = new StackPanel { Spacing = 12 };
        resumo.Children.Add(Texto($"Conta · {destino.Endereco}\nSomente neste computador"));
        if (lote.Pessoas.Length > 0)
            resumo.Children.Add(Texto($"Contatos · {lote.Pessoas.Count(p => !p.Grupo)}     Grupos · {lote.Pessoas.Count(p => p.Grupo)}"));
        if (lote.Agenda.Length > 0)
        {
            resumo.Children.Add(Texto($"Compromissos · {lote.Agenda.Count(a => !a.Tarefa)}     Tarefas · {lote.Agenda.Count(a => a.Tarefa)}"));
            resumo.Children.Add(Texto("A importação não envia respostas ao organizador e não executa alarmes ou anexos do arquivo."));
        }
        int repetidos = lote.Ignorados - lote.Revisoes.Length;
        if (repetidos > 0) resumo.Children.Add(Texto($"Já existentes ou repetidos · {repetidos}. As versões existentes serão mantidas."));
        if (lote.Agenda.Any(a => a.FusoPendente))
            resumo.Children.Add(Texto("Itens com fuso desconhecido ficarão no histórico, sem horário ativo. Exporte o ICS para conferi-los."));
        var escolhas = new List<(CheckBox Caixa, RevisaoAgenda Revisao)>();
        if (lote.Revisoes.Length > 0)
        {
            resumo.Children.Add(Texto("O arquivo traz versões diferentes. Marque somente as alterações que deseja aplicar neste computador."));
            foreach (var revisao in lote.Revisoes)
            {
                string acao = Intercambio.Cancelado(revisao.Nova) ? "Cancelar" : "Atualizar";
                var texto = $"{acao} · {revisao.Anterior.Titulo}\nAtual · {CatalogoAgenda.Quando(revisao.Anterior)} · revisão {revisao.SequenciaAnterior}" +
                    $"\nArquivo · {revisao.Nova.Titulo} · {CatalogoAgenda.Quando(revisao.Nova)} · revisão {revisao.SequenciaNova}";
                if (!revisao.PodeSubstituir)
                {
                    resumo.Children.Add(Texto(texto + "\nVersão incompatível ou anterior. O item atual será mantido."));
                    continue;
                }
                var caixa = new CheckBox { Content = Texto(texto), IsChecked = false };
                AutomationProperties.SetName(caixa, texto);
                escolhas.Add((caixa, revisao));
                resumo.Children.Add(caixa);
            }
        }
        var linhas = lote.Pessoas.Select(p => p.ToString()).Concat(lote.Agenda.Select(a => $"{a.Titulo} · {CatalogoAgenda.Quando(a)}"));
        var previa = new ListView { SelectionMode = ListViewSelectionMode.None, MaxHeight = 210, ItemsSource = linhas.Take(100).ToArray() };
        AutomationProperties.SetName(previa, "Prévia da importação");
        resumo.Children.Add(previa);
        if (lote.Total > 100) resumo.Children.Add(Texto("A prévia mostra os primeiros 100 itens."));
        if (await MostrarAsync(Dialogo("Importar neste computador?", resumo, "Importar"), ct) != ContentDialogResult.Primary) return;
        var confirmadas = escolhas.Where(x => x.Caixa.IsChecked == true).Select(x => x.Revisao).ToArray();
        int total = lote.Total + confirmadas.Length;
        if (total == 0) { avisar("Nenhuma versão existente foi substituída."); return; }
        await central.AlterarAsync(opcoes =>
        {
            if (!opcoes.Contas.Any(c => c.Id == contaId && c.Endereco == destino.Endereco)) throw CatalogoAgenda.Conflito();
            return lote.Adicionar(opcoes, confirmadas);
        }, ct);
        if (conta == contaId && area != 0)
        {
            await AtualizarCalendarioAsync(ct);
            Recarregar();
        }
        avisar(total == 1 ? "Item importado neste computador." : $"{total} itens importados neste computador.");
    }

    async Task ExportarAsync(CancellationToken ct)
    {
        if (Selecionada is not { } item) return;
        string extensao = item.Pessoa != null ? ".vcf" : ".ics";
        var seletor = new FileSavePicker(janela.AppWindow.Id)
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = item.Pessoa != null ? "Contato" : item.Compromisso!.Tarefa ? "Tarefa" : "Compromisso"
        };
        seletor.FileTypeChoices.Add(item.Pessoa != null ? "Contato vCard" : "Calendário iCalendar", [extensao]);
        var arquivo = await seletor.PickSaveFileAsync();
        ct.ThrowIfCancellationRequested();
        if (arquivo == null) return;
        if (!Path.GetExtension(arquivo.Path).Equals(extensao, StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Use a extensão " + extensao + ".");
        var dados = item.Pessoa is { } p ? Intercambio.ExportarVCard(p) : item.Compromisso!.Ics ?? Intercambio.Ics(item.Compromisso);
        var pasta = Path.GetDirectoryName(arquivo.Path)!;
        var temporario = Path.Combine(pasta, ".pmvni-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await using (var fluxo = new FileStream(temporario, FileMode.CreateNew, FileAccess.Write, FileShare.None, 32768, true))
            await using (var gravador = new StreamWriter(fluxo, new UTF8Encoding(false)))
                await gravador.WriteAsync(dados.AsMemory(), ct);
            ct.ThrowIfCancellationRequested();
            File.Move(temporario, arquivo.Path, true);
        }
        finally { File.Delete(temporario); }
        Estado.Text = "Arquivo exportado.";
    }
}
