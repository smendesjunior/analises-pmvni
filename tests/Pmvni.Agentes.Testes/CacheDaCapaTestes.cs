using System.Text.Json.Nodes;
using Xunit;
using Cache = Pmvni.Agentes.OrquestradorAnalise.CacheDaCapa;

namespace Pmvni.Agentes.Testes;

public sealed class CacheDaCapaTestes : IDisposable
{
    readonly string pasta = Directory.CreateTempSubdirectory("pmvni-capa-").FullName;
    const string Base = "dados-base.json";
    const string Recibo = "monitor-editor/cache-capa.json";
    const string Modelo = "modelo-a";
    const string Resultado = """
        {
          "config":{"orgao":"Órgão de ensaio"},
          "capa":{"processo":"0001/2099","protocolo":"Data do protocolo a confirmar","requerente":"Fictício"},
          "indices":{"linhas":[{"texto":"Linha conferida"}]},
          "fontes":[{"rotulo":"Documento","texto":"Prancha fictícia 1"}],
          "conclusao":"Verificar a indicação do lote.",
          "assinatura":{"nome":"Responsável a confirmar na revisão","cargo":"Técnico"}
        }
        """;

    string Caminho(string arquivo) => Path.Combine(pasta,arquivo);
    string Ler(string arquivo) => File.ReadAllText(Caminho(arquivo));
    JsonObject Json(string arquivo) => JsonNode.Parse(Ler(arquivo))!.AsObject();
    void Gravar(string arquivo, string texto) => File.WriteAllText(Caminho(arquivo),texto);
    void Mudar(string arquivo, Action<JsonObject> alterar)
    {
        var obj = Json(arquivo);
        alterar(obj);
        Gravar(arquivo,obj.ToJsonString());
    }

    public CacheDaCapaTestes()
    {
        Gravar("id-execucao.txt","ensaio");
        Gravar("entrada-editor.json","""
            {"processo":{"identificacao":"0001/2099","numero":1,"ano":2099,"requerente":"Fictício"},
             "diagrama_no_relatorio":false,
             "pecas":[{"relativo":"teste.pdf","sha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}]}
            """);
        Gravar("itens-grupo-02.json","""
            {"grupo":2,"id_execucao":"ensaio","itens":[],"blocos":{"localizacao":{"situacao":"A_CONFIRMAR"}}}
            """);
        Gravar("itens-grupo-06.json","""
            {"grupo":6,"id_execucao":"ensaio","itens":[{"id":"T","situacao":"PENDENTE","referencia":"p. 1"}],
             "blocos":{"indices":{"linhas":[{"texto":"Linha original"}]},"diagrama":{"nota":"Descrição antiga"}}}
            """);
        Gravar("itens-grupo-08.json","""
            {"grupo":8,"id_execucao":"ensaio","itens":[],"blocos":{"iluminacao":{"fonte":"Prancha 1"}}}
            """);
    }

    public void Dispose() => Directory.Delete(pasta,true);
    Cache Avaliar(bool forcar = false) => Cache.Avaliar(pasta,"ensaio",Modelo,"alto",forcar);
    void Registrar()
    {
        var c = Avaliar();
        Assert.True(c.PrecisaGerar);
        Gravar(Base,Resultado);
        c.Aplicar();
        c.Registrar();
    }

    [Fact]
    public void primeira_geracao_nao_copia_conteudo_para_o_recibo_e_acerto_preserva_os_bytes()
    {
        Registrar();
        var recibo = Ler(Recibo);
        Assert.DoesNotContain("Fictício",recibo);
        Assert.DoesNotContain("0001/2099",recibo);
        Assert.DoesNotContain("Prancha",recibo);
        var hora = File.GetLastWriteTimeUtc(Caminho(Base));
        var c = Avaliar();
        Assert.False(c.PrecisaGerar);
        Assert.Empty(c.Gerar);
        Assert.Contains("capa",c.Preservar);
        Assert.DoesNotContain("diagrama",c.Preservar);
        c.Aplicar();
        c.Registrar();
        Assert.Equal(Resultado,Ler(Base));
        Assert.Equal(hora,File.GetLastWriteTimeUtc(Caminho(Base)));
        Assert.Equal(recibo,Ler(Recibo));
    }

