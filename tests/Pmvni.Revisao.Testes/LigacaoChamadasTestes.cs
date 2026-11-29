using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Chamada do diagrama ligada ao índice: casa pelo título (ou pela âncora conhecida) e acompanha a situação do índice, no
/// mesmo lote, enquanto não foi mudada à mão.</summary>
public class LigacaoChamadasTestes
{
    private static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();
    const string TO = "indices/02", CA = "indices/03", ChTO = "chamadas/03", ChCA = "chamadas/05", ChSem = "chamadas/06", ChLote = "chamadas/01";

    private static SessaoRevisao Relatorio()
    {
        var caminho = Ambiente.Corpus("longo.json");
        var dados = JsonFiel.Ler(File.ReadAllBytes(caminho));
        var linhas = dados["indices"]!["linhas"]!.AsArray();
        void Linha(int i, string icone, string nome, string calculo, string projeto, string limite, string situacao)
        {
            var l = linhas[i]!.AsObject();
            l["icone"] = icone; l["nome"] = nome; l["calculo"] = calculo; l["projeto"] = projeto; l["limite"] = limite;
            l["situacao"] = situacao; l["texto"] = "Dentro do limite.";
        }
        Linha(0, "plot", "Área do terreno", "Conforme matrícula.", "360,00 m²", "≥ 250,00 m²", "CONTA_CONFERE");
        Linha(1, "to", "Taxa de ocupação", "126,40 ÷ 360,00 × 100 = 35,1%.", "35,1%", "≤ 60%", "CONTA_CONFERE");
        Linha(2, "ca", "Coeficiente de aproveitamento", "162,00 ÷ 360,00 = 0,45", "0,45", "≤ 1,50", "CONTA_CONFERE");
        var ch = dados["diagrama"]!["chamadas"]!.AsArray();
        ch[2]!["titulo"] = "TAXA DE OCUPAÇÃO (TO)";      // sem acento/sigla/caixa: ainda casa
        ch[4]!["titulo"] = "Coeficiente de aproveitamento";
        ch[2]!["situacao"] = "CONTA_CONFERE";
        ch[5]!["titulo"] = "Afastamento do muro";          // não casa com nenhum índice
        var c = Importador.Importar(JsonFiel.Escrever(dados), caminho, Modelo, Ambiente.Contexto());
        return new SessaoRevisao(c.Projeto, c.Historico, Ambiente.Contexto());
    }

    static string? Sit(SessaoRevisao s, string linha) => TabelasRevisao.SituacaoEfetiva(s.Projeto, linha);

    [Fact]
    public void casa_pelo_titulo_sem_acento_caixa_e_sigla()
    {
        var s = Relatorio();
        Assert.Equal(TO, LigacaoChamadas.IndiceDaChamada(s.Projeto, ChTO));
        Assert.Equal(CA, LigacaoChamadas.IndiceDaChamada(s.Projeto, ChCA));
    }

    [Fact]
    public void titulo_que_nao_casa_nao_liga_e_nao_da_erro()
    {
        var s = Relatorio();
        Assert.Null(LigacaoChamadas.IndiceDaChamada(s.Projeto, ChSem));
        Assert.Null(LigacaoChamadas.IndiceDaChamada(s.Projeto, "indices/02"));
        Assert.Null(LigacaoChamadas.IndiceDaChamada(s.Projeto, "chamadas/99"));
        var antes = Sit(s, ChSem);
        s.Aplicar(new DefinirSituacao(CA, "NAO_ATENDE"));
        Assert.Equal(antes, Sit(s, ChSem));
    }

    [Fact]
    public void ancora_conhecida_liga_ao_indice_certo_quando_o_titulo_nao_casa()
    {
        var s = Relatorio();   // chamadas/01 tem a âncora "lote": liga à linha "Área do terreno"
        Assert.Equal("indices/01", LigacaoChamadas.IndiceDaChamada(s.Projeto, ChLote));
    }

    [Fact]
    public void situacao_da_chamada_usa_as_situacoes_validas()
    {
        foreach (var sit in Pmvni.Composicao.Kit.Situacoes.SitIndice)
            Assert.Equal(sit, LigacaoChamadas.SituacaoDaChamada(sit));
        Assert.Equal("PENDENTE", LigacaoChamadas.SituacaoDaChamada("QUALQUER"));
    }

