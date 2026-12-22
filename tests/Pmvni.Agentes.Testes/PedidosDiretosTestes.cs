using Xunit;

namespace Pmvni.Agentes.Testes;

public class PedidosDiretosTestes
{
    const string Plugin = @"C:\pasta com espaços\análise";
    const string Id = "execucao-teste-19";

    [Fact]
    public void Retomada_pede_os_pontos_da_ficha_sem_renovar_o_teto_ou_aceitar_pendencias_automaticamente()
    {
        var textos = new HashSet<string>();
        for (var n = 1; n <= 15; n++)
        {
            var p = OrquestradorAnalise.PedidoDeRetomadaDaFicha(n,Id,"Verifique a fonte.");
            Assert.Contains($"grupo-{n:00}.json",p);
            Assert.Contains(Id,p);
            Assert.Contains("Não desconte do teto de provas úteis",p);
            Assert.Contains("IDs que têm evidência nova",p);
            Assert.Contains("mantenha o estado pendente",p);
            Assert.Contains("Verifique a fonte.",p);
            Assert.DoesNotContain("Astra",p);
            Assert.True(textos.Add(p.Split('\n')[1]));
        }
        Assert.Throws<ArgumentOutOfRangeException>(()=>OrquestradorAnalise.PedidoDeRetomadaDaFicha(16,Id,""));
    }

    static void SessaoDireta(string pedido)
    {
        Assert.Contains($"id_execucao=\"{Id}\"", pedido);
        Assert.Contains("entrada-editor.json", pedido);
        Assert.Contains("pedido_para_ia", pedido);
        Assert.Contains("sem spawn", pedido);
        Assert.Contains("sem pedir confirmação", pedido);
        Assert.Contains("UTF-8", pedido);
        Assert.DoesNotContain("spawn_agent", pedido);
        Assert.DoesNotContain("SKILL.md", pedido);
        Assert.DoesNotContain("gerar-rpmvni.mjs", pedido);
    }

    [Fact]
    public void Todo_grupo_tem_contexto_integral_roteiro_e_conferencia_final_dos_proprios_arquivos()
    {
        for (int grupo = 1; grupo <= 15; grupo++)
        {
            var p = OrquestradorAnalise.PedidoDoGrupoDireto(Plugin, Id, grupo, "");
            SessaoDireta(p);
            Assert.Contains($"node '{Path.Combine(Plugin, "scripts", "contexto-grupo.mjs")}' {grupo}", p);
            Assert.Contains("sem truncar", p);
            Assert.Contains($"conferir-grupo.mjs {grupo} --roteiro", p);
            Assert.Contains($"grupo-{grupo:00}.json", p);
            Assert.Contains($"itens-grupo-{grupo:00}.json", p);
            Assert.Contains("evidencias_usadas", p);
            var nome = p.IndexOf($"itens-grupo-{grupo:00}.json", StringComparison.Ordinal);
            Assert.True(p.LastIndexOf($"conferir-grupo.mjs {grupo}", StringComparison.Ordinal) > nome);
            Assert.Contains("ok=true", p);
            Assert.Contains("sem opções", p);
            Assert.Contains("não grave o roteiro", p);
            Assert.DoesNotContain("Retomada dirigida", p);
        }
    }

    [Theory]
    [InlineData(1, "inventario-pecas.json", "historico_reanalise")]
    [InlineData(2, "consulta-qgis.json", "localizacao")]
    [InlineData(5, "transcricao-pranchas.json", "cotas")]
    public void Grupos_iniciais_registram_a_primeira_prova_sem_esperar_o_fim_da_leitura(int grupo, string arquivo, string conteudo)
    {
        var p = OrquestradorAnalise.PedidoDoGrupoDireto(Plugin, Id, grupo, "");
        Assert.Contains("etapas.mjs --fontes", p);
        Assert.Contains("etapas.mjs --ler", p);
        Assert.Contains("primeira leitura útil", p);
        Assert.Contains($"provas-{grupo:00}.json", p);
        Assert.Contains($"conferir-grupo.mjs {grupo} --registrar", p);
        Assert.Contains(arquivo, p);
        Assert.Contains(conteudo, p);
    }

