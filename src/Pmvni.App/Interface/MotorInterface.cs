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
    internal static CornerRadius TopoCartao => Recurso<CornerRadius>("PmvniRaioTopoCartao");

    // Estilos para a área de trabalho dos quatro visores. Uma regra de botão não pode
    // depender da precedência da regra dos campos (header, .acoes, aside e popups).
    static string ControlesHtml(string arquivo)
    {
        static string Px(double n) => FormattableString.Invariant($"{n}px");
        static string Variante(double r) => Px(FormasDoMotor.Botao(new(r)).TopLeft);
        var css = new StringBuilder("@media screen {");
        void Regra(string seletor, double raio) =>
            css.Append(seletor).Append("{--pmvni-forma:").Append(Variante(raio)).Append('}');

        // --pmvni-forma é definida no botão, nunca em um contêiner que a repassaria aos filhos.
        switch (arquivo)
        {
            case "despacho.html":
                Regra("header button, #busca button, .acoes button", 11);
                Regra("#abas > button", 5);
                Regra("#revisarComIa, #achadosTexto button", 10);
                Regra("#popRevisaoIa button", 7);
                Regra(".popup button, #navegacao button", 4);
                Regra(".cores button", 3);
                break;
            case "cad.html":
                Regra("aside button, #openEmpty", 11);
                Regra("#closeAside", 6);
                Regra("#openAside", 999);
                break;
            case "pdf.html":
                Regra("aside button", 10);
                break;
        }
        css.Append("button{border-radius:var(--pmvni-forma,var(--pmvni-raio-botao)) !important;font-weight:500}");
        if (Opacidade != 1)
            css.Append(FormattableString.Invariant($"button,input,select,textarea{{opacity:{Opacidade}}}"));
        return css.Append('}').ToString();
    }

    // Cria apenas a folha de estilos dos controles do Editor. Nunca interceptar
    // mensagens, sites externos, o HTML do relatório ou a página impressa.
    internal static Stream Html(string arquivo)
    {
        using var fluxo = typeof(MotorInterface).Assembly.GetManifestResourceStream("Pmvni.App." + arquivo)
            ?? throw new FileNotFoundException("Recurso de interface não encontrado.", arquivo);
        using var leitor = new StreamReader(fluxo, Encoding.UTF8);
        var html = leitor.ReadToEnd();
        var css = FormattableString.Invariant(
            $":root{{--pmvni-fonte:{Tipografia.Interface.Source},sans-serif;--pmvni-corpo:{Tipografia.Corpo}px;--pmvni-detalhe:{Tipografia.Detalhe}px;--pmvni-botao:{Tipografia.Botao}px;--pmvni-raio:{RaioCampo.TopLeft}px;--pmvni-raio-botao:{Raio.TopLeft}px;--pmvni-sobre:{Ritmo.Sobre}ms;--pmvni-altura:{Altura}px;--pmvni-curva:cubic-bezier({Ritmo.CurvaX1},{Ritmo.CurvaY1},{Ritmo.CurvaX2},{Ritmo.CurvaY2});--pmvni-pressionar:{Ritmo.Pressionar}ms;--pmvni-soltar:{Ritmo.Soltar}ms;}}");
        css += "@media screen { :where(button) { font-family:var(--pmvni-fonte) } }";
        if (Movimento.Permitido)
            css += """
                @media screen and (prefers-reduced-motion:no-preference) and (forced-colors:none) {
                  :where(button:enabled) { transition:scale var(--pmvni-soltar) var(--pmvni-curva) }
                  @media (hover:hover) {
                    :where(button:enabled:hover) { scale:1.012; transition-duration:var(--pmvni-sobre) }
                  }
                  :where(button:enabled:active) { scale:.975; transition-duration:var(--pmvni-pressionar) }
                }
                """;
        css += ControlesHtml(arquivo);
        var inicio = html.IndexOf("</style>", StringComparison.OrdinalIgnoreCase);
        if (inicio < 0) throw new InvalidDataException($"Faltam os estilos de {arquivo}.");
        return new MemoryStream(Encoding.UTF8.GetBytes(html.Insert(inicio, css)), writable: false);
    }
}

/// <summary>Milissegundos de interface. O tempo das operações vem dos próprios serviços.</summary>
internal static class Ritmo
{
    internal const int Pressionar = 90, Soltar = 165, Sobre = 135;
    internal const int Menu = 210, Revelar = 155, Glifo = 135, Dica = 140;
    internal const int Faixa = 175, Aba = 180, Lateral = 215, Painel = 190;
    internal const int Abrir = 235, Fechar = 165, Destino = 80;
    internal const float RecuoMaximo = .05f, RecuoBordas = 4f;
    internal const float AmpliacaoMaxima = .025f, AmpliacaoBordas = 2.5f, EntradaItem = -2f;
    internal const float EscalaMenuX = .978f, EscalaMenuY = .965f, OpacidadeMenu = .42f;
    internal const float AlturaMenu = -6, OpacidadeDestino = .40f;
    internal const float CurvaX1 = .22f, CurvaY1 = .08f, CurvaX2 = .24f, CurvaY2 = 1;
}
