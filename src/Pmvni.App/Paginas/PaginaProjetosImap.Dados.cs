using System.Globalization;
using System.Text.RegularExpressions;
using Pmvni.Correio;

namespace Pmvni.App;

internal sealed partial class PaginaProjetosImap
{
    static readonly CultureInfo Portugues = CultureInfo.GetCultureInfo("pt-BR");

    // Duas vias podem ter o mesmo nome. A identidade da família é a primeira assinatura,
    // e a da mensagem concreta é o UID dentro da validade da pasta.
    sealed record Via(ProjetoImap Item, int Documento)
    {
        public string Tipo => Item.Assinaturas == 2 ? "Coassinada" : "Primeira via";
        public string Info => $"PDF {Documento} · {(Item.Assinaturas == 2 ? "2 assinaturas" : "1 assinatura")} · " +
            $"{ListasPastas.TextoDoTamanho(Item.Tamanho)} · {Item.Data.LocalDateTime:dd/MM/yyyy HH:mm}";
        public override string ToString() => $"{Tipo} · {Item.Nome} · {Info}";
    }

    sealed record Grupo(string Chave, string Processo, long Ordem, int Ano, string Requerente, Via[] Vias, string Busca)
    {
        public override string ToString() => $"{Processo} · {Requerente}";
    }

    // NomePdfAprovado reserva dois separadores. Um hífen no nome do requerente é parte do nome.
    static (string Numero, string Nome, int Ano, long Ordem) Identificar(ProjetoImap item)
    {
        var partes = Path.GetFileNameWithoutExtension(item.Nome).Split(" - ", 3, StringSplitOptions.TrimEntries);
        string numero = "Sem número";
        string nome = partes.Length == 3 ? partes[2] : partes[^1];
        long ordem = -1;
        int ano = item.Data.LocalDateTime.Year;
        if (partes.Length == 3)
        {
            if (DateOnly.TryParseExact(partes[1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var data))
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
        return (numero, string.IsNullOrWhiteSpace(nome) ? "Requerente não informado" : nome, ano, ordem);
    }

    static Grupo[] Agrupar(IReadOnlyList<ProjetoImap> itens)
    {
        // Uma prancha sem número não deve ser misturada às demais sem número.
        var documentos = itens.GroupBy(p => p.PrimeiroHash, StringComparer.Ordinal)
            .Select(familia =>
            {
                var vias = familia.OrderByDescending(p => p.Assinaturas).ThenByDescending(p => p.Data)
                    .ThenByDescending(p => p.Uid).ToArray();
                var dados = Identificar(vias[0]);
                var chave = dados.Numero == "Sem número" ? "pdf:" + familia.Key : $"{dados.Ano}:{dados.Numero}";
                return (Chave: chave, Dados: dados, Vias: vias);
            });
        return documentos.GroupBy(d => d.Chave, StringComparer.OrdinalIgnoreCase).Select(processo =>
        {
            var arquivos = processo.OrderByDescending(d => d.Vias[0].Data).ThenByDescending(d => d.Vias[0].Uid).ToArray();
            var principal = arquivos[0].Dados;
            var vias = arquivos.SelectMany((arquivo, n) => arquivo.Vias.Select(v => new Via(v, n + 1))).ToArray();
            var busca = principal.Numero + " " + string.Join(" ", vias.Select(v => v.Item.Nome));
            return new Grupo(processo.Key, principal.Numero, principal.Ordem, principal.Ano, principal.Nome, vias, busca);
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
