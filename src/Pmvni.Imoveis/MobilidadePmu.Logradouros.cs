using System.Globalization;
using NetTopologySuite.Algorithm.Distance;
using NetTopologySuite.Geometries;

namespace Pmvni.Imoveis;

/// <summary>O mesmo trecho reconhecido nas duas bases. A geometria do eixo cadastral orienta o mapa;
/// os comprimentos e demais medidas continuam identificados por fonte.</summary>
public sealed record TrechoLogradouro(Feicao Eixo, string NomeSQLink, string IdSQLink, IReadOnlyList<MobilidadePmu.Registro> Registros)
{
    public const string Fontes = "Eixo cadastral QGIS e levantamento SQLink PMU";
    public string Nome => MapaLocalizacao.NomeRua(Eixo.Atributo("NomeLogra")!);

    public IEnumerable<LinhaFicha> DadosCadastrais()
    {
        yield return new("Logradouro", Eixo.Atributo("NomeLogra")!);
        foreach (var (campo, valor) in Eixo.Atributos)
        {
            if (campo.Equals("NomeLogra", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(valor) || valor.All(c => c == '*')) continue;
            yield return new(campo.Equals("fid", StringComparison.OrdinalIgnoreCase) ? "FID" : campo, valor);
        }
        yield return new("Comprimento do eixo", Eixo.Geometria!.Length.ToString("N2", CultureInfo.GetCultureInfo("pt-BR")) + " m");
    }
}

public sealed partial class MobilidadePmu
{
    readonly Dictionary<int, TrechoLogradouro> trechosPorEixo = [];
    readonly Dictionary<int, TrechoLogradouro> trechosPorFeicaoPmu = [];

    public TrechoLogradouro? TrechoDoEixo(int indice) => trechosPorEixo.GetValueOrDefault(indice);
    internal TrechoLogradouro? TrechoDaFeicaoPmu(int indice) => trechosPorFeicaoPmu.GetValueOrDefault(indice);

    internal void AssociarEixos(IReadOnlyList<Feicao> eixos, CancellationToken ct)
    {
        var indices = Enumerable.Range(0, feicoes.Count);
        var vias = indices.Where(i => feicoes[i].Tema == "Via").ToLookup(i => Chave(feicoes[i].Via));
        var calcadas = indices.Where(i => feicoes[i].Tema == "Calçada").ToLookup(i => Chave(feicoes[i].Via));
        var pares = new List<(Feicao Eixo, int Via)>();
        foreach (var eixo in eixos)
        {
            ct.ThrowIfCancellationRequested();
            var chave = Chave(eixo.Atributo("NomeLogra") ?? "");
            if (chave.Length == 0 || eixo.Geometria is not LineString linha) continue;
            foreach (var i in vias[chave])
                if (feicoes[i].Forma is LineString via && MesmoTrecho(linha, via, 6))
                    pares.Add((eixo, i));
        }
        var candidatosPorEixo = pares.ToLookup(p => p.Eixo.Indice);
        foreach (var grupo in pares.GroupBy(p => p.Via))
        {
            ct.ThrowIfCancellationRequested();
            if (grupo.Count() != 1) continue;
            var (eixo, i) = grupo.First();
            if (candidatosPorEixo[eixo.Indice].Count() != 1) continue;
            var via = feicoes[i];
            var chave = Chave(via.Via);
            // As calçadas do SQLink que representam o trecho pelo MESMO eixo entram na ficha.
            // Uma calçada levantada em outro traçado continua selecionável por conta própria.
            var coincidentes = calcadas[chave].Where(c => feicoes[c].Forma is LineString calcada &&
                MesmoTrecho((LineString)via.Forma, calcada, 0.2)).ToList();
            var registros = new List<Registro> { via.Registro };
            registros.AddRange(coincidentes.Select(c => feicoes[c].Registro));
            registros.AddRange(PontosDoTrecho(new Elemento(chave, via.Forma, via.Registro)).Select(p => p.Dados));
            var trecho = new TrechoLogradouro(eixo, via.Via, via.Registro.Id, registros);
            trechosPorEixo.Add(eixo.Indice, trecho);
            trechosPorFeicaoPmu.Add(i, trecho);
            foreach (var c in coincidentes) trechosPorFeicaoPmu[c] = trecho;
        }
    }

    internal static bool MesmoTrecho(LineString a, LineString b, double tolerancia)
    {
        // Verifica as duas extremidades (inclusive em sentido inverso) e todo o percurso.
        // Limitar a tolerância pela extensão evita englobar uma quadra curta na sua vizinha.
        var curta = Math.Min(a.Length, b.Length);
        if (curta <= 0 || curta < .85 * Math.Max(a.Length, b.Length)) return false;
        var limite = Math.Min(tolerancia, curta / 6);
        var a0 = a.GetCoordinateN(0);
        var a1 = a.GetCoordinateN(a.NumPoints - 1);
        var b0 = b.GetCoordinateN(0);
        var b1 = b.GetCoordinateN(b.NumPoints - 1);
        var pontasConferem = (a0.Distance(b0) <= limite && a1.Distance(b1) <= limite) ||
            (a0.Distance(b1) <= limite && a1.Distance(b0) <= limite);
        return pontasConferem && DiscreteHausdorffDistance.Distance(a, b, .25) <= limite;
    }
}
