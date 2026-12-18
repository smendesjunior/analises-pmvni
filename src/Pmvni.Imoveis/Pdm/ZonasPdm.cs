using System.Text.Json;

namespace Pmvni.Imoveis;

/// <summary>A lei de onde vêm os quadros das zonas: o texto compilado do PDM, a data da versão consultada, o endereço na Câmara
/// (nulo se o arquivo trouxer outro endereço) e as regras que valem para todas as zonas.</summary>
public sealed record FontePdm(string Versao, string Fonte, Uri? Url, IReadOnlyList<string> RegrasGerais);

/// <summary>O que o PDM diz de uma zona: os índices do Anexo VI e os usos do Anexo V como a lei escreve, as notas e condições da zona
/// e os dispositivos consultados. Nos usos, o tom é <c>ok</c> (Permitido), <c>erro</c> (Proibido) ou <c>alerta</c> (condicionado).</summary>
public sealed record ZonaPdm(string Sigla, string Nome, string Referencia, IReadOnlyList<LinhaFicha> Indices,
    IReadOnlyList<LinhaFicha> Usos, IReadOnlyList<string> Observacoes)
{
    // A chave é o nome do campo no quadro, nunca a posição da linha ou o índice de outra zona.
    static readonly (string Campo, string Rotulo)[] Campos =
    [
        ("Altura máxima", "Altura máxima"),
        ("Gabarito máximo", "Gabarito máximo"),
        ("Taxa de ocupação máxima", "TO/CO · Ocupação máx."),
        ("Coeficiente de aproveitamento máximo", "CA · Aproveitamento máx."),
        ("Taxa de permeabilidade mínima", "TP · Permeabilidade mín."),
        ("Afastamento frontal mínimo", "Afast. frontal mínimo"),
        ("Afastamento lateral mínimo", "Afast. lateral mínimo"),
        ("Afastamento de fundos mínimo", "Afast. de fundos mínimo"),
        ("Área mínima do lote", "Área mínima do lote"),
        ("Testada mínima", "Testada mínima"),
    ];

    /// <summary>As zonas naturais têm regime próprio no art. 34, § 7º. Uma lacuna em outra zona exige conferência.</summary>
    public bool SemQuadroNoAnexoVI => Indices.Count == 0 && Sigla is "ZN-1" or "ZN-2";

    /// <summary>A ficha exibe os dez campos também nas duas zonas naturais, ausentes do Anexo VI.
    /// Os textos de apresentação não entram em <see cref="Indices"/>, que preserva apenas os dados transcritos.</summary>
    public IEnumerable<(string Campo, LinhaFicha Linha)> IndicesDaFicha()
    {
        var ausente = SemQuadroNoAnexoVI ? "Não consta" : "A conferir";
        foreach (var (campo, rotulo) in Campos)
        {
            var valor = Indices.FirstOrDefault(i => i.Rotulo == campo)?.Valor;
            yield return (campo, new LinhaFicha(rotulo, string.IsNullOrWhiteSpace(valor) ? ausente : valor));
        }
    }
}

/// <summary>O relatório da zona aberto pela tag do mapa no Visualizador QGIS (2026-12-17). Os dados ficam em <c>Pdm\pdm.json</c>,
/// embutido no programa: é o mesmo quadro usado na consulta de campo, transcrito do texto compilado da Lei 1.382/2020. Ao atualizar a
/// lei, troque o arquivo inteiro e confira <c>ZonasPdmTestes</c>.</summary>
public static class ZonasPdm
{
    const string SiteDaCamara = "camaravni.camarasempapel.com.br";

    static readonly Lazy<(FontePdm Fonte, Dictionary<string, ZonaPdm> Zonas)> Base = new(Ler);

    public static FontePdm Fonte => Base.Value.Fonte;

    /// <summary>A zona pela sigla como o mapa escreve ("ZCC1", "ZCC-1", "zcc 1"); null = a sigla não consta do quadro.</summary>
    public static ZonaPdm? Consultar(string? zona) =>
        Chave(zona) is { Length: > 0 } chave && Base.Value.Zonas.TryGetValue(chave, out var achada) ? achada : null;

    /// <summary>A sigla sem espaços, hífens nem caixa: a base QGIS escreve "ZCC1" e a lei, "ZCC-1".</summary>
    static string Chave(string? zona) => new((zona ?? "").ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());

    static (FontePdm, Dictionary<string, ZonaPdm>) Ler()
    {
        using var doc = JsonDocument.Parse(DadosVisor.Recurso("pdm.json"));
        var raiz = doc.RootElement;
        static string Texto(JsonElement e, string campo) => e.GetProperty(campo).GetString() ?? "";
        static List<string> Textos(JsonElement e, string campo) =>
            e.GetProperty(campo).EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList();
        static List<LinhaFicha> Linhas(JsonElement e, string campo, bool comTom) =>
            e.GetProperty(campo).EnumerateArray().Select(x =>
            {
                var valor = Texto(x, "valor");
                return new LinhaFicha(Texto(x, "rotulo"), valor, !comTom ? null : valor switch { "Permitido" => "ok", "Proibido" => "erro", _ => "alerta" });
            }).ToList();

        // Só o endereço da Câmara abre no navegador: o arquivo não decide para onde o programa manda o usuário.
        var url = Uri.TryCreate(Texto(raiz, "url"), UriKind.Absolute, out var lido) && lido.Scheme == Uri.UriSchemeHttps && lido.Host == SiteDaCamara ? lido : null;
        var fonte = new FontePdm(Texto(raiz, "versao"), Texto(raiz, "fonte"), url, Textos(raiz, "regrasGerais"));

        var zonas = new Dictionary<string, ZonaPdm>(StringComparer.Ordinal);
        foreach (var item in raiz.GetProperty("zonas").EnumerateObject())
        {
            var z = item.Value;
            var zona = new ZonaPdm(item.Name, Texto(z, "nome"), Texto(z, "referencia"), Linhas(z, "indices", false), Linhas(z, "usos", true), Textos(z, "observacoes"));
            zonas[Chave(item.Name)] = zona;
            foreach (var alias in Textos(z, "alias")) zonas[Chave(alias)] = zona;
        }
        return (fonte, zonas);
    }
}
