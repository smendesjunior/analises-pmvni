using Microsoft.UI.Xaml;
using System.Text;

namespace Pmvni.App;

/// <summary>A mesma medida do XAML para controles montados em C# e HTML interno.
/// Ler no thread de interface. Não guardar pincéis que dependem do tema.</summary>
internal static class MotorInterface
{
    static T Recurso<T>(string chave) => (T)Application.Current.Resources[chave];
    internal static double Opacidade => Recurso<double>("PmvniOpacidadeControle");
    internal static double AlturaOpcaoProcesso => Recurso<double>("PmvniAlturaOpcaoProcesso");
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

    // No WebView transparente a faixa sem papel não tem pixels do Mica. Desfocar
    // o alfa sozinho ainda deixa a borda original aparecer por baixo do menu.
    // Complete só o alfa restante após o desfoque, inclusive perto das bordas.
    const string BaseDaAmostra = """
        <svg aria-hidden="true" width="0" height="0" style="position:absolute;pointer-events:none">
          <filter id="pmvni-base-amostra" color-interpolation-filters="sRGB">
            <feFlood style="flood-color:light-dark(#f6f6f8,#252525)" result="base"/>
            <feComposite in="SourceGraphic" in2="base" operator="over"/>
          </filter>
        </svg>
        """;

    static string Alfa(double minimo) => ((byte)Math.Round(255 * AparenciaDoMotor.Tinta(minimo))).ToString("x2");
    static string VidroWeb => $$"""
        @supports (backdrop-filter:blur(1px)) {
          @media (forced-colors:none) and (not (prefers-reduced-transparency:reduce)) {
            :root:has(#pmvni-base-amostra){--pmvni-base-amostra:url(#pmvni-base-amostra)}
            :root{--pmvni-vidro:light-dark(#ffffff{{Alfa(.58)}},#1c1c1e{{Alfa(.64)}});--pmvni-desfoque:blur({{DesfoqueDoFundo.RaioMenu}}px) saturate({{DesfoqueDoFundo.SaturacaoMenu}}%) var(--pmvni-base-amostra,)}
            #faixa{--pmvni-vidro-faixa:light-dark(#ededf0{{Alfa(.73)}},#25262b{{Alfa(.78)}})}
            .popup,[role=tooltip]{--pmvni-vidro:light-dark(#ffffff{{Alfa(DesfoqueDoFundo.TintaMenuClaro)}},#101010{{Alfa(DesfoqueDoFundo.TintaMenuEscuro)}})}
            #dica-pmvni[role=tooltip]{background:var(--pmvni-vidro);backdrop-filter:var(--pmvni-desfoque);color:light-dark(#141519,#ffffff)}
          }
        }
        """;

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
        css.Append(FormattableString.Invariant($"--pmvni-menu:{Ritmo.Menu}ms;--pmvni-revelar:{Ritmo.Revelar}ms;--pmvni-aba:{Ritmo.Aba}ms;--pmvni-glifo:{Ritmo.Glifo}ms;--pmvni-abrir:{Ritmo.Abrir}ms;--pmvni-fechar:{Ritmo.Fechar}ms;--pmvni-fundo:{Ritmo.Fundo}ms;"));
        // Os WebViews têm superfície própria. Uma camada por painel, com reserva sólida
        // se a preferência do Windows ou o navegador impedir a composição.
        css.Append("--pmvni-vidro:light-dark(#f6f6f8,#252525);--pmvni-desfoque:none;");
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

