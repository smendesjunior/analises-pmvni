using System.Globalization;
using System.Text.Json.Nodes;
using Pmvni.Composicao.Kit;

namespace Pmvni.Revisao;

/// <summary>A conferência final da revisão (a que o editor faz antes de exportar; a do kit sobre o dados.json efetivo é outra):
/// <see cref="Erros"/> bloqueiam (desde a Tarefa 16, também as referências a item ou figura excluídos e as situações contraditórias
/// entre linha de tabela e item, ver <see cref="ReferenciasCruzadas"/>); <see cref="Avisos"/> só avisam. <see cref="CitacoesAExcluidos"/>
/// continua descrevendo as citações a excluídos no formato antigo, mas elas agora também bloqueiam pelos <see cref="Erros"/>. Só os itens
/// incluídos contam e a numeração nas mensagens é a de agora (a que o relatório imprime).</summary>
public static class ConferenciaRevisao
{
    /// <summary>Os erros que bloqueiam a exportação: item novo por preencher, referências quebradas e situações contraditórias.</summary>
    public static IReadOnlyList<string> Erros(Projeto p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var erros = new List<string>();
        if ((p.Documento.ContainsKey("conclusao") || p.TextosDoModelo.ContainsKey("conclusao") ||
            p.TextosDoModelo.ContainsKey(Pmvni.Composicao.CamposDoModelo.GrupoConclusao))
            && string.IsNullOrWhiteSpace(TextosRevisados.Conclusao(p)))
            erros.Add("Campo obrigatório ausente: conclusao");
        foreach (var it in p.Incluidos)
        {
            // Item criado na revisão e ainda com os textos de nascença: não sai no PDF por engano.
            if (ItemNovo.PorPreencher(it) is { Count: > 0 } vazios)
                erros.Add(Rotulo(p, it) + " (item novo): falta preencher " + string.Join(", ", vazios.Select(c => Comparacao.NomeDoCampo(c).ToLowerInvariant())));
        }
        // Mudar a situação não exige justificativa (decisão de 28/11/2026): a mudança fica só no histórico.
        // Tarefa 16: referências quebradas e situações contraditórias depois da edição.
        erros.AddRange(ReferenciasCruzadas.Quebradas(p));
        erros.AddRange(ReferenciasCruzadas.Contraditorias(p));
        return erros;
    }

    /// <summary>Trechos "item NN"/"itens NN" que ficaram literais nos textos (não viraram citação) e podem ter perdido o sentido porque a
    /// numeração dos itens mudou. Sem mudança de numeração (nenhuma exclusão), não há aviso.</summary>
    public static IReadOnlyList<string> Avisos(Projeto p)
    {
        ArgumentNullException.ThrowIfNull(p);
        // Tarefa 16: "Figura N" literal do kit que agora aponta para outro número (independe da numeração dos itens).
        var avisos = new List<string>(ReferenciasCruzadas.FigurasRenumeradas(p));
        if (!NumeracaoMudou(p)) return avisos;

        foreach (var it in p.Incluidos)
            foreach (var (campo, texto) in TextosVisiveisDoItem(p, it))
                foreach (var trecho in Citacoes.LiteraisSuspeitos(texto))
                    avisos.Add(Rotulo(p, it) + " cita \"" + trecho + "\" (campo " + campo + ") e a numeração dos itens mudou: confira se ainda vale");

        if (TextosRevisados.Conclusao(p) is { } conclusao)
            foreach (var trecho in Citacoes.LiteraisSuspeitos(conclusao))
                avisos.Add("A conclusão cita \"" + trecho + "\" e a numeração dos itens mudou: confira se ainda vale");
        return avisos;
    }

    /// <summary>Citações (já ligadas a um item) que apontam para um item excluído: <c>"ITEM 01 cita o item excluído que era o item 03 (campo verificacao)"</c>;
    /// na conclusão, <c>"A conclusão cita o item excluído que era o item 03"</c>. O relatório imprime o número original do excluído.</summary>
    public static IReadOnlyList<string> CitacoesAExcluidos(Projeto p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var avisos = new List<string>();

        string? Excluido(string id)
        {
            var alvo = p.Item(id);
            return alvo is { Incluido: false } ? alvo.NumeroOriginal.ToString("D2", CultureInfo.InvariantCulture) : null;
        }

        foreach (var it in p.Incluidos)
            foreach (var (campo, texto) in TextosVisiveisDoItem(p, it))
                foreach (var alvo in Citacoes.Alvos(texto))
                    if (Excluido(alvo) is { } n)
                        avisos.Add(Rotulo(p, it) + " cita o item excluído que era o item " + n + " (campo " + campo + ")");

        if (TextosRevisados.Conclusao(p) is { } conclusao)
            foreach (var alvo in Citacoes.Alvos(conclusao))
                if (Excluido(alvo) is { } n)
                    avisos.Add("A conclusão cita o item excluído que era o item " + n);
        return avisos;
    }

    private static bool NumeracaoMudou(Projeto p)
    {
        var numero = 0;
        foreach (var item in p.Incluidos)
            if (++numero != item.NumeroOriginal) return true;
        return false;
    }

    /// <summary>A conferência só considera referências que aparecem no relatório. Os textos ocultos continuam guardados.</summary>
    internal static IEnumerable<(string Campo, string Texto)> TextosVisiveisDoItem(Projeto p, ItemRevisao it) =>
        TextosDoItem(it).Where(t => TextosRevisados.CampoVisivel(p, it.Id, t.Campo));

    /// <summary>Os textos guardados (com tokens de citação) dos campos de texto do item, na ordem dos campos editáveis.</summary>
    internal static IEnumerable<(string Campo, string Texto)> TextosDoItem(ItemRevisao it)
    {
        foreach (var nome in Campos.Editaveis)
        {
            if (!it.Campos.TryGetValue(nome, out var c)) continue;
            var texto = c.Revisado ?? (c.Original is JsonValue v && v.TryGetValue<string>(out var s) ? s : null);
            if (texto is not null) yield return (nome, texto);
        }
    }

    internal static string Rotulo(Projeto p, ItemRevisao it) =>
        "ITEM " + (p.NumeroAtual(it.Id) ?? it.NumeroOriginal).ToString("D2", CultureInfo.InvariantCulture);

    internal static string? SituacaoOriginal(ItemRevisao it) =>
        it.Situacao.Original is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    internal static string TextoSituacao(string? codigo) =>
        codigo is not null && Situacoes.Sit.TryGetValue(codigo, out var t) ? t.Texto : codigo ?? "(sem situação)";
}
