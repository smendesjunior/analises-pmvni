using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;

namespace Pmvni.App;

/// <summary>Organiza os comandos existentes. Ao reduzir a janela, só mudam
/// as células da grade, preservando o foco, os controles e a ordem de leitura.</summary>
internal sealed class EstiloEmailAjustes
{
    readonly Style estilo;
    readonly StackPanel contas = new() { Spacing = 8 };
    readonly StackPanel preferencias = new() { Spacing = 8 };
    internal ScrollViewer Painel { get; }

    internal EstiloEmailAjustes(Style estilo, Button adicionar, Button? organizar)
    {
        this.estilo = estilo;
        var grade = new Grid { Margin = new(8), RowSpacing = 8 };
        grade.ColumnDefinitions.Add(new() { Width = new(1.12, GridUnitType.Star) });
        var coluna = new ColumnDefinition { Width = new(0) };
        grade.ColumnDefinitions.Add(coluna);
        // A ação segue o mesmo recuo e a mesma rolagem dos cartões. Vem primeiro também no Tab.
        if (organizar != null)
        {
            var acoesGerais = new EstiloEmailFaixa { Espaco = 10 };
            acoesGerais.Children.Add(organizar);
            acoesGerais.Children.Add(PaginaCorreio.Legenda("Veja quais pastas de analistas podem ser reunidas na Entrada de cada conta."));
            grade.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Grid.SetColumnSpan(acoesGerais, 2);
            grade.Children.Add(acoesGerais);
        }
        int linhaContas = grade.RowDefinitions.Count;
        grade.RowDefinitions.Add(new() { Height = GridLength.Auto });
        grade.RowDefinitions.Add(new() { Height = GridLength.Auto });
        Grid.SetRow(contas, linhaContas);
        Grid.SetRow(preferencias, linhaContas + 1);
        grade.Children.Add(contas);
        grade.Children.Add(preferencias);
        grade.SizeChanged += (_, args) =>
        {
            bool duas = args.NewSize.Width >= 772;
            if (duas == (Grid.GetColumn(preferencias) == 1)) return;
            grade.ColumnSpacing = duas ? 12 : 0;
            coluna.Width = duas ? new(1, GridUnitType.Star) : new(0);
            Grid.SetColumn(preferencias, duas ? 1 : 0);
            Grid.SetRow(preferencias, duas ? linhaContas : linhaContas + 1);
        };
        Painel = new ScrollViewer
        {
            Content = grade, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        if (organizar == null)
        {
            contas.Children.Add(Cabecalho("Conecte seu e-mail"));
            Inserir(contas, [PaginaCorreio.Legenda("Leia e responda no Editor. As mensagens e os rascunhos ficam nas pastas do servidor IMAP."), adicionar], adicionar);
        }
        else contas.Children.Add(Cabecalho("Contas de e-mail", adicionar));
    }

    static Grid Cabecalho(string texto, FrameworkElement? acao = null)
    {
        var titulo = new TextBlock { Text = texto, FontSize = Tipografia.Grupo, TextAlignment = TextAlignment.Left,
            Style = (Style)Application.Current.Resources["PmvniTextoSecao"],
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetHeadingLevel(titulo, AutomationHeadingLevel.Level2);
        var cabecalho = new Grid { MinHeight = 32, ColumnSpacing = 6 };
        cabecalho.ColumnDefinitions.Add(new());
        cabecalho.Children.Add(titulo);
        if (acao != null)
        {
            cabecalho.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            Grid.SetColumn(acao, 1);
            cabecalho.Children.Add(acao);
        }
        return cabecalho;
    }

    void Inserir(StackPanel coluna, UIElement[] conteudo, Button? acao = null)
    {
        var bloco = new StackPanel { Spacing = 7 };
        foreach (var filho in conteudo)
        {
            bloco.Children.Add(filho);
        }
        var cartao = new Border { Child = bloco, Style = estilo, Padding = new(13, 10, 13, 10) };
        if (acao != null)
        {
            // Só a borda vizinha à linha de ações acompanha o botão. O canto
            // junto ao texto mantém a forma de cartão, inclusive em duas colunas.
            bool topo = conteudo[0] == acao;
            var recuo = cartao.Padding.Bottom;
            cartao.Padding = new(recuo);
            acao.SizeChanged += (_, args) =>
            {
                var interno = Math.Min(acao.CornerRadius.TopLeft, args.NewSize.Height / 2);
                var raio = GeometriaDoMotor.RaioExterno(interno, recuo, cartao.BorderThickness.Bottom);
                var normal = MotorInterface.RaioCartao;
                cartao.CornerRadius = topo ? new(raio, raio, normal.BottomRight, normal.BottomLeft)
                    : new(normal.TopLeft, normal.TopRight, raio, raio);
            };
        }
        coluna.Children.Add(cartao);
    }

    static TextBlock Linha(string texto, bool titulo = false, int linhas = 1)
    {
        var campo = PaginaCorreio.Legenda(texto, titulo);
        campo.TextWrapping = linhas > 1 ? TextWrapping.WrapWholeWords : TextWrapping.NoWrap;
        campo.MaxLines = linhas;
        campo.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTipService.SetToolTip(campo, texto);
        return campo;
    }

    internal void Conta(Conta conta, bool ativa, Button configurar, DropDownButton gerenciar)
    {
        bool semNome = string.IsNullOrWhiteSpace(conta.Nome);
        string nome = semNome ? conta.Endereco : conta.Nome;
        var sigla = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            FontWeight = Tipografia.PesoForte };
        EstiloEmailAvatar.SetNome(sigla, nome);
        AutomationProperties.SetAccessibilityView(sigla, AccessibilityView.Raw);
        var cabecalho = new Grid { ColumnSpacing = 8 };
        cabecalho.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        cabecalho.ColumnDefinitions.Add(new());
        cabecalho.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        cabecalho.Children.Add(new Border { Child = sigla, Width = 34, Height = 34, CornerRadius = MotorInterface.RaioAreaBusca });
        var dados = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titulo = Linha(nome, true);
        AutomationProperties.SetHeadingLevel(titulo, AutomationHeadingLevel.Level3);
        dados.Children.Add(titulo);
        if (!semNome)
        {
            // O endereço distingue remetentes homônimos na navegação por títulos.
            AutomationProperties.SetName(titulo, $"{nome} · {conta.Endereco}");
            var endereco = Linha(conta.Endereco);
            AutomationProperties.SetAccessibilityView(endereco, AccessibilityView.Raw);
            dados.Children.Add(endereco);
        }
        Grid.SetColumn(dados, 1);
        cabecalho.Children.Add(dados);
        var icone = new FontIcon { Glyph = ativa ? Glifos.Marca : Glifos.Pausado, FontSize = Tipografia.Glifo12 };
        AutomationProperties.SetAccessibilityView(icone, AccessibilityView.Raw);
        var situacao = new Border
        {
            Style = (Style)Application.Current.Resources[ativa ? "PmvniSeloSucesso" : "PmvniSeloAtencao"],
            Padding = new(7, 3, 8, 3), VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children =
            {
                icone,
                new TextBlock { Text = ativa ? "Ativa" : "Pausada", FontSize = Tipografia.Legenda, FontWeight = Tipografia.PesoForte }
            } }
        };
        Pilulas.SetAdaptar(situacao, true);
        Grid.SetColumn(situacao, 2);
        cabecalho.Children.Add(situacao);
        var descricao = (ativa ? "" : "Autenticação necessária. ") + $"IMAP {conta.Imap.Host}   ·   SMTP {conta.Smtp.Host}";
        AutomationProperties.SetName(configurar, (ativa ? "Servidores e acesso" : "Conectar conta") + " · " + conta.Endereco);
        AutomationProperties.SetName(gerenciar, "Gerenciar " + conta.Endereco);
        ToolTipService.SetToolTip(configurar, conta + "\n" + descricao);
        ToolTipService.SetToolTip(gerenciar, conta.ToString());
        var acoes = new EstiloEmailFaixa { Espaco = 7, Children = { configurar, gerenciar } };
        Inserir(contas, [cabecalho, Linha(descricao, linhas: 2), acoes], configurar);
    }

