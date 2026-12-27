using Pmvni.App;
using Pmvni.Composicao.Figuras;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Editor de figura sem tela: o que fica sob o mouse, o arrasto (pixels → normalizado) e o comando que ele gera; e os auxiliares do
/// recorte de prancha.</summary>
public class InteracaoFiguraTestes
{
    static readonly MedidasFigura M = MedidasFigura.De(800, 600);

    static readonly MarcaDesenho Regiao = new(TiposMarcacao.Regiao, 1, null, [.25, .25, .5, .5], "esquerda", .4, null, null, "mk_r");
    static readonly MarcaDesenho Seta = new(TiposMarcacao.Seta, 2, [.8, .7], null, "direita", .7, null, null, "mk_s");
    static readonly MarcaDesenho Texto = new(TiposMarcacao.Texto, null, null, null, "esquerda", .5, [.4, .4], "Janela", "mk_t");

    [Fact]
    public void clique_fora_do_centro_da_alca_nao_move_nem_cria_historico()
    {
        var gesto = new GestoFigura();
        foreach (var (marca, alca, centro) in new[]
        {
            (Regiao, AlcaFigura.CantoInferiorDireito, M.ParaPixel(.5, .5)),
            (Regiao, AlcaFigura.Numero, M.CentroNumero("esquerda", .4)),
            (Seta, AlcaFigura.Ponta, M.ParaPixel(.8, .7)),
        })
        {
            var p = new Ponto(centro.X + 4, centro.Y - 3);
            Assert.Equal(alca, InteracaoFigura.Acertar(M, [marca], p, marca.Id, 12)!.Alca);
            gesto.IniciarArrasto(M, marca, alca, p);
            gesto.Mover(new Ponto(p.X + 20, p.Y + 20));
            Assert.Null(gesto.Concluir("fig", p));
        }
    }

    [Fact]
    public void arrasto_preserva_distancia_do_ponteiro_ao_canto_ponta_e_numero()
    {
        var de = M.ParaPixel(.51, .51);
        var ate = M.ParaPixel(.61, .61);
        var regiao = InteracaoFigura.Arrastar(M, Regiao, AlcaFigura.CantoInferiorDireito, de, ate);
        Assert.Equal(new[] { .25, .25, .6, .6 }, regiao.Caixa!, new Aproximado());
        var seta = InteracaoFigura.Arrastar(M, Seta, AlcaFigura.Ponta, M.ParaPixel(.81, .71), M.ParaPixel(.91, .81));
        Assert.Equal(new[] { .9, .8 }, seta.Alvo!, new Aproximado());
        var numero = InteracaoFigura.Arrastar(M, Regiao, AlcaFigura.Numero, new Ponto(30, 249), new Ponto(30, 309));
        Assert.Equal(.5, numero.Altura, 8);
    }

    [Fact]
    public void alcas_proximas_escolhem_o_canto_correto_e_deixam_o_centro_livre_para_mover()
    {
        var curta = Regiao with { Caixa = [.25, .25, .26, .26] };
        AlcaFigura Alca(double x, double y) => InteracaoFigura.Acertar(M, [curta], M.ParaPixel(x, y), curta.Id, 12)!.Alca;
        Assert.Equal(AlcaFigura.CantoSuperiorDireito, Alca(.26, .25));
        Assert.Equal(AlcaFigura.CantoInferiorEsquerdo, Alca(.25, .26));
        Assert.Equal(AlcaFigura.CantoInferiorDireito, Alca(.26, .26));
        Assert.Equal(AlcaFigura.Caixa, Alca(.255, .255));
    }

    [Fact]
    public void selecao_respeita_camadas_visiveis_texto_sobre_seta_e_seta_sobre_regiao()
    {
        var seta = Seta with { Alvo = [.3, .4], Altura = .4 };
        var p = M.ParaPixel(.4, .4);
        Assert.Equal(new AcertoFigura("mk_t", AlcaFigura.Texto), InteracaoFigura.Acertar(M, [Texto, seta, Regiao], p, null, 4));
        Assert.Equal(new AcertoFigura("mk_s", AlcaFigura.Haste), InteracaoFigura.Acertar(M, [seta, Regiao], p, null, 4));
        // A moldura branca também faz parte da área clicável quando a imagem está ampliada.
        Assert.Equal(AlcaFigura.Texto, InteracaoFigura.Acertar(M, [Texto], new Ponto(p.X + 40, p.Y), null, 1)!.Alca);
    }

