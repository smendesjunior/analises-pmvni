using System.Globalization;
using System.Text.RegularExpressions;
using Pmvni.Correio;

namespace Pmvni.App;

internal sealed partial class PaginaProjetosImap
{
    static readonly CultureInfo Portugues = CultureInfo.GetCultureInfo("pt-BR");

    // Duas vias podem ter o mesmo nome. A identidade da família é a primeira assinatura,
    // e a da mensagem concreta é o UID dentro da validade da pasta.
    sealed record Via(ProjetoImap Item, int Documento, string? Cabecalho = null)
    {
        public string Tipo => Item.Despacho
            ? (Item.Assinaturas > 0 ? "Assinado" : "Sem assinatura")
            : (Item.Assinaturas == 2 ? "Coassinada" : "Primeira via");
        public string Info => (Item.Despacho ? "" : $"PDF {Documento} · {(Item.Assinaturas == 2 ? "2 assinaturas" : "1 assinatura")} · ") +
            $"{ListasPastas.TextoDoTamanho(Item.Tamanho)} · {Item.Data.LocalDateTime:dd/MM/yyyy HH:mm}";
        public override string ToString() => (Item.Despacho ? Etapa(Item) + " · " : "") + $"{Tipo} · {Item.Nome} · {Info}";
    }

    sealed record Grupo(string Chave, string Processo, long Ordem, int Ano, string Requerente, Via[] Vias, Via[] Despachos, string Busca)
    {
        public override string ToString() => $"{Processo} · {Requerente}";
    }

    // As pastas identificam o processo. Nas vias antigas, NomePdfAprovado reserva dois separadores.
    static (string Numero, string Nome, int Ano, long Ordem) Identificar(ProjetoImap item)
    {
        bool temPasta = !string.IsNullOrWhiteSpace(item.Processo);
        var partes = temPasta ? item.Processo.Split(" - ", 2, StringSplitOptions.TrimEntries) :
            Path.GetFileNameWithoutExtension(item.Nome).Split(" - ", 3, StringSplitOptions.TrimEntries);
        string numero = "Sem número";
        string nome = partes[^1];
        long ordem = -1;
        int ano = item.Data.LocalDateTime.Year;
        if (temPasta || partes.Length == 3)
        {
            if (!temPasta && DateOnly.TryParseExact(partes[1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var data))
                ano = data.Year;
            if (!string.IsNullOrWhiteSpace(partes[0]) && !partes[0].Equals("Processo não informado", StringComparison.OrdinalIgnoreCase))
            {
                numero = partes[0];
                var m = Regex.Match(numero, @"^(.+)[-_/]((?:19|20)[0-9]{2})$");
                if (m.Success)
                {
                    ano = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    numero = $"{m.Groups[1].Value}/{ano}";
                }
                if (long.TryParse(Regex.Match(numero, "^[0-9]+").Value, out long n)) ordem = n;
            }
        }
        if (item.AnoProcesso > 0) ano = item.AnoProcesso;
        if (temPasta && partes.Length == 1) nome = "";
        return (numero, string.IsNullOrWhiteSpace(nome) ? "Requerente não informado" : nome, ano, ordem);
    }

    static string Etapa(ProjetoImap item) => string.IsNullOrWhiteSpace(item.Etapa) ? "Sem etapa" : item.Etapa.Trim();

    static int OrdemEtapa(string etapa) => int.TryParse(Regex.Match(etapa, "[0-9]+").Value, out int n) ? n : -1;

    static Grupo[] Agrupar(IReadOnlyList<ProjetoImap> itens)
    {
        // Manter as vias do mesmo projeto juntas mesmo se o nome de uma delas mudou.
        // Cada despacho é um arquivo independente, inclusive quando a etapa inclui vários PDFs.
        var documentos = itens.GroupBy(p => p.Despacho || string.IsNullOrEmpty(p.PrimeiroHash)
            ? $"msg:{p.Pasta}:{p.Validade}:{p.Uid}:{p.Id}" : "pdf:" + p.PrimeiroHash, StringComparer.Ordinal)
            .Select(familia =>
            {
                var vias = familia.OrderByDescending(p => p.Assinaturas).ThenByDescending(p => p.Data)
                    .ThenByDescending(p => p.Uid).ToArray();
                var fonte = vias.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.Processo)) ?? vias[0];
                var dados = Identificar(fonte);
                var chave = dados.Numero != "Sem número" ? $"{dados.Ano}:{dados.Numero}" :
                    string.IsNullOrWhiteSpace(fonte.Processo) ? familia.Key : $"{dados.Ano}:{fonte.Processo}";
                return (Chave: chave, Dados: dados, Vias: vias);
            });
        return documentos.GroupBy(d => d.Chave, StringComparer.OrdinalIgnoreCase).Select(processo =>
        {
            var arquivos = processo.OrderByDescending(d => d.Vias[0].Data).ThenByDescending(d => d.Vias[0].Uid).ToArray();
            var principal = arquivos[0].Dados;
            var vias = arquivos.Where(a => !a.Vias[0].Despacho)
                .SelectMany((arquivo, n) => arquivo.Vias.Select(v => new Via(v, n + 1))).ToArray();
            var todos = arquivos.SelectMany(a => a.Vias).ToArray();
            var despachos = todos.Where(v => v.Despacho).GroupBy(Etapa, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => OrdemEtapa(g.Key)).ThenByDescending(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .SelectMany(g => g.Select((v, n) => new Via(v, 0, n == 0 ? g.Key : null))).ToArray();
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
