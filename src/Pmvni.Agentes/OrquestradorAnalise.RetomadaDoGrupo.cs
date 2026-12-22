using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    static string? TextoDaRetomada(JsonNode? v) => v is JsonValue n && n.TryGetValue<string>(out var s) ? s : null;
    static bool IdentificadorDaRetomada(string? s) => !string.IsNullOrWhiteSpace(s) && s == s.Trim() &&
        !s.Any(char.IsControl) && s.ToLowerInvariant() is not ("-" or "—" or "…" or "null" or "none");
    static string FuncaoDoGrupoNaFila(int n) => FormattableString.Invariant($"grupo-{n:00}");

    // O recibo vem do diário do Editor. A cópia da pasta de trabalho não o substitui.
    internal static string? UltimaSessaoDoGrupo(JsonObject? recibo, string execucao, int numero, PerfilDoPlugin perfil)
    {
        static bool Valida(string? nome) => nome is "grafica" or "auditoria-final" ||
            Enumerable.Range(1,15).Any(n => nome == FuncaoDoGrupoNaFila(n));

        if (numero is < 1 or > 15 || !IdentificadorDaRetomada(execucao) || perfil is null ||
            !IdentificadorDaRetomada(perfil.Modelo) || !IdentificadorDaRetomada(perfil.Esforco) ||
            recibo?["sessoes"] is not JsonArray sessoes || TextoDaRetomada(recibo["id_execucao"]) != execucao)
            return null;

        var funcao = FuncaoDoGrupoNaFila(numero);
        var registrados = new HashSet<Guid>();
        JsonObject? ultima = null;
        foreach (var entrada in sessoes)
        {
            if (entrada is not JsonObject s || TextoDaRetomada(s["id"]) is not { Length: 36 } id ||
                !Guid.TryParseExact(id, "D", out var chave) || chave == Guid.Empty || !registrados.Add(chave) ||
                !Valida(TextoDaRetomada(s["funcao"])) || !IdentificadorDaRetomada(TextoDaRetomada(s["modelo"])) ||
                !IdentificadorDaRetomada(TextoDaRetomada(s["esforco"])))
                return null;
            // A última tentativa do grupo vale mesmo se o perfil tiver mudado.
            if (TextoDaRetomada(s["funcao"]) == funcao) ultima = s;
        }
        return ultima is not null && TextoDaRetomada(ultima["modelo"]) == perfil.Modelo &&
            TextoDaRetomada(ultima["esforco"]) == perfil.Esforco ? TextoDaRetomada(ultima["id"]) : null;
    }

    // Só reutilize a leitura do responsável pela ficha pendente.
    internal static string? SessaoParaConcluirGrupo(JsonObject? matriz, JsonObject? ficha, JsonObject? recibo,
        string execucao, int numero, PerfilDoPlugin perfil)
    {
        static string? Texto(JsonNode? v) => TextoDaRetomada(v);
        static int Inteiro(JsonNode? v) => v is JsonValue n && n.TryGetValue<int>(out var i) ? i : 0;
        bool MesmoPerfil(JsonObject o) => Texto(o["modelo"]) == perfil.Modelo && Texto(o["esforco"]) == perfil.Esforco;
        if (matriz?["grupos"] is not JsonArray grupos || Texto(matriz["id_execucao"]) != execucao ||
            ficha is null || Texto(ficha["id_execucao"]) != execucao || Inteiro(ficha["id"]) != numero ||
            Texto(ficha["auditoria"]) != "pendente" ||
            UltimaSessaoDoGrupo(recibo,execucao,numero,perfil) is not string sessao || Texto(ficha["sessao_agente"]) != sessao)
            return null;

        var funcao = FuncaoDoGrupoNaFila(numero);
        var numeros = new HashSet<int>();
        JsonObject? grupo = null;
        foreach (var entrada in grupos)
        {
            if (entrada is not JsonObject g) return null;
            var n = Inteiro(g["id"]);
            if (n is < 1 or > 15 || !numeros.Add(n)) return null;
            if (n == numero) grupo = g;
            else if (sessao.Equals(Texto(g["sessao_agente"]), StringComparison.OrdinalIgnoreCase) ||
                sessao.Equals(Texto((g["perfil_efetivo"] as JsonObject)?["sessao"]), StringComparison.OrdinalIgnoreCase))
                return null;
        }
        if (grupo is null || Texto(grupo["id_execucao"]) != execucao || Texto(grupo["auditoria"]) != "pendente" ||
            Texto(grupo["sessao_agente"]) != sessao || !MesmoPerfil(grupo) ||
            grupo["perfil_efetivo"] is not JsonObject efetivo || Texto(efetivo["situacao"]) != "confirmado" ||
            Texto(efetivo["origem"]) != "editor_exec" || Texto(efetivo["funcao"]) != funcao ||
            Texto(efetivo["sessao"]) != sessao || !IdentificadorDaRetomada(Texto(efetivo["fonte"])) || !MesmoPerfil(efetivo) ||
            efetivo.ContainsKey("id_execucao") && Texto(efetivo["id_execucao"]) != execucao ||
            grupo.ContainsKey("revisao_registro") && Inteiro(grupo["revisao_registro"]) < 1)
            return null;
        foreach (var campo in new[] { "modelo", "esforco", "perfil_efetivo", "revisao_registro" })
            if (ficha.ContainsKey(campo) && !JsonNode.DeepEquals(ficha[campo],grupo[campo])) return null;

        if (ficha["secoes"] is not JsonArray { Count: > 0 } secoes || ficha["achados"] is not JsonArray achados ||
            !JsonNode.DeepEquals(secoes,grupo["secoes"]) || !JsonNode.DeepEquals(achados,grupo["achados"])) return null;
        var vistas = new HashSet<int>();
        foreach (var secao in secoes)
        {
            var n = Inteiro((secao as JsonObject)?["numero"]);
            if (n is < 1 or > 28 || !vistas.Add(n)) return null;
        }
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var achado in achados)
        {
            var id = Texto((achado as JsonObject)?["id"]);
            if (!IdentificadorDaRetomada(id) || !ids.Add(id!)) return null;
        }

        // registrarGrupo acumula fontes das passagens anteriores da ficha
        // parcial. As fontes da passagem atual precisam continuar na matriz.
        foreach (var campo in new[] { "evidencias_usadas", "pecas_usadas" })
        {
            if (!ficha.ContainsKey(campo) && !grupo.ContainsKey(campo)) continue;
            if (ficha[campo] is not JsonArray usadas || grupo[campo] is not JsonArray acumuladas) return null;
            var anteriores = acumuladas.Select(Texto).ToHashSet(StringComparer.Ordinal);
            if (anteriores.Any(string.IsNullOrWhiteSpace) ||
                usadas.Select(Texto).Any(s => string.IsNullOrWhiteSpace(s) || !anteriores.Contains(s))) return null;
        }
        return sessao;
    }
}