    [Fact]
    public void arrastar_marca_importada_respeita_a_geometria_exibida()
    {
        var de = M.ParaPixel(.5, .5);
        var ate = M.ParaPixel(.6, .6);
        var invertida = Regiao with { Caixa = [.5, .5, .25, .25] };
        var redimensionada = InteracaoFigura.Arrastar(M, invertida, AlcaFigura.CantoInferiorDireito, de, ate);
        Assert.Equal(new[] { .25, .25, .6, .6 }, redimensionada.Caixa!, new Aproximado());
        var seta = InteracaoFigura.Arrastar(M, Seta with { Alvo = [.1] }, AlcaFigura.Haste, de, ate);
        Assert.Equal(new[] { .6, .6 }, seta.Alvo!, new Aproximado());
        var texto = InteracaoFigura.Arrastar(M, Texto with { Posicao = null }, AlcaFigura.Texto, de, ate);
        Assert.Equal(new[] { .6, .6 }, texto.Posicao!, new Aproximado());
    }

    [Theory]
    [InlineData(8000, 140)]
    [InlineData(140, 8000)]
    public void clique_em_recorte_estreito_gera_caixa_aceita_pelo_motor(int largura, int altura)
    {
        var m = MedidasFigura.De(largura, altura);
        var c = InteracaoFigura.CaixaDoClique(m, m.ParaPixel(1, 0))!;
        Assert.True(c[2] - c[0] >= .005 && c[3] - c[1] >= .005);
        Assert.All(c, x => Assert.InRange(x, 0, 1));
    }

    [Fact]
    public void arrasto_de_meio_por_cento_nao_vira_clique_e_pode_ser_desfeito_e_refeito()
    {
        var c = RelatorioFicticio.Curto();
        var sessao = new SessaoRevisao(c.Projeto, c.Historico, Ambiente.Contexto());
        sessao.Aplicar(new IncluirFigura("detalhe", "assets/recorte.png", "ARQ", "Detalhe", "Prancha"));
        FiguraRevisao Figura() => c.Projeto.Figuras!.Single(f => f.Id == "detalhe");
        var gesto = new GestoFigura();
        gesto.IniciarRegiao(M, M.ParaPixel(.14, .14));
        var incluir = Assert.IsType<IncluirMarcacao>(gesto.Concluir("detalhe", M.ParaPixel(.145, .145)));
        sessao.Aplicar(incluir);
        Assert.Equal(new[] { .14, .14, .145, .145 }, Assert.Single(Figura().Marcacoes).Caixa!);
        sessao.Desfazer();
        Assert.Empty(Figura().Marcacoes);
        sessao.Refazer();
        Assert.Equal(incluir.Marcacao, Assert.Single(Figura().Marcacoes).Id);
    }

    [Fact]
    public void numero_proximo_da_ponta_continua_acessivel_com_pouco_zoom()
    {
        var seta = Seta with { Alvo = [1, .7] };
        var n = M.CentroNumero("direita", .7);
        Assert.Equal(AlcaFigura.Numero, InteracaoFigura.Acertar(M, [seta], n, seta.Id, 24)!.Alca);
    }

    [Fact]
    public void texto_desliza_da_borda_visivel_sem_salto_ou_edicao_fantasma()
    {
        var texto = Texto with { Posicao = [0, 0] };
        var centro = GeometriaFigura.Forma(M, texto).Texto!.Value;
        var parado = InteracaoFigura.Arrastar(M, texto, AlcaFigura.Texto, centro, new Ponto(0, 0));
        Assert.Null(InteracaoFigura.ComandoDoArrasto("fig", texto, parado, AlcaFigura.Texto));
        var ate = new Ponto(centro.X + 10, centro.Y + 10);
        var movido = InteracaoFigura.Arrastar(M, texto, AlcaFigura.Texto, centro, ate);
        Assert.Equal(ate, GeometriaFigura.Forma(M, movido).Texto!.Value);
    }

