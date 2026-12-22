using System.Text.Json;
using System.Text.Json.Nodes;
using static Pmvni.Agentes.OrquestradorAnalise;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class RecortesDaAuditoriaTestes
{
    const string Execucao="auditoria";
    static readonly string Pdf=new('d',64);
    static JsonObject Json(object o)=>JsonSerializer.SerializeToNode(o)!.AsObject();
    static string Imagem(string raiz,char chave='a')
    {
        var dir=Directory.CreateDirectory(Path.Combine(raiz,"cache-pecas",new string(chave,64))).FullName;
        var arq=Path.Combine(dir,"pagina.png");
        File.WriteAllBytes(arq,Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aVnUAAAAASUVORK5CYII="));
        File.WriteAllText(Path.Combine(dir,"sha256"),Pmvni.Revisao.EstadoDisco.Ler(arq).Sha256.ToLowerInvariant());
        return arq;
    }
    static JsonObject Matriz(string png)
    {
        var sha=Pmvni.Revisao.EstadoDisco.Ler(png).Sha256.ToLowerInvariant();
        return Json(new {
            id_execucao=Execucao,
            grupos=new[]{new {id=12,id_execucao=Execucao,evidencias_usadas=new[]{"p"},
                achados=new[]{new {id="a",secao=20,provas=new[]{"p"}}}}},
            evidencias=new {p=new{grupo=12,ocorrencia="a",
                fonte=new {arquivo="mapa.pdf",pagina=4,local="Quadro",recorte=png,sha256=Pdf},
                origem_ia=new {sha256_pdf=Pdf,sha256_png=sha}}}
        });
    }
    static JsonArray Itens()=>new(Json(new {id="a",grupo=12,secao=20,
        fontes=new[]{new{arquivo="mapa.pdf",pagina=2,recorte=""}}}));

    [Fact]
    public void A_prova_anterior_nao_e_um_vinculo_da_fonte_atual()
    {
        using var raiz=Ambiente.PastaDeTeste("apoio-anterior");
        var pasta=Directory.CreateDirectory(Path.Combine(raiz,"execucao")).FullName;
        var antigo=Imagem(raiz);
        var atual=Imagem(raiz,'b');
        var itens=Itens();
        itens[0]!["prova"]=Json(new {recorte=antigo});
        var imagens=new List<string>();
        Assert.Empty(RecortesAtuaisDaAuditoria(itens,pasta,imagens));
        Assert.Empty(imagens);
        var apoio=RecortesDeProvaDaAuditoria(itens,Matriz(atual),Execucao,pasta,imagens,[],default);
        Assert.Single(apoio);
        Assert.Equal(atual,Assert.Single(imagens));
        Assert.Equal(antigo,itens[0]!["prova"]!["recorte"]!.ToString());
        itens[0]!["fontes"]![0]!["recorte"]=atual;
        Assert.Single(RecortesAtuaisDaAuditoria(itens,pasta,imagens));
        Assert.Single(imagens);
    }

    [Fact]
    public void Prova_de_outra_pagina_e_apoio_identificado_sem_herdar_a_reabertura()
    {
        using var raiz=Ambiente.PastaDeTeste("apoio-auditoria");
        string pasta=Directory.CreateDirectory(Path.Combine(raiz,"execucao")).FullName;
        string png=Imagem(raiz);
        var matriz=Matriz(png);
        var itens=Itens();
        var antes=itens.DeepClone();
        var imagens=new List<string>();
        var apoio=RecortesDeProvaDaAuditoria(itens,matriz,Execucao,pasta,imagens,[],default);
        var linha=Assert.Single(apoio)!;
        Assert.Equal(4,linha["pagina"]!.GetValue<int>());
        Assert.Equal("a",linha["id"]!.ToString());
        Assert.Equal(1,linha["imagem"]!.GetValue<int>());
        Assert.False(linha["mesma_pagina"]!.GetValue<bool>());
        Assert.Null(linha["original_reaberto"]);
        Assert.Equal(png,Assert.Single(imagens));
        Assert.True(JsonNode.DeepEquals(itens,antes));
        var novo=RecortesDeProvaDaAuditoria(itens,matriz,Execucao,pasta,imagens,[],default);
        Assert.Single(novo); Assert.Single(imagens);
        var direta=new JsonArray(Json(new{id="a",imagem=1,arquivo=png}));
        Assert.Empty(RecortesDeProvaDaAuditoria(itens,matriz,Execucao,pasta,imagens,direta,default));
        Assert.Single(imagens);
    }

    [Fact]
    public void Prefere_a_pagina_exata_e_mantem_teto_de_seis_imagens()
    {
        using var raiz=Ambiente.PastaDeTeste("apoio-limite");
        string pasta=Directory.CreateDirectory(Path.Combine(raiz,"execucao")).FullName;
        var matriz=Matriz(Imagem(raiz));
        var extra=matriz["evidencias"]!["p"]!.DeepClone();
        var outro=Imagem(raiz,'b');
        extra["fonte"]!["pagina"]=2;extra["fonte"]!["recorte"]=outro;
        matriz["evidencias"]!["q"]=extra;
        var grupo=matriz["grupos"]![0]!;
        grupo["evidencias_usadas"]!.AsArray().Add("q");
        grupo["achados"]![0]!["provas"]!.AsArray().Add("q");
        var imagens=new List<string>();
        var apoio=RecortesDeProvaDaAuditoria(Itens(),matriz,Execucao,pasta,imagens,[],default);
        Assert.True(Assert.Single(apoio)!["mesma_pagina"]!.GetValue<bool>());
        Assert.Equal(outro,Assert.Single(imagens));
        imagens=["1","2","3","4","5","6"];
        Assert.Empty(RecortesDeProvaDaAuditoria(Itens(),matriz,Execucao,pasta,imagens,[],default));
        Assert.Equal(6,imagens.Count);
    }

    [Theory]
    [InlineData('a',false)]
    [InlineData('D',true)]
    [InlineData('-',false)]
    public void Mesma_pagina_exige_a_mesma_versao_do_pdf_quando_identificada(char letra,bool aceita)
    {
        using var raiz=Ambiente.PastaDeTeste("apoio-versao-pdf");
        var pasta=Directory.CreateDirectory(Path.Combine(raiz,"execucao")).FullName;
        var matriz=Matriz(Imagem(raiz));
        var itens=Itens();
        itens[0]!["fontes"]![0]!["pagina"]=4;
        itens[0]!["fontes"]![0]!["sha256"]=new string(letra,64);
        var imagens=new List<string>();
        var apoio=RecortesDeProvaDaAuditoria(itens,matriz,Execucao,pasta,imagens,[],default);
        Assert.Equal(aceita,apoio.Count==1);
        Assert.Equal(apoio.Count,imagens.Count);
        if(aceita) Assert.True(apoio[0]!["mesma_pagina"]!.GetValue<bool>());
    }

    [Fact]
    public void Duas_versoes_do_mesmo_arquivo_na_fonte_do_item_nao_autorizam_a_imagem()
    {
        using var raiz=Ambiente.PastaDeTeste("apoio-ambiguo");
        var pasta=Directory.CreateDirectory(Path.Combine(raiz,"execucao")).FullName;
        var matriz=Matriz(Imagem(raiz));
        var itens=Itens();
        itens[0]!["fontes"]![0]!["sha256"]=new string('a',64);
        itens[0]!["fontes"]!.AsArray().Add(Json(new{arquivo="mapa.pdf",pagina=4,sha256=Pdf}));
        Assert.Empty(RecortesDeProvaDaAuditoria(itens,matriz,Execucao,pasta,[],[],default));
    }

    [Theory]
    [InlineData("execucao")]
    [InlineData("grupo")]
    [InlineData("secao")]
    [InlineData("ocorrencia")]
    [InlineData("prova")]
    [InlineData("sem_vinculo")]
    [InlineData("duplicado")]
    [InlineData("sha_png")]
    [InlineData("sha_pdf")]
    [InlineData("fora")]
    [InlineData("arquivo_mudou")]
    public void Nao_anexa_vista_de_origem_duvidosa(string caso)
    {
        using var raiz=Ambiente.PastaDeTeste("apoio-invalido");
        string pasta=Directory.CreateDirectory(Path.Combine(raiz,"execucao")).FullName;
        var png=Imagem(raiz);
        var matriz=Matriz(png);
        var grupo=matriz["grupos"]![0]!;
        var prova=matriz["evidencias"]!["p"]!;
        var antes=MaterialDaAuditoria(pasta,[png],default);
        switch(caso)
        {
            case "execucao": matriz["id_execucao"]="outra";break;
            case "grupo": prova["grupo"]=11;break;
            case "secao": grupo["achados"]![0]!["secao"]=21;break;
            case "ocorrencia": prova["ocorrencia"]="b";break;
            case "prova": grupo["evidencias_usadas"]=new JsonArray();break;
            case "sem_vinculo": grupo["achados"]![0]!["provas"]=new JsonArray();break;
            case "duplicado": grupo["achados"]!.AsArray().Add(grupo["achados"]![0]!.DeepClone());break;
            case "sha_png": prova["origem_ia"]!["sha256_png"]=Pdf;break;
            case "sha_pdf": prova["fonte"]!["sha256"]=new string('c',64);break;
            case "fora": prova["fonte"]!["recorte"]=Path.Combine(pasta,"arquivo.png");break;
            case "arquivo_mudou": File.AppendAllText(png,"mudou");Assert.NotNull(antes);
                Assert.Null(MaterialDaAuditoria(pasta,[png],default));break;
        }
        var imagens=new List<string>();
        Assert.Empty(RecortesDeProvaDaAuditoria(Itens(),matriz,Execucao,pasta,imagens,[],default));
        Assert.Empty(imagens);
    }
}
