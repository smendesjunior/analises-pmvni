using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace Pmvni.App.Correio.Composicao;

public sealed partial class PainelDeEscrita
{
    bool integrado;
    (double Esquerda, double Direita) reservaTitulo;

    // Só a janela destacada registra áreas não cliente. A resposta dentro de uma
    // conversa conserva integralmente o título e as regiões da janela principal.
    internal void IntegrarTitulo(Window janela)
    {
        var app = janela.AppWindow;
        var barra = app.TitleBar;
        integrado = true;
        janela.ExtendsContentIntoTitleBar = true;
        janela.SetTitleBar(Cabecalho);
        if (AppWindowTitleBar.IsCustomizationSupported())
            barra.PreferredHeightOption = TitleBarHeightOption.Tall;
        var entrada = InputNonClientPointerSource.GetForWindowId(app.Id);
        RectInt32[] anteriores = [];
        bool fechado = false;

        void Regioes(object? sender, object e)
        {
            if (fechado || encerrado || !Cabecalho.IsLoaded || XamlRoot is not { } raiz) return;
            var escala = raiz.RasterizationScale;
            if (LayoutDaJanela.MargensDoTitulo(barra.LeftInset, barra.RightInset, escala) is not { } margens) return;
            double altura = barra.Height / escala;
            if (altura > 0 && Math.Abs(Cabecalho.MinHeight - altura) > .1)
                Cabecalho.MinHeight = altura;
            if (reservaTitulo != margens)
            {
                reservaTitulo = margens;
                Dimensionar();
                return;
            }
            // O trecho livre entre a conta e os comandos é arrastável. Só as
            // superfícies clicáveis atravessam o título, em pixels do monitor atual.
            RectInt32 Area(FrameworkElement alvo)
            {
                if (alvo.ActualWidth <= 0 || alvo.ActualHeight <= 0) return default;
                var ponto = alvo.TransformToVisual(Raiz).TransformPoint(default);
                int x = Math.Max(barra.LeftInset, (int)Math.Floor(ponto.X * escala));
                int y = Math.Max(0, (int)Math.Floor(ponto.Y * escala));
                int fim = Math.Min((int)Math.Floor(Raiz.ActualWidth * escala) - barra.RightInset,
                    (int)Math.Ceiling((ponto.X + alvo.ActualWidth) * escala));
                int baseY = (int)Math.Ceiling((ponto.Y + alvo.ActualHeight) * escala);
                return fim > x && baseY > y ? new(x, y, fim - x, baseY - y) : default;
            }
            var conta = Area(Remetente);
            var acoes = Area(AcoesRascunho);
            if (conta.Width == 0) return;
            bool comandos = acoes.Width > 0;
            if (anteriores.Length == (comandos ? 2 : 1) && anteriores[0].Equals(conta) &&
                (!comandos || anteriores[1].Equals(acoes))) return;
            anteriores = comandos ? [conta, acoes] : [conta];
            entrada.SetRegionRects(NonClientRegionKind.Passthrough, anteriores);
        }

        Dimensionar();
        Cabecalho.LayoutUpdated += Regioes;
        janela.Closed += (_, _) =>
        {
            fechado = true;
            Cabecalho.LayoutUpdated -= Regioes;
        };
    }
}
