using Pmvni.Legislacao.Testes.Ficticios;
using Xunit;

namespace Pmvni.Legislacao.Testes;

public sealed class IndiceTestes : IDisposable
{
    readonly Cenario c = new("indice");

    public void Dispose() => c.Dispose();

    [Theory]
    [InlineData("Ocupação", "ocupacao")]
    [InlineData("  AFASTAMENTO   frontal\n", "afastamento frontal")]
    [InlineData("edifi­cações", "edificacoes")]
    [InlineData("Art. 1º", "art. 1º")]
    [InlineData("Ação\r\n\tCivil", "acao civil")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    public void normalizar(string entrada, string esperado) => Assert.Equal(esperado, TextoPesquisa.Normalizar(entrada));

    [Fact]
    public void mapa_aponta_cada_caractere_normalizado_para_o_original()
    {
        var (n, origem) = TextoPesquisa.ComMapa("  Ação  ­do\nSolo ");
        Assert.Equal("acao do solo", n);
        Assert.Equal(n.Length, origem.Length);
        // "Ação" começa no índice 2; "do" depois do hífen suave; "Solo" depois da quebra de linha.
        Assert.Equal([2, 3, 4, 5, 6, 9, 10, 11, 12, 13, 14, 15], origem);
    }

    [Fact]
    public void emoji_e_par_de_surrogates_sao_um_caractere_so()
    {
        Assert.Equal("par 😀 emoji", TextoPesquisa.Normalizar("Par 😀 EMOJI"));
        var (n, origem) = TextoPesquisa.ComMapa("Ação 😀 Ok");
        Assert.Equal("acao 😀 ok", n);
        Assert.Equal(n.Length, origem.Length);
        // A(0) ç(1) ã(2) o(3) ' '(4) 😀(5,6) ' '(7) O(8) k(9): o par ocupa duas posições normalizadas, as duas apontam para o início do par.
        Assert.Equal([0, 1, 2, 3, 4, 5, 5, 7, 8, 9], origem);
        Assert.Equal("𝐀b", TextoPesquisa.Normalizar("𝐀B")); // letra matemática (fora do BMP) não quebra a NFD
    }

    [Fact]
    public void surrogate_solto_nao_derruba_a_normalizacao()
    {
        Assert.Equal("a\uD800b", TextoPesquisa.Normalizar("A\uD800B")); // fica como está
        Assert.Equal("\uDC00x", TextoPesquisa.Normalizar("\uDC00X"));
        var (n, origem) = TextoPesquisa.ComMapa("é\uD83D");
        Assert.Equal("e\uD83D", n);
        Assert.Equal([0, 1], origem);
    }

    [Fact]
    public void pagina_com_emoji_carrega_e_pesquisa_com_posicoes_certas()
    {
        var lei = Lei();
        var longa = new string('x', 120) + " 😀 ocupação " + new string('y', 120);
        c.Acervo.GravarIndice(lei.Id, new ResultadoExtracao(["Par 😀 emoji", longa, "sem nada"]));
        var indice = IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None);

        var r = indice.Pesquisar("emoji");
        Assert.Equal("Par 😀 emoji", Assert.Single(r.Resultados).Trecho);
        Assert.Equal(1, indice.Pesquisar("😀").Resultados[0].Pagina);
        Assert.Equal(2, indice.Pesquisar("😀").Total);
        var t = indice.Pesquisar("OCUPAÇÃO").Resultados.Single();
        Assert.Equal(2, t.Pagina);
        Assert.Contains("😀 ocupação", t.Trecho);
        foreach (var x in indice.Pesquisar("😀").Resultados) Assert.True(SemSurrogateSolto(x.Trecho), x.Trecho);
        Assert.Equal("Par 😀 emoji", indice.Pesquisar("par 😀").Resultados.Single().Trecho); // termo com o emoji no fim
    }

