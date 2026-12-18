using Pmvni.Legislacao.Testes.Ficticios;
using Xunit;

namespace Pmvni.Legislacao.Testes;

public sealed class LeituraPadronizadaTestes
{
    [Theory]
    [InlineData("ANEXO I – QUADRO FICTÍCIO", "ANEXO I", "QUADRO FICTÍCIO")]
    [InlineData("ANEXO ÚNICO — Afastamentos", "ANEXO ÚNICO", "Afastamentos")]
    [InlineData("ANEXO 2: parâmetros", "ANEXO 2", "parâmetros")]
    public void Titulo_explicito_de_anexo_nao_faz_parte_do_artigo_nem_do_resumo(string cabecalho, string rotulo, string titulo)
    {
        var blocos = LeituraPadronizada.Estruturar(["Art. 3º Taxa máxima de 60%.", cabecalho + "\nZona ZR1 e suas medidas."]);
        var artigo = Assert.Single(blocos, b => b.Tipo == TipoBlocoLei.Artigo);
        Assert.Equal("Taxa máxima de 60%.", artigo.Texto);
        Assert.DoesNotContain("ANEXO", artigo.Resumo);
        Assert.False(artigo.Ocupa(2));
        var anexo = Assert.Single(blocos, b => b.Tipo == TipoBlocoLei.Titulo);
        Assert.Equal((rotulo, titulo, 2), (anexo.Rotulo, anexo.Texto, anexo.Pagina));
        Assert.Equal("Zona ZR1 e suas medidas.", Assert.Single(blocos, b => b.Tipo == TipoBlocoLei.Texto).Texto);
    }

    [Fact]
    public void Referencia_ao_anexo_em_frase_quebrada_nao_cria_titulo()
    {
        var bloco = Assert.Single(LeituraPadronizada.Estruturar(["Art. 1º Conforme o\nAnexo I da norma, para o setor urbano."]));
        Assert.Equal("Conforme o Anexo I da norma, para o setor urbano.", bloco.Texto);
    }

    [Fact]
    public void Estrutura_epigrafe_ementa_divisoes_artigos_paragrafos_e_incisos()
    {
        var paginas = new[]
        {
            "PREFEITURA MUNICIPAL\nLEI COMPLEMENTAR Nº 70, DE 20 DE DEZEMBRO DE 1990\nInstitui as normas gerais para as edificações\nnos perímetros urbanos.\nTÍTULO I\nPARTE GERAL\nCAPÍTULO I - DAS DISPOSIÇÕES PRELIMINARES\nArt. 1º Qualquer construção ou re-\nforma somente poderá ser executada\n1",
            "PREFEITURA MUNICIPAL\nmediante licença.\nParágrafo único. A licença é pessoal.\nArt. 2 São documentos:\nI - planta de situação;\nII – memorial;\na) assinado;\n2",
            "PREFEITURA MUNICIPAL\nArt. 10. Esta lei entra em vigor.\n§ 1º Revogam-se as disposições.\n3",
        };
        var b = LeituraPadronizada.Estruturar(paginas);
        Assert.Equal(TipoBlocoLei.Epigrafe, b[0].Tipo);
        Assert.Equal("LEI COMPLEMENTAR Nº 70, DE 20 DE DEZEMBRO DE 1990", b[0].Texto);
        Assert.Equal(TipoBlocoLei.Ementa, b[1].Tipo);
        Assert.StartsWith("Institui as normas gerais", b[1].Texto);
        Assert.Contains(b, x => x is { Tipo: TipoBlocoLei.Titulo, Rotulo: "TÍTULO I", Texto: "PARTE GERAL" });
        Assert.Contains(b, x => x is { Tipo: TipoBlocoLei.Capitulo, Rotulo: "CAPÍTULO I", Texto: "DAS DISPOSIÇÕES PRELIMINARES" });
        var art1 = b.Single(x => x.Rotulo == "Art. 1º");
        Assert.Equal("Qualquer construção ou reforma somente poderá ser executada mediante licença.", art1.Texto);
        Assert.Contains(b, x => x is { Tipo: TipoBlocoLei.Paragrafo, Rotulo: "Parágrafo único" });
        Assert.Contains(b, x => x is { Tipo: TipoBlocoLei.Artigo, Rotulo: "Art. 2º" });
        Assert.Equal(2, b.Count(x => x.Tipo == TipoBlocoLei.Inciso));
        Assert.Contains(b, x => x is { Tipo: TipoBlocoLei.Alinea, Rotulo: "a)" });
        Assert.Contains(b, x => x is { Tipo: TipoBlocoLei.Artigo, Rotulo: "Art. 10" });
        Assert.DoesNotContain(b, x => x.Texto.Contains("PREFEITURA MUNICIPAL", StringComparison.Ordinal));
    }

