using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

// Os números da coleta alimentam apenas a estimativa de trabalho. Não conferem
// um grupo, não liberam a auditoria e não alteram o estado de um item.
internal readonly record struct ColetaDoMonitor(int Paginas, int Total, int RespostasNovas)
{
    internal int RegioesLidas { get; init; }
    internal double AvancoVisual { get; init; }
    internal bool EmAtualizacao { get; init; }
}

public sealed partial class OrquestradorAnalise
{
    internal static string BaseDaLeituraPorSecao(string execucao,int grupo,PerfilDoPlugin perfil,
        JsonObject entrada,JsonObject inventario) =>
        BaseDaLeituraPorSecao(execucao,grupo,perfil,InventarioVisual.Hash(entrada),InventarioVisual.Hash(inventario));

    static string BaseDaLeituraPorSecao(string execucao,int grupo,PerfilDoPlugin perfil,
        string manifesto,string mapa) =>
        InventarioVisual.Hash(new JsonObject {["execucao"]=execucao,["grupo"]=grupo,["modelo"]=perfil.Modelo,
            ["esforco"]=perfil.Esforco,["manifesto"]=manifesto,["inventario"]=mapa });

    static ColetaDoMonitor LerColetaDoMonitor(string pasta,string? registro,string? execucao,
        IReadOnlyList<RodadaDoMonitorChatGpt> rodadas)
    {
        if (string.IsNullOrWhiteSpace(execucao) || rodadas.Count!=15 || rodadas.All(r=>r.Confirmada) ||
            rodadas.Any(r=>r.Reaberta||r.Ambigua)) return default;
        try
        {
            static JsonObject? Ler(string pasta,string nome)
            {
                var arquivo=new FileInfo(Path.Combine(pasta,nome));
                if (!arquivo.Exists || arquivo.LinkTarget!=null || arquivo.Length>64*1024*1024) return null;
                return JsonNode.Parse(LerJsonChatGpt(arquivo.FullName),documentOptions:LeituraSemRepeticao) as JsonObject;
            }
            var g1=rodadas[0].Perfil;
            if (rodadas.Any(r=>r.Perfil.Modelo!=g1.Modelo) ||
                Ler(pasta,"entrada-editor.json") is not JsonObject entrada ||
                !JsonNode.DeepEquals(entrada["leitura_por_secao_ia"],JsonValue.Create(true)) ||
                !JsonNode.DeepEquals(entrada["leitura_dirigida_ia"],JsonValue.Create(true)) ||
                Ler(pasta,"inventario-vistas-ia.json") is not JsonObject mapa ||
                TextoProva(mapa["id_execucao"])!=execucao || TextoProva(mapa["modelo"])!=g1.Modelo ||
                mapa["esforco"]!=null && TextoProva(mapa["esforco"])!=g1.Esforco ||
                mapa["paginas"] is not JsonArray {Count:>0} paginas) return default;
            var origem=registro??pasta;
            if(new DirectoryInfo(origem).LinkTarget!=null || new FileInfo(Path.Combine(origem,"inventariadores-ia.json")).LinkTarget!=null ||
                Ler(origem,"sessoes-editor.json") is not JsonObject registroDasSessoes) return default;
            var folhas=PecasDoInventario(entrada,mapa);
            InventarioVisual.ConferirSessoesDoRegistro(registroDasSessoes,execucao,g1.Modelo,paginas,g1.Esforco);
            int lidas=paginas.Count(p=>TextoProva(p?["leitura"])=="ia");
            if (lidas==0) return default;
            var inicio=new ColetaDoMonitor(lidas,folhas.Count,0);
            if (lidas!=folhas.Count || registro is null ||
                folhas.Any(p=>!JsonNode.DeepEquals(p?["paginacao_incerta"],JsonValue.Create(false)))) return inicio;
            var recibo=SepararRecibosDoGrupo(origem,execucao,registroDasSessoes);
            if (recibo==null) return default;
            string? hashEntrada=null,hashMapa=null;
            int novas=0,lidasNosGrupos=0;
            double visual=0;
            foreach (var r in rodadas.Where(r=>!r.Confirmada))
            {
                var g=r.Grupos[0];
                var perfil=new PerfilDoPlugin(r.Perfil.Modelo,r.Perfil.Esforco);
                var id=UltimaSessaoDoGrupo(recibo,execucao,g.Id,perfil);
                if (id==null || Ler(origem,$"secoes-ia-{g.Id:00}.json") is not JsonObject salvo ||
                    TextoProva(salvo["id_execucao"])!=execucao || TextoProva(salvo["sessao"])!=id ||
                    InventarioVisual.Inteiro(salvo["grupo"])!=g.Id ||
                    TextoProva(salvo["modelo"])!=perfil.Modelo || TextoProva(salvo["esforco"])!=perfil.Esforco ||
                    salvo["secoes"] is not JsonObject secoes ||
                    TextoProva(salvo["base"]) is not string versao || versao!=BaseDaLeituraPorSecao(execucao,g.Id,perfil,
                        hashEntrada??=InventarioVisual.Hash(entrada),hashMapa??=InventarioVisual.Hash(mapa))) continue;
                var anteriores=novas;
                foreach (var passo in r.Plano.Where(p=>p.Estado!="concluida"))
                {
                    var chave=passo.Secao.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (secoes[chave] is JsonObject etapa && TextoProva(etapa["entrada"]) is string assinatura &&
                        HashDoMonitorValido(assinatura) && AtendimentoPorSecao.IntegridadeDaEtapa(etapa,assinatura,id) &&
                        etapa["resposta"]?["por_secao"] is JsonObject {Count:1} respostas &&
                        respostas[chave] is JsonObject linha && InventarioVisual.Inteiro(linha["numero"])==passo.Secao &&
                        ProvasPorSecao.Texto(linha["evidencia"])!=null && ProvasPorSecao.Texto(linha["exame"]) is
                            "concluido" or "com_lacunas" or "sem_vista" or "inaplicavel")
                        novas++;
                }
                // Cada grupo em leitura ocupa apenas parte da primeira seção ainda sem resposta.
                // Quando a resposta chega, substitui a fração. Nunca somar as duas.
                if (novas==anteriores && r.Realizadas==0 && r.Plano.Count>0 &&
                    RegioesDoMonitor(salvo,versao,id,execucao,g.Id,perfil.Modelo,mapa) is { Lidas: >0 } medicao)
                {
                    lidasNosGrupos+=medicao.Lidas;
                    visual+=(double)medicao.Lidas/(medicao.Planejadas+1);
                }
            }
            return inicio with { RespostasNovas=novas, RegioesLidas=lidasNosGrupos, AvancoVisual=visual };
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return new ColetaDoMonitor { EmAtualizacao=true };
        }
        catch(Exception e) when(FalhaNaLeituraDoMonitor(e)||e is InvalidDataException or OverflowException or FormatException)
        {
            // Uma gravação em curso não apaga o progresso registrado na matriz.
            return default;
        }
    }
    static (int Lidas,int Planejadas) RegioesDoMonitor(JsonObject registro,string versao,string sessao,
        string execucao,int grupo,string modelo,JsonObject mapa)
    {
        if (registro["leitura"] is not JsonObject leitura ||
            !AtendimentoPorSecao.IntegridadeDaEtapa(leitura,versao,sessao) ||
            leitura["resposta"] is not JsonObject resposta || TextoProva(resposta["entrada"])!=versao ||
            TextoProva(resposta["id_execucao"])!=execucao || TextoProva(resposta["modelo"])!=modelo ||
            InventarioVisual.Inteiro(resposta["grupo"])!=grupo || TextoProva(resposta["sessao"])!=sessao ||
            resposta["regioes"] is not JsonArray {Count:>0} regioes) return default;
        var alvos=VistasDoInventario(mapa,grupo,1000);
        if (alvos.Length==0) return default;
        var imagens=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usadas=new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in regioes.OfType<JsonObject>())
        {
            if (TextoProva(r["sessao"])!=sessao || TextoProva(r["estado"]) is not ("lida" or "parcial") ||
                ProvasPorSecao.Texto(r["indicacao"])==null ||
                TextoProva(r["estado"])=="parcial" && ProvasPorSecao.Texto(r["limitacao"])==null ||
                TextoProva(r["hash_png"]) is not string hash || !HashDoMonitorValido(hash) ||
                r["caixa"] is not JsonArray {Count:4} caixa) continue;
            int peca=InventarioVisual.Inteiro(r["peca"]), pagina=InventarioVisual.Inteiro(r["pagina"]);
            int dpi=InventarioVisual.Inteiro(r["dpi"]);
            var posicao=caixa.Select(InventarioVisual.Inteiro).ToArray();
            var alvo=alvos.FirstOrDefault(a=>a.Pagina.Peca==peca && a.Pagina.Pagina==pagina && a.Dpi==dpi &&
                a.Caixa.AsSpan().SequenceEqual(posicao));
            if (alvo!=null && imagens.Add(hash)) usadas.Add(alvo.Chave);
        }
        return (usadas.Count,alvos.Length);
    }
}
