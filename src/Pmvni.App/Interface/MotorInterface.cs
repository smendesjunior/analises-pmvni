using Microsoft.UI.Xaml;
using System.Text;

namespace Pmvni.App;

/// <summary>A mesma medida do XAML para controles montados em C# e HTML interno.
/// Ler no thread de interface. Não guardar pincéis que dependem do tema.</summary>
internal static class MotorInterface
{
    static T Recurso<T>(string chave) => (T)Application.Current.Resources[chave];
    internal static double Opacidade => Recurso<double>("PmvniOpacidadeControle");
    internal static double Altura => Recurso<double>("PmvniAlturaControle");
    internal static Thickness RecuoFaixa => Recurso<Thickness>("PmvniRecuoComandoFaixa");
    internal static Thickness RecuoFiltro => Recurso<Thickness>("PmvniRecuoFiltro");
    internal static Thickness BordaDestaque => Recurso<Thickness>("PmvniBordaDestaque");
    internal static Thickness BordaSuperior => Recurso<Thickness>("PmvniBordaSuperior");
    internal static Thickness RecuoAcaoConversa => Recurso<Thickness>("PmvniRecuoAcaoConversa");
    internal static Thickness RecuoAcaoLista => Recurso<Thickness>("PmvniRecuoAcaoLista");
    internal static Thickness RecuoAcaoNormal => Recurso<Thickness>("PmvniRecuoAcaoNormal");
    internal static Thickness RecuoAcaoVazia => Recurso<Thickness>("PmvniRecuoAcaoVazia");
    internal static Thickness RecuoAlternador => Recurso<Thickness>("PmvniRecuoAlternador");
    internal static Thickness RecuoAnexo => Recurso<Thickness>("PmvniRecuoAnexo");
    internal static Thickness RecuoAtalho => Recurso<Thickness>("PmvniRecuoAtalho");
    internal static Thickness RecuoBarra => Recurso<Thickness>("PmvniRecuoBarra");
    internal static Thickness RecuoBotaoCompacto => Recurso<Thickness>("PmvniRecuoBotaoCompacto");
    internal static Thickness RecuoBotaoLeitor => Recurso<Thickness>("PmvniRecuoBotaoLeitor");
    internal static Thickness RecuoBuscaCurta => Recurso<Thickness>("PmvniRecuoBuscaCurta");
    internal static Thickness RecuoBuscaSeletor => Recurso<Thickness>("PmvniRecuoBuscaSeletor");
    internal static Thickness RecuoComandoDuplo => Recurso<Thickness>("PmvniRecuoComandoDuplo");
    internal static Thickness RecuoComandoMenu => Recurso<Thickness>("PmvniRecuoComandoMenu");
    internal static Thickness RecuoCor => Recurso<Thickness>("PmvniRecuoCor");
    internal static Thickness RecuoDiario => Recurso<Thickness>("PmvniRecuoDiario");
    internal static Thickness RecuoEditor => Recurso<Thickness>("PmvniRecuoEditor");
    internal static Thickness RecuoIconeDenso => Recurso<Thickness>("PmvniRecuoIconeDenso");
    internal static Thickness RecuoInferior => Recurso<Thickness>("PmvniRecuoInferior");
    internal static Thickness RecuoLink => Recurso<Thickness>("PmvniRecuoLink");
    internal static Thickness RecuoLinkLista => Recurso<Thickness>("PmvniRecuoLinkLista");
    internal static Thickness RecuoOpcao => Recurso<Thickness>("PmvniRecuoOpcao");
    internal static Thickness RecuoPainelComandos => Recurso<Thickness>("PmvniRecuoPainelComandos");
    internal static Thickness RecuoRolagem => Recurso<Thickness>("PmvniRecuoRolagem");
    internal static Thickness RecuoRolagemContas => Recurso<Thickness>("PmvniRecuoRolagemContas");
    internal static Thickness RecuoRolagemCorreio => Recurso<Thickness>("PmvniRecuoRolagemCorreio");
    internal static Thickness RecuoRolagemCurto => Recurso<Thickness>("PmvniRecuoRolagemCurto");
    internal static Thickness RecuoRolagemDialogo => Recurso<Thickness>("PmvniRecuoRolagemDialogo");
    internal static Thickness RecuoRolagemLargo => Recurso<Thickness>("PmvniRecuoRolagemLargo");
    internal static Thickness RecuoRolagemPainel => Recurso<Thickness>("PmvniRecuoRolagemPainel");
    internal static Thickness SemBorda => Recurso<Thickness>("PmvniSemBorda");
    internal static Thickness SemRecuo => Recurso<Thickness>("PmvniSemRecuo");
    internal static Thickness BordaInferior => Recurso<Thickness>("PmvniBordaInferior");
    internal static Thickness Borda => Recurso<Thickness>("PmvniBorda");
    internal static Thickness BordaEsquerda => Recurso<Thickness>("PmvniBordaEsquerda");
    internal static Thickness BordaSemTopo => Recurso<Thickness>("PmvniBordaSemTopo");
    internal static Thickness BordaFoco => Recurso<Thickness>("PmvniBordaFoco");
    internal static Thickness BordaSelecao => Recurso<Thickness>("PmvniBordaSelecao");
    internal static Thickness BordaAbaAtiva => Recurso<Thickness>("PmvniBordaAbaAtiva");
    internal static CornerRadius RaioReto => Recurso<CornerRadius>("PmvniRaioReto");
    internal static CornerRadius RaioAmostra => Recurso<CornerRadius>("PmvniRaioAmostra");
    internal static CornerRadius RaioBlocoCompacto => Recurso<CornerRadius>("PmvniRaioBlocoCompacto");
    internal static CornerRadius RaioBloco => Recurso<CornerRadius>("PmvniRaioBloco");
    internal static CornerRadius RaioSelo => Recurso<CornerRadius>("PmvniRaioSelo");
    internal static CornerRadius RaioRotulo => Recurso<CornerRadius>("PmvniRaioRotulo");
    internal static CornerRadius RaioAreaBusca => Recurso<CornerRadius>("PmvniRaioAreaBusca");
    internal static CornerRadius RaioDestaque => Recurso<CornerRadius>("PmvniRaioDestaque");
    internal static CornerRadius RaioPainelCompacto => Recurso<CornerRadius>("PmvniRaioPainelCompacto");
    internal static CornerRadius RaioPainel => Recurso<CornerRadius>("PmvniRaioPainel");
    internal static CornerRadius RaioMarcador => Recurso<CornerRadius>("PmvniRaioMarcador");
    internal static CornerRadius RaioDetalhe => Recurso<CornerRadius>("PmvniRaioDetalhe");
    internal static CornerRadius RaioEtiqueta => Recurso<CornerRadius>("PmvniRaioEtiqueta");
    internal static CornerRadius RaioMiniatura => Recurso<CornerRadius>("PmvniRaioMiniatura");
    internal static CornerRadius RaioAvatar => Recurso<CornerRadius>("PmvniRaioAvatar");