    [Fact]
    public void Texto_vazio_nao_gera_blocos() => Assert.Empty(LeituraPadronizada.Estruturar(["", "  "]));

    [Fact]
    public void Artigos_transcritos_em_lei_alteradora_entram_nos_topicos_sem_deslocar_o_resumo_do_artigo_proprio()
    {
        var blocos = LeituraPadronizada.Estruturar([
            "Art. 1º Altera-se a redação do Art. 2º.\n“ Art. 2º Nova regra.”\nArt. 2º Outra alteração:",
            "\"Art. 188 - Disposição transitória.\"\n“Art. 9º-A. Limites.”"]);
        Assert.Equal(["Art. 1º", "“Art. 2º", "Art. 2º", "\"Art. 188", "“Art. 9º-A"],
            blocos.Where(b => b.Tipo == TipoBlocoLei.Artigo).Select(b => b.Chave));
        Assert.Equal("Nova regra.”", blocos[1].Texto);
        Assert.Equal(2, blocos[3].Pagina);
        Assert.Equal("Disposição transitória.\"", blocos[3].Texto);
    }

    [Fact]
    public void Numeros_e_legendas_de_zoneamento_repetidos_no_corpo_sao_pesquisaveis()
    {
        var paginas = Enumerable.Range(1, 4).Select(n =>
            $"PREFEITURA\nArt. {n}º Quadro {n}\nSetor {n}\nZoneamento\nZRC2\n{n}\nDescrição {n}\nPágina {n} de 4").ToArray();
        var blocos = LeituraPadronizada.Estruturar(paginas);
        Assert.Equal(4, blocos.Count);
        for (var n = 1; n <= 4; n++)
            Assert.Equal($"Quadro {n} Setor {n} Zoneamento ZRC2 {n} Descrição {n}", blocos[n - 1].Texto);
    }

    [Fact]
    public void Titulos_de_tabelas_nao_somem_quando_tambem_aparecem_no_cabecalho()
    {
        var blocos = LeituraPadronizada.Estruturar([
            "PLANO DIRETOR\nArt. 1º Introdução\n1",
            "PLANO DIRETOR\nArt. 2º Meio\nQuadro anexo\nPLANO DIRETOR\nCondições\n2",
            "PLANO DIRETOR\nArt. 3º Fim\n3"]);
        Assert.Equal("Meio Quadro anexo PLANO DIRETOR Condições", blocos[1].Texto);
    }

    [Fact]
    public void Palavra_composta_em_duas_linhas_preserva_o_hifen_do_texto_e_a_pagina_da_continuacao()
    {
        var blocos = LeituraPadronizada.Estruturar([
            "Art. 1º Garantir o bem-", "estar na faixa não-\nedificável.\nArt. 2º Bem-estar e faixa não-edificável."]);
        Assert.Equal("Garantir o bem-estar na faixa não-edificável.", blocos[0].Texto);
        Assert.Equal(2, blocos[0].PaginaDoCaractere(blocos[0].Texto.IndexOf("estar", StringComparison.Ordinal)));
    }

