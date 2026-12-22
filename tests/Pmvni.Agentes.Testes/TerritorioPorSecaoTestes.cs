using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Pmvni.Imoveis.Testes;
using Pmvni.Revisao;
using Xunit;
using static Pmvni.Agentes.OrquestradorAnalise;

namespace Pmvni.Agentes.Testes;

public sealed class TerritorioPorSecaoTestes : IDisposable
{
    readonly PastaTeste raiz = Ambiente.PastaDeTeste("territorio-por-secao");
    readonly string pasta, arquivo;
    readonly string sessao = Guid.NewGuid().ToString("D");
    const string Execucao = "teste-g2";
    readonly JsonObject inventario;
    readonly List<string> pedidos = [];
    readonly List<JsonObject> esquemas = [];
    string? qgis;
    int leituras;
    static readonly string Texto = $"""
        --- página 1 ---
        BCI fictício, titular FULANO DE TAL EXEMPLO, CPF {DocumentoSintetico.Cpf}.
        Inscrição municipal 01.02.003.0004.001, código reduzido 4321, área do terreno 1200 m².
        Rua das Acácias, nº 120, Centro. Contato confidencial@exemplo.invalid
        --- página 2 ---
        Croqui ilustrativo, sem escala e sem comprovação da divisa.
        """;