    internal static Thickness RecuoNivel(double recuo)
    {
        var baseNivel = Recurso<Thickness>("PmvniRecuoAcaoCurta");
        return new(baseNivel.Left + recuo, baseNivel.Top, baseNivel.Right, baseNivel.Bottom);
    }

    internal static Thickness RecuoUnidade(int quantidade)
    {
        var campo = Recurso<Thickness>("PmvniRecuoBarra");
        return new(campo.Left, campo.Top, quantidade == 0 ? campo.Right : 14 + 9 * quantidade, campo.Bottom);
    }

    internal static CornerRadius Raio => Recurso<CornerRadius>("PmvniRaioBotao");
    internal static CornerRadius RaioCampo => Recurso<CornerRadius>("ControlCornerRadius");
    internal static CornerRadius RaioCartao => Recurso<CornerRadius>("PmvniRaioCartao");
    internal static CornerRadius RaioJanelaGrupo => Recurso<CornerRadius>("PmvniRaioJanelaGrupo");
    internal static CornerRadius TopoCartao => Recurso<CornerRadius>("PmvniRaioTopoCartao");

    // Medidas das superfícies e das ações próprias dos visores, só em tela.
    static string ControlesHtml(string arquivo)
    {
        var css = new StringBuilder("@media screen {:root{");
        void RaioCss(string nome, CornerRadius raio) =>
            css.Append("--pmvni-raio-").Append(nome).Append(':').Append(FormattableString.Invariant($"{raio.TopLeft}px;"));
        RaioCss("menu", Recurso<CornerRadius>("PmvniRaioMenu"));
        RaioCss("item-menu", FormasDoMotor.Botao(Recurso<CornerRadius>("PmvniRaioItemMenu")));
        RaioCss("busca", Recurso<CornerRadius>("PmvniRaioPesquisa"));
        RaioCss("painel", Recurso<CornerRadius>("PmvniRaioJanelaFlutuante"));
        RaioCss("cartao", RaioCartao);
        RaioCss("amostra", FormasDoMotor.Botao(RaioMarcador));
        RaioCss("reto", RaioReto);
        css.Append(FormattableString.Invariant($"--pmvni-menu:{Ritmo.Menu}ms;--pmvni-revelar:{Ritmo.Revelar}ms;--pmvni-aba:{Ritmo.Aba}ms;--pmvni-glifo:{Ritmo.Glifo}ms;"));
        // Os WebViews têm superfície própria. Uma camada por painel, com reserva sólida
        // se a preferência do Windows ou o navegador impedir a composição.
        css.Append("--pmvni-vidro:light-dark(#f5f5f5,#252525);--pmvni-desfoque:none;");
        // As ações primárias acompanham AccentButton nos dois temas. Foco e seleção têm cores próprias.
        void CorCss(string nome, string chave)
        {
            if (Application.Current.Resources[chave] is Microsoft.UI.Xaml.Media.SolidColorBrush pincel)
            {
                var cor = pincel.Color;
                css.Append($"--pmvni-{nome}:#{cor.R:x2}{cor.G:x2}{cor.B:x2};");
            }
        }
        CorCss("acao", "AccentButtonBackground");
        CorCss("acao-borda", "AccentButtonBorderBrush");
        CorCss("acao-sobre", "AccentButtonBackgroundPointerOver");
        CorCss("acao-pressionada", "AccentButtonBackgroundPressed");
        css.Append("""
            --pmvni-recuo-menu:max(0px,calc(var(--pmvni-raio-menu) - var(--pmvni-raio-item-menu) - 1px));
            --pmvni-sombra:0 2px 4px light-dark(#00000014,#0000002e),0 10px 30px light-dark(#00000029,#0000005c)}
            @media (forced-colors:active){:root{--pmvni-sombra:none;--pmvni-vidro:Canvas}}
            """);
        if (Movimento.TransparenciaPermitida)
            css.Append("""
                @supports (backdrop-filter:blur(1px)) {
                  @media (forced-colors:none) and (not (prefers-reduced-transparency:reduce)) {
                    :root{--pmvni-vidro:light-dark(#ffffff5f,#10101091);--pmvni-desfoque:blur(18px) saturate(120%)}
                  }
                }
                """);

        // Só os itens de lista, segmentos e amostras diferem da ação comum.
        // O raio único também alcança essas variantes.
        switch (arquivo)
        {
            case "despacho.html":
                if (Movimento.TransparenciaPermitida)
                    css.Append("@supports (backdrop-filter:blur(1px)){@media (forced-colors:none) and (not (prefers-reduced-transparency:reduce)){.popup{--pmvni-vidro:light-dark(#ffffffd6,#191919d6);--pmvni-desfoque:blur(34px) saturate(120%)}}}");
                css.Append(".popup button,#navegacao button,#achadosTexto button{--pmvni-forma:var(--pmvni-raio-item-menu)}");
                css.Append(".cores button{--pmvni-forma:var(--pmvni-raio-amostra)}");
                break;
            case "cad.html":
                css.Append("#openAside{--pmvni-forma:100vmax}");
                break;
            case "pdf.html":
            case "LerPdfEmail.html":
                css.Append(":root{--accent:light-dark(#1e7544,#80d9a2)}");
                if (arquivo == "pdf.html") css.Append("aside button{--pmvni-forma:var(--pmvni-raio-item-menu)}");
                break;
            case "visor.html":
                css.Append("#listaLugares button,#sugestoes button{--pmvni-forma:var(--pmvni-raio-item-menu)}");
                css.Append("#ferramentas button{--pmvni-forma:var(--pmvni-raio-reto)}");
                break;
            case "cena3d.html":
                css.Append(".zoom button{--pmvni-forma:var(--pmvni-raio-reto)}");
                break;
        }
        var forma = FormasDoMotor.RaioUnico is null ? "var(--pmvni-forma,var(--pmvni-raio-botao))" : "var(--pmvni-raio-botao)";
        css.Append("button:not(:where(#mesa *)){border-radius:").Append(forma).Append(" !important;font-weight:500}");
        if (Opacidade != 1)
            css.Append(FormattableString.Invariant($":is(button,input,select,textarea):not(:where(#mesa *)){{opacity:{Opacidade}}}"));
        return css.Append('}').ToString();
    }

