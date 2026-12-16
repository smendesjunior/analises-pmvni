using System.Text.Json.Nodes;
using Pmvni.Composicao.Figuras;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class FigurasMistasTestes
{
    [Fact]
    public void Nota_gravada_na_imagem_e_texto_livre_vetorial_continuam_independentes()
    {
        var c = RelatorioFicticio.Curto();
        var p = c.Projeto;
        p.Documento["figuras"] = JsonNode.Parse("""
            [{"id":"vista","imagem":"assets/vista.png","titulo":"Fachada",
              "notas":[{"elemento":"Porta","texto":"Medir","itens":"item 01"},
                  {"elemento":"Pilar","texto":"Conferir","itens":"item 01"}],
              "marcacoes":[{"tipo":"texto","texto":"Norte","posicao":[0.1,0.3]},
                  {"tipo":"seta","numero":2,"alvo":[0.4,0.6]}]}]
            """);
        var s = new SessaoRevisao(p, c.Historico, Ambiente.Contexto());
        var fig = Assert.Single(CamadaFiguras.Inicial(p));
        var nota = Assert.Single(fig.Marcacoes, m => m.Gravada);
        var livre = Assert.Single(fig.Marcacoes, m => m.Tipo == TiposMarcacao.Texto);
        Assert.Equal("Medir", nota.Texto);
        Assert.Equal("Pilar", Assert.Single(fig.Marcacoes, m => m.Numerada && !m.Gravada).Elemento);
        Assert.Equal("Norte", livre.Texto);
        s.Aplicar(new DefinirLegenda(fig.Id, livre.Id, null, "Norte real"));
        s.Aplicar(new MoverMarcacao(fig.Id, livre.Id, Posicao: [.4, .7]));
        var diferencas = ComparacaoFiguras.Texto(p);
        Assert.Contains("«Norte» → «Norte real»", diferencas);
        Assert.Contains("movida ou redimensionada", diferencas);
        var registro = s.Aplicar(new ExcluirMarcacao(fig.Id, livre.Id));
        Assert.Contains("removida", DescricaoHistorico.Texto(registro!, p));
        Assert.Contains("Texto «Norte» removida", ComparacaoFiguras.Texto(p));
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new ExcluirMarcacao(fig.Id, nota.Id)));
    }

    [Fact]
    public void Figura_sem_id_nao_colide_com_id_explicito_e_a_comparacao_identifica_cada_uma()
    {
        var c = RelatorioFicticio.Curto();
        var p = c.Projeto;
        p.Documento["figuras"] = JsonNode.Parse("""
            [{"id":"figura-2","titulo":"Recebida A"},{"titulo":"Recebida B"}]
            """);
        var inicial = CamadaFiguras.Inicial(p);
        Assert.NotEqual(inicial[0].Id, inicial[1].Id);
        Assert.Equal("figura-2", inicial[0].Id);
        var s = new SessaoRevisao(p, c.Historico, Ambiente.Contexto());
        s.Aplicar(new DefinirTextoFigura(inicial[1].Id, "titulo", "Detalhe revisto"));
        s.Aplicar(new IncluirFigura("recorte", "assets/nova.png", "2", "Recorte", "Arquivo de teste",
            new JsonObject { ["pdf"] = "Prancha.pdf", ["pagina"] = 2 }));
        Assert.Contains("Título: «Recebida B» → «Detalhe revisto»", ComparacaoFiguras.Texto(p));
        Assert.Contains("Recorte de prancha incluído (de «Prancha.pdf», página 2)", ComparacaoFiguras.Texto(p));
    }
}
