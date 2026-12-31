using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class ConsultaDaFilaTestes
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void Busca_automatica_sem_provas_de_vinculo_e_divisas_nao_confirma_lote()
    {
        var retorno = Retorno();
        foreach (var lote in retorno["candidatos"]!.AsArray().OfType<JsonObject>())
        {
            lote["chaves"]!["bci"] = true;
            Assert.False(ConsultaDaFila.VinculoComprovado(lote, null));
        }
        var unico = Obj("""{"area":1200,"chaves":{"geometria":true}}""");
        Assert.False(ConsultaDaFila.VinculoComprovado(unico, null));
        retorno["identidadeBase"] = new string('A', 64);
        var (consulta, _) = ConsultaDaFila.Aplicar(retorno, Decisao(), "teste", null, null);
        Assert.Equal(retorno["identidadeBase"]!.ToString(), consulta["identidade_base"]!.ToString());
    }

    static JsonObject Retorno() => Obj("""
        {
          "situacao":"CONSULTADA","fonte":"Cadastro imobiliário municipal e camada Lotes",
          "pasta":"X:/privada", "tentativas_anteriores":[{"pasta":"privada"}],
          "camadas":{"lotes":true,"logradouros":true,"zoneamento":false},
          "buscas":{"nomes":2,"identificadores":0,"nomeEDocumento":0,"enderecos":2,"inscricoes":1,"bcisPorCodigoReduzido":1,"trechosDaVia":3},
          "candidatos":[
            {"feicao":77,"inscricao":"02.02.005.0015.003","area":100,"distanciaDaVia":15,
             "chaves":{"inscricao":false,"bci":false,"nome":true,"endereco":true,"geometria":false},"pessoa":"privada"},
            {"feicao":0,"inscricao":"02.02.005.0025.003","area":200.5,"distanciaDaVia":2.3,
             "chaves":{"inscricao":true,"bci":true,"nome":false,"endereco":true,"geometria":false}}
          ]
        }
        """);

    static JsonObject Decisao() => Obj("""
        {
          "resultado":"CANDIDATO","numero":2,"chaves":["bci","inscricao"],
          "motivo":"O código do BCI remete ao lote do projeto.","evidencia":"BCI p. 1 e planta p. 2",
          "vinculo_documental":"Inscrição idêntica no BCI e na planta p. 2.","poligonal":"",
          "limitacao":"Conferir as divisas do terreno.",
          "buscas":{"nome_e_identificadores":"Nomes coincidentes, sem identificadores.","bci":"Código reduzido confere.",
                    "endereco":"Dois registros.","inscricao":"Uma inscrição coincidente.","geometria":"Faltam divisas."},
          "subtitulo":"Quadra 5",
          "dados":[{"rotulo":"Lote","valor":"25"},{"rotulo":"Quadra","valor":"5"},{"rotulo":"Testada","valor":"10 m"}],
          "obs_mapa":[]
        }
        """);

    static JsonObject SemEscolha(string resultado)
    {
        var d = Decisao();
        d["resultado"] = resultado;
        d["numero"] = 0;
        d["chaves"] = new JsonArray();
        d["motivo"] = "Nenhuma feição pôde ser identificada com segurança.";
        d["vinculo_documental"] = "";
        return d;
    }

    [Fact]
    public void EsquemaFechadoNumeradoSemCaminhosOuDocumentosDeTerceiros()
    {
        static void Fechado(JsonNode no)
        {
            if (no["type"]!.ToString() == "array") Fechado(no["items"]!);
            if (no["type"]!.ToString() != "object") return;
            Assert.False(no["additionalProperties"]!.GetValue<bool>());
            var propriedades = no["properties"]!.AsObject();
            Assert.Equal(propriedades.Select(p => p.Key), no["required"]!.AsArray().Select(n => n!.ToString()));
            foreach (var (_, atributo) in propriedades) Fechado(atributo!);
        }
        var r = Retorno();
        var esquema = ConsultaDaFila.Esquema(r);
        Fechado(esquema);
        var campos = esquema["properties"]!;
        Assert.Equal("[0,1,2]", campos["numero"]!["enum"]!.ToJsonString());
        Assert.DoesNotContain("SEM_ACESSO", campos["resultado"]!.ToJsonString());
        var pedido = ConsultaDaFila.Pedido(r);
        Assert.Contains("busca-g02.json", pedido);
        Assert.Contains("0025.003", pedido);
        Assert.Contains("trechosDaVia", pedido);
        Assert.DoesNotContain("privada", pedido);
        Assert.DoesNotContain("privada", esquema.ToJsonString());
    }

    [Fact]
    public void SaiDoSemAcessoComFeicaoRealInclusiveZeroSemRatificarAuditoria()
    {
        var retorno = Retorno();
        var anterior = Obj("""
            {"situacao":"INDISPONIVEL","resultado":"SEM_ACESSO","modalidade":"RELATORIO_PDF",
             "id_execucao":"e","feicao":76,"feicao_cartografica":{"inscricao":"antiga"},
             "auditoria":"conferida","pasta":"privada","limitacoes":["Falta conferir a divisa norte."]}
            """);
        anterior["relatorio"] = new JsonObject { ["arquivo"] = "anexos/mapa.pdf", ["sha256"] = new string('a',64), ["paginas"] = new JsonArray(1) };
        var loc = Obj("""
            {"imagem":"antiga","sem_mapa":{"motivo":"Sem acesso","evidencia":"Tentativa anterior"},
             "dados":[{"rotulo":"Testada","valor":"9 m"},{"rotulo":"Matrícula","valor":"Livro 2"}]}
            """);
        var d = Decisao();
        var originais = new[] { retorno, d, anterior, loc }.Select(o => o.ToJsonString()).ToArray();
        var (c,l) = ConsultaDaFila.Aplicar(retorno,d,"e",anterior,loc);
        Assert.Equal("e", c["id_execucao"]!.ToString());
        Assert.Equal("CONSULTADA", c["situacao"]!.ToString());
        Assert.Equal("CANDIDATO", c["resultado"]!.ToString());
        Assert.Equal(0, c["feicao"]!.GetValue<int>());
        Assert.Equal("02.02.005.0025.003", c["inscricao"]!.ToString());
        Assert.True(JsonNode.DeepEquals(d["buscas"],c["buscas"]));
        Assert.True(JsonNode.DeepEquals(anterior["relatorio"],c["relatorio"]));
        Assert.True(JsonNode.DeepEquals(anterior["limitacoes"],c["limitacoes"]));
        foreach (var nome in new[] { "modalidade","auditoria","feicao_cartografica","pasta" }) Assert.Null(c[nome]);
        Assert.DoesNotContain("privada",c.ToJsonString());
        Assert.Equal("A_CONFIRMAR",l["situacao"]!.ToString());
        Assert.Equal("mapa_nativo",l["origem_grafica"]!.ToString());
        Assert.Contains("divisas",l["texto"]!.ToString());
        Assert.Null(l["imagem"]);
        Assert.Null(l["sem_mapa"]);
        Assert.Equal(4,l["dados"]!.AsArray().Count);
        Assert.Contains("Livro 2",l["dados"]!.ToString());
        Assert.DoesNotContain("9 m",l["dados"]!.ToString());
        Assert.Equal(originais, new[] { retorno, d, anterior, loc }.Select(o => o.ToJsonString()));
    }

    [Theory]
    [InlineData("SEM_CANDIDATO",2)]
    [InlineData("SEM_CANDIDATO",0)]
    [InlineData("SEM_ACESSO",0)]
    public void RespeitaAmbiguidadeOuIndisponibilidadeSemInventarMapa(string resultado,int quantidade)
    {
        var r = resultado == "SEM_ACESSO"
            ? Obj("""{"situacao":"INDISPONIVEL","motivo":"Camada Lotes não abriu.","tentativas":[{"pasta":"privada"}]}""")
            : Retorno();
        if (quantidade == 0 && resultado != "SEM_ACESSO") r["candidatos"] = new JsonArray();
        if (quantidade == 0) Assert.Equal("[0]",ConsultaDaFila.Esquema(r)["properties"]!["numero"]!["enum"]!.ToJsonString());
        var d = SemEscolha(resultado);
        var (c,l) = ConsultaDaFila.Aplicar(r,d,"e",null,null);
        Assert.Equal(r["situacao"]!.ToString(),c["situacao"]!.ToString());
        Assert.Equal(resultado,c["resultado"]!.ToString());
        Assert.Equal("A_CONFIRMAR",l["situacao"]!.ToString());
        Assert.Null(c["feicao"]);
        Assert.Null(c["inscricao"]);
        Assert.Null(l["origem_grafica"]);
        Assert.Null(l["obs_mapa"]);
        Assert.NotEmpty(l["sem_mapa"]!["motivo"]!.ToString());
        Assert.NotEmpty(l["sem_mapa"]!["evidencia"]!.ToString());
        Assert.Equal(d["motivo"]!.ToString(),l["sem_mapa"]!["motivo"]!.ToString());
        Assert.Equal(d["limitacao"]!.ToString(),l["texto"]!.ToString());
        Assert.DoesNotContain("privada",ConsultaDaFila.Pedido(r) + c.ToJsonString() + l.ToJsonString());
    }

    [Theory]
    [InlineData("numero", "0")]
    [InlineData("numero", "77")]
    [InlineData("numero", "-1")]
    [InlineData("numero", "\"2\"")]
    [InlineData("chaves", "[]")]
    [InlineData("chaves", "[\"nome\"]")]
    [InlineData("resultado", "\"SEM_CANDIDATO\"")]
    [InlineData("resultado", "\"SEM_ACESSO\"")]
    [InlineData("resultado", "\"CONFIRMADO\"")]
    [InlineData("feicao", "0")]
    [InlineData("inscricao", "\"injetada\"")]
    [InlineData("auditoria","\"conferida\"")]
    [InlineData("dados","[]")]
    [InlineData("buscas", "{}")]
    [InlineData("motivo","\"—\"")]
    [InlineData("evidencia","\"\"")]
    [InlineData("limitacao","\"\"")]
    [InlineData("subtitulo","\"CPF 00000000000\"")]
    [InlineData("subtitulo","\"CNPJ 00000000000000\"")]
    public void RejeitaEscolhaIncoerenteOuRespostaIncompleta(string campo,string valor)
    {
        var d = Decisao();
        d[campo] = JsonNode.Parse(valor);
        Assert.Throws<InvalidDataException>(() => ConsultaDaFila.Aplicar(Retorno(),d,"e",null,null));
    }

    [Fact]
    public void SomenteAgenteConfirmaComDuasJustificativasEPoligonalDisponivel()
    {
        var r = Retorno();
        var d = Decisao();
        d["resultado"] = "CONFIRMADO";
        d["poligonal"] = "As confrontações da planta p. 2 coincidem com a camada de lotes.";
        d["limitacao"] = "";
        d["buscas"]!["geometria"] = "Confrontações verificadas na planta.";
        d["obs_mapa"] = new JsonArray(Obj("""{"texto":"Faixa indicada na prancha.","fonte":"Planta p. 2"}"""));
        var (c,l) = ConsultaDaFila.Aplicar(r,d,"e",null,null);
        Assert.Equal("CONFIRMADO", c["resultado"]!.ToString());
        Assert.Equal("CONFIRMADO", l["situacao"]!.ToString());
        Assert.True(JsonNode.DeepEquals(d["obs_mapa"],l["obs_mapa"]!["linhas"]));
        d["vinculo_documental"] = "";
        Assert.Throws<InvalidDataException>(() => ConsultaDaFila.Aplicar(r,d,"e",null,null));
        d["vinculo_documental"] = "Vínculo documental no BCI p. 1.";
        r["candidatos"]![1]!["area"] = null;
        Assert.Throws<InvalidDataException>(() => ConsultaDaFila.Aplicar(r,d,"e",null,null));
    }

    [Theory]
    [InlineData("""{"id_execucao":"outra"}""")]
    [InlineData("""{"situacao":"CONSULTADA","resultado":"CANDIDATO","feicao":77}""")]
    [InlineData("""{"situacao":"CONSULTADA","resultado":"CANDIDATO","inscricao":"02020050015003"}""")]
    [InlineData("""{"situacao":"CONSULTADA","resultado":"CONFIRMADO","feicao":0}""")]
    [InlineData("""{"situacao":"CONSULTADA","resultado":"CANDIDATO","feicao_cartografica":{"inscricao":"02.02.005.0015.003"}}""")]
    public void NaoSubstituiEscolhaAnteriorOuTransfereDadosEntreExecucoes(string anterior)
    {
        var a = Obj(anterior);
        var antes = a.ToJsonString();
        Assert.Throws<InvalidDataException>(() => ConsultaDaFila.Aplicar(Retorno(),Decisao(),"e",a,null));
        Assert.Equal(antes,a.ToJsonString());
    }

    [Fact]
    public void PreservaObservacaoDocumentadaAoCompletarMesmoCandidato()
    {
        var anterior = Obj("""{"situacao":"CONSULTADA","resultado":"CANDIDATO","feicao":0}""");
        var loc = Obj("""{"obs_mapa":{"linhas":[{"texto":"Faixa estimada.","fonte":"Anexo p. 1"}]}}""");
        var (_,l) = ConsultaDaFila.Aplicar(Retorno(),Decisao(),"e",anterior,loc);
        Assert.True(JsonNode.DeepEquals(loc["obs_mapa"],l["obs_mapa"]));
    }

    [Fact]
    public void PreservaBuscaAnteriorUtilEInscricaoMunicipalNumericaVerificada()
    {
        var anterior = Obj("""{"id_execucao":"e","situacao":"CONSULTADA","resultado":"CANDIDATO","feicao":0,"buscas":{"endereco":"Número confirmado pelo BCI p. 3."}}""");
        var d = Decisao();
        d["dados"]!.AsArray().Add(Obj("""{"rotulo":"Inscrição","valor":"02020050025003"}"""));
        var bruto = d.ToJsonString();
        var (c,l) = ConsultaDaFila.Aplicar(Retorno(),d,"e",anterior,null);
        Assert.Contains("BCI p. 3",c.ToString());
        Assert.Equal("02.02.005.0025.003",l["dados"]![3]!["valor"]!.ToString());
        Assert.Equal(bruto,d.ToJsonString());
    }

    [Theory]
    [InlineData("Feição","77")]
    [InlineData("Inscrição","02.02.005.0015.003")]
    public void IdentificacaoDoMapaNaFichaNaoPodeContradizerConsulta(string rotulo,string valor)
    {
        var d = Decisao();
        d["dados"]!.AsArray().Add(new JsonObject { ["rotulo"] = rotulo, ["valor"] = valor });
        Assert.Throws<InvalidDataException>(() => ConsultaDaFila.Aplicar(Retorno(),d,"e",null,null));
    }

    [Fact]
    public void ConservaIdentificacaoAnteriorCompativelSemMisturarOutroLote()
    {
        var anterior = Obj("""{"situacao":"INDISPONIVEL","resultado":"SEM_ACESSO","id_execucao":"e"}""");
        var loc = Obj("""
            {"dados":[{"rotulo":"Inscrição","valor":"02020050025003"},{"rotulo":"Feição","valor":"0"},
                {"rotulo":"Inscrição imobiliária","valor":"02.02.005.0015.003"},
                {"rotulo":"Inscrição no BCI anterior","valor":"02.02.005.0035.003"}]}
            """);
        var antes = loc.ToJsonString();
        var (_,ficha) = ConsultaDaFila.Aplicar(Retorno(),Decisao(),"e",anterior,loc);
        var dados = ficha["dados"]!.AsArray();
        Assert.Equal(6,dados.Count);
        Assert.Equal("02.02.005.0025.003",dados[3]!["valor"]!.ToString());
        Assert.Equal("0",dados[4]!["valor"]!.ToString());
        Assert.Equal("02.02.005.0035.003",dados[5]!["valor"]!.ToString());
        Assert.Equal(antes,loc.ToJsonString());
    }

    [Fact]
    public void ImpedeConfirmacaoSemProvasDistintasOuApenasPorNome()
    {
        var d = Decisao();
        d["resultado"] = "CONFIRMADO";
        d["poligonal"] = "não verificada";
        Assert.Throws<InvalidDataException>(() => ConsultaDaFila.Aplicar(Retorno(),d,"e",null,null));
        d["poligonal"] = "Confrontações conferidas na planta p. 2.";
        d["numero"] = 1;
        d["chaves"] = new JsonArray("nome");
        Assert.Throws<InvalidDataException>(() => ConsultaDaFila.Aplicar(Retorno(),d,"e",null,null));
    }

    [Fact]
    public void RejeitaRetornoInconsistenteEAnexoExterno()
    {
        var r = Retorno();
        r["candidatos"]![0]!["feicao"] = 0;
        Assert.Throws<InvalidDataException>(() => ConsultaDaFila.Esquema(r));
        var anterior = Obj("""{"relatorio":{"arquivo":"../mapa.pdf","paginas":[1]}}""");
        anterior["relatorio"]!["sha256"] = new string('f',64);
        Assert.Throws<InvalidDataException>(() => ConsultaDaFila.Aplicar(Retorno(),Decisao(),"e",anterior,null));
    }
}
