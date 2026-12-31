using Pmvni.Composicao;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Web.Testes;

public sealed class TextosDoRelatorioWebTestes(TelaFixture f) : IClassFixture<TelaFixture>
{
    [Fact]
    public async Task ConclusaoRevisadaControlaAConferenciaAPreviaEAExportacao()
    {
        var modelo = ModeloOficial.Carregar();
        var caminho = Path.Combine(Ambiente.RaizRepositorio(), "tests", "corpus", "curto.json");
        var usuario = ContextoUsuario.Atual();
        var pacote = Importador.Importar(File.ReadAllBytes(caminho), caminho, modelo, usuario);
        using var rec = new Recompositor(pacote, modelo);
        var sessao = new SessaoRevisao(pacote.Projeto, pacote.Historico, usuario);
        sessao.Aplicar(new DefinirTextoDoModelo(CamposDoModelo.Conclusao, "", true));
        Assert.Contains("Campo obrigatório ausente: conclusao", rec.Preparar(sessao.Projeto).ErrosFinais);
        sessao.Aplicar(new DefinirTextoDoModelo(CamposDoModelo.Conclusao, "Consultar a Figura 99.", true));
        Assert.Contains(rec.Preparar(sessao.Projeto).ErrosFinais, x => x.StartsWith("CONCLUSÃO"));
        const string conclusao = "Conclusão do teste. Consultar o item 02.";
        sessao.Aplicar(new DefinirTextoDoModelo(CamposDoModelo.Conclusao, conclusao, true));
        var preparado = rec.Preparar(sessao.Projeto);
        Assert.Empty(preparado.ErrosFinais);
        var comp = await rec.ComporAsync(preparado, f.Composicao);
        Assert.Contains(conclusao, string.Join(" ", await f.Composicao.Documento.TextoPorFolhaAsync()));
        var saida = Path.Combine(rec.PastaTrabalho, "conclusao.pdf");
        var pdf = await Exportador.ExportarFinalAsync(preparado.Dados, preparado.CaminhoDados, preparado.Config, saida, comp.Plano, modelo);
        Assert.Equal(comp.Plano.ParaJson(), pdf.Plano.ParaJson());
        Assert.True(new FileInfo(saida).Length > 1000);
    }

    [Fact]
    public async Task EditaTextoEPaginaNaPreviaENoPdf()
    {
        var modelo = ModeloOficial.Carregar();
        var caminho = Path.Combine(Ambiente.RaizRepositorio(), "tests", "corpus", "curto.json");
        var usuario = ContextoUsuario.Atual();
        var pacote = Importador.Importar(File.ReadAllBytes(caminho), caminho, modelo, usuario);
        using var rec = new Recompositor(pacote, modelo);
        var inicial = rec.Preparar(pacote.Projeto);
        var titulo = Assert.Single(inicial.Render.Textos, t => t.Value.Original == "CONCLUSÃO").Key;
        var sessao = new SessaoRevisao(pacote.Projeto, pacote.Historico, usuario);
        Assert.NotNull(sessao.Aplicar(new DefinirTextoDoModelo(titulo, "Conclusão revisada no teste", true)));
        // Cabeçalho e rodapé seguem o modelo (28/11/2026).
        Assert.Throws<ComandoRecusadoException>(() => sessao.Aplicar(new DefinirTextoDoModelo("rodape-direita", "PÁGINA {n} DE {t} · TESTE", true)));
        // Os blocos da capa seguem o modelo (28/11/2026): não saem pelo texto do modelo (a capa se edita na janela da capa).
        foreach (var classe in new[] { "confirm", "ic" })
        {
            var daCapa = inicial.Render.Textos.First(t => t.Key.StartsWith("grupo-" + classe + "-", StringComparison.Ordinal));
            Assert.Throws<ComandoRecusadoException>(() => sessao.Aplicar(new DefinirTextoDoModelo(daCapa.Key, null, false)));
        }
        var grupo = inicial.Render.Textos.First(t => t.Key.StartsWith("grupo-sec-", StringComparison.Ordinal) && t.Value.Atual.Contains("FONTES E REFERÊNCIAS"));
        Assert.NotNull(sessao.Aplicar(new DefinirTextoDoModelo(grupo.Key, null, false)));
        var preparado = rec.Preparar(sessao.Projeto);
        Assert.Contains("PONTOS A CONFIRMAR", preparado.Render.Html);
        Assert.DoesNotContain("FONTES E REFERÊNCIAS", preparado.Render.Html);
        Assert.DoesNotContain("<div class=\"refs\">", preparado.Render.Html);
        Assert.Contains("CONCLUS", preparado.Render.Html.ToUpperInvariant());
        Assert.Empty(preparado.ErrosFinais);
        var comp = await rec.ComporAsync(preparado, f.Composicao);
        var previa = string.Join(" ", await f.Composicao.Documento.TextoPorFolhaAsync());
        Assert.Contains("Conclusão revisada no teste", previa, StringComparison.OrdinalIgnoreCase);
        var saida = Path.Combine(rec.PastaTrabalho, "revisado.pdf");
        var pdf = await Exportador.ExportarFinalAsync(preparado.Dados, preparado.CaminhoDados, preparado.Config, saida, comp.Plano, modelo);
        Assert.Equal(comp.Folhas, pdf.Folhas);
        Assert.True(new FileInfo(saida).Length > 1000);
        Assert.Equal(comp.Plano.ParaJson(), pdf.Plano.ParaJson());
    }
}
