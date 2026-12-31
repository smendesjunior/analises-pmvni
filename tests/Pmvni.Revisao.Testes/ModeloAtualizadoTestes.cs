using System.Text.Json.Nodes;
using Pmvni.App;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class ModeloAtualizadoTestes
{
    static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();
    static ConteudoPacote Curto()
    {
        var caminho = Ambiente.Corpus("curto.json");
        return Importador.Importar(File.ReadAllBytes(caminho), caminho, Modelo, Ambiente.Contexto());
    }

    static ResultadoRender Render(Projeto p, bool rascunho = false, ModeloCarregado? modelo = null) =>
        RelatorioRenderer.Renderizar(DadosEfetivos.Gerar(p, true).Json, "dados.json",
            new(false, rascunho, UsarProfissionalLocal: false, EditarTextos: true), modelo ?? Modelo);

    [Fact]
    public void TituloDaNavegacaoApontaParaOGrupoDaFolha()
    {
        var r = Render(Curto().Projeto, true);
        var secao = Assert.Single(r.Refs, x => x.Seletor == ".sec" && x.Rotulo == "CONCLUSÃO");
        Assert.NotNull(secao.ChaveDoModelo);
        Assert.Equal(CamposDoModelo.GrupoConclusao, r.Textos[secao.ChaveDoModelo].Grupo);
    }

    [Fact]
    public void ConclusaoVaziaNaoTomaODeficitEExigePreenchimentoAntesDaSaida()
    {
        var c = Curto();
        var p = c.Projeto;
        p.Documento["conclusao"] = "";
        p.Documento["deficits_vaos"] = new JsonArray("Déficit de 2 m²");
        var textos = Render(p, true).Textos;
        var campos = GruposEspeciais.Campos(textos, CamposDoModelo.GrupoConclusao);
        Assert.Equal(2, campos.Count);
        Assert.Equal("", textos[campos[0].Chave].Atual);
        Assert.Equal("Déficit de 2 m²", textos[campos[1].Chave].Atual);
        Assert.Contains("Campo obrigatório ausente: conclusao", Render(p).Erros);
        var s = new SessaoRevisao(p, c.Historico, Ambiente.Contexto());
        s.Aplicar(new DefinirTextoDoModelo(campos[0].Chave, "Conclusão preenchida.", true));
        var final = Render(p);
        Assert.True(final.Ok, string.Join(", ", final.Erros));
        Assert.Equal("", final.Textos[campos[0].Chave].Original);
        Assert.Contains("Conclusão preenchida.", final.Html);
        s.Aplicar(new DefinirTextoDoModelo(campos[0].Chave, "", true));
        Assert.False(Render(p).Ok);
        Assert.Contains("Campo obrigatório ausente: conclusao", ConferenciaRevisao.Erros(p));
    }

    [Fact]
    public void CitacoesSeguemAConclusaoImpressaMesmoAposExcluirOuRestaurar()
    {
        var c = Curto();
        var p = c.Projeto;
        var s = new SessaoRevisao(p, c.Historico, Ambiente.Contexto());
        s.Aplicar(new DefinirTextoDoModelo("conclusao", "Ver Figura 99 e item 97.", true));
        Assert.Equal(2, ReferenciasCruzadas.Quebradas(p).Count);
        s.Aplicar(new DefinirTextoDoModelo("conclusao", "Ver o item 03.", true));
        Assert.Empty(ReferenciasCruzadas.Quebradas(p));
        var terceiro = p.Incluidos[2].Id;
        s.Aplicar(new Excluir(p.Incluidos[0].Id));
        Assert.Contains("Ver o item 02.", Render(p, true).Html);
        s.Aplicar(new Excluir(terceiro));
        Assert.Contains(ReferenciasCruzadas.Quebradas(p), e => e.StartsWith("CONCLUSÃO"));
        Assert.Single(ConferenciaRevisao.CitacoesAExcluidos(p));
        s.Aplicar(new DefinirTextoDoModelo("conclusao", "Sem essa referência.", true));
        Assert.Empty(ReferenciasCruzadas.Quebradas(p));
        s.Desfazer();
        Assert.Single(ConferenciaRevisao.CitacoesAExcluidos(p));
    }

    [Theory]
    [InlineData(250, "6.0.14", false)]
    [InlineData(233, "6.1.0", false)]
    [InlineData(237, "6.1.16", false)]
    [InlineData(280, "6.0.14", true)]
    [InlineData(267, "10.2.3", true)]
    public void ConclusaoAntigaNaoMudaDeCampo(int numero, string versao, bool comparativo)
    {
        var c = Curto();
        var p = c.Projeto;
        if (comparativo) p.Documento["config"] = new JsonObject { ["tipo"] = "comparativo" };
        var chave = numero.ToString();
        var revisao = new JsonObject { ["texto"] = "Conclusão recuperada", ["visivel"] = true };
        p.TextosDoModelo[chave] = revisao;
        var css = versao == "6.0.14" ? "602068b76684b960f45fac8cfcfa07fde82ab68839a4d7a8bed785438f59ac22" : c.Manifesto.Sha256Css;
        var data = new DateTimeOffset(2026, 12, versao == "6.0.14" ? 7 : 8, 12, 0, 0, TimeSpan.Zero);
        using var pasta = Ambiente.PastaDeTeste("chaves-modelo");
        var caminho = Path.Combine(pasta, "antigo.rpmvni");
        var registro = new RegistroHistorico(2, data, "teste", nameof(DefinirTextoDoModelo), "modelo", chave, null, revisao, null);
        Pacote.Gravar(caminho, c with { Manifesto = c.Manifesto with { AppVersao = versao, Sha256Css = css }, Historico = [registro] }, null);
        var aberto = Pacote.Ler(caminho, completarMapa: false).Conteudo.Projeto;
        var modelo = Modelo with { Html = Modelo.Html.Replace("<body>", "<body><p>Texto acrescentado no modelo</p>") };
        var r = Render(aberto, true, modelo);
        Assert.Equal("Conclusão recuperada", r.Textos[CamposDoModelo.Conclusao].Atual);
        Assert.Single(r.Textos, t => t.Value.Atual == "Conclusão recuperada");
    }

    [Fact]
    public void PosicaoAmbiguaFicaNoPacoteEEmCompararMasNaoNoDocumentoEfetivo()
    {
        var c = Curto();
        const string frase = "Conferir origem desta redação";
        c.Projeto.TextosDoModelo["233"] = new JsonObject { ["texto"] = frase, ["visivel"] = true };
        using var pasta = Ambiente.PastaDeTeste("chave-ambigua");
        var caminho = Path.Combine(pasta, "antigo.rpmvni");
        // A posição 233 era a conclusão antes de 6.1.16 e outro texto depois dela.
        Pacote.Gravar(caminho, c with { Manifesto = c.Manifesto with { AppVersao = "6.1.0" }, Historico = [] }, null);
        var copia = Pacote.Ler(caminho, completarMapa: false).Conteudo;
        var salvo = Path.Combine(pasta, "gravado.rpmvni");
        Pacote.Gravar(salvo, copia, null);
        var reaberto = Pacote.Ler(salvo, completarMapa: false).Conteudo;
        var p = reaberto.Projeto;
        Assert.Equal(frase, p.TextosDoModelo["233"]?["texto"]?.ToString());
        Assert.Null(JsonNode.Parse(DadosEfetivos.Gerar(p).Json)?["_textos_da_revisao"]?["233"]);
        var r = Render(p, true);
        Assert.DoesNotContain(frase, r.Html);
        Assert.Contains(frase, ComparacaoDoRelatorio.Texto(p, reaberto.Historico, r.Textos));
    }

    [Fact]
    public void ComparacaoMostraConclusaoOcultaFonteMapaETextoSemVinculoSemSomarItens()
    {
        var c = Curto();
        var p = c.Projeto;
        var s = new SessaoRevisao(p, c.Historico, Ambiente.Contexto());
        var chave = Render(p, true).Textos.First(t => t.Value.Expressao == "r.texto").Key;
        s.Aplicar(new DefinirTextoDoModelo(chave, "Fonte revisada", true));
        s.Aplicar(new DefinirTextoDoModelo("conclusao", "Conclusão revisada", false));
        p.TextosDoModelo["233"] = new JsonObject { ["texto"] = "Revisão antiga ambígua" };
        p.Mapa = new JsonObject { ["fonte"] = "Base municipal simulada" };
        var r = Render(p, true);
        Assert.DoesNotContain("Revisão antiga ambígua", r.Html);
        var texto = ComparacaoDoRelatorio.Texto(p, s.HistoricoCompleto, r.Textos);
        foreach (var trecho in new[] { "0 itens alterados", "Fonte revisada", "Conclusão revisada", "Oculto", "Base municipal simulada", "Revisão antiga ambígua" })
            Assert.Contains(trecho, texto);
    }
}
