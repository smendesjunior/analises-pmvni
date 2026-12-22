using System.Buffers.Binary;
using System.Text.Json.Nodes;
using Pmvni.Revisao;
using Xunit;
using static Pmvni.Agentes.OrquestradorAnalise;

namespace Pmvni.Agentes.Testes;

public sealed class ConfiabilidadeInventarioVisualTestes : IDisposable
{
    const string Execucao = "inventario-sintetico", Modelo = "perfil-de-teste";
    readonly PastaTeste raiz = Ambiente.PastaDeTeste("inventario-regressao");
    readonly string pasta;
    readonly CacheDeVistas cache;
    readonly List<string> pedidos = [];
    readonly List<string> sessoes = [];
    string texto = "--- página 1 ---\nDesenho de teste.";
    string[] ids = ["OF-A"];
    Action<JsonObject>? mudar;
    string? recibo;
    int prontas;
    string Inventario => Path.Combine(pasta,"inventario-vistas-ia.json");
    string Registro => Path.Combine(pasta,"sessoes-editor.json");

    public ConfiabilidadeInventarioVisualTestes()
    {
        pasta = Directory.CreateDirectory(Path.Combine(raiz,"execucao")).FullName;
        var arquivo = Path.Combine(raiz,"anexo.pdf");
        File.WriteAllText(arquivo,"%PDF-ensaio");
        var fonte = new JsonObject { ["categoria"]="projetos", ["caminho"]=arquivo,
            ["relativo"]="anexo.pdf", ["sha256"]=EstadoDisco.Ler(arquivo).Sha256 };
        File.WriteAllText(Path.Combine(pasta,"entrada-editor.json"),new JsonObject { ["pecas"]=new JsonArray(fonte) }.ToJsonString());
        cache = new CacheDeVistas(pasta,Preparar);
    }

    public void Dispose() => raiz.Dispose();

