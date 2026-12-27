using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Página Inicial › Figuras ▾ (correções 2026-11-16): os textos do menu das figuras do relatório. Sem tipos WinUI (testável).</summary>
public static class MenuFiguras
{
    /// <summary>"Figura 1 — Implantação" (sem título: só "Figura 1"), na ordem em que as figuras saem no relatório.</summary>
    public static IReadOnlyList<(string Id, string Texto)> Itens(IReadOnlyList<(string Id, string? Titulo)> figuras) =>
        figuras.Select((f, i) => (f.Id, "Figura " + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
            + (string.IsNullOrWhiteSpace(f.Titulo) ? "" : " — " + f.Titulo!.Trim()))).ToList();

    /// <summary>Os rótulos usados tanto no cartão de edição quanto na lista de conteúdo oculto.</summary>
    internal static List<(string Campo, string Nome)> Campos(FiguraRevisao figura, bool comCamada, bool incluirMarcacoesInteiras = false)
    {
        var campos = new List<(string Campo, string Nome)>
        {
            ("titulo", "Título"), ("prancha", "Prancha"), ("fonte", "Fonte"), ("texto", "Legenda"),
        };
        var numeradas = figura.Marcacoes.Where(m => m.Numerada);
        if (comCamada) numeradas = CamadaFiguras.Numeradas(figura).Select(x => x.Marcacao);
        foreach (var (marca, indice) in numeradas.Select((marca, indice) => (marca, indice + 1)))
        {
            if (incluirMarcacoesInteiras) campos.Add(($"marcacao/{marca.Id}", $"Nota {indice}"));
            campos.Add(($"marcacao/{marca.Id}/elemento", $"Nota {indice} · título"));
            campos.Add(($"marcacao/{marca.Id}/texto", $"Nota {indice} · texto"));
        }
        foreach (var (marca, indice) in figura.Marcacoes.Where(m => !m.Numerada).Select((marca, indice) => (marca, indice + 1)))
        {
            if (incluirMarcacoesInteiras) campos.Add(($"marcacao/{marca.Id}", $"Marcação de texto {indice}"));
            campos.Add(($"marcacao/{marca.Id}/texto", $"Marcação de texto {indice} · texto"));
        }
        return campos;
    }

    internal static string RotuloCampoOculto(FiguraRevisao figura, bool comCamada, string rotuloFigura, string campo)
    {
        var campos = Campos(figura, comCamada, incluirMarcacoesInteiras: true);
        var nome = campos.Find(c => c.Campo == campo).Nome;
        return nome is null ? rotuloFigura : $"{rotuloFigura} · {nome}";
    }
}
