using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // As dimensões vêm de várias fontes na mesma passada de layout. Só ler as medidas
    // finais fora dela. A posição de um botão também pode mudar por causa do vizinho.
    void ObservarLayoutDaJanela()
    {
        const AjusteDeLayout titulo = AjusteDeLayout.Margens | AjusteDeLayout.Regioes;
        const AjusteDeLayout pesquisa = AjusteDeLayout.Pesquisa | AjusteDeLayout.Regioes;
        const AjusteDeLayout largura = AjusteDeLayout.Largura | AjusteDeLayout.Regioes;

        void Observar(FrameworkElement controle, AjusteDeLayout motivos)
        {
            controle.SizeChanged += (_, _) => filaDeLayout.Solicitar(motivos);
            controle.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => filaDeLayout.Solicitar(motivos));
        }

        XamlRoot? raizObservada = null;
        double escala = 0;
        void MudouRaiz(XamlRoot sender, XamlRootChangedEventArgs args)
        {
            var mudouEscala = sender.RasterizationScale != escala;
            escala = sender.RasterizationScale;
            filaDeLayout.Solicitar(titulo | largura | AjusteDeLayout.Lista |
                (mudouEscala ? AjusteDeLayout.Escala : AjusteDeLayout.Nenhum));
        }
        void Desligar()
        {
            if (raizObservada is not null) raizObservada.Changed -= MudouRaiz;
            raizObservada = null;
        }
        BarraTitulo.Loaded += (_, _) =>
        {
            Desligar();
            raizObservada = BarraTitulo.XamlRoot;
            if (raizObservada is not null)
            {
                escala = raizObservada.RasterizationScale;
                raizObservada.Changed += MudouRaiz;
            }
            filaDeLayout.Solicitar(titulo | largura | AjusteDeLayout.Atalho | AjusteDeLayout.Dica);
        };
        BarraTitulo.Unloaded += (_, _) => Desligar();
        Closed += (_, _) => Desligar();

        Raiz.SizeChanged += (_, _) => filaDeLayout.Solicitar(largura | titulo | AjusteDeLayout.Lista);
        Observar(BlocoCad, pesquisa);
        Observar(BlocoProcesso, pesquisa);
        Observar(SeloGravacao, pesquisa);
        Observar(GrupoOcorrencias, pesquisa);
        Observar(GrupoHistorico, pesquisa);
        Observar(GrupoAparencia, pesquisa);
        GrupoHistorico.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => filaDeLayout.Solicitar(largura));
        Observar(MolduraAnalise, pesquisa);
        BotaoAnalise.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => filaDeLayout.Solicitar(largura));
        TextoPesquisa.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
        {
            TextoPesquisa.Visibility = string.IsNullOrEmpty(TextoPesquisa.Text) ? Visibility.Collapsed : Visibility.Visible;
            filaDeLayout.Solicitar(pesquisa);
        });
        AtalhoPesquisa.SizeChanged += (_, _) => filaDeLayout.Solicitar(AjusteDeLayout.Atalho);
        Observar(BlocoFerramentas, AjusteDeLayout.Regioes);
        foreach (var controle in ControlesDoTitulo)
            Observar(controle, controle == MolduraPesquisa
                ? AjusteDeLayout.Atalho | AjusteDeLayout.Dica | AjusteDeLayout.Regioes : AjusteDeLayout.Regioes);
    }

    void AplicarLayoutPendente()
    {
        var ajustesPendentes = filaDeLayout.Retirar();
        if (fechada || BarraTitulo.XamlRoot is null) return;
        bool Precisa(AjusteDeLayout ajuste) => (ajustesPendentes & ajuste) != 0;
        if (Precisa(AjusteDeLayout.Escala))
        {
            AplicarUI();
            Raiz.InvalidateMeasure();
        }
        if (Precisa(AjusteDeLayout.Largura))
        {
            MolduraAnalise.Visibility = BotaoAnalise.Visibility;
            AplicarLargura(Raiz.ActualWidth);
            DimensoesUI();
        }
        else if (Precisa(AjusteDeLayout.Pesquisa)) AjustarPesquisa(Raiz.ActualWidth);
        if (Precisa(AjusteDeLayout.Atalho) && AtalhoPesquisa.ActualHeight > 0 && MolduraPesquisa.ActualHeight > 0)
        {
            var recuo = GeometriaDoMotor.Recuo(MolduraPesquisa.ActualHeight / 2,
                AtalhoPesquisa.ActualHeight / 2, MolduraPesquisa.BorderThickness.Right);
            if (AtalhoPesquisa.Margin.Right != recuo) AtalhoPesquisa.Margin = new(0, 0, recuo, 0);
        }
        if (Precisa(AjusteDeLayout.Dica | AjusteDeLayout.Largura | AjusteDeLayout.Atalho))
        {
            AjustarLarguraDaDica();
            var medida = MolduraPesquisa.ActualWidth;
            if (medida > 0)
            {
                TextoPesquisa.MaxWidth = LayoutDaJanela.LimiteResultado(medida);
                CaixaPesquisa.PlaceholderText = medida >= 460 ? PesquisaGeral.Placeholder : "Pesquisar…";
                ExibirAtalhoPesquisa(moduloAtual, medida);
            }
        }
        if (Precisa(AjusteDeLayout.JanelaGrupo) && JanelaGrupoAberta) PosicionarJanelaGrupo();
        if (Precisa(AjusteDeLayout.Lista | AjusteDeLayout.Regioes) && ListaGeralAberta) PosicionarListaGeral();
    }

    /// <summary>Aplica os rótulos da faixa e reparte a largura entre os controles do cabeçalho.</summary>
    void AplicarLargura(double largura)
    {
        if (double.IsNaN(largura) || largura <= 0) largura = Raiz.ActualWidth;
        Faixa.Compacta = LayoutDaJanela.FaixaCompacta(largura, ajustes.FaixaRotulos, moduloAtual, compactoPdf);
        if (moduloAtual == Modulo.Pdf)
            Faixa.DefinirRotulo(IdRecolherFaixaPdf, Faixa.Compacta ? "Expandir faixa" : "Recolher faixa");
        BlocoProcesso.MaxWidth = BlocoCad.MaxWidth = largura < 1250 ? 180 : 300;
        TextoRequerente.Visibility = largura < 1300 || string.IsNullOrEmpty(TextoRequerente.Text)
            ? Visibility.Collapsed : Visibility.Visible;
        var seloCompacto = largura < 1300;
        TextoGravacao.Visibility = seloCompacto ? Visibility.Collapsed : Visibility.Visible;
        SeloGravacao.Width = seloCompacto ? 32 : double.NaN;
        SeloGravacao.Padding = seloCompacto ? new Thickness(0) : new Thickness(10, 0, 10, 0);
        AjustarPesquisa(largura);
        if (sessao is not null) AjustarPropriedadesALargura();
    }

    FrameworkElement[]? controlesDaBarraDeTitulo;
    FrameworkElement[] ControlesDoTitulo => controlesDaBarraDeTitulo ??=
        [BlocoProcesso, BlocoCad, SeloGravacao, BotaoAnalise, BotaoDesfazer, BotaoRefazer, MolduraPesquisa,
         BotaoPesquisaAnterior, BotaoPesquisaProxima, FaixaVoceSabia, BotaoAparencia];

    void AjustarPesquisa(double largura)
    {
        if (double.IsNaN(largura) || largura <= 0) largura = Raiz.ActualWidth;
        if (largura <= 0) return;
        TamanhoAparenciaUI(largura);
        GrupoAparencia.Visibility = GrupoTemaRapido.Visibility = Visibility.Visible;
        TextoAparencia.Visibility = largura > 1110 ? Visibility.Visible : Visibility.Collapsed;
        var escala = Raiz.XamlRoot?.RasterizationScale ?? 1;
        var botoes = LayoutDaJanela.MargensDoTitulo(AppWindow.TitleBar.LeftInset, AppWindow.TitleBar.RightInset, escala);
        var direita = Math.Max(148, (botoes?.Direita ?? 0) + 6);
        MargemSistemaDireita.MinWidth = direita;
        MargemSistemaEsquerda.Width = new(botoes?.Esquerda ?? 0);
        // As colunas da grade resolvem as medidas reais. A escolha da variante depende apenas
        // da janela e dos grupos presentes, nunca da largura anterior da busca ou da marca.
        bool historico = GrupoHistorico.Visibility == Visibility.Visible;
        bool analise = MolduraAnalise.Visibility == Visibility.Visible;
        var reserva = (BlocoProcesso.Visibility == Visibility.Visible || BlocoCad.Visibility == Visibility.Visible
            ? (largura < 1250 ? 214 : 334) : 0) +
            (SeloGravacao.Visibility == Visibility.Visible ? (largura < 1300 ? 46 : 196) : 0);
        var disponivel = largura - MargemSistemaEsquerda.Width.Value - Math.Max(direita, largura > 1110 ? 165 : 0)
            - (largura <= 850 ? 25 : 44) - reserva - (historico ? 83 : 0) - (analise ? 48 : 0) - 85;
        var verAnalise = analise && disponivel >= 745;
        if (verAnalise) disponivel -= 354;
        var nav = largura >= 1300 && disponivel >= 540;
        if (nav) disponivel -= 140;
        var editar = historico && largura >= 1240 && disponivel >= 560;
        if (editar) disponivel -= 160;
        RotuloAnterior.Visibility = RotuloProximo.Visibility = nav ? Visibility.Visible : Visibility.Collapsed;
        RotuloDesfazer.Visibility = RotuloRefazer.Visibility = editar ? Visibility.Visible : Visibility.Collapsed;
        TextosAnalise.Visibility = verAnalise ? Visibility.Visible : Visibility.Collapsed;
        AjustarBotaoDoCabecalho(BotaoPesquisaAnterior, RotuloAnterior);
        AjustarBotaoDoCabecalho(BotaoPesquisaProxima, RotuloProximo);
        AjustarBotaoDoCabecalho(BotaoDesfazer, RotuloDesfazer);
        AjustarBotaoDoCabecalho(BotaoRefazer, RotuloRefazer);
        BotaoAnalise.Width = verAnalise ? double.NaN : 32;
        BotaoAnalise.MinWidth = verAnalise ? 0 : 32;
        BotaoAnalise.Padding = verAnalise ? new Thickness(12, 0, 12, 0) : new Thickness(0);
        var limiteMarca = Math.Clamp(largura * (largura <= 960 ? .275 : largura <= 1110 ? .30 : .338), 175, 492);
        var marca = Math.Clamp(disponivel - 180, 175, limiteMarca);
        var compacta = disponivel < 355;
        MarcaCompacta.Visibility = compacta ? Visibility.Visible : Visibility.Collapsed;
        ArteCabecalho.Visibility = compacta ? Visibility.Collapsed : Visibility.Visible;
        MarcaCompacta.Width = Math.Clamp(disponivel - 112, 55, 160);
        MarcaCompacta.Height = Math.Min(BarraTitulo.Height - 8, 80);
        ArteCabecalho.Width = Math.Round(marca * escala) / escala;
        ArteCabecalho.Height = Math.Round(marca * 80 / 492 * escala) / escala;
        BlocoFerramentas.MaxWidth = 807 + (nav ? 216 : 83) + (historico ? (editar ? 243 : 83) : 0);
        BlocoFerramentas.HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    static void AjustarBotaoDoCabecalho(Button botao, TextBlock rotulo)
    {
        var compacto = rotulo.Visibility == Visibility.Collapsed;
        botao.Width = compacto ? 32 : rotulo.Text is "Anterior" or "Próxima" ? 100.5 : double.NaN;
        if (compacto) botao.Padding = MotorInterface.SemRecuo; else botao.ClearValue(Control.PaddingProperty);
    }
}
