using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;
using Pmvni.Correio.Agenda;
using Pmvni.Correio.Migracao;

namespace Pmvni.App.Correio.Agenda;

public sealed partial class PainelAgenda
{
    static StackPanel Formulario() => new() { Spacing = 10, MinWidth = 244 };
    static TextBox Campo(string titulo, string? texto = null) => new() { Header = titulo, Text = texto ?? "", MaxLength = 4096 };

    IEnumerable<ProvedorCorreio> Provedores() => central.Opcoes.Provedores.Where(p =>
        CatalogoAgenda.DaConta(p.ContaId, conta) && (Pessoas ? p.Tipo is TipoProvedor.CardDav or TipoProvedor.Ldap :
            p.Tipo is TipoProvedor.CalDav or TipoProvedor.Ics or TipoProvedor.Outro));

    ProvedorCorreio? Provedor(ReferenciaDav? origem) => origem == null ? null :
        Provedores().FirstOrDefault(p => p.Id == origem.ProvedorId && p.Ativo && p.ContaId == conta)
        ?? throw new InvalidOperationException("Ative o provedor original e confira a conta antes de alterar o item.");

    Func<ProvedorCorreio?> Destino(StackPanel campos, LinhaAgenda? anterior, bool copia)
    {
        if (anterior != null && !copia)
        {
            var provedor = Provedor(anterior.Remoto);
            campos.Children.Add(Texto(provedor != null ? $"A alteração também será gravada em {provedor.Nome}." :
                anterior.Compartilhado ? "Neste computador · alteração visível em todas as contas." : "Somente neste computador"));
            return () => provedor;
        }
        var provedores = Provedores().Where(p => p.Ativo && p.ContaId == conta &&
            p.Tipo == (Pessoas ? TipoProvedor.CardDav : TipoProvedor.CalDav)).ToArray();
        if (provedores.Length == 0 || copia)
        {
            campos.Children.Add(Texto("Somente neste computador"));
            return () => null;
        }
        var lista = new ComboBox
        {
            Header = "Salvar em", HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = provedores.Select(p => p.Nome + " · servidor").Prepend("Neste computador").ToArray(),
            SelectedIndex = 0
        };
        campos.Children.Add(lista);
        return () => lista.SelectedIndex > 0 ? provedores[lista.SelectedIndex - 1] : null;
    }

    Task CopiarAsync(CancellationToken ct) => Selecionada is { } item ? EditarAsync(item, ct, true) : Task.CompletedTask;

    async Task EditarAsync(LinhaAgenda? item, CancellationToken ct, bool copia = false)
    {
        if (!ContaDisponivel) throw new InvalidOperationException("Escolha uma conta.");
        if (!copia && item?.Remoto?.SomenteLeitura == true) throw new InvalidOperationException("Este item é somente leitura.");
        if (Pessoas) await EditarPessoaAsync(item, copia, ct);
        else await EditarCompromissoAsync(item, copia, ct);
    }

    async Task EditarPessoaAsync(LinhaAgenda? item, bool copia, CancellationToken ct)
    {
        var anterior = copia ? null : item?.Pessoa;
        var exemplo = item?.Pessoa;
        var nome = Campo("Nome", exemplo?.Nome);
        var emails = Campo("E-mails", exemplo?.Enderecos);
        emails.MaxLength = 65536;
        emails.PlaceholderText = "Separe os endereços por vírgula";
        emails.TextWrapping = TextWrapping.Wrap;
        emails.MaxHeight = 128;
        var grupo = new CheckBox { Content = "Grupo de destinatários", IsChecked = exemplo?.Grupo == true };
        var telefone = Campo("Telefone", exemplo?.Telefone);
        var empresa = Campo("Empresa", exemplo?.Empresa);
        var campos = Formulario();
        campos.Children.Add(nome);
        campos.Children.Add(grupo);
        campos.Children.Add(emails);
        campos.Children.Add(telefone);
        campos.Children.Add(empresa);
        var provedor = Destino(campos, item, copia);
        PessoaCorreio? registro = null;
        var titulo = copia ? "Salvar cópia do contato" : anterior == null ? "Novo contato" : "Editar contato";
        if (!await FormularioAsync(titulo, campos, "Salvar", () =>
        {
            var destino = anterior ?? new PessoaCorreio(conta, "", "", Origem: "local/" + Guid.NewGuid().ToString("N"));
            registro = CatalogoAgenda.Validar(destino with
            {
                Nome = nome.Text, Enderecos = emails.Text, Grupo = grupo.IsChecked == true,
                Telefone = telefone.Text, Empresa = empresa.Text
            });
        }, ct)) return;
        if (registro == null) return;
        var servidor = provedor();
        var dados = Intercambio.VCard(registro, anterior);
        registro = registro with { VCard = dados };
        if (servidor != null)
        {
            var lido = Intercambio.LerVCard(dados, conta, servidor.Id, ct).Single();
            var id = lido.Origem!;
            var refNova = await SalvarNoServidorAsync(servidor, id, dados, anterior?.Remoto, ct);
            if (refNova == null) return;
            registro = registro with { Origem = id, Remoto = refNova };
        }
        await AplicarAsync(servidor, p => CatalogoAgenda.Alterar(p, registro.ContaId, anterior, registro), registro.Origem, ct);
    }