    [Fact]
    public void trecho_nao_corta_o_par_de_surrogates_na_borda_da_janela()
    {
        var lei = Lei();
        // O emoji cai exatamente nas bordas possíveis da janela de 160: testa várias posições.
        var paginas = Enumerable.Range(0, 12).Select(k => new string('x', 70 + k) + "ocupacao" + string.Concat(Enumerable.Repeat("😀", 60))).ToArray();
        c.Acervo.GravarIndice(lei.Id, new ResultadoExtracao(paginas));
        foreach (var x in IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None).Pesquisar("ocupacao").Resultados)
            Assert.True(SemSurrogateSolto(x.Trecho.Trim('…')), x.Trecho);
    }

    [Fact]
    public void surrogate_solto_no_termo_ou_no_texto_nao_derruba_a_pesquisa()
    {
        var lei = Lei();
        c.Acervo.GravarIndice(lei.Id, new ResultadoExtracao(["texto com \uD800 solto e ocupação"]));
        var indice = IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None);
        Assert.Equal(1, indice.Pesquisar("ocupacao").Total);
        Assert.Equal(0, indice.Pesquisar("\uD800x").Total); // não lança
        Assert.Equal(0, indice.Pesquisar("\uDC00\uD800").Total);
    }

    static bool SemSurrogateSolto(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { i++; continue; }
            if (char.IsSurrogate(s[i])) return false;
        }
        return true;
    }

    Anexo Lei() => c.Anexar(Cenario.Lei);

    [Fact]
    public void pesquisa_em_todas_sem_acento_nem_caixa()
    {
        var lei = c.Anexar(Cenario.Lei);
        var nt = c.Anexar(Cenario.Nt);
        var indice = IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None);

        Assert.Contains(lei.Id, indice.LeisComTexto("OCUPACAO"));
        var r = indice.Pesquisar("AFASTAMENTO");
        Assert.Equal(4, r.Total);
        Assert.Equal(2, r.Leis);
        Assert.Equal([(nt.Id, 2), (lei.Id, 1), (lei.Id, 2), (lei.Id, 3)], r.Resultados.Select(x => (x.AnexoId, x.Pagina)));
        Assert.Equal("5.1 O afastamento entre edificações fictícias é de 4,00 m.", r.Resultados[0].Trecho);
        Assert.Equal("Art. 2º O afastamento frontal mínimo é de 3,00 m. Art. 3º A taxa de ocupação máxima é de 60%.", r.Resultados[2].Trecho);
        Assert.All(r.Resultados, x => Assert.Equal(1, x.OcorrenciasNaPagina));

        Assert.Equal([(lei.Id, 2), (lei.Id, 3)], indice.Pesquisar("ocupacao").Resultados.Select(x => (x.AnexoId, x.Pagina)));
        Assert.Equal([(lei.Id, 1), (lei.Id, 2)], indice.Pesquisar("afastamento frontal").Resultados.Select(x => (x.AnexoId, x.Pagina)));
        // Trechos por lei, para a lista filtrada: as primeiras páginas com o termo, o total de páginas e onde o termo está no trecho.
        var porLei = indice.TrechosPorLei("AFASTAMENTO", 2);
        Assert.Equal([1, 2], porLei[lei.Id].Trechos.Select(x => x.Pagina));
        Assert.Equal(3, porLei[lei.Id].Paginas);
        Assert.Equal(1, porLei[nt.Id].Paginas);
        Assert.Empty(indice.TrechosPorLei("a"));
        var trecho = porLei[nt.Id].Trechos[0].Trecho;
        var alvo = IndiceLegislacao.TermoNoTrecho(trecho, "AFASTAMENTO");
        Assert.NotNull(alvo);
        Assert.Equal("afastamento", trecho.Substring(alvo.Value.Inicio, alvo.Value.Tamanho));
        Assert.Equal("ocupação", "taxa de ocupação máxima".Substring(8, IndiceLegislacao.TermoNoTrecho("taxa de ocupação máxima", "OCUPACAO")!.Value.Tamanho));
        Assert.Null(IndiceLegislacao.TermoNoTrecho(trecho, "inexistente"));
        // Acento no termo também vale, e a página conta uma vez só.
        Assert.Equal(2, indice.Pesquisar("OCUPAÇÃO").Total);
        Assert.Equal(0, indice.Pesquisar("inexistente").Total);
    }

    [Fact]
    public void ocorrencias_na_pagina_contam_todas()
    {
        var lei = Lei();
        c.Acervo.GravarIndice(lei.Id, new ResultadoExtracao(["Art. 1º foo bar Foo", "x", "FOO foo foo foo"]));
        var r = IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None).Pesquisar("foo");
        Assert.Equal([(1, 2), (3, 4)], r.Resultados.Select(x => (x.Pagina, x.OcorrenciasNaPagina)));
        Assert.Equal(2, r.Total); // um resultado por página
    }

    [Fact]
    public void trecho_de_ate_160_com_reticencias()
    {
        var lei = Lei();
        var pagina = new string('x', 499) + "OCUPAÇÃO" + new string('y', 493); // 1.000 caracteres, o termo na posição 500
        Assert.Equal(1000, pagina.Length);
        c.Acervo.GravarIndice(lei.Id, new ResultadoExtracao([pagina, "ocupação no começo " + new string('z', 500), new string('w', 500) + " fim ocupação"]));

        var r = IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None).Pesquisar("ocupacao");

        var t = r.Resultados[0].Trecho;
        Assert.StartsWith("…", t);
        Assert.EndsWith("…", t);
        Assert.InRange(t.Length, 1, 162);
        Assert.Contains("OCUPAÇÃO", t); // com a caixa original
        Assert.StartsWith("ocupação no começo", r.Resultados[1].Trecho); // sem reticências no começo
        Assert.EndsWith("…", r.Resultados[1].Trecho);
        Assert.DoesNotContain("…", r.Resultados[1].Trecho[..^1]);
        Assert.StartsWith("…", r.Resultados[2].Trecho);
        Assert.EndsWith("fim ocupação", r.Resultados[2].Trecho); // sem reticências no fim
    }

    [Fact]
    public void trecho_colapsa_espacos_do_texto_original()
    {
        var lei = Lei();
        c.Acervo.GravarIndice(lei.Id, new ResultadoExtracao(["Linha um\nLinha  dois   com Ação\n\nlinha três"]));
        var r = IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None).Pesquisar("acao");
        Assert.Equal("Linha um Linha dois com Ação linha três", r.Resultados.Single().Trecho);
    }

    [Fact]
    public void termo_curto_nao_pesquisa()
    {
        Lei();
        var indice = IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None);
        Assert.Equal(0, indice.Pesquisar("a").Total);
        Assert.Equal(0, indice.Pesquisar("  a  ").Total);
        Assert.Equal(0, indice.Pesquisar("").Total);
        Assert.Empty(indice.Pesquisar("­").Resultados);
        Assert.True(indice.Pesquisar("ar").Total > 0);
    }

    [Fact]
    public void limita_a_200_e_informa_o_total()
    {
        var lei = Lei();
        c.Acervo.GravarIndice(lei.Id, new ResultadoExtracao([.. Enumerable.Range(1, 300).Select(i => "afastamento " + i)]));

        var r = IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None).Pesquisar("afastamento");

        Assert.Equal(200, r.Resultados.Count);
        Assert.Equal(300, r.Total);
        Assert.Equal(1, r.Leis);
        Assert.Equal(Enumerable.Range(1, 200), r.Resultados.Select(x => x.Pagina));
        Assert.Equal(5, IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None).Pesquisar("afastamento", 5).Resultados.Count);
    }

    [Fact]
    public void atualizar_tira_o_excluido_e_traz_o_novo()
    {
        var lei = c.Anexar(Cenario.Lei);
        var nt = c.Anexar(Cenario.Nt);
        var indice = IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None);
        Assert.Equal(4, indice.Pesquisar("afastamento").Total);

        c.Acervo.Excluir(nt.Id);
        indice.Atualizar(c.Acervo);
        Assert.All(indice.Pesquisar("afastamento").Resultados, x => Assert.Equal(lei.Id, x.AnexoId));
        Assert.Equal(3, indice.Pesquisar("afastamento").Total);

        var federal = c.Anexar(Cenario.Federal);
        indice.Atualizar(c.Acervo);
        Assert.Equal([(federal.Id, 1)], indice.Pesquisar("parcelamento").Resultados.Select(x => (x.AnexoId, x.Pagina)));
    }

    [Fact]
    public void atualizar_acompanha_titulo_e_esfera_e_o_indice_que_chega_depois()
    {
        var lei = c.Anexar(Cenario.Lei);
        var nt = c.Anexar(Cenario.Nt);
        File.Delete(Path.Combine(c.Dados, nt.Sha256 + ".texto.json.gz"));
        var indice = IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None);
        Assert.Equal(3, indice.Pesquisar("afastamento").Total); // a NT sem índice fica fora

        c.Acervo.GravarIndice(nt.Id, c.Extrair(Path.Combine(c.Dados, nt.Sha256 + ".pdf")));
        c.Acervo.DefinirEsfera(lei.Id, Esfera.Federal);
        indice.Atualizar(c.Acervo);

        Assert.Equal([(lei.Id, 1), (lei.Id, 2), (lei.Id, 3), (nt.Id, 2)], indice.Pesquisar("afastamento").Resultados.Select(x => (x.AnexoId, x.Pagina)));
    }

    [Fact]
    public void atualizar_rele_o_indice_regravado_e_retira_o_que_sumiu_sem_troca_do_pdf()
    {
        var lei = Lei();
        var indice = IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None);
        Assert.Equal(3, indice.Pesquisar("afastamento").Total);

        var outra = c.Novo();
        Assert.True(outra.GravarIndice(lei.Id, new ResultadoExtracao(["Artigo reindexado"]), lei.Sha256));
        indice.Atualizar(c.Acervo);
        Assert.Empty(indice.Pesquisar("afastamento").Resultados);
        Assert.Equal(lei.Id, Assert.Single(indice.Pesquisar("reindexado").Resultados).AnexoId);

        File.Delete(Path.Combine(c.Dados, lei.Sha256 + ".texto.json.gz"));
        indice.Atualizar(c.Acervo);
        Assert.Empty(indice.LeisComTexto("reindexado"));
        Assert.Empty(indice.TrechosPorLei("reindexado"));
    }

    [Fact]
    public void extracao_atrasada_nao_grava_texto_paginas_ou_figuras_na_nova_versao()
    {
        var lei = Lei();
        var shaLido = Path.GetFileNameWithoutExtension(c.Acervo.CaminhoPdf(lei.Id)!);
        var outra = c.Novo();
        var entrada = outra.Preparar(c.Original(Cenario.Lei2), lei.Id);
        var extraido = c.Extrair(entrada.Caminho);
        var nova = outra.ConfirmarSubstituicao(lei.Id, entrada, extraido);
        Assert.NotEqual(shaLido, nova.Sha256);

        Assert.False(c.Acervo.GravarIndice(lei.Id, new ResultadoExtracao(["texto antigo"]), shaLido));
        Assert.False(c.Acervo.GravarFiguras(lei.Id, [], shaLido));
        Assert.Equal(nova.Paginas, Assert.Single(outra.Listar()).Paginas);
        Assert.Equal(extraido.TextoPorPagina, outra.TextoPorPagina(lei.Id));
        Assert.Null(outra.Figuras(lei.Id));
        Assert.True(outra.GravarFiguras(nova.Id, [], nova.Sha256));
        Assert.Empty(outra.Figuras(nova.Id)!);
    }

    [Fact]
    public void pesquisa_no_anexo_aplica_o_filtro_antes_do_limite_e_da_contagem()
    {
        var anterior = c.Anexar(Cenario.Lei);
        var atual = c.Anexar(Cenario.Nt);
        var indice = IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None);
        Assert.Equal(4, indice.Pesquisar("afastamento").Total);
        var resultado = indice.Pesquisar("afastamento", max: 1, somenteAnexo: atual.Id);
        Assert.Equal(1, resultado.Total);
        Assert.Equal(1, resultado.Leis);
        Assert.Equal(atual.Id, Assert.Single(resultado.Resultados).AnexoId);
        Assert.Equal(3, indice.Pesquisar("afastamento", max: 1, somenteAnexo: anterior.Id).Total);
        Assert.Empty(indice.Pesquisar("afastamento", somenteAnexo: "ausente").Resultados);
    }

    [Fact]
    public void ocr_parcial_reagenda_so_paginas_que_falharam_ou_ainda_nao_foram_lidas()
    {
        var lei = Lei();
        c.Acervo.GravarIndice(lei.Id, new ResultadoExtracao(["", "", ""]));
        var indice = IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None);
        Assert.True(indice.IncluirOcr(lei.Id, lei.Sha256, new Dictionary<int, string> { [2] = "Afastamento" }, [1, 2]));
        Assert.Equal([1, 3], Assert.Single(indice.PendentesOcr).PaginasSemTexto);
        var cobertura = indice.CoberturaOcr(lei);
        Assert.Equal(EstadoOcrPagina.Falha, cobertura[1]);
        Assert.Equal(EstadoOcrPagina.Reconhecida, cobertura[2]);
        Assert.Equal(EstadoOcrPagina.Pendente, cobertura[3]);
        indice.Atualizar(c.Acervo);
        Assert.False(indice.IncluirOcr(lei.Id, lei.Sha256, new Dictionary<int, string> { [3] = "" }, [1, 3]));
        Assert.Equal(EstadoOcrPagina.Vazia, indice.CoberturaOcr(lei)[3]);
        Assert.Equal([1], Assert.Single(indice.PendentesOcr).PaginasSemTexto);
        Assert.True(indice.IncluirOcr(lei.Id, lei.Sha256, new Dictionary<int, string> { [1] = "Ocupação" }));
        Assert.Empty(indice.PendentesOcr);
        Assert.Equal(1, Assert.Single(indice.Pesquisar("ocupação").Resultados).Pagina);
        Assert.Equal(2, Assert.Single(indice.Pesquisar("afastamento").Resultados).Pagina);
        Assert.Equal(["", "", ""], c.Acervo.TextoPorPagina(lei.Id));
    }

    [Fact]
    public void ocr_so_complementa_paginas_sem_texto_do_mesmo_anexo_e_nao_altera_o_indice_gravado()
    {
        var lei = Lei();
        c.Acervo.GravarIndice(lei.Id, new ResultadoExtracao(["Art. 1º Texto original", "", ""]));
        var indice = IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None);
        var textos = new Dictionary<int, string> { [0] = "inválido", [1] = "inválido", [2] = "Artigo 2º Perímetro", [3] = " ", [4] = "inválido" };
        Assert.Equal(lei.Id, Assert.Single(indice.PendentesOcr).Id);
        Assert.False(indice.IncluirOcr("outro", lei.Sha256, textos));
        Assert.False(indice.IncluirOcr(lei.Id, "anterior", textos));
        Assert.Empty(indice.Pesquisar("perímetro").Resultados);
        Assert.True(indice.IncluirOcr(lei.Id, lei.Sha256, textos));
        Assert.Empty(indice.PendentesOcr);
        Assert.False(indice.IncluirOcr(lei.Id, lei.Sha256, textos));
        indice.Atualizar(c.Acervo);
        Assert.Empty(indice.Pesquisar("inválido").Resultados);
        Assert.False(Assert.Single(indice.Pesquisar("original").Resultados).Ocr);
        var pg = Assert.Single(indice.Pesquisar("art. 2").Resultados);
        Assert.True(pg.Ocr);
        Assert.Equal(2, pg.Pagina);
        Assert.True(Assert.Single(indice.TrechosPorLei("perimetro")[lei.Id].Trechos).Ocr);
        Assert.Equal("", c.Acervo.TextoPorPagina(lei.Id)![1]);
        c.Acervo.GravarIndice(lei.Id, new ResultadoExtracao(["Original", "Camada de texto nova", ""]));
        indice.Atualizar(c.Acervo);
        Assert.Empty(indice.LeisComTexto("perimetro"));
        Assert.Equal(lei.Id, Assert.Single(indice.PendentesOcr).Id);
        Assert.False(Assert.Single(indice.Pesquisar("camada").Resultados).Ocr);
        Assert.False(indice.IncluirOcr(lei.Id, lei.Sha256, textos));
    }

    [Theory]
    [InlineData("Art. 6º", "artigo 6")]
    [InlineData("Art.6°", "ART 6º")]
    [InlineData("Art 6o", "Art. 6")]
    [InlineData("ARTIGO 6", "Art.6º")]
    [InlineData("Art. 1.277", "artigo 1277")]
    [InlineData("Art. 1277", "ART. 1.277")]
    [InlineData("Art. 1º-A", "Artigo 1-A")]
    [InlineData("Art. 1o-A", "Artigo 1º-A")]
    [InlineData("Art. 1.358-A", "Artigo 1358-A")]
    [InlineData("§ 1 o", "§1º")]
    [InlineData("§ 1º", "§ 1 o")]
    [InlineData("§1°", "§ 1")]
    [InlineData("equipa-\nmentos", "equipamentos")]
    [InlineData("corta-\nfogo", "corta-fogo")]
    [InlineData("não-edificável", "naoedificavel")]
    [InlineData("d’água", "d'agua")]
    [InlineData("ediﬁcação", "edificacao")]
    [InlineData("edifi\u200Bcações", "edificacoes")]
    [InlineData("25 m²", "25 m2")]
    [InlineData("cafe\u0301", "cafe")]
    public void grafias_do_acervo_sao_encontradas_com_realce_sobre_o_texto_original(string fonte, string termo)
    {
        var lei = Lei();
        var pagina = $"{new string('x', 220)} {fonte} limite.";
        c.Acervo.GravarIndice(lei.Id, new ResultadoExtracao([pagina]));
        var indice = IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None);
        var achado = Assert.Single(indice.Pesquisar(termo).Resultados);
        Assert.Contains(lei.Id, indice.LeisComTexto(termo));
        Assert.Equal(achado, Assert.Single(indice.TrechosPorLei(termo)[lei.Id].Trechos));
        var faixa = IndiceLegislacao.TermoNoTrecho(achado.Trecho, termo);
        Assert.NotNull(faixa);
        Assert.Equal(fonte.Replace('\n', ' '), achado.Trecho.Substring(faixa.Value.Inicio, faixa.Value.Tamanho));
        var (inicio, tamanho) = Assert.Single(TextoPesquisa.Ocorrencias(pagina, TextoPesquisa.ChaveBusca(termo)));
        Assert.Equal(fonte, pagina.Substring(inicio, tamanho));
    }

    [Fact]
    public void ordinal_lido_como_zero_so_ganha_alternativa_em_sequencia_ocr_sem_trocar_o_texto_exibido()
    {
        var lei = Lei();
        const string inicio = "Art. 10 - Um\nArt. 20 - Dois";
        c.Acervo.GravarIndice(lei.Id, new ResultadoExtracao(["", "", "", "Art. 10\nArt. 20\nArt. 30"]));
        var indice = IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None);
        indice.IncluirOcr(lei.Id, lei.Sha256, new Dictionary<int, string> { [1] = inicio, [2] = "Art. 30\nArt. 40" });
        var principal = Assert.Single(indice.Pesquisar("artigo 1º").Resultados);
        Assert.Equal(1, principal.Pagina);
        Assert.True(principal.Ocr);
        Assert.StartsWith("Art. 10", principal.Trecho);
        Assert.Equal((0, 7), IndiceLegislacao.TermoNoTrecho(principal, "artigo 1º"));
        Assert.Equal(2, indice.Pesquisar("Art. 10").Total);
        Assert.Contains(lei.Id, indice.LeisComTexto("art 3"));
        Assert.Equal(2, Assert.Single(indice.TrechosPorLei("art 4")[lei.Id].Trechos).Pagina);

        c.Acervo.GravarIndice(lei.Id, new ResultadoExtracao(["", "", "", ""]));
        indice.Atualizar(c.Acervo);
        indice.IncluirOcr(lei.Id, lei.Sha256, new Dictionary<int, string> { [1] = inicio, [3] = "Art. 40" });
        Assert.Empty(indice.Pesquisar("artigo 1º").Resultados);
        Assert.Equal(1, indice.Pesquisar("Art. 10").Total);
    }

    [Fact]
    public void artigo_nao_confunde_dezenas_ou_milhar_e_conta_grafias_diferentes()
    {
        var lei = Lei();
        c.Acervo.GravarIndice(lei.Id, new ResultadoExtracao(["Art. 1.200\nArt. 11\nArt. 10 O lote\nArtigo 10\nArt.\n1º e art. 1o."]));
        var indice = IndiceLegislacao.Carregar(c.Acervo, CancellationToken.None);
        Assert.Equal(2, Assert.Single(indice.Pesquisar("artigo 1").Resultados).OcorrenciasNaPagina);
        Assert.Equal(2, Assert.Single(indice.Pesquisar("art 10").Resultados).OcorrenciasNaPagina);
        Assert.Single(indice.Pesquisar("art. 10 o lote").Resultados);
    }

    [Fact]
    public void carregar_respeita_o_cancelamento()
    {
        Lei();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => IndiceLegislacao.Carregar(c.Acervo, cts.Token));
    }
}