    [Fact]
    public void Final_de_palavra_cortada_pelo_pdf_nao_vira_pronome()
    {
        var bloco = Assert.Single(LeituraPadronizada.Estruturar(["Art. 1º Durante a análi-\nse da proposta, aplicando-\nse a regra geral."]));
        Assert.Equal("Durante a análise da proposta, aplicando-se a regra geral.", bloco.Texto);
    }

    [Theory]
    [InlineData("Art. 11 obras permitidas.", "Art. 11", "obras permitidas.")]
    [InlineData("Art. 10-Os lotes.", "Art. 10", "Os lotes.")]
    [InlineData("ART. 1.234. O Município.", "Art. 1234", "O Município.")]
    [InlineData("ARTIGO 1º-B Os limites.", "Art. 1º-B", "Os limites.")]
    [InlineData("Art. 2o O imóvel.", "Art. 2º", "O imóvel.")]
    [InlineData("§ 10 O Município.", "§ 10", "O Município.")]
    [InlineData("§ 11 Os imóveis.", "§ 11", "Os imóveis.")]
    [InlineData("§ 1º-A Obras.", "§ 1º-A", "Obras.")]
    public void Separa_o_numero_do_dispositivo_sem_perder_o_inicio_do_texto(string linha, string rotulo, string corpo)
    {
        var blocos = LeituraPadronizada.Estruturar(["Art. 1º Primeiro.\n" + linha]);
        Assert.Equal(2, blocos.Count);
        Assert.Equal(rotulo, blocos[1].Rotulo);
        Assert.Equal(corpo, blocos[1].Texto);
    }

    [Fact]
    public void Bloco_que_continua_na_pagina_seguinte_guarda_a_ultima_pagina()
    {
        // 2026-11-28: o anexo da p. 3 continua o Art. 3º da p. 2; a busca vinda de um resultado da p. 3 precisa achá-lo nesse bloco.
        var blocos = LeituraPadronizada.Estruturar([
            "Art. 1º Primeiro artigo.", "Art. 2º Segundo artigo.\nArt. 3º Terceiro artigo.", "ANEXO I quadro de afastamentos"]);
        var art3 = Assert.Single(blocos, b => b.Rotulo == "Art. 3º");
        Assert.Equal(2, art3.Pagina);
        Assert.Equal(3, art3.UltimaPagina);
        Assert.True(art3.Ocupa(3));
        Assert.False(Assert.Single(blocos, b => b.Rotulo == "Art. 1º").Ocupa(2));
    }

    [Fact]
    public void Citacao_localiza_os_caracteres_do_artigo_que_atravessa_paginas()
    {
        string[] paginas = ["Art. 1º A   obra\nsegue", "nesta   folha\ne conti-", "nua aqui.", "4", "Texto final."];
        var artigo = Assert.Single(LeituraPadronizada.Estruturar(paginas));
        Assert.Equal("A obra segue nesta folha e continua aqui. Texto final.", artigo.Texto);
        Assert.Equal(1, artigo.PaginaDoCaractere(0));
        Assert.Equal(1, artigo.PaginaDoCaractere(11)); // último "e" de "segue"
        Assert.Equal(2, artigo.PaginaDoCaractere(13)); // primeiro "n" de "nesta"
        Assert.Equal(2, artigo.PaginaDoCaractere(31)); // "i" antes do hífen removido
        Assert.Equal(3, artigo.PaginaDoCaractere(32)); // "n" de "nua"
        Assert.Equal(5, artigo.PaginaDoCaractere(42)); // a página 4 só tem o número
        Assert.Equal(5, artigo.PaginaDoCaractere(artigo.Texto.Length - 1));
        // Recriar a leitura com figuras precisa localizar o mesmo bloco pela igualdade de valor.
        var comFiguras = LeituraPadronizada.Estruturar(paginas, [Figura(2, 1)]);
        Assert.Equal(artigo, comFiguras[0]);
    }