    [Fact]
    public void ordem_de_chaves_metadados_e_diagrama_oculto_nao_reabrem_a_capa()
    {
        Registrar();
        Gravar("itens-grupo-06.json","""
            {"itens":[{"referencia":"p. 1","situacao":"PENDENTE","id":"T"}],
             "blocos":{"diagrama":{"nota":"Nova descrição"},"indices":{"linhas":[{"texto":"Linha original"}]}},
             "revisao_registro":2,"sessao_agente":"outra","id_execucao":"ensaio","grupo":6}
            """);
        Gravar("grafica.json","arquivo fora do escopo");
        Gravar("auditoria-final.json","""
            {"id_execucao":"ensaio","situacao":"pendente","lotes":[{"dados_sha256":"outro"}]}
            """);
        Assert.False(Avaliar().PrecisaGerar);
    }

    [Fact]
    public void edicao_parcial_recompoe_somente_campos_ja_redigidos_e_respeita_a_heranca_dos_grupos()
    {
        Registrar();
        Mudar("itens-grupo-08.json",o=>o["blocos"]!["iluminacao"]!["fonte"]="Prancha 3");
        var c = Avaliar();
        Assert.True(c.PrecisaGerar);
        Assert.Contains("iluminacao",c.Gerar);
        Assert.Contains("capa",c.Preservar);
        Assert.Contains("indices",c.Preservar);
        Assert.Contains("iluminacao",c.Orientacao);
        Gravar(Base,"""
            {"capa":{"processo":"indevido"},"iluminacao":{"fonte":"Prancha 3"},
             "fontes":[{"rotulo":"Fonte","texto":"Prancha 3"}],"conclusao":"Rever a ventilação."}
            """);
        c.Aplicar();
        c.Registrar();
        var atual = Json(Base);
        Assert.Equal("0001/2099",atual["capa"]!["processo"]!.ToString());
        Assert.Equal("Prancha 3",atual["iluminacao"]!["fonte"]!.ToString());
        Assert.False(atual.ContainsKey("localizacao"));
        Assert.False(Avaliar().PrecisaGerar);
    }

    [Fact]
    public void projeto_modelo_execucao_esforco_e_pecas_nao_se_misturam()
    {
        Registrar();
        Assert.Empty(Cache.Avaliar(pasta,"ensaio","outro","alto").Preservar);
        Assert.Empty(Cache.Avaliar(pasta,"ensaio",Modelo,"baixo").Preservar);
        Assert.Throws<InvalidDataException>(()=>Cache.Avaliar(pasta,"outra",Modelo,"alto"));
        var entrada = Ler("entrada-editor.json");
        Mudar("entrada-editor.json",o=>o["processo"]!["requerente"]="Outro projeto");
        Assert.Empty(Avaliar().Preservar);
        Gravar("entrada-editor.json",entrada);
        Mudar("entrada-editor.json",o=>o["pecas"]![0]!["sha256"]=new string('b',64));
        Assert.Empty(Avaliar().Preservar);
        Gravar("entrada-editor.json",entrada);
        Mudar("itens-grupo-02.json",o=>o["id_execucao"]="outra");
        Assert.Throws<InvalidDataException>(()=>Avaliar());
    }

    [Theory]
    [InlineData("base")]
    [InlineData("sem-recibo")]
    [InlineData("recibo-invalido")]
    [InlineData("saida-invalida")]
    [InlineData("forcar")]
    public void nao_aproveita_saidas_sem_identidade_e_integridade_comprovadas(string caso)
    {
        Registrar();
        if (caso == "base") Gravar(Base,Resultado + " ");
        if (caso == "sem-recibo") File.Delete(Caminho(Recibo));
        if (caso == "recibo-invalido") Gravar(Recibo,"{");
        if (caso == "saida-invalida") Gravar(Base,"{}");
        var c = Avaliar(caso == "forcar");
        Assert.True(c.PrecisaGerar);
        Assert.Empty(c.Preservar);
    }

    [Fact]
    public void nao_congela_uma_capa_de_outro_processo_ou_com_campos_invalidos()
    {
        foreach (var texto in new[] { Resultado.Replace("0001/2099","0002/2099"),"{}", "[]", "{",
            Resultado.Replace("\"fontes\":","\"fontes\":[],\"fontes\":"), Resultado.Replace("\"conclusao\":","\"outra\":") })
        {
            var c = Avaliar();
            Gravar(Base,texto);
            Assert.Throws<InvalidDataException>(()=>c.Aplicar());
            Assert.Throws<InvalidDataException>(()=>c.Registrar());
            Assert.False(File.Exists(Caminho(Recibo)));
        }
    }

