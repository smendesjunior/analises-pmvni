using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class EdificacoesDoRelatorioTestes
{
    const string Id = EdificacoesDoRelatorio.Linha;
    const string Sem = EdificacoesDoRelatorio.SemEdificacao;

    static SessaoRevisao Sessao()
    {
        var p = new Projeto();
        p.Documento["localizacao"] = JsonNode.Parse("""
            {
              "dados":[{"rotulo":"Inscrição","valor":"111"},{"rotulo":"Edificação","valor":"4,00 m²"},{"rotulo":"Lote","valor":"10"}],
              "legenda":[{"tipo":"lote","texto":"Lote"},{"tipo":"edif","texto":"Edificação no lote"}],
              "edificacoes":{
                "linhas":[{"numero":1,"inscricao":"222","cadastro":"Outro imóvel","area_unidade":"80,00 m²","projecao":"4,00 m²","esta":false}],
                "total":"Total (1 bloco)","total_area_unidades":"80,00 m²","total_projecao":"4,00 m²",
                "bci":[{"rotulo":"Ocupação","valor":"Não construído"}]
              }
            }
            """);
        return new SessaoRevisao(p, [], Ambiente.Contexto());
    }

    static JsonObject Localizacao(Projeto p) => JsonFiel.Ler(DadosEfetivos.Gerar(p).Json)["localizacao"]!.AsObject();

    static TrocarMapa Atualizar(Projeto p, JsonNode? quadro)
    {
        var mapa = MapaDoRelatorio.Novo("assets/" + new string('a', 64) + ".png", MapaDoRelatorio.Legenda(p), MapaDoRelatorio.Dados(p), null, null);
        mapa["edificacoes"] = quadro?.DeepClone();
        return new TrocarMapa(MapaDoRelatorio.Linha, mapa);
    }

    [Fact]
    public void sem_edificacao_substitui_o_quadro_e_corrige_ficha_e_legenda_sem_alterar_a_fonte()
    {
        var s = Sessao();
        var antes = DadosEfetivos.Gerar(s.Projeto).Json;
        Assert.Contains(Id, TabelasRevisao.Ids(s.Projeto));
        Assert.False(TabelasRevisao.EhLinha("edificacoes/02"));
        Assert.Equal("texto", TabelasRevisao.CampoPadrao(Id));
        s.Aplicar(new DefinirCampo(Id, "texto", Sem));
        var salvo = ProjetoJson.Ler(ProjetoJson.Escrever(s.Projeto));
        var loc = Localizacao(salvo);
        Assert.Equal(Sem, loc["edificacoes"]!["texto"]!.ToString());
        Assert.Single(loc["edificacoes"]!.AsObject());
        Assert.Equal(Sem, loc["dados"]![1]!["valor"]!.ToString());
        Assert.Equal(Sem, TabelasRevisao.TextoEfetivo(salvo, MapaDoRelatorio.Linha, "dados/1/valor"));
        Assert.Equal("Projeção da base municipal", loc["legenda"]![1]!["texto"]!.ToString());
        Assert.Equal("Lote", loc["legenda"]![0]!["texto"]!.ToString());
        Assert.Equal("222", TabelasRevisao.TextoOriginal(salvo, Id, "linhas/0/inscricao"));
        Assert.Equal("4,00 m²", salvo.Documento["localizacao"]!["dados"]![1]!["valor"]!.ToString());
        s.Desfazer();
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);
        s.Refazer();
        Assert.Equal(Sem, Localizacao(s.Projeto)["edificacoes"]!["texto"]!.ToString());
        s.Aplicar(new DefinirCampo(Id, "texto", ""));
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);
    }

    [Fact]
    public void revisao_explicita_da_ficha_tem_precedencia_e_desfazer_volta_a_acompanhar_o_grupo()
    {
        var s = Sessao();
        s.Aplicar(new DefinirCampo(Id, "texto", Sem));
        s.Aplicar(new DefinirCampo(MapaDoRelatorio.Linha, "dados/1/valor", "Terreno livre"));
        Assert.Equal("Terreno livre", Localizacao(s.Projeto)["dados"]![1]!["valor"]!.ToString());
        s.Desfazer();
        Assert.Equal(Sem, Localizacao(s.Projeto)["dados"]![1]!["valor"]!.ToString());
        s.Aplicar(new RestaurarItemOriginal(Id));
        Assert.Equal("4,00 m²", Localizacao(s.Projeto)["dados"]![1]!["valor"]!.ToString());
    }

    [Fact]
    public void edicao_das_celulas_reaparece_ao_limpar_texto_e_restaurar_desfaz_o_grupo()
    {
        var s = Sessao();
        var antes = DadosEfetivos.Gerar(s.Projeto).Json;
        Assert.False(TabelasRevisao.Editavel(s.Projeto, Id, "linhas/0/esta"));
        Assert.False(TabelasRevisao.Editavel(s.Projeto, Id, "bci/0/rotulo"));
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new DefinirSituacao(Id, "CONTA_CONFERE")));
        s.Aplicar(new DefinirCampo(Id, "linhas/0/cadastro", "Cadastro conferido"));
        s.Aplicar(new DefinirCampo(Id, "linhas/0/projecao", "3,00 m²"));
        s.Aplicar(new DefinirCampo(Id, "total_projecao", "3,00 m²"));
        s.Aplicar(new DefinirCampo(Id, "bci/0/valor", "Terreno"));
        s.Aplicar(new DefinirCampo(Id, "texto", "Consultar o levantamento."));
        Assert.Null(Localizacao(s.Projeto)["edificacoes"]!["linhas"]);
        s.Aplicar(new RestaurarCampo(Id, "texto"));
        var loc = Localizacao(s.Projeto);
        Assert.Equal("Cadastro conferido", loc["edificacoes"]!["linhas"]![0]!["cadastro"]!.ToString());
        Assert.Equal("Terreno", loc["edificacoes"]!["bci"]![0]!["valor"]!.ToString());
        Assert.Equal("3,00 m²", loc["dados"]![1]!["valor"]!.ToString());
        s.Aplicar(new RestaurarItemOriginal(Id));
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);
    }

    [Fact]
    public void texto_prevalece_sobre_a_atualizacao_do_mapa_mesmo_se_a_base_deixar_de_trazer_blocos()
    {
        var s = Sessao();
        s.Projeto.Documento["localizacao"]!["edificacoes"]!.AsObject().Remove("bci");
        s.Aplicar(new DefinirCampo(Id, "texto", Sem));
        s.Aplicar(Atualizar(s.Projeto, null));
        var salvo = ProjetoJson.Ler(ProjetoJson.Escrever(s.Projeto));
        Assert.Equal(Sem, Localizacao(salvo)["edificacoes"]!["texto"]!.ToString());
        Assert.Contains(Id, TabelasRevisao.Ids(salvo));
        s.Aplicar(new RestaurarItemOriginal(Id));
        Assert.Null(Localizacao(s.Projeto)["edificacoes"]);
        Assert.DoesNotContain(Id, TabelasRevisao.Ids(s.Projeto));
        s.Desfazer();
        Assert.Equal(Sem, Localizacao(s.Projeto)["edificacoes"]!["texto"]!.ToString());
        s.Aplicar(new DefinirVisibilidadeDoCampo(Id, "", false));
        Assert.Null(Localizacao(s.Projeto)["edificacoes"]);
        s.Aplicar(new DefinirVisibilidadeDoCampo(Id, "", true));
        Assert.Equal(Sem, Localizacao(s.Projeto)["edificacoes"]!["texto"]!.ToString());
    }

    [Fact]
    public void declaracao_do_lote_nao_acompanha_outra_inscricao_ou_regiao()
    {
        var s = Sessao();
        var mapa = Atualizar(s.Projeto, null);
        mapa.Mapa!["indicacao"] = new JsonObject
        {
            ["origem"] = MapaDoRelatorio.OrigemIndicacao, ["modo"] = "LOTE", ["inscricao"] = "222", ["feicao"] = 5,
        };
        var candidato = s.Testar(mapa);
        Assert.Throws<ComandoRecusadoException>(() => EdificacoesDoRelatorio.ConferirPendencias(s.Projeto, candidato, ["texto"]));
        s.Aplicar(new DefinirCampo(Id, "texto", Sem));
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(mapa));
        mapa.Mapa["indicacao"]!["inscricao"] = "11.1";
        Assert.NotNull(s.Aplicar(mapa));
        Assert.Equal(Sem, Localizacao(s.Projeto)["edificacoes"]!["texto"]!.ToString());
        mapa.Mapa["indicacao"]!["modo"] = "REGIAO";
        mapa.Mapa["indicacao"]!["poligono_utm"] = JsonNode.Parse("[[1,2],[3,4],[5,6]]");
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(mapa));
    }

    [Fact]
    public void nao_mistura_revisao_de_outra_inscricao_ao_trocar_mapa()
    {
        var s = Sessao();
        var novo = s.Projeto.Documento["localizacao"]!["edificacoes"]!.DeepClone();
        novo["linhas"]![0]!["inscricao"] = "333";
        s.Aplicar(Atualizar(s.Projeto, novo));
        Assert.Equal("333", TabelasRevisao.TextoOriginal(s.Projeto, Id, "linhas/0/inscricao"));
        s.Aplicar(new DefinirCampo(Id, "linhas/0/cadastro", "Revisado"));
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new TrocarMapa(MapaDoRelatorio.Linha, null)));
        Assert.Equal("Revisado", Localizacao(s.Projeto)["edificacoes"]!["linhas"]![0]!["cadastro"]!.ToString());
    }
}
