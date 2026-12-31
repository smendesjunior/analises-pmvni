using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.App.Correio.Composicao;
using Pmvni.Correio;
using Pmvni.Correio.Agenda;
using Pmvni.Correio.Migracao;
using VirtualKey = Windows.System.VirtualKey;

namespace Pmvni.App.Correio.Agenda;

public sealed class LinhaAgenda
{
    internal LinhaAgenda(PessoaCorreio pessoa)
    {
        Pessoa = pessoa;
        Titulo = pessoa.Nome;
        Icone = pessoa.Grupo ? Glifos.Pessoas : Glifos.Conta;
        Resumo = (pessoa.Remoto?.Ausente == true ? "Ausente no servidor · " : "") +
            (pessoa.Enderecos.Length > 0 ? pessoa.Enderecos : pessoa.Telefone ?? pessoa.Empresa ?? "");
    }

    internal LinhaAgenda(Compromisso compromisso, Compromisso? data = null)
    {
        Compromisso = compromisso;
        Data = data ?? compromisso;
        Titulo = compromisso.Titulo.Length == 0 ? "Sem título" : compromisso.Titulo;
        Icone = compromisso.Tarefa ? compromisso.Concluido ? Glifos.Marca : Glifos.CaixaDesmarcada : Glifos.Ano;
        Resumo = (compromisso.Remoto?.Ausente == true ? "Ausente no servidor · " : "") +
            (Intercambio.Cancelado(compromisso) ? "Cancelado · " : compromisso.Concluido ? "Concluída · " : "") + CatalogoAgenda.Quando(Data) +
            (SeriesAgenda.Serie(compromisso) ? " · Série" : "");
    }

    internal PessoaCorreio? Pessoa { get; }
    internal Compromisso? Compromisso { get; }
    internal Compromisso? Data { get; }
    internal ReferenciaDav? Remoto => Pessoa?.Remoto ?? Compromisso?.Remoto;
    internal string Conta => Pessoa?.ContaId ?? Compromisso!.ContaId;
    internal string? Origem => Pessoa?.Origem ?? Compromisso?.Origem;
    internal bool Compartilhado => Conta.Length == 0;
    internal bool MesmoItem(LinhaAgenda? outra) => outra != null && Pessoa == outra.Pessoa &&
        Compromisso == outra.Compromisso && Data == outra.Data;
    public string Titulo { get; }
    public string Resumo { get; }
    public string Icone { get; }
    public string Acessivel => Titulo + " · " + Resumo;
    public override string ToString() => Acessivel;
}

public sealed partial class PainelAgenda : UserControl
{
    readonly Window janela;
    readonly CentralCorreio central;
    readonly Compositor compositor;
    readonly Action<string> avisar;
    readonly DispatcherQueueTimer pesquisa;
    readonly AppBarButton editar, excluir, escrever, tarefa, exportar, detalhes, copiar, responder;
    CalendarView? calendario;
    SeriesAgenda series = new();
    DateTime? inicioDasSeries;
    int versaoCalendario;
    CancellationTokenSource? operacao;
    CancellationToken navegacao;
    string conta = "";
    int area;
    int geracao;
    bool preenchendo;
    DateTimeOffset dia = DateTimeOffset.Now.Date;
    LinhaAgenda? Selecionada => Lista.SelectedItem as LinhaAgenda;
    bool Pessoas => area == 1;
    bool Eventos => area == 2;
    bool Tarefas => area == 3;
    string Tipo => Pessoas ? "contato" : Eventos ? "compromisso" : "tarefa";
    bool ContaDisponivel => central.Opcoes.Contas.Any(c => c.Id == conta);
    string? FiltroAtual => Filtro.SelectedItem as string;

