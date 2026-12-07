using System.Globalization;

namespace Pmvni.Imoveis;

/// <summary>Uma linha do quadro das edificações existentes: o bloco desenhado no lote, a inscrição dele e o cadastro dessa inscrição.</summary>
public sealed record LinhaEdificacao(int Numero, string Inscricao, string Cadastro, string AreaUnidade, string Projecao, bool Consultada);

/// <summary>2026-12-07 (usuário): o quadro das edificações existentes, comum ao relatório cadastral e à localização do relatório de análise.
/// Cada bloco da camada de edificações no lote, com a inscrição do bloco, o cadastro dela (utilização, ocupação, endereço e situação; sem
/// nomes) e a área da unidade, e a linha de total com o somatório das duas colunas: a área das unidades conta cada inscrição uma vez só
/// (dois blocos da mesma unidade não dobram a área), a projeção soma todos os blocos.</summary>
public sealed record QuadroEdificacoes(IReadOnlyList<LinhaEdificacao> Linhas, string Total, string TotalAreaUnidades, string TotalProjecao)
{
    static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");
    static string M2(double v) => v.ToString("N2", Br) + " m²";

    /// <param name="blocos">A inscrição de cada bloco (null = sem inscrição no desenho) e a projeção dele no lote, em m².</param>
    /// <param name="consultada">A inscrição do imóvel do relatório, para marcar o bloco dela.</param>
    public static QuadroEdificacoes? Montar(BaseQgis b, IEnumerable<(string? Inscricao, double Projecao)> blocos, string? consultada)
    {
        var lista = blocos.Where(x => x.Projecao > 0).OrderBy(x => x.Inscricao ?? "￿", StringComparer.Ordinal).ThenByDescending(x => x.Projecao).ToList();
        if (lista.Count == 0) return null;
        var chaveConsultada = Inscricoes.Normalizar(consultada);
        var unidades = new Dictionary<string, double>(StringComparer.Ordinal);
        var linhas = new List<LinhaEdificacao>();
        foreach (var (inscricao, projecao) in lista)
        {
            var cad = inscricao is { Length: > 0 } ? b.Cadastro.PorInscricao(inscricao).FirstOrDefault() : null;
            var cadastro = cad is null
                ? inscricao is { Length: > 0 } ? "Inscrição sem registro vigente no cadastro" : "Bloco sem inscrição no desenho"
                : string.Join(" • ", new[] { cad.Campo("ultilizacao_do_imovel"), cad.Campo("ocupacao"), cad.Endereco,
                    cad.Situacao is { Length: > 0 } st && st != "Ativo" ? st : null }.Where(p => !string.IsNullOrWhiteSpace(p)));
            var area = AnaliseImovel.Numero(cad?.Campo("area_unidade_m2") ?? cad?.Campo("area_da_unidade"));
            var chave = Inscricoes.Normalizar(inscricao);
            if (area is > 0 && chave is not null) unidades[chave] = area.Value;
            linhas.Add(new(linhas.Count + 1, inscricao is { Length: > 0 } ? inscricao : "—", cadastro, area is > 0 ? M2(area.Value) : "—",
                M2(projecao), chaveConsultada is not null && chave == chaveConsultada));
        }
        var total = $"Total ({lista.Count} {(lista.Count == 1 ? "bloco" : "blocos")}" +
            (unidades.Count > 0 ? $"; {unidades.Count} {(unidades.Count == 1 ? "unidade" : "unidades")} com área no cadastro" : "") + ")";
        return new(linhas, total, unidades.Count > 0 ? M2(unidades.Values.Sum()) : "—", M2(lista.Sum(x => x.Projecao)));
    }
}
