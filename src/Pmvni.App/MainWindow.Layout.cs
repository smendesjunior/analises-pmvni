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
        void MudouRaiz(XamlRoot sender, XamlRootChangedEventArgs args) =>
            filaDeLayout.Solicitar(titulo);
        void Desligar()
        {
            if (raizObservada is not null) raizObservada.Changed -= MudouRaiz;
            raizObservada = null;
        }
        BarraTitulo.Loaded += (_, _) =>
        {
            Desligar();
            raizObservada = BarraTitulo.XamlRoot;
            if (raizObservada is not null) raizObservada.Changed += MudouRaiz;
            filaDeLayout.Solicitar(titulo | largura | AjusteDeLayout.Atalho | AjusteDeLayout.Dica);
        };
        BarraTitulo.Unloaded += (_, _) => Desligar();
        Closed += (_, _) => Desligar();

        Raiz.SizeChanged += (_, _) => filaDeLayout.Solicitar(largura | titulo | AjusteDeLayout.Lista);
        Observar(CabecalhoEsquerdo, pesquisa);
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
                ? AjusteDeLayout.Atalho | AjusteDeLayout.Regioes : AjusteDeLayout.Regioes);
    }

    void AplicarLayoutPendente()
    {
        var ajustesPendentes = filaDeLayout.Retirar();
        if (fechada || BarraTitulo.XamlRoot is null) return;
        bool Precisa(AjusteDeLayout ajuste) => (ajustesPendentes & ajuste) != 0;
        if (Precisa(AjusteDeLayout.Margens) && AtualizarMargensDaBarraDeTitulo())
            ajustesPendentes |= AjusteDeLayout.Pesquisa;
        if (Precisa(AjusteDeLayout.Largura))
        {
            MolduraAnalise.Visibility = BotaoAnalise.Visibility;
            AplicarLargura(Raiz.ActualWidth);
        }
        else if (Precisa(AjusteDeLayout.Pesquisa)) AjustarPesquisa(Raiz.ActualWidth);
        if (Precisa(AjusteDeLayout.Atalho) && AtalhoPesquisa.ActualHeight > 0 && MolduraPesquisa.ActualHeight > 0)
        {
            var recuo = GeometriaDoMotor.Recuo(MolduraPesquisa.ActualHeight / 2,
                AtalhoPesquisa.ActualHeight / 2, MolduraPesquisa.BorderThickness.Right);
            if (AtalhoPesquisa.Margin.Right != recuo) AtalhoPesquisa.Margin = new(0, 0, recuo, 0);
        }
        if (Precisa(AjusteDeLayout.Dica)) AjustarLarguraDaDica();
        if (Precisa(AjusteDeLayout.JanelaGrupo) && JanelaGrupoAberta) PosicionarJanelaGrupo();
        if (Precisa(AjusteDeLayout.Regioes)) AtualizarRegioesDaBarraDeTitulo();
        if (Precisa(AjusteDeLayout.Lista | AjusteDeLayout.Regioes) && ListaGeralAberta) PosicionarListaGeral();
    }

    /// <summary>Aplica os rótulos da faixa e reparte a largura entre os controles do cabeçalho.</summary>
    void AplicarLargura(double largura)
    {
        if (double.IsNaN(largura) || largura <= 0) largura = Raiz.ActualWidth;
        Faixa.Compacta = LayoutDaJanela.FaixaCompacta(largura, ajustes.FaixaRotulos, moduloAtual, compactoPdf);
        if (moduloAtual == Modulo.Pdf)
            Faixa.DefinirRotulo(IdRecolherFaixaPdf, Faixa.Compacta ? "Expandir faixa" : "Recolher faixa");
        TextosAnalise.Visibility = Visibility.Visible;
        BlocoProcesso.MaxWidth = BlocoCad.MaxWidth = largura < 1250 ? 180 : 300;
        TextoRequerente.Visibility = largura < 1300 || string.IsNullOrEmpty(TextoRequerente.Text)
            ? Visibility.Collapsed : Visibility.Visible;
        // Auditoria de interface (2026-11-17): em 1366 px a 125% os rótulos cortavam ("Próxim", "Pes"); abaixo de 1300 ficam só os
        // ícones (a dica e o Narrador continuam com o nome).
        RotuloAnterior.Visibility = RotuloProximo.Visibility = largura < 1300 ? Visibility.Collapsed : Visibility.Visible;
        // Ainda mais estreita: o selo fica só com o ícone (o texto vai na dica) e o requerente sai do cabeçalho (fica na dica do processo).
        var seloCompacto = largura < 1300;
        TextoGravacao.Visibility = seloCompacto ? Visibility.Collapsed : Visibility.Visible;
        SeloGravacao.Width = seloCompacto ? 32 : double.NaN;
        SeloGravacao.Padding = seloCompacto ? new Thickness(0) : new Thickness(10, 0, 10, 0);
        AjustarPesquisa(largura);
        if (sessao is not null) AjustarPropriedadesALargura();
    }

    bool AtualizarMargensDaBarraDeTitulo()
    {
        if (BarraTitulo.XamlRoot is not { } raiz) return false;
        var barra = AppWindow.TitleBar;
        if (LayoutDaJanela.MargensDoTitulo(barra.LeftInset, barra.RightInset, raiz.RasterizationScale) is not { } margens)
            return false; // Uma nova medição virá ao concluir a troca de monitor.
        if (MargemSistemaEsquerda.Width.Value == margens.Esquerda && MargemSistemaDireita.Width.Value == margens.Direita)
            return false;
        MargemSistemaEsquerda.Width = new GridLength(margens.Esquerda);
        MargemSistemaDireita.Width = new GridLength(margens.Direita);
        return true;
    }

    RectInt32[] regioesInterativas = [];
    FrameworkElement[]? controlesDaBarraDeTitulo;
    FrameworkElement[] ControlesDoTitulo => controlesDaBarraDeTitulo ??=
        [BlocoProcesso, BlocoCad, SeloGravacao, BotaoAnalise, BotaoDesfazer, BotaoRefazer, MolduraPesquisa,
         BotaoPesquisaAnterior, BotaoPesquisaProxima, FaixaVoceSabia, BotaoAparencia];

    void AtualizarRegioesDaBarraDeTitulo()
    {
        if (!janelaAtiva || fechada || BarraTitulo.XamlRoot is not { } raiz) return;
        var escala = raiz.RasterizationScale;
        var barra = AppWindow.TitleBar;
        var esquerda = barra.LeftInset;
        var reservaDireita = barra.RightInset;
        if (LayoutDaJanela.MargensDoTitulo(esquerda, reservaDireita, escala) is null) return;
        var direita = (int)Math.Floor(BarraTitulo.ActualWidth * escala) - reservaDireita;
        if (direita <= esquerda) return;

        var regioes = new List<RectInt32>(ControlesDoTitulo.Length);
        foreach (var controle in ControlesDoTitulo)
        {
            if (GrupoHistorico.Visibility != Visibility.Visible && (controle == BotaoDesfazer || controle == BotaoRefazer)) continue;
            if (controle.Visibility != Visibility.Visible || controle.ActualWidth <= 0 || controle.ActualHeight <= 0) continue;
            var origem = controle.TransformToVisual(Raiz).TransformPoint(new Windows.Foundation.Point());
            var x = Math.Max(esquerda, (int)Math.Floor(origem.X * escala));
            var y = (int)Math.Floor(origem.Y * escala);
            var fimX = Math.Min(direita, (int)Math.Ceiling((origem.X + controle.ActualWidth) * escala));
            var fimY = (int)Math.Ceiling((origem.Y + controle.ActualHeight) * escala);
            if (fimX > x && fimY > y) regioes.Add(new RectInt32(x, y, fimX - x, fimY - y));
        }
        if (regioesInterativas.SequenceEqual(regioes)) return;
        regioesInterativas = regioes.ToArray();
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id)
            .SetRegionRects(NonClientRegionKind.Passthrough, regioesInterativas);
    }

    void AjustarPesquisa(double largura)
    {
        if (double.IsNaN(largura) || largura <= 0) largura = Raiz.ActualWidth;
        if (largura <= 0) return;
        RotuloDesfazer.Visibility = RotuloRefazer.Visibility = largura >= 1240 ? Visibility.Visible : Visibility.Collapsed;
        double Largura(FrameworkElement e) => e.Visibility == Visibility.Visible ? e.ActualWidth + e.Margin.Left + e.Margin.Right : 0;
        GrupoAparencia.Visibility = largura >= 930 ? Visibility.Visible : Visibility.Collapsed;
        GrupoTemaRapido.Visibility = TextoAparencia.Visibility = largura >= 1360 ? Visibility.Visible : Visibility.Collapsed;
        var ocupado = Largura(CabecalhoEsquerdo) + Largura(MolduraAnalise) + Largura(GrupoHistorico) + Largura(GrupoOcorrencias)
            + (GrupoAparencia.Visibility == Visibility.Visible ? Largura(GrupoAparencia) + 12 : 0);
        var botoesDaJanelaEFolgas = MargemSistemaEsquerda.Width.Value + MargemSistemaDireita.Width.Value + 84;
        var sobra = largura - ocupado - botoesDaJanelaEFolgas;
        // Sem espaço para a caixa (2026-11-17: "Próxima" cortado na borda): primeiro os rótulos de Anterior/Próxima saem (ficam os ícones,
        // com a dica e o nome para o Narrador); depois os textos da pílula da análise (fica o anel, com o texto na dica); a caixa de pesquisa usa o espaço liberado.
        if (sobra < 220 && RotuloProximo.Visibility == Visibility.Visible)
        {
            var rotulos = new FrameworkElement[] { RotuloAnterior, RotuloProximo };
            sobra += rotulos.Where(r => r.Visibility == Visibility.Visible).Sum(r => r.ActualWidth + 8);
            foreach (var r in rotulos) r.Visibility = Visibility.Collapsed;
        }
        if (sobra < 180 && MolduraAnalise.Visibility == Visibility.Visible && TextosAnalise.Visibility == Visibility.Visible)
        {
            sobra += TextosAnalise.ActualWidth + 12;
            TextosAnalise.Visibility = Visibility.Collapsed;
        }
        AjustarBotaoDoCabecalho(BotaoPesquisaAnterior, RotuloAnterior);
        AjustarBotaoDoCabecalho(BotaoPesquisaProxima, RotuloProximo);
        AjustarBotaoDoCabecalho(BotaoDesfazer, RotuloDesfazer);
        AjustarBotaoDoCabecalho(BotaoRefazer, RotuloRefazer);
        var analiseCompacta = TextosAnalise.Visibility == Visibility.Collapsed;
        BotaoAnalise.Width = analiseCompacta ? 32 : double.NaN;
        BotaoAnalise.MinWidth = analiseCompacta ? 32 : 0;
        BotaoAnalise.Padding = analiseCompacta ? new Thickness(0) : new Thickness(12, 0, 12, 0);
        // Só muda com diferença visível: larguras que oscilam frações de pixel entre monitores não refazem o layout sem parar.
        // A marca cede espaço ao processo ou desenho aberto antes de cortar os comandos à direita.
        var limiteMarca = largura < 1100 ? 369d : 492d;
        var disponivel = Math.Floor(MarcaPrefeitura.ActualWidth + sobra - 180);
        const double minimoMarca = 300d;
        var compacta = disponivel < minimoMarca;
        MarcaCompacta.Visibility = compacta ? Visibility.Visible : Visibility.Collapsed;
        ArteCabecalho.Visibility = compacta ? Visibility.Collapsed : Visibility.Visible;
        var marca = Math.Clamp(disponivel, minimoMarca, limiteMarca);
        if (!compacta && Math.Abs(ArteCabecalho.Width - marca) >= 1)
        {
            ArteCabecalho.Width = marca;
            ArteCabecalho.Height = marca * 80 / 492;
        }
        var nova = Math.Round(Math.Clamp(sobra, 140, 640));
        TextoPesquisa.MaxWidth = LayoutDaJanela.LimiteResultado(nova);
        CaixaPesquisa.PlaceholderText = nova >= 460 ? PesquisaGeral.Placeholder : "Pesquisar…";
        // 5.5.1: o resultado da pesquisa ocupa o lugar do "Ctrl + K" dentro da caixa.
        ExibirAtalhoPesquisa(moduloAtual, nova);
        if (Math.Abs(MolduraPesquisa.Width - nova) >= 1) MolduraPesquisa.Width = nova;
    }

    static void AjustarBotaoDoCabecalho(Button botao, TextBlock rotulo)
    {
        var compacto = rotulo.Visibility == Visibility.Collapsed;
        botao.Width = compacto ? 32 : double.NaN;
        if (compacto) botao.Padding = MotorInterface.SemRecuo; else botao.ClearValue(Control.PaddingProperty);
    }
}
