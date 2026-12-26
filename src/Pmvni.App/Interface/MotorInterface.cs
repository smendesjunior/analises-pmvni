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
    internal static CornerRadius Raio => Recurso<CornerRadius>("ControlCornerRadius");

    // Cria apenas a folha de estilos dos controles do Editor. Nunca interceptar
    // mensagens, sites externos, o HTML do relatório ou a página impressa.
    internal static Stream Html(string arquivo)
    {
        using var fluxo = typeof(MotorInterface).Assembly.GetManifestResourceStream("Pmvni.App." + arquivo)
            ?? throw new FileNotFoundException("Recurso de interface não encontrado.", arquivo);
        using var leitor = new StreamReader(fluxo, Encoding.UTF8);
        var html = leitor.ReadToEnd();
        var css = FormattableString.Invariant(
            $":root{{--pmvni-raio:{Raio.TopLeft}px;--pmvni-altura:{Altura}px;--pmvni-pressionar:{Ritmo.Pressionar}ms;--pmvni-soltar:{Ritmo.Soltar}ms;}}");
        if (Movimento.Permitido)
            css += """
                @media screen and (prefers-reduced-motion:no-preference) and (forced-colors:none) {
                  :where(button:enabled) { transition:scale var(--pmvni-soltar) cubic-bezier(.22,.08,.24,1) }
                  :where(button:enabled:active) { scale:.99; transition-duration:var(--pmvni-pressionar) }
                }
                """;
        var inicio = html.IndexOf("<style>", StringComparison.OrdinalIgnoreCase);
        if (inicio < 0) throw new InvalidDataException($"Faltam os estilos de {arquivo}.");
        return new MemoryStream(Encoding.UTF8.GetBytes(html.Insert(inicio + 7, css)), writable: false);
    }
}

/// <summary>Milissegundos de interface. O tempo das operações vem dos próprios serviços.</summary>
internal static class Ritmo
{
    internal const int Pressionar = 90, Soltar = 145;
    internal const int Menu = 210, Revelar = 155, Glifo = 135, Dica = 140;
    internal const int Faixa = 175, Aba = 180, Lateral = 215, Painel = 190;
    internal const int Abrir = 235, Fechar = 165, Destino = 80;
    internal const float RecuoMaximo = .03f;
}