        // Só os itens de lista, segmentos e amostras diferem da ação comum.
        // O raio único também alcança essas variantes.
        switch (arquivo)
        {
            case "despacho.html":
                css.Append("@media (forced-colors:none){:root,.popup,#lateral,#busca,dialog{--passa:light-dark(#dcefe3,#264cc27f);--realce:light-dark(#187246,#4cc27f);--realce2:light-dark(#18724622,#4cc27f30);--borda:light-dark(#18191d22,#ffffff24)}}");
                css.Append(".popup button,#navegacao button,#achadosTexto button{--pmvni-forma:var(--pmvni-raio-item-menu)}");
                css.Append(".cores button{--pmvni-forma:var(--pmvni-raio-amostra)}");
                break;
            case "cad.html":
                css.Append("""
                    #openAside{--pmvni-forma:100vmax}
                    #empty{gap:12px}
                    #empty h1{font-size:var(--pmvni-titulo,24px);font-weight:600;letter-spacing:-.02em}
                    #openEmpty{padding-inline:22px}
                    @media(forced-colors:none){
                      #empty{background:linear-gradient(135deg,#ffffff0d,transparent 65%),var(--canvas)}
                      aside>details[open]>summary{background:var(--pmvni-vidro);border-radius:var(--pmvni-raio-item-menu)}
                    }
                    @media(max-height:430px){#empty{gap:4px}#empty h1{font-size:17px}}
                    """);
                break;
            case "pdf.html":
            case "LerPdfEmail.html":
                css.Append(":root{--accent:light-dark(#187246,#4cc27f)}");
                if (arquivo == "pdf.html") css.Append("""
                    aside button{--pmvni-forma:var(--pmvni-raio-item-menu)}
                    @media(forced-colors:none){
                      aside button[aria-current=page]{background:color-mix(in srgb,var(--pmvni-acao) 12%,var(--pmvni-vidro));box-shadow:inset 3px 0 var(--pmvni-acao)}
                    }
                    """);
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
            $":root{{--pmvni-fonte:{Tipografia.Interface.Source},sans-serif;--pmvni-corpo:{Tipografia.Corpo}px;--pmvni-detalhe:{Tipografia.Detalhe}px;--pmvni-botao:{Tipografia.Botao}px;--pmvni-raio:{RaioCampo.TopLeft}px;--pmvni-raio-botao:{Raio.TopLeft}px;--pmvni-sobre:{Ritmo.Sobre}ms;--pmvni-altura:{Altura}px;--pmvni-curva:cubic-bezier({Ritmo.CurvaX1},{Ritmo.CurvaY1},{Ritmo.CurvaX2},{Ritmo.CurvaY2});--pmvni-curva-mola:cubic-bezier({Ritmo.SaltoX1},{Ritmo.SaltoY1},{Ritmo.SaltoX2},{Ritmo.SaltoY2});--pmvni-curva-pressao:cubic-bezier({Ritmo.PressaoX1},{Ritmo.PressaoY1},{Ritmo.PressaoX2},{Ritmo.PressaoY2});--pmvni-curva-saida:cubic-bezier({Ritmo.SaidaX1},{Ritmo.SaidaY1},{Ritmo.SaidaX2},{Ritmo.SaidaY2});--pmvni-pressionar:{Ritmo.Pressionar}ms;--pmvni-soltar:{Ritmo.Soltar}ms;}}");
        css += FormattableString.Invariant($$"""
            :root {
              --pmvni-fundo:{{Ritmo.Fundo}}ms;
              --pmvni-salto:{{Ritmo.SaltoBotao}}ms;
              --pmvni-revelar:{{Ritmo.Revelar}}ms;
              --pmvni-menu:{{Ritmo.Menu}}ms;
              --pmvni-entrada-menu:translateY({{Ritmo.DeslocamentoMenu}}px) scale({{Ritmo.EscalaMenu}});
              --pmvni-entrada-dialogo:translateY({{Ritmo.DeslocamentoFlutuante}}px) scale({{Ritmo.EscalaFlutuanteAbrir}})
            }
            """);
        css += "@media screen { :where(button:not(#mesa *)) { font-family:var(--pmvni-fonte) } }";
        css += ControlesHtml(arquivo);
        var inicio = html.IndexOf("</style>", StringComparison.OrdinalIgnoreCase);
        if (inicio < 0) throw new InvalidDataException($"Faltam os estilos de {arquivo}.");
        string perfil = $"<style id=\"pmvni-perfil\" media=\"screen\">{PerfilWeb()}</style>";
        if (arquivo is "despacho.html" or "pdf.html") perfil += BaseDaAmostra;
        html = html.Insert(inicio + "</style>".Length, perfil);
        return Encoding.UTF8.GetBytes(html.Insert(inicio, css));
    }

    static string PerfilWeb()
    {
        var css = AparenciaDoMotor.VidroAtivo ? VidroWeb :
            ":root,.popup,[role=tooltip]{--pmvni-vidro:Canvas;--pmvni-desfoque:none}";
        if (Movimento.Permitido)
            css += """
                @media screen and (prefers-reduced-motion:no-preference) and (forced-colors:none) {
                  /* O alvo de clique permanece imóvel inclusive durante o recuo do glifo. */
                  button:enabled:not(:where(#mesa *,[contenteditable=true] *)) {
                    transition:background-color var(--pmvni-fundo) var(--pmvni-curva),border-color var(--pmvni-fundo) var(--pmvni-curva),color var(--pmvni-fundo) var(--pmvni-curva)
                  }
                  button:enabled:not(:where(#mesa *,[contenteditable=true] *)) > :is(svg,.icone,.icon) {
                    transform-origin:center;
                    scale:1;
                    transition:scale var(--pmvni-salto,var(--pmvni-soltar)) var(--pmvni-curva-mola,var(--pmvni-curva))
                  }
                  @media (hover:hover) {
                    button:enabled:hover:not(:active):not(:where(#mesa *,[contenteditable=true] *)) > :is(svg,.icone,.icon) {
                      scale:1.04
                    }
                  }
                  button:enabled:active:not(:where(#mesa *,[contenteditable=true] *)) > :is(svg,.icone,.icon) {
                    scale:.94;
                    transition:scale var(--pmvni-pressionar) var(--pmvni-curva-pressao,var(--pmvni-curva))
                  }
                  :is(input,select,textarea):not(:where(#mesa *,[contenteditable=true] *)) {
                    transition:border-color var(--pmvni-fundo) var(--pmvni-curva),background-color var(--pmvni-fundo) var(--pmvni-curva),box-shadow var(--pmvni-sobre) var(--pmvni-curva)
                  }
                  .popup,[role=tooltip],dialog[open] {
                    transform-origin:top center;
                    transition:opacity var(--pmvni-revelar) var(--pmvni-curva),transform var(--pmvni-menu) var(--pmvni-curva);
                  }
                  @starting-style {
                    .popup,[role=tooltip] { opacity:0; transform:var(--pmvni-entrada-menu) }
                    dialog[open] { opacity:0; transform:var(--pmvni-entrada-dialogo) }
                  }
                }
                """;
        else
            css += """
                @media screen {
                  :where(button,input,select,textarea,.popup,[role=tooltip],dialog,aside,#busca,#lateral,header,header *,#revisarComIa .contorno::before):not(:where(#mesa *,[contenteditable=true] *)) {
                    animation:none !important; transition:none !important
                  }
                }
                """;
        return css;
    }

    // Somente documentos internos com a folha de estilo instalada pelo motor.
    // Trocar o texto da folha preserva foco, histórico, seleção, câmera e zoom.
    internal static void Acompanhar(Microsoft.UI.Xaml.Controls.WebView2 web)
    {
        async void Atualizar()
        {
            try
            {
                if (!web.IsLoaded || web.CoreWebView2 is not { } core || !core.Settings.IsScriptEnabled) return;
                string css = System.Text.Json.JsonSerializer.Serialize(PerfilWeb());
                await core.ExecuteScriptAsync("(()=>{const e=document.querySelector('style#pmvni-perfil');if(e)e.textContent=" + css + "})()");
            }
            catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                // O visor foi fechado ou navegou durante a troca de aparência.
            }
        }
        void Ligar()
        {
            AparenciaDoMotor.Mudou -= Atualizar;
            AparenciaDoMotor.Mudou += Atualizar;
        }
        web.Loaded += (_, _) => { Ligar(); Atualizar(); };
        // A navegação pode ter começado com outra preferência ou uma cópia em memória.
        web.NavigationCompleted += (_, e) => { if (e.IsSuccess) Atualizar(); };
        web.Unloaded += (_, _) => AparenciaDoMotor.Mudou -= Atualizar;
        if (web.IsLoaded) Ligar();
    }
}