    [Fact]
    public void arrasto_com_um_eixo_estreito_preserva_extensao_do_outro_eixo()
    {
        var gesto = new GestoFigura();
        gesto.IniciarRegiao(M, M.ParaPixel(.9, 1));
        var c = Assert.IsType<IncluirMarcacao>(gesto.Concluir("fig", M.ParaPixel(.1, 1))).Caixa!;
        Assert.Equal(.1, c[0], 8);
        Assert.Equal(.9, c[2], 8);
        Assert.True(c[3] - c[1] >= .005);
        Assert.Equal(1, c[3], 8);
    }

    [Fact]
    public void concluir_regiao_preserva_o_comando_apos_perder_a_captura_e_nao_duplica()
    {
        var gesto = new GestoFigura();
        gesto.IniciarRegiao(M, M.ParaPixel(.2, .3));
        var comando = Assert.IsType<IncluirMarcacao>(gesto.Concluir("fig", M.ParaPixel(.6, .7)));
        gesto.Cancelar(); // PointerCaptureLost emitido pela liberação programática do mouse.
        Assert.False(gesto.Ativo);
        Assert.Equal(new[] { .2, .3, .6, .7 }, comando.Caixa!, new Aproximado());
        Assert.Null(gesto.Concluir("fig", M.ParaPixel(.6, .7)));
    }

    [Fact]
    public void cancelar_nao_inclui_regiao()
    {
        var gesto = new GestoFigura();
        gesto.IniciarRegiao(M, M.ParaPixel(.2, .3));
        gesto.Cancelar();
        Assert.Null(gesto.Concluir("fig", M.ParaPixel(.6, .7)));
    }

    [Fact]
    public void clicar_sem_arrastar_inclui_regiao_padrao_em_volta_do_clique()
    {
        // Correção 2026-11-17: com "Marcar região", um clique simples (sem arrastar) não fazia nada além de uma frase no rodapé.
        var gesto = new GestoFigura();
        var ponto = M.ParaPixel(.2, .3);
        gesto.IniciarRegiao(M, ponto);
        var c = Assert.IsType<IncluirMarcacao>(gesto.Concluir("fig", ponto));
        Assert.Equal(TiposMarcacao.Regiao, c.Tipo);
        var caixa = c.Caixa!;
        Assert.Equal(.2, (caixa[0] + caixa[2]) / 2, 6);
        Assert.Equal(.3, (caixa[1] + caixa[3]) / 2, 6);
        // quadrada na tela (mesmo lado em pixels) e grande o bastante para a conferência do comando (0,5% de cada lado)
        Assert.Equal((caixa[2] - caixa[0]) * M.LarguraImagem, (caixa[3] - caixa[1]) * M.AlturaImagem, 6);
        Assert.True(caixa[2] - caixa[0] > .005 && caixa[3] - caixa[1] > .005);
    }

    [Fact]
    public void regiao_do_clique_no_canto_fica_dentro_da_imagem()
    {
        var c = InteracaoFigura.CaixaDoClique(M, M.ParaPixel(0, 1))!;
        Assert.Equal(0, c[0], 9);
        Assert.Equal(1, c[3], 9);
        Assert.True(c[2] > 0 && c[1] < 1);
        Assert.Null(InteracaoFigura.CaixaDoClique(M, new Ponto(M.Margem / 2.0, 10))); // na margem do número: fora da imagem
    }

    [Theory]
    [InlineData(.5, .5, true)]
    [InlineData(0, 0, true)]
    [InlineData(-.01, .5, false)]
    [InlineData(.5, 1.01, false)]
    public void dentro_da_imagem(double nx, double ny, bool esperado) =>
        Assert.Equal(esperado, InteracaoFigura.DentroDaImagem(M, M.ParaPixel(nx, ny)));