    static string Hash(JsonNode n) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(n.ToJsonString())));
    string Caminho(string nome) => Path.Combine(pasta,nome);
    void Gravar(string nome, JsonNode obj) => File.WriteAllText(Caminho(nome),obj.ToJsonString());

    public TerritorioPorSecaoTestes()
    {
        pasta = Directory.CreateDirectory(Path.Combine(raiz,"execucao")).FullName;
        arquivo = Path.Combine(raiz,"fonte-privada.pdf");
        File.WriteAllText(arquivo, Texto);
        var sha = EstadoDisco.Ler(arquivo).Sha256;
        var pecas = new JsonArray(new JsonObject { ["categoria"]="bci", ["caminho"]=arquivo, ["sha256"]=sha });
        Gravar("entrada-editor.json",new JsonObject { ["pecas"]=pecas });
        File.WriteAllText(Caminho("id-execucao.txt"),Execucao);
        JsonObject Folha(int n) => new()
        {
            ["peca"]=1, ["pagina"]=n, ["sha256"]=sha, ["categoria"]="bci", ["tipo"]="documento",
            ["leitura"]="ia", ["id_sessao"]=Guid.NewGuid().ToString("D"),
            ["leitura_documental"]=n == 1 ? "O BCI traz a área do imóvel." : "Falta confirmar as divisas.",
            ["legibilidade"]="legivel", ["limitacao"]="", ["vistas"]=new JsonArray()
        };
        inventario = new JsonObject
        {
            ["origem"]="pmvni-editor/inventario-vistas-ia/1", ["id_execucao"]=Execucao, ["entrada"]=Hash(pecas),
            ["estado"]="completo", ["modelo"]="modelo-teste", ["paginas"]=new JsonArray(Folha(1), Folha(2))
        };
        inventario["integridade"] = Hash(inventario);
        Gravar("inventario-vistas-ia.json",inventario);
    }

    public void Dispose()
    {
        if (qgis is not null && Directory.Exists(qgis)) Directory.Delete(qgis,true);
        raiz.Dispose();
    }

    static JsonObject Busca() => JsonNode.Parse("""
        {
          "pessoas":[{"nome":"FULANO DE TAL EXEMPLO","documento":"ref1"}],
          "inscricoes":["01.02.003.0004.001"],
          "bcis":[{"inscricao":"01.02.003.0004.001","inscricaoReduzida":"4321","areaTerreno":1200}],
          "enderecos":[{"logradouro":"DAS ACÁCIAS","numero":"120","bairro":"CENTRO"}],
          "areaTerreno":null,"fontes":["p1_f1"]
        }
        """)!.AsObject();

    static JsonObject Decisao(string resultado)
    {
        var d = JsonNode.Parse("""
            {
              "resultado":"CANDIDATO","numero":1,"chaves":["bci","inscricao","documento","endereco"],
              "motivo":"Os dados cadastrais coincidem com a peça apresentada.","evidencia":"BCI, peça 1, página 1.",
              "vinculo_documental":"O BCI vincula o imóvel à inscrição apresentada.","poligonal":"",
              "limitacao":"O croqui da página 2 não comprova a divisa norte.",
              "buscas":{"nome_e_identificadores":"O titular foi pesquisado.","bci":"Código conferido.",
                        "endereco":"A via consta da peça.","inscricao":"Inscrição conferida.","geometria":"Falta poligonal."},
              "subtitulo":"Lote indicado no BCI",
              "dados":[{"rotulo":"Lote","valor":"4"},{"rotulo":"Quadra","valor":"3"},{"rotulo":"Área","valor":"1200 m²"}],
              "obs_mapa":[]
            }
            """)!.AsObject();
        d["resultado"] = resultado;
        if (resultado is "SEM_ACESSO" or "SEM_CANDIDATO")
        {
            d["numero"] = 0;
            d["chaves"] = new JsonArray();
            d["motivo"] = "Não foi possível distinguir o lote nas fontes disponíveis.";
            d["vinculo_documental"] = "";
            foreach (var k in d["buscas"]!.AsObject().Select(p => p.Key).ToList())
                d["buscas"]![k] = "A busca não comprovou o vínculo cadastral.";
        }
        return d;
    }

    static Dictionary<string,JsonNode> ArquivosDoGrupo() => new()
    {
        ["itens-grupo-02.json"] = new JsonObject
            { ["grupo"]=2, ["id_execucao"]=Execucao, ["blocos"]=new JsonObject() }
    };

    Task<TerritorioDoGrupo> Rodar(string resultado = "SEM_ACESSO", Action<int,JsonObject>? alterar = null,
        CancellationToken ct = default) => TerritorioPorSecaoAsync(pasta,Execucao,qgis,inventario,
        (n,sha) =>
        {
            leituras++;
            Assert.Equal(1,n);
            Assert.Equal(EstadoDisco.Ler(arquivo).Sha256,sha);
            return Task.FromResult(Texto);
        },
        (pedido, esquema) =>
        {
            pedidos.Add(pedido);
            esquemas.Add(esquema);
            var resposta = pedidos.Count == 1 ? Busca() : Decisao(resultado);
            resposta["id_sessao"] = sessao;
            alterar?.Invoke(pedidos.Count,resposta);
            return Task.FromResult(resposta);
        }, ct);

    [Fact]
    public async Task Consulta_real_com_base_ficticia_e_decisao_da_mesma_ia()
    {
        qgis = BaseFicticia.Criar();
        var r = await Rodar("CANDIDATO");
        Assert.Equal(2,pedidos.Count);
        Assert.Equal(1,leituras);
        Assert.All(esquemas, e => Assert.False(e["additionalProperties"]!.GetValue<bool>()));
        Assert.Contains("p1_f2",pedidos[0]);
        Assert.Contains("ref1",pedidos[0]);
        Assert.DoesNotContain(DocumentoSintetico.Cpf,pedidos[0]);
        Assert.DoesNotContain("confidencial@",pedidos[0]);
        Assert.DoesNotContain("fonte-privada.pdf",pedidos[0]);
        Assert.DoesNotContain("FULANO",pedidos[1]);
        Assert.DoesNotContain(DocumentoSintetico.Digitos,pedidos[1]);
        Assert.DoesNotContain(BaseFicticia.Lote3,pedidos[1]);
        Assert.DoesNotContain(BaseFicticia.Lote5,pedidos[1]);
        Assert.DoesNotContain(qgis,pedidos[1]);
        Assert.DoesNotContain(DocumentoSintetico.Digitos,r.ToString());
        Assert.Equal("CONSULTADA",r.Consulta["situacao"]!.ToString());
        Assert.Equal("CANDIDATO",r.Consulta["resultado"]!.ToString());
        Assert.Equal("A_CONFIRMAR",r.Localizacao["situacao"]!.ToString());
        Assert.Equal("mapa_nativo",r.Localizacao["origem_grafica"]!.ToString());
        Assert.Equal(BaseFicticia.Lote4,r.Consulta["inscricao"]!.ToString());
        Assert.Equal(Execucao,r.Consulta["id_execucao"]!.ToString());
        Assert.Equal(DocumentoSintetico.Digitos,r.Busca["pessoas"]![0]!["documento"]!.ToString());
        Assert.False(r.Busca.ContainsKey("id_sessao"));
        Assert.False(r.Decisao.ContainsKey("id_sessao"));
        var final = ComLocalizacaoConferida(ArquivosDoGrupo(),r.Consulta,r.Localizacao,Execucao);
        Assert.True(JsonNode.DeepEquals(r.Localizacao,final["itens-grupo-02.json"]["blocos"]!["localizacao"]));
        Assert.Equal(3, Directory.GetFiles(pasta).Length);
    }

    [Fact]
    public async Task Sem_chaves_explicita_o_limite_da_busca_sem_inventar_um_lote()
    {
        qgis = BaseFicticia.Criar();
        var r = await Rodar("SEM_CANDIDATO",(n,b) =>
        {
            if (n == 1)
                foreach (var k in new[] { "pessoas", "enderecos", "inscricoes", "bcis", "fontes" }) b[k] = new JsonArray();
        });
        Assert.Empty(r.Consulta["candidatos"]!.AsArray());
        Assert.Equal("CONSULTADA",r.Consulta["situacao"]!.ToString());
        Assert.Equal("SEM_CANDIDATO",r.Consulta["resultado"]!.ToString());
        Assert.Equal("A_CONFIRMAR",r.Localizacao["situacao"]!.ToString());
    }

    [Fact]
    public async Task Conserva_a_ficha_anterior_sem_grava_la_ou_repetir_o_cadastro()
    {
        var anterior = new JsonObject { ["id_execucao"]=Execucao, ["situacao"]="INDISPONIVEL",
            ["resultado"]="SEM_ACESSO", ["observacoes"]="Ressalva anterior" };
        var dados = new JsonArray(new JsonObject { ["rotulo"]="Testada", ["valor"]="10 m" });
        var item = new JsonObject { ["id_execucao"]=Execucao, ["grupo"]=2,
            ["blocos"]=new JsonObject { ["localizacao"]=new JsonObject { ["dados"]=dados } } };
        Gravar("consulta-qgis.json", anterior);
        Gravar("itens-grupo-02.json", item);
        var r = await Rodar();
        Assert.Equal("Ressalva anterior",r.Consulta["observacoes"]!.ToString());
        Assert.Contains(r.Localizacao["dados"]!.AsArray(),x => x!["rotulo"]!.ToString()=="Testada");
        Assert.Equal(anterior.ToJsonString(),File.ReadAllText(Caminho("consulta-qgis.json")));
        Assert.Equal(item.ToJsonString(),File.ReadAllText(Caminho("itens-grupo-02.json")));
    }

    [Fact]
    public async Task A_decisao_nao_pode_substituir_uma_escolha_anterior_incompativel()
    {
        qgis = BaseFicticia.Criar();
        var anterior = new JsonObject { ["id_execucao"]=Execucao, ["situacao"]="CONSULTADA", ["resultado"]="CONFIRMADO",
            ["feicao"]=0, ["inscricao"]=BaseFicticia.Lote4 };
        Gravar("consulta-qgis.json", anterior);
        await Assert.ThrowsAsync<InvalidDataException>(() => Rodar("SEM_CANDIDATO"));
        Assert.Equal(2,pedidos.Count);
        Assert.Equal(anterior.ToJsonString(),File.ReadAllText(Caminho("consulta-qgis.json")));
    }

    [Fact]
    public async Task Nao_repete_a_chamada_apos_cancelamento()
    {
        using var ctl = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Rodar(alterar:(_,_)=>ctl.Cancel(),ct:ctl.Token));
        Assert.Single(pedidos);
        Assert.Equal(3,Directory.GetFiles(pasta).Length);
    }

    [Fact]
    public async Task Rejeita_fonte_desatualizada_antes_de_cobrar_um_turno()
    {
        File.AppendAllText(arquivo,"alterada");
        await Assert.ThrowsAsync<InvalidDataException>(() => Rodar());
        Assert.Empty(pedidos);
    }

    [Fact]
    public async Task Nao_reproduz_nome_acentuado_na_decisao()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => Rodar(alterar:(n,d) =>
        {
            if (n == 1) d["pessoas"]![0]!["nome"] = "João Fictício";
            else d["motivo"] = "O requerente João Fictício confirma.";
        }));
    }

    [Fact]
    public async Task A_ia_pode_recusar_o_unico_candidato_e_o_editor_nao_o_promove()
    {
        qgis = BaseFicticia.Criar();
        var r = await Rodar("SEM_CANDIDATO");
        Assert.NotEmpty(r.Consulta["candidatos"]!.AsArray());
        Assert.Equal("SEM_CANDIDATO",r.Consulta["resultado"]!.ToString());
        Assert.Null(r.Consulta["feicao"]);
        Assert.NotNull(r.Localizacao["sem_mapa"]);
    }

    [Fact]
    public async Task Sem_base_preserva_a_observacao_da_ia_e_a_lacuna_sem_mapa()
    {
        var r = await Rodar();
        Assert.Equal(2,pedidos.Count);
        Assert.Equal("""["SEM_ACESSO"]""",esquemas[1]["properties"]!["resultado"]!["enum"]!.ToJsonString());
        Assert.Equal("INDISPONIVEL",r.Consulta["situacao"]!.ToString());
        Assert.Equal("SEM_ACESSO",r.Consulta["resultado"]!.ToString());
        Assert.Equal("A_CONFIRMAR",r.Localizacao["situacao"]!.ToString());
        Assert.Equal(r.Decisao["limitacao"]!.ToString(),r.Localizacao["texto"]!.ToString());
        Assert.Equal(r.Decisao["evidencia"]!.ToString(),r.Localizacao["sem_mapa"]!["evidencia"]!.ToString());
        Assert.False(r.Localizacao.ContainsKey("origem_grafica"));
        var arquivos = ArquivosDoGrupo();
        Assert.Throws<InvalidDataException>(() => ComLocalizacaoConferida(arquivos,r.Consulta,r.Localizacao,Execucao));
        var final = ComLocalizacaoConferida(arquivos,r.Consulta,r.Localizacao,Execucao,permitirIndisponivel:true);
        Assert.True(JsonNode.DeepEquals(r.Consulta,final["consulta-qgis.json"]));
        Assert.True(JsonNode.DeepEquals(r.Localizacao,final["itens-grupo-02.json"]["blocos"]!["localizacao"]));
        Assert.Equal(3,Directory.GetFiles(pasta).Length);
    }

    [Theory]
    [InlineData("sessao",2)]
    [InlineData("sem-sessao",1)]
    [InlineData("documento",1)]
    [InlineData("referencia",1)]
    [InlineData("area",1)]
    [InlineData("formato",1)]
    [InlineData("fonte",1)]
    [InlineData("sem-prova",2)]
    [InlineData("identificador",2)]
    [InlineData("alterou-manifesto",1)]
    [InlineData("alterou-inventario",2)]
    [InlineData("alterou-execucao",2)]
    [InlineData("alterou-fonte",2)]
    public async Task Recusa_devolucao_sem_procedencia_ou_incompativel(string caso,int turno)
    {
        var falha = await Assert.ThrowsAsync<InvalidDataException>(() => Rodar(alterar:(n,d) =>
        {
            if (n != turno) return;
            switch (caso)
            {
                case "sessao": d["id_sessao"] = Guid.NewGuid().ToString("D"); break;
                case "sem-sessao": d.Remove("id_sessao"); break;
                case "documento": d["pessoas"]![0]!["documento"] = DocumentoSintetico.Digitos; break;
                case "referencia": d["pessoas"]![0]!["documento"] = "ref88"; break;
                case "area": d["bcis"]![0]!["areaTerreno"] = -1; break;
                case "formato": d["pasta"] = "não autorizada"; break;
                case "fonte": d["fontes"] = new JsonArray("p9_f1"); break;
                case "sem-prova": d["resultado"] = "CONFIRMADO"; break;
                case "identificador": d["motivo"] = "Documento "+DocumentoSintetico.Cpf; break;
                case "alterou-manifesto": Gravar("entrada-editor.json",new JsonObject()); break;
                case "alterou-inventario": Gravar("inventario-vistas-ia.json",new JsonObject()); break;
                case "alterou-execucao": File.WriteAllText(Caminho("id-execucao.txt"),"outra"); break;
                case "alterou-fonte": File.AppendAllText(arquivo,"alterada"); break;
            }
        }));
        Assert.Equal(turno,pedidos.Count);
        Assert.DoesNotContain(DocumentoSintetico.Digitos,falha.ToString());
        Assert.DoesNotContain("FULANO",falha.ToString());
        Assert.Equal(3,Directory.GetFiles(pasta).Length);
    }
}