    [Fact]
    public void Rotulo_em_uma_pagina_e_corpo_na_seguinte_nao_deslocam_o_proximo_artigo()
    {
        var blocos = LeituraPadronizada.Estruturar(["Art. 1º", "Texto do artigo.\nArt. 2º Fim."]);
        Assert.Equal(1, blocos[0].Pagina);
        Assert.Equal(1, blocos[0].PaginaDoCaractere(-1));
        Assert.Equal(2, blocos[0].PaginaDoCaractere(0));
        Assert.Equal(2, blocos[1].PaginaDoCaractere(0));
    }

    // ---- Resumo automático (correções 2026-11-15) ----

    [Theory]
    [InlineData("Para os efeitos desta Lei ficam dispensados de apresentação de projeto e anotação de responsabilidade técnica (ART -CREA), ficando contudo sujeitas a concessão de licença",
        "Ficam dispensados de apresentação de projeto e anotação de responsabilidade técnica")]
    [InlineData("Qualquer construção ou reforma, de iniciativa pública ou privada, somente poderá ser executada apos exame, aprovação de projeto o concessão de licença de construção pela Prefeitura Municipal",
        "Qualquer construção ou reforma somente poderá ser executada apos exame, aprovação…")]
    [InlineData("São documentos:", "São documentos")]
    [InlineData("Esta Lei entra em vigor na data de sua publicação.", "Esta Lei entra em vigor na data de sua publicação")]
    [InlineData("(VETADO)", "Vetado")]
    [InlineData("Revogado pela Lei nº 85/1991.", "Revogado")]
    [InlineData("Nos termos do art. 5º, o alvará será emitido em até trinta dias; após o prazo, caberá recurso.", "O alvará será emitido em até trinta dias")]
    [InlineData("", "")]
    public void Resumo_automatico_sai_do_proprio_texto(string texto, string esperado) => Assert.Equal(esperado, LeituraPadronizada.Resumir(texto));

    [Fact]
    public void Resumo_tem_no_maximo_12_palavras_e_so_palavras_do_texto()
    {
        const string texto = "O proprietário do imóvel deverá manter a calçada limpa, conservada e livre de obstáculos que impeçam a passagem de pedestres e cadeiras de rodas";
        var r = LeituraPadronizada.Resumir(texto);
        var palavras = r.TrimEnd('…').Split(' ');
        Assert.True(palavras.Length <= LeituraPadronizada.MaximoPalavrasResumo);
        Assert.EndsWith("…", r);
        var doTexto = texto.Split(' ', ',').Select(p => p.ToLowerInvariant()).ToHashSet();
        Assert.All(palavras, p => Assert.Contains(p.TrimEnd(',').ToLowerInvariant(), doTexto));
    }

    [Fact]
    public void Artigos_trazem_chave_e_resumo_e_a_chave_repetida_ganha_numero()
    {
        var b = LeituraPadronizada.Estruturar(["Art. 1º Fica criado o Conselho Municipal de Obras.\nArt. 2º O conselho terá sete membros.\nArt. 1º Fica alterada a Lei anterior."]);
        var artigos = b.Where(x => x.Tipo == TipoBlocoLei.Artigo).ToList();
        Assert.Equal(["Art. 1º", "Art. 2º", "Art. 1º (2)"], artigos.Select(a => a.Chave));
        Assert.Equal("Fica criado o Conselho Municipal de Obras", artigos[0].Resumo);
        Assert.All(b.Where(x => x.Tipo != TipoBlocoLei.Artigo), x => Assert.Equal("", x.Resumo));
    }

    // ---- Figuras no ponto certo (correções 2026-11-15) ----