    [Fact]
    public void mover_e_redimensionar_concluem_com_a_posicao_da_soltura()
    {
        var gesto = new GestoFigura();
        gesto.IniciarArrasto(M, Regiao, AlcaFigura.Caixa, M.ParaPixel(.3, .3));
        gesto.Mover(M.ParaPixel(.4, .4));
        Assert.NotNull(gesto.Atual);
        var comando = Assert.IsType<MoverMarcacao>(gesto.Concluir("fig", M.ParaPixel(.5, .5)));
        gesto.Cancelar();
        Assert.Equal(.45, comando.Caixa![0], 8);
        Assert.Equal(.45, comando.Caixa![1], 8);
        gesto.IniciarArrasto(M, Regiao, AlcaFigura.CantoInferiorDireito, M.ParaPixel(.5, .5));
        Assert.IsType<RedimensionarMarcacao>(gesto.Concluir("fig", M.ParaPixel(.7, .8)));
    }

    sealed class Aproximado : IEqualityComparer<double>
    {
        public bool Equals(double x, double y) => Math.Abs(x - y) < 1e-8;
        public int GetHashCode(double obj) => 0;
    }

    [Fact]
    public void recorte_converte_os_dois_eixos_e_arredonda_so_no_png()
    {
        // Página de tamanho fracionário: a prévia é arredondada em pixels em cada eixo.
        var r = RecortePdf.DeTela(100, 150, 500, 450, 1000, 600, 500.25, 300.4);
        Assert.Equal(50.025, r.X, 8);
        Assert.Equal(75.1, r.Y, 8);
        Assert.Equal(200.1, r.Largura, 8);
        Assert.Equal(150.2, r.Altura, 8);
        Assert.Equal(417u, r.PixelsLargura);
        Assert.Equal(313u, r.PixelsAltura);
    }

    [Fact]
    public void recorte_invertido_e_fora_da_pagina_e_limitado_a_pagina()
    {
        var r = RecortePdf.DeTela(1200, 700, -10, -20, 1000, 600, 500, 300);
        Assert.Equal(0, r.X);
        Assert.Equal(0, r.Y);
        Assert.Equal(500, r.Largura);
        Assert.Equal(300, r.Altura);
    }

    [Fact]
    public void recorte_vazio_invalido_ou_grande_demais_e_recusado()
    {
        Assert.Throws<ArgumentException>(() => RecortePdf.DeTela(10, 10, 10, 20, 100, 100, 100, 100));
        Assert.Throws<ArgumentException>(() => RecortePdf.DeTela(0, 0, 20, 20, double.NaN, 100, 100, 100));
        Assert.Throws<ArgumentException>(() => RecortePdf.DeTela(0, 0, 100, 100, 100, 100, 20000, 20000));
    }

    [Fact]
    public void procura_projeto_quando_relatorio_esta_numa_subpasta_e_ordena_revisoes()
    {
        var pasta = Path.Combine(Path.GetTempPath(), "pmvni-figuras-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var sub in new[] { "PROJETO/INICIAL", "PROJETO/REVISÃO 02", "DOCUMENTOS", "RELATORIOS/2026", ".pmvni-ai/analise", "DESPACHO" })
                Directory.CreateDirectory(Path.Combine(pasta, sub));
            var inicial = Path.Combine(pasta, "PROJETO/INICIAL/ARQ 01-03.pdf");
            var revisao = Path.Combine(pasta, "PROJETO/REVISÃO 02/ARQ 01-03.pdf");
            foreach (var pdf in new[] { inicial, revisao, Path.Combine(pasta, "DOCUMENTOS/doc.pdf"), Path.Combine(pasta, "DESPACHO/saida.pdf"), Path.Combine(pasta, ".pmvni-ai/analise/relatorio.pdf") })
                File.WriteAllBytes(pdf, []);
            var relatorio = Path.Combine(pasta, "RELATORIOS/2026/Relatorio.rpmvni");
            Assert.Equal(pasta, RecortePrancha.PastaDoProcesso(relatorio));
            Assert.Equal(pasta, RecortePrancha.PastaDoProcesso(Path.Combine(pasta, ".pmvni-ai/analise/Relatorio.rpmvni")));
            var pdfs = RecortePrancha.PdfsDoProcesso(relatorio);
            Assert.Equal(3, pdfs.Count);
            Assert.Equal(Path.GetFullPath(revisao), pdfs[0]);
            Assert.Equal(Path.GetFullPath(inicial), pdfs[1]);
        }
        finally { if (Directory.Exists(pasta)) Directory.Delete(pasta, true); }
    }