    async Task EditarCompromissoAsync(LinhaAgenda? linha, bool copia, CancellationToken ct)
    {
        var anterior = copia ? null : linha?.Compromisso;
        var exemplo = copia ? linha?.Data : linha?.Compromisso;
        var campos = Formulario();
        if (anterior != null && SeriesAgenda.Serie(anterior))
            campos.Children.Add(Texto("A edição afeta a série completa, inclusive as próximas ocorrências."));
        var titulo = Campo("Título", exemplo?.Titulo);
        var local = Campo("Local", exemplo?.Local);
        var descricao = Campo("Descrição", exemplo?.Descricao);
        descricao.AcceptsReturn = true;
        descricao.TextWrapping = TextWrapping.Wrap;
        descricao.MinHeight = 78;
        descricao.MaxHeight = 185;
        descricao.MaxLength = 262144;
        descricao.IsSpellCheckEnabled = true;
        var concluido = new CheckBox { Content = "Concluída", IsChecked = exemplo?.Concluido == true, Visibility = Ver(Tarefas) };
        var diaTodo = new CheckBox { Content = "Dia inteiro", IsChecked = exemplo?.DiaInteiro ?? Tarefas };
        var semData = new CheckBox { Content = "Sem data", IsChecked = exemplo?.SemData ?? false, Visibility = Ver(Tarefas) };
        var datas = Formulario();
        var de = exemplo is { SemData: false } ? (exemplo.DiaInteiro ? exemplo.Inicio.Date : exemplo.Inicio.LocalDateTime) :
            (Eventos ? dia.Date : DateTime.Today).AddHours(9);
        var ate = exemplo?.Fim is { } fim ? exemplo.DiaInteiro ? fim.Date : fim.LocalDateTime : de.AddHours(1);
        if (!Tarefas && exemplo?.DiaInteiro == true && ate.Date > de.Date) ate = ate.AddDays(-1);
        var inicio = new CalendarDatePicker { Header = "Início", Date = de, Language = "pt-BR", HorizontalAlignment = HorizontalAlignment.Stretch };
        var termino = new CalendarDatePicker { Header = Tarefas ? "Prazo" : "Fim", Date = ate, Language = "pt-BR",
            HorizontalAlignment = HorizontalAlignment.Stretch };
        var horaInicio = new TimePicker { Header = "Hora inicial", ClockIdentifier = "24HourClock", Time = de.TimeOfDay };
        var horaFim = new TimePicker { Header = "Hora final", ClockIdentifier = "24HourClock", Time = ate.TimeOfDay };
        var comFim = new CheckBox { Content = Tarefas ? "Definir prazo" : "Definir fim", IsChecked = exemplo == null || exemplo.Fim != null };
        void Ajustar()
        {
            datas.Visibility = Ver(semData.IsChecked != true);
            termino.Visibility = Ver(comFim.IsChecked == true);
            horaInicio.Visibility = Ver(diaTodo.IsChecked != true);
            horaFim.Visibility = Ver(diaTodo.IsChecked != true && comFim.IsChecked == true);
            termino.Header = Tarefas ? "Prazo" : diaTodo.IsChecked == true ? "Último dia" : "Fim";
        }
        semData.Click += (_, _) => Ajustar();
        diaTodo.Click += (_, _) => Ajustar();
        comFim.Click += (_, _) => Ajustar();
        inicio.DateChanged += (_, e) =>
        {
            if (e.NewDate is not { } data || termino.Date?.Date >= data.Date) return;
            termino.Date = data;
        };
        campos.Children.Add(titulo);
        campos.Children.Add(concluido);
        campos.Children.Add(semData);
        datas.Children.Add(diaTodo);
        datas.Children.Add(inicio);
        datas.Children.Add(horaInicio);
        datas.Children.Add(comFim);
        datas.Children.Add(termino);
        datas.Children.Add(horaFim);
        datas.Children.Add(Texto("Fuso local · " + TimeZoneInfo.Local.DisplayName));
        campos.Children.Add(datas);
        ComboBox? repeticao = null;
        NumberBox? ocorrencias = null;
        if (Eventos && RepeticaoLocal.Ler(anterior) is { } regra)
        {
            repeticao = new ComboBox
            {
                Header = "Repetir", HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = new[] { "Sem repetição", "Todos os dias", "Toda semana", "Todo mês", "Todo ano" },
                SelectedIndex = (int)regra.Frequencia
            };
            ocorrencias = new NumberBox
            {
                Header = "Total de ocorrências, incluindo a primeira", Value = regra.Total, Minimum = 2, Maximum = 999,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline
            };
            var orientacao = Texto("Repetições são salvas neste computador e seguem o horário local. Datas inexistentes são puladas.");
            void MostrarTotal() => orientacao.Visibility = ocorrencias.Visibility = Ver(repeticao.SelectedIndex > 0);
            repeticao.SelectionChanged += (_, _) => MostrarTotal();
            MostrarTotal();
            campos.Children.Add(repeticao);
            campos.Children.Add(ocorrencias);
            campos.Children.Add(orientacao);
        }
        campos.Children.Add(local);
        campos.Children.Add(descricao);
        var provedor = Destino(campos, linha, copia);
        Ajustar();
        Compromisso? registro = null;
        RepeticaoLocal? serie = null;
        var cabecalho = copia ? "Salvar cópia local" : anterior != null ? "Editar " + Tipo : (Tarefas ? "Nova " : "Novo ") + Tipo;
        if (!await FormularioAsync(cabecalho, campos, "Salvar", () =>
        {
            bool sem = Tarefas && semData.IsChecked == true;
            bool inteiro = !sem && diaTodo.IsChecked == true;
            DateTimeOffset Quando(CalendarDatePicker data, TimePicker hora, DateTimeOffset? original)
            {
                if (data.Date == null) throw new FormatException("Informe as datas.");
                return CatalogoAgenda.InstanteLocal(data.Date.Value, inteiro ? TimeSpan.Zero : hora.Time, original);
            }
            var comeco = sem ? DateTimeOffset.MinValue : Quando(inicio, horaInicio, anterior?.Inicio);
            DateTimeOffset? final = !sem && comFim.IsChecked == true ? Quando(termino, horaFim, anterior?.Fim) : null;
            if (inteiro && !Tarefas && final.HasValue)
                final = CatalogoAgenda.InstanteLocal(final.Value.AddDays(1), TimeSpan.Zero);
            string id = anterior?.Id ?? Guid.NewGuid().ToString("D");
            registro = CatalogoAgenda.Validar(new Compromisso(anterior?.ContaId ?? conta, id, titulo.Text, comeco, final,
                descricao.Text, local.Text, Tarefas, Tarefas && concluido.IsChecked == true, anterior?.Ics,
                anterior?.Origem ?? "local/" + id) { SemData = sem, DiaInteiro = inteiro, Remoto = anterior?.Remoto });
            if (repeticao?.SelectedIndex > 0 && ocorrencias != null)
            {
                if (provedor() != null) throw new FormatException("Selecione Neste computador para salvar uma série.");
                if (ocorrencias.Value is < 2 or > 999 || !double.IsInteger(ocorrencias.Value))
                    throw new FormatException("Informe de 2 a 999 ocorrências.");
                serie = new((FrequenciaLocal)repeticao.SelectedIndex, (int)ocorrencias.Value);
            }
            else if (repeticao != null && anterior != null && SeriesAgenda.Serie(anterior)) serie = new();
        }, ct)) return;
        if (registro != null) await SalvarCompromissoAsync(anterior, registro, provedor(), ct, serie);
    }