    internal PainelAgenda(Window janela, CentralCorreio central, Compositor compositor, Action<string> avisar)
    {
        this.janela = janela;
        this.central = central;
        this.compositor = compositor;
        this.avisar = avisar;
        InitializeComponent();
        Barra.Padding = GeometriaDoMotor.RecuoFaixa;
        Barra.CornerRadius = GeometriaDoMotor.RaioBarra;
        Movimento.SetPressao(Novo, true);
        Movimento.SetPressao(Hoje, true);
        Movimento.SetPressao(Cancelar, true);
        Loaded += (_, _) =>
        {
            Movimento.Faixa(Barra);
            Movimento.Painel(Cabecalho);
            Movimento.Lateral(Mes, esquerda: true);
            Movimento.Painel(Lista);
            Movimento.Lateral(Detalhes);
        };
        pesquisa = DispatcherQueue.CreateTimer();
        pesquisa.Interval = TimeSpan.FromMilliseconds(180);
        pesquisa.IsRepeating = false;
        pesquisa.Tick += (_, _) => Recarregar();

        Novo.Click += (_, _) => _ = ExecutarAsync(ct => EditarAsync(null, ct));
        escrever = Comando("Escrever", Glifos.Despacho, EscreverAsync);
        tarefa = Comando("Concluir", Glifos.Marca, ConcluirAsync);
        responder = Comando("Responder ao convite", Glifos.Responder, ResponderConviteAsync);
        detalhes = Comando("Detalhes", Glifos.Sobre, DetalhesAsync);
        editar = Comando("Editar", Glifos.Editar, ct => EditarAsync(Selecionada, ct));
        excluir = Comando("Excluir", Glifos.Excluir, ExcluirAsync);
        Comandos.PrimaryCommands.Add(new AppBarSeparator { Height = MotorInterface.Altura, VerticalAlignment = VerticalAlignment.Center });
        Comando("Importar", Glifos.Importar, EscolherArquivoAsync);
        exportar = Comando("Exportar", Glifos.Exportar, ExportarAsync);
        Comando("Provedores", Glifos.Engrenagem, ProvedoresAsync);
        copiar = Comando("Salvar cópia local", Glifos.Copiar, CopiarAsync, secundario: true);
        PainelPrancha.EstilarComandos(Comandos);
        foreach (var botao in Comandos.PrimaryCommands.OfType<AppBarButton>())
            botao.RegisterPropertyChangedCallback(AppBarButton.IsInOverflowProperty,
                (alvo, _) => FaixaDeOpcoes.DimensionarComando((AppBarButton)alvo,
                    Comandos.DefaultLabelPosition == CommandBarDefaultLabelPosition.Collapsed));
        Buscar.TextChanged += (_, _) => { if (!preenchendo) pesquisa.Start(); };
        Buscar.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape) { Buscar.Text = ""; e.Handled = true; }
            if (e.Key == VirtualKey.Enter) { pesquisa.Stop(); Recarregar(); e.Handled = true; }
        };
        Filtro.SelectionChanged += async (_, _) =>
        {
            if (preenchendo) return;
            try
            {
                if (Eventos && FiltroAtual != "Todos")
                    await ConferirPeriodoAsync(navegacao);
                Recarregar();
                Movimento.Aba(Lista, 1);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Avisar(e); }
        };
        Dia.DateChanged += (_, e) => { if (!preenchendo && e.NewDate is { } data) EscolherDia(data); };
        Hoje.Click += (_, _) => EscolherDia(DateTimeOffset.Now.Date);
        Lista.SelectionChanged += (_, _) => { if (!preenchendo) MostrarFicha(reposicionar: true); };
        Lista.DoubleTapped += (_, _) => { if (Selecionada != null) _ = ExecutarAsync(DetalhesAsync); };
        Lista.KeyDown += (_, e) =>
        {
            if (Selecionada == null) return;
            if (e.Key == VirtualKey.Enter) { _ = ExecutarAsync(DetalhesAsync); e.Handled = true; }
            else if (e.Key == VirtualKey.Delete && excluir.IsEnabled) { _ = ExecutarAsync(ExcluirAsync); e.Handled = true; }
        };
        Cancelar.Click += (_, _) => operacao?.Cancel();
        SizeChanged += (_, _) => Dimensionar();
        Unloaded += (_, _) =>
        {
            pesquisa.Stop();
            operacao?.Cancel();
        };
    }

    internal async Task<FrameworkElement> AbrirAsync(string contaId, int area, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (area is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(area));
        geracao++;
        pesquisa.Stop();
        operacao?.Cancel();
        navegacao = ct;
        preenchendo = true;
        conta = contaId;
        this.area = area;
        Buscar.Text = "";
        NomeDaArea.Text = Pessoas ? "Pessoas" : Eventos ? "Agenda" : "Tarefas";
        ContaAtual.Text = central.Opcoes.Contas.FirstOrDefault(c => c.Id == conta)?.Endereco ?? "Selecione uma conta";
        Buscar.PlaceholderText = Pessoas ? "Pesquisar pessoas e grupos" : Eventos ? "Pesquisar compromissos" : "Pesquisar tarefas";
        AutomationProperties.SetName(Buscar, Buscar.PlaceholderText);
        Filtro.ItemsSource = Pessoas ? new[] { "Todos", "Contatos", "Grupos", "Neste computador", "Provedores" } :
            Eventos ? ["Próximos", "Dia selecionado", "Todos"] : ["Pendentes", "Hoje", "Atrasadas", "Concluídas", "Todas"];
        Filtro.SelectedIndex = 0;
        Dia.Date = dia;
        Hoje.Visibility = Dia.Visibility = Ver(Eventos);
        escrever.Visibility = Ver(Pessoas);
        tarefa.Visibility = Ver(Tarefas);
        Novo.IsEnabled = ContaDisponivel;
        AutomationProperties.SetName(Novo, (Tarefas ? "Nova " : "Novo ") + Tipo);
        ToolTipService.SetToolTip(Novo, AutomationProperties.GetName(Novo));
        IconeVazio.Glyph = Pessoas ? Glifos.Pessoas : Eventos ? Glifos.Ano : Glifos.Conferir;
        Estado.Text = "Os itens locais ficam neste computador. Use Provedores para conectar e atualizar uma coleção.";
        preenchendo = false;
        await AtualizarCalendarioAsync(ct);
        Recarregar();
        return this;
    }

    AppBarButton Comando(string nome, string icone, Func<CancellationToken, Task> acao, bool secundario = false)
    {
        var botao = new AppBarButton { Label = nome,
            Icon = new FontIcon { Glyph = icone, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] } };
        Movimento.SetPressao(botao, true);
        AutomationProperties.SetName(botao, nome);
        ToolTipService.SetToolTip(botao, nome);
        botao.Click += (_, _) => _ = ExecutarAsync(acao);
        if (secundario) Comandos.SecondaryCommands.Add(botao);
        else Comandos.PrimaryCommands.Add(botao);
        return botao;
    }

    static Visibility Ver(bool mostrar) => mostrar ? Visibility.Visible : Visibility.Collapsed;

    void Dimensionar()
    {
        if (area == 0) return;
        double largura = ActualWidth;
        bool mes = Eventos && largura >= 1040 && ActualHeight >= 555;
        bool ficha = largura >= 650;
        Mes.Visibility = Ver(mes);
        Detalhes.Visibility = Ver(ficha);
        Detalhes.Width = Math.Clamp((largura - (mes ? 332 : 20)) * .52, 288, 680);
        bool compacto = largura < (Eventos ? 920 : 640);
        Grid.SetRow(Faixa, compacto ? 1 : 0);
        Grid.SetColumn(Faixa, compacto ? 0 : 1);
        Grid.SetColumnSpan(Faixa, compacto ? 3 : 1);
        Faixa.Margin = new Thickness(0, compacto ? 8 : 0, 0, 0);
        Faixa.MaxWidth = compacto ? double.PositiveInfinity : largura * .55;
        Buscar.Width = Math.Clamp(largura * (compacto ? .46 : .30), 135, 390);
        ContaAtual.Visibility = Ver(largura >= 405);
        RotuloNovo.Text = largura < 490 ? (Tarefas ? "Nova" : "Novo") : (Tarefas ? "Nova " : "Novo ") + Tipo;
        bool soIcones = largura < 725;
        var posicao = soIcones ? CommandBarDefaultLabelPosition.Collapsed : CommandBarDefaultLabelPosition.Right;
        if (Comandos.DefaultLabelPosition != posicao)
        {
            Comandos.DefaultLabelPosition = posicao;
            foreach (var botao in Comandos.PrimaryCommands.OfType<AppBarButton>())
                FaixaDeOpcoes.DimensionarComando(botao, soIcones);
        }
        if (mes && calendario == null) CriarCalendario();
    }

    DateTime InicioDoPeriodo()
    {
        var alvo = FiltroAtual == "Dia selecionado" ? dia.Date : DateTime.Today;
        var inicio = DateTime.Today.AddMonths(-2);
        return alvo < inicio || alvo > DateTime.Today.AddYears(1) ? alvo.AddMonths(-2) : inicio;
    }

    Task ConferirPeriodoAsync(CancellationToken ct) => inicioDasSeries.HasValue && inicioDasSeries != InicioDoPeriodo()
        ? AtualizarCalendarioAsync(ct) : Task.CompletedTask;

    async Task AtualizarCalendarioAsync(CancellationToken ct)
    {
        var versao = ++versaoCalendario;
        var contaAtual = conta;
        Mes.Children.Clear();
        calendario = null;
        series = new();
        inicioDasSeries = null;
        var agenda = central.Opcoes.Agenda;
        if (Eventos && agenda.Any(a => !a.Tarefa && CatalogoAgenda.DaConta(a.ContaId, contaAtual) && SeriesAgenda.Serie(a)))
        {
            var inicio = InicioDoPeriodo();
            inicioDasSeries = inicio;
            var calculado = await Task.Run(() => SeriesAgenda.Projetar(
                agenda.Where(e => CatalogoAgenda.DaConta(e.ContaId, contaAtual)), inicio, inicio.AddMonths(15), ct), ct);
            ct.ThrowIfCancellationRequested();
            if (versao != versaoCalendario) return;
            series = calculado;
            if (series.NaoExpandidas > 0)
                Estado.Text = (series.NaoExpandidas == 1 ? "Uma série requer conferência." :
                    $"{series.NaoExpandidas} séries requerem conferência.") + " Veja os itens originais em Todos.";
            else if (series.Total > 0)
                Estado.Text = $"Séries de {inicio:MM/yyyy} a {inicio.AddMonths(15):MM/yyyy}. Selecione uma data para consultar outro período.";
        }
        Dimensionar();
    }

    void CriarCalendario()
    {
        var eventos = central.Opcoes.Agenda.Where(e => !e.Tarefa && !e.SemData && CatalogoAgenda.Ativo(e) &&
            CatalogoAgenda.DaConta(e.ContaId, conta)).SelectMany(series.Datas).ToArray();
        var indice = eventos.GroupBy(e => CatalogoAgenda.Data(e, e.Inicio)).ToDictionary(g => g.Key, g => g.Count());
        var variosDias = eventos.Where(e => e.Fim != null && CatalogoAgenda.Data(e, e.Fim.Value) > CatalogoAgenda.Data(e, e.Inicio)).ToArray();
        calendario = new CalendarView
        {
            Language = "pt-BR", SelectionMode = CalendarViewSelectionMode.Single, IsTodayHighlighted = true,
            IsOutOfScopeEnabled = true, NumberOfWeeksInView = 6, FirstDayOfWeek = Windows.Globalization.DayOfWeek.Sunday
        };
        AutomationProperties.SetName(calendario, "Calendário da agenda");
        calendario.CalendarViewDayItemChanging += (vista, e) =>
        {
            if (e.InRecycleQueue) return;
            var data = e.Item.Date.Date;
            int total = indice.GetValueOrDefault(data);
            if (total == 0 && variosDias.Any(a => CatalogoAgenda.Ocorre(a, data))) total = 1;
            if (vista.SelectedBorderBrush is SolidColorBrush marca)
                e.Item.SetDensityColors(Enumerable.Repeat(marca.Color, Math.Min(total, 3)));
        };
        calendario.SelectedDates.Add(dia);
        calendario.SetDisplayDate(dia);
        calendario.SelectedDatesChanged += (_, e) =>
        {
            if (!preenchendo && e.AddedDates.Count > 0) EscolherDia(e.AddedDates[0]);
        };
        Mes.Children.Add(calendario);
    }

    async void EscolherDia(DateTimeOffset data)
    {
        preenchendo = true;
        dia = data.Date;
        Dia.Date = dia;
        Filtro.SelectedIndex = 1;
        if (calendario != null && calendario.SelectedDates.FirstOrDefault().Date != dia.Date)
        {
            calendario.SelectedDates.Clear();
            calendario.SelectedDates.Add(dia);
            calendario.SetDisplayDate(dia);
        }
        preenchendo = false;
        try
        {
            if (Eventos) await ConferirPeriodoAsync(navegacao);
            Recarregar();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Avisar(e); }
    }

    void Recarregar(string? selecionar = null)
    {
        if (area == 0 || preenchendo) return;
        var anterior = Selecionada;
        var hoje = DateTime.Today;
        string busca = Buscar.Text.Trim();
        bool Tem(string? s) => s != null && Pesquisa.Contem(s, busca);
        IEnumerable<LinhaAgenda> itens;
        if (Pessoas)
        {
            itens = central.Opcoes.Pessoas.Where(p => CatalogoAgenda.DaConta(p.ContaId, conta) &&
                (p.Remoto?.Ausente != true || FiltroAtual == "Todos") && (FiltroAtual switch
            {
                "Contatos" => !p.Grupo, "Grupos" => p.Grupo, "Neste computador" => p.Remoto == null,
                "Provedores" => p.Remoto != null, _ => true
            }) && (busca.Length == 0 || Tem(p.Nome) || Tem(p.Enderecos) || Tem(p.Empresa) || Tem(p.Telefone)))
                .OrderBy(p => p.Nome, StringComparer.CurrentCultureIgnoreCase).Select(p => new LinhaAgenda(p));
        }
        else
        {
            bool Mostrar(Compromisso a) => (FiltroAtual is "Todos" or "Todas" || CatalogoAgenda.Ativo(a)) &&
                (FiltroAtual switch
                {
                    "Próximos" => !a.SemData && (CatalogoAgenda.Data(a, a.Inicio) >= hoje || CatalogoAgenda.Ocorre(a, hoje)),
                    "Dia selecionado" => CatalogoAgenda.Ocorre(a, dia.Date),
                    "Pendentes" => !a.Concluido,
                    "Concluídas" => a.Concluido,
                    "Hoje" => !a.Concluido && CatalogoAgenda.Ocorre(a, hoje),
                    "Atrasadas" => !a.SemData && !a.Concluido && CatalogoAgenda.Data(a, a.Fim ?? a.Inicio) < hoje,
                    _ => true
                }) && (busca.Length == 0 || Tem(a.Titulo) || Tem(a.Descricao) || Tem(a.Local));
            IEnumerable<Compromisso> Datas(Compromisso a) =>
                Eventos && FiltroAtual != "Todos" ? series.Datas(a) : [a];
            itens = central.Opcoes.Agenda.Where(a => CatalogoAgenda.DaConta(a.ContaId, conta) && a.Tarefa == Tarefas)
                .SelectMany(m => Datas(m).Where(Mostrar).Select(d => (Modelo: m, Data: d)))
                .OrderBy(p => p.Data.Concluido).ThenBy(p => p.Data.SemData)
                .ThenBy(p => p.Data.Tarefa ? p.Data.Fim ?? p.Data.Inicio : p.Data.Inicio)
                .Select(p => new LinhaAgenda(p.Modelo, p.Data));
        }

        var resultado = itens.ToArray();
        preenchendo = true;
        Lista.ItemsSource = resultado;
        Lista.SelectedItem = resultado.FirstOrDefault(i => selecionar != null ? i.Origem == selecionar : i.MesmoItem(anterior))
            ?? resultado.FirstOrDefault();
        preenchendo = false;
        Subtitulo.Text = FiltroAtual == "Dia selecionado" ? dia.ToString("dddd, dd/MM/yyyy", new System.Globalization.CultureInfo("pt-BR"))
            : busca.Length > 0 ? "Resultados" : Pessoas && FiltroAtual == "Todos" ? "Contatos e grupos" : FiltroAtual ?? "";
        Total.Text = resultado.Length.ToString("N0");
        Vazio.Visibility = Ver(resultado.Length == 0);
        MensagemVazia.Text = busca.Length > 0 ? "Nenhum resultado para esta pesquisa." :
            Eventos ? "Nenhum compromisso neste período." : Pessoas ? "Nenhum contato nesta lista." : "Nenhuma tarefa neste filtro.";
        MostrarFicha(reposicionar: Selecionada?.MesmoItem(anterior) != true);
    }

    bool Conectado(ReferenciaDav? remoto) => remoto == null || Provedores().Any(p =>
        p.Id == remoto.ProvedorId && p.ContaId == conta && p.Ativo &&
        p.Tipo == (Pessoas ? TipoProvedor.CardDav : TipoProvedor.CalDav));

    void MostrarFicha(bool reposicionar = false)
    {
        var item = Selecionada;
        bool editavel = item != null && item.Remoto?.SomenteLeitura != true && item.Remoto?.Ausente != true &&
            item.Compromisso?.FusoPendente != true && Conectado(item.Remoto) && ContaDisponivel;
        detalhes.IsEnabled = exportar.IsEnabled = item != null;
        copiar.IsEnabled = item != null && item.Compromisso?.FusoPendente != true && ContaDisponivel;
        editar.IsEnabled = tarefa.IsEnabled = editavel;
        excluir.IsEnabled = editavel || item?.Remoto?.Ausente == true;
        escrever.IsEnabled = item?.Pessoa?.Enderecos.Length > 0 && central.Opcoes.Contas.Any(c => c.Id == conta && c.Ativa);
        responder.Visibility = Visibility.Collapsed;
        tarefa.Label = item?.Compromisso?.Concluido == true ? "Reabrir" : "Concluir";
        AutomationProperties.SetName(tarefa, tarefa.Label);
        ToolTipService.SetToolTip(tarefa, tarefa.Label);
        if (reposicionar && RolagemFicha.VerticalOffset > 0)
            RolagemFicha.ChangeView(null, 0, null, disableAnimation: true);
        Ficha.Children.Clear();
        if (item == null)
        {
            Ficha.Children.Add(Texto(Pessoas ? "Adicione um contato ou importe uma lista." :
                Eventos ? "Escolha uma data ou crie um compromisso." : "Adicione uma tarefa ou escolha outro filtro."));
            return;
        }
        PreencherFicha(Ficha, item);
        Movimento.Lateral(Ficha);
    }

    static TextBlock Texto(string valor) => new()
    {
        Text = valor, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Left,
        TextTrimming = TextTrimming.None, IsTextSelectionEnabled = true
    };

    void PreencherFicha(StackPanel painel, LinhaAgenda item)
    {
        void Campo(string titulo, string? valor)
        {
            if (string.IsNullOrWhiteSpace(valor)) return;
            painel.Children.Add(new StackPanel { Spacing = 4, Children =
            { new TextBlock { Text = titulo, Style = (Style)Resources["Apoio"] }, Texto(valor) } });
        }
        var titulo = Texto(item.Titulo);
        titulo.Style = (Style)Application.Current.Resources["PmvniTextoSecao"];
        painel.Children.Add(titulo);
        if (item.Pessoa is { } pessoa)
        {
            Campo(pessoa.Grupo ? "Membros do grupo" : "E-mail", pessoa.Enderecos);
            Campo("Telefone", pessoa.Telefone);
            Campo("Empresa", pessoa.Empresa);
        }
        if (item.Compromisso is { } a)
        {
            Campo(a.SemData ? "Prazo" : "Data e hora local", CatalogoAgenda.Quando(item.Data ?? a));
            if (SeriesAgenda.Serie(a)) Campo("Recorrência", "As alterações afetam a série original.");
            Campo("Local", a.Local);
            Campo("Descrição", a.Descricao);
            if (Intercambio.Cancelado(a)) Campo("Situação", a.Tarefa ? "Cancelada" : "Cancelado");
            else if (a.Tarefa) Campo("Situação", a.Concluido ? "Concluída" : "Pendente");
            if (ConviteAgenda.Ler(a) is { } convite)
            {
                Campo(convite.Cancelado ? "Convite cancelado · organizador" : "Organizador", convite.Organizador);
                Campo("Convidados", string.Join(", ", convite.Participantes));
                var endereco = central.Opcoes.Contas.FirstOrDefault(c => c.Id == conta && c.Ativa);
                responder.Visibility = Ver(!a.FusoPendente && endereco != null && a.ContaId == conta && convite.Convidados(endereco).Length > 0);
            }
            else if (a.Ics != null && ClienteAgendaDav.RequerPreservacao(a.Ics))
                Campo("Dados do calendário", "O arquivo original contém campos adicionais. Exporte o ICS para conservar esses dados.");
        }
        string origem = item.Compartilhado ? "Neste computador · Todas as contas" : "Neste computador";
        if (item.Remoto is { } r)
        {
            origem = central.Opcoes.Provedores.FirstOrDefault(p => p.Id == r.ProvedorId)?.Nome ?? "Provedor";
            if (r.Ausente) origem += " · Ausente no servidor, cópia preservada";
            else if (r.SomenteLeitura) origem += " · Somente leitura";
            else if (!Conectado(r)) origem += " · Provedor desativado, cópia preservada";
        }
        Campo("Origem", origem);
    }

    async Task ExecutarAsync(Func<CancellationToken, Task> acao)
    {
        if (operacao != null || navegacao.IsCancellationRequested) return;
        int atual = geracao;
        using var fonte = CancellationTokenSource.CreateLinkedTokenSource(navegacao);
        operacao = fonte;
        Barra.IsHitTestVisible = false;
        try { await acao(fonte.Token); }
        catch (OperationCanceledException) when (fonte.IsCancellationRequested)
        {
            if (atual == geracao) Estado.Text = "Operação cancelada.";
        }
        catch (Exception erro) { if (atual == geracao) Avisar(erro); }
        finally
        {
            operacao = null;
            Barra.IsHitTestVisible = true;
            Progresso.IsActive = false;
            Progresso.Visibility = Cancelar.Visibility = Visibility.Collapsed;
        }
    }

    void Aguardar(string texto, bool cancelavel = true)
    {
        Estado.Text = texto;
        Progresso.IsActive = true;
        Progresso.Visibility = Visibility.Visible;
        Cancelar.Visibility = Ver(cancelavel);
    }

    void Avisar(Exception erro)
    {
        Estado.Text = erro switch
        {
            System.DirectoryServices.Protocols.LdapException or System.DirectoryServices.Protocols.DirectoryOperationException =>
                "Falha no diretório. Confira o servidor, o certificado e o acesso LDAPS.",
            HttpRequestException or OperationCanceledException => "Falha ao contatar o provedor. Confira a conexão e atualize antes de tentar novamente.",
            InvalidOperationException or InvalidDataException or FormatException => erro.Message,
            _ => "Não foi possível concluir a operação. Confira o arquivo, o provedor e as permissões."
        };
        avisar(Estado.Text);
    }
}
