using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    // O kit lê uma lista de páginas com o nome relativo do manifesto e caixas
    // a 60 dpi. A leitura e a distinção entre quadro e vista são as da IA do G1.
    internal static JsonArray PecasDoInventario(JsonObject entrada, JsonObject inventario)
    {
        static InvalidDataException Invalido(string motivo) =>
            new($"O inventário de peças não pôde ser vinculado à leitura do perfil. {motivo}");
        static int N(JsonNode? valor) => InventarioVisual.Inteiro(valor);
        static string? Texto(JsonNode? valor) => InventarioVisual.Texto(valor);

        if (entrada["pecas"] is not JsonArray { Count: > 0 } pecas ||
            inventario["paginas"] is not JsonArray { Count: > 0 } paginas ||
            Texto(inventario["origem"]) != InventarioVisual.Origem || N(inventario["versao_leitura"]) != 2 ||
            Texto(inventario["id_execucao"]) is not string execucao || !IdentificadorDoLote(execucao) ||
            entrada["id_execucao"] != null && Texto(entrada["id_execucao"]) != execucao ||
            !IdentificadorDoLote(Texto(inventario["modelo"])) || Texto(inventario["entrada"]) != InventarioVisual.Hash(pecas))
            throw Invalido("Confira a versão, a execução e a seleção dos anexos.");
        var copia = inventario.DeepClone().AsObject();
        copia.Remove("integridade");
        if (Texto(inventario["integridade"]) != InventarioVisual.Hash(copia))
            throw Invalido("A leitura das páginas foi alterada depois do registro.");

        var relativos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var anexos = new Dictionary<int,(string Nome, string Sha)>();
        for (int n = 1; n <= pecas.Count; n++)
        {
            if (pecas[n-1] is not JsonObject p || Texto(p["relativo"]) is not string nome ||
                !IdentificadorDoLote(nome) || Path.IsPathRooted(nome) || nome.Contains(':') ||
                nome.Split('/','\\').Any(s => s is "" or "." or "..") || !relativos.Add(nome.Replace('\\','/')) ||
                Texto(p["sha256"]) is not { Length: 64 } sha || !sha.All(char.IsAsciiHexDigit))
                throw Invalido($"Confira o caminho relativo e o SHA da peça {n}.");
            anexos.Add(n,(nome,sha.ToLowerInvariant()));
        }

        var incertas = new HashSet<int>();
        if (inventario["paginacao_incerta"] is not JsonArray avisos ||
            avisos.Any(v => !anexos.ContainsKey(N(v)) || !incertas.Add(N(v))))
            throw Invalido("Confira as peças com paginação incerta.");
        var folhas = new SortedDictionary<(int Peca,int Pagina),JsonObject>();
        foreach (var no in paginas)
        {
            if (no is not JsonObject p || !anexos.TryGetValue(N(p["peca"]),out var a) ||
                Texto(p["sha256"]) != a.Sha || N(p["pagina"]) < 1 ||
                !folhas.TryAdd((N(p["peca"]),N(p["pagina"])),p))
                throw Invalido("Página inválida, repetida ou de outra peça.");
        }
        var porPeca = folhas.Keys.ToLookup(k => k.Peca,k => k.Pagina);
        foreach (int n in anexos.Keys)
        {
            if (!porPeca.Contains(n)) throw Invalido($"A peça {n} não tem registro de página.");
            // A ausência de um separador não autoriza criar uma página ou uma leitura.
            if (porPeca[n].Max() != porPeca[n].Count()) incertas.Add(n);
        }

        var resultado = new JsonArray();
        foreach (var ((n,numero),p) in folhas)
        {
            string? leitura = Texto(p["leitura"]);
            if (leitura is not ("pendente" or "ia") || p["vistas"] is not JsonArray regioes ||
                leitura == "pendente" && (regioes.Count > 0 || p["id_sessao"] != null || TextoProva(p["limitacao"]) == null) ||
                leitura == "ia" && (!InventarioVisual.SessaoValida(p["id_sessao"]) ||
                    Texto(p["legibilidade"]) is not ("legivel" or "parcial" or "ilegivel") ||
                    TextoProva(p["leitura_documental"]) == null || TextoProva(p["evidencia"]) == null ||
                    Texto(p["prancha"]) == null || Texto(p["legibilidade"]) != "legivel" && TextoProva(p["limitacao"]) == null))
                throw Invalido($"Leitura sem origem ou sem indicação da lacuna na peça {n}, página {numero}.");

            var vistas = new JsonArray();
            var quadros = new JsonArray();
            foreach (var regiao in regioes)
            {
                if (regiao is not JsonObject r || TextoProva(r["nome"]) == null || TextoProva(r["tipo"]) == null ||
                    TextoProva(r["id"]) == null || TextoProva(r["evidencia"]) == null ||
                    r["grupos"] is not JsonArray { Count: > 0 } || r["ids"] is not JsonArray)
                    throw Invalido($"Região sem identificação na peça {n}, página {numero}.");
                var (x,w) = Escalar(N(p["width55"]),N(r["x"]),N(r["largura"]));
                var (y,h) = Escalar(N(p["height55"]),N(r["y"]),N(r["altura"]));
                var caixa = new JsonObject
                {
                    ["nome"] = Texto(r["nome"]), ["x"] = x, ["y"] = y, ["largura"] = w, ["altura"] = h
                };
                foreach (string campo in new[] { "id", "tipo", "evidencia", "grupos", "ids" })
                    caixa[campo] = r[campo]!.DeepClone();
                (Texto(r["tipo"]) == "quadro" ? quadros : vistas).Add(caixa);
            }

            var linha = new JsonObject
            {
                ["peca"] = anexos[n].Nome, ["sha256"] = anexos[n].Sha, ["pagina"] = numero,
                ["prancha"] = leitura == "ia" ? Texto(p["prancha"]) : "",
                ["vistas"] = vistas, ["quadros"] = quadros, ["dpi"] = 60, ["numero_peca"] = n,
                ["id_execucao"] = execucao, ["modelo"] = Texto(inventario["modelo"]), ["leitura"] = leitura,
                ["sem_leitura"] = leitura != "ia" || Texto(p["legibilidade"]) == "ilegivel",
                ["paginacao_incerta"] = incertas.Contains(n), ["limitacao"] = Texto(p["limitacao"])
            };
            if (leitura == "ia")
                foreach (string campo in new[] { "id_sessao", "legibilidade", "tipo", "identificacao", "papel", "versao", "leitura_documental", "evidencia" })
                    linha[campo] = p[campo]?.DeepClone();
            if (p["pendente_limite"] is JsonValue limite && limite.TryGetValue<bool>(out bool atingido) && atingido)
                linha["pendente_limite"] = true;
            resultado.Add(linha);
        }
        return resultado;

        static (int Inicio,int Extensao) Escalar(int pixels55, int inicio, int extensao)
        {
            // Arredonde os dois extremos para fora. Assim uma faixa menor que um
            // pixel tem cobertura e duas caixas contíguas não deixam uma fresta.
            if (pixels55 is < 1 or > 8000 || inicio is < 0 or >= 1000 || extensao < 1 || extensao > 1000-inicio)
                throw Invalido("Dimensões ou retângulo fora da página de referência.");
            const int divisor = 55*1000;
            long escala = pixels55*60L;
            int primeiro = (int)(inicio*escala/divisor);
            int fim = (int)(((inicio+extensao)*escala + divisor-1)/divisor);
            return (primeiro,fim-primeiro);
        }
    }
}