    internal void Migracao(Button recuperar)
    {
        contas.Children.Add(Cabecalho("Migração e recuperação"));
        Inserir(contas, [PaginaCorreio.Legenda("Consulte o relatório e os itens já guardados neste computador."), recuperar], recuperar);
    }

    internal void Avisos(ToggleSwitch avisar, CheckBox previa, CheckBox semSom)
    {
        preferencias.Children.Add(Cabecalho("Avisos do Windows"));
        AutomationProperties.SetName(avisar, "Notificar novas mensagens");
        avisar.Header = null;
        avisar.OnContent = avisar.OffContent = "Notificar novas mensagens";
        var opcoes = new EstiloEmailFaixa { Espaco = 16, Children = { previa, semSom },
            Visibility = avisar.IsOn ? Visibility.Visible : Visibility.Collapsed };
        avisar.Toggled += (_, _) => Movimento.JanelaFlutuante(opcoes, avisar.IsOn);
        Inserir(preferencias, [avisar, opcoes, PaginaCorreio.Legenda("Com o Editor aberto, o aviso leva à conversa. Para receber desde a abertura, habilite Iniciar E-mail em Ajustes › Geral.")]);
    }

    internal void Processos(Button processos, ToggleSwitch acompanhar)
    {
        preferencias.Children.Add(Cabecalho("Meus processos"));
        const string ajuda = "Escolha as etiquetas do analista em cada conta que deseja acompanhar. " +
            "Em Acompanhar, os envios sem resposta aparecem do mais antigo ao mais recente. " +
            "Mantenha o Editor aberto para receber o lembrete após 5 dias úteis.";
        acompanhar.OnContent = acompanhar.OffContent = "Acompanhar automaticamente";
        AutomationProperties.SetName(acompanhar, "Acompanhar Meus processos automaticamente");
        AutomationProperties.SetHelpText(acompanhar, ajuda);
        processos.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(processos, "Meus processos · escolher analista");
        Inserir(preferencias, [acompanhar, PaginaCorreio.Legenda(ajuda), processos], processos);
    }

    internal void Computador(Button vistas, Button imagens)
    {
        preferencias.Children.Add(Cabecalho("Neste computador"));
        var acoes = new List<UIElement>();
        foreach (var botao in new[] { vistas, imagens })
        {
            botao.HorizontalAlignment = HorizontalAlignment.Stretch;
            botao.HorizontalContentAlignment = HorizontalAlignment.Left;
            ToolTipService.SetToolTip(botao, AutomationProperties.GetName(botao));
            acoes.Add(botao);
        }
        acoes.Add(PaginaCorreio.Legenda("Larguras, densidade, lembretes, regras e silenciamento ficam protegidos na sua conta do Windows."));
        Inserir(preferencias, [.. acoes], vistas);
    }
}
