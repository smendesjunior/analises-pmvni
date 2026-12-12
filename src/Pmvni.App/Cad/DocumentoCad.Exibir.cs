using ACadSharp.Tables;

namespace Pmvni.App.Cad;

internal sealed partial class DocumentoCad
{
    /// <summary>As camadas do desenho para o painel Exibir › Camadas do visor: nome, cor (#rrggbb, a do índice ou a cor verdadeira) e
    /// se o arquivo a traz desligada, congelada ou travada. Só leitura: ligar e desligar camadas no visor não altera o desenho.</summary>
    internal object[] Camadas()
    {
        lock (sincronismo)
        {
            return documento.Layers.Select(c => (object)new
            {
                nome = c.Name,
                cor = CorDaCamada(c),
                desligada = !c.IsOn,
                congelada = c.Flags.HasFlag(LayerFlags.Frozen),
                travada = c.Flags.HasFlag(LayerFlags.Locked),
            }).ToArray();
        }
    }

    static string? CorDaCamada(Layer camada)
    {
        // Um índice fora da tabela de cores (arquivo danificado) deixa a camada sem amostra de cor, não derruba a lista.
        try
        {
            var cor = camada.Color;
            return $"#{cor.R:x2}{cor.G:x2}{cor.B:x2}";
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }
}
