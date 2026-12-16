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
        Assert.Equal("Informar o número e o ano do processo no formato 00000/0000.", OrientacaoDosCampos.Para("processo", Capa));
        // A situação agora tem dois botões próprios. A orientação sob o título é só para o texto.
        Assert.Equal("Escrever o título em maiúsculas.", OrientacaoDosCampos.DaCapa("quadro"));
        Assert.StartsWith("Escolher a prancha de origem da figura", OrientacaoDosCampos.Para("prancha", "fig_01"));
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
    [InlineData("")]
    [InlineData(" \t\r\n ")]
    public void apagar_o_apoio_do_quadro_preserva_o_vazio_ao_refazer_e_reabrir(string entrada)
    {
        const string campo = "quadros/1/apoio";
        var c = Importar();
        var s = new SessaoRevisao(c.Projeto, c.Historico, Ambiente.Contexto());
        var original = TabelasRevisao.TextoOriginal(s.Projeto, Capa, campo);
        Assert.False(string.IsNullOrEmpty(original));
        s.Aplicar(new DefinirCampo(Capa, campo, entrada));
        Assert.Equal("", TabelasRevisao.TextoEfetivo(s.Projeto, Capa, campo));
        s.Desfazer();
        Assert.Equal(original, TabelasRevisao.TextoEfetivo(s.Projeto, Capa, campo));
        s.Refazer();
        var reaberto = ProjetoJson.Ler(ProjetoJson.Escrever(s.Projeto));
        Assert.Equal(original, TabelasRevisao.TextoOriginal(reaberto, Capa, campo));
        Assert.Equal("", TabelasRevisao.TextoEfetivo(reaberto, Capa, campo));
        Assert.Equal("", TabelasRevisao.No(CapaGerada(reaberto), campo)!.GetValue<string>());
        using var pasta = Ambiente.PastaDeTeste("capa-apoio");
        c.ExtrairAssets(pasta);
        Assert.DoesNotContain(original, Renderizar(reaberto, pasta).Html);
    }

    [Theory]
    [InlineData("quadros/1/titulo")]
    [InlineData("quadros/1/destaque")]
    [InlineData("quadros/1/cor")]
    [InlineData("processo")]
    public void campos_obrigatorios_da_capa_seguem_recusando_texto_vazio(string campo)
    {
        var s = Sessao();
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirCampo(Capa, campo, "  ")));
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
    // ---------- textos do modelo antigos sobre a capa (correção 1, 28/11/2026) ----------

    static ResultadoRender Renderizar(Projeto p, string pasta)
    {
        var json = DadosEfetivos.Gerar(p).Json;
        var r = RelatorioRenderer.Renderizar(json, Path.Combine(pasta, "dados.json"), new OpcoesRender(true, false, EditarTextos: true), Modelo);
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        return r;
    }

    [Fact]
    public void o_mapa_da_capa_confere_com_os_textos_impressos()
    {
        var c = Importar();
        using var pasta = Ambiente.PastaDeTeste("capa-mapa");
        c.ExtrairAssets(pasta);
        var r = Renderizar(c.Projeto, pasta);
        var naCapa = r.Textos.Where(t => !t.Key.StartsWith("grupo-", StringComparison.Ordinal) && GruposEspeciais.NaCapa(r.Textos, t.Key)).ToList();
        Assert.True(naCapa.Count > 15);
        foreach (var (chave, texto) in naCapa)
        {
            Assert.True(CapaDoModelo.NaCapa(chave), chave);
            if (texto.Variavel)
            {
                var campo = CapaDoModelo.Campo(chave);
                Assert.True(campo is not null, chave + " = " + texto.Original);
                Assert.Equal(texto.Original, TabelasRevisao.TextoEfetivo(c.Projeto, Capa, campo!));
                Assert.False(CapaDoModelo.Fixo(chave));
            }
            else Assert.True(CapaDoModelo.Fixo(chave), chave + " = " + texto.Original);
        }
        Assert.Contains(naCapa, t => t.Value.Original == "PROTOCOLO" && !t.Value.Variavel);
        var conclusao = Assert.Single(r.Textos, t => t.Value.Original == "CONCLUSÃO").Key;
        Assert.False(CapaDoModelo.NaCapa(conclusao));
        Assert.Null(CapaDoModelo.Campo(conclusao));
    }

    [Fact]
    public void pacote_antigo_com_texto_do_modelo_na_capa_abre_com_a_revisao_na_linha_da_capa()
    {
        var c = Importar();
        using var pasta = Ambiente.PastaDeTeste("capa-migracao");
        c.ExtrairAssets(pasta);
        var textos = Renderizar(c.Projeto, pasta).Textos;
        var requerente = Assert.Single(textos, t => t.Value.Original == "CONDOMÍNIO RESIDENCIAL EXEMPLO ALFA").Key;
        var pontos = Assert.Single(textos, t => t.Value.Original == "Afastamentos • Permeabilidade • Autoria").Key;
        var destaque = Assert.Single(textos, t => t.Value.Original == "Residencial multifamiliar").Key;
        var rotulo = Assert.Single(textos, t => t.Value.Original == "PROTOCOLO" && !t.Value.Variavel).Key;
        var conclusao = Assert.Single(textos, t => t.Value.Original == "CONCLUSÃO").Key;
        var antigo = c.Projeto;
        antigo.TextosDoModelo[requerente] = new JsonObject { ["texto"] = "REQUERENTE DO PACOTE ANTIGO", ["visivel"] = true };
        antigo.TextosDoModelo[destaque] = new JsonObject { ["texto"] = "Residencial unifamiliar", ["visivel"] = true };
        antigo.TextosDoModelo[pontos] = new JsonObject { ["texto"] = null, ["visivel"] = false };
        var data = Assert.Single(textos, t => t.Value.Original == "14/11/2026" && t.Value.Variavel).Key;
        antigo.TextosDoModelo[data] = new JsonObject { ["texto"] = null, ["visivel"] = false };
        antigo.TextosDoModelo[destaque]!.AsObject()["visivel"] = false;
        antigo.TextosDoModelo[rotulo] = new JsonObject { ["texto"] = "PROTOCOLO ANTIGO", ["visivel"] = true };
        antigo.TextosDoModelo[conclusao] = new JsonObject { ["texto"] = "CONCLUSÃO REVISADA", ["visivel"] = true };

        var aberto = ProjetoJson.Ler(ProjetoJson.Escrever(antigo));

        // As variáveis viram revisão da linha capa/01; o rótulo fixo segue o modelo; o resto dos textos do modelo fica.
        Assert.Equal("REQUERENTE DO PACOTE ANTIGO", TabelasRevisao.TextoEfetivo(aberto, Capa, "requerente"));
        Assert.Equal("Residencial unifamiliar", TabelasRevisao.TextoEfetivo(aberto, Capa, "quadros/1/destaque"));
        Assert.False(TextosRevisados.CampoVisivel(aberto, Capa, "pontos_confirmar"));
        // Sem a marca "aparece" na janela (tipo, data e quadros), o oculto não passa: o campo fica visível e editável.
        Assert.True(TextosRevisados.CampoVisivel(aberto, Capa, "data"));
        Assert.True(TextosRevisados.CampoVisivel(aberto, Capa, "quadros/1/destaque"));
        Assert.False(aberto.TextosDoModelo.ContainsKey(data));
        foreach (var chave in new[] { requerente, destaque, pontos, rotulo }) Assert.False(aberto.TextosDoModelo.ContainsKey(chave), chave);
        Assert.True(aberto.TextosDoModelo.ContainsKey(conclusao));
        var html = Renderizar(aberto, pasta).Html;
        Assert.Contains("REQUERENTE DO PACOTE ANTIGO", html);
        Assert.DoesNotContain("PROTOCOLO ANTIGO", html);

        // A janela da capa passa a valer no impresso, com Desfazer e Restaurar.
        var s = new SessaoRevisao(aberto, [], Ambiente.Contexto());
        s.Aplicar(new DefinirCampo(Capa, "requerente", "REQUERENTE PELA JANELA"));
        Assert.Contains("REQUERENTE PELA JANELA", Renderizar(s.Projeto, pasta).Html);
        s.Desfazer();
        s.Aplicar(new RestaurarCampo(Capa, "requerente"));
        Assert.Contains("CONDOMÍNIO RESIDENCIAL EXEMPLO ALFA", Renderizar(s.Projeto, pasta).Html);
        // Gravar escreve só a forma nova.
        var gravado = JsonFiel.Ler(ProjetoJson.Escrever(s.Projeto));
        Assert.Null(gravado["textos_do_modelo"]?[requerente]);
    }

    [Fact]
    public void textos_da_capa_nao_se_editam_como_texto_do_modelo()
    {
        var c = Importar();
        using var pasta = Ambiente.PastaDeTeste("capa-recusa");
        c.ExtrairAssets(pasta);
        var textos = Renderizar(c.Projeto, pasta).Textos;
        var rotulo = Assert.Single(textos, t => t.Value.Original == "PROTOCOLO" && !t.Value.Variavel).Key;
        var requerente = Assert.Single(textos, t => t.Value.Original == "CONDOMÍNIO RESIDENCIAL EXEMPLO ALFA").Key;
        var s = new SessaoRevisao(c.Projeto, c.Historico, Ambiente.Contexto());
        var e = Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirTextoDoModelo(rotulo, "OUTRO", true)));
        Assert.Contains("seguem o modelo", e.Message);
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirTextoDoModelo(requerente, "OUTRO", true)));
        var conclusao = Assert.Single(textos, t => t.Value.Original == "CONCLUSÃO").Key;
        s.Aplicar(new DefinirTextoDoModelo(conclusao, "CONCLUSÃO REVISADA", true));
    }
}
