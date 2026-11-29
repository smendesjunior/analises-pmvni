using System.Text.Json.Nodes;
using Pmvni.App;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>A janela da capa (docs/esbocos-janela/7-capa.png): a linha <c>capa/01</c> expõe tipo, data, processo, requerente, protocolo,
/// os quatro quadros (cor, título, destaque, apoio) e os pontos a confirmar. Cada texto se edita e se grava como os das tabelas; a cor só
/// aceita as classes do modelo (g, y), a data fica no formato do kit (dd/mm/aaaa) e o tipo é ANÁLISE ou REANÁLISE.</summary>
public class CapaEditavelTestes
{
    static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();
    const string Capa = TabelasRevisao.ProtocoloCapa;

    static ConteudoPacote Importar()
    {
        var caminho = Ambiente.Corpus("curto.json");
        return Importador.Importar(File.ReadAllBytes(caminho), caminho, Modelo, Ambiente.Contexto());
    }

    static SessaoRevisao Sessao() { var c = Importar(); return new(c.Projeto, c.Historico, Ambiente.Contexto()); }

    static JsonObject CapaGerada(Projeto p) => JsonFiel.Ler(DadosEfetivos.Gerar(p).Json)["capa"]!.AsObject();

    [Fact]
    public void a_capa_expoe_todos_os_textos_na_ordem_da_janela()
    {
        var p = Importar().Projeto;
        var caminhos = TabelasRevisao.Caminhos(TabelasRevisao.Original(p, Capa)!);
        Assert.Equal(new[]
        {
            "rotulo_data", "data", "processo", "requerente", "protocolo",
            "quadros/0/cor", "quadros/0/titulo", "quadros/0/destaque", "quadros/0/apoio",
            "quadros/1/cor", "quadros/1/titulo", "quadros/1/destaque", "quadros/1/apoio",
            "quadros/2/cor", "quadros/2/titulo", "quadros/2/destaque", "quadros/2/apoio",
            "quadros/3/cor", "quadros/3/titulo", "quadros/3/destaque", "quadros/3/apoio",
            "pontos_confirmar",
        }, caminhos);
        Assert.Equal("ANÁLISE", TabelasRevisao.TextoOriginal(p, Capa, "rotulo_data"));
        Assert.Equal("g", TabelasRevisao.TextoOriginal(p, Capa, "quadros/0/cor"));
        Assert.Equal("CAPA", TabelasRevisao.Rotulo(Capa));
        Assert.Equal("Quadro 2 — cor", TabelasRevisao.NomeDoCampo("quadros/1/cor"));
        Assert.Equal("Requerente", TabelasRevisao.NomeDoCampo("requerente"));
        // As orientações da janela da capa (7-capa.png).
        Assert.Equal("Número e ano do processo, no formato 00000/0000.", OrientacaoDosCampos.Para("processo", Capa));
        Assert.StartsWith("Escolha a cor no menu", OrientacaoDosCampos.DaCapa("quadro"));
        Assert.StartsWith("Escolha no menu a prancha", OrientacaoDosCampos.Para("prancha", "fig_01"));
    }

    [Theory]
    [InlineData("processo", "9002/2026")]
    [InlineData("requerente", "FULANO DE TAL")]
    [InlineData("protocolo", "Data de protocolo a confirmar nos autos")]
    [InlineData("pontos_confirmar", "Contenções e afastamentos.")]
    [InlineData("rotulo_data", "REANÁLISE")]
    [InlineData("data", "27/11/2026")]
    [InlineData("quadros/2/titulo", "AUTORIA")]
    [InlineData("quadros/2/destaque", "Autoria indicada pelo registro CAU")]
    [InlineData("quadros/2/apoio", "Conferir a grafia do autor.")]
    [InlineData("quadros/2/cor", "g")]
    public void cada_campo_da_capa_se_edita_grava_e_desfaz(string campo, string texto)
    {
        var s = Sessao();
        var antes = CapaGerada(s.Projeto).DeepClone();
        s.Aplicar(new DefinirCampo(Capa, campo, texto));
        Assert.Equal(texto, TabelasRevisao.No(CapaGerada(s.Projeto), campo)!.GetValue<string>());
        Assert.Equal(texto, TabelasRevisao.TextoEfetivo(s.Projeto, Capa, campo));
        // O original não muda; o projeto.json guarda a revisão e reabre igual.
        Assert.Equal(TabelasRevisao.TextoOriginal(s.Projeto, Capa, campo), TabelasRevisao.No(s.Projeto.Documento["capa"], campo)!.GetValue<string>());
        var lido = ProjetoJson.Ler(ProjetoJson.Escrever(s.Projeto));
        Assert.Equal(texto, TabelasRevisao.TextoEfetivo(lido, Capa, campo));
        s.Desfazer();
        Assert.True(JsonNode.DeepEquals(antes, CapaGerada(s.Projeto)));
    }

