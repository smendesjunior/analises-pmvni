using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    internal sealed partial class AtendimentoPorSecao
    {
        // A IA já pediu a ampliação ou marcou a vista para o ID no inventário.
        // A rotina só confere identidade, vínculo e ineditismo. O diagnóstico do
        // auditor é contexto para a IA do grupo, nunca uma prova da ocorrência.
        internal static bool JaEnviada(AlvoDaLeitura alvo,JsonArray regioes) =>
            regioes.OfType<JsonObject>().Any(r=>MesmaVista(alvo,r));

        static bool MesmaVista(AlvoDaLeitura alvo,JsonObject r) =>
            r["sha256_pdf"]?.ToString()==alvo.Pagina.Sha && r["pixels"] is JsonArray {Count:4} pixels &&
                pixels.Select(InventarioVisual.Inteiro).SequenceEqual(alvo.Pixels) &&
                InventarioVisual.Inteiro(r["peca"])==alvo.Pagina.Peca &&
                InventarioVisual.Inteiro(r["pagina"])==alvo.Pagina.Pagina &&
                InventarioVisual.Inteiro(r["dpi"])==alvo.Dpi && r["caixa"] is JsonArray {Count:4} caixa &&
                caixa.Select(InventarioVisual.Inteiro).SequenceEqual(alvo.Caixa);

        internal sealed record VistaDaDevolucao(string Id,AlvoDaLeitura Vista,string Motivo);
        // Quatro é o limite de anexos da pergunta, não o limite de
        // ocorrências atendidas na revisão. Uma vista comum viaja uma vez.
        readonly HashSet<string> adiadas=new(StringComparer.Ordinal);
        internal static VistaDaDevolucao[] ProximoLoteDaDevolucao(VistaDaDevolucao[] opcoes,int teto,int contador) =>
            opcoes.GroupBy(d=>d.Vista.Chave,StringComparer.Ordinal).Take(Math.Clamp(teto-contador,0,4))
                .SelectMany(g=>g).ToArray();
        internal static Dictionary<string,string> NumerarVistasDaDevolucao(VistaDaDevolucao[] escolhidas,JsonArray entregues)
        {
            var indices=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var pedido in escolhidas)
            {
                var img=entregues.OfType<JsonObject>().FirstOrDefault(i=>MesmaVista(pedido.Vista,i));
                if(img!=null && InventarioVisual.Inteiro(img["imagem"])>0)
                    indices.Add(pedido.Id,"I"+img["imagem"]);
            }
            return indices;
        }

        internal static VistaDaDevolucao[] VistasDaDevolucao(string execucao,JsonObject? auditoria,JsonObject inventario,
            int grupo,int teto,string[] temas,string[] ids,JsonArray regioes,IReadOnlyDictionary<string,AlvoDaLeitura> pedidos)
        {
            if (ids.Length==0 || teto<=0 || grupo is <1 or >14 ||
                auditoria?["id_execucao"]?.ToString()!=execucao || inventario["id_execucao"]?.ToString()!=execucao ||
                inventario["paginas"] is not JsonArray folhas || auditoria["itens"] is not JsonArray itens) return [];
            var destinos=ids.Intersect(temas,StringComparer.Ordinal).Where(id=>id.StartsWith("OF-",StringComparison.Ordinal))
                .ToArray();
            var escolhas=new List<VistaDaDevolucao>();
            var vistas=new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in destinos)
            {
                var ficha=itens.OfType<JsonObject>().Where(i=>i["id"]?.ToString()==id).Take(2).ToArray();
                if(ficha.Length!=1 || ficha[0]["auditado"] is not JsonValue v || !v.TryGetValue<bool>(out var sim) || sim) continue;
                var motivo=new[]{"correcoes","correcoes_necessarias","objecoes_registradas"}
                    .SelectMany(k=>(auditoria[k] as JsonArray??[]).OfType<JsonObject>())
                    .Where(c=>(c["id"]??c["item"])?.ToString()==id &&
                        !RespostaDoLote.Resolvida(c))
                    .Select(c=>ProvasPorSecao.Texto(c["texto"]??c["motivo"])).LastOrDefault(t=>t!=null);
                if(motivo==null) continue;
                IEnumerable<AlvoDaLeitura> Opcoes()
                {
                    if(pedidos.TryGetValue(id,out var alvo)) yield return alvo;
                    foreach(var folha in folhas.OfType<JsonObject>())
                    {
                        if(!InventarioVisual.SessaoValida(folha["id_sessao"]) || folha["vistas"] is not JsonArray lista) continue;
                        foreach(var vista in lista.OfType<JsonObject>())
                            if(vista["grupos"] is JsonArray gs && gs.Any(g=>InventarioVisual.Inteiro(g)==grupo) &&
                                vista["ids"] is JsonArray donos && donos.Any(k=>ProvasPorSecao.Texto(k)==id) &&
                                DefinirAlvoDaLeitura(folha,vista) is { } a) yield return a;
                    }
                }
                var escolha=Opcoes().FirstOrDefault(a=>!JaEnviada(a,regioes));
                if(escolha==null || !vistas.Contains(escolha.Chave) && vistas.Count>=teto) continue;
                vistas.Add(escolha.Chave);
                escolhas.Add(new(id,escolha,Resumir(motivo,850)));
            }
            return escolhas.ToArray();
        }
    }
}