    [Fact]
    public void recusa_troca_dos_insumos_durante_a_geracao_ou_depois_da_aplicacao()
    {
        var c = Avaliar();
        Gravar(Base,Resultado);
        Mudar("itens-grupo-06.json",o=>o["itens"]![0]!["situacao"]="ATENDE");
        Assert.Throws<InvalidDataException>(()=>c.Aplicar());
        Registrar();
        c = Avaliar();
        c.Aplicar();
        Mudar("itens-grupo-02.json",o=>o["blocos"]!["localizacao"]!["situacao"]="REVISTA");
        Assert.Throws<InvalidDataException>(()=>c.Registrar());
        Assert.Contains("localizacao",Avaliar().Gerar);
    }

    [Fact]
    public void somente_o_ajuste_explicito_de_indices_pode_ocorrer_entre_aplicar_e_registrar()
    {
        Registrar();
        var c = Avaliar();
        c.Aplicar();
        Mudar(Base,o=>o["indices"]!["linhas"]![0]!["texto"]="Revisado");
        Assert.Throws<InvalidDataException>(()=>c.Registrar());
        c.Registrar(indicesRevisados:true);
        var d = Avaliar();
        Assert.False(d.PrecisaGerar);
        d.Aplicar();
        Mudar(Base,o=>o["conclusao"]="Alterada");
        Assert.Throws<InvalidDataException>(()=>d.Registrar(indicesRevisados:true));
        Assert.Empty(Avaliar().Preservar);
    }

    [Fact]
    public void ajustes_de_auditoria_e_controle_de_versao_tem_efeitos_diferentes()
    {
        Registrar();
        Gravar("auditoria-final.json","""
            {"id_execucao":"ensaio","correcoes":[{"id":"T","texto":"Conferir limite na ficha de índices."}]}
            """);
        var c = Avaliar();
        Assert.Contains("indices",c.Gerar);
        Assert.Contains("assinatura",c.Preservar);
        Gravar(Base,Resultado);
        c.Aplicar();
        c.Registrar();
        Mudar("auditoria-final.json",o=>o["revisao_integral"]=new JsonObject { ["situacao"]="concluida" });
        Assert.False(Avaliar().PrecisaGerar);
    }

    [Fact]
    public void sem_correcao_ou_objecao_nao_reabre_nada()
    {
        Registrar();
        Gravar("auditoria-final.json","""
            {"id_execucao":"ensaio","correcoes":[],"correcoes_necessarias":[],"objecoes_registradas":[],
             "sessao_agente":"troca","situacao":"concluida","itens":[{"id":"T","auditado":true}]}
            """);
        Assert.False(Avaliar().PrecisaGerar);
    }

    [Fact]
    public void ajustes_identificados_por_bloco_nao_pedem_novamente_todos_os_campos()
    {
        Registrar();
        Gravar("auditoria-final.json","""
            {"id_execucao":"ensaio","correcoes":[
              {"bloco":"assinatura","texto":"Conferir identificação disponível."},
              {"bloco":"diagrama","texto":"Apenas para o modelo com diagrama."}]}
            """);
        var c = Avaliar();
        Assert.Equal(["assinatura"],c.Gerar);
        Gravar(Base,"""{"assinatura":{"nome":"Técnico a confirmar","cargo":"Técnico"}}""");
        c.Aplicar();
        c.Registrar();
        Assert.Equal("Técnico a confirmar",Json(Base)["assinatura"]!["nome"]!.ToString());
        Assert.False(Avaliar().PrecisaGerar);
    }

    [Fact]
    public void analise_de_pecas_sem_alteracao_material_na_capa_preserva_bytes_e_ordem_anteriores()
    {
        Registrar();
        Mudar("itens-grupo-08.json",o=>o["blocos"]!["iluminacao"]!["fonte"]="Prancha 3");
        var c = Avaliar();
        Gravar(Base,"""
            {"fontes":[{"texto":"Prancha fictícia 1","rotulo":"Documento"}],"conclusao":"Verificar a indicação do lote."}
            """);
        c.Aplicar();
        c.Registrar();
        Assert.Equal(Resultado,Ler(Base));
        Assert.False(Avaliar().PrecisaGerar);
    }

