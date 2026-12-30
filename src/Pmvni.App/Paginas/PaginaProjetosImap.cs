using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;
using Windows.System;

namespace Pmvni.App;

/// <summary>Consulta os metadados da pasta privada. Apenas a janela acessa a conta e transfere os PDFs.</summary>
internal sealed partial class PaginaProjetosImap : UserControl
{
    public event Action? Voltar;
    public event Action? Atualizar;
    public event Action<ProjetoImap>? Abrir;
    public event Action<ProjetoImap>? Salvar;
    public event Action<ProjetoImap>? EnviarEmail;
    public event Action<ProjetoImap>? Copiar;
    public event Action<ProjetoImap>? CopiarNome;
    public event Action<ProjetoImap>? Excluir;

    internal Grid TopoDaFaixa { get; } = new();
    readonly Button atualizar, abrir, salvar;
    readonly InfoBar aviso = new() { Severity = InfoBarSeverity.Error, Visibility = Visibility.Collapsed };
    readonly ProgressRing anel = new() { Width = 18, Height = 18, IsActive = false };
    readonly TextBlock andamento = Texto("", "PmvniSecondaryTextStyle");
    readonly TextBox pesquisa = new() { Style = Estilo("PmvniCampoPesquisa"), PlaceholderText = "Pesquisar número ou nome" };
    readonly StackPanel anos = new() { Orientation = Orientation.Horizontal, Spacing = 9, Padding = new Thickness(5, 3, 5, 6) };
    readonly Button numero = new() { Style = Estilo("PmvniOrdenacaoProcessos") };
    readonly Button nome = new() { Style = Estilo("PmvniOrdenacaoProcessos") };
    readonly ListView processos = Lista("Processos", "Meus processos");
    readonly ListView vias = Lista("Vias", "Projetos aprovados e despachos do processo selecionado");
    readonly ListView despachos = Lista("Despachos", "Despachos do processo selecionado");
    readonly SelectorBar abas = new() { Padding = MotorInterface.SemRecuo, MinHeight = 36, Visibility = Visibility.Collapsed };
    readonly SelectorBarItem abaVias = new() { Text = "Projeto aprovado" };
    readonly SelectorBarItem abaDespachos = new() { Text = "Despachos" };
    readonly TextBlock quantidade = Texto("", "PmvniSecondaryTextStyle");
    readonly TextBlock titulo = Texto("", "PmvniAjusteTitulo");
    readonly TextBlock detalhe = Texto("", "PmvniSecondaryTextStyle");
    readonly TextBlock vazio = Texto("", "PmvniSecondaryTextStyle");
    readonly TextBlock vazioDespachos = Texto("", "PmvniSecondaryTextStyle");
    readonly TextBlock totalVias = Texto("", "PmvniSecondaryTextStyle");
    readonly TextBlock totalDespachos = Texto("", "PmvniSecondaryTextStyle");
    readonly ComboBox compacto = new() { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Escolha o processo" };
    Grupo[] grupos = [];
    int? ano;
    bool ocupado, sincronizando, porNome, estreito, crescente, alternando;
    Via? Selecionada => vias.SelectedItem as Via ?? despachos.SelectedItem as Via;

    public PaginaProjetosImap()
    {
        var cabecalho = Texto("Processos aprovados", "PmvniTituloPaginaStyle");
        AutomationProperties.SetHeadingLevel(cabecalho, AutomationHeadingLevel.Level1);
        TopoDaFaixa.Children.Add(cabecalho);
        TopoDaFaixa.Children.Add(Texto("Projetos aprovados e despachos da conta de e-mail", "PmvniSecondaryTextStyle"));
        Button Comando(string id, string rotulo, string glifo, string dica, Action executar, bool destaque = false)
        {
            var botao = new Button { Content = rotulo };
            Identificar(botao, id, rotulo);
            IconeDeAcao.SetGlifo(botao, glifo);
            FaixaDeOpcoes.ComoComandoDaFaixa(botao, destaque);
            Dicas.Aplicar(botao, rotulo, dica);
            botao.Click += (_, _) => executar();
            TopoDaFaixa.Children.Add(botao);
            return botao;
        }
        Comando("Voltar", "Retornar", Glifos.Voltar, "Volta a Relatórios.", () => Voltar?.Invoke());
        atualizar = Comando("Atualizar", "Atualizar", Glifos.Atualizar, "Atualiza a lista da pasta de e-mail.", () => Atualizar?.Invoke());
        abrir = Comando("Abrir", "Abrir PDF", Glifos.Abrir, "Abre o PDF selecionado.", () => Acionar(Abrir), true);
        salvar = Comando("Salvar", "Salvar cópia…", Glifos.SalvarComo, "Escolhe onde salvar o PDF selecionado.", () => Acionar(Salvar));

        Identificar(pesquisa, "Busca", "Pesquisar número ou nome");
        Identificar(numero, "Numero", "Ordenar por processo");
        Identificar(nome, "Nome", "Ordenar por requerente");
        Identificar(compacto, "Seletor", "Processo selecionado");
        Identificar(aviso, "Aviso", "Aviso de processos aprovados");
        Identificar(abas, "Abas", "Arquivos do processo");
        AutomationProperties.SetLiveSetting(andamento, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(quantidade, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(vazio, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(vazioDespachos, AutomationLiveSetting.Polite);
        aviso.Closed += (_, _) =>
        {
            if (aviso.IsOpen) return;
            aviso.Visibility = Visibility.Collapsed;
            Comandos();
        };
        pesquisa.TextChanged += (_, _) => Exibir();
        numero.Click += (_, _) => Ordenar(false);
        nome.Click += (_, _) => Ordenar(true);
        processos.SelectionChanged += (_, _) => Escolher(processos);
        compacto.SelectionChanged += (_, _) => Escolher(compacto);
        processos.ContainerContentChanging += PrepararLinha;
        abas.Items.Add(abaVias);
        abas.Items.Add(abaDespachos);
        abas.SelectedItem = abaVias;
        abas.SelectionChanged += (_, _) =>
        {
            if (alternando) return;
            var lista = abas.SelectedItem == abaDespachos ? despachos : vias;
            Selecionar(lista.SelectedItem as Via ?? lista.Items.FirstOrDefault() as Via);
        };
        LigarLista(vias);
        LigarLista(despachos);
        Content = MontarPagina();
        Mostrar([]);
    }

    void LigarLista(ListView lista)
    {
        lista.SelectionChanged += (_, _) =>
        {
            if (alternando) return;
            if (lista.SelectedItem is Via via) Selecionar(via);
            else Comandos();
        };
        lista.ContextRequested += AoPedirMenu;
        lista.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter || e.OriginalSource is Button || lista.SelectedItem is not Via) return;
            e.Handled = true;
            Acionar(Abrir);
        };
        lista.DoubleTapped += (_, e) =>
        {
            if (Linha(e.OriginalSource, ignorarBotao: true) is not { } linha || ViaNaLinha(lista, linha) is not Via via) return;
            e.Handled = true;
            Selecionar(via);
            Acionar(Abrir);
        };
        lista.ContainerContentChanging += PrepararLinha;
    }

    // A faixa trabalha com um PDF de cada vez, inclusive ao trocar de aba ou de largura.
    void Selecionar(Via? via)
    {
        alternando = true;
        try
        {
            vias.SelectedItem = via?.Item.Despacho == false ? via : null;
            despachos.SelectedItem = via?.Item.Despacho == true ? via : null;
            if (via is not null) abas.SelectedItem = via.Item.Despacho ? abaDespachos : abaVias;
        }
        finally { alternando = false; }
        Comandos();
    }

    public void Mostrar(IReadOnlyList<ProjetoImap> itens)
    {
        aviso.IsOpen = false;
        grupos = Agrupar(itens);
        if (ano is not null && !grupos.Any(g => g.Ano == ano)) ano = null;
        MontarAnos();
        Exibir();
        Ocupado("");
    }

    public void Ocupado(string texto)
    {
        ocupado = !string.IsNullOrWhiteSpace(texto);
        if (ocupado) aviso.IsOpen = false;
        andamento.Text = texto;
        anel.IsActive = ocupado;
        anel.Visibility = andamento.Visibility = ocupado ? Visibility.Visible : Visibility.Collapsed;
        atualizar.IsEnabled = !ocupado;
        vias.IsEnabled = despachos.IsEnabled = !ocupado;
        Comandos();
    }

    public void Avisar(string texto)
    {
        Ocupado("");
        aviso.Title = "Processos aprovados";
        aviso.Message = texto;
        aviso.Visibility = Visibility.Visible;
        aviso.IsOpen = true;
        Comandos();
    }

    void Comandos()
    {
        abrir.IsEnabled = salvar.IsEnabled = !ocupado && Selecionada is not null;
        vazio.Visibility = vias.Items.Count == 0 && !ocupado && !aviso.IsOpen ? Visibility.Visible : Visibility.Collapsed;
        vazioDespachos.Visibility = despachos.Items.Count == 0 && !ocupado && !aviso.IsOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    void Acionar(Action<ProjetoImap>? acao)
    {
        if (!ocupado && Selecionada is Via via) acao?.Invoke(via.Item);
    }

    void MontarAnos()
    {
        anos.Children.Clear();
        var filtros = new List<(Button Botao, int? Ano)>();
        void Adicionar(int? valor, int total)
        {
            var ativo = ano == valor;
            var botao = new Button { Content = $"{valor?.ToString() ?? "Todos"} · {total}",
                Style = Estilo(ativo ? "PmvniBaseDestaque" : "PmvniBaseButton") };
            Identificar(botao, "Ano" + (valor?.ToString() ?? "Todos"), $"{botao.Content}{(ativo ? ", selecionado" : "")}");
            filtros.Add((botao, valor));
            botao.Click += (_, _) =>
            {
                if (valor == ano) return;
                ano = valor;
                foreach (var filtro in filtros)
                {
                    var selecionado = filtro.Ano == ano;
                    filtro.Botao.Style = Estilo(selecionado ? "PmvniBaseDestaque" : "PmvniBaseButton");
                    AutomationProperties.SetName(filtro.Botao, $"{filtro.Botao.Content}{(selecionado ? ", selecionado" : "")}");
                }
                Exibir();
            };
            anos.Children.Add(RelevoUI.Envolver(botao, () => ano == valor));
        }
        Adicionar(null, grupos.Length);
        foreach (var grupo in grupos.GroupBy(p => p.Ano).OrderByDescending(g => g.Key))
            Adicionar(grupo.Key, grupo.Count());
    }

    void Ordenar(bool requerente)
    {
        crescente = porNome == requerente ? !crescente : requerente;
        porNome = requerente;
        Exibir();
    }

    void Exibir()
    {
        var anterior = (processos.SelectedItem as Grupo)?.Chave;
        var filtrados = Filtrar();
        var atual = filtrados.FirstOrDefault(g => g.Chave == anterior) ?? filtrados.FirstOrDefault();
        var seta = crescente ? " ↑" : " ↓";
        numero.Content = "Processo" + (porNome ? "" : seta);
        nome.Content = "Requerente" + (porNome ? seta : "");
        quantidade.Text = filtrados.Length == 1 ? "1 processo" : $"{filtrados.Length:N0} processos";
        sincronizando = true;
        try
        {
            processos.ItemsSource = compacto.ItemsSource = filtrados;
            processos.SelectedItem = compacto.SelectedItem = atual;
        }
        finally { sincronizando = false; }
        if (atual is not null && !estreito && processos.IsLoaded) processos.ScrollIntoView(atual);
        MostrarVias(atual);
    }

    void Escolher(Selector origem)
    {
        if (sincronizando || origem.SelectedItem is not Grupo escolhido) return;
        sincronizando = true;
        try { processos.SelectedItem = compacto.SelectedItem = escolhido; }
        finally { sincronizando = false; }
        MostrarVias(escolhido);
    }

    void MostrarVias(Grupo? grupo)
    {
        static string Contagem(int n) => n == 1 ? "1 arquivo" : $"{n:N0} arquivos";
        var anterior = Selecionada?.Item;
        Via[] documentos = grupo?.Vias ?? [];
        Via[] etapas = grupo?.Despachos ?? [];
        titulo.Text = grupo?.ToString() ?? (grupos.Length == 0 ? "Nenhum processo no e-mail" : "Nenhum processo encontrado");
        detalhe.Text = Contagem(documentos.Length + etapas.Length);
        totalVias.Text = Contagem(documentos.Length);
        totalDespachos.Text = Contagem(etapas.Length);
        vazio.Text = "Nenhum projeto aprovado.";
        vazioDespachos.Text = "Nenhum despacho.";
        alternando = true;
        try
        {
            vias.SelectedItem = despachos.SelectedItem = null;
            vias.ItemsSource = documentos;
            despachos.ItemsSource = etapas;
        }
        finally { alternando = false; }
        Selecionar(documentos.Concat(etapas).FirstOrDefault(v => anterior is not null && v.Item.Pasta == anterior.Pasta &&
            v.Item.Validade == anterior.Validade && v.Item.Uid == anterior.Uid && v.Item.Hash == anterior.Hash)
            ?? documentos.FirstOrDefault() ?? etapas.FirstOrDefault());
    }

    static ListViewItem? Linha(object origem, bool ignorarBotao = false)
    {
        for (var visual = origem as DependencyObject; visual is not null and not ListView; visual = VisualTreeHelper.GetParent(visual))
        {
            if (ignorarBotao && visual is Button) return null;
            if (visual is ListViewItem item) return item;
        }
        return null;
    }

    static Via? ViaNaLinha(ListView lista, ListViewItem linha)
    {
        int indice = lista.IndexFromContainer(linha);
        return indice >= 0 && indice < lista.Items.Count ? lista.Items[indice] as Via : null;
    }

    void AoPedirMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        if (ocupado || sender is not ListView lista) return;
        var alvo = Linha(e.OriginalSource);
        // Apenas a tecla de menu pode usar o foco da lista. Clique em área vazia não age sobre a seleção antiga.
        if (alvo is null && lista.SelectedIndex >= 0 && !e.TryGetPosition(lista, out _)) alvo = lista.ContainerFromIndex(lista.SelectedIndex) as ListViewItem;
        if (alvo is null || ViaNaLinha(lista, alvo) is not Via via) return;
        e.Handled = true;
        var menu = MenuDaVia(via);
        if (e.TryGetPosition(alvo, out var ponto)) menu.ShowAt(alvo, new FlyoutShowOptions { Position = ponto });
        else menu.ShowAt(alvo);
    }

    MenuFlyout MenuDaVia(Via via)
    {
        Selecionar(via);
        var menu = PartesDoMotor.CriarMenu();
        void Entrada(string rotulo, string glifo, Action<ProjetoImap>? executar)
        {
            var item = new MenuFlyoutItem { Text = rotulo, Icon = Icone(glifo) };
            item.Click += (_, _) =>
            {
                // O menu captura a via exata. Uma atualização da pasta invalida os comandos do menu antigo.
                if (!ocupado && ReferenceEquals(Selecionada, via)) executar?.Invoke(via.Item);
            };
            menu.Items.Add(item);
        }
        Entrada("Abrir PDF", Glifos.Abrir, Abrir);
        Entrada("Salvar cópia…", Glifos.SalvarComo, Salvar);
        Entrada("Enviar por e-mail…", Glifos.Enviar, EnviarEmail);
        Entrada("Copiar arquivo", Glifos.Copiar, Copiar);
        Entrada("Copiar nome", Glifos.Documento, CopiarNome);
        menu.Items.Add(new MenuFlyoutSeparator());
        Entrada("Mover para a lixeira…", Glifos.Excluir, Excluir);
        return menu;
    }
}