    [Fact]
    public void Consolidacao_usa_resultados_anteriores_sem_nova_varredura_de_anexos()
    {
        var p = OrquestradorAnalise.PedidoDoGrupoDireto(Plugin, Id, 15, "");
        Assert.Contains("matriz.mjs --resumo", p);
        Assert.Contains("montar-dados.mjs --candidatos", p);
        Assert.Contains("montar-dados.mjs --lacunas", p);
        Assert.Contains("oito controles", p);
        Assert.DoesNotContain("etapas.mjs --ler", p);
        Assert.DoesNotContain("provas-15.json", p);
    }

    [Fact]
    public void Grafica_confere_as_duas_vistas_e_identifica_as_provas_sem_assumir_o_perfil()
    {
        var p = OrquestradorAnalise.PedidoDaGraficaDireta(Plugin, Id, "");
        SessaoDireta(p);
        Assert.Contains(Plugin, p);
        foreach (var termo in new[] { "perfil-grafica.json", "composicao-grafica.md", "grafica.json", "planta",
                 "volumetria", "SVG", "PNG", "sha256_png", "conferencia_visual", "largura_mm", "terra_vetorial" })
            Assert.Contains(termo, p);
        Assert.DoesNotContain("gpt-", p);
        Assert.DoesNotContain("montar-dados.mjs", p);
    }

    [Fact]
    public void Capa_grava_somente_a_base_sem_montar_auditar_ou_inventar_data()
    {
        var p = OrquestradorAnalise.PedidoDaCapaDireta(Plugin, Id, " ");
        SessaoDireta(p);
        Assert.Contains(Plugin, p);
        foreach (var termo in new[] { "dados-base.json", "dados_modelo.json", "relatorio-editavel.md",
                 "redacao-institucional.md", "capa.processo", "Data do protocolo a confirmar", "localizacao",
                 "indices", "fontes", "conclusao", "assinatura" })
            Assert.Contains(termo, p);
        Assert.DoesNotContain("montar-dados.mjs", p);
        Assert.DoesNotContain("Retomada dirigida", p);
        Assert.Contains("diagrama.planta.imagem", p);
        Assert.Contains("diagrama.volumetria.imagem", p);
        Assert.Contains("arquivo_png", p);
        Assert.Contains("itens-grupo-06.json", p);
    }

    [Fact]
    public void Pendencia_e_repassada_uma_vez_sem_refazer_lotes()
    {
        const string ajustes = "G05-03 · Corrija apenas a cota do corte B.\nMantenha as demais medições.";
        foreach (var pedido in new[]
        {
            OrquestradorAnalise.PedidoDoGrupoDireto(Plugin, Id, 5, ajustes),
            OrquestradorAnalise.PedidoDaGraficaDireta(Plugin, Id, ajustes),
            OrquestradorAnalise.PedidoDaCapaDireta(Plugin, Id, ajustes),
        })
        {
            Assert.Contains("Retomada dirigida", pedido);
            Assert.Contains("sem refazer lotes", pedido);
            Assert.Equal(2, pedido.Split(ajustes, StringSplitOptions.None).Length);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    public void Recusa_numero_sem_grupo_no_kit(int n) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => OrquestradorAnalise.PedidoDoGrupoDireto(Plugin, Id, n, ""));

    [Fact]
    public void Caminho_do_contexto_e_literal_e_identidade_do_pedido_nao_admite_uma_segunda_linha()
    {
        const string pasta = @"C:\kit d'água $PMVNI";
        var p = OrquestradorAnalise.PedidoDoGrupoDireto(pasta, Id, 2, "");
        Assert.Contains($"node '{Path.Combine(pasta.Replace("'", "''"), "scripts", "contexto-grupo.mjs")}' 2", p);
        Assert.Throws<ArgumentException>(() => OrquestradorAnalise.PedidoDoGrupoDireto(pasta, "", 2, ""));
        Assert.Throws<ArgumentException>(() => OrquestradorAnalise.PedidoDaCapaDireta(pasta, "id\ninstrucao", ""));
        Assert.Throws<ArgumentException>(() => OrquestradorAnalise.PedidoDaGraficaDireta(" ", Id, ""));
    }
}