    [Fact]
    public void rejeita_recibo_adulterado_registro_ambiguo_e_saida_com_identificacao_divergente()
    {
        Registrar();
        Mudar(Recibo,o=>o["blocos"]!["capa"]=new string('f',64));
        Assert.Empty(Avaliar().Preservar);
        var c = Avaliar();
        Mudar(Base,o=>o["id_execucao"]="outra");
        Assert.Throws<InvalidDataException>(()=>c.Aplicar());
        Gravar("matriz-evidencias.json","""
            {"id_execucao":"ensaio","grupos":[{"id":2,"id_execucao":"ensaio"},{"id":2,"id_execucao":"ensaio"}]}
            """);
        Assert.Throws<InvalidDataException>(()=>Avaliar());
        Gravar("matriz-evidencias.json","""
            {"id_execucao":"ensaio","grupos":[{"id":2,"id_execucao":"outra"}]}
            """);
        Assert.Throws<InvalidDataException>(()=>Avaliar());
    }

    [Fact]
    public void alteracao_em_evidencia_indireta_de_g6_atinge_os_indices_sem_invalidar_localizacao()
    {
        Gravar("matriz-evidencias.json","""
            {"id_execucao":"ensaio","grupos":[{"id":6,"id_execucao":"ensaio","evidencias_usadas":["indice"]}],
             "evidencias":{"indice":{"valor":2,"depende_de":["base"]},"base":{"valor":1,"depende_de":["indice"]}}}
            """);
        Registrar();
        Mudar("matriz-evidencias.json",o=>o["grupos"]![0]!["revisao_registro"]=2);
        Assert.False(Avaliar().PrecisaGerar);
        Mudar("matriz-evidencias.json",o=>o["evidencias"]!["base"]!["valor"]=9);
        var c = Avaliar();
        Assert.Contains("indices",c.Gerar);
        Assert.Contains("conclusao",c.Gerar);
        Assert.Contains("localizacao",c.Preservar);
        Assert.Contains("assinatura",c.Preservar);
    }

    [Fact]
    public void sem_geracao_rejeita_uma_troca_de_saida_antes_de_aplicar()
    {
        Registrar();
        var c = Avaliar();
        Gravar(Base,Resultado+" ");
        Assert.Throws<InvalidDataException>(()=>c.Aplicar());
        Assert.Throws<InvalidDataException>(()=>c.Registrar());
    }

    [Fact]
    public void mudanca_no_resultado_de_um_item_reflete_nos_pontos_a_confirmar_da_capa()
    {
        Registrar();
        Mudar("itens-grupo-08.json",o=>o["itens"]=JsonNode.Parse("""[{"id":"T8","situacao":"PENDENTE"}]"""));
        var c = Avaliar();
        Assert.Contains("capa",c.Gerar);
        Assert.Contains("iluminacao",c.Gerar);
        Assert.Contains("conclusao",c.Gerar);
        Assert.Contains("indices",c.Preservar);
    }

    [Fact]
    public void ocultar_o_diagrama_elimina_o_campo_sem_gerar_dados()
    {
        var c = Avaliar();
        Gravar(Base,Resultado);
        Mudar(Base,o=>o["diagrama"]=new JsonObject { ["nota"]="Antiga" });
        c.Aplicar();
        c.Registrar();
        Assert.False(Json(Base).ContainsKey("diagrama"));
        Assert.False(Avaliar().PrecisaGerar);
    }

    [Theory]
    [InlineData("correcoes","resolvida")]
    [InlineData("correcoes","atendida")]
    [InlineData("correcoes_necessarias","superada")]
    [InlineData("correcoes_necessarias","corrigida")]
    [InlineData("objecoes_registradas","superada")]
    [InlineData("objecoes_registradas",null)]
    public void ressalva_ja_superada_nao_gera_nova_chamada(string chave,string? situacao)
    {
        Registrar();
        var pedido=new JsonObject { ["id"]="T",["texto"]="Conferir cota da prancha." };
        if (situacao==null) pedido["resolvida"]=true;
        else pedido["situacao"]=situacao;
        Gravar("auditoria-final.json",new JsonObject { ["id_execucao"]="ensaio", [chave]=new JsonArray(pedido) }.ToJsonString());
        var antes=Ler(Recibo);
        var c=Avaliar();
        Assert.False(c.PrecisaGerar);
        c.Aplicar();
        c.Registrar();
        Assert.Equal(antes,Ler(Recibo));
        Assert.Equal(Resultado,Ler(Base));
    }