    [Fact]
    public void acerta_numero_caixa_canto_e_ponta()
    {
        var marcas = new[] { Regiao, Seta };
        var n = M.CentroNumero("esquerda", .4);
        Assert.Equal(new AcertoFigura("mk_r", AlcaFigura.Numero), InteracaoFigura.Acertar(M, marcas, n, null, 10));
        var meio = M.ParaPixel(.4, .4);
        Assert.Equal(new AcertoFigura("mk_r", AlcaFigura.Caixa), InteracaoFigura.Acertar(M, marcas, meio, null, 10));
        // canto só com a marcação selecionada
        var canto = M.ParaPixel(.5, .5);
        Assert.Equal(AlcaFigura.CantoInferiorDireito, InteracaoFigura.Acertar(M, marcas, canto, "mk_r", 10)!.Alca);
        var ponta = M.ParaPixel(.8, .7);
        Assert.Equal(new AcertoFigura("mk_s", AlcaFigura.Ponta), InteracaoFigura.Acertar(M, marcas, ponta, "mk_s", 10));
        Assert.Null(InteracaoFigura.Acertar(M, marcas, M.ParaPixel(.05, .95), null, 10));
    }

    [Fact]
    public void arrastar_caixa_move_dentro_da_imagem_e_gera_mover()
    {
        var de = M.ParaPixel(.4, .4);
        var para = M.ParaPixel(.9, .4); // empurra para fora da direita: a caixa para na borda
        var nova = InteracaoFigura.Arrastar(M, Regiao, AlcaFigura.Caixa, de, para);
        Assert.Equal(1, nova.Caixa![2], 9);
        Assert.Equal(.75, nova.Caixa![0], 9);
        var c = Assert.IsType<MoverMarcacao>(InteracaoFigura.ComandoDoArrasto("fig", Regiao, nova, AlcaFigura.Caixa));
        Assert.Equal("mk_r", c.Marcacao);
    }

    [Fact]
    public void arrastar_canto_redimensiona_sem_inverter()
    {
        var nova = InteracaoFigura.Arrastar(M, Regiao, AlcaFigura.CantoInferiorDireito, M.ParaPixel(.5, .5), M.ParaPixel(.1, .1));
        Assert.True(nova.Caixa![2] > nova.Caixa[0]);
        Assert.True(nova.Caixa![3] > nova.Caixa[1]);
        Assert.IsType<RedimensionarMarcacao>(InteracaoFigura.ComandoDoArrasto("fig", Regiao, nova, AlcaFigura.CantoInferiorDireito));
    }

    [Fact]
    public void arrastar_numero_troca_de_lado_e_altura()
    {
        var para = new Ponto(M.LarguraTotal - 5, 300);
        var nova = InteracaoFigura.Arrastar(M, Regiao, AlcaFigura.Numero, M.CentroNumero("esquerda", .4), para);
        Assert.Equal("direita", nova.Lado);
        Assert.Equal(.5, nova.Altura, 9);
    }

