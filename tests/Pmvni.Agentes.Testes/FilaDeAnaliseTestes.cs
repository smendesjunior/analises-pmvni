using System.Text.Json.Nodes;
using Pmvni.Imoveis.Testes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class FilaDeAnaliseTestes
{
    [Theory]
    [InlineData(1822,1287,177876,55)]
    [InlineData(2707,2367,6370140,35)]
    [InlineData(2367,2707,6370140,35)]
    [InlineData(1900,960,13000000,25)]
    public void Ajuste_so_da_vista_geral_para_preservar_a_prancha_grande(int x, int y, long bytes, int esperado)
    {
        Assert.Equal(esperado,OrquestradorAnalise.DpiDeOrientacao(x,y,bytes));
    }

    [Fact]
    public void Nova_consulta_so_reabre_o_auxiliar_da_mesma_busca_sem_selecao_anterior()
    {
        string hash = new string('a',64);
        var atual = new JsonObject { ["situacao"]="CONSULTADA" };
        var salvo = new JsonObject { ["resultado"]="SEM_ACESSO", ["id_execucao"]="abc" };
        bool Pode(JsonObject? anterior, string busca, string id = "abc") =>
            OrquestradorAnalise.PodeReconciliarConsulta(atual, anterior, id, hash, busca);
        Assert.True(Pode(salvo,hash));
        Assert.True(Pode(null,hash));
        Assert.False(Pode(salvo,new string('b',64)));
        Assert.False(Pode(salvo,hash,"outra"));
        salvo["resultado"]="CANDIDATO";
        Assert.False(Pode(salvo,hash));
        atual["situacao"]="INDISPONIVEL";
        Assert.False(Pode(null,hash));
    }

    [Fact]
    public void Ficha_de_localizacao_da_decisao_final_nao_sobrescreve_uma_decisao_divergente()
    {
        var atual = new JsonObject { ["id_execucao"]="abc",["situacao"]="CONSULTADA",["resultado"]="CANDIDATO" };
        var ficha = new JsonObject { ["situacao"]="A_CONFIRMAR" };
        var itens = new JsonObject { ["grupo"]=2,["id_execucao"]="abc" };
        var pacote = new Dictionary<string,JsonNode> { ["itens-grupo-02.json"]=itens };
        var novo = OrquestradorAnalise.ComLocalizacaoConferida(pacote,atual,ficha,"abc");
        Assert.Null(itens["blocos"]);
        Assert.True(JsonNode.DeepEquals(novo["itens-grupo-02.json"]["blocos"]!["localizacao"],ficha));
        Assert.True(JsonNode.DeepEquals(novo["consulta-qgis.json"],atual));
        Assert.Throws<InvalidDataException>(()=> OrquestradorAnalise.ComLocalizacaoConferida(pacote,atual,ficha,"errada"));
        pacote["consulta-qgis.json"] = new JsonObject { ["resultado"]="SEM_ACESSO" };
        Assert.Throws<InvalidDataException>(()=> OrquestradorAnalise.ComLocalizacaoConferida(pacote,atual,ficha,"abc"));
        pacote.Remove("consulta-qgis.json");
        ficha["situacao"]="CONFIRMADO";
        Assert.Throws<InvalidDataException>(()=> OrquestradorAnalise.ComLocalizacaoConferida(pacote,atual,ficha,"abc"));
    }

    [Fact]
    public void Uma_sessao_diferente_nao_substitui_a_retomada_pedida()
    {
        var id = Guid.NewGuid().ToString("D");
        OrquestradorAnalise.ConferirRetomada(null,id,0,"grupo-01");
        OrquestradorAnalise.ConferirRetomada(id,id.ToUpperInvariant(),0,"grupo-01");
        var outra = Guid.NewGuid().ToString("D");
        Assert.Null(Assert.Throws<InvalidDataException>(()=>OrquestradorAnalise.ConferirRetomada(id,outra,0,"grupo-01")).InnerException);
        Assert.Null(Assert.Throws<InvalidDataException>(()=>OrquestradorAnalise.ConferirRetomada(id,outra,1,"grupo-01")).InnerException);
        Assert.NotNull(Assert.Throws<InvalidDataException>(()=>OrquestradorAnalise.ConferirRetomada(id,null,1,"grupo-01")).InnerException);
    }

    [Fact]
    public void PowerShell_usa_o_host_com_a_aplicacao_quando_iniciado_por_dotnet()
    {
        Assert.Equal(@"& 'C:\Pasta de teste\Editor.exe'",OrquestradorAnalise.ComandoLocalEditor(@"C:\Pasta de teste\Editor.exe"));
        Assert.Equal(@"& 'C:\x\dotnet.exe' 'D:\kit d''água\Editor.dll'",OrquestradorAnalise.ComandoLocalEditor(@"C:\x\dotnet.exe",@"D:\kit d'água\Editor.dll"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("pagina.png")]
    [InlineData("C:\\cache\\\0nome.png")]
    public void Recorte_com_caminho_invalido_nao_interrompe_a_frente(string caminho)
    {
        Assert.Throws<InvalidDataException>(() => OrquestradorAnalise.TamanhoDaVista(caminho, Path.GetTempPath()));
    }

    [Fact]
    public void Atualizar_vistas_preserva_ressalvas_rotulos_e_chamadas_e_so_referencia_imagens_conferidas()
    {
        var baseAnterior = JsonNode.Parse("""{"planta":{"testada":10},"volumetria":{"imagem":"antiga.png","altura":6},"chamadas":["A"],"nota":"Verificar laterais"}""")!.AsObject();
        var grafica = JsonNode.Parse("""{"planta":{"situacao":"conferida","arquivo_png":"planta.png"},"volumetria":{"situacao":"indisponivel","motivo":"Sem corte da cobertura"}}""")!.AsObject();
        var final = OrquestradorAnalise.AtualizarPainel(baseAnterior, grafica);
        Assert.Equal("planta.png",final["planta"]!["imagem"]!.ToString());
        Assert.Equal(10,final["planta"]!["testada"]!.GetValue<int>());
        Assert.Null(final["volumetria"]!["imagem"]);
        Assert.Equal("antiga.png",baseAnterior["volumetria"]!["imagem"]!.ToString());
        Assert.Equal("A",final["chamadas"]![0]!.ToString());
        Assert.Contains("Sem corte", final["nota"]!.ToString());
        grafica["volumetria"]!["situacao"]="pendente";
        Assert.Throws<InvalidDataException>(()=>OrquestradorAnalise.AtualizarPainel(baseAnterior,grafica));
    }

    [Fact]
    public void Explicacao_de_arredondamento_nao_muda_valores_situacoes_ou_outras_linhas()
    {
        var tabela = JsonNode.Parse("""[{"icone":"to","projeto":"11,66%","calculo":"35 ÷ 300 × 100 = 11,67%","texto":"Conferir quadro.","situacao":"A_CONFIRMAR"},{"texto":"Sem alteração"}]""")!.AsArray();
        var campos = JsonNode.Parse("""{"indices":{"zona":"Teste"},"capa":{"titulo":"Ensaio"}}""")!.AsObject();
        var nota = new JsonObject {["linha_1"]="O valor declarado coincide com o truncamento em duas casas."};
        var anterior = campos.ToJsonString();
        Assert.False(OrquestradorAnalise.AnotarArredondamentos(tabela,[2],nota,campos));
        Assert.False(OrquestradorAnalise.AnotarArredondamentos(tabela,[1],new JsonObject { ["linha_1"]="" },campos));
        Assert.False(OrquestradorAnalise.AnotarArredondamentos(tabela,[1],new JsonObject { ["linha_1"]="a", ["outro"]="b" },campos));
        Assert.Equal(anterior,campos.ToJsonString());
        Assert.True(OrquestradorAnalise.AnotarArredondamentos(tabela,[1],nota,campos));
        var novas = campos["indices"]!["linhas"]!.AsArray();
        Assert.Equal("Teste",campos["indices"]!["zona"]!.ToString());
        Assert.Equal("Ensaio",campos["capa"]!["titulo"]!.ToString());
        Assert.Equal("Conferir quadro.",tabela[0]!["texto"]!.ToString());
        Assert.Contains("truncamento",novas[0]!["texto"]!.ToString());
        Assert.True(JsonNode.DeepEquals(tabela[1],novas[1]));
        foreach (var campo in new[] {"icone","projeto","calculo","situacao"})
            Assert.True(JsonNode.DeepEquals(tabela[0]![campo],novas[0]![campo]));
        Assert.False(OrquestradorAnalise.AnotarArredondamentos(novas,[1],nota,campos));
    }

    [Fact]
    public async Task Conclusao_de_um_grupo_chega_antes_do_seu_vizinho_mais_lento()
    {
        var lento = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rapido = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var it = OrquestradorAnalise.EmOrdemDeConclusao(new[] {lento.Task, rapido.Task}).GetAsyncEnumerator();
        var primeira = it.MoveNextAsync().AsTask();
        rapido.SetResult(8);
        try
        {
            Assert.True(await primeira.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(8,it.Current);
        }
        finally { lento.SetResult(2); }
        Assert.True(await it.MoveNextAsync());
        Assert.Equal(2,it.Current);
        Assert.False(await it.MoveNextAsync());
    }

    [Fact]
    public void A_fonte_da_vista_e_uma_copia_verificada_do_anexo_da_execucao()
    {
        using var p = Ambiente.PastaDeTeste("fontes-vinculadas");
        var entrada = Directory.CreateDirectory(Path.Combine(p,"entrada")).FullName;
        var saida = Directory.CreateDirectory(Path.Combine(p,"saida")).FullName;
        string original = Path.Combine(entrada, "prancha.pdf");
        File.WriteAllText(original,"%PDF-teste");
        string hash = Pmvni.Revisao.EstadoDisco.Ler(original).Sha256;
        string Preparar(string caminho, string id) => OrquestradorAnalise.PrepararFonteGrafica(entrada,caminho,id,saida,default);
        var nome = Preparar("prancha.pdf", hash.ToUpperInvariant());
        Assert.Equal(nome, Path.GetFileName(nome));
        Assert.Equal(nome, Preparar("prancha.pdf",hash));
        Assert.Equal(File.ReadAllBytes(original),File.ReadAllBytes(Path.Combine(saida,nome)));
        Assert.Throws<InvalidDataException>(() => Preparar("prancha.pdf",new string('0',64)));
        Assert.Throws<InvalidDataException>(() => Preparar(Path.Combine("..","saida",nome),hash));
        File.WriteAllText(Path.Combine(saida,nome),"alterada");
        Assert.Throws<InvalidDataException>(() => Preparar("prancha.pdf",hash));
        Assert.Equal(hash,Pmvni.Revisao.EstadoDisco.Ler(original).Sha256);
    }

    [Fact]
    public void Auditor_recebe_o_recorte_registrado_uma_vez_com_os_ids_corretos()
    {
        using var p = Ambiente.PastaDeTeste("recorte-registrado");
        var pasta = Directory.CreateDirectory(Path.Combine(p,"execucao")).FullName;
        var dir = Directory.CreateDirectory(Path.Combine(p,"cache-pecas",new string('a',64))).FullName;
        var png = Path.Combine(dir,"pagina.png");
        File.WriteAllBytes(png,Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aVnUAAAAASUVORK5CYII="));
        var arq = Path.Combine(dir,"sha256");
        File.WriteAllText(arq,Pmvni.Revisao.EstadoDisco.Ler(png).Sha256.ToLowerInvariant());
        var itens = new JsonArray
        {
            new JsonObject { ["id"]="a", ["fontes"]=new JsonArray(new JsonObject { ["recorte"]=png }) },
            new JsonObject { ["id"]="b", ["prova"]= new JsonObject { ["recorte"]=png } },
            new JsonObject { ["id"]="c", ["recorte"]=Path.Combine(pasta,"externa.png") },
            new JsonObject { ["id"]="d", ["recorte"]="consultar a peça" }
        };
        var imagens = new List<string>();
        var mapa = OrquestradorAnalise.AnexarRecortesDaAuditoria(itens,pasta,imagens);
        Assert.Equal(png,Assert.Single(imagens));
        Assert.Equal(["a","b"],mapa.Select(n=>n!["id"]!.ToString()));
        Assert.All(mapa,n=>Assert.Equal(1,n!["imagem"]!.GetValue<int>()));
        File.WriteAllText(arq,new string('0',64));
        Assert.Empty(OrquestradorAnalise.AnexarRecortesDaAuditoria(itens,pasta,[]));
    }

    [Fact]
    public void Recuperacao_preserva_os_bytes_anteriores_da_auditoria_e_conserva_a_tentativa_em_separado()
    {
        using var p = Ambiente.PastaDeTeste("guarda-auditoria");
        var a = Path.Combine(p, "auditoria-final.json");
        var sem = OrquestradorAnalise.VersaoDaFicha(a);
        File.WriteAllText(a,"{}");
        var primeira = OrquestradorAnalise.VersaoDaFicha(a);
        var bytes = File.ReadAllBytes(a);
        Assert.NotEqual(sem,primeira);
        File.WriteAllText(a,"[]");
        File.SetLastWriteTimeUtc(a,primeira.Gravado);
        Assert.NotEqual(primeira,OrquestradorAnalise.VersaoDaFicha(a));
        OrquestradorAnalise.RestaurarAuditoriaAnterior(a,bytes);
        Assert.Equal(bytes,File.ReadAllBytes(a));
        Assert.Equal("[]",File.ReadAllText(Assert.Single(Directory.GetFiles(p,"*.recusada"))));
        OrquestradorAnalise.RestaurarAuditoriaAnterior(a,null);
        Assert.False(File.Exists(a));
        OrquestradorAnalise.RestaurarAuditoriaAnterior(a,bytes);
        Assert.Equal(bytes,File.ReadAllBytes(a));
    }

    [Fact]
    public void Duas_vistas_exigem_arquivos_no_diretorio_da_versao()
    {
        using var p = Ambiente.PastaDeTeste("grafica-vinculada");
        string Arquivo(string n) => Path.Combine(p, n);
        JsonObject Vista(string nome)
        {
            File.WriteAllText(Arquivo(nome),nome);
            return new JsonObject{ ["situacao"]="conferida",["arquivo_png"]=nome,["sha256_png"]=Pmvni.Revisao.EstadoDisco.Ler(Arquivo(nome)).Sha256 };
        }
        var dados = new JsonObject { ["id_execucao"]="id", ["planta"]=Vista("planta.png") };
        var g = Arquivo("grafica.json");
        File.WriteAllText(g,dados.ToJsonString());
        Assert.False(OrquestradorAnalise.VistasNaExecucao(Path.GetDirectoryName(g)!,"id"));
        dados["volumetria"]=Vista("volume.png");
        File.WriteAllText(g,dados.ToJsonString());
        Assert.True(OrquestradorAnalise.VistasNaExecucao(Path.GetDirectoryName(g)!,"id"));
        Assert.False(OrquestradorAnalise.VistasNaExecucao(Path.GetDirectoryName(g)!,"outra"));
        File.WriteAllText(Arquivo("planta.png"),"diferente");
        Assert.False(OrquestradorAnalise.VistasNaExecucao(Path.GetDirectoryName(g)!,"id"));
    }

    [Fact]
    public void Recorte_tecnico_somente_nas_paginas_relevantes()
    {
        const string texto = "--- página 1 ---\nassinatura digital\n--- página 2 ---\n";
        var sha = new string('a',64);
        var paginas = texto + new string('x',420);
        var doc = Assert.Single(OrquestradorAnalise.SelecionarRecortes(2,2,sha,"escritura_certidao",paginas));
        Assert.Equal(doc, Assert.Single(OrquestradorAnalise.SelecionarRecortes(1,2,sha,"escritura_certidao",paginas)));
        Assert.Equal(1,doc.Pagina);
        Assert.Equal("registro",doc.Tipo);
        Assert.Empty(OrquestradorAnalise.SelecionarRecortes(2,2,sha,"bci",paginas));
        Assert.Empty(OrquestradorAnalise.SelecionarRecortes(2,2,"","escritura_certidao",paginas));
        Assert.Empty(OrquestradorAnalise.SelecionarRecortes(11,2,sha,"projetos",paginas));
        Assert.Equal([1,2],OrquestradorAnalise.SelecionarRecortes(1,1,sha,"projetos",paginas).Select(p => p.Pagina));
    }

    [Theory]
    [InlineData("carimbo", 2000, 1430)]
    [InlineData("documento", 460, 610)]
    [InlineData("registro", 461, 552)]
    public void Recortes_sao_limitados_e_internos_a_folha(string tipo,int w,int h)
    {
        var r = OrquestradorAnalise.AreaDoRecorte(tipo,w,h);
        Assert.Equal(4,r.Length);
        Assert.InRange(r[2],1,1600);
        Assert.InRange(r[3],1,1600);
        Assert.InRange(r[0]+r[2],r[2]+1,3*w);
        Assert.InRange(r[1]+r[3],r[3]+1,3*h);
        Assert.Empty(OrquestradorAnalise.AreaDoRecorte("prancha",w,h));
        Assert.Empty(OrquestradorAnalise.AreaDoRecorte(tipo,10,int.MaxValue));
    }

    [Fact]
    public void Identidade_vem_do_evento_de_inicio_sem_aceitar_UUID_em_resposta_ou_em_comando()
    {
        var id = Guid.NewGuid().ToString();
        Assert.Equal(id, OrquestradorAnalise.IdDeSessaoDireta(new JsonObject {["thread_id"]=id,["type"]="thread.started"}.ToJsonString()));
        foreach (var linha in new[] { "thread.started", "{}", """{"type":"thread.started","thread_id":"gid"}""",
            new JsonObject {["thread_id"]=id,["type"]="item.completed",["texto"]="thread.started"}.ToJsonString(),
            new JsonObject {["thread_id"]=id,["type"]="thread.started",["extra"]=id}.ToJsonString()[..^2] })
            Assert.Null(OrquestradorAnalise.IdDeSessaoDireta(linha));
    }

    [Fact]
    public void Recibo_vincula_perfil_funcao_e_execucao_uma_vez_por_sessao()
    {
        using var pasta = Ambiente.PastaDeTeste("recibo-direto");
        var id = Guid.NewGuid().ToString();
        var perfil = new PerfilDoPlugin("gpt-6.1-terra", "medium");
        var arquivo = Path.Combine(pasta, "sessoes-editor.json");
        void Gravar(string execucao, string funcao, string sessao, PerfilDoPlugin p) =>
            OrquestradorAnalise.RegistrarSessaoDireta(pasta, execucao, funcao, sessao, p);
        Gravar("E1","grupo-05",id,perfil);
        var anterior = File.ReadAllText(arquivo);
        Gravar("E1","grupo-05",id,perfil);
        Assert.Throws<InvalidDataException>(() => Gravar("E2","grupo-05",id,perfil));
        Assert.Throws<InvalidDataException>(() => Gravar("E1","grupo-06",id,perfil));
        Assert.Throws<InvalidDataException>(() => Gravar("E1","grupo-05",id,perfil with {Esforco = "low"}));
        Assert.Throws<InvalidDataException>(() => Gravar("E1","grupo-16",Guid.NewGuid().ToString(),perfil));
        Assert.Throws<InvalidDataException>(() => Gravar("E1","grafica","falso",perfil));
        Assert.Equal(anterior, File.ReadAllText(arquivo));
        Gravar("E1","grupo-05",Guid.NewGuid().ToString(),perfil);
        Gravar("E1","grafica",Guid.NewGuid().ToString(),perfil);
        Gravar("E1","auditoria-final",Guid.NewGuid().ToString(),perfil);
        Assert.Equal(4, JsonNode.Parse(File.ReadAllText(arquivo))!["sessoes"]!.AsArray().Count);
    }

    [Fact]
    public void Executar_so_os_grupos_pendentes_da_mesma_copia()
    {
        var estado = JsonNode.Parse("""{"id_execucao":"e","fluxo_editor":1,"confirmados":12,"pendencias":{"6":["a"],"15":["b"],"1":["c"]}}""")!.AsObject();
        Assert.Equal([1,6,15],OrquestradorAnalise.GruposPendentes(estado,"e"));
        Assert.Throws<InvalidDataException>(() => OrquestradorAnalise.GruposPendentes(estado,"outra"));
        estado["confirmados"] = 15;
        Assert.Throws<InvalidDataException>(() => OrquestradorAnalise.GruposPendentes(estado,"e"));
        estado["confirmados"] = 11;
        estado["pendencias"]!["16"] = "x";
        Assert.Throws<InvalidDataException>(() => OrquestradorAnalise.GruposPendentes(estado,"e"));
    }

    [Fact]
    public void Retornar_exclusivamente_ao_responsavel_da_objecao_sem_repetir_o_lote()
    {
        var itens = JsonNode.Parse("""[{"id":"A","grupo":4},{"id":"B","grupo":5},{"id":"C","grupo":4},{"id":"D","grupo":7}]""")!.AsArray();
        var donas = OrquestradorAnalise.ResponsaveisPorAjustes(itens, ["A","C","B","A"]);
        Assert.Equal(2, donas.Count);
        Assert.Equal(["A","C"], donas[4]);
        Assert.Equal(["B"], donas[5]);
        Assert.Throws<InvalidDataException>(() => OrquestradorAnalise.ResponsaveisPorAjustes(itens,["Z"]));
        itens.Add(itens[0]!.DeepClone());
        Assert.Throws<InvalidDataException>(() => OrquestradorAnalise.ResponsaveisPorAjustes(itens,["A"]));
    }
}