    Task<JsonObject> Preparar(string script, string[] args)
    {
        var dir = Directory.CreateDirectory(Path.Combine(raiz,"cache-pecas",(++prontas).ToString("x64"))).FullName;
        var png = Path.Combine(dir,"pagina.png");
        var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aVnUAAAAASUVORK5CYII=");
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16,4),780);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20,4),900);
        File.WriteAllBytes(png,bytes);
        File.WriteAllText(Path.Combine(dir,"sha256"),EstadoDisco.Ler(png).Sha256);
        return Task.FromResult(new JsonObject { ["arquivo"]=png });
    }

    Task<JsonObject> Perguntar(string pedido, JsonObject formato, IReadOnlyList<string> imagens)
    {
        pedidos.Add(pedido);
        var sessao = Guid.NewGuid().ToString("D");
        sessoes.Add(sessao);
        if (recibo is not null)
        {
            var perfil = new PerfilDoPlugin(recibo == "modelo" ? "outro-modelo" : Modelo,
                recibo == "esforco" && pedidos.Count == 2 ? "low" : "high");
            RegistrarSessaoDaFila(pasta,recibo == "execucao" ? "outra" : Execucao,recibo == "grupo" ? "grupo-02" : "grupo-01",
                recibo == "sessao" ? Guid.NewGuid().ToString("D") : sessao,perfil,false,recibo is "grupo" or "ficha" ? null : "inventario-ia");
        }
        var resposta = new JsonObject { ["id_sessao"]=sessao };
        foreach (var chave in formato["required"]!.AsArray())
        {
            var folha = JsonNode.Parse("""
                {
                  "tipo":"prancha","identificacao":"Desenho","legibilidade":"legivel","papel":"Implantação",
                  "versao":"proposta","prancha":"ARQ-01","leitura_documental":"Lote com um acesso.",
                  "evidencia":"Legenda do desenho.","limitacao":"",
                  "vistas":[{"id":"v1","nome":"Implantação","tipo":"implantacao","evidencia":"Contorno.",
                  "ids":[],"grupos":[2,3],"x":10,"y":10,"largura":980,"altura":980}]
                }
                """)!.AsObject();
            folha["vistas"]![0]!["ids"] = new JsonArray(ids.Select(id => (JsonNode)id).ToArray());
            mudar?.Invoke(folha);
            resposta[chave!.ToString()] = folha;
        }
        return Task.FromResult(resposta);
    }

    Task<JsonObject> Executar(bool retomar = false) => InventariarVistasAsync(pasta,Execucao,Modelo,cache,
        (_,_) => Task.FromResult(texto),Perguntar,default,
        new JsonArray(ids.Select(id => (JsonNode)new JsonObject { ["id"]=id }).ToArray()),retomar);

    [Theory]
    [InlineData("Protocolo nº","12345678901")]
    [InlineData("Processo","12345678901234")]
    [InlineData("Inscrição imobiliária","12345678901234")]
    [InlineData("Inscricao municipal n.","12345678901")]
    public async Task Numero_tecnico_ambiguo_e_ocultado_sem_perder_a_leitura_ou_cobrar_outra_chamada(string rotulo,string numero)
    {
        texto += $" {rotulo} {numero}.";
        mudar = f =>
        {
            f["leitura_documental"] = $"{rotulo} {numero}, entrada pelo sul.";
            f["vistas"]![0]!["evidencia"] = $"Carimbo com {rotulo} {numero}.";
        };
        var r = await Executar();
        Assert.Single(pedidos);
        Assert.Equal("completo",r["estado"]!.ToString());
        Assert.Contains("entrada pelo sul", r["paginas"]![0]!["leitura_documental"]!.ToString());
        Assert.DoesNotContain(numero,pedidos[0]);
        Assert.DoesNotContain(numero,File.ReadAllText(Inventario));
        Assert.Equal(sessoes[0],r["paginas"]![0]!["id_sessao"]!.ToString());
    }

    [Theory]
    [InlineData("12345678901")]
    [InlineData("CPF12345678901")]
    [InlineData("CNPJ 12345678901234")]
    [InlineData("Protocolo CPF 12345678901")]
    [InlineData("Processo {cpf-teste}")]
    [InlineData("x@sigilo.invalid")]
    public async Task Identificadores_pessoais_ou_sem_contexto_nao_entram_no_inventario(string privado)
    {
        privado=DocumentoSintetico.Preencher(privado);
        texto += " " + privado;
        mudar = f => f["leitura_documental"] = $"Titular {privado}.";
        var r = await Executar();
        Assert.Equal("parcial",r["estado"]!.ToString());
        Assert.Equal(2,pedidos.Count);
        Assert.All(pedidos,p => Assert.DoesNotContain(privado,p));
        Assert.DoesNotContain(privado,File.ReadAllText(Inventario));
        await Executar(true);
        Assert.Equal(2,pedidos.Count);
    }

    [Fact]
    public async Task Texto_sem_separador_e_apoio_da_peca_e_nao_prova_de_paginacao()
    {
        texto = "TRECHO-SINTETICO CPF 00000000000";
        var r = await Executar();
        Assert.Contains("TRECHO-SINTETICO",Assert.Single(pedidos));
        Assert.DoesNotContain("00000000000",pedidos[0]);
        Assert.DoesNotContain("Texto desta página",pedidos[0]);
        Assert.Equal("[1]",r["paginacao_incerta"]!.ToJsonString());
        Assert.Equal("parcial",r["estado"]!.ToString());
    }

    [Fact]
    public async Task Incluir_ocorrencia_exige_leitura_nova_mas_mudar_ordem_nao()
    {
        var antes = await Executar();
        ids = ["OF-A","OF-B"];
        var atual = await Executar();
        Assert.Equal(2,pedidos.Count);
        Assert.NotEqual(antes["catalogo"]!.ToString(),atual["catalogo"]!.ToString());
        Assert.Equal(sessoes[1],atual["paginas"]![0]!["id_sessao"]!.ToString());
        Assert.Equal(2,atual["paginas"]![0]!["vistas"]![0]!["ids"]!.AsArray().Count);
        ids = ["OF-B","OF-A"];
        await Executar();
        Assert.Equal(2,pedidos.Count);
    }

    [Fact]
    public async Task Remover_ocorrencia_descarta_so_o_vinculo_obsoleto_da_folha_disponivel()
    {
        ids = ["OF-A","OF-B"];
        await Executar();
        ids = ["OF-B"];
        var r = await Executar();
        Assert.Single(pedidos);
        Assert.Equal("completo",r["estado"]!.ToString());
        Assert.Equal(sessoes[0],r["paginas"]![0]!["id_sessao"]!.ToString());
        Assert.Equal("OF-B",Assert.Single(r["paginas"]![0]!["vistas"]![0]!["ids"]!.AsArray())!.ToString());
    }

    [Fact]
    public async Task Catalogo_novo_nao_herda_falha_ja_corrigida_nem_atesta_pagina_interrompida()
    {
        mudar = f => { if (pedidos.Count is 1 or 4) f["papel"]=""; };
        await Executar();
        ids = ["OF-A","OF-C"];
        mudar = _ => throw new InvalidDataException("Serviço interrompido.");
        await Assert.ThrowsAsync<InvalidDataException>(() => Executar());
        var parcial = JsonNode.Parse(File.ReadAllText(Inventario))!;
        Assert.Equal("parcial",parcial["estado"]!.ToString());
        Assert.Null(parcial["paginas"]![0]!["id_sessao"]);
        mudar = f => { if (pedidos.Count == 4) f["papel"]=""; };
        var r = await Executar(true);
        Assert.Equal("completo",r["estado"]!.ToString());
        Assert.Equal(5,r["solicitacoes"]!.GetValue<int>());
    }

    [Fact]
    public async Task Folha_omitida_na_troca_de_catalogo_preserva_o_orcamento_da_nova_leitura()
    {
        var completo = texto + "\n--- página 2 ---\nOutra vista.";
        texto = completo;
        ids = ["OF-A","OF-B"];
        mudar = f => { if (pedidos.Count is 2 or 4) f["papel"]=""; };
        await Executar();
        Assert.Equal(3,pedidos.Count);
        ids = ["OF-B"];
        texto = "--- página 1 ---\nDesenho de teste.";
        var parcial = await Executar(true);
        Assert.Equal("pendente",parcial["paginas"]![1]!["leitura"]!.ToString());
        Assert.Equal(3,pedidos.Count);
        texto = completo;
        var fim = await Executar(true);
        Assert.Equal("completo",fim["estado"]!.ToString());
        Assert.Equal(5,fim["solicitacoes"]!.GetValue<int>());
    }

    [Fact]
    public async Task Lotes_de_um_perfil_guardam_a_origem_de_cada_folha_e_conferem_o_recibo_ao_reabrir()
    {
        texto += "\n--- página 2 ---\nOutra vista.";
        recibo = "valido";
        var r = await Executar();
        Assert.Equal(2,sessoes.Distinct().Count());
        for (int i=0;i<2;i++)
        {
            Assert.Equal(sessoes[i],r["paginas"]![i]!["id_sessao"]!.ToString());
            Assert.Equal(i+1,r["paginas"]![i]!["lote_leitura"]!.GetValue<int>());
        }
        var registro = JsonNode.Parse(File.ReadAllText(Registro))!;
        registro["sessoes"]![1]!["modelo"] = "outro";
        File.WriteAllText(Registro,registro.ToJsonString());
        await Assert.ThrowsAsync<InvalidDataException>(() => Executar());
        File.Delete(Registro);
        await Assert.ThrowsAsync<InvalidDataException>(() => Executar());
        Assert.Equal(2,pedidos.Count);
    }

    [Theory]
    [InlineData("grupo")]
    [InlineData("modelo")]
    [InlineData("sessao")]
    [InlineData("ficha")]
    [InlineData("execucao")]
    [InlineData("esforco")]
    public async Task Recibo_contraditorio_nao_pode_completar_o_inventario(string caso)
    {
        recibo = caso;
        if (caso == "esforco") texto += "\n--- página 2 ---\nOutra vista.";
        await Assert.ThrowsAsync<InvalidDataException>(() => Executar());
        var estado = JsonNode.Parse(File.ReadAllText(Inventario))!["estado"];
        Assert.Equal("parcial",estado!.ToString());
    }
}
