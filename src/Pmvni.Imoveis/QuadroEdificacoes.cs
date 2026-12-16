using System.Globalization;

namespace Pmvni.Imoveis;

/// <summary>Uma linha do quadro das edificações existentes: a inscrição (com os blocos dela somados), o cadastro dessa inscrição, a área
/// da unidade, a área construída (só a do BCI da inscrição consultada) e a projeção no lote.</summary>
public sealed record LinhaEdificacao(int Numero, string Inscricao, string Cadastro, string AreaUnidade, string Projecao, bool Consultada, int Blocos = 1, string AreaConstruida = "—");

/// <summary>2026-12-07 (usuário): o quadro das edificações existentes, comum ao relatório cadastral e à localização do relatório de análise.
/// Uma linha por inscrição desenhada no lote (blocos da mesma inscrição somam a projeção numa linha só), com o cadastro dela (utilização,
/// ocupação, endereço e situação; sem nomes), a área da unidade e a área construída, e a linha de total com o somatório das colunas.</summary>
public sealed record QuadroEdificacoes(IReadOnlyList<LinhaEdificacao> Linhas, string Total, string TotalAreaUnidades, string TotalProjecao, string TotalAreaConstruida = "—")
{
    static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");
    static string M2(double v) => v.ToString("N2", Br) + " m²";

    /// <param name="blocos">A inscrição de cada bloco (null = sem inscrição no desenho) e a projeção dele no lote, em m² (a conta de
    /// <see cref="AnaliseImovel.ProjecoesNoLote"/>).</param>
    /// <param name="consultada">A inscrição do imóvel do relatório, para marcar a linha dela.</param>
    /// <param name="areaUnidadeConsultada">A área da unidade consolidada da inscrição consultada (BCI por cima do QGIS), em m²; null = a do cadastro QGIS.</param>
    /// <param name="areaConstruidaConsultada">A área construída do BCI da inscrição consultada, em m² (null = sem BCI).</param>
    public static QuadroEdificacoes? Montar(BaseQgis b, IEnumerable<(string? Inscricao, double Projecao)> blocos, string? consultada,
        double? areaUnidadeConsultada = null, double? areaConstruidaConsultada = null)
    {
        var lista = blocos.Where(x => x.Projecao > 0).ToList();
        if (lista.Count == 0) return null;
        var chaveConsultada = Inscricoes.Normalizar(consultada);
        // Blocos sem inscrição não se somam entre si (cada um é uma linha); os da mesma inscrição viram uma linha.
        var grupos = lista.Select((x, i) => (x.Inscricao, x.Projecao, Chave: Inscricoes.Normalizar(x.Inscricao) ?? $"￿{i}"))
            .GroupBy(x => x.Chave, StringComparer.Ordinal)
            .Select(g => (Inscricao: g.First().Inscricao, Chave: g.Key, Projecao: g.Sum(x => x.Projecao), Blocos: g.Count()))
            .OrderBy(g => g.Chave.StartsWith('￿') ? 1 : 0).ThenBy(g => g.Chave, StringComparer.Ordinal).ToList();
        var linhas = new List<LinhaEdificacao>();
        double somaUnidades = 0;
        string totalConstruida = "—"; // O BCI fornece a área construída só da inscrição consultada.
        var comArea = 0;
        foreach (var (inscricao, chave, projecao, n) in grupos)
        {
            var esta = chaveConsultada is not null && chave == chaveConsultada;
            var cad = chave.StartsWith('￿') ? null : b.Cadastro.RegistroUnico(chave);
            var cadastro = cad switch
            {
                null when string.IsNullOrWhiteSpace(inscricao) => "Bloco sem inscrição no desenho",
                null when chave.StartsWith('￿') => "Inscrição do desenho fora do padrão. Conferir o cadastro.",
                null when b.Cadastro.PorInscricao(chave).Count == 0 => "Inscrição sem registro vigente no cadastro",
                null => "Sem registro ativo único. Conferir a situação cadastral e as duplicidades.",
                _ => string.Join(" • ", new[] { cad.Campo("ultilizacao_do_imovel"), cad.Campo("ocupacao"), cad.Endereco }
                    .Where(p => !string.IsNullOrWhiteSpace(p))),
            };
            var consolidada = esta && areaUnidadeConsultada is >= 0;
            var area = consolidada ? areaUnidadeConsultada : AnaliseImovel.Numero(cad?.Campo("area_unidade_m2") ?? cad?.Campo("area_da_unidade"));
            var temArea = consolidada || area is > 0;
            if (temArea) { somaUnidades += area!.Value; comArea++; }
            var construida = esta ? areaConstruidaConsultada : null;
            if (construida is >= 0) totalConstruida = M2(construida.Value);
            linhas.Add(new(linhas.Count + 1, inscricao is { Length: > 0 } ? inscricao : "—", cadastro, temArea ? M2(area!.Value) : "—",
                M2(projecao), esta, n, esta ? totalConstruida : "—"));
        }
        // O lote pode conter blocos de outras inscrições sem desenho da unidade consultada.
        // A linha cadastral entra nos totais, sem atribuir a ela a projeção de outro bloco.
        if (chaveConsultada is not null && !linhas.Any(l => l.Consultada) && (areaUnidadeConsultada is >= 0 || areaConstruidaConsultada is >= 0))
        {
            if (areaUnidadeConsultada is >= 0) { somaUnidades += areaUnidadeConsultada.Value; comArea++; }
            if (areaConstruidaConsultada is >= 0) totalConstruida = M2(areaConstruidaConsultada.Value);
            linhas.Add(new(linhas.Count + 1, consultada!, "Sem bloco com esta inscrição no lote",
                areaUnidadeConsultada is >= 0 ? M2(areaUnidadeConsultada.Value) : "—", "—", true, 0, totalConstruida));
        }
        var total = $"Total ({lista.Count} {(lista.Count == 1 ? "bloco" : "blocos")}; {linhas.Count} {(linhas.Count == 1 ? "inscrição" : "inscrições")}" +
            (comArea > 0 ? $"; {comArea} {(comArea == 1 ? "unidade" : "unidades")} com área no cadastro" : "") + ")";
        return new(linhas, total, comArea > 0 ? M2(somaUnidades) : "—", M2(lista.Sum(x => x.Projecao)), totalConstruida);
    }
}