    // Cria apenas a folha de estilos dos controles do Editor. Nunca interceptar
    // mensagens, sites externos, o HTML do relatório ou a página impressa.
    internal static Stream Html(string arquivo)
    {
        using var fluxo = typeof(MotorInterface).Assembly.GetManifestResourceStream("Pmvni.App." + arquivo)
            ?? throw new FileNotFoundException("Recurso de interface não encontrado.", arquivo);
        using var leitor = new StreamReader(fluxo, Encoding.UTF8);
        return new MemoryStream(AplicarEstilos(arquivo, leitor.ReadToEnd()), writable: false);
    }

    // As páginas de Imóveis estão incorporadas em outro assembly e chegam em UTF-8.
    internal static byte[] Html(string arquivo, byte[] conteudo) =>
        AplicarEstilos(arquivo, Encoding.UTF8.GetString(conteudo));

    static byte[] AplicarEstilos(string arquivo, string html)
    {
        var css = FormattableString.Invariant(
            $":root{{--pmvni-fonte:{Tipografia.Interface.Source},sans-serif;--pmvni-corpo:{Tipografia.Corpo}px;--pmvni-detalhe:{Tipografia.Detalhe}px;--pmvni-botao:{Tipografia.Botao}px;--pmvni-raio:{RaioCampo.TopLeft}px;--pmvni-raio-botao:{Raio.TopLeft}px;--pmvni-sobre:{Ritmo.Sobre}ms;--pmvni-altura:{Altura}px;--pmvni-curva:cubic-bezier({Ritmo.CurvaX1},{Ritmo.CurvaY1},{Ritmo.CurvaX2},{Ritmo.CurvaY2});--pmvni-pressionar:{Ritmo.Pressionar}ms;--pmvni-soltar:{Ritmo.Soltar}ms;}}");
        css += "@media screen { :where(button:not(#mesa *)) { font-family:var(--pmvni-fonte) } }";
        if (Movimento.Permitido)
            css += """
                @media screen and (prefers-reduced-motion:no-preference) and (forced-colors:none) {
                  /* O alvo do ponteiro e o contorno ficam parados. O retorno elástico
                     atua só no glifo, sem deslocar listas, miniaturas ou a folha. */
                  :where(button:enabled:not(#mesa *)) {
                    --tempo-acao:var(--pmvni-soltar);
                    transition-property:background-color,border-color,color;
                    transition-duration:var(--tempo-acao);
                    transition-timing-function:var(--pmvni-curva)
                  }
                  :where(button:enabled:not(#mesa *, .popup *, #revisarComIa)) > :is(svg,.glifo),
                  :where(#openAside,#openEmpty,#run,#closeAside):enabled::before {
                    pointer-events:none;
                    transform-origin:center;
                    scale:var(--escala-glifo,1);
                    transition:scale var(--tempo-acao) var(--curva-glifo,cubic-bezier(.2,.85,.3,1.22))
                  }
                  @media (hover:hover) {
                    :where(button:enabled:hover:not(#mesa *)) {
                      --tempo-acao:var(--pmvni-sobre); --escala-glifo:1.04
                    }
                  }
                  :where(button:enabled:active:not(#mesa *)) {
                    --tempo-acao:var(--pmvni-pressionar); --escala-glifo:.94; --curva-glifo:var(--pmvni-curva)
                  }
                }
                """;
        else if (arquivo == "despacho.html")
            css += """
                @media screen {
                  header,header *,#revisarComIa .contorno::before,.popup,#busca,dialog {
                    animation:none !important; transition:none !important
                  }
                }
                """;
        css += ControlesHtml(arquivo);
        var inicio = html.IndexOf("</style>", StringComparison.OrdinalIgnoreCase);
        if (inicio < 0) throw new InvalidDataException($"Faltam os estilos de {arquivo}.");
        return Encoding.UTF8.GetBytes(html.Insert(inicio, css));
    }
}

/// <summary>Milissegundos de interface. O tempo das operações vem dos próprios serviços.</summary>
internal static class Ritmo
{
    internal const int Pressionar = 90, Soltar = 165, Sobre = 135;
    internal const int Menu = 210, Revelar = 155, Glifo = 135, Dica = 140;
    internal const int Faixa = 175, Aba = 180, Lateral = 215, Painel = 190;
    internal const int Abrir = 235, Fechar = 165, Destino = 80;
    internal const int Fundo = 83, AcenderBrilho = 160, ApagarBrilho = 220;
    internal const float OpacidadeConteudo = .72f, DuracaoRelativaOpacidade = .85f;
    internal const float RecuoMaximo = .025f, RecuoBordas = 1.5f;
    internal const float AmpliacaoMaxima = .0125f, AmpliacaoBordas = 1f;
    // Reserva de espaço do modelo da faixa, independente da escala animada.
    internal const float PicoMaximo = .045f, PicoBordas = 4f;
    internal const float OpacidadeMenu = .72f, OpacidadeDestino = .40f;
    internal const float CurvaX1 = .22f, CurvaY1 = .08f, CurvaX2 = .24f, CurvaY2 = 1;
}
