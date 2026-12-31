using System.Globalization;
using System.Text.RegularExpressions;
using Pmvni.Correio;

namespace Pmvni.App;

internal sealed partial class PaginaProjetosImap
{
    static readonly CultureInfo Portugues = CultureInfo.GetCultureInfo("pt-BR");

    // Duas vias podem ter o mesmo nome. A identidade da família é a primeira assinatura,
    // e a da mensagem concreta é o UID dentro da validade da pasta.
    sealed record Via(ProjetoImap Item, int Documento, string? Cabecalho = null, bool Duplicada = false)
    {
        public string Tipo => Item.Despacho
            ? (Item.Assinaturas > 0 ? "Assinado" : "Sem assinatura")
            : "Aprovado";
        public string Info => (Duplicada ? $"Confira cópias · UID {Item.Uid} · " : "") + (Item.Despacho ? "" : $"PDF {Documento} · ") +
            $"{ListasPastas.TextoDoTamanho(Item.Tamanho)} · {Item.Data.LocalDateTime:dd/MM/yyyy HH:mm}";
        public override string ToString() => (Item.Despacho ? Etapa(Item) + " · " : "") + $"{Tipo} · {Item.Nome} · {Info}";
    }

    sealed record Grupo(string Chave, string Processo, long Ordem, int Ano, string Requerente, Via[] Vias, Via[] Despachos, string Busca)
    {
        public override string ToString() => $"{Processo} · {Requerente}";
    }

    static string Etapa(ProjetoImap item) => string.IsNullOrWhiteSpace(item.Etapa) ? "Sem etapa" : item.Etapa.Trim();

    static int OrdemEtapa(string etapa) => int.TryParse(Regex.Match(etapa, "[0-9]+").Value, out int n) ? n : -1;

    static Grupo[] Agrupar(IReadOnlyList<ProjetoImap> itens)
    {
        // Manter as vias do mesmo projeto juntas mesmo se o nome de uma delas mudou.
        // Cada despacho é um arquivo independente, inclusive quando a etapa inclui vários PDFs.
        var duplicadas = itens.GroupBy(p => (p.Id, p.Assinaturas)).Where(g => g.Count() > 1).SelectMany(g => g).ToHashSet();
        var documentos = itens.GroupBy(p => p.Despacho || string.IsNullOrEmpty(p.PrimeiroHash) || p.Identificar().Chave is not { } chave
            ? $"msg:{p.Pasta}:{p.Validade}:{p.Uid}:{p.Id}" : $"pdf:{chave}:{p.PrimeiroHash}", StringComparer.OrdinalIgnoreCase)
            .Select(familia =>
            {
                var vias = familia.OrderByDescending(p => p.Assinaturas).ThenByDescending(p => p.Data)
                    .ThenByDescending(p => p.Uid).ToArray();
                var fonte = vias.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.Processo)) ?? vias[0];
                var dados = fonte.Identificar();
                var chave = dados.Chave ?? familia.Key;
                return (Chave: chave, Dados: dados, Vias: vias);
            });
        return documentos.GroupBy(d => d.Chave, StringComparer.OrdinalIgnoreCase).Select(processo =>
        {
            var arquivos = processo.OrderByDescending(d => d.Vias[0].Data).ThenByDescending(d => d.Vias[0].Uid).ToArray();
            var principal = arquivos[0].Dados;
            var vias = arquivos.Where(a => !a.Vias[0].Despacho)
                .SelectMany((arquivo, n) => arquivo.Vias.Select(v => new Via(v, n + 1, Duplicada: duplicadas.Contains(v)))).ToArray();
            var todos = arquivos.SelectMany(a => a.Vias).ToArray();
            var despachos = todos.Where(v => v.Despacho).GroupBy(Etapa, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => OrdemEtapa(g.Key)).ThenByDescending(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .SelectMany(g => g.Select((v, n) => new Via(v, 0, n == 0 ? g.Key : null, duplicadas.Contains(v)))).ToArray();
            var busca = principal.Numero + " " + string.Join(" ", todos.Select(v => $"{v.Processo} {v.Etapa} {v.Nome}"));
            return new Grupo(processo.Key, principal.Numero, principal.Ordem, principal.Ano, principal.Nome, vias, despachos, busca);
        }).ToArray();
    }

    Grupo[] Filtrar()
    {
        var palavras = pesquisa.Text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var itens = grupos.Where(p => (ano is null || p.Ano == ano) && palavras.All(palavra =>
            Portugues.CompareInfo.IndexOf(p.Busca, palavra, CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreCase) >= 0));
        var ordenados = porNome
            ? itens.OrderBy(p => p.Requerente, StringComparer.Create(Portugues, true)).ThenBy(p => p.Processo)
            : itens.OrderBy(p => p.Ano).ThenBy(p => p.Ordem).ThenBy(p => p.Processo, StringComparer.OrdinalIgnoreCase);
        return (crescente ? ordenados : ordenados.Reverse()).ToArray();
    }
}
