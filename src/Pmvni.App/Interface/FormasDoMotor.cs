using Microsoft.UI.Xaml;

namespace Pmvni.App;

/// <summary>
/// Catálogo dos cantos das ações. Carregado antes dos estilos, inclusive para StaticResource.
/// O mesmo cálculo alimenta o XAML, os controles criados por código e os visores internos.
/// </summary>
public sealed partial class FormasDoMotor : ResourceDictionary
{
    // null mantém a forma de cada variante. Um número em DIP fixa TODOS os botões, inclusive os internos.
    internal static double? RaioUnico => null;
    internal static CornerRadius Botao(CornerRadius variante) => RaioUnico is double r ? new(r) : variante;

    public FormasDoMotor()
    {
        if (RaioUnico is double valor && (!double.IsFinite(valor) || valor < 0))
            throw new ArgumentOutOfRangeException(nameof(RaioUnico));

        InitializeComponent();
        if (RaioUnico is not double raio) return;
        foreach (var chave in Keys.ToArray())
            this[chave] = new CornerRadius(raio);
    }
}
