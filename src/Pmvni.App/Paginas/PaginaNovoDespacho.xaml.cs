using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Página Novo despacho (desenho §10.4): só a parte visual e o desenho da prévia, da janela do grupo e das páginas do PDF.
/// Quem decide e grava é a janela (<c>MainWindow.NovoDespacho.cs</c>) com a <see cref="SessaoNovoDespacho"/>.</summary>
public sealed partial class PaginaNovoDespacho : UserControl
{
    readonly List<CheckBox> caixasPaginas = [];

    public PaginaNovoDespacho()
    {
        InitializeComponent();
        // Fechar, Gerar e Cancelar ficam à mesma distância da borda lateral e da borda mais próxima.
        var recuo = MotorInterface.RecuoEditor.Bottom;
        ConteudoOrigem.Padding = new Thickness(recuo, recuo, recuo, 8);
        AreaAutomatico.Padding = new Thickness(recuo, 8, recuo, 8);
        var raioAcao = Math.Min(MotorInterface.Raio.TopLeft, MotorInterface.Altura / 2);
        PainelOrigem.CornerRadius = new CornerRadius(GeometriaDoMotor.RaioExterno(raioAcao, recuo, PainelOrigem.BorderThickness.Bottom));
        ControleZoom.ValueChanged += (_, e) =>
        {
            if (!atualizandoZoom) EnviarDocumento(new { tipo = "barra", versao = versaoFolha, acao = "zoom", valor = e.NewValue });
        };
        Loaded += (_, _) => AtualizarDicasDaEdicao();
        PainelEdicao.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => { AcomodarRodape(); AtualizarFaltando(); });
        AcomodarRodape();
    }

    /// <summary>As caixas "Conferi a página N", na ordem das páginas.</summary>
    internal IReadOnlyList<CheckBox> CaixasDasPaginas => caixasPaginas;

    internal IReadOnlyList<string> LinhasFaltando { get; private set; } = [];

    internal void MostrarFaltando(IReadOnlyList<string> faltando)
    {
        LinhasFaltando = faltando;
        TextoFaltando.Text = string.Join(Environment.NewLine, faltando.Select(f => "• " + f));
        TextoFaltandoRodape.Text = "Falta preencher: " + string.Join(" · ", faltando);
        AtualizarFaltando();
    }

    /// <summary>Os botões do rodapé (Gerar, Gravar, Voltar, Cancelar) ficam no pé do painel lateral enquanto ele está à vista; na
    /// conferência, sem o painel, voltam para o rodapé da página. Assim a barra de zoom da folha fica no fim da janela.</summary>
    void AcomodarRodape()
    {
        var noPainel = PainelEdicao.Visibility == Visibility.Visible;
        var (destino, outro) = noPainel ? (VagaRodapePainel, VagaRodapePagina) : (VagaRodapePagina, VagaRodapePainel);
        if (ReferenceEquals(destino.Child, Rodape)) return;
        outro.Child = null;
        destino.Child = Rodape;
        // No painel, Gerar e Cancelar dividem toda a largura. Na conferência há espaço para o aviso à esquerda.
        Grid.SetColumn(AcoesRodape, noPainel ? 0 : 1);
        Grid.SetColumnSpan(AcoesRodape, noPainel ? 2 : 1);
        AcoesRodape.ColumnDefinitions[0].Width = AcoesRodape.ColumnDefinitions[2].Width =
            noPainel ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        var recuo = ConteudoOrigem.Padding.Left;
        Rodape.Padding = noPainel ? new Thickness(recuo, 8, recuo, recuo) : new Thickness(2, 8, 2, 2);
    }

    /// <summary>As pendências ficam no painel lateral; no rodapé, numa linha, só quando o painel não está à vista (conferência).</summary>
    void AtualizarFaltando()
    {
        var ha = LinhasFaltando.Count > 0;
        var painel = PainelEdicao.Visibility == Visibility.Visible;
        PainelFaltando.Visibility = ha ? Visibility.Visible : Visibility.Collapsed;
        TextoFaltandoRodape.Visibility = ha && !painel ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Passo 1 e 2 à vista (o 2 só com o rascunho pronto) ou o passo 3.</summary>
    internal void MostrarPasso(PassoNovoDespacho passo, bool soPdf)
    {
        if (passo != PassoNovoDespacho.Conteudo) AvisoRecuperado.IsOpen = false;
        var conferencia = passo == PassoNovoDespacho.Conferencia;
        PainelEdicao.Visibility = conferencia ? Visibility.Collapsed : Visibility.Visible;
        PainelConferencia.Visibility = conferencia ? Visibility.Visible : Visibility.Collapsed;
        if (passo != PassoNovoDespacho.Conteudo) OcultarDocumento();
        BotaoGerar.Visibility = conferencia ? Visibility.Collapsed : Visibility.Visible;
        BotaoGravar.Visibility = conferencia ? Visibility.Visible : Visibility.Collapsed;
        BotaoVoltar.Visibility = conferencia && !soPdf ? Visibility.Visible : Visibility.Collapsed;
        if (passo != PassoNovoDespacho.Conteudo) MostrarFaltando([]);
        if (passo == PassoNovoDespacho.Origem) { BotaoGerar.IsEnabled = false; }
        AtualizarDicasDaEdicao();
    }

    /// <summary>A faixa de aviso da página (<see cref="AvisoMensagem"/>), com ou sem um botão de ação (2026-12-07: "Cancelar o resumo",
    /// "Tentar o resumo de novo"). O botão de um aviso anterior nunca fica no seguinte.</summary>
    internal void MostrarAviso(InfoBarSeverity severidade, string titulo, string mensagem, string? rotuloAcao = null, Action? acao = null)
    {
        AvisoMensagem.ActionButton = rotuloAcao is null || acao is null ? null : BotaoDoAviso(rotuloAcao, acao);
        AvisoMensagem.Severity = severidade;
        AvisoMensagem.Title = titulo;
        AvisoMensagem.Message = mensagem;
        AvisoMensagem.AbrirAviso();
    }

    internal void MostrarRecuperacao(DateTimeOffset? gravadoEm)
    {
        if (gravadoEm is { } quando) AvisoRecuperado.Message = RascunhosGuardados.Recuperado(quando);
        AvisoRecuperado.IsOpen = gravadoEm.HasValue;
    }

    static Button BotaoDoAviso(string rotulo, Action acao)
    {
        var b = new Button { Content = rotulo };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, rotulo);
        b.Click += (_, _) => acao();
        return b;
    }

    /// <summary>A página limpa, para um despacho novo (ou para o Gerar PDF de um que já existe).</summary>
    internal void Reiniciar(string titulo)
    {
        TextoTitulo.Text = titulo;
        // A lista de processos será relida. As sugestões anteriores pertencem à sessão encerrada.
        CaixaBuscaProcesso.IsSuggestionListOpen = false;
        CaixaBuscaProcesso.Text = "";
        CaixaBuscaProcesso.ItemsSource = null;
        SeloConferencia.Visibility = Visibility.Visible;
        TextoTituloConferencia.Text = "Conferência";
        AvisoBloqueio.IsOpen = false;
        AvisoRascunho.IsOpen = false;
        AvisoMensagem.IsOpen = false;
        AvisoMensagem.ActionButton = null;
        LimparConferencia();
        MostrarPasso(PassoNovoDespacho.Origem, false);
    }

    internal void LimparConferencia()
    {
        AvisoErros.IsOpen = false;
        AvisoSemPdf.IsOpen = false;
        TextoFontes.Text = "";
        TextoPaginas.Text = "";
        BotaoMarcarTodas.Visibility = Visibility.Collapsed;
        ListaPaginas.Children.Clear();
        caixasPaginas.Clear();
        BotaoGravar.IsEnabled = false;
        BotaoGravar.Content = "Gravar na pasta do processo";
        AtualizarDicaDeGravacao("Aguarde a preparação do documento.");
    }

    internal void MostrarBloqueios(IReadOnlyList<string> bloqueios)
    {
        AvisoBloqueio.Title = bloqueios.Count == 1 ? "O despacho não pode ser emitido" : $"O despacho não pode ser emitido ({bloqueios.Count} motivos)";
        AvisoBloqueio.Message = string.Join(Environment.NewLine, bloqueios);
        if (bloqueios.Count == 0) AvisoBloqueio.IsOpen = false;
        else AvisoBloqueio.AbrirAviso();
    }

    /// <summary>Cada página do PDF (600 DIP de largura) com a sua caixa "Conferi a página N".</summary>
    internal void MostrarPaginas(IReadOnlyList<ImageSource> paginas, Action<int, bool> conferida)
    {
        ListaPaginas.Children.Clear();
        caixasPaginas.Clear();
        for (var i = 0; i < paginas.Count; i++)
        {
            var n = i + 1;
            var caixa = new CheckBox { Content = $"Conferi a página {n}" };
            caixa.Checked += (_, _) => conferida(n, true);
            caixa.Unchecked += (_, _) => conferida(n, false);
            caixasPaginas.Add(caixa);
            var bloco = new StackPanel { Spacing = 16 };
            var imagem = new Image { Source = paginas[i], Width = 600, Stretch = Stretch.Uniform };
            AutomationProperties.SetName(imagem, $"Página {n} do PDF");
            bloco.Children.Add(new Border
            {
                Child = imagem,
                Style = (Style)Application.Current.Resources["PmvniFolha"],
            });
            bloco.Children.Add(caixa);
            ListaPaginas.Children.Add(bloco);
        }
        BotaoMarcarTodas.Visibility = paginas.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TextoPaginas.Text = paginas.Count switch
        {
            0 => "As páginas do PDF não estão disponíveis para conferência.",
            1 => "Confira a página do PDF antes de gravar.",
            _ => $"Confira as {paginas.Count} páginas do PDF antes de gravar.",
        };
    }

    internal void MostrarEspera(OperacaoEditor? operacao)
    {
        Espera.Visibility = operacao is null ? Visibility.Collapsed : Visibility.Visible;
        Anel.IsActive = operacao is not null;
        TituloEspera.Text = operacao?.Titulo ?? "";
        TextoEspera.Text = operacao?.Detalhe ?? "";
        BotaoInterromper.Visibility = operacao?.Cancelavel == true ? Visibility.Visible : Visibility.Collapsed;
        BotaoCancelar.IsEnabled = BotaoVoltar.IsEnabled = operacao is null;
        if (operacao is not null) BotaoGerar.IsEnabled = BotaoGravar.IsEnabled = false;
        AtualizarDicasDaEdicao();
        if (operacao is not null) AtualizarDicaDeGravacao("Aguarde a operação em andamento.");
    }

    internal void AtualizarDicasDaEdicao()
    {
        const string aguardar = "Aguarde a operação em andamento.";
        DicasDeBotoesDoDespacho.Atualizar(BotaoGerar, Espera.Visibility == Visibility.Visible ? aguardar
            : LinhasFaltando.Count > 0 ? "Complete os campos indicados em “Falta preencher” no painel lateral." : "Defina a origem do despacho primeiro.");
        DicasDeBotoesDoDespacho.Atualizar(BotaoVoltar, aguardar);
        DicasDeBotoesDoDespacho.Atualizar(BotaoCancelar, aguardar);
        DicasDeBotoesDoDespacho.Atualizar(FecharOrigem, aguardar);
    }

    internal void AtualizarDicaDeGravacao(string? motivo)
    {
        var nome = BotaoGravar.Content as string ?? "Gravar despacho";
        if (Dicas.De(BotaoGravar)?.Titulo != nome)
            Dicas.Aplicar(BotaoGravar, nome, "Grava o documento gerado na pasta de destino.");
        DicasDeBotoesDoDespacho.Atualizar(BotaoGravar, motivo);
    }
}
