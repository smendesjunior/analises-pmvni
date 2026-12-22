using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;
using static Pmvni.Agentes.OrquestradorAnalise;

namespace Pmvni.Agentes.Testes;

public sealed class InventarioDePecasTestes
{
    static string Hash(JsonNode no) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(no.ToJsonString())));
    static void Selar(JsonObject entrada, JsonObject mapa)
    {
        mapa.Remove("integridade");
        mapa["entrada"] = Hash(entrada["pecas"]!);
        mapa["integridade"] = Hash(mapa);
    }

    static JsonObject Vista(int id, string tipo, int x, int y, int largura, int altura) => new()
    {
        ["id"] = $"v{id}", ["nome"] = $"Região {id}", ["tipo"] = tipo, ["x"] = x, ["y"] = y,
        ["largura"] = largura, ["altura"] = altura, ["grupos"] = new JsonArray(1,5,8),
        ["ids"] = new JsonArray("OF-COTAS"), ["evidencia"] = "Cota junto ao título do desenho"
    };

    static JsonObject Pagina(int peca, int numero, string tipo, string legibilidade = "legivel") => new()
    {
        ["peca"] = peca, ["pagina"] = numero, ["sha256"] = new string(peca == 1 ? 'a' : 'b',64),
        ["categoria"] = peca == 1 ? "projetos" : "outros_documentos", ["tipo"] = tipo, ["leitura"] = "ia",
        ["legibilidade"] = legibilidade, ["id_sessao"] = $"0e4ba563-82bd-4c89-9445-{peca:000000}{numero:000000}",
        ["width55"] = 1100, ["height55"] = 550, ["prancha"] = peca == 1 ? $"ARQ-{numero}" : "",
        ["papel"] = peca == 1 ? "Projeto" : "Documento", ["identificacao"] = $"Folha {numero}",
        ["versao"] = tipo == "anterior" ? "anterior" : peca == 1 ? "proposta" : "nao_se_aplica",
        ["leitura_documental"] = legibilidade == "ilegivel" ? "Imagem desfocada." : "Título e carimbo da folha.",
        ["evidencia"] = "Canto direito da página", ["vistas"] = new JsonArray(),
        ["limitacao"] = legibilidade == "legivel" ? "" : "Trecho inferior ilegível."
    };

    static (JsonObject Entrada,JsonObject Mapa) Amostra()
    {
        var entrada = new JsonObject
        {
            ["id_execucao"] = "ensaio-visual", ["leitura_por_secao_ia"] = true,
            ["pecas"] = new JsonArray(
                new JsonObject { ["relativo"] = @"Peças\ARQ 02.pdf", ["sha256"] = new string('A',64), ["categoria"] = "projetos" },
                new JsonObject { ["relativo"] = "Documentos/Anexo.pdf", ["sha256"] = new string('b',64), ["categoria"] = "outros_documentos" })
        };
        var atual = Pagina(1,1,"prancha");
        atual["vistas"] = new JsonArray(Vista(1,"planta",125,250,250,500), Vista(2,"quadro",500,0,500,500),
            Vista(3,"carimbo",999,999,1,1));
        var historica = Pagina(1,2,"anterior","parcial");
        historica["width55"] = 101;
        historica["height55"] = 205;
        historica["vistas"] = new JsonArray(Vista(1,"corte",0,0,1000,1000));
        var pendente = new JsonObject
        {
            ["peca"] = 2, ["pagina"] = 2, ["sha256"] = new string('b',64), ["tipo"] = "duvida",
            ["leitura"] = "pendente", ["limitacao"] = "Limite de solicitações.", ["pendente_limite"] = true,
            ["width55"] = 0, ["height55"] = 0, ["vistas"] = new JsonArray()
        };
        var mapa = new JsonObject
        {
            ["origem"] = "pmvni-editor/inventario-vistas-ia/1", ["versao_leitura"] = 2, ["modelo"] = "modelo-sintetico",
            ["id_execucao"] = "ensaio-visual", ["estado"] = "parcial", ["paginacao_incerta"] = new JsonArray(2),
            ["paginas"] = new JsonArray(atual,historica,Pagina(2,1,"documento"),pendente,Pagina(2,3,"duvida","ilegivel"))
        };
        Selar(entrada,mapa);
        return (entrada,mapa);
    }

    [Fact]
    public void andamento_inicial_conta_paginas_da_sessao_sem_dar_visto_a_secoes()
    {
        using var pasta=Ambiente.PastaDeTeste("marco-paginas");
        var (entrada,mapa)=Amostra();
        const string execucao="ensaio-visual";
        const string modelo="modelo-sintetico";
        int[][] secoes=[[1,2],[3],[4,19],[5,23],[6,7,25],[8,9],[10,11],[12,13,14],
            [15,16],[17],[18],[20,21],[22],[24],[26,27,28]];
        var grupos=secoes.Select((lista,i)=>new {id=i+1,secoes=lista,modelo,esforco="medium",nome="Teste"});
        void Salvar(string nome, object dados)=>File.WriteAllText(Path.Combine(pasta,nome),
            System.Text.Json.JsonSerializer.Serialize(dados));
        File.WriteAllText(Path.Combine(pasta,"id-execucao.txt"),execucao);
        Salvar("grupos.json",grupos);
        entrada["leitura_dirigida_ia"]=true;
        Salvar("entrada-editor.json",entrada);
        Salvar("inventario-vistas-ia.json",mapa);
        double Marco()=>CalibracaoProgresso.Marco(LerMonitorChatGpt(pasta),true);
        Assert.Equal(-1,Marco());
        var recibo=mapa["paginas"]!.AsArray().Where(p=>p!["leitura"]!.ToString()=="ia")
            .Select(p=>new {id=p!["id_sessao"]!.ToString(),funcao="grupo-01",auxiliar="inventario-ia",modelo,esforco="medium"}).ToArray();
        Salvar("sessoes-editor.json",new {id_execucao=execucao,sessoes=recibo});
        var emCurso=LerMonitorChatGpt(pasta);
        Assert.Equal(-1d/3,Marco(),6);
        Assert.Equal(4.25813333,emCurso.PercentualDoFluxo(true,false,Provedor.ChatGpt)!.Value,5);
        Assert.Equal(0,emCurso.VerificacoesInformadas);
        Assert.Equal(0,emCurso.GruposConcluidos);
        Assert.False(emCurso.CoberturaConfirmada);
        mapa["paginas"]![0]!["identificacao"]="Alteração sem atualizar o selo";
        Salvar("inventario-vistas-ia.json",mapa);
        Assert.Equal(-1,Marco());
        Selar(entrada,mapa);
        Salvar("inventario-vistas-ia.json",mapa);
        Assert.Equal(-1d/3,Marco(),6);
        Salvar("sessoes-editor.json",new {id_execucao=execucao,sessoes=recibo.Append(recibo[0])});
        Assert.Equal(-1,Marco());
        Salvar("sessoes-editor.json",new {id_execucao=execucao,sessoes=recibo.Select(r=>r with {modelo="outro"})});
        Assert.Equal(-1,Marco());
        Salvar("sessoes-editor.json",new {id_execucao=execucao,sessoes=recibo});
        entrada["leitura_por_secao_ia"]=false;
        Salvar("entrada-editor.json",entrada);
        Assert.Equal(-1,Marco());
    }

    [Fact]
    public void respostas_vinculadas_avancam_sem_duplicar_a_ficha_nem_auditar_o_grupo()
    {
        using var pasta=Ambiente.PastaDeTeste("marco-respostas");
        string registro=Directory.CreateDirectory(Path.Combine(pasta,"registro")).FullName;
        var (entrada,mapa)=Amostra();
        const string execucao="ensaio-visual",modelo="modelo-sintetico",esforco="medium";
        int[][] secoes=[[1,2],[3],[4,19],[5,23],[6,7,25],[8,9],[10,11],[12,13,14],
            [15,16],[17],[18],[20,21],[22],[24],[26,27,28]];
        File.WriteAllText(Path.Combine(pasta,"id-execucao.txt"),execucao);
        void Salvar(string dir,string nome,object o)=>File.WriteAllText(Path.Combine(dir,nome),System.Text.Json.JsonSerializer.Serialize(o));
        Salvar(pasta,"grupos.json",secoes.Select((lista,i)=>new {id=i+1,secoes=lista,modelo,esforco,nome="Teste"}));
        entrada["leitura_dirigida_ia"]=true;
        mapa["paginas"]![3]=Pagina(2,2,"documento");
        mapa["paginacao_incerta"]=new JsonArray();
        Selar(entrada,mapa);
        Salvar(pasta,"entrada-editor.json",entrada);
        Salvar(pasta,"inventario-vistas-ia.json",mapa);
        var sessoes=mapa["paginas"]!.AsArray().Select(p=>(object)new {id=p!["id_sessao"]!.ToString(),funcao="grupo-01",
            auxiliar="inventario-ia",modelo,esforco}).ToList();
        var sessao=Guid.NewGuid().ToString("D");
        sessoes.Add(new {id=sessao,funcao="grupo-01",modelo,esforco});
        Salvar(registro,"sessoes-editor.json",new {id_execucao=execucao,sessoes});
        var incerto=mapa.DeepClone().AsObject();
        incerto["paginacao_incerta"]=new JsonArray(1);
        Selar(entrada,incerto);
        Salvar(pasta,"inventario-vistas-ia.json",incerto);
        var semConferencia=LerMonitorChatGpt(pasta,pastaRegistro:registro);
        Assert.Equal(0,semConferencia.Evidencias);
        Assert.InRange(CalibracaoProgresso.Marco(semConferencia,true),-.99,-.01);
        Salvar(pasta,"inventario-vistas-ia.json",mapa);
        var resposta=JsonNode.Parse("""{"por_secao":{"1":{"numero":1,"evidencia":"Capa do teste","exame":"concluido"}}}""")!;
        var etapa=new JsonObject { ["sessao"]=sessao, ["entrada"]=new string('a',64), ["sha256"]=Hash(resposta), ["resposta"]=resposta };
        var dados=new JsonObject { ["base"]=BaseDaLeituraPorSecao(execucao,1,new PerfilDoPlugin(modelo,esforco),entrada,mapa),
            ["sessao"]=sessao, ["id_execucao"]=execucao, ["grupo"]=1, ["modelo"]=modelo, ["esforco"]=esforco,
            ["secoes"]=new JsonObject {["1"]=etapa} };
        void Gravar()=>Salvar(registro,"secoes-ia-01.json",dados);
        MonitorAnaliseChatGpt Ler()=>LerMonitorChatGpt(pasta,pastaRegistro:registro);
        Gravar();
        var m=Ler();
        Assert.Equal(1,m.Coleta.RespostasNovas);
        Assert.Equal(1,CalibracaoProgresso.Marco(m,true));
        Assert.False(m.CoberturaConfirmada);
        Assert.Equal(0,m.VerificacoesConcluidas);
        Assert.Equal(0,m.Auditoria.Feitos);
        Assert.Equal(0,LerMonitorChatGpt(pasta).Coleta.RespostasNovas);
        // Uma falha de leitura por gravação concorrente preserva um único quadro, só na mesma análise.
        File.WriteAllText(Path.Combine(registro,"secoes-ia-01.json"),"{");
        var emTroca=Ler();
        Assert.True(emTroca.Coleta.EmAtualizacao);
        var uma=emTroca.ComLeituraAnterior(m);
        Assert.Equal(1,uma.Coleta.RespostasNovas);
        Assert.Equal(0,emTroca.ComLeituraAnterior(uma).Coleta.RespostasNovas);
        Assert.Equal(0,emTroca.ComLeituraAnterior(m with {IdDaExecucao="outra"}).Coleta.RespostasNovas);
        Assert.False(uma.CoberturaConfirmada);
        foreach(var tipo in new[]{"impedimento_tecnico","qualquer","-"," "})
        {
            resposta["por_secao"]!["1"]!["exame"]=tipo;
            etapa["sha256"]=Hash(resposta);
            Gravar();
            Assert.Equal(0,Ler().Coleta.RespostasNovas);
        }
        resposta["por_secao"]!["1"]!["exame"]="concluido";
        etapa["sha256"]=Hash(resposta);
        resposta["por_secao"]!["1"]!["evidencia"]="modificada";
        Gravar();
        Assert.Equal(0,Ler().Coleta.RespostasNovas);
        etapa["sha256"]=Hash(resposta);
        etapa["sessao"]=Guid.NewGuid().ToString("D");
        Gravar();
        Assert.Equal(0,Ler().Coleta.RespostasNovas);
        etapa["sessao"]=sessao;
        Gravar();
        Assert.Equal(1,Ler().Coleta.RespostasNovas);
        var alvos=VistasDoInventario(mapa,1,1000);
        Assert.NotEmpty(alvos);
        var a=alvos.First();
        var regiao=new JsonObject { ["peca"]=a.Pagina.Peca,["pagina"]=a.Pagina.Pagina,["dpi"]=a.Dpi,
            ["caixa"]=System.Text.Json.JsonSerializer.SerializeToNode(a.Caixa),["hash_png"]=new string('b',64),
            ["estado"]="lida",["indicacao"]="Título",["sessao"]=sessao };
        var leitura=new JsonObject { ["modelo"]=modelo,["id_execucao"]=execucao,["grupo"]=1,["sessao"]=sessao,
            ["entrada"]=dados["base"]!.DeepClone(),["regioes"]=new JsonArray(regiao,regiao.DeepClone()) };
        var selo=new JsonObject { ["resposta"]=leitura,["sha256"]=Hash(leitura),["sessao"]=sessao,["entrada"]=dados["base"]!.DeepClone() };
        dados["leitura"]=selo;
        Gravar();
        Assert.Equal(0,Ler().Coleta.RegioesLidas);
        dados["secoes"]!.AsObject().Remove("1");
        Gravar();
        var naVista=Ler();
        Assert.Equal(1,naVista.Coleta.RegioesLidas);
        Assert.Equal(1d/(alvos.Length+1),CalibracaoProgresso.Marco(naVista,true),6);
        Assert.Equal(0,naVista.VerificacoesInformadas);
        Assert.Equal(0,naVista.GruposConcluidos);
        Assert.False(naVista.CoberturaConfirmada);
        leitura["regioes"]!.AsArray().RemoveAt(1);
        Gravar();
        Assert.Equal(0,Ler().Coleta.RegioesLidas);
        foreach(var estado in new[]{"regiao_errada","ilegivel","parcial"})
        {
            regiao["estado"]=estado;
            selo["sha256"]=Hash(leitura);
            Gravar();
            Assert.Equal(0,Ler().Coleta.RegioesLidas);
        }
        regiao["limitacao"]="Canto sem nitidez";
        selo["sha256"]=Hash(leitura);
        Gravar();
        Assert.Equal(1,Ler().Coleta.RegioesLidas);
        regiao["pagina"]=99;
        selo["sha256"]=Hash(leitura);
        Gravar();
        Assert.Equal(0,Ler().Coleta.RegioesLidas);
        regiao["pagina"]=a.Pagina.Pagina;
        selo["sha256"]=Hash(leitura);
        dados["secoes"]!["1"]=etapa;
        Gravar();
        Salvar(pasta,"grupo-01.json",new {id=1,id_execucao=execucao,secoes=new[]{new{numero=1,estado="ANALISADO",evidencia="Capa lida"}}});
        var comFicha=Ler();
        Assert.Equal(1,comFicha.VerificacoesInformadas);
        Assert.Equal(0,comFicha.Coleta.RespostasNovas);
        Assert.Equal(1,CalibracaoProgresso.Marco(comFicha,true));
        Assert.Equal(0,comFicha.VerificacoesConcluidas);
        var impedida=new {numero=1,estado="NÃO VERIFICÁVEL",exame="impedimento_tecnico",evidencia="Leitura interrompida"};
        var avaliada=new {numero=2,estado="ANALISADO",exame="com_lacunas",evidencia="Capa lida"};
        Salvar(pasta,"matriz-evidencias.json",new { id_execucao=execucao, grupos=new[] {
            new {id=1,id_execucao=execucao,modelo,esforco,auditoria="conferida",secoes=new[]{impedida,avaliada}} } });
        var semVisto=Ler();
        Assert.Equal(1,semVisto.VerificacoesInformadas);
        Assert.Equal(0,semVisto.GruposConcluidos);
        Assert.False(semVisto.CoberturaConfirmada);
    }

    [Fact]
    public void lista_do_kit_usa_relativo_e_sha_do_manifesto_sem_alterar_dados_da_sessao()
    {
        var (entrada,mapa) = Amostra();
        var original = mapa.DeepClone();
        var lista = PecasDoInventario(entrada,mapa);
        Assert.Equal(5,lista.Count);
        var atual = lista[0]!;
        Assert.Equal(@"Peças\ARQ 02.pdf",atual["peca"]!.ToString());
        Assert.Equal(new string('a',64),atual["sha256"]!.ToString());
        Assert.Equal("ARQ-1",atual["prancha"]!.ToString());
        Assert.Equal(60,atual["dpi"]!.GetValue<int>());
        Assert.Equal(2,atual["vistas"]!.AsArray().Count);
        Assert.Single(atual["quadros"]!.AsArray());
        Assert.Equal("carimbo",atual["vistas"]![1]!["tipo"]!.ToString());
        Assert.Equal("v2",atual["quadros"]![0]!["id"]!.ToString());
        Assert.Equal("anterior",lista[1]!["versao"]!.ToString());
        Assert.Equal("parcial",lista[1]!["legibilidade"]!.ToString());
        Assert.False(lista[1]!["sem_leitura"]!.GetValue<bool>());
        Assert.Equal("Documentos/Anexo.pdf",lista[2]!["peca"]!.ToString());
        Assert.Equal("ensaio-visual",lista[2]!["id_execucao"]!.ToString());
        foreach (string k in new[] { "pagina","legibilidade","evidencia","leitura_documental","identificacao","id_sessao","papel" })
            Assert.True(JsonNode.DeepEquals(mapa["paginas"]![0]![k],atual[k]));
        foreach (string k in new[] { "nome","id","ids","evidencia","grupos","tipo" })
            Assert.True(JsonNode.DeepEquals(mapa["paginas"]![0]!["vistas"]![1]![k],atual["quadros"]![0]![k]));
        atual["vistas"]![0]!["grupos"]![0] = 14;
        Assert.True(JsonNode.DeepEquals(original,mapa));
    }

    [Fact]
    public void limites_a_60_dpi_cobrem_as_duas_extremidades_inclusive_uma_faixa_menor_que_um_pixel()
    {
        var (entrada,mapa) = Amostra();
        var lista = PecasDoInventario(entrada,mapa);
        static int[] Caixa(JsonNode? r) => new[] { "x","y","largura","altura" }.Select(k => r![k]!.GetValue<int>()).ToArray();
        Assert.Equal(new[] {150,150,300,300},Caixa(lista[0]!["vistas"]![0]));
        Assert.Equal(new[] {600,0,600,300},Caixa(lista[0]!["quadros"]![0]));
        Assert.Equal(new[] {1198,599,2,1},Caixa(lista[0]!["vistas"]![1]));
        Assert.Equal(new[] {0,0,111,224},Caixa(lista[1]!["vistas"]![0]));
    }

    [Fact]
    public void cada_lacuna_conserva_sua_origem_e_nenhuma_vista_e_inventada()
    {
        var (entrada,mapa) = Amostra();
        var lista = PecasDoInventario(entrada,mapa);
        var pendente = lista[3]!;
        Assert.True(pendente["sem_leitura"]!.GetValue<bool>());
        Assert.True(pendente["pendente_limite"]!.GetValue<bool>());
        Assert.Null(pendente["id_sessao"]);
        Assert.Null(pendente["legibilidade"]);
        Assert.Equal("Limite de solicitações.",pendente["limitacao"]!.ToString());
        Assert.Equal("ilegivel",lista[4]!["legibilidade"]!.ToString());
        Assert.True(lista[4]!["sem_leitura"]!.GetValue<bool>());
        Assert.NotNull(lista[4]!["id_sessao"]);
        Assert.All(lista.Skip(2), pagina =>
        {
            Assert.True(pagina!["paginacao_incerta"]!.GetValue<bool>());
            Assert.Empty(pagina["vistas"]!.AsArray());
            Assert.Empty(pagina["quadros"]!.AsArray());
            Assert.Equal("",pagina["prancha"]!.ToString());
        });
    }

    [Fact]
    public void pagina_descontinua_sinaliza_a_peca_inteira_sem_preencher_a_lacuna()
    {
        var (entrada,mapa) = Amostra();
        mapa["paginas"]![1]!["pagina"] = 3;
        Selar(entrada,mapa);
        var lista = PecasDoInventario(entrada,mapa);
        Assert.True(lista[0]!["paginacao_incerta"]!.GetValue<bool>());
        Assert.True(lista[1]!["paginacao_incerta"]!.GetValue<bool>());
        Assert.Equal(3,lista[1]!["pagina"]!.GetValue<int>());
        Assert.Equal(5,lista.Count);
    }

    [Theory]
    [InlineData("x",-1)]
    [InlineData("x",int.MaxValue)]
    [InlineData("largura",0)]
    [InlineData("largura",int.MaxValue)]
    [InlineData("y",501)]
    [InlineData("altura",-1)]
    public void nunca_extrapola_os_limites_indicados_pela_ia(string campo,int valor)
    {
        var (entrada,mapa) = Amostra();
        mapa["paginas"]![0]!["vistas"]![0]![campo] = valor;
        Selar(entrada,mapa);
        Assert.Throws<InvalidDataException>(() => PecasDoInventario(entrada,mapa));
    }

    [Theory]
    [InlineData("relativo")]
    [InlineData("duplicado")]
    [InlineData("execucao")]
    [InlineData("vazio")]
    [InlineData("pagina")]
    [InlineData("sha")]
    [InlineData("id")]
    [InlineData("incerta")]
    [InlineData("sessao")]
    [InlineData("dimensao")]
    [InlineData("pendente")]
    [InlineData("peça_omitida")]
    [InlineData("versao")]
    public void falha_fechada_em_vinculos_invalidos_mesmo_com_resumo_integro(string erro)
    {
        var (entrada,mapa) = Amostra();
        var paginas = mapa["paginas"]!.AsArray();
        switch (erro)
        {
            case "relativo": entrada["pecas"]![0]!["relativo"] = @"C:\Privado\projeto.pdf"; break;
            case "duplicado": entrada["pecas"]![1]!["relativo"] = "peças/arq 02.pdf"; break;
            case "execucao": mapa["id_execucao"] = "outra"; break;
            case "vazio": paginas.Clear(); break;
            case "pagina": paginas[1]!["pagina"] = 1; break;
            case "sha": paginas[0]!["sha256"] = new string('b',64); break;
            case "id": paginas[0]!["peca"] = 0; break;
            case "incerta": mapa["paginacao_incerta"] = new JsonArray(7); break;
            case "sessao": paginas[0]!["id_sessao"] = "inexistente"; break;
            case "dimensao": paginas[0]!["height55"] = int.MaxValue; break;
            case "pendente": paginas[3]!["vistas"] = new JsonArray(Vista(1,"planta",0,0,1000,1000)); break;
            case "peça_omitida": paginas.RemoveAt(0); paginas.RemoveAt(0); break;
            case "versao": mapa["versao_leitura"] = 1; break;
        }
        Selar(entrada,mapa);
        Assert.Throws<InvalidDataException>(() => PecasDoInventario(entrada,mapa));
    }

    [Fact]
    public void alteracao_de_manifesto_ou_de_leitura_depois_do_registro_invalida_a_conversao()
    {
        var (entrada,mapa) = Amostra();
        var outraEntrada = entrada.DeepClone().AsObject();
        outraEntrada["pecas"]![0]!["relativo"] = "outra.pdf";
        Assert.Throws<InvalidDataException>(() => PecasDoInventario(outraEntrada,mapa));
        mapa["paginas"]![0]!["vistas"]![0]!["x"] = 124;
        Assert.Throws<InvalidDataException>(() => PecasDoInventario(entrada,mapa));
    }
}
