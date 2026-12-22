using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    // Um campo ausente na capa não invalida a coleta nem exige outra síntese
    // da análise. Só solicite à sessão responsável o fragmento que faltou.
    internal static JsonObject? PendenciasDaCapa(JsonObject? capa)
    {
        var dados=new JsonObject();
        foreach (var chave in new[] { "protocolo","rotulo_data","data","processo","requerente","pontos_confirmar" })
            if (ProvasPorSecao.Texto(capa?[chave])==null) dados[chave]=ProvasPorSecao.Opcoes();
        if (capa?["quadros"] is not JsonArray { Count:4 } quadros || quadros.Any(q=>
            q is not JsonObject card || card["cor"]?.ToString() is not ("g" or "y") ||
            new[]{"titulo","destaque","apoio"}.Any(k=>ProvasPorSecao.Texto(card[k])==null)))
            dados["quadros"]=ProvasPorSecao.Lista(ProvasPorSecao.Campos(new JsonObject
            {
                ["titulo"]=ProvasPorSecao.Opcoes(),["destaque"]=ProvasPorSecao.Opcoes(),
                ["apoio"]=ProvasPorSecao.Opcoes(),["cor"]=ProvasPorSecao.Opcoes("g","y")
            }));
        return dados.Count==0 ? null : ProvasPorSecao.Campos(dados);
    }

    internal static JsonObject ComplementarCapa(JsonObject dados,JsonObject revisao)
    {
        var copia=dados.DeepClone().AsObject();
        if (copia["capa"] is not JsonObject capa || PendenciasDaCapa(capa) is not JsonObject esquema)
            throw new InvalidDataException("O escopo de campos da capa mudou durante a consulta.");
        RespostaDoGrupo.ConferirParte(1,esquema,revisao,null,null);
        foreach (var (k,v) in revisao) capa[k]=v!.DeepClone();
        if (PendenciasDaCapa(capa)!=null) throw new InvalidDataException("A capa ainda requer os seis textos e os quatro quadros completos.");
        return copia;
    }
}
