using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    // A preparação pode precisar ser repetida sem gastar uma chamada. Uma
    // resposta recebida conta mesmo quando o conferidor precisa rejeitá-la.
    internal sealed class LimitesDaAuditoria
    {
        readonly Dictionary<string,int> porLote=new(StringComparer.Ordinal);
        int recalculos;
        internal Dictionary<string,int> PorId { get; }=new(StringComparer.Ordinal);
        internal int ProximaVez(string chave) => porLote.GetValueOrDefault(chave)+1;
        internal bool PodeEnviar(string chave,string[] ids) =>
            ProximaVez(chave)<=2 && ids.All(id=>PorId.GetValueOrDefault(id)<2);
        internal bool Recalcular() => ++recalculos<=2;
        internal void Enviado(string chave,string[] ids)
        {
            porLote[chave]=ProximaVez(chave);
            foreach (var id in ids) PorId[id]=PorId.GetValueOrDefault(id)+1;
            recalculos=0;
        }
    }

    // A lista de IDs ajuda a agrupar uma segunda tentativa. Ela não concede
    // autorização para retomar a sessão ou reaproveitar a referência anterior.
    internal static string[] PendentesDoLoteOriginal(JsonObject estado,string primeiro,
        IReadOnlyDictionary<string,int> tentativas,IReadOnlySet<string> suspensos,string[] ids)
    {
        if (ids.Length is <1 or >5 || ids.Any(i=>!IdentificadorDoLote(i)) ||
            ids.Distinct(StringComparer.Ordinal).Count()!=ids.Length || !ids.Contains(primeiro) ||
            tentativas.GetValueOrDefault(primeiro)!=1 || suspensos.Contains(primeiro)) return [];
        var selecionados=new List<string>();
        foreach (var fila in new[]{"trabalho","reavaliar"})
        {
            if (estado[fila] is not JsonArray pendentes) return [];
            var ultima=-1;
            foreach (var no in pendentes)
            {
                if (TextoProva(no) is not { } id) return [];
                var vezes=tentativas.GetValueOrDefault(id);
                if (vezes>=2 || suspensos.Contains(id)) continue;
                if (selecionados.Count==0 && id!=primeiro) return [];
                var pos=Array.IndexOf(ids,id);
                if (pos<0 || vezes!=1) break;
                if (pos<=ultima) return [];
                ultima=pos;
                selecionados.Add(id);
            }
            if (selecionados.Count!=0) break;
        }
        return selecionados.ToArray();
    }

    // A sessão pode completar o que acabou de ler. Não é um atestado e não
    // deve ser restaurada do disco, compartilhada entre rodadas ou entre filas.
    internal sealed record RetomadaDaAuditoria(string Sessao, string Execucao, PerfilDoPlugin Perfil, int Rodada,
        bool Parcial, JsonObject Referencia, string Material, string[] Imagens, string Auditoria)
    {
        internal bool MaterialAtual(string pasta, CancellationToken ct) =>
            VersaoDaFicha(Path.Combine(pasta,"auditoria-final.json")).Sha==Auditoria &&
            MaterialDaAuditoria(pasta,Imagens,ct)==Material;

        internal bool ReferenciaAtual(JsonObject? marcos) =>
            TextoProva(marcos?["id_execucao"]) == Execucao &&
            ChavesDoLoteAtual(Referencia, marcos) is { Length: > 0 and <= 5 };

        internal string[] Selecionar(JsonObject estado, string primeiro, IReadOnlyDictionary<string,int> tentativas,
            IReadOnlySet<string> suspensos, PerfilDoPlugin perfil, int rodada, bool parcial, string execucao,
            string pasta, string registro, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (Execucao!=execucao || Perfil!=perfil || Rodada!=rodada || Parcial!=parcial ||
                !Guid.TryParseExact(Sessao,"D",out var uuid) || uuid==Guid.Empty ||
                TextoProva(estado["id_execucao"])!=Execucao || estado["versao"] is not JsonObject versao ||
                TextoProva(Referencia["dados_sha256"]) is not { } hash || !HashDoMonitorValido(hash) ||
                TextoProva(versao["dados_sha256"])!=hash || !HashDoMonitorValido(TextoProva(Referencia["referencia_sha256"])) ||
                Referencia["ids"] is not JsonArray {Count: >0 and <=5} originais ||
                !HashDoMonitorValido(Material) || string.IsNullOrEmpty(Auditoria) ||
                tentativas.GetValueOrDefault(primeiro)!=1 || suspensos.Contains(primeiro)) return [];

            var ids=originais.Select(TextoProva).OfType<string>().ToArray();
            if (ids.Length!=originais.Count) return [];
            var selecionados=PendentesDoLoteOriginal(estado,primeiro,tentativas,suspensos,ids);
            if (selecionados.Length==0) return [];
            try
            {
                var recibo=ArquivoDeProvaDoMonitor(registro,"sessoes-editor.json");
                if (TextoProva(recibo?["id_execucao"])!=Execucao || recibo?["sessoes"] is not JsonArray sessoes) return [];
                var vinculos=sessoes.OfType<JsonObject>().Where(s=>
                    string.Equals(TextoProva(s["id"]),Sessao,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                if (vinculos.Length!=1 || TextoProva(vinculos[0]["funcao"])!="auditoria-final" ||
                    vinculos[0].ContainsKey("auxiliar") || TextoProva(vinculos[0]["modelo"])!=Perfil.Modelo ||
                    TextoProva(vinculos[0]["esforco"])!=Perfil.Esforco ||
                    !MaterialAtual(pasta,ct)) return [];
                return selecionados;
            }
            catch (Exception erro) when (FalhaTratavelDaFila(erro)) { return []; }
        }
    }

    // A referência do lote liga dados, prioridades, fontes e reaberturas. Estes
    // arquivos cobrem também o contexto consultado fora da seleção de IDs.
    internal static string? MaterialDaAuditoria(string pasta, IReadOnlyList<string> imagens, CancellationToken ct)
    {
        try
        {
            var assinaturas=new List<string>();
            foreach (var arquivo in new[]{"id-execucao.txt","dados.json","entrada-editor.json","matriz-evidencias.json",
                "conferencia.json","marcos.json","prioridades.json","fontes-kit.json",
                "inventario-pecas.json","inventario-vistas-ia.json","transcricao-pranchas.json"})
            {
                ct.ThrowIfCancellationRequested();
                assinaturas.Add(VersaoDaFicha(Path.Combine(pasta,arquivo)).Sha);
            }
            foreach (var arquivo in imagens) assinaturas.Add(ConferirVista(arquivo,pasta,ct:ct));
            return HashDoMonitor(JsonSerializer.SerializeToUtf8Bytes(assinaturas));
        }
        catch (Exception erro) when (FalhaTratavelDaFila(erro)) { return null; }
    }
}
