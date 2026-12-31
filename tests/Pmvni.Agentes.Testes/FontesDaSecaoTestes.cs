using System.Text.Json.Nodes;
using Xunit;
using O=Pmvni.Agentes.OrquestradorAnalise;
using F=Pmvni.Agentes.OrquestradorAnalise.FontesDaSecao;

namespace Pmvni.Agentes.Testes;

public sealed class FontesDaSecaoTestes
{
    static JsonObject Base(string id="nt-02",string termo="destinação") => new()
    {
        ["situacao"]="OK",["id"]=id,["consulta"]=termo,["integridade"]="conferida",
        ["sha256"]=new string('a',64),["arquivo"]="ensaio.pdf",["licenca"]="Condição do ensaio",
        ["vigencia"]=new JsonObject {["situacao"]="vigente"},
        ["trechos"]=new JsonArray(new JsonObject {["pagina"]=2,["texto"]="Cabeçalho\nTrecho fictício."}),
        ["caminho_pdf"]="omitido"
    };
    static JsonObject Plano(params JsonObject[] pedidos)=>new() { ["consultas"]=new JsonArray(pedidos) };
    static JsonObject Pedido(string termo="destinação",string norma="nt-02",string tipo="termo")=>new()
        { ["norma"]=norma,["tipo"]=tipo,["busca"]=termo,["alternativa"]="" };
    static JsonObject Fontes()=>new(){["nt-02"]="Ensaio"};

    [Fact]
    public void SomenteChavesDoGrupoEFontesUnicasDoCatalogo()
    {
        var ids=new JsonArray("nt-02","nt-09","nt-08","nt-10-1","../nt-03","nt-05");
        JsonObject Guia(string chave,string situacao="vigente",string esfera="estadual")=>new()
        {
            ["id"]=chave,["titulo"]="Título",["esfera"]=esfera,
            ["vigencia"]=new JsonObject {["situacao"]=situacao}
        };
        var grupos=new JsonArray(new JsonObject {["id"]=13,["normas"]=ids});
        var catalogo=new JsonObject{ ["situacao"]="OK",["normas"]=new JsonArray(
            Guia("nt-02"),Guia("nt-01-1"),Guia("nt-09"),Guia("nt-09"),Guia("nt-08","substituida"),
            Guia("nt-10-1"),Guia("../nt-03"),Guia("nt-05",esfera:"municipal")) };
        Assert.Equal(["nt-02","nt-10-1"],F.Catalogo(grupos,catalogo).Select(p=>p.Key));
        Assert.Empty(F.Catalogo(grupos,catalogo,15));
        grupos.Add(grupos[0]!.DeepClone());
        Assert.Empty(F.Catalogo(grupos,catalogo));
    }

    [Fact]
    public void IAEscolheVistasDaPropostaNaoAtribuidasAoGrupo()
    {
        JsonObject Vista(string tipo,int x)=>new() {["tipo"]=tipo,["nome"]="Amostra",["x"]=x,["y"]=15,
            ["largura"]=380,["altura"]=400,["grupos"]=new JsonArray(5,9)};
        JsonObject Folha(int pg,string versao)=>new() {["peca"]=1,["pagina"]=pg,["versao"]=versao,
            ["width55"]=1100,["height55"]=670,["leitura"]="ia",["sha256"]=new string('c',64),
            ["tipo"]="prancha",["legibilidade"]="parcial",["vistas"]=new JsonArray(Vista("planta",15),Vista("corte",550))};
        var inv=new JsonObject { ["paginas"]=new JsonArray(Folha(1,"anterior"),Folha(2,"indefinida"),Folha(3,"proposta")) };
        Assert.Empty(O.VistasDoInventario(inv,13,4));
        var vistas=F.Vistas(inv);
        Assert.Equal(4,vistas.Count);
        Assert.Equal(3,vistas["V1"].Pagina.Pagina);
        Assert.DoesNotContain(vistas.Values,v=>v.Pagina.Pagina==1);
        var plano=new JsonObject { ["vistas"]=new JsonArray("V0","V2","V2","V1","V4") };
        var escolhidas=F.Selecionar(plano,vistas,[],2);
        Assert.Equal(["corte","planta"],escolhidas.Select(v=>v.Pagina.Tipo));
        Assert.All(escolhidas,v=>Assert.Equal(3,v.Pagina.Pagina));
        Assert.Equal(2,F.Esquema(Fontes(),vistas,[22])["properties"]!.AsObject().Count);
    }

