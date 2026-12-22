using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    internal sealed partial class AtendimentoPorSecao
    {
        readonly Dictionary<string,string> apoios=new(StringComparer.Ordinal);
        JsonObject? auditoriaDaVez;

        // Só o retorno da seção que recebeu aquela pergunta pode baixar seu
        // atendimento. A ficha de outro item no mesmo grupo não serve.
        internal IReadOnlySet<string> ItensRespondidos()
        {
            var atendidos=new HashSet<string>(StringComparer.Ordinal);
            if(ids.Length==0 || sessao==null) return atendidos;
            foreach(var (numeroSecao,resposta) in respostas)
            {
                var etapa=Secoes[numeroSecao.ToString(System.Globalization.CultureInfo.InvariantCulture)] as JsonObject;
                if(etapa==null || etapa["sessao"]?.ToString()!=sessao ||
                    etapa["sha256"]?.ToString()!=InventarioVisual.Hash(resposta) ||
                    SeloDaDevolucao(resposta) is not string marca || etapa["devolucao"]?.ToString()!=marca) continue;
                atendidos.UnionWith(IdsDaResposta(resposta).Intersect(reabrir).Except(adiadas));
            }
            return atendidos;
        }

        JsonObject? Apoio(string nome)
        {
            var caminho=Arq(nome);
            var antes=VersaoDaFicha(caminho).Sha;
            var dado=Local(nome);
            if(antes!=VersaoDaFicha(caminho).Sha || apoios.TryGetValue(nome,out var salvo) && salvo!=antes)
                throw new InvalidDataException("O contexto da seção mudou durante a leitura.");
            apoios[nome]=antes;
            return dado;
        }

        void ConferirApoios()
        {
            f.Ct.ThrowIfCancellationRequested();
            if(apoios.Any(p=>p.Value!=VersaoDaFicha(Arq(p.Key)).Sha))
                throw new InvalidDataException("O material de apoio ou a auditoria mudou durante a conferência.");
        }

        static readonly string[] camposDevolvidos=["correcoes","correcoes_necessarias","objecoes_registradas","itens"];
        string? SeloDoPedido(string id)
        {
            if(auditoriaDaVez?["id_execucao"]?.ToString()!=f.Execucao) return null;
            var material=new JsonObject { ["base"]=versao, ["id"]=id };
            foreach(var chave in camposDevolvidos)
                if(auditoriaDaVez[chave] is JsonArray lista)
                    material[chave]=new JsonArray(lista.OfType<JsonObject>()
                        .Where(d=>(d["id"]??d["item"])?.ToString()==id).Select(d=>d.DeepClone()).ToArray());
            if(material["itens"] is not JsonArray {Count:1} itens ||
                itens[0]?["auditado"] is not JsonValue a || !a.TryGetValue<bool>(out var sim) || sim) return null;
            return InventarioVisual.Hash(material);
        }

        // A assinatura da pergunta é independente da aprovação. O selo só
        // evita recomprar a mesma resposta na retomada de um turno interrompido.
        string? SeloDaDevolucao(JsonObject resposta)
        {
            if(ids.Length==0) return null;
            var pontos=IdsDaResposta(resposta).Intersect(reabrir).Order(StringComparer.Ordinal);
            var itens=new JsonObject();
            foreach(var id in pontos)
            {
                if(SeloDoPedido(id) is not string selo) return null;
                itens[id]=selo;
            }
            return itens.Count==0 ? null : InventarioVisual.Hash(itens);
        }

        HashSet<string> PontosDaSecao(int secao,JsonObject? anterior)
        {
            if(anterior!=null) return IdsDaResposta(anterior).Intersect(reabrir).ToHashSet(StringComparer.Ordinal);
            var pontos=f.Ocorrencias.OfType<JsonObject>().Where(o=>InventarioVisual.Inteiro(o["grupo_dono"])==n &&
                o["secoes"] is JsonArray secoes && secoes.Any(s=>InventarioVisual.Inteiro(s)==secao))
                .Select(o=>o["id"]!.ToString()).Intersect(reabrir).ToHashSet(StringComparer.Ordinal);
            var itens=Local("itens-"+Nome+".json");
            if(itens?["id_execucao"]?.ToString()==f.Execucao && InventarioVisual.Inteiro(itens["grupo"])==n &&
                itens["itens"] is JsonArray registros)
                foreach(var i in registros.OfType<JsonObject>())
                    if(InventarioVisual.Inteiro(i["secao"])==secao && ProvasPorSecao.Texto(i["id"]) is string id &&
                        reabrir.Contains(id)) pontos.Add(id);
            return pontos;
        }
    }
}
