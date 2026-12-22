using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    // Os nomes também escolhem os arquivos de resposta e de esquema. Não aceite
    // caminho livre nem permita que um complemento substitua a resposta da ficha.
    internal static string RetornoDaFila(string funcao, bool inventariando, string? auxiliar)
    {
        if (!inventariando && auxiliar is null) return funcao;
        if (inventariando && auxiliar is null && funcao == "grupo-01") return "inventario-ia";
        if (!inventariando && funcao == "grupo-06" && PapelAuxiliarValido(funcao,auxiliar)) return auxiliar!;
        throw new InvalidDataException("Atividade auxiliar incompatível com o grupo da sessão.");
    }

    static bool PapelAuxiliarValido(string? funcao, string? nome) => (funcao, nome) is
        ("grupo-01", "inventario-ia") or ("grupo-06", "grupo-06-arredondamentos" or "grupo-06-celulas");

    // O histórico mantém todas as sessões concluídas. Só a seleção da conversa
    // da ficha exclui auxiliares. Recibos anteriores anotavam o inventário à parte.
    internal static JsonObject? RecibosParaRetomada(string pasta, string execucao)
        => SepararRecibosDoGrupo(pasta,execucao,LerRegistroParcial(Path.Combine(pasta,"sessoes-editor.json")));

    // Consome o retrato lido pelo chamador. Não misturar sessões de instantes diferentes.
    static JsonObject? SepararRecibosDoGrupo(string pasta, string execucao, JsonObject? registro)
    {
        if (registro?["id_execucao"]?.ToString()!=execucao || registro["sessoes"] is not JsonArray fichas) return null;
        var antigo = Path.Combine(pasta,"inventariadores-ia.json");
        var inventario = new HashSet<Guid>();
        if (File.Exists(antigo))
        {
            var anteriores = LerRegistroParcial(antigo);
            if (anteriores?["id_execucao"]?.ToString()!=execucao || anteriores["sessoes"] is not JsonArray ids) return null;
            foreach (var no in ids)
            {
                if (!Guid.TryParseExact(no?.ToString(),"D",out var id) || id == Guid.Empty) return null;
                inventario.Add(id);
            }
        }
        var vistos = new HashSet<Guid>();
        for (int i=fichas.Count-1; i>=0; i--)
        {
            if (fichas[i] is not JsonObject s || !Guid.TryParseExact(s["id"]?.ToString(),"D",out var id) ||
                id == Guid.Empty || !vistos.Add(id)) return null;
            var funcao = s["funcao"]?.ToString();
            if (s.ContainsKey("auxiliar"))
            {
                if (!PapelAuxiliarValido(funcao,s["auxiliar"]?.ToString())) return null;
                fichas.RemoveAt(i);
            }
            else if (funcao == "grupo-01" && inventario.Contains(id)) fichas.RemoveAt(i);
        }
        return registro;
    }

    // gerar-rpmvni.mjs omite registrado na gravação normal. O diagnóstico
    // explícito de situacaoDaFicha e a confirmação do perfil são indispensáveis.
    internal static bool FichaConfirmadaNaFila(JsonObject registro, int grupo)
    {
        static bool Sim(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && b;
        return grupo is >= 1 and <= 15 &&
            registro["grupo"] is JsonValue g && g.TryGetValue<int>(out var id) && id == grupo &&
            (!registro.ContainsKey("registrado") || Sim(registro["registrado"])) && Sim(registro["conferido"]) &&
            registro["perfil_efetivo"]?.ToString()=="confirmado" &&
            (!registro.ContainsKey("faltam_secoes") || registro["faltam_secoes"] is JsonArray {Count:0}) &&
            (!registro.ContainsKey("secoes") || registro["secoes"] is JsonValue s && s.TryGetValue<int>(out var n) && n is >=1 and <=28);
    }

    internal sealed class TentativaDaFila
    {
        internal string? Id { get; private set; }
        TokensDaSessao? saldo;

        internal void Observar(string linha)
        {
            Id ??= IdDeSessaoDireta(linha);
            if (Id is null || !(linha.Contains("turn.completed",StringComparison.Ordinal) ||
                linha.Contains("turn.failed",StringComparison.Ordinal))) return;
            try
            {
                if (JsonNode.Parse(linha,documentOptions:LeituraSemRepeticao) is not JsonObject evento ||
                    evento["type"]?.ToString() is not ("turn.completed" or "turn.failed") ||
                    evento.ContainsKey("thread_id") && !string.Equals(Id,evento["thread_id"]?.ToString(),StringComparison.OrdinalIgnoreCase) ||
                    TokensDaSessao.Ler(evento["usage"] as JsonObject) is not { } leitura) return;
                // É um saldo por UUID, possivelmente acumulado no resume. A soma e
                // a validação do consumo continuam exclusivamente no diário.
                if (saldo is not { } anterior || leitura.Total > anterior.Total ||
                    leitura.Total == anterior.Total && anterior.Cache is null) saldo=leitura;
            }
            catch (JsonException) { } // Um evento truncado não constitui medição.
        }

        internal void RegistrarFalha(string pasta, string execucao, string funcao, PerfilDoPlugin perfil,
            string? retomada, int? codigo, string? auxiliar, bool cancelada)
        {
            if (Id is null) return;
            var caminho = Path.Combine(pasta,"sessoes-falhas-editor.json");
            if (new FileInfo(caminho).LinkTarget is not null)
                throw new InvalidDataException("Vínculo inválido no histórico de sessões interrompidas.");
            var registro = File.Exists(caminho) ? LerRegistroParcial(caminho)
                : new JsonObject { ["id_execucao"]=execucao, ["falhas"]=new JsonArray() };
            if (registro?["id_execucao"]?.ToString()!=execucao || registro["falhas"] is not JsonArray falhas)
                throw new InvalidDataException("Histórico de sessões interrompidas incompatível com a execução.");
            var divergente = retomada is not null && !string.Equals(retomada,Id,StringComparison.OrdinalIgnoreCase);
            falhas.Add(new JsonObject
            {
                ["hora_utc"]=DateTimeOffset.UtcNow, ["id"]=Id, ["retomada"]=retomada, ["codigo"]=codigo,
                ["situacao"]=cancelada ? "cancelada" : divergente ? "sessao_divergente" : "falha",
                ["funcao"]=funcao, ["auxiliar"]=auxiliar, ["modelo_solicitado"]=perfil.Modelo,
                ["esforco_solicitado"]=perfil.Esforco,
                ["saldo_observado"]=saldo is { } medido ? new JsonObject
                {
                    ["input_tokens"]=medido.Entrada, ["output_tokens"]=medido.Saida, ["cached_input_tokens"]=medido.Cache
                } : null
            });
            GravarJsonChatGpt(caminho,registro.ToJsonString());
        }
    }

    internal static bool FalhaTratavelDaFila(Exception erro) => erro is InvalidDataException or IOException or
        UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or FormatException or
        OverflowException or System.ComponentModel.Win32Exception;

    internal static string MotivoDaInterrupcao(Exception erro) => erro switch
    {
        InvalidDataException e when !string.IsNullOrWhiteSpace(e.Message) && !e.Message.Contains('\\') &&
            !e.Message.Contains('/') => e.Message[..Math.Min(1200,e.Message.Length)],
        UnauthorizedAccessException => "Faltou permissão para acessar um arquivo da conferência.",
        IOException => "Não foi possível ler ou gravar um arquivo da conferência.",
        JsonException => "Um dos registros da conferência está incompleto ou contém JSON inválido.",
        System.ComponentModel.Win32Exception => "Não foi possível executar um componente da conferência.",
        _ => "A conferência foi interrompida porque os registros não puderam ser validados."
    };

    // A pasta pode estar sem espaço ou sem permissão de gravação. A falha de
    // uma saída não deve impedir a outra nem encobrir o motivo da interrupção.
    internal static void GravarInterrupcaoDaFila(string pasta,string execucao,string resposta,string motivo)
    {
        try
        {
            var caminho=Path.Combine(pasta,ArquivoConferenciaEditor);
            var anterior=LerRegistroParcial(caminho);
            // Um fechamento parcial pode já estar vinculado aos bytes de uma
            // entrega válida. Só substitua a marca transitória, ainda sem versão.
            if (!File.Exists(caminho) || anterior?["id_execucao"]?.ToString()==execucao &&
                anterior["dados_sha256"]?.ToString()=="" &&
                anterior["ok"] is JsonValue v && v.TryGetValue<bool>(out var ok) && !ok)
                GravarConferenciaEditor(pasta,execucao,false,"",motivo);
        }
        catch (Exception e) when (FalhaTratavelDaFila(e)) { }
        try { GravarJsonChatGpt(resposta,motivo); }
        catch (Exception e) when (FalhaTratavelDaFila(e)) { }
    }
}