    [Fact]
    public async Task SoAConsultaEscolhidaSemCaminhosEComVigenciaLicencaELinhas()
    {
        int vezes=0;
        var r=await F.Consultar(Plano(Pedido(),Pedido()),Fontes(),(arquivo,args)=>{
            Assert.Equal("consultar-norma.mjs",arquivo);
            Assert.Equal(["nt-02","destinação","--cache","."],args);
            vezes++;return Task.FromResult(Base());
        });
        Assert.Equal(1,vezes);
        var norma=r["fontes"]!["nt-02"]!;
        Assert.Equal("vigente",norma["vigencia"]!["situacao"]!.ToString());
        Assert.Equal("Condição do ensaio",norma["licenca"]!.ToString());
        Assert.Equal("Cabeçalho\nTrecho fictício.",norma["consultas"]![0]!["trechos"]![0]!["texto"]!.ToString());
        Assert.DoesNotContain("omitido",r.ToJsonString());
    }

    [Theory]
    [InlineData("--kit","nt-02","termo")]
    [InlineData("texto --cache","nt-02","termo")]
    [InlineData("texto","nt-99","termo")]
    [InlineData("texto","../nt-02","termo")]
    [InlineData("texto\narquivo","nt-02","termo")]
    [InlineData("texto","nt-02","item")]
    [InlineData("21","nt-02","pagina")]
    [InlineData("abc & def","nt-02","termo")]
    public async Task NuncaExecutaOpcaoLivre(string termo,string norma,string tipo)
    {
        var r=await F.Consultar(Plano(Pedido(termo,norma,tipo)),Fontes(),(_,_)=>throw new Exception());
        Assert.Empty(r["fontes"]!.AsObject());
        Assert.Equal(0,r["chamadas"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("id")][InlineData("sha256")][InlineData("integridade")][InlineData("arquivo")]
    [InlineData("trechos")][InlineData("vigencia")][InlineData("consulta")][InlineData("situacao")]
    public async Task NaoAceitaIdentidadeIncompleta(string campo)
    {
        var dados=Base();dados.Remove(campo);
        var r=await F.Consultar(Plano(Pedido()),Fontes(),(_,_)=>Task.FromResult(dados));
        Assert.Empty(r["fontes"]!.AsObject());
        Assert.NotEmpty(r["lacunas"]!.AsArray());
    }

    [Fact]
    public async Task ReciboComplementarDependeDoTextoECatalogoMesmoQuandoPdfNaoMuda()
    {
        var fonte=Base();
        fonte["sha256_norma"]=new string('c',64);
        fonte["caminho_pdf"]=Path.Combine(Path.GetTempPath(),"ensaio.pdf");
        var origens=new O.OrigensNormativas();
        origens.Anotar(fonte);
        var r=await F.Consultar(Plano(Pedido()),Fontes(),(_,_)=>Task.FromResult(fonte));
        var pacote=new JsonObject();
        F.Unir(pacote,r,[]);
        var recibo=Assert.Single(origens.Recibos(22,pacote))!;
        Assert.Equal("destinação",(string?)recibo["dispositivos"]![0]!["consulta"]);
        Assert.Equal(2,(int)recibo["dispositivos"]![0]!["paginas"]![0]!);
        var alterado=pacote.DeepClone().AsObject();
        alterado["pesquisa_da_ia"]!["fontes"]!["nt-02"]!["sha256_norma"]=new string('d',64);
        Assert.NotEqual(O.VersaoDasConsultas(pacote),O.VersaoDasConsultas(alterado));
        Assert.Throws<InvalidDataException>(()=>F.Unir(new JsonObject(),r,[alterado]));
    }

    [Fact]
    public async Task PerdeVinculoQuandoMudaAFonteEntreConsultas()
    {
        var r=await F.Consultar(Plano(Pedido(),Pedido("termox")),Fontes(),(_,args)=>{
            var dados=Base(termo:args[1]);if(args[1]=="termox") dados["sha256"]=new string('b',64);
            return Task.FromResult(dados);
        });
        Assert.Empty(r["fontes"]!.AsObject());
        Assert.Contains("trechos descartados",r["lacunas"]!.ToJsonString());
    }

    [Fact]
    public async Task UsaAlternativaSoNaLacunaComLimiteConjunto()
    {
        var p=Pedido("6.11.1",tipo:"item");p["alternativa"]="circulação";
        var plano=Plano(p);
        int vezes=0;
        var r=await F.Consultar(plano,Fontes(),(_,args)=>{
            if(++vezes==1)
            {
                Assert.Equal(["nt-02","--item","6.11.1","--cache","."],args);
                return Task.FromResult(new JsonObject {["situacao"]="LACUNA"});
            }
            Assert.Equal(["nt-02","circulação","--cache","."],args);
            return Task.FromResult(Base(termo:"circulação"));
        });
        Assert.Equal(2,vezes);
        Assert.Single(r["fontes"]!.AsObject());
        var semResposta=Plano(Enumerable.Range(1,6).Select(i=>Pedido($"art. {i}")).ToArray());
        var retorno=await F.Consultar(semResposta,Fontes(),(_,_)=>throw new IOException());
        Assert.Equal(4,retorno["chamadas"]!.GetValue<int>());
        Assert.Empty(retorno["fontes"]!.AsObject());
    }

    [Fact]
    public void CacheDoMesmoDispositivoPreservaVersaoSemAceitarAlteracao()
    {
        var pacote=new JsonObject { ["normas"]=new JsonObject {["nt-02"]=Base()} };
        var assinatura=O.VersaoDasConsultas(pacote);
        pacote["normas"]!["nt-02"]!["integridade"]="cache";
        Assert.Equal(assinatura,O.VersaoDasConsultas(pacote));
        Assert.Equal("cache",pacote["normas"]!["nt-02"]!["integridade"]!.ToString());
        pacote["normas"]!["nt-02"]!["sha256"]=new string('b',64);
        Assert.NotEqual(assinatura,O.VersaoDasConsultas(pacote));
    }
    [Fact]
    public async Task AlternativaDoQuartoPedidoTemVagaEMantemAsOutrasFontes()
    {
        var p=Pedido("chave 4");p["alternativa"]="§ 4º - ensaio";
        int vezes=0;
        var r=await F.Consultar(Plano(Pedido("chave 1"),Pedido("chave 2"),Pedido("chave 3"),p),
            Fontes(),(_,args)=>{
                vezes++;
                return Task.FromResult(args[1]=="chave 4" ? new JsonObject {["situacao"]="LACUNA"} :
                    Base(termo:args[1].ToUpperInvariant()));
            });
        Assert.Equal(5,vezes);
        Assert.Empty(r["lacunas"]!.AsArray());
        Assert.Equal(4,r["fontes"]!["nt-02"]!["consultas"]!.AsArray().Count);
    }

    [Fact]
    public async Task CorteDoContextoPreservaLicencaEAvisaAContinuacao()
    {
        var plano=Plano(Enumerable.Range(1,4).Select(i=>Pedido($"art. {i}")).ToArray());
        var r=await F.Consultar(plano,Fontes(),(_,args)=>{
            var dados=Base(termo:args[1]);dados["proximo"]=3;dados["total_trechos"]=7;
            dados["trechos"]=new JsonArray(Enumerable.Range(1,3).Select(i=>
                new JsonObject {["pagina"]=i,["texto"]=new string('ç',1400)}).ToArray());
            return Task.FromResult(dados);
        });
        var pacote=new JsonObject { ["orientacao"]=new string('x',7800) };
        F.Unir(pacote,r,[]);
        Assert.InRange(pacote.ToJsonString().Length,7801,F.TetoDeApoio);
        Assert.Contains("Trechos",r["limite"]!.ToString());
        var norma=r["fontes"]!["nt-02"]!;
        Assert.Equal("Condição do ensaio",norma["licenca"]!.ToString());
        Assert.Equal(4,norma["consultas"]!.AsArray().Count);
        Assert.All(norma["consultas"]!.AsArray(),t=>{
            Assert.True((bool)t!["parcial"]!);
            Assert.Equal(0,(int)t["corte_local"]!);
            Assert.Equal(3,(int)t["proximo_na_fonte"]!);
            Assert.Equal(1,(int)t["trechos"]![0]!["pagina"]!);
        });
    }

    [Fact]
    public async Task MesmoDispositivoComOutroShaEntreSecoesInterrompeAMistura()
    {
        var r=await F.Consultar(Plano(Pedido()),Fontes(),(_,_)=>Task.FromResult(Base()));
        var antigo=new JsonObject {["normas"]=new JsonObject {["nt-02"]=Base()}};
        antigo["normas"]!["nt-02"]!["sha256"]=new string('e',64);
        Assert.Throws<InvalidDataException>(()=>F.Unir(new JsonObject(),r,[antigo]));
    }
    [Fact]
    public async Task FalhaDoExtratorNaoConsomeBuscaAlternativa()
    {
        var p=Pedido();p["alternativa"]="texto";
        int vezes=0;
        var r=await F.Consultar(Plano(p),Fontes(),(_,_)=>{vezes++;throw new TimeoutException();});
        Assert.Equal(1,vezes);
        Assert.Empty(r["fontes"]!.AsObject());
        Assert.Contains(r["lacunas"]!.AsArray(),t=>t!.ToString().Contains("consulta técnica"));
        Assert.Throws<InvalidDataException>(()=>F.Unir(new JsonObject{ ["texto"]=new string('x',F.TetoDeApoio) },null,[]));
    }
}
