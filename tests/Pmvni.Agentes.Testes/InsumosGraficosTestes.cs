using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class InsumosGraficosTestes
{
    sealed class Cena : IDisposable
    {
        readonly PastaTeste pasta = Ambiente.PastaDeTeste("insumos-graficos");
        internal string Pasta => pasta.Caminho;
        internal string Arquivo(string nome) => Path.Combine(Pasta, nome);
        internal bool Registrar() => OrquestradorAnalise.RegistrarInsumosGraficos(Pasta, "ensaio");
        internal bool Atual() => OrquestradorAnalise.GraficaAtual(Pasta, "ensaio");
        internal JsonObject Grafica { get; }
        internal JsonObject Ler(string nome) => JsonNode.Parse(File.ReadAllText(Arquivo(nome)))!.AsObject();
        internal void Gravar(string nome, object dados) => File.WriteAllText(Arquivo(nome), JsonSerializer.Serialize(dados));
        internal void Salvar() => Gravar("grafica.json", Grafica);
        internal JsonObject Fonte(string nome) => new()
        {
            ["arquivo"] = nome, ["sha256"] = EstadoDisco.Ler(Arquivo(nome)).Sha256.ToLowerInvariant()
        };
        internal Cena()
        {
            File.WriteAllText(Arquivo("id-execucao.txt"), "ensaio");
            Gravar("inventario-pecas.json", new[] { new { peca = "projeto.pdf", pagina = 1 } });
            Gravar("transcricao-pranchas.json", new { id_execucao = "ensaio", pranchas = new[] { new { cotas = new[] { 5.1, 3.4 } } } });
            Gravar("grupo-06.json", new { id_execucao = "ensaio", id = 6, evidencias_usadas = new[] { "area" }, medidas = new { altura = 5 } });
            Gravar("itens-grupo-06.json", new { grupo = 6, blocos = new { indices = new { linhas = new[] { new { icone = "pav", projeto = "2 pisos" } } } } });
            Gravar("grupo-07.json", new { id = 7, achados = new[] { new { id = "A", fato = "recuo de 2 m" } } });
            Gravar("itens-grupo-07.json", new { grupo = 7, itens = new[] { new { id = "A", verificacao = "recuo de 2 m" } } });
            Gravar("matriz-evidencias.json", new
            {
                id_execucao = "ensaio", grupos = Array.Empty<object>(),
                evidencias = new { area = new { tipo = "calculado", valor = 20, depende_de = new[] { "lado" } },
                    lado = new { grupo = 5, valor = 4 }, alheia = new { grupo = 9, valor = 2 } }
            });
            File.WriteAllText(Arquivo("fonte.pdf"), "Prancha sintética");
            Grafica = new JsonObject { ["id_execucao"] = "ensaio", ["sessao_agente"] = Guid.NewGuid().ToString("D"),
                ["modelo"] = "modelo-teste", ["esforco"] = "medium" };
            foreach (var nome in new[] { "planta", "volumetria" })
            {
                File.WriteAllText(Arquivo(nome + ".svg"), $"<svg><title>{nome}</title></svg>");
                File.WriteAllText(Arquivo(nome + ".png"), "imagem " + nome);
                Grafica[nome] = new JsonObject
                {
                    ["origem"] = "terra_vetorial", ["situacao"] = "conferida",
                    ["arquivo_png"] = nome + ".png", ["sha256_png"] = Fonte(nome + ".png")["sha256"]!.DeepClone(),
                    ["geometria"] = Fonte(nome + ".svg"), ["fontes"] = new JsonArray(Fonte("fonte.pdf")),
                    ["conferencia_visual"] = new JsonObject { ["comparacao_fontes"] = "Contorno e cotas verificados.",
                        ["legibilidade"] = "Legenda legível.", ["largura_mm"] = 80 }
                };
            }
            Salvar();
        }
        internal static JsonObject Limitacao(string motivo = "Faltam os cortes necessários para identificar os níveis.") => new()
        {
            ["situacao"] = "indisponivel", ["motivo"] = motivo, ["evidencia"] = "Lista de peças e prancha de implantação, página 1."
        };
        public void Dispose() => pasta.Dispose();
    }

    [Fact]
    public void Controle_independente_preserva_os_arquivos_e_a_conferencia_do_relatorio()
    {
        using var c = new Cena();
        var originais = Directory.GetFiles(c.Pasta).ToDictionary(f => f, File.ReadAllText);
        Assert.True(OrquestradorAnalise.VistasNaExecucao(c.Pasta, "ensaio"));
        Assert.True(c.Registrar());
        Assert.True(c.Atual());
        Assert.False(OrquestradorAnalise.GraficaAtual(c.Pasta, "outra"));
        Assert.False(OrquestradorAnalise.RegistrarInsumosGraficos(c.Pasta, "outra"));
        Assert.True(c.Atual());
        foreach (var (arquivo, dados) in originais) Assert.Equal(dados, File.ReadAllText(arquivo));
        var controle = Assert.Single(Directory.GetFiles(c.Pasta).Except(originais.Keys));
        Assert.Equal("insumos-graficos.json", Path.GetFileName(controle));
        Assert.DoesNotContain("recuo", File.ReadAllText(controle));
        File.WriteAllText(controle, "{}");
        Assert.False(c.Atual());
        Assert.True(c.Registrar());
        Assert.True(c.Atual());
    }

    [Fact]
    public void Prancha_historica_nos_documentos_auxiliares_invalida_o_desenho_se_mudar()
    {
        using var c = new Cena();
        void Entrada(char v) => c.Gravar("entrada-editor.json",
            new { pecas = new[] { new { relativo="referencia.PDF", categoria="outros_documentos", sha256=new string(v,64) } } });
        Entrada('a');
        Assert.True(c.Registrar());
        Assert.True(c.Atual());
        Entrada('b');
        Assert.False(c.Atual());
    }

    [Fact]
    public void Metadados_formatacao_e_outras_provas_nao_consumem_nova_sessao()
    {
        using var c = new Cena();
        Assert.True(c.Registrar());
        c.Gravar("grupo-06.json", new { medidas = new { altura = 5.0 }, evidencias_usadas = new[] { "area" },
            id = 6, id_execucao = "ensaio", auditoria = "conferida", revisao_registro = 8, perfil_efetivo = new { sessao = "nova" },
            sessao_agente = "nova", modelo = "outro", esforco = "high" });
        var m = c.Ler("matriz-evidencias.json");
        m["evidencias"]!["alheia"]!["valor"] = 88;
        m["atribuicoes"] = new JsonObject { ["ocupado"] = 8 };
        c.Gravar("matriz-evidencias.json", m);
        File.AppendAllText(c.Arquivo("inventario-pecas.json"), "\r\n");
        c.Gravar("grupo-09.json", new { fato = "Fora do desenho" });
        Assert.True(c.Atual());
        m["evidencias"]!["lado"]!["valor"] = 8;
        c.Gravar("matriz-evidencias.json", m);
        Assert.False(c.Atual());
    }

    [Theory]
    [InlineData("inventario-pecas.json", """[{"peca":"revisao.pdf","pagina":1}]""")]
    [InlineData("transcricao-pranchas.json", """{"pranchas":[{"cotas":[6.1,3.4]}]}""")]
    [InlineData("grupo-06.json", """{"id":6,"medidas":{"altura":6},"evidencias_usadas":["area"]}""")]
    [InlineData("itens-grupo-06.json", """{"grupo":6,"blocos":{"indices":{"linhas":[{"icone":"pav","projeto":"3 pisos"}]}}}""")]
    [InlineData("grupo-07.json", """{"id":7,"achados":[{"id":"A","fato":"recuo de 4 m"}]}""")]
    [InlineData("itens-grupo-07.json", """{"grupo":7,"itens":[{"id":"A","verificacao":"recuo de 4 m"}]}""")]
    public void Insumo_mudou_mesmo_com_a_mesma_data(string nome, string conteudo)
    {
        using var c = new Cena();
        Assert.True(c.Registrar());
        var caminho = c.Arquivo(nome);
        var antes = File.GetLastWriteTimeUtc(caminho);
        File.WriteAllText(caminho, conteudo);
        File.SetLastWriteTimeUtc(caminho, antes);
        Assert.False(c.Atual());
        Assert.True(c.Registrar());
        Assert.True(c.Atual());
        File.Delete(caminho);
        Assert.False(c.Atual());
    }

    [Theory]
    [InlineData("planta.svg")]
    [InlineData("volumetria.svg")]
    [InlineData("planta.png")]
    [InlineData("volumetria.png")]
    [InlineData("fonte.pdf")]
    public void Cada_prova_e_revalidada_mesmo_com_controle(string nome)
    {
        using var c = new Cena();
        Assert.True(c.Registrar());
        File.AppendAllText(c.Arquivo(nome), "mudou");
        Assert.False(c.Atual());
        Assert.False(c.Registrar());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Indisponibilidade_justificada_so_reutiliza_a_mesma_base(bool ambas)
    {
        using var c = new Cena();
        if (ambas) c.Grafica["planta"] = Cena.Limitacao("Implantação não apresentada.");
        c.Grafica["volumetria"] = Cena.Limitacao();
        c.Salvar();
        Assert.False(c.Atual());
        Assert.True(c.Registrar());
        Assert.True(c.Atual());
        if (!ambas)
        {
            File.AppendAllText(c.Arquivo("planta.svg"), "x");
            Assert.False(c.Atual());
        }
        else
        {
            c.Gravar("transcricao-pranchas.json", new { pranchas = new[] { new { vista = "corte novo" } } });
            Assert.False(c.Atual());
        }
    }

    [Theory]
    [InlineData("pendente", "Faltam os cortes.", true)]
    [InlineData("indisponivel", "Falha de execução do desenho.", true)]
    [InlineData("indisponivel", "O rasterizador falhou.", true)]
    [InlineData("indisponivel", "Tempo limite excedido ao ler os cortes.", true)]
    [InlineData("indisponivel", "Sem cortes.", false)]
    [InlineData("indisponivel", "", true)]
    [InlineData("indisponivel", "A confirmar", true)]
    [InlineData("indisponivel", "Sem tempo para verificar a planta.", true)]
    [InlineData("indisponivel", "Serviço indisponível. Sem retorno para a planta.", true)]
    [InlineData("indisponivel", "Pedido de IA não concluído.", true)]
    [InlineData("indisponivel", "A execução falhou, sem imagem.", true)]
    [InlineData("indisponivel", "Não foi possível.", true)]
    [InlineData("indisponivel", "Sem retorno do processo gráfico.", true)]
    public void Recusa_erro_operacional_e_ausencia_sem_fundamento(string situacao, string motivo, bool evidencia)
    {
        using var c = new Cena();
        var v = Cena.Limitacao(motivo);
        v["situacao"] = situacao;
        if (!evidencia) v.Remove("evidencia");
        c.Grafica["volumetria"] = v;
        c.Salvar();
        Assert.False(c.Registrar());
        Assert.False(c.Atual());
        Assert.False(File.Exists(c.Arquivo("insumos-graficos.json")));
    }

    [Fact]
    public void Legado_so_admite_duas_vistas_completas_mais_novas_que_a_base()
    {
        using var c = new Cena();
        var data = DateTime.UtcNow.AddMinutes(-10);
        foreach (var a in Directory.GetFiles(c.Pasta)) File.SetLastWriteTimeUtc(a, data);
        foreach (var nome in new[] { "planta.png", "volumetria.png", "grafica.json" })
            File.SetLastWriteTimeUtc(c.Arquivo(nome), data.AddMinutes(2));
        Assert.True(c.Atual());
        Assert.False(File.Exists(c.Arquivo("insumos-graficos.json")));
        File.SetLastWriteTimeUtc(c.Arquivo("planta.png"), data.AddMinutes(-2));
        Assert.False(c.Atual());
        File.SetLastWriteTimeUtc(c.Arquivo("planta.png"), data.AddMinutes(2));
        File.SetLastWriteTimeUtc(c.Arquivo("grupo-07.json"), data.AddMinutes(3));
        Assert.False(c.Atual());
        File.SetLastWriteTimeUtc(c.Arquivo("grupo-07.json"), data);
        Assert.True(c.Atual());
        File.WriteAllText(c.Arquivo("planta.svg"), "outra geometria");
        Assert.False(c.Atual());
    }

    [Fact]
    public void Nao_aceita_sessao_sem_anotacao_troca_de_execucao_ou_hash_alheio()
    {
        using var c = new Cena();
        c.Grafica.Remove("sessao_agente");
        c.Salvar();
        Assert.False(c.Registrar());
        c.Grafica["sessao_agente"] = Guid.NewGuid().ToString("D");
        c.Salvar();
        Assert.True(c.Registrar());
        File.WriteAllText(c.Arquivo("id-execucao.txt"), "outra");
        Assert.False(c.Atual());
        Assert.False(c.Registrar());
        File.WriteAllText(c.Arquivo("id-execucao.txt"), "ensaio");
        c.Grafica["planta"]!["fontes"]![0]!["arquivo"] = "../externo.pdf";
        c.Salvar();
        Assert.False(c.Registrar());
        Assert.False(c.Atual());
    }

    [Fact]
    public void Ausencia_das_pecas_exige_busca_e_muda_com_a_entrada_de_projeto()
    {
        using var c = new Cena();
        c.Grafica["planta"] = Cena.Limitacao("Sem implantação no projeto.");
        c.Grafica["volumetria"] = Cena.Limitacao();
        c.Grafica["volumetria"]!["evidencia"] = "Pendente";
        c.Salvar();
        Assert.False(c.Registrar());
        c.Grafica["volumetria"]!["evidencia"] = "Não consta";
        c.Salvar();
        Assert.False(c.Registrar());
        c.Grafica["volumetria"] = Cena.Limitacao();
        c.Salvar();
        void Entrada(string hash, string caminho, string pedido = "") => c.Gravar("entrada-editor.json",
            new { pedido_para_ia = pedido, pecas = new[] { new { relativo = "prancha.pdf", categoria = "projetos", sha256 = hash, caminho } } });
        Entrada(new string('a',64),"origem");
        Assert.True(c.Registrar());
        Entrada(new string('a',64),"cópia");
        Assert.True(c.Atual());
        Entrada(new string('b',64),"cópia");
        Assert.False(c.Atual());
        Assert.True(c.Registrar());
        Entrada(new string('b',64),"cópia","Considerar outro corte.");
        Assert.False(c.Atual());
    }

    [Fact]
    public void Recusa_fonte_vazia_e_refaz_conferencia_se_prova_da_ausencia_mudar()
    {
        using var c = new Cena();
        File.WriteAllText(c.Arquivo("vazio.pdf"),"");
        c.Grafica["planta"]!["fontes"] = new JsonArray(c.Fonte("vazio.pdf"));
        c.Salvar();
        Assert.False(c.Registrar());
        var limite = Cena.Limitacao();
        limite["fontes"] = new JsonArray(c.Fonte("fonte.pdf"));
        c.Grafica["planta"] = limite;
        c.Grafica["volumetria"] = Cena.Limitacao();
        c.Salvar();
        Assert.True(c.Registrar());
        File.AppendAllText(c.Arquivo("fonte.pdf"), "revisada");
        Assert.False(c.Atual());
    }

    [Fact]
    public void Recibo_do_editor_deve_identificar_a_sessao_grafica_sem_ambiguidade()
    {
        using var c = new Cena();
        var sessao = (string)c.Grafica["sessao_agente"]!;
        void Recibo(params string[] funcoes) => c.Gravar("sessoes-editor.json",
            new { id_execucao = "ensaio", sessoes = funcoes.Select(funcao => new { id = sessao, funcao }) });
        Recibo("grupo-01");
        Assert.False(c.Registrar());
        Recibo("grafica","grupo-01");
        Assert.False(c.Registrar());
        Recibo("grafica");
        Assert.True(c.Registrar());
        Assert.True(c.Atual());
        c.Grafica["planta"]!["conferencia_visual"]!["largura_mm"] = 0;
        c.Salvar();
        Assert.False(c.Registrar());
        Assert.False(c.Atual());
    }

    [Fact]
    public void Insumos_invalidos_e_pendencia_explicita_nao_sao_reutilizados()
    {
        using var c = new Cena();
        c.Grafica["situacao"] = "pendente";
        c.Salvar();
        Assert.False(c.Registrar());
        c.Grafica.Remove("situacao");
        c.Salvar();
        Assert.True(c.Registrar());
        File.WriteAllText(c.Arquivo("grupo-06.json"), """{"id":6,"id_execucao":"outra"}""");
        Assert.False(c.Atual());
        File.WriteAllText(c.Arquivo("grupo-06.json"), """{"id":6,"altura":5,"altura":6}""");
        Assert.False(c.Atual());
        Assert.False(c.Registrar());
    }
}