    async Task ConcluirAsync(CancellationToken ct)
    {
        if (Selecionada?.Compromisso is not { Tarefa: true } item) return;
        if (SeriesAgenda.Serie(item) && !await ConfirmarAsync("Alterar a série de tarefas?",
            "A alteração afeta a tarefa original e as suas repetições.", item.Concluido ? "Reabrir" : "Concluir", ct)) return;
        await SalvarCompromissoAsync(item, item with { Concluido = !item.Concluido }, Provedor(item.Remoto), ct);
    }

    async Task SalvarCompromissoAsync(Compromisso? anterior, Compromisso novo, ProvedorCorreio? servidor,
        CancellationToken ct, RepeticaoLocal? serie = null)
    {
        novo = novo with { Ics = serie?.Gerar(novo) ?? Intercambio.Ics(novo) };
        if (servidor != null)
        {
            var remoto = await SalvarNoServidorAsync(servidor, novo.Id, novo.Ics, anterior?.Remoto, ct);
            if (remoto == null) return;
            novo = novo with { Remoto = remoto, Origem = servidor.Id + "/" + novo.Id };
        }
        await AplicarAsync(servidor, p => CatalogoAgenda.Alterar(p, novo.ContaId, anterior, novo), novo.Origem, ct);
    }

    async Task<ReferenciaDav?> SalvarNoServidorAsync(ProvedorCorreio servidor, string id, string dados,
        ReferenciaDav? anterior, CancellationToken ct)
    {
        ProvedoresAgenda.Conferir(central.Opcoes, servidor);
        var acesso = await AutenticarAsync(servidor, ct);
        if (acesso == null) return null;
        using var cliente = new ClienteAgendaDav(servidor, acesso, null);
        Aguardar("Gravando no provedor…", false);
        // Após iniciar o PUT, a navegação não pode invalidar o registro do resultado local.
        ct.ThrowIfCancellationRequested();
        return await cliente.SalvarAsync(id, dados, anterior, CancellationToken.None);
    }

