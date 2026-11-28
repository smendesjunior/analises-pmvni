using System.Security.Cryptography;
using System.Text.Json;
using Pmvni.Composicao.Kit;

namespace Pmvni.App;

internal sealed record AchadoExecucao(string Id, long Sequencia, string Titulo, string Situacao, bool Verificado);

/// <summary>O progresso de uma etapa: itens avaliados (eventos antigos da IA) ou, com <paramref name="Secoes"/>, as seções do manifesto com resultado.</summary>
internal sealed record ProgressoEtapa(string Etapa, long Sequencia, int Avaliados, int Total, bool Secoes = false);

/// <summary>A previsão do Monitor. <paramref name="PeloEditor"/>: calculada pelo Editor (Tarefa 13: mediana do histórico, <see cref="Pmvni.Agentes.PrevisaoTermino"/>);
/// senão, a estimativa que a IA gravava em <c>estimativa.json</c> numa análise antiga. <paramref name="SemDados"/>: o kit ainda não registrou nada desta análise.
/// <paramref name="Aproximada"/>: a previsão saiu do histórico curto ou de outros provedores. <paramref name="Inicial"/>: algum percentual ou a previsão
/// usou uma duração inicial.</summary>
internal sealed record EstimativaAnalise(string? Etapa, double? PercentualEtapa, double? PercentualGeral, DateTimeOffset? Termino, bool PeloEditor = false,
    bool SemDados = false, bool Aproximada = false, bool Inicial = false, bool PercentualEstimado = false);
internal sealed record PainelAchados(List<AchadoExecucao> Itens, Dictionary<string, ProgressoEtapa> Etapas, EstimativaAnalise? Estimativa);
