using System.Text.RegularExpressions;
using Pmvni.Imoveis;
using Xunit;

namespace Pmvni.Imoveis.Testes;

/// <summary>2026-12-07 (usuário, processo real): o relatório cadastral saía com vários trechos do SQLink, dados do QGIS por cima dos do
/// BCI e o mesmo dado repetido em várias seções. Aqui: o BCI prevalece em todo o relatório, o relatório só sai com o BCI completo, cada
/// dado aparece uma vez, a projeção das edificações é uma só conta e o SQLink mostra só o trecho da frente.</summary>
public class RelatorioConsolidadoTestes : IDisposable
{
    readonly string pasta = BaseFicticia.Criar();

    public void Dispose()
    {
        try { Directory.Delete(pasta, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    static string SemGlifos(string html) => Regex.Replace(html,
        """<span class="rotulo-ilustrado"><svg[^>]*><path[^>]*></svg><span>([^<]*)</span></span>""", "$1");

    static int Rotulos(string html, string rotulo) => Regex.Count(html, $"""<td class=['"]lfl['"]>{Regex.Escape(rotulo)}</td>""");

    /// <summary>Uma ficha do BCI completa (cabeçalho pelo rótulo da tela e as abas numeradas), com valores que divergem do cadastro QGIS.</summary>
    static Dictionary<string, Dictionary<string, string>> FichaCompleta() => new()
    {
        [DadosBci.AbaCadastro] = new()
        {
            ["GPI - TrbContribuinteCadastro.inscricaoMunicipal"] = BaseFicticia.Lote4,
            ["GPI - Rótulo - Nome"] = "PESSOA DO BCI",
            ["GPI - Rótulo - Logradouro"] = "Rua - DAS ACACIAS",
            ["GPI - TrbContribuinteCadastro.numero"] = "125",
            ["GPI - Rótulo - Bairro"] = "BAIRRO DO BCI",
            ["GPI - Rótulo - Situação"] = "Ativo",
        },
        ["9 - INFORMACOES GERAIS DO TERRENO"] = new() { ["9.25 - OCUPACAO"] = "CONSTRUIDO", ["9.27 - ULTILIZACAO DO IMOVEL"] = "COMERCIAL", ["9.29 - TOPOGRAFIA"] = "Plano" },
        ["10 - INFORMACOES GERAIS DA EDIFICACAO"] = new() { ["10.35 - CARACTERIZACAO"] = "CASA SOBRADO", ["10.42 - TIPO DE CONSTRUCAO"] = "ALVENARIA" },
        ["13 - DIMENSOES DA UNIDADE"] = new()
        {
            ["13.65 - AREA DO TERRENO"] = "1250,000000", ["13.66 - AREA DA UNIDADE"] = "160,000000",
            ["13.67 - AREA TOTAL DA EDIFICACAO"] = "346,000000", ["13.68 - TESTADA DO IMOVEL"] = "31,000000", ["13.72 - Nº DE PAVIMENTOS"] = "2,000000",
        },
    };

    [Fact]
    public void bci_prevalece_sobre_o_qgis_em_todo_o_relatorio()
    {
        var b = BaseQgis.Carregar(pasta);
        var r = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4));
        var c = DadosBci.Consolidar(r, FichaCompleta());
        Assert.Equal("(BCI) PESSOA DO BCI", c.Contribuinte);
        Assert.Equal("(BCI) Rua - DAS ACACIAS, 125", c.Endereco);
        Assert.Equal("(BCI) BAIRRO DO BCI", c.Bairro);
        Assert.Equal("(BCI) COMERCIAL", c.Utilizacao);
        Assert.Equal("(BCI) 1.250,00 m²", c.AreaTerreno);
        Assert.Equal("(BCI) 160,00 m²", c.AreaUnidade);
        Assert.Equal("(BCI) 346,00 m²", c.AreaConstruida);
        Assert.Equal("(BCI) 31,00 m", c.Testada);
        // sem BCI, o QGIS preenche
        var soQgis = DadosBci.Consolidar(r, null);
        Assert.Equal("(QGis) FULANO DE TAL EXEMPLO", soQgis.Contribuinte);
        Assert.Equal("(QGis) 150,00 m²", soQgis.AreaUnidade);
        Assert.Null(soQgis.AreaConstruida);

        var html = SemGlifos(RelatorioHtml.Gerar(b, b.Analisar(r), null, DateTimeOffset.Now, bci: FichaCompleta()));
        Assert.Contains("<div class=\"name\">PESSOA DO BCI</div>", html);                       // capa
        Assert.DoesNotContain("FULANO DE TAL EXEMPLO", html);                                   // o nome do QGIS não aparece em lugar nenhum
        Assert.Contains("BAIRRO DO BCI", html);
        Assert.DoesNotContain("CENTRO", html.Replace("CENTRO DO LOTE", ""));
        Assert.Contains("<i class=\"lchip fonte\">BCI</i><b>COMERCIAL</b>", html);             // caracterização da capa
        Assert.DoesNotContain(">Residencial<", html);
        Assert.Contains("<i class=\"lchip fonte\">BCI</i><b>1.250,00 m²</b>", html);
        Assert.Contains("<i class=\"lchip fonte\">BCI</i><b>31,00 m</b>", html);
        Assert.DoesNotContain(">Área na base<", html);
    }

    [Fact]
    public void documento_no_endereco_e_na_caracterizacao_nao_aparece_no_relatorio()
    {
        var b = BaseQgis.Carregar(pasta);
        var r = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4));
        var ficha = FichaCompleta();
        ficha[DadosBci.AbaCadastro]["GPI - Rótulo - Complemento"] = "BLOCO B CPF: 00000000001";
        ficha["10 - INFORMACOES GERAIS DA EDIFICACAO"]["10.35 - CARACTERIZACAO"] = "CASA RG: 000000002";
        var html = RelatorioHtml.Gerar(b, b.Analisar(r), null, DateTimeOffset.Now, bci: ficha);
        Assert.Contains("BLOCO B [documento omitido]", html);
        Assert.Contains("CASA [documento omitido]", html);
        Assert.DoesNotContain("00000000001", html);
        Assert.DoesNotContain("000000002", html);
    }

    [Fact]
    public void area_zerada_do_bci_nao_assume_o_valor_do_qgis_na_linha_ou_no_total()
    {
        var b = BaseQgis.Carregar(pasta);
        var r = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4));
        var ficha = FichaCompleta();
        var medidas = ficha["13 - DIMENSOES DA UNIDADE"];
        medidas["13.66 - AREA DA UNIDADE"] = "0,000000";
        medidas["13.67 - AREA TOTAL DA EDIFICACAO"] = "0,000000";
        var html = RelatorioHtml.Gerar(b, b.Analisar(r), null, DateTimeOffset.Now, bci: ficha);
        Assert.DoesNotContain(">150,00 m²<", html);
        Assert.Equal(2, Regex.Count(html, """<i class="lchip fonte">BCI</i><b>0,00 m²</b>"""));
        var quadro = QuadroEdificacoes.Montar(b, [(BaseFicticia.Lote4, 300)], BaseFicticia.Lote4, 0, 0)!;
        Assert.Equal("0,00 m²", quadro.TotalAreaUnidades);
        Assert.Equal("0,00 m²", quadro.TotalAreaConstruida);
    }

    [Fact]
    public void cada_dado_aparece_uma_vez()
    {
        var b = BaseQgis.Carregar(pasta);
        var r = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4));
        var html = SemGlifos(RelatorioHtml.Gerar(b, b.Analisar(r), null, DateTimeOffset.Now, bci: FichaCompleta(),
            complemento: new Dictionary<string, string> { ["Memorial"] = "Histórico do imóvel" }));
        foreach (var rotulo in new[] { "Proprietário", "Endereço", "Bairro", "Situação", "Utilização", "Ocupação", "Área do terreno", "Área calculada", "Testada", "Caracterização", "Tipo de construção", "Nº de pavimentos", "Topografia" })
            Assert.True(Rotulos(html, rotulo) == 1, rotulo + ": " + Rotulos(html, rotulo));
        Assert.Equal(0, Rotulos(html, "Contribuinte"));          // é o "Proprietário" da ficha
        Assert.Equal(0, Rotulos(html, "Área unidade"));
        Assert.Equal(0, Rotulos(html, "Área da unidade"));      // unidade e construída só no quadro das edificações
        Assert.Equal(1, Regex.Count(html, ">ÁREA DA UNIDADE<"));
        Assert.Equal(1, Regex.Count(html, ">ÁREA CONSTRUÍDA<"));
        Assert.Equal(0, Rotulos(html, "Área total da edificação"));
        Assert.Equal(1, Regex.Count(html, ">PROJEÇÃO NO LOTE<"));
        Assert.Equal(2, Regex.Count(html, "346,00 m²"));         // a área construída: a linha da inscrição e o total do quadro, nada mais
        Assert.Equal(2, Regex.Count(html, "160,00 m²"));         // a área da unidade: idem
        // o cadastro QGIS completo não repete o que a ficha já consolidou
        var qgis = html[html.IndexOf("CADASTRO IMOBILIÁRIO - QGIS", StringComparison.Ordinal)..];
        Assert.DoesNotContain(">Nome do contribuinte<", qgis);
        Assert.DoesNotContain(">Logradouro<", qgis);
    }

    [Fact]
    public void bci_incompleto_e_detectado()
    {
        Assert.NotNull(DadosBci.MotivoIncompleto(null));
        Assert.NotNull(DadosBci.MotivoIncompleto(new Dictionary<string, Dictionary<string, string>>()));
        var ficha = FichaCompleta();
        Assert.Null(DadosBci.MotivoIncompleto(ficha));
        ficha["11 - SERVICOS URBANOS NO LOGRADOURO"] = new() { ["Consulta"] = "Aba sem campos legíveis" };
        var motivo = DadosBci.MotivoIncompleto(ficha);
        Assert.NotNull(motivo);
        Assert.Contains("11 - SERVICOS URBANOS NO LOGRADOURO", motivo);
        var soCabecalho = new Dictionary<string, Dictionary<string, string>> { [DadosBci.AbaCadastro] = FichaCompleta()[DadosBci.AbaCadastro] };
        Assert.NotNull(DadosBci.MotivoIncompleto(soCabecalho));
        var e = new BciIncompletoException("Boletim não lido.");
        Assert.Equal("Boletim não lido.", e.Message);
    }

    [Fact]
    public void projecao_e_uma_so_conta_e_blocos_da_mesma_inscricao_somam_numa_linha()
    {
        BaseFicticia.IncluirBlocosDaMesmaInscricao(pasta);
        var b = BaseQgis.Carregar(pasta);
        var r = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4));
        var a = b.Analisar(r);
        Assert.Equal(2, a.Edificacoes.Count);
        Assert.Equal(350, a.Edificacoes.Sum(e => e.AreaNoLote), 2);          // 300 + 50 (recorte pelo lote), não 300 + 150
        var mapa = MapaLocalizacao.DaAnalise(b, a)!;
        Assert.Equal(2, mapa.Edificacoes);
        Assert.Equal(350, mapa.AreaEdificada, 2);                              // o mapa usa a mesma conta
        Assert.Equal(["Edificação no lote"], mapa.Legenda.Where(l => l.Tipo == "edif").Select(l => l.Texto));
        var lote5 = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote5);
        Assert.Equal(100, lote5.AreaEdificada, 2);                             // a parte do bloco que avança sobre o lote 5

        var html = SemGlifos(RelatorioHtml.Gerar(b, a, null, DateTimeOffset.Now, bci: FichaCompleta()));
        var inicio = html.IndexOf("<h2>EDIFICAÇÕES EXISTENTES</h2>", StringComparison.Ordinal);
        Assert.True(inicio > 0);
        var secao = html[inicio..html.IndexOf("CADASTRO IMOBILIÁRIO - BCI", inicio, StringComparison.Ordinal)];
        Assert.Equal(1, Regex.Count(secao, "<td>" + BaseFicticia.Lote4));               // uma linha por inscrição
        Assert.Contains("2 blocos", secao);
        Assert.Contains("350,00 m²", secao);
        Assert.Contains("346,00 m²", secao);                                   // área construída do BCI na mesma linha
        Assert.Contains("160,00 m²", secao);                                   // área da unidade do BCI
        Assert.DoesNotContain("150,00 m²", secao);                             // nem a área gravada do bloco nem a área da unidade do QGIS
        Assert.Contains("Área construída × projeção", secao);
        Assert.Contains("edificação na base: 350,00 m²", html);                // a capa usa a mesma conta
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void sqlink_mostra_so_o_trecho_da_frente_e_lista_os_demais(bool repetirId)
    {
        BaseFicticia.IncluirViaEmDoisTrechos(pasta, repetirId);
        var b = BaseQgis.Carregar(pasta);
        var r = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4));
        var a = b.Analisar(r);
        var frente = b.Mobilidade.FrenteNaTestada(b, a, "Rua das Acácias");
        Assert.True(frente.Registros.Count(x => x.Tabela == "Via") == 1, string.Join(" | ", frente.Registros.Select(x => x.Resumo)) + " // outros: " + string.Join(" | ", frente.OutrosTrechos.Select(x => x.Resumo)) + " // frentes: " + string.Join(",", a.Frentes.Select(f => f.Logradouro)) + " conclusivo " + a.Conclusivo);
        var via = Assert.Single(frente.Registros, x => x.Tabela == "Via");
        Assert.Equal("A", via.Id);                                             // o trecho com a maior extensão de testada
        var calcada = Assert.Single(frente.Registros, x => x.Tabela == "Calçada");
        Assert.Equal("C1", calcada.Id);
        Assert.Equal(["B", "C2"], frente.OutrosTrechos.Select(x => x.Id).Order());
        Assert.Equal(frente.Registros, b.Mobilidade.NaTestada(b, a, "Rua das Acácias"));

        var html = SemGlifos(RelatorioHtml.Gerar(b, a, null, DateTimeOffset.Now));
        Assert.Equal(1, Regex.Count(html, "Características da via"));
        Assert.Equal(1, Regex.Count(html, "Calçada e acessibilidade"));
        Assert.Contains("7,00 m", html);
        Assert.DoesNotContain("9,00 m", html);
        Assert.DoesNotContain("7,00 m / 9,00 m", html);
        Assert.Contains("Outros trechos da via", html);
        Assert.Contains("Via: B", html);
        Assert.DoesNotContain("Referência por logradouro", html);               // o caminho B não roda quando o A achou a frente
    }

    [Fact]
    public void referencia_por_logradouro_respeita_os_40_m()
    {
        BaseFicticia.IncluirViaEmDoisTrechos(pasta);
        var b = BaseQgis.Carregar(pasta);
        // o lote 6 fica a 2 km da rua: nenhum trecho a até 40 m, e a regra do ID único não pode trazer um trecho longe
        var r = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote6));
        var a = b.Analisar(r);
        Assert.NotNull(a.Lote);
        var referencia = b.Mobilidade.ReferenciaDoLogradouro(a.Lote, "Rua das Acácias");
        Assert.Empty(referencia.Proximos);
        Assert.Equal(["A", "B", "C1", "C2"], referencia.Outros.Select(x => x.Id).Order());
    }
}
