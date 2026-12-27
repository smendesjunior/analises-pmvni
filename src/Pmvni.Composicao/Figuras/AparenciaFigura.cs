using System.Globalization;
using System.Text.Json.Nodes;

namespace Pmvni.Composicao.Figuras;

/// <summary>Posição de um bloco de imagem e legenda no fluxo. Largura e esquerda são
/// percentuais da área de texto, recuo em mm, moldura em pixels CSS.</summary>
public sealed record AparenciaFigura(int Largura = 100, int Esquerda = 0, int Recuo = 0,
    string Cor = "", int Espessura = 1, int Raio = 11, string Traco = "solid")
{
    public const string Chave = "_apresentacao_figura";
    public const int LarguraMinima = 55;
    public const int RecuoMaximo = 110;
    public static AparenciaFigura Padrao { get; } = new();

    public bool Valida => Largura is >= LarguraMinima and <= 100 && Esquerda >= 0 && Esquerda <= 100 - Largura &&
        Recuo is >= 0 and <= RecuoMaximo && Espessura is >= 0 and <= 6 && Raio is >= 0 and <= 32 &&
        Traco is "solid" or "dashed" or "dotted" &&
        (Cor == "" || Cor is { Length: 7 } && Cor[0] == '#' && Cor.Skip(1).All(char.IsAsciiHexDigit));

    public JsonObject ParaJson() => new()
    {
        ["largura"] = Largura, ["esquerda"] = Esquerda, ["recuo"] = Recuo,
        ["cor"] = Cor, ["espessura"] = Espessura, ["raio"] = Raio, ["traco"] = Traco
    };

    // Reconstrua somente os parâmetros conhecidos. Nenhum estilo livre do arquivo vira HTML.
    public static AparenciaFigura Ler(Func<string, string?> ler)
    {
        int Numero(string chave, int padrao) =>
            int.TryParse(ler(chave), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : padrao;
        var a = new AparenciaFigura(Numero("largura", 100), Numero("esquerda", 0), Numero("recuo", 0),
            ler("cor") ?? "", Numero("espessura", 1), Numero("raio", 11), ler("traco") ?? "solid");
        return a.Valida ? a : Padrao;
    }

    internal string Estilo()
    {
        if (!Valida || this == Padrao) return "";
        var cor = Cor.Length == 0 ? "var(--line)" : Cor;
        return FormattableString.Invariant($"box-sizing:border-box;width:{Largura}%;margin-left:{Esquerda}%;margin-top:{Recuo}mm;border:{Espessura}px {Traco} {cor};border-radius:{Raio}px;grid-template-columns:57% minmax(0,1fr);overflow-wrap:anywhere");
    }
}