    [Theory]
    [InlineData(1,"historico_reanalise localizacao")]
    [InlineData(2,"indices localizacao diagrama")]
    [InlineData(5,"indices diagrama iluminacao")]
    [InlineData(6,"indices diagrama")]
    [InlineData(7,"indices diagrama")]
    [InlineData(8,"iluminacao")]
    [InlineData(11,"")]
    public void id_final_na_conferencia_limita_a_ressalva_ativa_aos_blocos_dependentes(int grupo,string relacionados)
    {
        Mudar("entrada-editor.json",o=>o["diagrama_no_relatorio"]=true);
        Gravar("conferencia.json",$$"""
            {"id_execucao":"ensaio","itens":[{"id":"final","grupo":{{grupo}}},{"id":"encerrado","grupo":1}]}
            """);
        Registrar();
        Gravar("auditoria-final.json","""
            {"id_execucao":"ensaio","correcoes":[{"id":"encerrado","texto":"Conferir a fonte.","resolvida":true}],
             "objecoes_registradas":[{"item":"final","texto":"Verificar informação na folha."}]}
            """);
        var c=Avaliar();
        Assert.Equal(("capa fontes conclusao "+relacionados).Split(' ',StringSplitOptions.RemoveEmptyEntries).Order(),c.Gerar.Order());
        Assert.Contains("config",c.Preservar);
        Assert.Contains("assinatura",c.Preservar);
        Gravar(Base,Resultado);
        c.Aplicar();
        c.Registrar();
        Assert.False(Avaliar().PrecisaGerar);
        Assert.DoesNotContain("Verificar informação",Ler(Recibo));
    }

    [Fact]
    public void baixa_de_uma_correcao_revisada_preserva_as_demais_e_reabertura_exige_novo_exame()
    {
        Gravar("conferencia.json","""
            {"id_execucao":"ensaio","itens":[{"id":"T","grupo":6},{"id":"outro","grupo":8}]}
            """);
        Gravar("auditoria-final.json","""
            {"id_execucao":"ensaio","correcoes":[{"id":"T","texto":"Conferir limite."},{"id":"outro","texto":"Conferir iluminação."}]}
            """);
        Registrar();
        Assert.False(Avaliar().PrecisaGerar);
        Mudar("auditoria-final.json",o=>o["correcoes"]![0]!["situacao"]="superada");
        var c=Avaliar();
        Assert.False(c.PrecisaGerar);
        c.Aplicar();
        c.Registrar();
        Assert.False(Avaliar().PrecisaGerar);
        Mudar("auditoria-final.json",o=>o["correcoes"]![0]!.AsObject().Remove("situacao"));
        c=Avaliar();
        Assert.Contains("indices",c.Gerar);
        Assert.Contains("iluminacao",c.Preservar);
        Assert.Contains("localizacao",c.Preservar);
        Mudar("auditoria-final.json",o=>o["correcoes"]!.AsArray().RemoveAt(0));
        Assert.False(Avaliar().PrecisaGerar);
        Mudar("auditoria-final.json",o=>o["correcoes"]![0]!["texto"]="Revisar a origem da leitura.");
        c=Avaliar();
        Assert.Contains("indices",c.Preservar);
        Assert.Contains("iluminacao",c.Gerar);
    }

    [Fact]
    public void sem_vinculo_confiavel_a_ressalva_permanece_ampla()
    {
        Registrar();
        Gravar("auditoria-final.json","""
            {"id_execucao":"ensaio","correcoes":[{"id":"nao-localizado","texto":"Conferir iluminação."}]}
            """);
        Assert.Equal(["assinatura","config"],Avaliar().Preservar.Order());
        Gravar("conferencia.json","""
            {"id_execucao":"ensaio","itens":[{"id":"nao-localizado","grupo":8},{"id":"nao-localizado","grupo":1}]}
            """);
        Assert.Equal(["assinatura","config"],Avaliar().Preservar.Order());
    }

