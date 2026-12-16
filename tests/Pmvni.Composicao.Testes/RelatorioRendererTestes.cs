using System.Text;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Composicao.Testes;

public class RelatorioRendererTestes : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "pmvni-render-" + Guid.NewGuid().ToString("N"));
    private readonly ModeloCarregado _modelo = ModeloOficial.Carregar();

    public RelatorioRendererTestes() => Directory.CreateDirectory(_pasta);

    public void Dispose()
    {
        try { Directory.Delete(_pasta, true); } catch (IOException) { /* limpeza do temporário: não derruba o teste */ }
    }

    /// <summary>Grava dados_modelo.json (e as imagens que ele cita) na pasta temporária, depois de aplicar <paramref name="ajuste"/> ao texto.</summary>
    private string GravarModelo(Func<string, string>? ajuste = null)
    {
        File.WriteAllBytes(Path.Combine(_pasta, "exemplo_mapa.png"), ModeloOficial.LerArquivo("exemplo_mapa.png"));
        File.WriteAllBytes(Path.Combine(_pasta, "exemplo_figura.png"), ModeloOficial.LerArquivo("exemplo_figura.png"));
        var json = Encoding.UTF8.GetString(ModeloOficial.LerArquivo("dados_modelo.json"));
        var caminho = Path.Combine(_pasta, "dados.json");
        File.WriteAllText(caminho, ajuste is null ? json : ajuste(json), new UTF8Encoding(false));
        return caminho;
    }

    private ResultadoRender RenderizarQuadroDaCapa(string campo, string texto, bool previa = false)
    {
        var caminho = Path.Combine(Referencias.Pasta, "..", "corpus", "sem_opcionais.json");
        var dados = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes(caminho))!;
        dados["capa"]!["quadros"]![1]![campo] = texto;
        return RelatorioRenderer.Renderizar(Encoding.UTF8.GetBytes(dados.ToJsonString()), caminho,
            new(false, previa, UsarProfissionalLocal: false, EditarTextos: previa), _modelo);
    }

    [Theory]
    [InlineData(true, "")]
    [InlineData(false, "")]
    [InlineData(false, "  ")]
    public void quadro_sem_apoio_mantem_o_destaque_na_previa_e_na_publicacao(bool previa, string apoio)
    {
        var r = RenderizarQuadroDaCapa("apoio", apoio, previa);
        Assert.True(r.Ok, string.Join(", ", r.Erros));
        Assert.Contains("Residencial multifamiliar", r.Html);
        Assert.DoesNotContain("8 unidades • 3 pavimentos", r.Html);
    }

    [Theory]
    [InlineData("titulo", "")]
    [InlineData("destaque", "")]
    [InlineData("apoio", "—")]
    public void publicacao_recusa_quadro_sem_titulo_ou_destaque_e_marcador_no_apoio(string campo, string texto)
    {
        var r = RenderizarQuadroDaCapa(campo, texto);
        Assert.Equal($"Campo de publicação sem conteúdo: capa.quadros[2].{campo}", Assert.Single(r.Erros));
    }

    [Fact]
    public void Figuras_da_previa_tem_referencias_distintas_quando_colidem_com_um_id_gerado()
    {
        var caminho = GravarModelo(json =>
        {
            var dados = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
            var figuras = dados["figuras"]!.AsArray();
            var modelo = figuras[0]!.DeepClone().AsObject();
            figuras.Clear();
            modelo.Remove("id");
            var primeira = modelo.DeepClone();
            primeira["id"] = "figura-2";
            figuras.Add(primeira);
            figuras.Add(modelo);
            return dados.ToJsonString();
        });
        var r = RelatorioRenderer.Renderizar(caminho, new(false, true), _modelo);
        Assert.True(r.Ok, string.Join(", ", r.Erros));
        Assert.Equal(["figura-2", "figura-2-2"], r.Refs.Where(x => x.Seletor == ".fig").Select(x => x.Id));
    }

    /// <summary>Troca só a n-ésima (1ª = 1) ocorrência de <paramref name="de"/>.</summary>
    private static string TrocarNesima(string texto, string de, string por, int n)
    {
        var pos = -1;
        for (var i = 0; i < n; i++)
        {
            pos = texto.IndexOf(de, pos + 1, StringComparison.Ordinal);
            Assert.True(pos >= 0, "trecho não encontrado: " + de);
        }
        return texto[..pos] + por + texto[(pos + de.Length)..];
    }

    [Theory]
    [InlineData("terra_vetorial", false, true)]
    [InlineData("terra_vetorial", true, false)]
    [InlineData("relatorio_pdf", false, false)]
    public void legenda_do_mapa_aparece_uma_vez_abaixo_da_imagem(string origem, bool incorporada, bool exibirLegenda)
    {
        var arquivo = GravarModelo(json =>
        {
            var dados = System.Text.Json.Nodes.JsonNode.Parse(json)!;
            var loc = dados["localizacao"]!;
            loc["origem_grafica"] = origem;
            loc["legenda_na_imagem"] = incorporada;
            return dados.ToJsonString();
        });
        var r = RelatorioRenderer.Renderizar(arquivo, new OpcoesRender(false, true), _modelo);
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        var mapa = r.Html.IndexOf("<div class=\"lmapa", StringComparison.Ordinal);
        var detalhes = r.Html.IndexOf("<div class=\"lside\">", mapa, StringComparison.Ordinal);
        var legenda = "<div class=\"lleg\">";
        Assert.Equal(exibirLegenda ? 1 : 0, r.Html.Split(legenda).Length - 1);
        if (exibirLegenda) Assert.Contains(legenda, r.Html[mapa..detalhes]);
    }

    [Fact]
    public void na_tela_de_edicao_o_mapa_leva_a_chave_do_bloco_da_localizacao_e_o_impresso_nao()
    {
        var arquivo = GravarModelo();
        var tela = RelatorioRenderer.Renderizar(arquivo, new OpcoesRender(false, true, EditarTextos: true), _modelo);
        Assert.True(tela.Ok, string.Join("; ", tela.Erros));
        var bloco = tela.Html.IndexOf("<div class=\"locblk", StringComparison.Ordinal);
        var img = tela.Html.IndexOf("<img data-texto-modelo=\"", bloco, StringComparison.Ordinal);
        Assert.True(img > bloco);
        var chave = tela.Html[(img + "<img data-texto-modelo=\"".Length)..].Split('"')[0];
        Assert.True(tela.Textos.ContainsKey(chave));
        Assert.True(tela.Html.IndexOf("data-texto-modelo=\"" + chave + "\"", bloco, StringComparison.Ordinal) < img); // o primeiro texto do bloco
        var impresso = RelatorioRenderer.Renderizar(arquivo, new OpcoesRender(false, true), _modelo);
        Assert.Contains("<img alt=\"Mapa de localização do lote na base municipal\"", impresso.Html);
    }

    private static string ComEdificacoes(string json)
    {
        var dados = System.Text.Json.Nodes.JsonNode.Parse(json)!;
        dados["localizacao"]!["edificacoes"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {"linhas":[{"numero":1,"inscricao":"02010220033001","cadastro":"Residencial • Casa","area_unidade":"150,00 m²","projecao":"120,00 m²","esta":true},
                       {"numero":2,"inscricao":"02010220033002","cadastro":"Comercial","area_unidade":"80,00 m²","projecao":"60,00 m²","esta":false}],
             "total":"Total (2 blocos; 2 unidades com área no cadastro)","total_area_unidades":"230,00 m²","total_projecao":"180,00 m²",
             "bci":[{"rotulo":"Nº de pavimentos","valor":"2"}]}
            """);
        return dados.ToJsonString();
    }

    [Fact]
    public void localizacao_mostra_edificacoes_existentes_com_totais()
    {
        var r = RelatorioRenderer.Renderizar(GravarModelo(ComEdificacoes), new OpcoesRender(false, true), _modelo);
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        Assert.Contains("<h2>EDIFICAÇÕES EXISTENTES</h2>", r.Html);
        Assert.Contains("02010220033001 <i class=\"lchip g\">ESTA</i>", r.Html);
        Assert.DoesNotContain("02010220033002 <i class=\"lchip g\">ESTA</i>", r.Html);
        Assert.Contains("<b>Total (2 blocos; 2 unidades com área no cadastro)</b>", r.Html);
        Assert.Contains("<b>230,00 m²</b>", r.Html);
        Assert.Contains("<b>180,00 m²</b>", r.Html);
        Assert.Contains("Edificação no BCI", r.Html);
        Assert.True(r.Html.IndexOf("EDIFICAÇÕES EXISTENTES", StringComparison.Ordinal) < r.Html.IndexOf("<h2>ANÁLISE</h2>", StringComparison.Ordinal));

        var sem = RelatorioRenderer.Renderizar(GravarModelo(), new OpcoesRender(false, true), _modelo);
        Assert.DoesNotContain("EDIFICAÇÕES EXISTENTES", sem.Html);
    }

    [Fact]
    public void edificacoes_nao_deslocam_os_textos_editaveis_do_modelo()
    {
        // Os textos salvos de uma revisão são chaveados pela posição; o bloco novo fica fora da numeração.
        var sem = RelatorioRenderer.Renderizar(GravarModelo(), new OpcoesRender(false, true, EditarTextos: true), _modelo);
        var com = RelatorioRenderer.Renderizar(GravarModelo(ComEdificacoes), new OpcoesRender(false, true, EditarTextos: true), _modelo);
        Assert.True(sem.Ok && com.Ok, string.Join("; ", sem.Erros.Concat(com.Erros)));
        Assert.Equal(sem.Textos.OrderBy(t => t.Key).Select(t => t.Key + "=" + t.Value),
                     com.Textos.OrderBy(t => t.Key).Select(t => t.Key + "=" + t.Value));
        Assert.Contains("<h2>EDIFICAÇÕES EXISTENTES</h2>", com.Html);
        Assert.Contains("<div class=\"sec edificacoes\">", com.Html);
        Assert.Contains("<table class=\"tb edificacoes\">", com.Html);
        Assert.Contains("<table class=\"lft bci-pares edificacoes\">", com.Html);
        Assert.Single(com.Refs, r => r.Seletor == ".sec" && r.Rotulo == "EDIFICAÇÕES EXISTENTES");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void texto_da_revisao_substitui_apenas_o_quadro_de_edificacoes(bool editar)
    {
        var opcoes = new OpcoesRender(false, true, EditarTextos: editar);
        var original = RelatorioRenderer.Renderizar(GravarModelo(ComEdificacoes), opcoes, _modelo);
        var caminho = GravarModelo(json =>
        {
            var dados = System.Text.Json.Nodes.JsonNode.Parse(ComEdificacoes(json))!;
            dados["localizacao"]!["edificacoes"]!["texto"] = "Não há edificação no lote. <Conferência> & revisão.";
            return dados.ToJsonString();
        });
        var r = RelatorioRenderer.Renderizar(caminho, opcoes, _modelo);
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        Assert.Equal(original.Refs, r.Refs);
        Assert.Equal(original.Textos.Keys, r.Textos.Keys);
        Assert.Contains("<h2>EDIFICAÇÕES EXISTENTES</h2><p>Não há edificação no lote. &lt;Conferência&gt; &amp; revisão.</p>", r.Html);
        Assert.DoesNotContain("Projeção das edificações desenhadas", r.Html);
        Assert.DoesNotContain("02010220033002", r.Html);
        Assert.DoesNotContain("<b>230,00 m²</b>", r.Html);
        Assert.DoesNotContain("Edificação no BCI", r.Html);
        Assert.DoesNotContain("data-pmvni-linha", r.Html);
        Assert.DoesNotContain("data-campo=", r.Html);
    }

    [Fact]
    public void tabela_de_vaos_distingue_conta_nominal_da_conclusao_tecnica()
    {
        var r = RelatorioRenderer.Renderizar(GravarModelo(), new OpcoesRender(false, true), _modelo);
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        Assert.Contains("<span class=\"pill g\"><i></i>Conta nominal confere</span>", r.Html);
        Assert.Contains("overflow-wrap: anywhere; word-break: break-word", r.Html);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void iluminacao_sem_calculo_mostra_justificativa_e_preserva_textos_seguintes(bool editar)
    {
        var opcoes = new OpcoesRender(false, true, EditarTextos: editar);
        var original = RelatorioRenderer.Renderizar(GravarModelo(), opcoes, _modelo);
        var caminho = GravarModelo(json =>
        {
            var dados = System.Text.Json.Nodes.JsonNode.Parse(json)!;
            dados["iluminacao"] = System.Text.Json.Nodes.JsonNode.Parse("""
                {"fonte":"Projeto","ambientes":[],"sem_calculo":{"motivo":"Não há cotas <úteis>","evidencia":"Folha A01 & A02"}}
                """);
            return dados.ToJsonString();
        });
        var r = RelatorioRenderer.Renderizar(caminho, opcoes, _modelo);
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        Assert.Contains("Não há cotas &lt;úteis&gt;", r.Html);
        Assert.Contains("Folha A01 &amp; A02", r.Html);
        Assert.DoesNotContain("<table class=\"tb ilu\">", r.Html);
        if (editar)
        {
            var chave = Assert.Single(original.Textos, p => p.Value.Original == "CONCLUSÃO").Key;
            Assert.Equal("CONCLUSÃO", r.Textos[chave].Original);
        }
    }

    [Fact]
    public void refs_por_ordem_com_id_ausente()
    {
        // 1º item com id próprio, 2º sem id, 3º com id vazio; 1ª figura com id.
        const string tituloItem = "\"titulo\": \"[Título curto do item]\"";
        var caminho = GravarModelo(j =>
        {
            var t = TrocarNesima(j, tituloItem, tituloItem + ", \"id\": \"IT-A\"", 1);
            t = TrocarNesima(t, tituloItem, tituloItem + ", \"id\": \"\"", 3);
            return TrocarNesima(t, "\"prancha\": \"ARQ XX/XX\"", "\"prancha\": \"ARQ XX/XX\", \"id\": \"FIG-A\"", 1);
        });
        var r = RelatorioRenderer.Renderizar(caminho, new OpcoesRender(Instrucoes: false, Rascunho: true), _modelo);

        Assert.True(r.Ok, string.Join("; ", r.Erros));
        var cards = r.Refs.Where(x => x.Seletor == ".card").ToList();
        Assert.Equal(new[] { "IT-A", "item-2", "item-3" }, cards.Select(c => c.Id));
        Assert.Equal(new[] { 0, 1, 2 }, cards.Select(c => c.Indice));
        var figs = r.Refs.Where(x => x.Seletor == ".fig").ToList();
        Assert.Single(figs);
        Assert.Equal("FIG-A", figs[0].Id);
    }

    [Fact]
    public void refs_usam_item_n_quando_falta_id()
    {
        var caminho = GravarModelo();
        var r = RelatorioRenderer.Renderizar(caminho, new OpcoesRender(false, true), _modelo);
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        Assert.Equal(new[] { "item-1", "item-2", "item-3" }, r.Refs.Where(x => x.Seletor == ".card").Select(c => c.Id));
        Assert.Equal(new[] { "figura-1" }, r.Refs.Where(x => x.Seletor == ".fig").Select(c => c.Id));
    }

    [Fact]
    public void refs_de_secoes_em_ordem_com_rotulo_do_h2()
    {
        var r = RelatorioRenderer.Renderizar(GravarModelo(), new OpcoesRender(false, true), _modelo);
        var secoes = r.Refs.Where(x => x.Seletor == ".sec").ToList();
        Assert.Equal(
            new[]
            {
                "LOCALIZAÇÃO NA BASE MUNICIPAL", "ANÁLISE", "ÍNDICES URBANÍSTICOS",
                "ILUMINAÇÃO E VENTILAÇÃO", "IMAGENS DO PROJETO", "FONTES E REFERÊNCIAS", "CONCLUSÃO",
            },
            secoes.Select(s => s.Rotulo));
        Assert.Equal(Enumerable.Range(1, secoes.Count).Select(n => "secao-" + n), secoes.Select(s => s.Id));
        Assert.Equal(Enumerable.Range(0, secoes.Count), secoes.Select(s => s.Indice));
    }

    [Fact]
    public void html_nao_contem_data_ref()
    {
        var r = RelatorioRenderer.Renderizar(GravarModelo(), new OpcoesRender(false, true), _modelo);
        Assert.True(r.Ok);
        Assert.DoesNotContain("data-ref", r.Html);
        Assert.StartsWith("<!doctype html>", r.Html);
    }

    [Fact]
    public void erros_de_conferencia_impedem_render()
    {
        // O modelo cru tem textos entre colchetes: sem rascunho, a conferência recusa.
        var r = RelatorioRenderer.Renderizar(GravarModelo(), new OpcoesRender(false, false), _modelo);
        Assert.False(r.Ok);
        Assert.NotEmpty(r.Erros);
        Assert.Contains(r.Erros, e => e.StartsWith("Campos ainda não preenchidos"));
        Assert.Equal("", r.Html);
        Assert.Empty(r.Refs);
    }

    [Fact]
    public void icones_desconhecidos_nao_substituem_o_relatorio_pela_previa_em_texto()
    {
        string ComIcones(string ambiente, string indice) => GravarModelo(json =>
        {
            var dados = System.Text.Json.Nodes.JsonNode.Parse(json)!;
            dados["iluminacao"]!["ambientes"]![0]!["icone"] = ambiente;
            dados["indices"]!["linhas"]![0]!["icone"] = indice;
            return dados.ToJsonString();
        });
        var caminho = ComIcones("janela", "indice-novo");
        var bytes = File.ReadAllBytes(caminho);
        var op = new OpcoesRender(false, true, ImagensSoNaPasta: true, EditarTextos: true);
        var previa = RelatorioRenderer.PreviaParaRevisao(bytes, caminho, op, _modelo);
        Assert.NotEmpty(previa.Refs);
        Assert.DoesNotContain("Prévia em texto", previa.Html);
        var esperado = ComIcones("sun", "plot");
        Assert.Equal(RelatorioRenderer.Renderizar(esperado, op, _modelo).Html, previa.Html);
        Assert.Equal(previa.Html, RelatorioRenderer.Renderizar(bytes, caminho, op, _modelo).Html);
    }

    [Fact]
    public void referencias_de_achados_nao_sao_campos_de_modelo()
    {
        var dados = new Dictionary<string, object?>
        {
            ["conclusao"] = "Ver [[G03-02]]. [Campo obrigatório] [[GXX-02]] [[G04-01] [[OF-VISIVEL]]",
            ["_conferencia_chatgpt"] = new Dictionary<string, object?> { ["evidencia"] = "Ver [[G01-VERSAO]] e [[OF-TITULARIDADE]]." },
        };
        var erros = Pmvni.Composicao.Kit.Conferencia.Conferir(dados, _ => true, rascunho: false);
        var erro = Assert.Single(erros, e => e.StartsWith("Campos ainda não preenchidos", StringComparison.Ordinal));
        Assert.DoesNotContain("[[G03-02]", erro);
        Assert.DoesNotContain("G01-VERSAO", erro);
        Assert.DoesNotContain("OF-TITULARIDADE", erro);
        Assert.Contains("OF-VISIVEL", erro);
        Assert.Contains("[Campo obrigatório]", erro);
        Assert.Contains("[[GXX-02]", erro);
        Assert.Contains("[[G04-01]", erro);
    }

    [Fact]
    public void imagem_ausente_e_erro_de_conferencia()
    {
        var caminho = GravarModelo();
        File.Delete(Path.Combine(_pasta, "exemplo_figura.png"));
        var r = RelatorioRenderer.Renderizar(caminho, new OpcoesRender(false, true), _modelo);
        Assert.False(r.Ok);
        Assert.Contains(r.Erros, e => e.Contains("imagem não encontrada"));
    }

    [Fact]
    public void instrucoes_acrescentam_os_blocos_amarelos()
    {
        var sem = RelatorioRenderer.Renderizar(GravarModelo(), new OpcoesRender(false, true), _modelo);
        var com = RelatorioRenderer.Renderizar(GravarModelo(), new OpcoesRender(true, false), _modelo);
        Assert.True(com.Ok, string.Join("; ", com.Erros));
        Assert.DoesNotContain("Como usar este modelo", sem.Html);
        Assert.Contains("Como usar este modelo", com.Html);
        Assert.Contains("Use um verbo no infinitivo por frase", com.Html);
        Assert.Contains("balão amarelo da janela do item", com.Html);
        Assert.DoesNotContain("balão amarelo da janela do item", sem.Html);
    }
}
