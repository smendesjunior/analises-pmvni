using System.Text.Json.Nodes;
using Pmvni.App;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class FichaDoMapaTestes
{
    const string Loc = MapaDoRelatorio.Linha;
    static readonly string Campo = MapaDoRelatorio.CampoDoValor(1);

    static JsonObject Dado(string rotulo, string valor, string grupo = "Identificação") =>
        new() { ["grupo"] = grupo, ["rotulo"] = rotulo, ["valor"] = valor };

    static JsonArray Ficha() => new(Dado("Inscrição", "123"), Dado("Área do terreno", "360 m²"), Dado("Endereço", "Rua da Base"));

    static SessaoRevisao Sessao(JsonArray dados)
    {
        var p = new Projeto();
        p.Documento["localizacao"] = new JsonObject { ["dados"] = dados, ["texto"] = "Ok", ["situacao"] = "CONFIRMADO" };
        return new SessaoRevisao(p, [], Ambiente.Contexto());
    }

    static Lote Atualizar(JsonArray ficha, EdicoesPendentes? pendentes = null)
    {
        var versoes = new VersoesDoMapa();
        var mapa = MapaDoRelatorio.Novo("assets/" + new string('b', 64) + ".png", new JsonArray(), ficha, null, null);
        versoes.Adicionar("QGIS", mapa, [1]);
        return versoes.Lote("QGIS", pendentes)!;
    }

    static JsonArray Efetiva(Projeto p) => JsonFiel.Ler(DadosEfetivos.Gerar(p).Json)["localizacao"]!["dados"]!.AsArray();

    [Theory]
    [InlineData("inserção", false)]
    [InlineData("inserção", true)]
    [InlineData("remoção", false)]
    [InlineData("remoção", true)]
    [InlineData("reordenação", false)]
    [InlineData("reordenação", true)]
    public void historico_preserva_a_ficha_e_a_pendencia_se_a_linha_mudar(string operacao, bool refazer)
    {
        var original = Ficha();
        var nova = Ficha();
        var lote = Dado("Lote / quadra", "L-1 / Q-2");
        if (operacao == "inserção") nova.Insert(1, lote);
        else if (operacao == "remoção") original.Insert(1, lote);
        else { nova.RemoveAt(1); nova.Add(Dado("Área do terreno", "360 m²")); }
        var s = Sessao(original);
        s.Aplicar(Atualizar(nova));
        if (refazer) s.Desfazer();
        var historico = s.HistoricoCompleto.Count;
        var antes = DadosEfetivos.Gerar(s.Projeto).Json;
        var rotulo = MapaDoRelatorio.RotuloDoValor(s.Projeto, Campo);
        var pendentes = new EdicoesPendentes();
        pendentes.Digitado(Campo, "L-2 / Q-5", TabelasRevisao.TextoEfetivo(s.Projeto, Loc, Campo)!);
        Assert.Throws<ComandoRecusadoException>(() => pendentes.AplicarHistorico(s, Loc, refazer));
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);
        Assert.Equal(historico, s.HistoricoCompleto.Count);
        Assert.Equal("L-2 / Q-5", pendentes.Texto(Campo));
        Assert.Equal(rotulo, MapaDoRelatorio.RotuloDoValor(s.Projeto, Campo));
        pendentes.Guardar(Loc);
        Assert.Throws<ComandoRecusadoException>(() => pendentes.AplicarHistorico(s, "indices/01", refazer));
        Assert.Equal(1, pendentes.Retomar(Loc, c => TabelasRevisao.TextoEfetivo(s.Projeto, Loc, c)!));
        pendentes.Validado(Campo);
        Assert.NotNull(pendentes.AplicarHistorico(s, Loc, refazer));
        Assert.NotEqual(rotulo, MapaDoRelatorio.RotuloDoValor(s.Projeto, Campo));
    }

    [Fact]
    public void desfazer_mapa_nao_transfere_edicao_pendente_para_outra_inscricao()
    {
        const string grupo = EdificacoesDoRelatorio.Linha, campo = "linhas/0/projecao";
        var s = Sessao(Ficha());
        s.Projeto.Documento["localizacao"]!["edificacoes"] = JsonNode.Parse("""{"linhas":[{"inscricao":"111","projecao":"15 m²"}]}""");
        var mapa = MapaDoRelatorio.Novo("assets/" + new string('a', 64) + ".png", new JsonArray(), Ficha(), null, null);
        mapa["edificacoes"] = JsonNode.Parse("""{"linhas":[{"inscricao":"222","projecao":"25 m²"}]}""");
        s.Aplicar(new TrocarMapa(Loc, mapa));
        var pendentes = new EdicoesPendentes();
        pendentes.Digitado(campo, "30 m²", "25 m²");
        Assert.Throws<ComandoRecusadoException>(() => pendentes.AplicarHistorico(s, grupo, false));
        pendentes.Guardar(grupo);
        Assert.Throws<ComandoRecusadoException>(() => pendentes.AplicarHistorico(s, Loc, false));
        Assert.Equal("25 m²", TabelasRevisao.TextoEfetivo(s.Projeto, grupo, campo));
        Assert.Equal(1, pendentes.Retomar(grupo, c => TabelasRevisao.TextoEfetivo(s.Projeto, grupo, c)!));
        Assert.Equal("30 m²", pendentes.Texto(campo));
        pendentes.Validado(campo);
        Assert.NotNull(pendentes.AplicarHistorico(s, grupo, false));
        Assert.Equal("15 m²", TabelasRevisao.TextoEfetivo(s.Projeto, grupo, campo));
    }

    [Fact]
    public void historico_continua_funcionando_quando_o_dado_pendente_nao_muda_de_lugar()
    {
        var s = Sessao(Ficha());
        var nova = Ficha();
        nova.Insert(2, Dado("Lote / quadra", "L-1 / Q-2"));
        s.Aplicar(Atualizar(nova));
        var pendentes = new EdicoesPendentes();
        pendentes.Digitado(Campo, "400 m²", "360 m²");
        Assert.NotNull(pendentes.AplicarHistorico(s, Loc, false));
        Assert.NotNull(pendentes.AplicarHistorico(s, Loc, true));
        s.Aplicar(new DefinirCampo(Loc, Campo, pendentes.Texto(Campo)!));
        Assert.Equal("Área do terreno", Efetiva(s.Projeto)[1]!["rotulo"]!.ToString());
        Assert.Equal("400 m²", Efetiva(s.Projeto)[1]!["valor"]!.ToString());
    }

    [Fact]
    public void importar_guarda_divergencias_e_separa_origens_mesmo_com_valor_igual()
    {
        var pecas = new JsonArray(Dado("Endereço", "Rua da Base", "Peças"), Dado("Endereço", "Rua da Matrícula"));
        var importada = MapaDoRelatorio.Mesclar(Ficha(), pecas, importacao: true);
        Assert.Equal(5, importada.Count);
        Assert.True(JsonNode.DeepEquals(importada, MapaDoRelatorio.Mesclar(Ficha(), importada, importacao: true)));
    }

    [Theory]
    [InlineData("Rua C")]
    [InlineData("Rua B")]
    public void atualizar_base_sucessivamente_nao_acumula_enderecos_nem_troca_a_correcao_de_origem(string novo)
    {
        var ficha = MapaDoRelatorio.Mesclar(Ficha(), new JsonArray(Dado("Endereço", "Rua B")), importacao: true);
        var s = Sessao(ficha);
        s.Aplicar(new DefinirCampo(Loc, MapaDoRelatorio.CampoDoValor(3), "Rua B, 20"));
        foreach (var endereco in new[] { novo, "Rua D" })
        {
            var novos = Ficha();
            novos[2]!["valor"] = endereco;
            var atualizada = MapaDoRelatorio.Mesclar(novos, MapaDoRelatorio.Dados(s.Projeto));
            s.Aplicar(Atualizar(atualizada));
            var efetiva = Efetiva(s.Projeto);
            Assert.Equal(4, efetiva.Count);
            Assert.Equal(endereco, efetiva[2]!["valor"]!.ToString());
            Assert.Equal("Rua B, 20", efetiva[3]!["valor"]!.ToString());
            Assert.DoesNotContain("_dado_das_pecas", efetiva.ToJsonString());
            s = SessaoReaberta(s.Projeto);
        }

        static SessaoRevisao SessaoReaberta(Projeto p) =>
            new(ProjetoJson.Ler(ProjetoJson.Escrever(p)), [], Ambiente.Contexto());
    }

    [Theory]
    [InlineData("Rua C")]
    [InlineData("Rua B")]
    public void ficha_antiga_sem_origem_recusa_troca_ambigua_com_aviso_na_janela(string valor)
    {
        var anterior = Ficha();
        anterior.Add(Dado("Endereço", "Rua B"));
        var antes = anterior.DeepClone();
        var nova = Ficha();
        nova[2]!["valor"] = valor;
        var erro = Assert.Throws<ComandoRecusadoException>(() => MapaDoRelatorio.Mesclar(nova, anterior));
        var aviso = MapaDaJanela.AvisoDeFalha(erro);
        Assert.Contains("Endereço", aviso);
        Assert.Contains("Identificação", aviso);
        Assert.Contains("dados da base dos dados das peças", aviso);
        Assert.True(JsonNode.DeepEquals(antes, anterior));
    }

    [Theory]
    [InlineData("Peças", "Rua da Matrícula")]
    [InlineData("Peças", "Rua da Base")]
    [InlineData("Identificação", "Rua da Matrícula")]
    public void mesclar_conserva_a_linha_divergente_e_a_edicao_na_origem(string grupo, string valor)
    {
        var anterior = MapaDoRelatorio.Mesclar(Ficha(), new JsonArray(Dado("Endereço", valor, grupo)), importacao: true);
        var peca = anterior[3];
        anterior.RemoveAt(3);
        anterior.Insert(1, peca);
        var s = Sessao(anterior);
        s.Aplicar(new DefinirCampo(Loc, Campo, "Rua da Matrícula, 20"));
        var antes = DadosEfetivos.Gerar(s.Projeto).Json;
        var ficha = MapaDoRelatorio.Mesclar(Ficha(), MapaDoRelatorio.Dados(s.Projeto));
        Assert.Equal(4, ficha.Count);
        Assert.True(JsonNode.DeepEquals(ficha, MapaDoRelatorio.Mesclar(Ficha(), ficha)));
        s.Aplicar(Atualizar(ficha));
        var depois = Efetiva(s.Projeto);
        Assert.Equal(grupo, depois[1]!["grupo"]!.ToString());
        Assert.Equal("Rua da Matrícula, 20", depois[1]!["valor"]!.ToString());
        Assert.Equal(2, depois.Count(d => d!["rotulo"]!.ToString() == "Endereço"));
        Assert.Contains(depois, d => d!["grupo"]!.ToString() == "Identificação" && d["valor"]!.ToString() == "Rua da Base");
        s.Desfazer();
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);
        s.Refazer();
        Assert.True(JsonNode.DeepEquals(depois, Efetiva(s.Projeto)));
    }

    [Theory]
    [InlineData("Peças", "Rua da Base")]
    [InlineData("Identificação", "Rua da Matrícula")]
    [InlineData("Identificação", "Rua da Base")]
    public void recusa_transferir_a_edicao_para_outra_origem_ou_uma_duplicata_ambigua(string grupo, string valor)
    {
        var anterior = Ficha();
        anterior.Insert(1, Dado("Endereço", valor, grupo));
        var s = Sessao(anterior);
        var pendentes = new EdicoesPendentes();
        pendentes.Digitado(Campo, "Rua da Matrícula, 20", valor);
        var antes = DadosEfetivos.Gerar(s.Projeto).Json;
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(Atualizar(Ficha(), pendentes)));
        Assert.Equal(antes, DadosEfetivos.Gerar(s.Projeto).Json);
        Assert.Equal("Rua da Matrícula, 20", pendentes.Texto(Campo));
        Assert.False(s.PodeDesfazer);
    }
}