    [Fact]
    public void reaproveita_recibo_anterior_integro_sem_chamada_e_detecta_adulteracao_da_lista_de_pedidos()
    {
        Registrar();
        Mudar(Recibo,o=>
        {
            o["versao"]=1;
            o.Remove("pedidos");
            var ordenados=o["blocos"]!.AsObject().OrderBy(p=>p.Key,StringComparer.Ordinal).ToDictionary();
            o["blocos_sha256"]=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(ordenados)));
        });
        var c=Avaliar();
        Assert.False(c.PrecisaGerar);
        c.Aplicar();
        c.Registrar();
        Assert.Equal(2,(int)Json(Recibo)["versao"]!);
        Assert.Equal(Resultado,Ler(Base));
        Mudar(Recibo,o=>o["pedidos"]!.AsArray().Add(new string('a',64)));
        Assert.Empty(Avaliar().Preservar);
    }

    [Theory]
    [InlineData("principal")]
    [InlineData("T")]
    public void item_consolidado_preserva_os_grupos_de_origem_e_o_principal(string id)
    {
        Gravar("conferencia.json","""
            {"id_execucao":"ensaio","itens":[{"id":"principal","grupo":8}],
             "correspondencia_ids":{"T":{"principal":"principal","motivo":"Mesmo objeto."}}}
            """);
        Registrar();
        Gravar("auditoria-final.json",$$"""
            {"id_execucao":"ensaio","correcoes":[{"id":"{{id}}","texto":"Conferir as duas representações."}]}
            """);
        var c=Avaliar();
        Assert.Contains("indices",c.Gerar);
        Assert.Contains("iluminacao",c.Gerar);
        Assert.Contains("historico_reanalise",c.Preservar);
        Assert.Contains("localizacao",c.Preservar);
    }

    [Fact]
    public void montar_conferencia_compativel_nao_invalida_mas_novo_pedido_durante_a_montagem_invalida()
    {
        Gravar("auditoria-final.json","""
            {"id_execucao":"ensaio","correcoes":[{"id":"T","texto":"Conferir a posição."}]}
            """);
        var c=Avaliar();
        Gravar(Base,Resultado);
        c.Aplicar();
        Gravar("conferencia.json","""
            {"id_execucao":"ensaio","itens":[{"id":"T","grupo":6}]}
            """);
        c.Registrar();
        c=Avaliar();
        Assert.False(c.PrecisaGerar);
        c.Aplicar();
        Mudar("auditoria-final.json",o=>o["correcoes"]![0]!["texto"]="Conferir os recuos.");
        Assert.Throws<InvalidDataException>(()=>c.Registrar());
        Assert.Contains("indices",Avaliar().Gerar);
        Mudar("conferencia.json",o=>o["itens"]![0]!["grupo"]=8);
        Assert.Equal(["assinatura","config"],Avaliar().Preservar.Order());
    }

    [Fact]
    public void nova_leitura_exige_os_pontos_a_confirmar_antes_de_registrar()
    {
        Mudar("entrada-editor.json",o=>o["leitura_por_secao_ia"]=true);
        var c=Avaliar();
        Assert.DoesNotContain("iluminacao",c.Gerar);
        Assert.Contains("sem gravar iluminacao",c.Orientacao);
        Gravar(Base,Resultado);
        Mudar(Base,o=>
        {
            var capa=o["capa"]!;
            capa["data"]="01/01/2099";
            capa["rotulo_data"]="Data da avaliação";
            capa["quadros"]=new JsonArray(Enumerable.Range(1,4).Select(i=>(JsonNode)new JsonObject
                { ["titulo"]="Quadro "+i, ["destaque"]="Área",["apoio"]="Prancha",["cor"]="g" }).ToArray());
        });
        Assert.Throws<InvalidDataException>(()=>c.Aplicar());
        Mudar(Base,o=>o["capa"]!["pontos_confirmar"]="—");
        Assert.Throws<InvalidDataException>(()=>c.Aplicar());
        Mudar(Base,o=>o["capa"]!["pontos_confirmar"]="Altura da edificação • alinhamento");
        Mudar(Base,o=>o["iluminacao"]=new JsonObject {["abrangencia"]=new JsonArray("Substituição")});
        c.Aplicar();
        Assert.False(Json(Base).ContainsKey("iluminacao"));
        c.Registrar();
        Assert.False(Avaliar().PrecisaGerar);

        // Simula um recibo íntegro de uma montagem anterior ao complemento.
        Mudar(Base,o=>o["capa"]!.AsObject().Remove("pontos_confirmar"));
        Mudar(Recibo,o=>o["saida_sha256"]=Convert.ToHexStringLower(
            System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Caminho(Base)))));
        c=Avaliar();
        Assert.Equal(["capa"],c.Gerar);
        Assert.Contains("indices",c.Preservar);
        Assert.Throws<InvalidDataException>(()=>c.Aplicar());
    }
}
