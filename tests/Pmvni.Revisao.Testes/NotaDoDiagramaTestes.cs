using System.Text.Json.Nodes;
using Pmvni.App;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>5.2.1 (docs/esbocos-janela/9-volumetria.png): a "Nota do diagrama" (<c>diagrama.nota</c>, comum às duas vistas) se edita na
/// janela da volumetria como mais um texto da linha <c>volumetria/01</c> (campo <c>nota</c>): ✓ num só Desfazer, grava e reabre igual,
/// sai no <c>diagrama.nota</c> do dados.json e não entra no objeto da volumetria.</summary>
public class NotaDoDiagramaTestes
{
    static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();
    const string Volumetria = "volumetria/01";
    const string Nota = "nota";

    static SessaoRevisao Sessao()
    {
        var c = Importador.Importar(File.ReadAllBytes(Ambiente.Corpus("longo.json")), Ambiente.Corpus("longo.json"), Modelo, Ambiente.Contexto());
        return new SessaoRevisao(c.Projeto, c.Historico, Ambiente.Contexto());
    }

    static JsonObject DiagramaGerado(Projeto p) => JsonFiel.Ler(DadosEfetivos.Gerar(p).Json)["diagrama"]!.AsObject();

    [Fact]
    public void a_nota_e_um_texto_editavel_da_volumetria()
    {
        var p = Sessao().Projeto;
        var original = p.Documento["diagrama"]!["nota"]!.GetValue<string>();
        Assert.True(TabelasRevisao.Editavel(p, Volumetria, Nota));
        Assert.Equal(original, TabelasRevisao.TextoOriginal(p, Volumetria, Nota));
        Assert.Equal("Nota do diagrama", TabelasRevisao.NomeDoCampo(Nota));
        Assert.Equal(Volumetria, TabelasRevisao.LinhaDaNota(p));
        // Só uma linha leva a nota: a planta não a repete (seriam duas revisões do mesmo texto).
        Assert.False(TabelasRevisao.Editavel(p, "planta/01", Nota));
        Assert.Equal("De onde partem as cotas e o que o desenho não mostra.", OrientacaoDosCampos.Para(Nota, Volumetria));
    }

    [Fact]
    public void editar_a_nota_muda_o_diagrama_num_so_desfazer_e_reabre_igual()
    {
        var s = Sessao();
        var antes = DadosEfetivos.Gerar(s.Projeto).Json;
        const string texto = "As cotas partem da garagem. Na frente do lote, a calçada está 2,36 m abaixo desse piso.";
        s.Aplicar(new DefinirCampo(Volumetria, Nota, texto));
        var diagrama = DiagramaGerado(s.Projeto);
        Assert.Equal(texto, diagrama["nota"]!.GetValue<string>());
        Assert.Null(diagrama["volumetria"]!["nota"]);
        Assert.Equal(texto, TabelasRevisao.TextoEfetivo(s.Projeto, Volumetria, Nota));
        // O original do documento não muda; o projeto.json guarda a revisão e reabre igual.
        Assert.NotEqual(texto, s.Projeto.Documento["diagrama"]!["nota"]!.GetValue<string>());
        Assert.Null(s.Projeto.Documento["diagrama"]!["volumetria"]!["nota"]);
        var lido = ProjetoJson.Ler(ProjetoJson.Escrever(s.Projeto));
        Assert.Equal(texto, TabelasRevisao.TextoEfetivo(lido, Volumetria, Nota));
        Assert.Equal(texto, DiagramaGerado(lido)["nota"]!.GetValue<string>());
        s.Desfazer();
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);
    }

    [Fact]
    public void ocultar_a_nota_tira_o_diagrama_nota_e_nao_a_volumetria()
    {
        var s = Sessao();
        s.Aplicar(new DefinirVisibilidadeDoCampo(Volumetria, Nota, false));
        var ocultos = JsonFiel.Ler(DadosEfetivos.Gerar(s.Projeto).Json)["_campos_ocultos"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        Assert.Equal(["diagrama/nota"], ocultos);
    }

    [Fact]
    public void sem_volumetria_a_nota_fica_na_planta_e_sem_nota_nao_ha_caixa()
    {
        var s = Sessao();
        var p = s.Projeto;
        var diagrama = (JsonObject)p.Documento["diagrama"]!;
        diagrama.Remove("volumetria");
        Assert.Equal("planta/01", TabelasRevisao.LinhaDaNota(p));
        Assert.True(TabelasRevisao.Editavel(p, "planta/01", Nota));
        // Revisão 5.2.1 (M9): a planta com a nota é copiada uma vez, não a cada leitura, e o documento não ganha a nota.
        var a = TabelasRevisao.Original(p, "planta/01");
        Assert.Same(a, TabelasRevisao.Original(p, "planta/01"));
        Assert.Null(diagrama["planta"]!["nota"]);
        diagrama["nota"] = "Outra nota.";
        Assert.Equal("Outra nota.", TabelasRevisao.TextoOriginal(p, "planta/01", Nota));
        diagrama.Remove("nota");
        Assert.Null(TabelasRevisao.LinhaDaNota(p));
        Assert.False(TabelasRevisao.Editavel(p, "planta/01", Nota));
    }
}
