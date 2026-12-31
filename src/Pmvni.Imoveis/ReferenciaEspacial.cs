using System.Globalization;

namespace Pmvni.Imoveis;

/// <summary>Subconjunto de WKT1 e WKT2 lido pelo conversor municipal. A unidade de cada parâmetro
/// pertence ao respectivo nó do WKT. O elipsoide em metros não prova que o plano está em metros.</summary>
internal static class ReferenciaEspacial
{
    const double Grau = Math.PI / 180;
    static InvalidDataException Invalida() =>
        new("referência espacial incompleta ou incompatível no .prj. Use SIRGAS 2000 ou WGS 84 em graus ou UTM 24S em metros");

    sealed record No(string Tipo, List<string> Valores, List<No> Filhos)
    {
        public string Nome => string.Concat((Valores.FirstOrDefault() ?? "")
            .Normalize(System.Text.NormalizationForm.FormD).Where(char.IsAsciiLetterOrDigit));
        public No? Filho(params string[] tipos) => Filhos.Where(n => tipos.Contains(n.Tipo)).ToArray() switch
        {
            [] => null, [var unico] => unico, _ => throw Invalida()
        };
        public bool Numero(int indice, double esperado) =>
            double.TryParse(Valores.ElementAtOrDefault(indice), NumberStyles.Float, CultureInfo.InvariantCulture, out var valor)
            && Math.Abs(valor - esperado) < 1e-10;
    }

    static No Ler(string texto)
    {
        if (texto.Length > 256 * 1024) throw Invalida();
        var i = 0;
        char Proximo()
        {
            while (i < texto.Length && char.IsWhiteSpace(texto[i])) i++;
            return i == texto.Length ? '\0' : texto[i];
        }
        string Token()
        {
            if (Proximo() == '"')
            {
                var inicio = ++i;
                while (i < texto.Length && texto[i] != '"') i++;
                if (i == texto.Length) throw Invalida();
                return texto[inicio..i++];
            }
            var pos = i;
            while (i < texto.Length && !char.IsWhiteSpace(texto[i]) && texto[i] is not ('[' or ']' or ',')) i++;
            if (i == pos) throw Invalida();
            return texto[pos..i];
        }
        No Bloco(string tipo, int nivel)
        {
            if (nivel > 30 || Proximo() != '[') throw Invalida();
            i++;
            var no = new No(tipo, [], []);
            while (true)
            {
                var token = Token();
                if (Proximo() == '[') no.Filhos.Add(Bloco(token, nivel + 1));
                else no.Valores.Add(token);
                var separador = Proximo();
                if (separador == ']') { i++; return no; }
                if (separador != ',') throw Invalida();
                i++;
            }
        }
        var raiz = Bloco(Token(), 0);
        if (Proximo() != '\0') throw Invalida();
        return raiz;
    }

    static bool Unidade(No? no, double escala) => no is not null && no.Numero(1, escala) &&
        (escala == Grau ? no.Nome is "DEGREE" or "DEGREES" or "GRAU"
        : no.Nome is "METRE" or "METER" or "METRES" or "METERS" or "M");

    static bool Eixos(No no, double escala)
    {
        var eixos = no.Filhos.Where(n => n.Tipo == "AXIS").ToArray();
        var unidade = no.Filho("UNIT", "ANGLEUNIT", "LENGTHUNIT");
        if (unidade is not null && !Unidade(unidade, escala)) return false;
        if (eixos.Length == 0) return unidade is not null;
        if (eixos.Length != 2) return false;
        var primeiro = eixos[0].Valores.ElementAtOrDefault(1);
        var segundo = eixos[1].Valores.ElementAtOrDefault(1);
        return eixos.All(e => Unidade(e.Filho("UNIT", "ANGLEUNIT", "LENGTHUNIT") ?? unidade, escala))
            && (primeiro == "EAST" && segundo == "NORTH" || escala == Grau && primeiro == "NORTH" && segundo == "EAST");
    }

    public static bool Geografica(string texto)
    {
        var raiz = Ler(texto.ToUpperInvariant());
        var graus = raiz.Tipo is "GEOGCS" or "GEOGCRS" or "GEODCRS";
        if (!graus && raiz.Tipo is not ("PROJCS" or "PROJCRS")) throw Invalida();
        var geo = graus ? raiz : raiz.Filho("GEOGCS", "BASEGEOGCRS", "BASEGEODCRS") ?? throw Invalida();
        var datum = geo.Filho("DATUM", "ENSEMBLE") ?? throw Invalida();
        var elipsoide = datum.Filho("SPHEROID", "ELLIPSOID") ?? throw Invalida();
        var meridiano = geo.Filho("PRIMEM") ?? throw Invalida();
        var sirgas = datum.Nome.Contains("SIRGAS2000") || datum.Nome.Contains("SISTEMADEREFERENCIAGEOCENTRICOPARALASAMERICAS2000");
        if (!sirgas && !datum.Nome.Contains("WGS1984") && !datum.Nome.Contains("WGS84") &&
            !datum.Nome.Contains("WORLDGEODETICSYSTEM1984")) throw Invalida();
        if (!elipsoide.Numero(1, 6378137) || !elipsoide.Numero(2, sirgas ? 298.257222101 : 298.257223563) ||
            !meridiano.Numero(1, 0) || meridiano.Filho("ANGLEUNIT") is { } ang && !Unidade(ang, Grau) ||
            elipsoide.Filho("LENGTHUNIT") is { } comprimento && !Unidade(comprimento, 1) ||
            (graus || geo.Tipo == "GEOGCS") && !Eixos(geo, Grau)) throw Invalida();
        var codigo = raiz.Filho("AUTHORITY", "ID");
        if (codigo?.Nome == "EPSG" && !codigo.Numero(1, graus ? sirgas ? 4674 : 4326 : sirgas ? 31984 : 32724))
            throw Invalida();
        if (graus) return true;
        var projecao = raiz.Filho("CONVERSION") ?? raiz;
        if (projecao.Filho("PROJECTION", "METHOD")?.Nome != "TRANSVERSEMERCATOR" || !Eixos(raiz, 1))
            throw Invalida();
        var parametros = projecao.Filhos.Where(n => n.Tipo == "PARAMETER").ToArray();
        bool Confere(double valor, double unidade, params string[] nomes)
        {
            if (parametros.Where(p => nomes.Contains(p.Nome)).ToArray() is not [var p] || !p.Numero(1, valor)) return false;
            var u = p.Filho("UNIT", "ANGLEUNIT", "LENGTHUNIT", "SCALEUNIT");
            return u is null || (unidade == 0 ? u.Nome == "UNITY" && u.Numero(1, 1) : Unidade(u, unidade));
        }
        if (parametros.Length != 5 || !Confere(-39, Grau, "CENTRALMERIDIAN", "LONGITUDEOFNATURALORIGIN") ||
            !Confere(0, Grau, "LATITUDEOFORIGIN", "LATITUDEOFNATURALORIGIN") ||
            !Confere(0.9996, 0, "SCALEFACTOR", "SCALEFACTORATNATURALORIGIN") ||
            !Confere(500000, 1, "FALSEEASTING") || !Confere(10000000, 1, "FALSENORTHING"))
            throw Invalida();
        return false;
    }
}
