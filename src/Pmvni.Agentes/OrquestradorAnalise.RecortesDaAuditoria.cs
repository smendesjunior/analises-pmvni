using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    internal static JsonArray RecortesAtuaisDaAuditoria(JsonArray itens,string pasta,List<string> imagens)
    {
        // O dossiê conserva o relato anterior. Ele não é fonte para anexação
        // automática em outra rodada, mesmo se o PNG antigo ainda for íntegro.
        var atuais=new JsonArray();
        foreach (var item in itens.OfType<JsonObject>())
            atuais.Add(new JsonObject { ["id"]=TextoProva(item["id"]), ["recorte"]=TextoProva(item["recorte"]),
                ["fontes"]=item["fontes"]?.DeepClone() });
        return AnexarRecortesDaAuditoria(atuais,pasta,imagens);
    }

    internal static JsonArray RecortesDeProvaDaAuditoria(JsonArray itens, JsonObject? matriz, string execucao,
        string pasta, List<string> imagens, JsonArray diretos, CancellationToken ct)
    {
        var apoio=new JsonArray();
        if (TextoProva(matriz?["id_execucao"])!=execucao || matriz?["grupos"] is not JsonArray grupos ||
            matriz["evidencias"] is not JsonObject provas) return apoio;
        foreach (var item in itens.OfType<JsonObject>())
        {
            ct.ThrowIfCancellationRequested();
            var id=TextoProva(item["id"]);
            var numero=InventarioVisual.Inteiro(item["grupo"]);
            var secao=InventarioVisual.Inteiro(item["secao"]);
            if (id==null || numero is <1 or >15 || secao is <1 or >28 ||
                diretos.OfType<JsonObject>().Any(no=>TextoProva(no["id"])==id)) continue;
            var donos=grupos.OfType<JsonObject>().Where(g=>InventarioVisual.Inteiro(g["id"])==numero).Take(2).ToArray();
            if (donos.Length!=1 || TextoProva(donos[0]["id_execucao"])!=execucao ||
                donos[0]["achados"] is not JsonArray achados || donos[0]["evidencias_usadas"] is not JsonArray usadas) continue;
            var linhas=achados.OfType<JsonObject>().Where(a=>TextoProva(a["id"])==id).Take(2).ToArray();
            if (linhas.Length!=1 || InventarioVisual.Inteiro(linhas[0]["secao"])!=secao ||
                linhas[0]["provas"] is not JsonArray ids) continue;

            // Só provas explicitamente vinculadas ao achado. Uma imagem de outra
            // página pode auxiliar a busca, sem substituir a fonte textual do ID.
            var candidatas=new List<(string Chave,string Arquivo,int Pagina,string Imagem,string Sha,int Ordem)>();
            foreach (var chave in ids.Select(TextoProva).OfType<string>().Distinct(StringComparer.Ordinal))
            {
                if (!usadas.Any(p=>TextoProva(p)==chave) || provas[chave] is not JsonObject prova ||
                    InventarioVisual.Inteiro(prova["grupo"])!=numero || TextoProva(prova["ocorrencia"])!=id ||
                    prova["fonte"] is not JsonObject fonte || prova["origem_ia"] is not JsonObject origem ||
                    TextoProva(fonte["arquivo"]) is not { } arquivo || TextoProva(fonte["recorte"]) is not { } imagem ||
                    TextoProva(fonte["sha256"]) is not { } pdf || !HashDoMonitorValido(pdf.ToLowerInvariant()) ||
                    !string.Equals(pdf,TextoProva(origem["sha256_pdf"]),StringComparison.OrdinalIgnoreCase) ||
                    TextoProva(origem["sha256_png"]) is not { } png || !HashDoMonitorValido(png.ToLowerInvariant())) continue;
                var pagina=InventarioVisual.Inteiro(fonte["pagina"]);
                if (pagina<=0) continue;
                var correspondentes=(item["fontes"] as JsonArray ?? []).OfType<JsonObject>()
                    .Where(f=>TextoProva(f["arquivo"])==arquivo).ToArray();
                // Comparar com o PDF da fonte, não apenas com o próprio recorte.
                // Em versões anteriores do kit o item não trazia essa assinatura.
                if (correspondentes.Any(f=>f.ContainsKey("sha256") &&
                    !string.Equals(TextoProva(f["sha256"]),pdf,StringComparison.OrdinalIgnoreCase))) continue;
                var ordem=correspondentes.Any(f=>InventarioVisual.Inteiro(f["pagina"])==pagina) ? 0 :
                    correspondentes.Length>0 ? 1 : 2;
                candidatas.Add((chave,arquivo,pagina,imagem,png,ordem));
            }
            foreach (var prova in candidatas.OrderBy(p=>p.Ordem))
            {
                var pos=imagens.FindIndex(img=>img.Equals(prova.Imagem,StringComparison.OrdinalIgnoreCase));
                if (pos<0 && imagens.Count>=6) continue;
                try
                {
                    if (!ConferirVista(prova.Imagem,pasta,ct:ct).Equals(prova.Sha,StringComparison.OrdinalIgnoreCase))
                        continue;
                }
                catch (Exception e) when (FalhaTratavelDaFila(e)) { continue; }
                if (pos<0)
                {
                    pos=imagens.Count;
                    imagens.Add(prova.Imagem);
                }
                apoio.Add(new JsonObject { ["id"]=id,["prova"]=prova.Chave,["imagem"]=pos+1,
                    ["arquivo"]=prova.Arquivo,["pagina"]=prova.Pagina,["mesma_pagina"]=prova.Ordem==0 });
                break;
            }
        }
        return apoio;
    }
}
