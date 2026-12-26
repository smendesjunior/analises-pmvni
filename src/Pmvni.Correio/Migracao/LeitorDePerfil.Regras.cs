using System.Text.Json;
using System.Text.RegularExpressions;
using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Migracao;

internal sealed partial class LeitorDePerfil
{
    [GeneratedRegex("""(?i)\G\s*AND\s*\((from|to|subject),contains,([^()]+)\)\s*""",
        RegexOptions.CultureInvariant, 200)]
    private static partial Regex Condicao();

    static bool InterpretarCondicao(string linha, out Dictionary<string, string> campos)
    {
        campos = new(StringComparer.OrdinalIgnoreCase);
        var posicao = 0;
        foreach (Match m in Condicao().Matches(linha))
        {
            var valor = m.Groups[2].Value.Trim().Trim('"');
            if (m.Index != posicao || valor.Length == 0 || !campos.TryAdd(m.Groups[1].Value, valor)) return false;
            posicao += m.Length;
        }
        return posicao == linha.Length && campos.Count > 0;
    }

    static string DescreverAcao(string acao, string valor) => acao.ToLowerInvariant() switch
    {
        "move to folder" => "Mover para " + OrigemPasta(valor),
        "copy to folder" => "Copiar para " + OrigemPasta(valor),
        "forward" when Intercambio.Email(valor) is { } email => "Encaminhar para " + TextoRelatorio(email),
        "forward" => "Encaminhar",
        "addtag" when CorreioMailKit.ChaveValida(valor, false) => "Aplicar etiqueta " + TextoRelatorio(valor),
        "mark read" => "Marcar como lida",
        "mark unread" => "Marcar como não lida",
        "mark flagged" => "Adicionar estrela",
        "delete" => "Excluir",
        "reply" => "Responder com um modelo",
        "stop execution" => "Interromper a execução",
        _ => "Outra ação preservada na cópia"
    };

    async Task LerRegrasAsync(Conta conta, string s, HashSet<string> problemas,
        List<FiltroAnterior> pendentes, CancellationToken ct)
    {
        var pasta = Relativo(Valor(s + "directory-rel", Valor(s + "directory")));
        if (pasta == null) return;
        var arquivo = new FileInfo(MigradorCorreio.Resolver(pasta, "msgFilterRules.dat"));
        if (!arquivo.Exists) return;
        if (arquivo.Length > 4 * 1024 * 1024)
        {
            problemas.Add("O arquivo de filtros é grande. Revise as regras na cópia preservada.");
            return;
        }
        var linhas = new List<(string Campo, string Valor)>();
        var nomes = new HashSet<string>(Igual);
        var repeticoes = new Dictionary<string, int>(Igual);
        using var leitor = arquivo.OpenText();
        while (await leitor.ReadLineAsync(ct).ConfigureAwait(false) is { } linha)
        {
            var igual = linha.IndexOf('=');
            if (igual < 1)
            {
                if (!string.IsNullOrWhiteSpace(linha)) linhas.Add(("invalido", ""));
                continue;
            }
            var campo = linha[..igual].Trim();
            if (campo == "name")
            {
                Concluir();
                linhas.Clear();
            }
            try { linhas.Add((campo, JsonSerializer.Deserialize<string>(linha[(igual + 1)..]) ?? "")); }
            catch (JsonException) { linhas.Add(("invalido", "")); }
        }
        Concluir();

        void Concluir()
        {
            if (linhas.All(p => p.Campo is not ("name" or "condition" or "action"))) return;
            var nome = linhas.FirstOrDefault(p => p.Campo == "name").Valor;
            var condicao = linhas.FirstOrDefault(p => p.Campo == "condition").Valor ?? "";
            var ativa = Igual.Equals(linhas.FirstOrDefault(p => p.Campo == "enabled").Valor, "yes");
            var acoes = new List<string>();
            string? destino = null, etiqueta = null;
            var lida = false;
            bool suportada = !string.IsNullOrWhiteSpace(nome) && nome.Length <= 256 && !nome.Any(char.IsControl) &&
                linhas.Count(p => p.Campo == "condition") == 1 && condicao.Length <= 4096 && !condicao.Any(char.IsControl) &&
                !linhas.Any(p => p.Campo == "invalido");
            for (var i = 0; i < linhas.Count; i++)
            {
                if (linhas[i].Campo == "actionValue" && (i == 0 || linhas[i - 1].Campo != "action")) suportada = false;
                if (linhas[i].Campo != "action") continue;
                var valor = i + 1 < linhas.Count && linhas[i + 1].Campo == "actionValue" ? linhas[i + 1].Valor : "";
                if (acoes.Count < 32) acoes.Add(DescreverAcao(linhas[i].Valor, valor));
                else if (acoes.Count == 32) acoes.Add("Outras ações na cópia");
                switch (linhas[i].Valor.ToLowerInvariant())
                {
                    case "move to folder" when destino == null:
                        destino = PastaImap(valor, conta.Imap, Valor(s + "namespace.personal"));
                        suportada &= destino is not null;
                        break;
                    case "addtag" when etiqueta == null && CorreioMailKit.ChaveValida(valor, false): etiqueta = valor; break;
                    case "mark read" when valor.Length == 0: lida = true; break;
                    default: suportada = false; break;
                }
            }
            if (!suportada || destino == null && etiqueta == null && !lida || !InterpretarCondicao(condicao, out var campos))
            {
                problemas.Add("Há filtros avançados preservados em msgFilterRules.dat. Revise as condições e ações manualmente.");
                string descricao = condicao.Length == 0 ? "Condição não identificada" :
                    condicao == "ALL" ? "Todas as mensagens" :
                    condicao.Contains("://", StringComparison.Ordinal) ? "Condição com endereço privado na cópia" :
                    TextoRelatorio(condicao, 512);
                pendentes.Add(new(string.IsNullOrWhiteSpace(nome) ? "Filtro sem nome" : TextoRelatorio(nome),
                    descricao, [.. acoes], suportada ? "Condição sem equivalente seguro. Revise o filtro na cópia." :
                    "Formato, ação ou destino sem equivalente seguro. Revise o filtro na cópia.", ativa));
                return;
            }
            if (!nomes.Add(nome!))
            {
                problemas.Add("Filtros de mesmo nome foram numerados para preservar a ordem.");
                var baseNome = nome!;
                int n = repeticoes.GetValueOrDefault(baseNome, 1);
                do nome = $"{baseNome} ({++n})"; while (!nomes.Add(nome));
                repeticoes[baseNome] = n;
            }
            // A condição só entra se todas as suas partes e ações forem suportadas. Nunca disparar na migração.
            regras.Add(new(conta.Id, nome!, campos.GetValueOrDefault("from") ?? "", campos.GetValueOrDefault("to") ?? "",
                campos.GetValueOrDefault("subject") ?? "", destino, etiqueta, lida, Ativa: false));
            problemas.Add("Regras locais importadas em pausa. Revise antes de ativar.");
        }
    }
}
