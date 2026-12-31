using System.Text.Json;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    // A IA decide quais fontes e vistas examinar. O Editor só traduz as chaves
    // do catálogo, restringe os argumentos da consulta e preserva a procedência.
    internal static class FontesDaSecao
    {
        internal const int MaximoDeConsultas=4;
        internal const int TetoDeApoio=12500;
        static readonly Regex Chave=new(@"\A[a-z][a-z0-9-]{0,60}\z",RegexOptions.CultureInvariant);
        static readonly Regex Literal=new(@"\A[\p{L}0-9§][\p{L}\p{M}0-9 .ºª°§%²³:(),/–—-]{1,63}\z",RegexOptions.CultureInvariant);
        static readonly Regex Item=new(@"\A[0-9]{1,3}(?:\.[0-9]{1,3}){1,5}\z",RegexOptions.CultureInvariant);
        static string? Texto(JsonNode? no)=>ProvasPorSecao.Texto(no);
        static string? Trecho(JsonNode? no)=>TextoProva(no)?.Trim();
        internal static bool FalhaDeFonte(Exception e)=>e is InvalidDataException or IOException or
            UnauthorizedAccessException or JsonException or TimeoutException;

        internal static JsonObject Catalogo(JsonArray grupos,JsonObject catalogo,int grupo=13)
        {
            var fontes=new JsonObject();
            if(grupo is <1 or >14) return fontes;
            var lista=grupos.OfType<JsonObject>().Where(g=>InventarioVisual.Inteiro(g["id"])==grupo).ToList();
            if (lista.Count!=1 || lista[0]["normas"] is not JsonArray ids ||
                Texto(catalogo["situacao"])!="OK" || catalogo["normas"] is not JsonArray normas) return fontes;
            var porId=normas.OfType<JsonObject>().ToLookup(n=>Texto(n["id"]),StringComparer.Ordinal);
            foreach (var chave in ids.Select(Texto).OfType<string>().Distinct(StringComparer.Ordinal))
            {
                if (!Chave.IsMatch(chave) || porId[chave].Count()!=1) continue;
                var origem=porId[chave].Single();
                if (grupo==13 && Texto(origem["esfera"])!="estadual" ||
                    Texto(origem["titulo"]) is not {Length: <=350} titulo ||
                    Texto(origem["vigencia"]?["situacao"])=="substituida") continue;
                fontes[chave]=titulo;
            }
            return fontes;
        }

        internal static Dictionary<string,AlvoDaLeitura> Vistas(JsonObject inventario,int limite=160)
        {
            var vistas=new Dictionary<string,AlvoDaLeitura>(StringComparer.Ordinal);
            var chaves=new HashSet<string>(StringComparer.Ordinal);
            var folhas=(inventario["paginas"] as JsonArray ?? []).OfType<JsonObject>().Where(p=>
                Texto(p["leitura"])=="ia" && Texto(p["tipo"])!="anterior" &&
                Texto(p["versao"]) is "proposta" or "indefinida" && Texto(p["legibilidade"])!="ilegivel");
            foreach (var pagina in folhas.OrderBy(p=>Texto(p["versao"])!="proposta"))
            {
                if (pagina["vistas"] is not JsonArray lista) continue;
                foreach(var v in lista.OfType<JsonObject>())
                {
                    var alvo=DefinirAlvoDaLeitura(pagina,v);
                    if (alvo!=null && chaves.Add(alvo.Chave))
                        vistas.Add(FormattableString.Invariant($"V{vistas.Count+1}"),alvo);
                    if (vistas.Count>=limite) return vistas;
                }
            }
            return vistas;
        }

        internal static JsonObject Esquema(JsonObject fontes,IReadOnlyDictionary<string,AlvoDaLeitura> vistas,int[] secoes)
        {
            var campos=new JsonObject();
            if (vistas.Count>0) campos["vistas"]=ProvasPorSecao.Lista(ProvasPorSecao.Opcoes([..vistas.Keys]));
            if (fontes.Count>0)
                campos["consultas"]=ProvasPorSecao.Lista(ProvasPorSecao.Campos(new JsonObject {
                    ["secao"]=ProvasPorSecao.Opcoes([..secoes.Select(s=>s.ToString(CultureInfo.InvariantCulture))]),
                    ["norma"]=ProvasPorSecao.Opcoes([..fontes.Select(p=>p.Key)]),
                    ["tipo"]=ProvasPorSecao.Opcoes("termo","item"),
                    ["busca"]=ProvasPorSecao.Opcoes(),["alternativa"]=ProvasPorSecao.Opcoes()
                }));
            return ProvasPorSecao.Campos(campos);
        }

        internal static AlvoDaLeitura[] Selecionar(JsonObject plano,IReadOnlyDictionary<string,AlvoDaLeitura> vistas,
            AlvoDaLeitura[] explicitas,int teto)
        {
            var escolhidas=(plano["vistas"] as JsonArray ?? []).Select(Texto).OfType<string>()
                .Where(vistas.ContainsKey).Select(chave=>vistas[chave]);
            var validas=vistas.Values.Select(v=>v.Chave).ToHashSet(StringComparer.Ordinal);
            return escolhidas.Concat(explicitas.Where(a=>validas.Contains(a.Chave)))
                .DistinctBy(a=>a.Chave).Take(Math.Max(0,teto)).ToArray();
        }

        internal static void Unir(JsonObject pacote,JsonObject? complemento,IEnumerable<JsonObject> anteriores)
        {
            var vistos=new Dictionary<string,JsonObject>(StringComparer.Ordinal);
            void Conferir(JsonObject? lista)
            {
                if (lista==null) return;
                foreach(var (id,v) in lista)
                {
                    if (v is not JsonObject fonte || !HashDoMonitorValido(Texto(fonte["sha256"])))
                        throw new InvalidDataException("Falta a identidade da norma consultada.");
                    if (vistos.TryGetValue(id,out var outra) && new[]{"arquivo","sha256","sha256_norma","vigencia","licenca"}
                        .Any(k=>!JsonNode.DeepEquals(fonte[k],outra[k])))
                        throw new InvalidDataException($"Mudou a fonte {id} entre consultas do grupo. Verifique a versão do kit.");
                    vistos[id]=fonte;
                }
            }
            foreach(var anterior in anteriores)
            {
                Conferir(anterior["normas"] as JsonObject);
                Conferir(anterior["pesquisa_da_ia"]?["fontes"] as JsonObject);
            }
            Conferir(pacote["normas"] as JsonObject);
            if(pacote.ToJsonString().Length>TetoDeApoio)
                throw new InvalidDataException("A consulta prescrita excedeu o limite da seção antes do complemento.");
            if(complemento==null) return;
            Conferir(complemento["fontes"] as JsonObject);
            pacote["pesquisa_da_ia"]=complemento;
            if(pacote.ToJsonString().Length<=TetoDeApoio) return;
            complemento["limite"]="Trechos abreviados. Confira o original e a continuação antes de decidir.";
            var fontes=complemento["fontes"]!.AsObject();
            foreach (var maximo in new[]{850,500,300,170,100})
            {
                foreach (var fonte in fontes.Select(p=>p.Value).OfType<JsonObject>())
                    foreach (var busca in (fonte["consultas"] as JsonArray ?? []).OfType<JsonObject>())
                    {
                        var textos=busca["trechos"]!.AsArray();
                        int livre=maximo;
                        for (int i=0;i<textos.Count;i++)
                        {
                            var t=Trecho(textos[i]!["texto"])!;
                            if(t.Length<=livre) { livre-=t.Length; continue; }
                            busca["parcial"]=true;
                            busca["corte_local"]=busca["corte_local"] is JsonValue cursor && cursor.TryGetValue<int>(out var inicio) ?
                                Math.Clamp(inicio,0,i) : i;
                            if(livre>0)
                            {
                                int k=char.IsHighSurrogate(t[livre-1]) ? livre-1 : livre;
                                if(k>0) { textos[i]!["texto"]=t[..k]; i++; }
                            }
                            while(textos.Count>i) textos.RemoveAt(textos.Count-1);
                            break;
                        }
                    }
                if(pacote.ToJsonString().Length<=TetoDeApoio) return;
            }
            // Metadados excepcionais não podem apagar a licença ou a origem.
            // Retire a fonte inteira com aviso, nunca apresente trecho órfão.
            while(fontes.Count>0 && pacote.ToJsonString().Length>TetoDeApoio)
            {
                var id=fontes.Last().Key;
                fontes.Remove(id);
                complemento["lacunas"]!.AsArray().Add(id+" omitida por limite de contexto.");
            }
            if(pacote.ToJsonString().Length>TetoDeApoio)
                throw new InvalidDataException("A lista de fontes excedeu o limite de contexto da seção.");
        }

        internal static async Task<JsonObject> Consultar(JsonObject plano,JsonObject fontes,
            Func<string,string[],Task<JsonObject>> script)
        {
            var retorno=new JsonObject();
            var lacunas=new JsonArray();
            var consultadas=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
            var erroTecnico=new HashSet<string>(StringComparer.Ordinal);
            var invalidadas=new HashSet<string>(StringComparer.Ordinal);
            var evidencias=new JsonObject();
            int chamadas=0;
            var alternativas=new List<(string Id,string Termo)>();
            async Task<bool> Executar(string id,string tipo,string termo)
            {
                if (!Chave.IsMatch(id) || !fontes.ContainsKey(id) || invalidadas.Contains(id)) return false;
                if (tipo is not ("termo" or "item") || !(tipo=="item" ? Item : Literal).IsMatch(termo) ||
                    termo.Contains("--",StringComparison.Ordinal))
                {
                    lacunas.Add(id+" · formato de consulta fora do padrão.");
                    return false;
                }
                var chave=id+"|"+tipo+"|"+termo;
                if(consultadas.TryGetValue(chave,out var sucesso)) return sucesso;
                consultadas[chave]=false;
                if(chamadas>=MaximoDeConsultas*2) return false;
                chamadas++;
                var args=tipo=="item" ? new[]{id,"--item",termo,"--cache","."} : [id,termo,"--cache","."];
                JsonObject r;
                try { r=await script("consultar-norma.mjs",args); }
                catch(Exception e) when (FalhaDeFonte(e))
                {
                    erroTecnico.Add(id);
                    lacunas.Add(id+" · o kit não conseguiu ler a fonte nesta consulta técnica.");
                    return false;
                }
                if (Texto(r["situacao"])!="OK" || Texto(r["id"])!=id ||
                    !StringComparer.OrdinalIgnoreCase.Equals(Texto(r[tipo=="item"?"item":"consulta"]),termo) ||
                    Texto(r["integridade"]) is not ("conferida" or "cache") ||
                    Texto(r["sha256"]) is not string sha || !HashDoMonitorValido(sha) ||
                    r["sha256_norma"]!=null && !HashDoMonitorValido(Texto(r["sha256_norma"])) ||
                    Texto(r["arquivo"]) is not {Length: <=255} arquivo || arquivo.IndexOfAny(['/','\\',':'])>=0 ||
                    r["vigencia"] is not JsonObject vigencia || Texto(vigencia["situacao"]) is null or "substituida" ||
                    r["trechos"] is not JsonArray {Count:>0 and <=3} trechos ||
                    trechos.Any(t=>t is not JsonObject obj || InventarioVisual.Inteiro(obj["pagina"])<1 ||
                        Trecho(obj["texto"]) is not {Length: <=5000})) return false;
                if (evidencias[id] is not JsonObject norma)
                {
                    norma=new JsonObject { ["arquivo"]=arquivo,["sha256"]=sha,["vigencia"]=vigencia.DeepClone(),
                        ["licenca"]=r["licenca"]?.DeepClone(),["consultas"]=new JsonArray() };
                    if (r["sha256_norma"] is { } versao) norma["sha256_norma"]=versao.DeepClone();
                    evidencias[id]=norma;
                }
                else if (Texto(norma["sha256"])!=sha || Texto(norma["arquivo"])!=arquivo ||
                    !JsonNode.DeepEquals(norma["sha256_norma"],r["sha256_norma"]) ||
                    !JsonNode.DeepEquals(norma["vigencia"],vigencia) || !JsonNode.DeepEquals(norma["licenca"],r["licenca"]))
                {
                    evidencias.Remove(id);
                    invalidadas.Add(id);
                    lacunas.Add(id+" mudou de versão entre consultas, trechos descartados.");
                    return false;
                }
                var partes=new JsonArray();
                var truncada=InventarioVisual.Inteiro(r["proximo"])>0 ||
                    InventarioVisual.Inteiro(r["total_trechos"])>trechos.Count;
                foreach(var t in trechos.OfType<JsonObject>())
                {
                    var texto=Trecho(t["texto"])!;
                    if (texto.Length>1450)
                    {
                        truncada=true;
                        texto=texto[..(char.IsHighSurrogate(texto[1449]) ? 1449 : 1450)];
                    }
                    partes.Add(new JsonObject {["pagina"]=InventarioVisual.Inteiro(t["pagina"]),["texto"]=texto,
                        ["redacao"]=t["redacao"]?.DeepClone() });
                }
                var consulta=new JsonObject { [tipo]=termo,["trechos"]=partes,["parcial"]=truncada };
                if (InventarioVisual.Inteiro(r["proximo"])>0) consulta["proximo_na_fonte"]=r["proximo"]!.DeepClone();
                int cortado=Array.FindIndex(trechos.ToArray(),t=>Trecho(t!["texto"])!.Length>1450);
                if(cortado>=0) consulta["corte_local"]=cortado;
                norma["consultas"]!.AsArray().Add(consulta);
                consultadas[chave]=true;
                return true;
            }
            if(fontes.Count==0) lacunas.Add("Catálogo de fontes do grupo não confirmado.");
            foreach(var c in (plano["consultas"] as JsonArray ?? []).OfType<JsonObject>().Take(MaximoDeConsultas))
            {
                var id=Texto(c["norma"])??"";
                var termo=Texto(c["busca"])??"";
                if(!await Executar(id,Texto(c["tipo"])??"",termo))
                {
                    if (!Chave.IsMatch(id) || !fontes.ContainsKey(id))
                        lacunas.Add("Consulta fora do catálogo do grupo.");
                    else if(!invalidadas.Contains(id) && !erroTecnico.Contains(id))
                    {
                        if(Texto(c["alternativa"]) is string alternativa) alternativas.Add((id,alternativa));
                        else lacunas.Add(id+" sem trecho confirmado para a consulta.");
                    }
                }
            }
            foreach(var (id,termo) in alternativas)
                if (!invalidadas.Contains(id) && !erroTecnico.Contains(id) && !await Executar(id,"termo",termo) && !erroTecnico.Contains(id)) lacunas.Add(id+" sem trecho confirmado para a busca solicitada.");
            if (evidencias.Count==0) lacunas.Add("Sem dispositivo complementar confirmado. Não use a falta de consulta como falha do projeto.");
            retorno["fontes"]=evidencias;
            retorno["lacunas"]=lacunas;
            retorno["chamadas"]=chamadas;
            return retorno;
        }
    }
}