    [Fact]
    public void numeros_alinhados_sao_clicaveis_e_o_arrasto_parte_do_centro_visivel()
    {
        var marcas = new[] { Regiao, Seta with { Lado = "esquerda", Altura = Regiao.Altura } };
        var formas = GeometriaFigura.Calcular(M, marcas);
        foreach (var forma in formas)
            Assert.Equal(new AcertoFigura(forma.Marca.Id!, AlcaFigura.Numero),
                InteracaoFigura.Acertar(M, marcas, forma.Numero!.Value, null, 10));
        var de = formas[1].Numero!.Value;
        var x = InteracaoFigura.MarcaParaArrasto(M, formas[1], AlcaFigura.Numero);
        var gesto = new GestoFigura();
        gesto.IniciarArrasto(M, x, AlcaFigura.Numero, de);
        Assert.Null(gesto.Concluir("fig", de));
        gesto.IniciarArrasto(M, x, AlcaFigura.Numero, de);
        var mover = Assert.IsType<MoverMarcacao>(gesto.Concluir("fig", de with { Y = de.Y + 15 }));
        Assert.Equal(de.Y + 15, mover.Altura!.Value * M.AlturaImagem, 6);
    }

    [Fact]
    public void sem_movimento_nao_gera_comando()
    {
        var p = M.ParaPixel(.4, .4);
        var igual = InteracaoFigura.Arrastar(M, Regiao, AlcaFigura.Caixa, p, p);
        Assert.Null(InteracaoFigura.ComandoDoArrasto("fig", Regiao, igual, AlcaFigura.Caixa));
    }

    [Fact]
    public void caixa_do_arrasto_fica_na_imagem_e_ordenada()
    {
        var c = InteracaoFigura.CaixaDoArrasto(M, new Ponto(M.LarguraTotal, 700), new Ponto(0, -10));
        Assert.Equal(new double[] { 0, 0, 1, 1 }, c);
    }

    [Theory]
    [InlineData(@"C:\p\PROJETO\ARQ 01-03.pdf", "ARQ 01/03")]
    [InlineData("ARQ 03-2026.pdf", "ARQ 03-2026")]
    [InlineData("ARQ 01-1001.pdf", "ARQ 01-1001")]
    [InlineData("ARQ 01-100-r7.pdf", "ARQ 01/100")]
    [InlineData(@"C:\p\PROJETO\arq_2_5.pdf", "ARQ 02/05")]
    [InlineData(@"C:\p\PROJETO\Planta baixa.pdf", "Planta baixa")]
    public void prancha_sugerida_pelo_nome(string caminho, string esperado) =>
        Assert.Equal(esperado, RecortePrancha.SugerirPrancha(caminho));

    [Fact]
    public void pdfs_do_processo_revisao_mais_recente_primeiro_e_subpastas_fundas()
    {
        var pasta = Path.Combine(Path.GetTempPath(), "pmvni-pdfs-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var r in new[] { @"PROJETO\INICIAL\ARQ\A.pdf", @"PROJETO\REVISÃO 01\B.pdf", @"PROJETO\REVISÃO 02\X\Y\C.pdf", @"DOCUMENTOS\D.pdf", @"DESPACHO 01\E.pdf", @".pmvni-ai\F.pdf" })
            {
                var c = Path.Combine(pasta, r);
                Directory.CreateDirectory(Path.GetDirectoryName(c)!);
                File.WriteAllText(c, "");
            }
            var nomes = RecortePrancha.PdfsDoProcesso(Path.Combine(pasta, "R.rpmvni")).Select(Path.GetFileName).ToArray();
            Assert.Equal(new[] { "C.pdf", "B.pdf", "A.pdf", "D.pdf" }, nomes);
        }
        finally { Directory.Delete(pasta, true); }
    }

    [Fact]
    public void pdfs_do_processo_ficticio_vem_da_pasta_projeto()
    {
        var pasta = Path.Combine(Ambiente.Corpus("processos"), "2099", "0001 - 2099 - FULANO DE EXEMPLO (FICTICIO)");
        var pdfs = RecortePrancha.PdfsDoProcesso(Path.Combine(pasta, "Relatorio.rpmvni"));
        Assert.Equal("ARQ 01-03.pdf", Path.GetFileName(pdfs[0]));
        Assert.DoesNotContain(pdfs, p => p.Contains("DESPACHO", StringComparison.OrdinalIgnoreCase));
    }
}
