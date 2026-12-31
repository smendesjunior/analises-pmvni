using System.Text.Json;
using System.Text.Json.Serialization;
using ACadSharp;
using ACadSharp.Tables;

namespace Pmvni.App.Cad;

internal sealed partial class DocumentoCad
{
    // Uma linha não precisa transportar os campos vazios de texto, cota, hachura e viewport.
    // Preserve false e zero. A omissão de nulos vale só para a projeção enviada ao visor CAD.
    static readonly JsonSerializerOptions JsonModeloCad = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal string MensagemParaVisor(bool revisao, bool atualizacao, string? selecionado, CancellationToken cancelamento = default) =>
        JsonSerializer.Serialize(new
        {
            tipo = revisao ? "revisao" : "documento", dados = Modelo(cancelamento), atualizacao, selecionado
        }, JsonModeloCad);

    // Distingue a referência mesmo quando os dois arquivos vieram de pastas diferentes com o mesmo nome.
    internal string NomeDaVista(string layout, bool inteiro, string? revisao)
    {
        var partes = new List<string> { Path.GetFileNameWithoutExtension(revisao ?? Nome) };
        if (revisao != null) partes.Add("revisão");
        if (layout.Length > 0) partes.Add(layout);
        partes.Add(inteiro ? "layout" : "vista");
        var nome = string.Join(" - ", partes);
        foreach (var c in Path.GetInvalidFileNameChars()) nome = nome.Replace(c, '_');
        // Sem ponto no nome, pois o seletor trataria o que vem depois dele como extensão.
        return nome.Replace('.', '_').Trim();
    }

    /// <summary>As camadas do desenho para o painel Exibir › Camadas do visor: nome, cor (#rrggbb, a do índice ou a cor verdadeira) e
    /// se o arquivo a traz desligada, congelada ou travada. Só leitura: ligar e desligar camadas no visor não altera o desenho.</summary>
    internal object[] Camadas()
    {
        lock (sincronismo)
        {
            return documento.Layers.Select(c => (object)new
            {
                nome = c.Name,
                cor = CorDoVisor(c.Color),
                desligada = !c.IsOn,
                congelada = c.Flags.HasFlag(LayerFlags.Frozen),
                travada = c.Flags.HasFlag(LayerFlags.Locked),
            }).ToArray();
        }
    }

    // Uma única paleta para o desenho e o painel. O ACadSharp 3.8.67 traz os cinzas para fundo claro
    // (250 = preto) e alguns matizes trocados (192 = vermelho). Gerar a rampa uma vez evita ambos.
    static readonly string[] PaletaAci = Enumerable.Range(0, 256).Select(CorAci).ToArray();

    static string CorAci(int indice)
    {
        if (indice < 10) return Rgb(new Color((short)indice));
        if (indice >= 250)
        {
            ReadOnlySpan<int> cinzas = [51, 91, 132, 173, 214, 255];
            int valor = cinzas[indice - 250];
            return $"#{valor:x2}{valor:x2}{valor:x2}";
        }

        // ACI 10 a 249: matizes a cada 15°, cinco intensidades, saturação plena nos pares e meia nos ímpares.
        ReadOnlySpan<int> intensidades = [100, 65, 50, 30, 15];
        int brilho = intensidades[indice % 10 / 2], matiz = indice / 10 - 1;
        int Canal(int fase)
        {
            int t = (matiz + fase) % 24;
            int nivel = Math.Clamp(Math.Abs(t - 12) - 4, 0, 4);
            return 255 * brilho * (indice % 2 == 0 ? 2 * nivel : 4 + nivel) / 800;
        }
        return $"#{Canal(0):x2}{Canal(16):x2}{Canal(8):x2}";
    }

    static string Rgb(Color cor) => $"#{cor.R:x2}{cor.G:x2}{cor.B:x2}";

    static string? CorDoVisor(Color cor, Dictionary<int, string>? coresRgb = null)
    {
        if (!cor.IsTrueColor) return cor.Index is >= 1 and <= 255 ? PaletaAci[cor.Index] : null;
        if (coresRgb is null) return Rgb(cor);
        if (!coresRgb.TryGetValue(cor.TrueColor, out var valor)) coresRgb[cor.TrueColor] = valor = Rgb(cor);
        return valor;
    }
}