    static FiguraPdf Figura(int pagina, int linha, double y = 0.5, string origem = OrigemFigura.Imagem, double x = 0.1) =>
        new(pagina, linha, x, y, 0.3, 0.1, origem, "image/png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0], 200);

    [Fact]
    public void Figura_entre_dois_artigos_fica_entre_eles()
    {
        var paginas = new[] { "Art. 1º O quadro abaixo mostra o afastamento.\nArt. 2º O texto continua depois da figura." };
        var b = LeituraPadronizada.Estruturar(paginas, [Figura(1, 1)]);
        Assert.Equal([TipoBlocoLei.Artigo, TipoBlocoLei.Figura, TipoBlocoLei.Artigo], b.Select(x => x.Tipo));
        Assert.Equal("Figura da página 1", b[1].Rotulo);
        Assert.NotNull(b[1].Figura);
    }

    [Fact]
    public void Figura_no_meio_do_paragrafo_vem_logo_depois_dele_e_figura_final_no_fim_da_pagina()
    {
        var paginas = new[] { "Art. 1º Primeira linha do artigo\nque continua aqui.\nArt. 2º Outro.", "Art. 3º Último." };
        var b = LeituraPadronizada.Estruturar(paginas, [Figura(1, 1), Figura(1, 99, 0.9), Figura(2, 0)]);
        Assert.Equal([TipoBlocoLei.Artigo, TipoBlocoLei.Figura, TipoBlocoLei.Artigo, TipoBlocoLei.Figura, TipoBlocoLei.Figura, TipoBlocoLei.Artigo],
            b.Select(x => x.Tipo));
        Assert.Equal("Primeira linha do artigo que continua aqui.", b[0].Texto);
        Assert.Equal(2, b[4].Pagina);
    }

    [Fact]
    public void Pagina_sem_texto_mostra_a_figura_e_o_aviso_de_conteudo_grafico()
    {
        var b = LeituraPadronizada.Estruturar(["Art. 1º Texto.", "", "Art. 2º Fim."], [Figura(2, 0, origem: OrigemFigura.Pagina)]);
        Assert.Equal([TipoBlocoLei.Artigo, TipoBlocoLei.Figura, TipoBlocoLei.Artigo], b.Select(x => x.Tipo));
        Assert.Equal("Conteúdo gráfico da página 2", b[1].Rotulo);
        // Só figuras (PDF digitalizado sem texto): a leitura ainda tem o que mostrar.
        Assert.Single(LeituraPadronizada.Estruturar(["", " "], [Figura(1, 0, origem: OrigemFigura.Pagina)]));
    }

    [Fact]
    public void Figura_repetida_no_mesmo_lugar_em_quase_todas_as_paginas_e_cabecalho()
    {
        var paginas = new[] { "Art. 1º Um.", "Art. 2º Dois.", "Art. 3º Três.", "Art. 4º Quatro." };
        var brasao = Enumerable.Range(1, 4).Select(p => Figura(p, 0, 0.02)).ToList();
        var b = LeituraPadronizada.Estruturar(paginas, [.. brasao, Figura(3, 1, 0.5, x: 0.4)]);
        Assert.Single(b, x => x.Tipo == TipoBlocoLei.Figura);
        Assert.Equal(3, b.Single(x => x.Tipo == TipoBlocoLei.Figura).Pagina);
    }

    [Fact]
    public void Mantem_paginas_digitalizadas_e_figuras_distintas_na_mesma_posicao()
    {
        var figuras = Enumerable.Range(1, 3).SelectMany(p => new[]
        {
            Figura(p, 0, y: 0, x: 0) with { W = 1, H = 1 },
            Figura(p, 1, y: 0.02) with { Dados = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, (byte)p] },
            Figura(p, 2, y: 0.88),
        }).ToArray();
        var blocos = LeituraPadronizada.Estruturar(["", "", ""], figuras);
        Assert.Equal(figuras.Where(f => f.Linha != 2), blocos.Select(b => b.Figura));
    }
}

/// <summary>Figuras e resumos editados guardados no acervo (correções 2026-11-15): ao lado dos dados da lei, nunca no PDF.</summary>
public sealed class LeituraPadronizadaAcervoTestes : IDisposable
{
    readonly Cenario c = new("leitura-padronizada");

    public void Dispose() => c.Dispose();

