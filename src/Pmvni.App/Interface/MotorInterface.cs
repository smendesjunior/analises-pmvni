using Microsoft.UI.Xaml;
using System.Text;

namespace Pmvni.App;

/// <summary>A mesma medida do XAML para controles montados em C# e HTML interno.
/// Ler no thread de interface. Não guardar pincéis que dependem do tema.</summary>
internal static class MotorInterface
{
    static T Recurso<T>(string chave) => (T)Application.Current.Resources[chave];
    internal static double Altura => Recurso<double>("PmvniAlturaControle");
    internal static Thickness RecuoFaixa => Recurso<Thickness>("PmvniRecuoComandoFaixa");
    internal static Thickness RecuoFiltro => Recurso<Thickness>("PmvniRecuoFiltro");
    internal static CornerRadius Raio => Recurso<CornerRadius>("PmvniRaioBotao");
    internal static CornerRadius RaioCampo => Recurso<CornerRadius>("ControlCornerRadius");
    internal static CornerRadius RaioCartao => Recurso<CornerRadius>("PmvniRaioCartao");
    internal static CornerRadius TopoCartao => Recurso<CornerRadius>("PmvniRaioTopoCartao");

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
        // A regra compartilhada vem depois das regras simples. Seletores de ferramentas
        // especializadas continuam tendo precedência e a impressão nunca recebe esses estilos.
        css += "@media screen { button { border-radius:var(--pmvni-raio-botao); font-weight:500 } }";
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
