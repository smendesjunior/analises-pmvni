using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    // Só controla a volta ao responsável. Os marcos do conferidor continuam
    // controlando o que precisa passar pelo auditor, inclusive nova redação.
    internal sealed class DevolucoesPorOrigem
    {
        internal sealed record Pedido(string Id,int Grupo,int Vez,string[] Antes);

        readonly string execucao;
        readonly string entrada;
        readonly JsonObject inventario;
        readonly Dictionary<string,JsonObject> paginas;
        readonly JsonObject antigos;
        readonly JsonObject itens;
        internal bool Migrado { get; private set; }

        static InvalidDataException Invalido()=>new("Não foi possível identificar as devoluções já atendidas nesta entrada.");

        internal static void AtualizarLimites(IDictionary<string,int> tentativas,IReadOnlySet<string> novas,
            JsonObject antes,JsonObject estado)
        {
            // provas[id] inclui a própria redação da auditoria. Uma alteração
            // apenas ali não renova o orçamento de releitura do item.
            foreach (var id in novas) tentativas.Remove(id);
            if (estado["versao"]?["alterados"] is not JsonArray alterados ||
                antes["itens_forma"] is not JsonObject anterior ||
                estado["marcos"]?["itens_forma"] is not JsonObject atual) return;
            foreach (var id in alterados.Select(TextoProva).OfType<string>())
                if (HashDoMonitorValido(TextoProva(anterior[id])) && HashDoMonitorValido(TextoProva(atual[id])) &&
                    TextoProva(anterior[id])!=TextoProva(atual[id])) tentativas.Remove(id);
        }

        internal DevolucoesPorOrigem(JsonObject recibo,string execucao,string entrada,JsonObject? inventario)
        {
            this.execucao=execucao;
            this.entrada=entrada.ToLowerInvariant();
            if (TextoProva(recibo["id_execucao"])!=execucao || !HashDoMonitorValido(this.entrada) ||
                inventario?["paginas"] is not JsonArray || TextoProva(inventario["id_execucao"])!=execucao)
                throw Invalido();
            this.inventario=inventario;
            paginas=ProvasPorSecao.Paginas(inventario);
            antigos=recibo["itens"] as JsonObject ?? throw Invalido();
            static JsonObject Pasta(JsonObject pai,string nome)
            {
                if (!pai.ContainsKey(nome)) pai[nome]=new JsonObject();
                return pai[nome] as JsonObject ?? throw Invalido();
            }
            itens=Pasta(Pasta(recibo,"origens_por_entrada"),this.entrada);
        }

        internal Pedido? Planejar(JsonObject? matriz,int grupo,string id)
        {
            if (!IdentificadorDoLote(id) || grupo is <1 or >15) throw Invalido();
            if (!itens.ContainsKey(id))
            {
                var primeiro=new Pedido(id,grupo,1,Fontes(matriz,grupo,id));
                if (!antigos.ContainsKey(id)) return primeiro;
                // O formato anterior misturava textos do grupo e do auditor na
                // assinatura. Sem uma origem anterior recuperável, usar o estado
                // atual como base. A migração em si não autoriza outra chamada.
                var partes=TextoProva(antigos[id])?.ToLowerInvariant().Split('.');
                if (partes is not {Length:3} || !partes.All(HashDoMonitorValido)) throw Invalido();
                if (partes[0]!=entrada) return primeiro;
                Guardar(primeiro,primeiro.Antes);
                itens[id]!["migracao"]="recibo_anterior_sem_contagem";
                Migrado=true;
                return null;
            }
            if (itens[id] is not JsonObject registro || InventarioVisual.Inteiro(registro["grupo"])!=grupo ||
                InventarioVisual.Inteiro(registro["atendimentos"])!=1) return null;
            if (registro["antes"] is not JsonArray antes || registro["depois"] is not JsonArray depois ||
                !antes.Concat(depois).All(k=>HashDoMonitorValido(TextoProva(k)))) throw Invalido();
            var atuais=Fontes(matriz,grupo,id);
            // Uma prova obtida na própria primeira revisão também pode justificar
            // uma segunda, se continuar vinculada ao ID e persistir a ressalva.
            return atuais.Except(antes.Select(TextoProva)).Any() ? new Pedido(id,grupo,2,atuais) : null;
        }

        // O registro e o atendimento são coisas diferentes. Exigir resposta
        // selada da seção e uma única linha do mesmo ID na matriz confirmada.
        internal void ConfirmarGrupo(int grupo,IEnumerable<Pedido> pedidos,JsonObject matriz,
            IReadOnlySet<string> respondidos,ISet<string> novas,Action salvar)
        {
            if(TextoProva(matriz["id_execucao"])!=execucao || matriz["grupos"] is not JsonArray grupos) throw Invalido();
            var donos=grupos.OfType<JsonObject>().Where(g=>InventarioVisual.Inteiro(g["id"])==grupo).Take(2).ToArray();
            if(donos.Length!=1 || TextoProva(donos[0]["id_execucao"])!=execucao ||
                donos[0]["achados"] is not JsonArray itensDaFicha) throw Invalido();
            var presentes=itensDaFicha.OfType<JsonObject>().GroupBy(i=>TextoProva(i["id"]))
                .Where(g=>g.Count()==1 && InventarioVisual.Inteiro(g.First()["secao"]) is >=1 and <=28)
                .Select(g=>g.Key).OfType<string>().ToHashSet(StringComparer.Ordinal);
            var mudou=false;
            foreach(var pedido in pedidos.Where(p=>p.Grupo==grupo).DistinctBy(p=>p.Id,StringComparer.Ordinal))
            {
                if(!respondidos.Contains(pedido.Id) || !presentes.Contains(pedido.Id)) continue;
                if(Registrar(pedido,matriz,true)) novas.Add(pedido.Id);
                mudou=true;
            }
            if(mudou) salvar();
        }

        // Só uma ficha confirmada no registro da frente atende a devolução.
        // Não é um visto. O retorno indica acréscimo de origem, nunca aprovação.
        internal bool Registrar(Pedido pedido,JsonObject? matriz,bool atendido)
        {
            if (!atendido) return false;
            var anterior=itens[pedido.Id] as JsonObject;
            if (pedido.Vez==1 ? itens.ContainsKey(pedido.Id) : pedido.Vez!=2 ||
                InventarioVisual.Inteiro(anterior?["atendimentos"])!=1 ||
                InventarioVisual.Inteiro(anterior?["grupo"])!=pedido.Grupo) throw Invalido();
            var depois=Fontes(matriz,pedido.Grupo,pedido.Id);
            Guardar(pedido,depois);
            return depois.Except(pedido.Antes).Any();
        }

        void Guardar(Pedido pedido,string[] depois)
        {
            itens[pedido.Id]=new JsonObject { ["grupo"]=pedido.Grupo,["atendimentos"]=pedido.Vez,
                ["antes"]=JsonSerializer.SerializeToNode(pedido.Antes),["depois"]=JsonSerializer.SerializeToNode(depois) };
        }

        static string Local(JsonObject fonte)=>string.Join(" ",(TextoProva(fonte["local"])??"")
            .Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)).Normalize().ToUpperInvariant();

        // As conclusões extras recebem a fonte da prova da seção, sem lista OF.
        // Só a referência exata autoriza usar a origem correspondente.
        static bool MesmaFonte(JsonObject? a,JsonObject b)=>a!=null &&
            TextoProva(a["arquivo"])==TextoProva(b["arquivo"]) &&
            InventarioVisual.Inteiro(a["pagina"])==InventarioVisual.Inteiro(b["pagina"]) &&
            Local(a)==Local(b) && TextoProva(a["recorte"])==TextoProva(b["recorte"]);

        string[] Fontes(JsonObject? matriz,int grupo,string id)
        {
            if (TextoProva(matriz?["id_execucao"])!=execucao || matriz?["grupos"] is not JsonArray grupos ||
                matriz["evidencias"] is not JsonObject provas) return [];
            var donos=grupos.OfType<JsonObject>().Where(g=>InventarioVisual.Inteiro(g["id"])==grupo).Take(2).ToArray();
            if (donos.Length!=1 || TextoProva(donos[0]["id_execucao"])!=execucao ||
                donos[0]["achados"] is not JsonArray achados || donos[0]["evidencias_usadas"] is not JsonArray usadas) return [];
            var linhas=achados.OfType<JsonObject>().Where(a=>TextoProva(a["id"])==id).Take(2).ToArray();
            if (linhas.Length!=1 || InventarioVisual.Inteiro(linhas[0]["secao"]) is <1 or >28) return [];
            var linha=linhas[0];
            var secao=InventarioVisual.Inteiro(linha["secao"]);
            var secoes=(donos[0]["secoes"] as JsonArray)?.OfType<JsonObject>()
                .Where(s=>InventarioVisual.Inteiro(s["numero"])==secao).Take(2).ToArray();
            if (secoes is not {Length:1} || secoes[0]["provas"] is not JsonArray daSecao) return [];
            // OF-LACUNAS é extra da seção 28 e também usa uma chave E da seção.
            var of=id.StartsWith("OF-",StringComparison.Ordinal) && !(id=="OF-LACUNAS" && grupo==15 && secao==28);
            var citadas=of ? linha["provas"] as JsonArray : daSecao;
            if (citadas==null) return [];
            var origens=new HashSet<string>(StringComparer.Ordinal);
            var encontrouExtra=false;
            foreach (var chave in citadas.Select(TextoProva).OfType<string>().Distinct(StringComparer.Ordinal))
            {
                if (!usadas.Any(u=>TextoProva(u)==chave) || !daSecao.Any(u=>TextoProva(u)==chave) ||
                    provas[chave] is not JsonObject prova ||
                    InventarioVisual.Inteiro(prova["grupo"])!=grupo || prova["fonte"] is not JsonObject fonte ||
                    prova["origem_ia"] is not JsonObject origem ||
                    (of ? TextoProva(prova["ocorrencia"])!=id : !MesmaFonte(linha["fonte"] as JsonObject,fonte))) continue;
                if (of) SomarFonte(origens,fonte,origem);
                else
                {
                    // Mais de uma chave E pode descrever a mesma referência.
                    // Sem a chave OF própria, só o suporte comum é inequívoco.
                    var candidata=new HashSet<string>(StringComparer.Ordinal);
                    SomarFonte(candidata,fonte,origem);
                    if (encontrouExtra) origens.IntersectWith(candidata);
                    else origens=candidata;
                    encontrouExtra=true;
                }
            }
            return origens.Order(StringComparer.Ordinal).ToArray();
        }

        // A matriz registrada já vinculou a peça e as regiões ao inventário.
        // Não usar o ID da prova (inclui a sessão), caminho de saída, legenda
        // do PNG, frase da IA ou ordem em que as fontes foram relacionadas.
        void SomarFonte(HashSet<string> origens,JsonObject fonte,JsonObject origem)
        {
            static string Hash(params object[] v)=>HashDoMonitor(JsonSerializer.SerializeToUtf8Bytes(v));
            var pdf=TextoProva(fonte["sha256"])?.ToLowerInvariant();
            var pagina=InventarioVisual.Inteiro(fonte["pagina"]);
            if (pagina<=0 || TextoProva(fonte["arquivo"])==null || !HashDoMonitorValido(pdf) ||
                pdf!=TextoProva(origem["sha256_pdf"])?.ToLowerInvariant() ||
                !paginas.TryGetValue(TextoProva(origem["pagina"])??"",out var folha) ||
                InventarioVisual.Inteiro(folha["pagina"])!=pagina || pdf!=TextoProva(folha["sha256"])?.ToLowerInvariant() ||
                TextoProva(origem["sessao_pagina"])!=TextoProva(folha["id_sessao"])) return;
            var png=TextoProva(origem["sha256_png"])?.ToLowerInvariant();
            if (TextoProva(fonte["recorte"])!=null || png!=null || origem["caixa"]!=null)
            {
                if (TextoProva(fonte["recorte"])==null || !HashDoMonitorValido(png) ||
                    origem["caixa"] is not JsonArray {Count:4} caixa) return;
                var area=caixa.Select(InventarioVisual.Inteiro).ToArray();
                if (area[0]<0 || area[1]<0 || area[2]<=0 || area[3]<=0 ||
                    area.Any(v=>v>1000) || area[0]+area[2]>1000 || area[1]+area[3]>1000) return;
                origens.Add(Hash(pdf!,pagina,png!,area));
            }
            else
            {
                var local=Local(fonte);
                if (local.Length==0 || !ProvasPorSecao.AdmiteTrecho(folha,inventario)) return;
                origens.Add(Hash(pdf!,pagina,local));
            }
            origens.Add(Hash("pagina",pdf!,pagina));
            // paginas_examinadas documenta o alcance da busca. Só a referência
            // concreta desta prova autoriza gastar outra devolução do item.
        }
    }
}
