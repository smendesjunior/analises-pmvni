using System.Text.Json;
using System.Text.RegularExpressions;
using Pmvni.Agentes;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // Usa o mesmo contrato de consulta do kit. A busca por assunto é só um índice.
    // Trechos enviados à IA vêm da segunda chamada, com o id e a integridade verificados.
    async Task<List<FontePrancha>> ConsultarKitPdfAsync(string pedido,Pecas pecas,CancellationToken ct)
    {
        var kit=ajustes.PastaKitEfetiva;
        var script=Path.Combine(kit,"01 - PLUGINS","plugins","analise-chatgpt","skills","analise-chatgpt","scripts","consultar-norma.mjs");
        if (pecas.Node is null || !File.Exists(script)) throw new InvalidOperationException("Para consultar a legislação, confira o Node e o kit PMVNI em Ajustes.");
        async Task<JsonElement> Consultar(string modo,string termo)
        {
            var (codigo,saida,_)=await ExecucaoProcesso.RodarSeparadoAsync(pecas.Node,[script,"--kit",kit,modo,termo],
                Path.GetDirectoryName(script)!,_=>{},TimeSpan.FromSeconds(40),ct);
            if(codigo!=0)throw new InvalidOperationException("Não foi possível consultar o catálogo legislativo do kit.");
            using var d=JsonDocument.Parse(saida);
            return d.RootElement.Clone();
        }
        var palavras=Regex.Matches(pedido.ToLowerInvariant(),@"[\p{L}]{4,}").Select(m=>m.Value).Distinct().ToList();
        string[] termos=["rampa","escada","patamar","corrimão","afastamento","recuo","calçada","passeio","permeabilidade",
            "ocupação","aproveitamento","vaga","estacionamento","sanitário","acessibilidade","ventilação","iluminação","janela",
            "porta","abertura","garagem","altura","gabarito","lote","testada","divisa","cobertura","mezanino","subsolo","zoneamento"];
        var palavrasChave=termos.Where(t=>palavras.Any(p=>p==t||p==t+"s")).ToList();
        if(palavrasChave.Count==0)
            palavrasChave.AddRange(palavras.Where(t=>!"para esta esse essa como qual sobre analise verifique confira indique seleção trecho dados projeto prancha mostre medida apresente evidências legislação fundamento norma aplicável consultar".Split(' ').Contains(t)));
        List<FontePrancha> fontes=[];
        foreach(var termo in palavrasChave.Take(2))
        {
            var indice=await Consultar("--todas",termo);
            if(!indice.TryGetProperty("normas",out var normas))continue;
            var ids=normas.EnumerateArray().Where(n=>n.GetProperty("vigencia").GetString()=="vigente")
                .OrderByDescending(n=>n.GetProperty("id").GetString() is "codigo-obras" or "pdm")
                .ThenByDescending(n=>n.GetProperty("ocorrencias").GetInt32())
                .Select(n=>n.GetProperty("id").GetString()!).Take(3);
            foreach(var id in ids)
            {
                var norma=await Consultar(id,termo);
                if(!norma.TryGetProperty("trechos",out var trechos) || norma.GetProperty("situacao").GetString()!="OK")continue;
                foreach(var t in trechos.EnumerateArray().Take(2))
                {
                    var pag=t.GetProperty("pagina").GetInt32();
                    if(fontes.Any(f=>f.Id=="kit/"+id && f.Pagina==pag))continue;
                    fontes.Add(new(fontes.Count+1,"kit/"+id,norma.GetProperty("titulo").GetString()+" · vigente no catálogo",pag,t.GetProperty("texto").GetString()!));
                }
            }
        }
        return fontes;
    }
}
