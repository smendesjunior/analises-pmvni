using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    void EstilizarAbaUI(TabViewItem item)
    {
        item.Margin = new Thickness(0,0,6,0);
        item.CornerRadius = new CornerRadius(16);
        item.Loaded += (_,_) => PintarAbaUI(item);
        item.ActualThemeChanged += (_,_) => PintarAbaUI(item);
        item.PointerEntered += (_,_) => PintarAbaUI(item,true);
        item.PointerExited += (_,_) => PintarAbaUI(item);
    }
    void PintarAbaUI(TabViewItem item, bool sobre=false)
    {
        if(!item.IsLoaded || VisualTreeHelper.GetChildrenCount(item)==0 ||
            VisualTreeHelper.GetChild(item,0) is not Grid raiz) return;
        bool selecionada = ReferenceEquals(item, Abas.SelectedItem);
        raiz.CornerRadius = new CornerRadius(16);
        raiz.BorderThickness = new Thickness(1);
        raiz.BorderBrush = selecionada ? AparenciaDoMotor.Pincel(item,"PmvniLinhaVidro") : null;
        raiz.Background = AparenciaDoMotor.Pincel(item,sobre ? "PmvniItemSobre" :
            selecionada ? "PmvniVidroCartao" : "PmvniVidroPainel");
        if(raiz.FindName("TabContainer") is Grid area) area.CornerRadius=new(16);
        if(raiz.FindName("CloseButton") is Button fechar)
        {
            fechar.MinWidth=fechar.MinHeight=0;
            fechar.Width=fechar.Height=24;
            fechar.Padding=new(0);
            fechar.CornerRadius=new(12);
            fechar.HorizontalContentAlignment=HorizontalAlignment.Center;
            fechar.VerticalContentAlignment=VerticalAlignment.Center;
        }
    }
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
                    var glifo = a.Tipo switch { TipoAbaEmail.Pesquisa => a.EtiquetaExata == null ? Glifos.Pesquisar : Glifos.Etiqueta,
                        TipoAbaEmail.Anexo => Glifos.Anexar, _ => Glifos.Despacho };
                    var rotulo = RotuloDaAba(a);
                    item = new TabViewItem { Tag = a, IconSource = new FontIconSource { Glyph = glifo },
                        Header = new TextBlock { Text = rotulo, Tag = rotulo, MaxWidth = 510, MaxLines = 1, TextWrapping = TextWrapping.NoWrap, TextAlignment = TextAlignment.Left, TextTrimming = TextTrimming.CharacterEllipsis } };
                    AutomationProperties.SetName(item, a.Titulo);
                    ToolTipService.SetToolTip(item, a.Titulo);
                    EstilizarAbaUI(item);
                    Abas.TabItems.Add(item);
                }
                else if (a.EtiquetaExata != null && item.Header is TextBlock texto && !Equals(texto.Tag, a.Titulo))
                {
                    texto.Tag = texto.Text = a.Titulo;
                    AutomationProperties.SetName(item, a.Titulo);
                    ToolTipService.SetToolTip(item, a.Titulo);
                }
                if (ReferenceEquals(a, abaEmAbertura ?? aba)) selecionar = item;
            }
            var pasta = ListaPrincipal();
            var nome = pasta == null || pasta.Pasta == "INBOX" ? "Entrada" :
                NomePasta(PastasDe(pasta.ContaId).FirstOrDefault(p => p.Nome == pasta.Pasta), pasta.Pasta);
            if (Entrada.Header is not TextBlock atual || atual.Text != nome)
            {
                Entrada.Header = new TextBlock { Text = nome, MaxWidth = 186, MaxLines = 1,
                    TextTrimming = TextTrimming.CharacterEllipsis };
                AutomationProperties.SetName(Entrada, nome);
                ToolTipService.SetToolTip(Entrada, nome);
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
        // SelectionChanged pode ter acabado de restaurar a lista neste mesmo toque.
        // Não reinicie o filtro nem encaminhe a pasta restaurada para a Entrada.
        if (aba == null && !carregando && paginaAuxiliar != 0) Fazer(EntradaAsync);
    }

    OrdenacaoListaEmail OrdenacaoAtual => new(ordemMensagens, ordemInversa,
        Prioridades.SelectedItem is { } atual ? Math.Max(0, Prioridades.Items.IndexOf(atual)) : 0);

    void MemorizarLista() => navegacao.MemorizarLista(aba, navegacao.Posicoes.GetValueOrDefault(EnderecoLista),
        resumos.Count, OrdenacaoAtual);

    void AplicarEstadoLista(EstadoListaEmail estado)
    {
        if (!navegacao.MesmaPasta(estado)) return;
        navegacao.RestaurarLista(estado);
        ordemMensagens = estado.Ordenacao.Ordem;
        ordemInversa = estado.Ordenacao.Inversa;
        int indice = estado.Ordenacao.Prioridade;
        if (UsarPrioridade && indice >= 0 && indice < Prioridades.Items.Count && Prioridades.SelectedItem != Prioridades.Items[indice])
            Prioridades.SelectedItem = Prioridades.Items[indice];
        navegacao.Posicoes[EnderecoLista] = estado.Posicao;
    }

    EstadoListaEmail? ListaPrincipal()
    {
        if (paginaAuxiliar != 0) return null;
        if (aba == null) return navegacao.CapturarLista(0, resumos.Count, OrdenacaoAtual);
        var leitura = aba.Tipo == TipoAbaEmail.Anexo ? aba.Origem : aba;
        if (leitura is { Tipo: TipoAbaEmail.Mensagem, Origem: null, Lista: { } inicial }) return inicial;
        return navegacao.UltimaPasta;
    }

    Task SelecionarListaAsync() => ListaPrincipal() is { } pasta && central.Ativa(pasta.ContaId)
        ? RetomarListaAsync(null, pasta) : EntradaAsync();

    internal Task FecharAbaAtualAsync() => (abaEmAbertura ?? aba) is { } atual ? FecharAbaAsync(atual) : Task.CompletedTask;
    async Task FecharAbaAsync(AbaEmail atual)
    {
        if (!navegacao.FecharAba(atual, aba, abaEmAbertura)) MontarAbas();
        else if (ReferenceEquals(aba, atual)) await VoltarAsync();
        else
        {
            // O leitor anterior já foi desmontado. Restaure-o e cancele a abertura pendente.
            if (aba != null && navegacao.Aberta(aba)) await SelecionarAbaAsync(aba);
            else await SelecionarListaAsync();
        }
    }

    void Voltar(object sender, RoutedEventArgs e) => Fazer(VoltarAsync);
    internal async Task VoltarAsync()
    {
        if (paginaAuxiliar != 0 && aba?.Tipo != TipoAbaEmail.Anexo)
        {
            await EntradaAsync();
            return;
        }
        var origem = navegacao.OrigemAberta(aba);
        if (origem is { Tipo: TipoAbaEmail.Pesquisa })
            await RetomarListaAsync(origem, aba?.Lista ?? aba?.Origem?.Lista ?? origem.Lista);
        else if (origem != null) await SelecionarAbaAsync(origem);
        else await SelecionarListaAsync();
    }

    async Task RetomarListaAsync(AbaEmail? consulta, EstadoListaEmail? estado)
    {
        // Ao voltar diretamente da leitura, a coleção virtualizada e seus
        // cursores continuam disponíveis. Não refaça a busca ou a LIST.
        if (!Ativa || consulta != null && !navegacao.Aberta(consulta)) return;
        if (consulta != null && (!MesmaPesquisa(consulta) || consulta.EtiquetaExata != null && situacaoEtiqueta != null ||
            ReferenceEquals(aba, consulta) && abaEmAbertura == null))
        {
            // Restaure filtros e posição na própria consulta. Uma segunda
            // navegação apagaria o aviso de busca parcial ou interrompida.
            await PesquisarNaAbaAsync(consulta, estado);
            return;
        }
        if (consulta == null && estado != null && (pesquisa != null || !navegacao.MesmaPasta(estado) || paginaAuxiliar != 0))
        {
            await AbrirPastaAsync(estado.ContaId, estado.Pasta, estado.Unificada, retomada: estado);
            return;
        }
        await NavegarAsync(async ct =>
        {
            aba = consulta;
            Titulo = consulta?.Titulo ?? PastaAtual.Text;
            if (consulta != null)
            {
                PastaAtual.Text = NomeDaLista(consulta);
                ResumoTopo = ResumoDaPesquisa(consulta, pesquisa!);
            }
            else ResumoTopo = navegacao.ListaUnificada ? "Todas as contas ativas" : ContaAtual?.Endereco ?? "";
            if (estado != null) AplicarEstadoLista(estado);
            MontarAbas();
            Dispor();
            Reagrupar();
            await ConcluirRetomadaAsync(consulta, estado, ct);
        });
    }

    async Task ConcluirRetomadaAsync(AbaEmail? consulta, EstadoListaEmail? estado, CancellationToken ct)
    {
        // Ao voltar da leitura, conserve os resultados clicados e retome a etapa
        // automática que estava em curso, inclusive nas pesquisas de texto.
        if (retomarPesquisa && consulta != null && pesquisa != null && proximasPesquisas.Count > 0)
            await PesquisarPaginaAsync(consulta, pesquisa, proximasPesquisas, ct);
        else if (estado is { Posicao: > 0 } && resumos.Count < estado.Carregadas && navegacao.MesmaPasta(estado))
        {
            if (consulta != null && pesquisa != null && proximasPesquisas.Count != 0)
                await PesquisarPaginaAsync(consulta, pesquisa, proximasPesquisas, ct);
            else if (consulta == null && cursores.Count != 0) await ProximaAsync(ct);
            ct.ThrowIfCancellationRequested();
        }
        RestaurarLista(focar: true);
    }

    async Task SelecionarAbaAsync(AbaEmail a)
    {
        if (!navegacao.Aberta(a)) return;
        if (a.Tipo == TipoAbaEmail.Pesquisa)
        {
            var estado = ReferenceEquals(aba, a) ? navegacao.CapturarLista(Rolagem(Lista)?.VerticalOffset ?? 0, resumos.Count, OrdenacaoAtual) :
                ReferenceEquals(aba?.Origem, a) ? aba?.Lista : a.Lista;
            await RetomarListaAsync(a, estado);
            return;
        }
        if (a.Chave is not { } chave) return;
        if (a.Tipo == TipoAbaEmail.Anexo)
        {
            await NavegarAsync(async ct =>
            {
                var m = await Sessao(chave).ResumoAsync(chave, ct);
                ct.ThrowIfCancellationRequested();
                if (!navegacao.Aberta(a)) return;
                if (a.Parte == ParteHtml) { await ExibirHtmlAsync(a, m, false, ct); return; }
                if (m.Anexos.FirstOrDefault(an => an.Parte == a.Parte) is not { } anexo)
                    throw new InvalidOperationException("O anexo já não está disponível nesta mensagem.");
                await ExibirAnexoAsync(a, m, anexo, ct);
            }, destino: a);
            return;
        }
        if (navegacao.OrigemAberta(a) is { Tipo: TipoAbaEmail.Pesquisa } anterior)
        {
            if (!MesmaPesquisa(anterior) && !await PrepararAsync(() => PesquisarNaAbaAsync(anterior))) return;
        }
        else
        {
            var lista = a.Origem == null ? a.Lista : null;
            var conta = lista?.ContaId ?? a.ContaId;
            var pasta = lista?.Pasta ?? a.Pasta;
            var unificada = lista?.Unificada ?? false;
            if (pesquisa != null || paginaAuxiliar != 0 || navegacao.Pasta != pasta ||
                ContaId != conta || navegacao.ListaUnificada != unificada)
            {
                if (!await PrepararAsync(() => AbrirPastaAsync(conta, pasta, unificada))) return;
            }
        }
        if (!Ativa || !navegacao.Aberta(a)) return;
        await AbrirAlvoAsync(chave, a.Individual, a);
    }

    internal void PesquisarPeloCampo(string termo) => Fazer(() => PesquisarAsync(termo));

    internal Task PesquisarAsync(string termo, AlcancePesquisa? alcance = null)
    {
        if (string.IsNullOrWhiteSpace(termo)) return EntradaAsync();
        return PesquisarNaAbaAsync(navegacao.Abrir(new(TipoAbaEmail.Pesquisa, "Pesquisa · " + termo.Trim(), ContaId,
            navegacao.Pasta, Termo: termo.Trim(), Alcance: alcance ?? navegacao.Alcance)));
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

    Task PesquisarNaAbaAsync(AbaEmail a, EstadoListaEmail? retomada = null) => NavegarAsync(async ct =>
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
        CampoPesquisa.Text = a.Termo ?? "";
        ResumoTopo = ResumoDaPesquisa(a, consulta);
        LimparLista();
        if (ListaDeEspera)
        {
            ordemMensagens = OrdemMensagens.Espera;
            ordemInversa = false;
        }
        if (retomada != null) AplicarEstadoLista(retomada);
        MontarAbas();
        MontarPastas();
        faixa();
        Dispor();
        if (consulta.EtiquetaExata is { } marca) await CarregarEtiquetaAsync(marca, ct);
        else await PesquisarPaginaAsync(a, consulta, null, ct);
        ct.ThrowIfCancellationRequested();
        if (retomada != null) await ConcluirRetomadaAsync(a, retomada, ct);
        else RestaurarLista();
    }, destino: a);

    IReadOnlyList<CursorPesquisa> proximasPesquisas = [];
    bool retomarPesquisa;
    CancellationToken buscaEmCurso;
    bool ResultadosDisponiveis => aba?.Tipo == TipoAbaEmail.Pesquisa && alvo == null &&
        linhas.Count > 0 && !buscaEmCurso.IsCancellationRequested && transicao?.Token == buscaEmCurso;
    bool herancaLimitada;

    async Task PesquisarPaginaAsync(AbaEmail a, Pesquisa consulta, IReadOnlyList<CursorPesquisa>? proximas, CancellationToken ct)
    {
        consulta = consulta.ComEstadosDe(Opcoes, DateTimeOffset.Now);
        var ativas = a.Alcance == AlcancePesquisa.Todas ? central.Ativas.ToArray() : [central.Sessao(ContaId)];
        if (ativas.Length == 0) throw new InvalidOperationException("Ative sua conta para pesquisar no servidor.");
        if (linhas.Count == 0) ListaVazia.Text = "Pesquisando nas pastas…";
        var falhas = new List<string>();
        var pasta = a.Alcance == AlcancePesquisa.Pasta ? a.Pasta : null;
        Mais.Content = "Continuar pesquisa";
        buscaEmCurso = ct;
        try
        {
            await foreach (var resultado in Buscador.EtapasPesquisaAsync(ativas, consulta, pasta, proximas, ct))
            {
                ct.ThrowIfCancellationRequested();
                proximasPesquisas = resultado.Proximas;
                // Se a leitura interromper um lote automático, prossiga ao voltar.
                // Uma falha ou um cancelamento explícito permanece sob controle do usuário.
                retomarPesquisa = resultado.ProximaEtapaAutomatica &&
                    falhas.Count == 0 && resultado.Avisos.Count == 0;
                herancaLimitada = resultado.HerancaLimitada;
                falhas.AddRange(resultado.Avisos);
                Mais.Visibility = Ver(proximasPesquisas.Count > 0);
                if (resultado.Itens.Count > 0) IncorporarLote(resultado.Itens);
                if (resultado.Itens.Count > 0 || !resultado.ProximaEtapaAutomatica) Reagrupar();
                if (resultado.ProximaEtapaAutomatica)
                {
                    Situacao.Text = $"Pesquisando nas pastas…  ·  {linhas.Count:N0} resultados";
                    if (linhas.Count == 0) ListaVazia.Text = "Pesquisando nas pastas…";
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (Ativa && transicao?.Token == ct && ReferenceEquals(aba, a) && linhas.Count == 0) ListaVazia.Text = "Pesquisa cancelada.";
            throw;
        }
        finally
        {
            if (buscaEmCurso == ct) buscaEmCurso = default;
        }
        ct.ThrowIfCancellationRequested();
        if (a.Alcance == AlcancePesquisa.Todas)
            falhas.AddRange(Opcoes.Contas.Where(c => !central.Ativa(c.Id) && consulta.IncluiConta(c.Id) &&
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
        var menu = PartesDoMotor.CriarMenu();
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
        Filtro("Mais antigas primeiro", navegacao.AntigasPrimeiro, ligado => { ordemMensagens = OrdemMensagens.Data; navegacao.AntigasPrimeiro = ligado; });
        menu.Items.Add(Item("Busca avançada", Glifos.Inspecionar, BuscaAvancadaAsync));
        if (pesquisa?.EtiquetaExata == null)
            menu.Items.Add(Item("Salvar pesquisa", Glifos.Favoritar, () => VistaAsync(null, TermoDaPesquisa)));
        MostrarMenu(menu, Filtrar);
    }

    MenuFlyoutSubItem MenuResponsavel(FiltroRapido filtro)
    {
        var menu = new MenuFlyoutSubItem { Text = "Responsável", Icon = new FontIcon { Glyph = Glifos.Pessoas } };
        var catalogo = Opcoes.Catalogo(ContaId, resumos, ChavesDaEntrada(ContaId)).Where(x => x.Tipo == TipoEtiqueta.Responsavel).ToArray();
        var comparar = Opcoes.ComparadorEtiquetas(ContaId);
        var repetidos = catalogo.GroupBy(e => e.Nome, StringComparer.CurrentCultureIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        void Incluir(Etiqueta? etiqueta)
        {
            var chave = etiqueta?.Chave ?? "";
            var titulo = etiqueta == null ? "Todas" : etiqueta.Rotulo(repetidos.Contains(etiqueta.Nome));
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
        var original = CampoPesquisa.Text;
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
            Style = VisualDialogos.Estilo("PmvniDialogoAcrilico"), BorderThickness = MotorInterface.Borda, Content = corpo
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
        var nova = Consulta();
        await PesquisarAsync(nova == inicio ? original : nova, (AlcancePesquisa)alcance.SelectedIndex);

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
