using System.IO.Compression;
using System.Xml.Linq;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

/// <summary>Os grupos do despacho com o editor completo em todas as janelas (2026-12-06): o texto fixo do modelo (o título da devolução,
/// "INFORMAÇÕES GERAIS"), os campos de uma linha (protocolo, requerente, assunto, destinatário, título do grupo, área) e o destinatário
/// fora do despacho chegam ao DOCX, que continua passando na validação; o rodapé sai em uma linha por parágrafo e o fecho não se separa.</summary>
public sealed class GruposEdicaoTestes
{
    static readonly XNamespace W = PreenchimentoDocxTestes.W;
    static readonly DateOnly Hoje = new(2099, 3, 10);
    static readonly EtapaDespacho Etapa = new("DESPACHO 03 - 2099-03-10", "DESPACHO 03 - 2099-03-10", 3, Hoje, true);

    [Fact]
    public void retirada_permite_substituir_toda_a_frase_sem_exigir_prazo()
    {
        var c = Cena(TipoDespacho.Entrega);
        ConteudoDespacho.AplicarEdicao(c.R, "formulario:Prazo", "");
        var p = ConteudoDespacho.Previa(c.Info, c.R, c.Tx).Single(p => p.TrechosOuTexto.Any(t => t.Chave == "formulario:Prazo"));
        var chave = ConteudoDespacho.ChaveTexto(p.Modelo);
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(c.R, chave, FormularioDespacho.UnirTrechos(p)));
        Assert.Empty(c.R.Faltando());
        const string nova = "O requerente recebeu uma cópia digital.";
        Assert.True(ConteudoDespacho.AplicarEdicao(c.R, chave, nova));
        Assert.Equal(nova, ConteudoDespacho.Previa(c.Info, c.R, c.Tx).Single(b => b.Grupo == p.Grupo).Texto);
        var texto = string.Join(" ", Paragrafos(Gerar(c).Docx).Select(Texto));
        Assert.Contains(nova, texto);
        Assert.DoesNotContain("após a retirada", texto);
    }

    public static TheoryData<TipoDespacho> Tipos => new(RegistroModelos.TiposEmitidos);

    [Theory]
    [MemberData(nameof(Formularios))]
    public void texto_ao_redor_dos_campos_chega_ao_documento(TipoDespacho tipo)
    {
        var c = Cena(tipo);
        var blocos = ConteudoDespacho.Previa(c.Info, c.R, c.Tx)
            .Where(p => p.Grupo?.StartsWith("bloco:", StringComparison.Ordinal) == true).ToList();
        Assert.NotEmpty(blocos);
        var n = 0;
        foreach (var t in blocos.SelectMany(p => p.TrechosOuTexto).Where(t => !string.IsNullOrWhiteSpace(t.Texto)))
        {
            Assert.NotNull(t.Chave);
            if (t.Chave.StartsWith("corpo:form", StringComparison.Ordinal))
                Assert.True(ConteudoDespacho.AplicarEdicao(c.R, t.Chave, $"Alterado-{++n}!"));
        }
        if (tipo == TipoDespacho.Entrega)
        {
            Assert.True(n >= 2);
            Assert.True(ConteudoDespacho.AplicarEdicao(c.R, "formulario:Prazo", "48 horas"));
        }
        var texto = string.Join("\n", Paragrafos(Gerar(c).Docx).Select(Texto));
        for (var i = 1; i <= n; i++) Assert.Equal(2, texto.Split($"Alterado-{i}!").Length);
        if (tipo == TipoDespacho.Entrega) Assert.Contains("48 horas", texto);
    }
    public static TheoryData<TipoDespacho> Formularios => new(RegistroModelos.TiposEmitidos.Where(FormularioDespacho.UsaFormulario));

    static List<XElement> Paragrafos(byte[] docx) => PreenchimentoDocxTestes.Paragrafos(PreenchimentoDocxTestes.Documento(docx));

    static string Texto(XElement p) => PreenchimentoDocxTestes.Texto(p);

    /// <summary>O rascunho de cada tipo, pronto para gerar (os de formulário com os campos preenchidos), o modelo e os textos fixos.</summary>
    static (RascunhoDespacho R, InfoModelo Info, TextosFixos Tx, byte[] Modelo) Cena(TipoDespacho tipo)
    {
        var kit = Ambiente.ExigirKit();
        if (!FormularioDespacho.UsaFormulario(tipo))
        {
            var info = ConteudoDespachoTestes.Info(tipo);
            var tx = TextosFixos.Ler(kit, tipo);
            var r = ConteudoDespacho.Montar(tipo, RelatorioFicticio.Curto("0001/2099").Projeto, info, Etapa);
            if (tipo == TipoDespacho.Aprovacao)
            {
                ConteudoDespacho.AplicarEdicao(r, ConteudoDespacho.ChaveIntervencao, "obra nova");
                ConteudoDespacho.AplicarEdicao(r, ConteudoDespacho.ChaveArea, "210,52");
            }
            return (r, info, tx, PreenchimentoDocx.ComProfissional(PreenchimentoDocxTestes.Modelo(tipo), null));
        }
        var modelo = FormularioDespacho.IncluirModelos(RegistroModelos.Ler(kit), kit).Modelos.Single(m => m.Tipo == tipo);
        var bytes = File.ReadAllBytes(modelo.Caminho);
        var infoF = PreenchimentoDocx.LerModelo(bytes, tipo);
        var txF = new TextosFixos(tipo, modelo.CaminhoRelativo, modelo.Sha256, []);
        var rF = ConteudoDespacho.MontarEmBranco(tipo, infoF, Hoje, "1000/2099", "Exemplo");
        foreach (var c in ConteudoDespacho.Previa(infoF, rF, txF).SelectMany(p => p.TrechosOuTexto).Where(t => t.Faltando != null))
            Assert.True(ConteudoDespacho.AplicarEdicao(rF, c.Chave!, c.Chave == "formulario:Texto" ? "Primeiro parágrafo.\nSegundo parágrafo." : "Valor fictício"));
        return (rF, infoF, txF, FormularioDespacho.ComFecho(bytes));
    }

    /// <summary>Gera o DOCX e confere contra o modelo (forma e conteúdo).</summary>
    static (DespachoFinal Final, byte[] Docx) Gerar((RascunhoDespacho R, InfoModelo Info, TextosFixos Tx, byte[] Modelo) c)
    {
        var d = c.R.Congelar(c.Tx);
        var docx = PreenchimentoDocx.Preencher(c.Modelo, d);
        Assert.Empty(ValidacaoDespacho.Comparar(c.Modelo, docx, d.TamanhosDoEditor));
        Assert.Empty(ValidacaoDespacho.Conteudo(c.Modelo, docx, d));
        return (d, docx);
    }

    /// <summary>O DOCX final de um tipo com o carimbo do profissional (o mesmo que o app faz com o dos Ajustes, sem mexer no estático).</summary>
    internal static byte[] ComCarimbo(TipoDespacho tipo, Pmvni.Composicao.Profissional p)
    {
        var c = Cena(tipo);
        var d = c.R.Congelar(c.Tx);
        if (FormularioDespacho.UsaFormulario(tipo))
            return PreenchimentoDocx.ComProfissional(PreenchimentoDocx.Preencher(c.Modelo, d), p);
        var modelo = PreenchimentoDocx.ComProfissional(PreenchimentoDocxTestes.Modelo(tipo), p);
        var docx = PreenchimentoDocx.Preencher(modelo, d);
        Assert.Empty(ValidacaoDespacho.Conteudo(modelo, docx, d));
        return docx;
    }

    internal static List<string> TextosDe(byte[] docx) => Paragrafos(docx).Select(p => Texto(p).Trim()).Where(t => t.Length > 0).ToList();

    [Fact]
    public void em_uma_linha_tem_o_texto_puro_normalizado()
    {
        var rico = new TextoRico([
            new ParagrafoRico([new("  PROCESSO "), new("Nº", Negrito: true)]),
            new ParagrafoRico([]),
            new ParagrafoRico([new("1234/2099  ", Italico: true)], AlinhamentoRico.Centro, ListaRica.Marcadores),
        ]);
        var linha = rico.EmUmaLinha();
        Assert.Single(linha.Paragrafos);
        Assert.Equal(TextoEditado.Normalizar(rico.TextoPlano), linha.TextoPlano);
        Assert.Equal(AlinhamentoRico.Padrao, linha.Paragrafos[0].Alinhamento);
        Assert.Equal(ListaRica.Nenhuma, linha.Paragrafos[0].Lista);
        Assert.Contains(linha.Paragrafos[0].Trechos, t => t.Negrito && t.Texto == "Nº");
        Assert.Contains(linha.Paragrafos[0].Trechos, t => t.Italico && t.Texto == "1234/2099");
    }

    /// <summary>"cadê a caixa de editar o título?": o parágrafo só de texto fixo (o título da devolução, o "INFORMAÇÕES GERAIS") tem o campo
    /// do texto, e o texto formatado vai ao DOCX no lugar do do modelo.</summary>
    [Theory]
    [MemberData(nameof(Tipos))]
    public void o_texto_fixo_de_um_grupo_se_edita_e_vai_ao_docx(TipoDespacho tipo)
    {
        var c = Cena(tipo);
        var previa = ConteudoDespacho.Previa(c.Info, c.R, c.Tx, true);
        var fixo = previa.First(p => p.Grupo is not null && p.TrechosOuTexto.Any(t => ConteudoDespacho.IndiceDoTexto(t.Chave!) is not null));
        var chave = fixo.TrechosOuTexto.Single().Chave!;
        var grupo = GruposDespacho.Descrever(previa, c.R, fixo.Grupo!)!;
        var campo = grupo.Campos.Single(x => x.Chave == chave);
        Assert.Equal(TipoCampoGrupo.Rico, campo.Tipo);
        Assert.Equal("Título", campo.Rotulo);

        var novo = new TextoRico([new ParagrafoRico([new("TÍTULO "), new("REVISADO", Italico: true, TamanhoPt: 14)], AlinhamentoRico.Centro)]);
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(c.R, chave, novo));
        Assert.True(c.R.CampoAlterado(chave));
        Assert.Equal(fixo.Texto.Trim(), GruposDespacho.Descrever(ConteudoDespacho.Previa(c.Info, c.R, c.Tx, true), c.R, fixo.Grupo!)!
            .Campos.Single(x => x.Chave == chave).Original);
        var (d, docx) = Gerar(c);
        Assert.Contains(14.0, d.TamanhosDoEditor);
        var p = Paragrafos(docx).Single(x => Texto(x) == "TÍTULO REVISADO");
        Assert.Equal("center", (string?)p.Element(W + "pPr")?.Element(W + "jc")?.Attribute(W + "val"));
        Assert.DoesNotContain(Paragrafos(docx), x => Texto(x).Trim() == fixo.Texto.Trim());

        // Restaurar volta ao texto do modelo.
        c.R.RestaurarCampo(chave);
        Assert.False(c.R.CampoAlterado(chave));
        Assert.Contains(Paragrafos(Gerar(c).Docx), x => Texto(x).Trim() == fixo.Texto.Trim());
    }

    /// <summary>O cabeçalho: protocolo, requerente e assunto no editor completo (todos os tipos), numa linha só no DOCX.</summary>
    [Theory]
    [MemberData(nameof(Tipos))]
    public void o_cabecalho_formatado_vai_ao_docx(TipoDespacho tipo)
    {
        var c = Cena(tipo);
        var grupo = GruposDespacho.Descrever(ConteudoDespacho.Previa(c.Info, c.R, c.Tx, true), c.R, GruposDespacho.Cabecalho)!;
        Assert.All(grupo.Campos, x => Assert.Equal(TipoCampoGrupo.Rico, x.Tipo));
        Assert.Contains(grupo.Campos, x => x.Chave == "cabecalho:protocolo");

        var protocolo = new TextoRico([new ParagrafoRico([new("1234"), new("/2099", Italico: true)]), new ParagrafoRico([new("extra")])]);
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(c.R, "cabecalho:protocolo", protocolo));
        Assert.Equal("1234/2099 extra", c.R.Protocolo);
        var (_, docx) = Gerar(c);
        var p = Paragrafos(docx).Single(x => Texto(x).Contains("1234/2099 extra", StringComparison.Ordinal));
        var italico = p.Elements(W + "r").Single(r => string.Concat(r.Elements(W + "t").Select(t => t.Value)) == "/2099");
        Assert.NotNull(italico.Element(W + "rPr")!.Element(W + "i"));
        if (!FormularioDespacho.UsaFormulario(tipo)) Assert.NotNull(italico.Element(W + "rPr")!.Element(W + "b"));   // o valor continua em negrito, como no modelo
    }

    /// <summary>Correção: destinatário e título do grupo formatados; o destinatário pode sair do despacho.</summary>
    [Fact]
    public void correcao_destinatario_e_titulo_do_grupo()
    {
        var c = Cena(TipoDespacho.Correcao);
        var previa = ConteudoDespacho.Previa(c.Info, c.R, c.Tx, true);
        var destino = previa.Single(p => p.Estilo == EstiloPrevia.Destinatario);
        Assert.Equal(GruposDespacho.Destinatario, destino.Grupo);
        var janela = GruposDespacho.Descrever(previa, c.R, GruposDespacho.Destinatario)!;
        Assert.Equal(TipoCampoGrupo.Rico, Assert.Single(janela.Campos).Tipo);

        var titulo = c.R.Pendencias[0].Grupo;
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(c.R, "grupo:" + titulo, new TextoRico([new ParagrafoRico([new("GRUPO NOVO", Sublinhado: true)])])));
        Assert.All(c.R.Pendencias, p => Assert.Equal("GRUPO NOVO", p.Grupo));
        Assert.NotNull(c.R.Rico("grupo:GRUPO NOVO", "GRUPO NOVO"));
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(c.R, "cabecalho:destinatario", new TextoRico([new ParagrafoRico([new("AO SETOR TÉCNICO:", Italico: true)])])));
        var (_, docx) = Gerar(c);
        var grupo = Paragrafos(docx).Single(x => Texto(x) == "GRUPO NOVO");
        Assert.NotNull(grupo.Descendants(W + "u").FirstOrDefault());
        var dest = Paragrafos(docx).Single(x => Texto(x) == "AO SETOR TÉCNICO:");
        Assert.NotNull(dest.Descendants(W + "i").FirstOrDefault());

        c.R.DefinirGrupoVisivel(GruposDespacho.Destinatario, false);
        Assert.Contains(ConteudoDespacho.Previa(c.Info, c.R, c.Tx, true), p => p.Grupo == GruposDespacho.Destinatario && p.Oculto);
        Assert.DoesNotContain(ConteudoDespacho.Previa(c.Info, c.R, c.Tx), p => p.Grupo == GruposDespacho.Destinatario);
        Assert.DoesNotContain(Paragrafos(Gerar(c).Docx), x => Texto(x) == "AO SETOR TÉCNICO:");
    }

    [Fact]
    public void aprovacao_respeita_trechos_ocultos_e_recupera_os_campos_sem_perder_a_edicao()
    {
        var c = Cena(TipoDespacho.Aprovacao);
        const string pedido = "paragrafo:considerando_pedido", area = "paragrafo:considerando_area";
        c.R.DefinirGrupoVisivel(pedido, false);
        c.R.DefinirGrupoVisivel(area, false);
        Assert.False(c.R.GrupoVisivel(pedido));
        Assert.False(c.R.GrupoVisivel(area));
        ConteudoDespacho.AplicarEdicao(c.R, ConteudoDespacho.ChaveIntervencao, "");
        ConteudoDespacho.AplicarEdicao(c.R, ConteudoDespacho.ChaveArea, "");
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(c.R, "corpo:considerando_pedido:0", TextoRico.DeTexto("Aprovo ")));
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(c.R, "corpo:considerando_pedido:2", TextoRico.DeTexto(" conforme projeto.")));
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(c.R, "corpo:considerando_area:0",
            new TextoRico([new ParagrafoRico([new("Área total: ", Negrito: true)])])));
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(c.R, "corpo:considerando_area:2", TextoRico.DeTexto(".")));

        var antigo = c.R.Salvar().ParaJson();
        antigo["ocultos"] = new System.Text.Json.Nodes.JsonArray(pedido, area, "paragrafo:encaminho");
        c.R.RecuperarEdicoes(RascunhoDespacho.Estado.DeJson(antigo));
        var semGrupos = ConteudoDespacho.Previa(c.Info, c.R, c.Tx);
        Assert.DoesNotContain(semGrupos, p => p.Grupo is pedido or area);
        Assert.Empty(c.R.Faltando());
        c.R.DefinirGrupoVisivel(pedido, true);
        c.R.DefinirGrupoVisivel(area, true);
        c.R.IncluirVariavel(area, false);
        c.R.IncluirVariavel(pedido, false);
        c.R.RecuperarEdicoes(RascunhoDespacho.Estado.DeJson(c.R.Salvar().ParaJson()));
        Assert.Empty(c.R.Faltando());
        var semCampos = ConteudoDespacho.Previa(c.Info, c.R, c.Tx);
        Assert.Contains(semCampos, p => p.Grupo == area);
        Assert.DoesNotContain(semCampos, p => p.Faltando != null);
        c.R.IncluirVariavel(area, true);
        c.R.IncluirVariavel(pedido, true);
        var folha = ConteudoDespacho.Previa(c.Info, c.R, c.Tx);
        Assert.DoesNotContain(folha, p => p.Grupo == "paragrafo:encaminho");
        Assert.Equal(c.R.Faltando(), folha.Select(p => p.Faltando).OfType<string>());
        Assert.Equal(2, c.R.Faltando().Count);
        Assert.Throws<DespachoIncompletoException>(() => c.R.Congelar(c.Tx));
        ConteudoDespacho.AplicarEdicao(c.R, ConteudoDespacho.ChaveIntervencao, "reforma");
        ConteudoDespacho.AplicarEdicao(c.R, ConteudoDespacho.ChaveArea, "1210,52 m²");
        var (d, docx) = Gerar(c);
        Assert.Contains("Aprovo reforma conforme projeto.", d.Corpo);
        Assert.Contains("Área total: 1210,52 m².", d.Corpo);
        var p = Paragrafos(docx).Single(x => Texto(x) == "Área total: 1210,52 m².");
        Assert.NotEmpty(p.Descendants(W + "b"));
    }

    [Fact]
    public void aprovacao_area_formatada_vai_ao_docx()
    {
        var c = Cena(TipoDespacho.Aprovacao);
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(c.R, ConteudoDespacho.ChaveArea, new TextoRico([new ParagrafoRico([new("210,52", Negrito: true)])])));
        var trecho = ConteudoDespacho.Previa(c.Info, c.R, c.Tx).SelectMany(p => p.TrechosOuTexto).Single(t => t.Chave == ConteudoDespacho.ChaveArea);
        Assert.NotNull(trecho.Rico);
        var (_, docx) = Gerar(c);
        var run = Paragrafos(docx).SelectMany(p => p.Elements(W + "r")).First(r => string.Concat(r.Elements(W + "t").Select(t => t.Value)) == "210,52");
        Assert.NotNull(run.Element(W + "rPr")!.Element(W + "b"));
    }

    /// <summary>A exigência escrita à mão não tem original a restaurar: nunca sai como "Alterado".</summary>
    [Fact]
    public void exigencia_escrita_a_mao_nao_sai_como_alterada()
    {
        var c = Cena(TipoDespacho.Correcao);
        var id = c.R.AdicionarExigencia("Apresentar a planta.", "LC 70/1990");
        c.R.DefinirRico("exigencia:" + id + ":texto", new TextoRico([new ParagrafoRico([new("Apresentar a planta.", Negrito: true)])]));
        var g = GruposDespacho.Descrever(ConteudoDespacho.Previa(c.Info, c.R, c.Tx, true), c.R, GruposDespacho.Exigencia(id))!;
        Assert.All(g.Campos, x => Assert.False(x.Alterado));
    }

    /// <summary>O texto trocado entra no Desfazer (a foto do rascunho).</summary>
    [Fact]
    public void o_texto_trocado_entra_no_desfazer()
    {
        var c = Cena(TipoDespacho.Devolucao);
        var chave = ConteudoDespacho.Previa(c.Info, c.R, c.Tx).SelectMany(p => p.TrechosOuTexto).First(t => ConteudoDespacho.IndiceDoTexto(t.Chave ?? "") is not null).Chave!;
        var antes = c.R.Salvar();
        Assert.True(ConteudoDespacho.AplicarEdicao(c.R, chave, "OUTRO TÍTULO"));
        Assert.False(c.R.Salvar().Igual(antes));
        c.R.Restaurar(antes);
        Assert.Null(c.R.TextoDoModelo(ConteudoDespacho.IndiceDoTexto(chave)!.Value));
    }

    /// <summary>"rodapé quebrado" (2026-12-06): em todos os tipos, cada parágrafo do rodapé do DOCX gerado cabe numa linha (medida com as
    /// larguras da Verdana), entre os recuos negativos que vão até a linha vermelha.</summary>
    [Theory]
    [MemberData(nameof(Tipos))]
    public void o_rodape_do_docx_gerado_cabe_em_uma_linha_por_paragrafo(TipoDespacho tipo)
    {
        var (_, docx) = Gerar(Cena(tipo));
        var l = LayoutDespacho.Ler(docx);
        Assert.NotEmpty(l.Rodape);
        foreach (var p in l.Rodape.Where(p => p.Trechos.Any(t => t.Texto.Trim().Length > 0)))
        {
            var disponivel = l.LarguraUtilPt - p.RecuoEsquerdoPt - p.RecuoDireitoPt;
            Assert.True(p.RecuoEsquerdoPt < 0 && p.RecuoDireitoPt < 0, "o rodapé de " + tipo + " não usa a largura até a linha vermelha");
            Assert.True(RodapeUmaLinha.LarguraPt(p.Trechos.Select(t => (t.Texto, t.Negrito, t.TamanhoPt))) <= disponivel,
                $"{tipo}: \"{string.Concat(p.Trechos.Select(t => t.Texto))}\" não cabe em {disponivel:0.0} pt");
        }
        // O que o Word lê: o recuo está no próprio rodapé do DOCX.
        using var zip = new ZipArchive(new MemoryStream(docx));
        var rodapes = zip.Entries.Where(e => e.FullName.StartsWith("word/footer", StringComparison.Ordinal)).ToList();
        Assert.Contains(rodapes, e =>
        {
            using var s = e.Open();
            return XDocument.Load(s).Descendants(W + "ind").Any(i => ((string?)i.Attribute(W + "left"))?.StartsWith('-') == true);
        });
    }

    /// <summary>"assinatura com linha sozinha": nos tipos de formulário, depois da data até o penúltimo parágrafo, "manter com o próximo".</summary>
    [Theory]
    [MemberData(nameof(Formularios))]
    public void a_data_do_formulario_segue_o_texto_e_a_assinatura_fica_inteira(TipoDespacho tipo)
    {
        var (_, docx) = Gerar(Cena(tipo));
        var ps = Paragrafos(docx);
        var data = ps.FindIndex(p => Texto(p).StartsWith("Venda Nova do Imigrante/ES,", StringComparison.Ordinal));
        Assert.True(data >= 0);
        var ultimoComTexto = ps.FindLastIndex(p => Texto(p).Trim().Length > 0);
        Assert.Null(ps[data].Element(W + "pPr")?.Element(W + "keepNext"));
        Assert.Null(ps[data].Element(W + "pPr")?.Element(W + "pageBreakBefore"));
        Assert.Equal("360", (string?)ps[data].Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "before"));
        Assert.False(string.IsNullOrWhiteSpace(Texto(ps[data - 1])));
        for (var i = data + 1; i < ultimoComTexto; i++)
            Assert.True(ps[i].Element(W + "pPr")?.Element(W + "keepNext") is not null, $"{tipo}: o parágrafo {i} (\"{Texto(ps[i])}\") pode separar-se do próximo");
    }
}
