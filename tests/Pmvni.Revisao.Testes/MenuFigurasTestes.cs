using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Página Inicial › Figuras ▾ (correções 2026-11-16): abre o editor de figuras direto da faixa, escolhendo a figura no menu.</summary>
public class MenuFigurasTestes
{
    [Fact]
    public void figuras_na_pagina_inicial_e_um_menu_dinamico_com_dica()
    {
        var inicio = Faixas.Para(Modulo.Relatorios).Abas.Single(a => a.Nome == "Página Inicial");
        var c = inicio.Comandos.Single(x => x.Id == ComandosApp.FigurasAbrirEditor);
        Assert.Equal("Figuras", c.Rotulo);
        Assert.Equal(TipoComando.Menu, c.Tipo);
        Assert.Empty(c.Itens!);   // os itens vêm da janela quando o menu abre (como Recentes)
        Assert.Equal(Glifos.Figuras, c.Glifo);
        Assert.Equal("Abrir uma figura no editor de figuras", c.TextoCompleto);
        Assert.True(ComandosApp.SoDoRelatorio(ComandosApp.FigurasAbrirEditor));
        Assert.Contains("editor", DicasComandos.Descricao(ComandosApp.FigurasAbrirEditor));
        // A aba Figuras continua com os seus comandos.
        Assert.Contains(Faixas.Para(Modulo.Relatorios).Abas.Single(a => a.Nome == "Figuras").Comandos, x => x.Id == ComandosApp.FigurasEditar);
    }

    [Fact]
    public void itens_do_menu_numeram_as_figuras_com_o_titulo()
    {
        var itens = MenuFiguras.Itens([("f1", "Implantação"), ("f2", null), ("f3", "  Volumetria ")]);
        Assert.Equal(new[] { ("f1", "Figura 1 — Implantação"), ("f2", "Figura 2"), ("f3", "Figura 3 — Volumetria") }, itens);
        Assert.Empty(MenuFiguras.Itens([]));
    }

    [Fact]
    public void conteudo_oculto_identifica_figura_nota_texto_e_legenda_e_ignora_marca_removida()
    {
        var c = RelatorioFicticio.Curto();
        var p = c.Projeto;
        var s = new SessaoRevisao(p, c.Historico, Ambiente.Contexto());
        s.Aplicar(new IncluirFigura("fig_1", "assets/vista.png", "ARQ", "Fachada", "Projeto"));
        s.Aplicar(new IncluirMarcacao("fig_1", "mk_1", "seta", Alvo: [.7, .2]));
        s.Aplicar(new IncluirMarcacao("fig_1", "mk_2", "seta", Alvo: [.2, .8]));
        s.Aplicar(new IncluirMarcacao("fig_1", "mk_3", "texto", Posicao: [.5, .5], Texto: "Porta"));
        var figura = p.Figuras!.Single(f => f.Id == "fig_1");
        string Rotulo(string campo) => MenuFiguras.RotuloCampoOculto(figura, true, "Figura 1 — Fachada", campo);
        Assert.Equal("Figura 1 — Fachada · Legenda", Rotulo("texto"));
        Assert.Equal("Figura 1 — Fachada · Nota 2", Rotulo("marcacao/mk_1"));
        Assert.Equal("Figura 1 — Fachada · Nota 1 · título", Rotulo("marcacao/mk_2/elemento"));
        Assert.Equal("Figura 1 — Fachada · Marcação de texto 1", Rotulo("marcacao/mk_3"));
        s.Aplicar(new DefinirVisibilidadeDoCampo("fig_1", "marcacao/mk_1", false));
        s.Aplicar(new ExcluirMarcacao("fig_1", "mk_1"));
        Assert.DoesNotContain(("fig_1", "marcacao/mk_1"), TextosRevisados.CamposOcultos(p));
        s.Desfazer();
        Assert.Contains(("fig_1", "marcacao/mk_1"), TextosRevisados.CamposOcultos(p));
    }
}