    static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 9, 9];

    [Fact]
    public void Figuras_sao_guardadas_relidas_e_saem_com_a_lei_sem_tocar_no_pdf()
    {
        var lei = c.Anexar(Cenario.Lei);
        var pdf = Path.Combine(c.Dados, lei.Sha256 + ".pdf");
        var antes = Cenario.Marca.De(pdf);
        Assert.Null(c.Acervo.Figuras(lei.Id)); // ainda não lidas: quem abre pede ao extrator

        c.Acervo.GravarFiguras(lei.Id,
        [
            new FiguraPdf(1, 2, 0.1, 0.2, 0.5, 0.25, OrigemFigura.Imagem, "image/png", Png, 300),
            new FiguraPdf(3, 0, 0, 0, 1, 1, OrigemFigura.Pagina, "image/jpeg", Jpeg, 595),
            new FiguraPdf(3, 0, 0, 0, 1, 1, OrigemFigura.Falhou, "", [], 595),
        ]);
        var lidas = c.Novo().Figuras(lei.Id)!;
        Assert.Equal(3, lidas.Count);
        Assert.Equal((1, 2, 0.5, OrigemFigura.Imagem), (lidas[0].Pagina, lidas[0].Linha, lidas[0].W, lidas[0].Origem));
        Assert.Equal(Png, lidas[0].Dados);
        Assert.Equal(Jpeg, lidas[1].Dados);
        Assert.Empty(lidas[2].Dados);
        Assert.Contains(lei.Sha256.ToUpperInvariant() + ".FIGURAS.JSON.GZ", c.ArquivosDaPasta());
        Assert.Equal(antes, Cenario.Marca.De(pdf));

        c.Acervo.Excluir(lei.Id);
        Assert.DoesNotContain(c.ArquivosDaPasta(), f => f.Contains(".figuras.", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Figura_com_bytes_que_nao_conferem_com_o_tipo_invalida_o_arquivo()
    {
        var lei = c.Anexar(Cenario.Lei);
        c.Acervo.GravarFiguras(lei.Id, [new FiguraPdf(1, 0, 0, 0, 1, 1, OrigemFigura.Imagem, "image/png", Jpeg, 10)]);
        Assert.Null(c.Acervo.Figuras(lei.Id));
    }

    [Fact]
    public void Resumo_editado_e_guardado_vale_na_nova_versao_e_volta_ao_automatico()
    {
        var lei = c.Anexar(Cenario.Lei);
        Assert.Empty(c.Acervo.Resumos(lei.Id));
        c.Acervo.DefinirResumo(lei.Id, "Art. 1º", "  exigência de licença   e responsável técnico ");
        c.Acervo.DefinirResumo(lei.Id, "Art. 2º", "afastamento frontal");
        Assert.Equal("exigência de licença e responsável técnico", c.Novo().Resumos(lei.Id)["Art. 1º"]);

        var entrada = c.Acervo.Preparar(c.Original(Cenario.Lei2), lei.Id);
        c.Acervo.ConfirmarSubstituicao(lei.Id, entrada, c.Extrair(entrada.Caminho));
        Assert.Equal(2, c.Acervo.Resumos(lei.Id).Count); // a nova versão da mesma lei guarda os resumos

        c.Acervo.DefinirResumo(lei.Id, "Art. 2º", "");
        Assert.Equal(["Art. 1º"], c.Acervo.Resumos(lei.Id).Keys);
        c.Acervo.DefinirResumo(lei.Id, "Art. 1º", null);
        Assert.Empty(c.Acervo.Resumos(lei.Id));
        Assert.DoesNotContain(c.ArquivosDaPasta(), f => f.EndsWith(".resumos.json", StringComparison.Ordinal));

        c.Acervo.DefinirResumo(lei.Id, "Art. 3º", new string('x', 500));
        Assert.Equal(AcervoLegislacao.MaximoResumo, c.Acervo.Resumos(lei.Id)["Art. 3º"].Length);
        c.Acervo.Excluir(lei.Id);
        Assert.DoesNotContain(c.ArquivosDaPasta(), f => f.EndsWith(".resumos.json", StringComparison.Ordinal));
    }
}