    async Task ExcluirAsync(CancellationToken ct)
    {
        if (Selecionada is not { } item) return;
        var servidor = item.Remoto?.Ausente == true ? null : Provedor(item.Remoto);
        var origem = servidor != null ? $"A exclusão também será feita em {servidor.Nome} e poderá afetar outros dispositivos." :
            item.Compartilhado ? "A exclusão valerá para todas as contas neste computador." :
                "A exclusão valerá somente neste computador.";
        if (item.Compromisso is { } compromisso && SeriesAgenda.Serie(compromisso)) origem += " A ação afeta a série.";
        if (!await ConfirmarAsync("Excluir " + Tipo + "?", $"{item.Titulo}\n\n{origem}", "Excluir", ct)) return;
        if (servidor != null)
        {
            ProvedoresAgenda.Conferir(central.Opcoes, servidor);
            var acesso = await AutenticarAsync(servidor, ct);
            if (acesso == null) return;
            using var cliente = new ClienteAgendaDav(servidor, acesso);
            ct.ThrowIfCancellationRequested();
            Aguardar("Excluindo no provedor…", false);
            await cliente.ExcluirAsync(item.Remoto!, CancellationToken.None);
        }
        await AplicarAsync(servidor, p => item.Pessoa is { } pessoa ? CatalogoAgenda.Alterar(p, item.Conta, pessoa, null)
            : CatalogoAgenda.Alterar(p, item.Conta, item.Compromisso!, null), null, ct);
    }

    async Task AplicarAsync(ProvedorCorreio? provedor, Func<Preferencias, Preferencias> alterar, string? alvo, CancellationToken ct)
    {
        try
        {
            await central.AlterarAsync(p =>
            {
                if (provedor != null) ProvedoresAgenda.Conferir(p, provedor);
                return alterar(p);
            }, provedor == null ? ct : CancellationToken.None);
        }
        catch (Exception ex) when (provedor != null)
        {
            throw new InvalidOperationException("O servidor confirmou a ação. Atualize o provedor para conferir a cópia local.", ex);
        }
        if (ct.IsCancellationRequested) return;
        if (Eventos) await AtualizarCalendarioAsync(ct);
        Recarregar(alvo);
        Estado.Text = provedor != null ? $"Alteração confirmada por {provedor.Nome}." : "Alteração salva neste computador.";
        if (alvo != null && Selecionada?.Origem != alvo) Estado.Text += " O filtro atual oculta o item.";
    }
}
