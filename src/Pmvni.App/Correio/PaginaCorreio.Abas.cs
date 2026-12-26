using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    bool montandoAbas;
    void MontarAbas()
    {
        if (!Ativa) return;
        montandoAbas = true;
        try
        {
            for (int i = Abas.TabItems.Count - 1; i >= 1; i--)
                if (Abas.TabItems[i] is TabViewItem { Tag: AbaEmail logica } &&
                    !navegacao.Abas.Any(a => ReferenceEquals(a, logica))) Abas.TabItems.RemoveAt(i);
            TabViewItem selecionar = Entrada;
            foreach (var a in navegacao.Abas)
            {
                var item = Abas.TabItems.OfType<TabViewItem>().FirstOrDefault(i => ReferenceEquals(i.Tag, a));
                if (item == null)
                {
                    var glifo = a.Tipo switch { TipoAbaEmail.Pesquisa => Glifos.Pesquisar,
                        TipoAbaEmail.Anexo => Glifos.Anexar, _ => Glifos.Despacho };
                    var rotulo = RotuloDaAba(a);
                    item = new TabViewItem { Tag = a, IconSource = new FontIconSource { Glyph = glifo },
                        Header = new TextBlock { Text = rotulo, Tag = rotulo, MaxWidth = 510, MaxLines = 1, TextWrapping = TextWrapping.NoWrap, TextAlignment = TextAlignment.Left, TextTrimming = TextTrimming.CharacterEllipsis } };
                    AutomationProperties.SetName(item, a.Titulo);
                    ToolTipService.SetToolTip(item, a.Titulo);
                    Abas.TabItems.Add(item);
                }
                if (ReferenceEquals(a, aba)) selecionar = item;
            }
            Abas.SelectedItem = selecionar;
            LimitarTitulos();
            Navegacao.Visibility = Ver(!somenteAjustes && (navegacao.Abas.Count > 0 || paginaAuxiliar == 0 && navegacao.Pasta != "INBOX"));
            Entrada.Tapped -= ToqueEntrada;
            Entrada.Tapped += ToqueEntrada;
        }
        finally { montandoAbas = false; }
    }

    void ToqueEntrada(object sender, TappedRoutedEventArgs e)
    {
        if (aba == null && !carregando && (paginaAuxiliar != 0 || navegacao.Pasta != "INBOX" ||
            navegacao.Filtro != new FiltroRapido() || navegacao.ListaUnificada != Opcoes.Unificada)) Fazer(EntradaAsync);
    }

    internal Task FecharAbaAtualAsync() => aba == null ? Task.CompletedTask : FecharAbaAsync(aba);
    async Task FecharAbaAsync(AbaEmail atual)
    {
        navegacao.Abas.RemoveAll(a => ReferenceEquals(a, atual));
        if (ReferenceEquals(aba, atual)) await VoltarAsync();
        else MontarAbas();
    }

    void Voltar(object sender, RoutedEventArgs e) => Fazer(VoltarAsync);
    internal async Task VoltarAsync()
    {
        if (paginaAuxiliar != 0 && aba?.Tipo != TipoAbaEmail.Anexo)
        {
            await EntradaAsync();
            return;
        }
        if (aba?.Origem is { } origem && navegacao.Abas.Any(a => ReferenceEquals(a, origem)))
        {
            if (origem.Tipo != TipoAbaEmail.Pesquisa || !MesmaPesquisa(origem))
            {
                await SelecionarAbaAsync(origem);
                return;
            }
            await NavegarAsync(ct =>
            {
                aba = origem;
                Titulo = origem.Titulo;
                PastaAtual.Text = NomeDaLista(origem);
                ResumoTopo = ResumoDaPesquisa(origem, pesquisa!);
                MontarAbas();
                Reagrupar();
                RestaurarLista();
                return Task.CompletedTask;
            });
        }
        else if (aba?.Tipo == TipoAbaEmail.Mensagem && pesquisa == null && resumos.Count > 0)
        {
            await NavegarAsync(ct =>
            {
                aba = null;
                Titulo = PastaAtual.Text;
                ResumoTopo = navegacao.ListaUnificada ? "Todas as contas ativas" : ContaAtual?.Endereco ?? "";
                MontarAbas();
                RestaurarLista();
                return Task.CompletedTask;
            });
        }
        else await AbrirPastaAsync(ContaId, navegacao.Pasta, navegacao.ListaUnificada);
        if (Ativa) Lista.Focus(FocusState.Programmatic);
    }

    async Task SelecionarAbaAsync(AbaEmail a)
    {
        if (a.Tipo == TipoAbaEmail.Pesquisa) { await PesquisarNaAbaAsync(a); return; }
        if (a.Chave is not { } chave) return;
        if (a.Tipo == TipoAbaEmail.Anexo)
        {
            await NavegarAsync(async ct =>
            {
                var m = await Sessao(chave).ResumoAsync(chave, ct);
                ct.ThrowIfCancellationRequested();
                if (a.Parte == ParteHtml) { await ExibirHtmlAsync(a, m, false, ct); return; }
                if (m.Anexos.FirstOrDefault(an => an.Parte == a.Parte) is not { } anexo)
                    throw new InvalidOperationException("O anexo já não está disponível nesta mensagem.");
                await ExibirAnexoAsync(a, m, anexo, ct);
            });
            return;
        }
        if (a.Origem is { Tipo: TipoAbaEmail.Pesquisa } anterior && navegacao.Abas.Contains(anterior))
        {
            if (!MesmaPesquisa(anterior) && !await PrepararAsync(() => PesquisarNaAbaAsync(anterior))) return;
        }
        else
        {
            // Na Entrada unificada, a conta do item pode diferir da conta principal.
            // Preserve a lista que já contém a ocorrência completa, com filtro e rolagem.
            bool naUnificada = navegacao.ListaUnificada && resumos.Any(m => m.Chave == chave);
            if (pesquisa != null || navegacao.Pasta != a.Pasta || resumos.Count == 0 ||
                (ContaId != a.ContaId && !naUnificada))
            {
                if (!await PrepararAsync(() => AbrirPastaAsync(a.ContaId, a.Pasta, selecionada: chave))) return;
            }
        }
        if (!Ativa || !navegacao.Abas.Contains(a)) return;
        await AbrirAlvoAsync(chave, a.Individual, a);
    }

    internal Task PesquisarAsync(string termo)
    {
        if (string.IsNullOrWhiteSpace(termo)) return EntradaAsync();
        return PesquisarNaAbaAsync(navegacao.Abrir(new(TipoAbaEmail.Pesquisa, "Pesquisa · " + termo.Trim(), ContaId,
            navegacao.Pasta, Termo: termo.Trim(), Alcance: navegacao.Alcance)));
    }

    // Os termos podem ser idênticos em duas abas de escopos distintos.
    bool MesmaPesquisa(AbaEmail a) => pesquisa != null && a.ContaId == ContaId &&
        a.Pasta == navegacao.Pasta && a.Alcance == navegacao.Alcance && pesquisa == a.Consulta(Opcoes);

    string ResumoDaPesquisa(AbaEmail a, Pesquisa consulta)
    {
        var filtradas = consulta.Analistas?.Select(e => e.ContaId).Distinct().ToArray();
        return a.Alcance switch
        {
            AlcancePesquisa.Conta => ContaAtual?.Endereco ?? "",
            AlcancePesquisa.Pasta => a.Pasta,
            _ when filtradas is [var conta] => Opcoes.Contas.FirstOrDefault(c => c.Id == conta)?.Endereco ?? "Conta indisponível",
            _ when filtradas is { Length: > 1 } => $"{filtradas.Length} contas selecionadas",
            _ => "Todas as contas ativas"
        };
    }

    Task PesquisarNaAbaAsync(AbaEmail a) => NavegarAsync(async ct =>
    {
        var consulta = a.Consulta(Opcoes);
        navegacao.ContaId = a.ContaId;
        navegacao.Pasta = a.Pasta;
        navegacao.Alcance = a.Alcance;
        navegacao.ListaUnificada = false;
        navegacao.Filtro = new();
        pesquisa = consulta;
        aba = a;
        Titulo = a.Titulo;
        PastaAtual.Text = NomeDaLista(a);
        ConsultaAtual.Text = a.Termo ?? "";
        ResumoTopo = ResumoDaPesquisa(a, consulta);
        LimparLista();
        MontarAbas();
        MontarPastas();
        faixa();
        Dispor();
        await PesquisarPaginaAsync(a, consulta, null, ct);
        ct.ThrowIfCancellationRequested();
        RestaurarLista();
    });

    IReadOnlyList<CursorPesquisa> proximasPesquisas = [];
    bool herancaLimitada;

    async Task PesquisarPaginaAsync(AbaEmail a, Pesquisa consulta, IReadOnlyList<CursorPesquisa>? proximas, CancellationToken ct)
    {
        var ativas = a.Alcance == AlcancePesquisa.Todas ? central.Ativas.ToArray() : [central.Sessao(ContaId)];
        if (ativas.Length == 0) throw new InvalidOperationException("Ative sua conta para pesquisar no servidor.");
        var resultado = await Buscador.BuscarAsync(ativas, consulta, a.Alcance == AlcancePesquisa.Pasta ? a.Pasta : null, ct, proximas);
        ct.ThrowIfCancellationRequested();
        proximasPesquisas = resultado.Proximas;
        herancaLimitada = resultado.HerancaLimitada;
        Mais.Visibility = Ver(proximasPesquisas.Count > 0);
        IncorporarLote(resultado.Itens);
        Reagrupar();
        var falhas = resultado.Avisos.ToList();
        if (a.Alcance == AlcancePesquisa.Todas)
            falhas.AddRange(Opcoes.Contas.Where(c => !central.Ativa(c.Id) &&
                (consulta.Analistas is not { Length: > 0 } selecionados || selecionados.Any(e => e.ContaId == c.Id)))
                .Select(c => c.Endereco + " · conta pausada"));
        if (falhas.Count > 0) Informar("Busca parcial. " + string.Join(" · ", falhas.Take(4)) +
            (falhas.Count > 4 ? $" e mais {falhas.Count - 4} ocorrências." : ""), InfoBarSeverity.Warning);
    }

    Task AtualizarAsync()
    {
        if (paginaAuxiliar > 0) return AreaAsync(paginaAuxiliar);
        if (aba != null) return SelecionarAbaAsync(aba);
        consultadas.Clear();
        pastas.Clear();
        return AbrirPastaAsync(ContaId, navegacao.Pasta, navegacao.ListaUnificada);
    }

    void AbrirFiltros(object sender, RoutedEventArgs e) => MostrarFiltros();

    string? TermoDaPesquisa => aba?.Termo ?? aba?.Origem?.Termo;

    void MostrarFiltros()
    {
        var filtro = navegacao.Filtro;
        var menu = new MenuFlyout();
        if (pesquisa?.Analistas != null)
        {
            menu.Items.Add(MenuEscolherAnalista());
            menu.Items.Add(new MenuFlyoutSeparator());
        }
        void Filtro(string nome, bool ligado, Action<bool> trocar)
        {
            var item = new ToggleMenuFlyoutItem { Text = nome, IsChecked = ligado };
            item.Click += (_, _) => { trocar(item.IsChecked); Reagrupar(); };
            menu.Items.Add(item);
        }
        Filtro("Não lidas", filtro.NaoLidas, ativo => navegacao.Filtro = filtro with { NaoLidas = ativo });
        Filtro("Com estrela", filtro.Estrela, ativo => navegacao.Filtro = filtro with { Estrela = ativo });
        Filtro("Com anexos", filtro.ComAnexos, ativo => navegacao.Filtro = filtro with { ComAnexos = ativo });
        if (!navegacao.ListaUnificada && pesquisa == null) menu.Items.Add(MenuResponsavel(filtro));
        menu.Items.Add(Item("Limpar filtros", Glifos.Limpar, () =>
        {
            AplicarFiltro(new());
            return Task.CompletedTask;
        }));
        menu.Items.Add(new MenuFlyoutSeparator());
        Filtro("Mais antigas primeiro", navegacao.AntigasPrimeiro, ligado => navegacao.AntigasPrimeiro = ligado);
        menu.Items.Add(Item("Busca avançada", Glifos.Inspecionar, BuscaAvancadaAsync));
        menu.Items.Add(Item("Salvar pesquisa", Glifos.Favoritar, () => VistaAsync(null, TermoDaPesquisa)));
        MostrarMenu(menu, Filtrar);
    }

    MenuFlyoutSubItem MenuResponsavel(FiltroRapido filtro)
    {
        var menu = new MenuFlyoutSubItem { Text = "Responsável", Icon = new FontIcon { Glyph = Glifos.Pessoas } };
        var catalogo = Opcoes.Catalogo(ContaId, resumos).Where(x => x.Tipo == TipoEtiqueta.Responsavel).ToArray();
        var comparar = Opcoes.ComparadorEtiquetas(ContaId);
        var repetidos = catalogo.GroupBy(e => e.Nome, StringComparer.CurrentCultureIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        void Incluir(Etiqueta? etiqueta)
        {
            var chave = etiqueta?.Chave ?? "";
            var titulo = etiqueta == null ? "Todas" :
                repetidos.Contains(etiqueta.Nome) ? $"{etiqueta.Nome} · {chave}" : etiqueta.Nome;
            var item = new ToggleMenuFlyoutItem { Text = titulo, IsChecked = comparar.Equals(filtro.Responsavel, chave) };
            item.Click += (_, _) => AplicarFiltro(filtro.Selecionar(chave, catalogo));
            if (etiqueta != null) EstiloEmailComandos.Marcar(item, new(etiqueta, false));
            menu.Items.Add(item);
        }
        Incluir(null);
        if (catalogo.Length <= 16)
        {
            foreach (var etiqueta in catalogo) Incluir(etiqueta);
        }
        else
        {
            if (catalogo.FirstOrDefault(e => comparar.Equals(filtro.Responsavel, e.Chave)) is { } atual) Incluir(atual);
            menu.Items.Add(Item("Pesquisar responsável…", Glifos.Pesquisar, EscolherAsync));
        }
        return menu;

        // O catálogo inteiro fica em uma lista virtualizada, sem um menu por pessoa.
        async Task EscolherAsync()
        {
            if (!Ativa || XamlRoot == null) return;
            var busca = new TextBox { PlaceholderText = "Pesquisar por nome ou chave" };
            AutomationProperties.SetName(busca, busca.PlaceholderText);
            var endereco = ContaAtual?.Endereco ?? "";
            var opcoes = catalogo.Select(e => new OpcaoAnalista(e, endereco, repetidos.Contains(e.Nome))).ToArray();
            var lista = new ListView
            {
                Height = 244, SelectionMode = ListViewSelectionMode.Single,
                Style = EstiloEmailRecursos.Obter("PainelSeletorEmail"),
                ItemTemplate = EstiloEmailRecursos.Modelo("OpcaoAnalistaEmail")
            };
            AutomationProperties.SetName(lista, "Responsáveis da conta");
            var vazio = Legenda("Nenhum responsável encontrado.");
            var dialogo = new ContentDialog { XamlRoot = XamlRoot, Title = "Filtrar por responsável",
                PrimaryButtonText = "Aplicar", CloseButtonText = "Cancelar", IsPrimaryButtonEnabled = false,
                Content = Campos(busca, lista, vazio) };
            lista.SelectionChanged += (_, _) => dialogo.IsPrimaryButtonEnabled = lista.SelectedItem is OpcaoAnalista;
            void Preencher()
            {
                var termo = busca.Text.Trim();
                var visiveis = opcoes.Where(o => termo.Length == 0 || Pesquisa.Contem(o.Nome, termo) ||
                    Pesquisa.Contem(o.Etiqueta.Chave, termo)).ToArray();
                vazio.Visibility = Ver(visiveis.Length == 0);
                lista.ItemsSource = visiveis;
                lista.SelectedItem = visiveis.FirstOrDefault(o => comparar.Equals(o.Etiqueta.Chave, filtro.Responsavel));
            }
            busca.TextChanged += (_, _) => Preencher();
            Preencher();
            if (await dialogos.MostrarAsync(dialogo, Glifos.Pessoas) == ContentDialogResult.Primary && Ativa &&
                lista.SelectedItem is OpcaoAnalista analista && analista.Etiqueta.ContaId == ContaId)
                AplicarFiltro(filtro.Selecionar(analista.Etiqueta.Chave, catalogo));
        }
    }

    async Task BuscaAvancadaAsync()
    {
        if (!Ativa || XamlRoot == null) return;
        var original = BarraPesquisa.Visibility == Visibility.Visible ? ConsultaAtual.Text : TermoDaPesquisa ?? "";
        var filtros = Pesquisa.Separar(original, paraFormulario: true);
        var alcance = Escolha("Pesquisar em", ["Esta pasta", "Esta conta", "Todas as contas ativas"], (int)navegacao.Alcance);
        var termo = new TextBox { Header = "Palavras e filtros", Text = string.Join(' ', filtros.Termos),
            TextWrapping = TextWrapping.Wrap, MaxHeight = 94, PlaceholderText = "Palavra ou frase" };
        var campos = new[] { ("de", "De"), ("para", "Para ou Cc"), ("assunto", "Assunto"),
            ("conteudo", "Conteúdo"), ("pasta", "Pasta"), ("responsavel", "Responsável"), ("etiqueta", "Etiqueta"),
            ("processo", "Processo"), ("arquivo", "Nome do anexo"), ("desde", "A partir de"), ("ate", "Até") };
        var textos = campos.Select(c => new TextBox { Header = c.Item2, Tag = c.Item1,
            Text = filtros.Campos.GetValueOrDefault(c.Item1, "") }).ToArray();
        var lida = new CheckBox { Content = "Não lidas", IsChecked = filtros.NaoLidas };
        var estrela = new CheckBox { Content = "Com estrela", IsChecked = filtros.Estrela };
        var anexo = new CheckBox { Content = "Com anexos", IsChecked = filtros.Anexos };
        var corpo = new ScrollViewer
        {
            Style = VisualDialogos.Estilo("PmvniRolagemFlutuante"),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = EstiloEmailBusca.Montar(alcance, termo, lida, estrela, anexo, textos)
        };
        var dialogo = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Busca avançada", PrimaryButtonText = "Pesquisar",
            CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Primary,
            Style = VisualDialogos.Estilo("PmvniDialogoAcrilico"), BorderThickness = new(1), Content = corpo
        };
        dialogo.Resources["ContentDialogMaxWidth"] = 816d;
        void Dimensionar(object? sender, SizeChangedEventArgs? args)
        {
            if (XamlRoot == null) return;
            corpo.Width = Math.Clamp(XamlRoot.Size.Width - 120, 224, 754);
            corpo.MaxHeight = Math.Clamp(XamlRoot.Size.Height - 272, 146, 610);
        }
        var inicio = Consulta();
        Dimensionar(null, null);
        RaizCorreio.SizeChanged += Dimensionar;
        try
        {
            if (await dialogos.MostrarAsync(dialogo, Glifos.Pesquisar) != ContentDialogResult.Primary || !Ativa) return;
        }
        finally { RaizCorreio.SizeChanged -= Dimensionar; }
        navegacao.Alcance = (AlcancePesquisa)alcance.SelectedIndex;
        var nova = Consulta();
        await PesquisarAsync(nova == inicio ? original : nova);

        string Consulta()
        {
            var consulta = new List<string> { termo.Text.Trim() };
            if (lida.IsChecked == true) consulta.Add("é:não-lido");
            if (estrela.IsChecked == true) consulta.Add("é:estrela");
            if (anexo.IsChecked == true) consulta.Add("tem:anexo");
            consulta.AddRange(textos.Where(t => !string.IsNullOrWhiteSpace(t.Text))
                .Select(t => $"{t.Tag}:\"{t.Text.Trim().Replace("\"", "")}\""));
            return string.Join(" ", consulta).Trim();
        }
    }
}
