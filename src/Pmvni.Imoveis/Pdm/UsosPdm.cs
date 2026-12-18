using System.Text.Json;

namespace Pmvni.Imoveis;

public sealed record GrupoUsoPdm(string Sigla, string Nome, string Categoria, string Artigo, string Descricao, string Exemplos);

public sealed record AtividadePdm(string Cnae, string Atividade, string Grupo)
{
    public string GrupoExibido => Grupo == "*" ? "Sem grupo" : Grupo;
    internal string Digitos { get; } = new(Cnae.Where(char.IsAsciiDigit).ToArray());
}

/// <summary>Lei 1.382/2020, compilação de 16/10/2026. As categorias resumem os arts. 39 a 42.
/// O Anexo III identifica a atividade. A permissão da zona continua vindo exclusivamente do Anexo V.</summary>
public static class UsosPdm
{
    public static IReadOnlyList<GrupoUsoPdm> Grupos { get; } =
    [
        new("RU", "Unifamiliar", "Residencial", "Art. 39, I",
            "Moradia permanente com uma única unidade residencial autônoma.",
            "Casa com uma unidade independente."),
        new("RM", "Multifamiliar", "Residencial", "Art. 39, II",
            "Moradia permanente com duas ou mais unidades residenciais autônomas.",
            "Um edifício com vários apartamentos."),
        new("CS1", "Comércio e serviços 1", "Comércio e serviços", "Art. 40, I",
            "Atividades compatíveis com a moradia, inclusive em imóveis de uso misto.",
            "Minimercados, lojas de roupas, farmácias e restaurantes."),
        new("CS2", "Comércio e serviços 2", "Comércio e serviços", "Art. 40, II",
            "Estabelecimentos de médio porte que atendem moradores e podem incomodar a vizinhança.",
            "Supermercados, oficinas de veículos e lojas de materiais de construção."),
        new("CS3", "Comércio e serviços 3", "Comércio e serviços", "Art. 40, III",
            "Grande porte, com impacto no trânsito, ruído, odores, poluição ou aglomeração. O Município define os estudos exigidos.",
            "Hipermercados, postos de combustíveis e atacado de mármores e granitos."),
        new("AP", "Agricultura e produção florestal", "Agricultura, produção florestal, pecuária e pesca", "Art. 42, I",
            "Produção agrícola ou florestal sem poluição ambiental, com autorização das secretarias competentes quando exigida.",
            "Cultivo de café e uva, horticultura e floricultura."),
        new("PP", "Pecuária e pesca", "Agricultura, produção florestal, pecuária e pesca", "Art. 42, II",
            "Criação de animais e pesca sem poluição ambiental, com autorização das secretarias competentes quando exigida.",
            "Criação de bovinos e aves, pesca e aquicultura em água doce."),
        new("I1", "Indústria diversificada 1", "Indústria", "Art. 41, I",
            "Processos simples ou semiartesanais, com ruído baixo e emissão desprezível. Em zona residencial, até 80 m² vinculados à atividade. Confira também as alíneas do inciso I.",
            "Fabricação de pães, biscoitos e massas alimentícias."),
        new("I2", "Indústria diversificada 2", "Indústria", "Art. 41, II",
            "Processos incompatíveis com a moradia que exigem controle ambiental e segurança. Inclui atividades de I1 acima de 80 m² em zona residencial.",
            "Torrefação de café, fabricação de vinho, laticínios e colchões."),
        new("I3", "Indústria especial", "Indústria", "Art. 41, III",
            "Risco elevado de contaminação ou exigência de localização específica. Exige controles rigorosos e estudos de impacto (EIV e EIA/RIMA).",
            "Fabricação de cimento, papel e explosivos, além de fundição de ferro e aço.")
    ];

    // Cópia local do Anexo III, com as alterações da Lei 1.415/2021. Excluem-se cabeçalhos sem classificação.
    // O asterisco das duas subclasses de telecomunicações é uma ressalva expressa, não uma proibição.
    static readonly Lazy<AtividadePdm[]> Anexo = new(() =>
        JsonSerializer.Deserialize<AtividadePdm[]>(DadosVisor.Recurso("atividades-pdm.json"), JsonSerializerOptions.Web)
        ?? throw new InvalidDataException("Anexo III do PDM indisponível."));

    public static LinhaFicha? Situacao(ZonaPdm zona, string sigla) =>
        zona.Usos.FirstOrDefault(l => l.Rotulo.StartsWith(sigla + " · ", StringComparison.Ordinal));

    static string Codigo(string termo) => termo.All(c => char.IsAsciiDigit(c) || c is '.' or '-' or '/')
        ? new string(termo.Where(char.IsAsciiDigit).ToArray()) : "";

    // Uma subclasse ausente nunca herda automaticamente a situação da classe mais ampla.
    public static string? SugerirCodigoMaisAmplo(string texto)
    {
        var codigo = Codigo(texto.Trim());
        if (codigo.Length is not (5 or 7) || Anexo.Value.Any(a => a.Digitos.StartsWith(codigo, StringComparison.Ordinal)))
            return null;
        return Anexo.Value.Where(a => codigo.StartsWith(a.Digitos, StringComparison.Ordinal))
            .MaxBy(a => a.Digitos.Length)?.Cnae;
    }

    public static IReadOnlyList<AtividadePdm> Consultar(string texto, string? grupo = null)
    {
        var termos = texto.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var itens = Anexo.Value.AsEnumerable();
        if (grupo is not null) itens = itens.Where(a => a.Grupo == grupo);
        foreach (var termo in termos)
        {
            var digitos = Codigo(termo);
            if (digitos.Length > 0)
                itens = itens.Where(a => a.Digitos.StartsWith(digitos, StringComparison.Ordinal));
            else if (termo == "*" || Grupos.Any(g => g.Sigla.Equals(termo, StringComparison.OrdinalIgnoreCase)))
                itens = itens.Where(a => a.Grupo.Equals(termo, StringComparison.OrdinalIgnoreCase));
            else
                itens = itens.Where(a => Pesquisa.Corresponde(a.Atividade, Condicao.Contem, termo));
        }
        return itens.ToArray();
    }
}