    [Fact]
    public void mudar_a_situacao_do_indice_arrasta_a_chamada_ligada_num_so_desfazer()
    {
        var s = Relatorio();
        Assert.Equal("CONTA_CONFERE", Sit(s, ChTO));
        var registros = s.HistoricoCompleto.Count;
        s.Aplicar(new DefinirSituacao(TO, "NAO_ATENDE"));
        Assert.Equal("NAO_ATENDE", Sit(s, TO));
        Assert.Equal("NAO_ATENDE", Sit(s, ChTO));
        Assert.Equal("CONTA_CONFERE", Sit(s, ChCA));   // outro índice: não muda
        Assert.Equal(registros + 1, s.HistoricoCompleto.Count);
        s.Desfazer();
        Assert.Equal("CONTA_CONFERE", Sit(s, TO));
        Assert.Equal("CONTA_CONFERE", Sit(s, ChTO));
        s.Refazer();
        Assert.Equal("NAO_ATENDE", Sit(s, ChTO));
    }

    [Fact]
    public void editar_o_valor_pelo_recalculo_arrasta_a_chamada()
    {
        var s = Relatorio();
        var e = RecalculoLinha.AoEditar(s.Projeto, TO, "projeto", "70%");
        s.Aplicar(e.Comando);
        Assert.Equal("NAO_ATENDE", Sit(s, TO));
        Assert.Equal("NAO_ATENDE", Sit(s, ChTO));
    }

    [Fact]
    public void veredito_manual_e_automatico_arrastam_a_chamada()
    {
        var s = Relatorio();
        s.Aplicar(new DefinirVeredito(TO, Veredito.Divergente, "O quadro diverge."));
        Assert.Equal("DIVERGENCIA", Sit(s, ChTO));
        s.Aplicar(new DefinirVeredito(TO, Veredito.Automatico, null));
        Assert.Equal("CONTA_CONFERE", Sit(s, TO));
        Assert.Equal("CONTA_CONFERE", Sit(s, ChTO));
    }

    [Fact]
    public void chamada_com_situacao_manual_nao_muda()
    {
        var s = Relatorio();
        s.Aplicar(new DefinirSituacao(ChTO, "PENDENTE"));   // mudada à mão: deixa de seguir
        s.Aplicar(new DefinirSituacao(TO, "NAO_ATENDE"));
        Assert.Equal("PENDENTE", Sit(s, ChTO));
    }

    [Fact]
    public void orientacao_da_chamada_segue_o_desenho_aprovado()
    {
        Assert.Equal("Nome do índice como na tabela de índices.", Pmvni.App.OrientacaoDosCampos.Para("titulo", ChTO));
        Assert.StartsWith("Resumo do índice em uma linha", Pmvni.App.OrientacaoDosCampos.Para("texto", ChTO));
    }

    [Fact]
    public void cabecalho_da_janela_da_chamada_segue_o_desenho_4()
    {
        // docs/esbocos-janela/4-chamada.png: "CHAMADA 5 · DIAGRAMA DOS ÍNDICES" em cima e o nome do índice ligado como título.
        var s = Relatorio();
        Assert.Equal(("CHAMADA 5 · DIAGRAMA DOS ÍNDICES", "Coeficiente de aproveitamento"), LigacaoChamadas.CabecalhoDaJanela(s.Projeto, ChCA));
        Assert.Equal(("CHAMADA 3 · DIAGRAMA DOS ÍNDICES", "Taxa de ocupação"), LigacaoChamadas.CabecalhoDaJanela(s.Projeto, ChTO));
        // Sem índice ligado, o título é o da chamada.
        Assert.Equal(("CHAMADA 6 · DIAGRAMA DOS ÍNDICES", "Afastamento do muro"), LigacaoChamadas.CabecalhoDaJanela(s.Projeto, ChSem));
        // O nome do índice editado aparece no título.
        s.Aplicar(new DefinirCampo(CA, "nome", "Coeficiente de aproveitamento (CA)"));
        Assert.Equal("Coeficiente de aproveitamento (CA)", LigacaoChamadas.CabecalhoDaJanela(s.Projeto, ChCA).Titulo);
    }
}
