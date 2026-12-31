using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    internal sealed partial class AtendimentoPorSecao
    {
        JsonObject catalogoDeFontes=new();
        Dictionary<string,AlvoDaLeitura> candidatas=new(StringComparer.Ordinal);
        string? versaoDaBusca;
        int vistasForaDoIndice;
        int fontesIndisponiveis;
        JsonObject? escolha;
        readonly Dictionary<int,JsonObject> consultasDaSecao=new();
        readonly Dictionary<int,JsonArray> recibosDaSecao=new();

        async Task AbrirBusca()
        {
            if (n==15) return; // consolidação usa as verificações de origem
            if (n==13)
            {
                var todas=FontesDaSecao.Vistas(f.Inventario,int.MaxValue);
                var indicadas=VistasDoInventario(f.Inventario,n,1000).Select(v=>v.Chave).ToHashSet(StringComparer.Ordinal);
                candidatas=todas.OrderBy(p=>!indicadas.Contains(p.Value.Chave)).Take(160)
                    .ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
                vistasForaDoIndice=todas.Count-candidatas.Count;
            }
            try
            {
                var caminho=Path.Combine(f.Plugin,"references","grupos.json");
                if (File.Exists(caminho) && new FileInfo(caminho).LinkTarget==null &&
                    JsonNode.Parse(LerJsonChatGpt(caminho),documentOptions:LeituraSemRepeticao) is JsonArray grupos)
                {
                    catalogoDeFontes=FontesDaSecao.Catalogo(grupos,await f.Script("consultar-norma.mjs",["--catalogo"]),n);
                    var previstas=grupos.OfType<JsonObject>().FirstOrDefault(g=>InventarioVisual.Inteiro(g["id"])==n)?["normas"] as JsonArray;
                    fontesIndisponiveis=Math.Max(0,(previstas?.Count??0)-catalogoDeFontes.Count);
                    if (fontesIndisponiveis>0) f.Avisar($"G{n} · {fontesIndisponiveis} fontes não confirmadas no catálogo.");
                }
            }
            catch(Exception e) when (FontesDaSecao.FalhaDeFonte(e))
            { f.Avisar($"G{n} · catálogo complementar indisponível. Mantidas as consultas por dispositivo."); }
            if(catalogoDeFontes.Count==0 && candidatas.Count==0) return;
            versaoDaBusca=InventarioVisual.Hash(new JsonObject { ["base"]=versao, ["fontes"]=catalogoDeFontes.DeepClone(),
                ["vistas"]=new JsonArray(candidatas.Values.Select(a=>(JsonNode)a.Chave).ToArray()),
                ["teto"]=f.Teto,["versao"]=1 });
            if (sessao!=null && registro["busca_da_secao"] is JsonObject salva &&
                IntegridadeDaEtapa(salva,versaoDaBusca,sessao))
                escolha=salva["resposta"]!.DeepClone().AsObject();
        }

        string PedirBusca(ref JsonObject esquema)
        {
            var campos=esquema["properties"]!.DeepClone().AsObject();
            campos["consultar_kit"]=FontesDaSecao.Esquema(catalogoDeFontes,candidatas,f.Secoes);
            esquema=ProvasPorSecao.Campos(campos);
            var b=new StringBuilder();
            b.AppendLine().AppendLine("No campo consultar_kit escolha as consultas para a etapa de comparação. Não decida ainda se há infração.");
            if (fontesIndisponiveis>0) b.AppendLine($"{fontesIndisponiveis} fontes não confirmadas no catálogo. Registre a limitação se pertinente.");
            if (catalogoDeFontes.Count>0)
            {
                var prescritas=f.Ocorrencias.OfType<JsonObject>().Where(o=>InventarioVisual.Inteiro(o["grupo_dono"])==n)
                    .SelectMany(o=>(o["normas"] as JsonArray ?? []).Select(TextoProva)).OfType<string>().Distinct();
                b.AppendLine("Fontes deste grupo — "+catalogoDeFontes.ToJsonString());
                b.AppendLine("Dispositivos já previstos — "+string.Join(", ",prescritas));
                foreach(var s in f.Secoes)
                    b.AppendLine(s.ToString(CultureInfo.InvariantCulture)+" · "+capitulos[s].Split('\n')[0].Trim());
                b.AppendLine("Peça só o que ainda falta. Até quatro consultas no grupo, com a seção correspondente. Em tipo termo, use de 2 a 64 caracteres de uma expressão literal do assunto ou art. seguido do número. Em tipo item, use a numeração pontuada da norma. Em alternativa indique um termo diferente caso a primeira pesquisa falhe, ou deixe vazio. Não peça números pessoais ou nomes.");
                b.AppendLine("Confira a destinação concreta, as regras do uso específico, exceções e notas das tabelas antes de aplicar limites gerais. Se os dispositivos previstos bastam use [].");
                if (n==13) b.AppendLine("Para a seção 22, selecione as fontes e os termos de enquadramento e medidas pertinentes ao uso, à altura e aos riscos efetivamente identificados. Não há dispositivo pré-selecionado nesta seção.");
            }
            if (candidatas.Count>0)
            {
                b.AppendLine($"Escolha em vistas até {f.Teto} códigos V para a leitura visual. Considere plantas, rotas, escadas, cortes e alturas da proposta. Não tome a versão indefinida por atual. Se não houver vista pertinente use [].");
                if(vistasForaDoIndice>0) b.AppendLine($"Índice parcial. Há {vistasForaDoIndice} regiões adicionais fora desta lista. Se necessário peça uma nova caixa na página.");
                foreach(var (id,a) in candidatas)
                {
                    var p=FormattableString.Invariant($"P{a.Pagina.Peca}_{a.Pagina.Pagina}");
                    b.AppendLine($"{id} · {p} · {paginas[p]["versao"]} · {a.Pagina.Tipo} · {Resumir(a.Nome,44)}");
                }
            }
            return b.ToString();
        }

        async Task PedirVistasSemTexto()
        {
            var esquema=ProvasPorSecao.Campos(new JsonObject());
            var texto=PedirBusca(ref esquema);
            var dados=await Perguntar(pedido+"\nA paginação do texto é incerta. Escolha as vistas no índice da IA. "+
                "A seleção serve só para abrir imagens. Não use o índice como prova."+texto,esquema);
            GuardarBusca(dados);
            Gravar();
        }

        void GuardarBusca(JsonObject dados)
        {
            if (versaoDaBusca==null || dados["consultar_kit"] is not JsonObject plano) return;
            escolha=plano.DeepClone().AsObject();
            if(plano["vistas"] is JsonArray vistas && vistas.Count>f.Teto)
                f.Avisar($"G{n} · a escolha excedeu {f.Teto} vistas. Serão examinadas as primeiras regiões elegíveis.");
            registro["busca_da_secao"]=RegistroDe(versaoDaBusca,escolha);
        }

        async Task<JsonObject> Consultas(int secao,string[] ids)
        {
            if(consultasDaSecao.TryGetValue(secao,out var anterior)) return anterior;
            // Sem referência própria, não importar os dispositivos de outra seção do grupo.
            var origens=new OrigensNormativas();
            async Task<JsonObject> Consultar(string nome,string[] argumentos)
            {
                var resposta=await f.Script(nome,argumentos);
                origens.Anotar(resposta);
                return resposta;
            }
            var pacote=await NormasDaFilaAsync(f.Ocorrencias,ids.Length==0 ? [] : [n],ids,Consultar,porSecao:true);
            var chave=secao.ToString(CultureInfo.InvariantCulture);
            var pedidosDoGrupo=(escolha?["consultas"] as JsonArray ?? []).OfType<JsonObject>()
                .Where(o=>f.Secoes.Any(s=>TextoProva(o["secao"])==s.ToString(CultureInfo.InvariantCulture)))
                .DistinctBy(o=>string.Join("|",new[]{"secao","norma","tipo","busca"}.Select(k=>TextoProva(o[k])?.Trim())),StringComparer.OrdinalIgnoreCase).ToArray();
            var pedidos=pedidosDoGrupo.Take(FontesDaSecao.MaximoDeConsultas).Where(o=>TextoProva(o["secao"])==chave).ToArray();
            int omitidas=pedidosDoGrupo.Count(o=>TextoProva(o["secao"])==chave)-pedidos.Length;
            if (omitidas>0) pacote["limite_complementar"]=$"{omitidas} consultas adicionais ficaram fora do limite do grupo.";
            if (pedidos.Length>0 || n==13)
            {
                var plano=new JsonObject { ["consultas"]=new JsonArray(pedidos.Select(o=>o.DeepClone()).ToArray()) };
                var complemento=await FontesDaSecao.Consultar(plano,catalogoDeFontes,Consultar);
                FontesDaSecao.Unir(pacote,complemento,consultasDaSecao.Values);
                var quantidade=complemento["fontes"]!.AsObject().Count;
                f.Avisar($"G{n} · seção {secao} · {quantidade} fontes adicionais conferidas no kit.");
            }
            else FontesDaSecao.Unir(pacote,null,consultasDaSecao.Values);
            recibosDaSecao[secao]=origens.Recibos(secao,pacote);
            consultasDaSecao[secao]=pacote;
            return pacote;
        }
    }

    internal static string VersaoDasConsultas(JsonObject pacote)
    {
        // "cache" e "conferida" têm o mesmo conteúdo só quando todos os demais
        // dados, inclusive SHA do PDF, vigência, licença e trechos, são iguais.
        var dados=pacote.DeepClone().AsObject();
        dados.Remove("consultas");
        if(dados["pesquisa_da_ia"] is JsonObject pesquisa) pesquisa.Remove("chamadas");
        foreach(var par in dados["normas"] as JsonObject ?? [])
            if (par.Value is JsonObject fonte && TextoProva(fonte["integridade"])=="cache" &&
                HashDoMonitorValido(TextoProva(fonte["sha256"]))) fonte["integridade"]="conferida";
        return InventarioVisual.Hash(dados);
    }
}