/// <summary>Milissegundos, curvas e parâmetros de mola do motor de movimento.
/// Inspirado em física de mola amortecida (SwiftUI / animations.dev / transitions.dev):
/// entradas rápidas com desaceleração suave, saídas mais curtas e zero impacto no layout.</summary>
internal static class Ritmo
{
    internal const int Pressionar = 85, Soltar = 165, Sobre = 135, SaltoBotao = 200;
    internal const int Menu = 195, Revelar = 150, Glifo = 140, Dica = 140;
    internal const int Faixa = 175, Aba = 185, Lateral = 215, Painel = 195;
    internal const int Abrir = 225, Fechar = 145, Destino = 85;
    internal const int Fundo = 110, AcenderBrilho = 160, ApagarBrilho = 220;

    internal const float OpacidadeConteudo = .72f, DuracaoRelativaOpacidade = .85f;
    internal const float RecuoMaximo = .038f, RecuoBordas = 3.5f;
    internal const float AmpliacaoMaxima = .025f, AmpliacaoBordas = 3f;
    // Curva CSS para WebViews (mola suave ao apontar, expo ease-out para entradas e saída rápida).
    internal const float SaltoX1 = .22f, SaltoY1 = 1.16f, SaltoX2 = .36f, SaltoY2 = 1f;
    internal const float CurvaX1 = .16f, CurvaY1 = 1f, CurvaX2 = .30f, CurvaY2 = 1f;
    internal const float PressaoX1 = .20f, PressaoY1 = 0f, PressaoX2 = 0f, PressaoY2 = 1f;
    internal const float SaidaX1 = .40f, SaidaY1 = 0f, SaidaX2 = 1f, SaidaY2 = 1f;

    // Parâmetros das molas nativas do compositor (DampingRatio entre 0,66 e 0,88 = orgânico sem exagero).
    internal const float AmortecimentoBotao = .74f, AmortecimentoRepouso = .88f;
    internal const int PeriodoBotao = 114, PeriodoRepouso = 98;
    internal const float AmortecimentoSelecao = .78f;
    internal const int PeriodoSelecao = 50;
    internal const float AmortecimentoMenu = .86f;
    internal const int PeriodoMenu = 44;
    internal const float AmortecimentoFlutuante = .84f;
    internal const int PeriodoFlutuante = 50;
    internal const float AmortecimentoGlifo = .66f;
    internal const int PeriodoGlifo = 42;

    // Reserva de espaço do modelo da faixa, independente da escala animada.
    internal const float PicoMaximo = .045f, PicoBordas = 4f;
    internal const float EscalaMenu = .965f, DeslocamentoMenu = -5f;
    internal const float EscalaFlutuanteAbrir = .955f, EscalaFlutuanteFechar = .975f;
    internal const float DeslocamentoFlutuante = 8f, EscalaGlifo = .74f;
    internal const float DeslocamentoFaixa = 4f, DeslocamentoAba = 8f, DeslocamentoLateral = 12f, DeslocamentoPainel = 8f, DeslocamentoSuspenso = -5f;
    internal const float OpacidadeMenu = .15f, OpacidadeDestino = .40f;
}