    [Theory]
    [InlineData("r")]
    [InlineData("verde")]
    [InlineData("G")]
    public void cor_fora_das_classes_do_modelo_e_recusada(string cor)
    {
        var s = Sessao();
        var e = Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirCampo(Capa, "quadros/0/cor", cor)));
        Assert.Contains("verde ou amarelo", e.Message);
        Assert.Equal(new[] { "g", "y" }, TabelasRevisao.CoresDosQuadros.Select(c => c.Codigo));
    }

    [Theory]
    [InlineData("2026-11-27")]
    [InlineData("27/11/26")]
    [InlineData("31/02/2026")]
    [InlineData("amanhã")]
    public void data_fora_do_formato_do_kit_e_recusada(string data)
    {
        var s = Sessao();
        var e = Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirCampo(Capa, "data", data)));
        Assert.Contains("dd/mm/aaaa", e.Message);
        Assert.Equal("27/11/2026", TabelasRevisao.DataDaCapa(new DateTime(2026, 11, 27)));
        Assert.Equal(new DateTime(2026, 11, 27), TabelasRevisao.LerDataDaCapa("27/11/2026"));
        Assert.Null(TabelasRevisao.LerDataDaCapa(data));
    }

    [Fact]
    public void tipo_so_aceita_analise_ou_reanalise()
    {
        var s = Sessao();
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirCampo(Capa, "rotulo_data", "REVISÃO")));
        Assert.Equal(new[] { "ANÁLISE", "REANÁLISE" }, TabelasRevisao.TiposDaCapa);
    }

    [Fact]
    public void campos_fora_da_capa_continuam_recusados()
    {
        var s = Sessao();
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirCampo(Capa, "quadros/4/titulo", "X")));
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirCampo(Capa, "logo", "X")));
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirSituacao(Capa, "CONTA_CONFERE")));
    }

    [Fact]
    public void um_lote_de_campos_da_capa_e_um_so_desfazer()
    {
        var s = Sessao();
        var antes = CapaGerada(s.Projeto).DeepClone();
        s.Aplicar(new Lote(Capa, [new DefinirCampo(Capa, "quadros/1/cor", "g"), new DefinirCampo(Capa, "quadros/1/titulo", "CARACTERIZAÇÃO DO USO")], "Quadro 2 da capa"));
        Assert.Equal("g", CapaGerada(s.Projeto)["quadros"]![1]!["cor"]!.GetValue<string>());
        s.Desfazer();
        Assert.True(JsonNode.DeepEquals(antes, CapaGerada(s.Projeto)));
    }

    [Fact]
    public void clique_em_qualquer_texto_da_capa_abre_a_janela_da_capa()
    {
        var c = Importar();
        using var pasta = Ambiente.PastaDeTeste("capa-clique");
        c.ExtrairAssets(pasta);
        var json = DadosEfetivos.Gerar(c.Projeto).Json;
        var r = RelatorioRenderer.Renderizar(json, Path.Combine(pasta, "dados.json"), new OpcoesRender(true, false, EditarTextos: true), Modelo);
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        var requerente = Assert.Single(r.Textos, t => t.Value.Original == "CONDOMÍNIO RESIDENCIAL EXEMPLO ALFA").Key;
        var destaque = Assert.Single(r.Textos, t => t.Value.Original == "Residencial multifamiliar").Key;
        Assert.True(GruposEspeciais.NaCapa(r.Textos, requerente));
        Assert.True(GruposEspeciais.NaCapa(r.Textos, destaque));
        var conclusao = Assert.Single(r.Textos, t => t.Value.Original == "CONCLUSÃO").Key;
        Assert.False(GruposEspeciais.NaCapa(r.Textos, conclusao));
        Assert.False(GruposEspeciais.NaCapa(r.Textos, "nao-existe"));
    }
}
