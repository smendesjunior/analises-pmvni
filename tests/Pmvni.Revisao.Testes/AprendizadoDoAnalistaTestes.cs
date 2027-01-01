using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>2026-12-21, ciclo de aprendizado do analista: o veredito de cada relatório (o que o analista fez com os itens da IA), o armazém
/// (um por relatório; reemitir substitui), as lições do contrato com o kit, o arquivo de revisão e o gabarito da reanálise. Dados fictícios.</summary>
public sealed class AprendizadoDoAnalistaTestes
{
    static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();
    static readonly DateTimeOffset Agora = new(2099, 3, 10, 15, 0, 0, TimeSpan.Zero);

    static readonly string?[] Ids = ["OF-TITULARIDADE", "OF-AFAST-G07", "GT-FAIXA-DOMINIO", "G07-1", null, "OF-GABARITO"];

    /// <summary>O relatório curto do corpus com seis itens: ids de ocorrência e de gatilho, um repetido entre grupos (<c>-G07</c>), um
    /// posicional do kit (<c>G07-1</c>) e um sem id.</summary>
    static ConteudoPacote Relatorio(string processo = "0001/2099", string?[]? ids = null)
    {
        var d = JsonFiel.Ler(RelatorioFicticio.CurtoJson(processo));
        var itens = d["itens"]!.AsArray();
        JsonObject Copia(int de, string titulo, string situacao)
        {
            var o = (JsonObject)itens[de]!.DeepClone();
            o["titulo"] = titulo;
            o["situacao"] = situacao;
            return o;
        }
        itens.Add(Copia(2, "Item de teste 004: vaga de garagem", "NAO_ATENDE"));
        itens.Add(Copia(1, "Item de teste 005: memorial descritivo", "NAO_COMPROVADO"));
        itens.Add(Copia(2, "Item de teste 006: altura da edificação", "NAO_ATENDE"));
        ids ??= Ids;
        for (var i = 0; i < itens.Count; i++)
            if (ids[i] is { } id) itens[i]!["id"] = id;
        return Importador.Importar(JsonFiel.Escrever(d), Ambiente.Corpus("curto.json"), Modelo, Ambiente.Contexto());
    }

    static SessaoRevisao Sessao(ConteudoPacote c) => new(c.Projeto, c.Historico, Ambiente.Contexto());

    static string Id(SessaoRevisao s, int n) => s.Projeto.Itens.OrderBy(i => i.Ordem).ElementAt(n - 1).Id;

    static string NovoId()
    {
        using var rng = RandomNumberGenerator.Create();
        return IdItem.Novo(DateTimeOffset.UtcNow, rng);
    }

    static VereditoDoRelatorio Veredito(ConteudoPacote c, SessaoRevisao s, ContextoDaAnalise? contexto = null, ExigenciasDoDespacho? despacho = null,
        DateTimeOffset? em = null) =>
        VereditoDoAnalista.Calcular(s.Projeto, s.HistoricoCompleto, VereditoDoAnalista.ChaveDoRelatorio(c.Recebido),
            VereditoDoAnalista.ChaveDoProcesso(c.Recebido), em ?? Agora, contexto, despacho, "9.9.9", DadosSensiveis.TermosDoProcesso(c.Recebido));

    static ContextoDaAnalise Contexto => new(
        new Dictionary<string, (int?, int?)>(StringComparer.Ordinal)
        {
            ["OF-TITULARIDADE"] = (1, 1), ["OF-AFAST-G07"] = (7, 10), ["GT-FAIXA-DOMINIO"] = (7, 10), ["G07-1"] = (7, 11), ["OF-GABARITO"] = (8, 12),
        }, "claude", "analise-claude", "8.1.0", "2099-03-01T12:00:00Z");

    // ---------- veredito ----------

    [Theory]
    [InlineData("OF-AFAST", "OF-AFAST", null)]
    [InlineData("OF-AFAST-G07", "OF-AFAST", 7)]
    [InlineData("OF-AFAST-G07-2", "OF-AFAST", 7)]
    [InlineData("GT-FAIXA-DOMINIO", "GT-FAIXA-DOMINIO", null)]
    [InlineData("G07-1", null, 7)]
    [InlineData("ia-01", null, null)]            // id livre: não é do catálogo do kit
    [InlineData("LIVRE-ALGO-G03", null, 3)]
    [InlineData("of-afast", null, null)]
    [InlineData("OF-", null, null)]
    [InlineData("  ", null, null)]
    [InlineData(null, null, null)]
    public void so_o_id_do_catalogo_identifica_o_item_e_ele_perde_o_sufixo_de_grupo(string? id, string? normalizado, int? grupo)
    {
        Assert.Equal(normalizado, VereditoDoAnalista.IdNormalizado(id));
        Assert.Equal(grupo, VereditoDoAnalista.GrupoDoId(id));
    }

    [Fact]
    public void veredito_separa_mantido_editado_e_removido_e_diz_quem_escreveu_a_providencia()
    {
        var c = Relatorio();
        var s = Sessao(c);
        string id2 = Id(s, 2), id3 = Id(s, 3), id4 = Id(s, 4), id5 = Id(s, 5);
        s.Aplicar(new DefinirCampo(id2, "providencia", "Apresentar a cota do afastamento lateral."));
        s.Aplicar(new DefinirSituacao(id2, "NAO_ATENDE"));
        s.Aplicar(new Excluir(id3));
        s.Aplicar(new Lote(id4, [new DefinirCampo(id4, "providencia", "Demarcar a vaga com as medidas mínimas.")], VereditoDoAnalista.LoteAjustadoPelaIa));
        s.Aplicar(new Lote(id5, [new DefinirCampo(id5, "verificacao", "Conferido de novo pela auditoria.")], ResultadoDaIa.DescricaoDoLote));

        var v = Veredito(c, s);

        Assert.Equal(64, v.Relatorio.Length);
        Assert.Equal(VereditoDoRelatorio.DoRelatorio, v.Origem);
        Assert.Null(v.Despacho);
        Assert.Equal("9.9.9", v.Editor);
        Assert.Equal(6, v.Itens.Count);
        Assert.Empty(v.Acrescentados);
        Assert.True(v.TemEdicao);

        var i1 = v.Itens[0];
        Assert.Equal(("OF-TITULARIDADE", "OF-TITULARIDADE", ItemDoVeredito.Mantido, ItemDoVeredito.Original), (i1.Id, i1.IdOriginal, i1.Destino, i1.Providencia));
        Assert.Equal(("ATENDE", "ATENDE"), (i1.SituacaoOriginal, i1.SituacaoFinal));
        Assert.Empty(i1.CamposAlterados);
        Assert.Null(i1.Grupo);
        Assert.StartsWith("Item de teste 001", i1.Titulo, StringComparison.Ordinal);

        var i2 = v.Itens[1];
        Assert.Equal(("OF-AFAST", "OF-AFAST-G07", ItemDoVeredito.Editado, ItemDoVeredito.AMao), (i2.Id, i2.IdOriginal, i2.Destino, i2.Providencia));
        Assert.Equal(7, i2.Grupo);   // sem execução local, o grupo vem do sufixo do id
        Assert.Null(i2.Secao);
        Assert.Equal(["providencia"], i2.CamposAlterados);
        Assert.True(i2.Reclassificado);
        Assert.Equal(("NAO_COMPROVADO", "NAO_ATENDE"), (i2.SituacaoOriginal, i2.SituacaoFinal));
        Assert.Equal("Apresentar a cota do afastamento lateral.", i2.TextoDaProvidencia);

        var i3 = v.Itens[2];
        Assert.Equal(("GT-FAIXA-DOMINIO", ItemDoVeredito.Removido), (i3.Id, i3.Destino));
        Assert.Null(i3.TextoDaProvidencia);

        var i4 = v.Itens[3];
        Assert.Null(i4.Id);                    // id posicional do kit: não soma entre relatórios
        Assert.Equal("G07-1", i4.IdOriginal);
        Assert.Equal(7, i4.Grupo);
        Assert.Equal((ItemDoVeredito.Editado, ItemDoVeredito.ComIa), (i4.Destino, i4.Providencia));
        Assert.False(i4.Reclassificado);
        Assert.Null(i4.TextoDaProvidencia);    // escrita com IA não é redação do analista

        var i5 = v.Itens[4];
        Assert.Null(i5.Id);
        Assert.Null(i5.IdOriginal);
        Assert.Equal(ItemDoVeredito.Mantido, i5.Destino);   // a reauditoria não é edição do analista
        Assert.Empty(i5.CamposAlterados);

        Assert.Equal(ItemDoVeredito.Mantido, v.Itens[5].Destino);
    }

    [Fact]
    public void relatorio_sem_edicao_nao_tem_o_que_aprender_e_o_desfeito_nao_conta()
    {
        var c = Relatorio();
        var s = Sessao(c);
        Assert.False(Veredito(c, s).TemEdicao);
        Assert.All(Veredito(c, s).Itens, i => Assert.Equal(ItemDoVeredito.Mantido, i.Destino));

        s.Aplicar(new DefinirCampo(Id(s, 2), "providencia", "Texto que será desfeito."));
        Assert.True(Veredito(c, s).TemEdicao);
        s.Desfazer();
        Assert.False(Veredito(c, s).TemEdicao);

        // Texto regravado igual ao original (e o campo restaurado) não é edição.
        var original = DadosEfetivos.TextoEfetivo(s.Projeto, s.Projeto.Item(Id(s, 2))!, "providencia")!;
        s.Aplicar(new DefinirCampo(Id(s, 2), "providencia", "Outro texto."));
        s.Aplicar(new DefinirCampo(Id(s, 2), "providencia", original));
        Assert.Equal(ItemDoVeredito.Mantido, Veredito(c, s).Itens[1].Destino);
    }

    [Fact]
    public void vale_quem_escreveu_por_ultimo_a_mao_ou_com_a_ia()
    {
        var c = Relatorio();
        var s = Sessao(c);
        string id2 = Id(s, 2), id6 = Id(s, 6);
        // À mão e depois com a IA: a providência final é da IA.
        s.Aplicar(new DefinirCampo(id2, "providencia", "Escrita à mão."));
        s.Aplicar(new Lote(id2, [new DefinirCampo(id2, "providencia", "Reescrita pela IA.")], VereditoDoAnalista.LoteAjustadoPelaIa));
        // Com a IA e depois à mão: vale a do analista.
        s.Aplicar(new Lote(id6, [new DefinirCampo(id6, "providencia", "Sugerida pela IA.")], VereditoDoAnalista.LoteAjustadoPelaIa));
        s.Aplicar(new DefinirCampo(id6, "providencia", "Corrigida pelo analista."));

        var v = Veredito(c, s);
        Assert.Equal((ItemDoVeredito.ComIa, (string?)null), (v.Itens[1].Providencia, v.Itens[1].TextoDaProvidencia));
        Assert.Equal((ItemDoVeredito.AMao, "Corrigida pelo analista."), (v.Itens[5].Providencia, v.Itens[5].TextoDaProvidencia));

        // Desfeita a edição à mão, volta a valer o lote da IA.
        s.Desfazer();
        Assert.Equal(ItemDoVeredito.ComIa, Veredito(c, s).Itens[5].Providencia);

        // A reauditoria gravou e o analista mexeu depois: passa a ser edição dele.
        var id5 = Id(s, 5);
        s.Aplicar(new Lote(id5, [new DefinirCampo(id5, "providencia", "Da reauditoria."), new DefinirSituacao(id5, "NAO_ATENDE")], ResultadoDaIa.DescricaoDoLote));
        var soReauditoria = Veredito(c, s).Itens[4];
        Assert.Equal((ItemDoVeredito.Mantido, ItemDoVeredito.DaReauditoria, false), (soReauditoria.Destino, soReauditoria.Providencia, soReauditoria.Reclassificado));
        s.Aplicar(new DefinirCampo(id5, "providencia", "Do analista, depois da reauditoria."));
        var depois = Veredito(c, s).Itens[4];
        Assert.Equal((ItemDoVeredito.Editado, ItemDoVeredito.AMao), (depois.Destino, depois.Providencia));
    }

    [Fact]
    public void campo_tirado_do_relatorio_e_edicao_e_a_obs_a_conferir_nao()
    {
        var c = Relatorio();
        var s = Sessao(c);
        s.Aplicar(new DefinirVisibilidadeDoCampo(Id(s, 2), ObsAConferir.Campo, false));
        Assert.False(Veredito(c, s).TemEdicao);
        s.Aplicar(new DefinirVisibilidadeDoCampo(Id(s, 2), "base_legal", false));
        var i2 = Veredito(c, s).Itens[1];
        Assert.Equal((ItemDoVeredito.Editado, ItemDoVeredito.Original), (i2.Destino, i2.Providencia));
        Assert.Equal(["base_legal"], i2.CamposAlterados);
    }

    [Fact]
    public void item_criado_no_meio_herda_o_grupo_e_a_secao_do_item_da_ia_que_vem_antes()
    {
        var c = Relatorio();
        var s = Sessao(c);
        string aposOPrimeiro = NovoId(), aposOTerceiro = NovoId(), aposOSemId = NovoId();
        // Depois do item 1 (grupo 1, seção 1), antes de um do grupo 7: fica onde o analista o pôs.
        s.Aplicar(new CriarItem(aposOPrimeiro, Id(s, 1)));
        s.Aplicar(new DefinirCampo(aposOPrimeiro, "titulo", "Falta a procuração do representante"));
        // Depois do item 3 (grupo 7, seção 10), antes de um da seção 11 do mesmo grupo.
        s.Aplicar(new CriarItem(aposOTerceiro, Id(s, 4)));
        s.Aplicar(new DefinirCampo(aposOTerceiro, "titulo", "Beiral sobre o afastamento lateral"));
        // Depois do item sem id (sem grupo conhecido): não há de onde herdar.
        s.Aplicar(new CriarItem(aposOSemId, Id(s, 7)));
        s.Aplicar(new DefinirCampo(aposOSemId, "titulo", "Falta a escala das pranchas"));

        var v = Veredito(c, s, Contexto);

        (int?, int?) Local(string titulo) => v.Acrescentados.Where(a => a.Titulo == titulo).Select(a => (a.Grupo, a.Secao)).Single();
        Assert.Equal((1, 1), Local("Falta a procuração do representante"));
        Assert.Equal((7, 10), Local("Beiral sobre o afastamento lateral"));
        Assert.Equal((null, null), Local("Falta a escala das pranchas"));
    }

    [Fact]
    public void item_criado_entra_como_acrescentado_com_o_grupo_dos_vizinhos_quando_coincide()
    {
        var c = Relatorio();
        var s = Sessao(c);
        string entre = NovoId(), noFim = NovoId(), porPreencher = NovoId(), retirado = NovoId(), doCad = NovoId();
        s.Aplicar(new CriarItem(entre, Id(s, 2)));   // entre o item 2 e o 3, os dois do grupo 7, seção 10
        s.Aplicar(new DefinirCampo(entre, "titulo", "Falta o projeto de drenagem"));
        s.Aplicar(new DefinirCampo(entre, "providencia", "Apresentar o projeto de drenagem pluvial."));
        s.Aplicar(new DefinirSituacao(entre, "NAO_ATENDE"));
        s.Aplicar(new CriarItem(noFim));
        s.Aplicar(new DefinirCampo(noFim, "titulo", "Falta a ART do responsável"));
        s.Aplicar(new CriarItem(porPreencher));       // nasce com «Novo item»: não é lição
        s.Aplicar(new CriarItem(retirado));
        s.Aplicar(new DefinirCampo(retirado, "titulo", "Criado e retirado"));
        s.Aplicar(new Excluir(retirado));
        s.Aplicar(new Lote(doCad,
        [
            new CriarItem(doCad, null, "NAO_ATENDE"),
            new DefinirCampo(doCad, "titulo", "Recuo frontal medido no desenho"),
            new DefinirCampo(doCad, "providencia", "Corrigir o recuo frontal."),
        ], VereditoDoAnalista.LoteDoCad));

        var v = Veredito(c, s, Contexto);

        Assert.Equal(6, v.Itens.Count);   // os criados não entram como itens da IA
        Assert.Equal(3, v.Acrescentados.Count);
        Assert.Equal(new ItemAcrescentado("Falta o projeto de drenagem", "Apresentar o projeto de drenagem pluvial.", "NAO_ATENDE", 7, 10, ItemAcrescentado.DoAnalista),
            v.Acrescentados[0]);
        var fim = v.Acrescentados.Single(a => a.Titulo == "Falta a ART do responsável");
        Assert.Equal((null, null, "", ItemAcrescentado.DoAnalista), (fim.Grupo, fim.Secao, fim.Providencia, fim.Origem));
        var cad = v.Acrescentados.Single(a => a.Titulo == "Recuo frontal medido no desenho");
        Assert.Equal((ItemAcrescentado.DoCad, "Corrigir o recuo frontal."), (cad.Origem, cad.Providencia));
        Assert.True(v.TemEdicao);
    }

    [Fact]
    public void grupo_e_secao_vem_da_execucao_e_sem_ela_ficam_pelo_id_ou_vazios()
    {
        var c = Relatorio();
        var s = Sessao(c);

        var com = Veredito(c, s, Contexto);
        Assert.Equal(("claude", "analise-claude", "8.1.0", "2099-03-01T12:00:00Z"), (com.Provedor, com.Plugin, com.VersaoDoPlugin, com.InicioDaAnalise));
        Assert.Equal(new (int?, int?)[] { (1, 1), (7, 10), (7, 10), (7, 11), (null, null), (8, 12) }, com.Itens.Select(i => (i.Grupo, i.Secao)));

        // Relatório sem execução local (veio de outro computador): nada de provedor; o grupo só quando o próprio id informa.
        var sem = Veredito(c, s);
        Assert.Equal((null, null, null), (sem.Provedor, sem.Plugin, sem.VersaoDoPlugin));
        Assert.Equal(new (int?, int?)[] { (null, null), (7, null), (null, null), (7, null), (null, null), (null, null) }, sem.Itens.Select(i => (i.Grupo, i.Secao)));
    }

    [Fact]
    public void veredito_da_emissao_marca_os_itens_que_viraram_exigencia()
    {
        var c = Relatorio();
        var s = Sessao(c);
        string id2 = Id(s, 2), id3 = Id(s, 3), id4 = Id(s, 4);
        s.Aplicar(new Excluir(id3));
        var despacho = new ExigenciasDoDespacho("Correcao", new HashSet<string> { id2, id3 });

        var v = Veredito(c, s, null, despacho);

        Assert.Equal(VereditoDoRelatorio.DoDespacho, v.Origem);
        Assert.Equal(new DespachoDoVeredito("Correcao", Agora), v.Despacho);
        Assert.True(v.Itens[1].NoDespacho);
        Assert.False(v.Itens[2].NoDespacho);   // retirado do relatório não vai ao despacho
        Assert.False(v.Itens.Single(i => i.Item == id4).NoDespacho);
    }

    [Fact]
    public void chaves_do_relatorio_e_do_processo_nao_guardam_dado_do_processo()
    {
        var a = Relatorio("0001/2099");
        var outroDoMesmoProcesso = Relatorio("0001/2099", ["OF-TITULARIDADE", "OF-AFAST", null, null, null, null]);
        var b = Relatorio("0002/2099");

        Assert.Equal(c(a), c(Relatorio("0001/2099")));   // a chave não muda com as edições: é do que foi recebido
        Assert.NotEqual(c(a), c(b));
        Assert.NotEqual(c(a), c(outroDoMesmoProcesso));
        Assert.Equal(VereditoDoAnalista.ChaveDoProcesso(a.Recebido), VereditoDoAnalista.ChaveDoProcesso(outroDoMesmoProcesso.Recebido));
        Assert.NotEqual(VereditoDoAnalista.ChaveDoProcesso(a.Recebido), VereditoDoAnalista.ChaveDoProcesso(b.Recebido));
        Assert.Equal(VereditoDoAnalista.ChaveDoProcesso(Encoding.UTF8.GetBytes("""{"capa":{"processo":"Processo nº 1 / 2099"}}""")),
            VereditoDoAnalista.ChaveDoProcesso(a.Recebido));
        Assert.Null(VereditoDoAnalista.ChaveDoProcesso(Encoding.UTF8.GetBytes("""{"capa":{"processo":"sem número"}}""")));
        Assert.Null(VereditoDoAnalista.ChaveDoProcesso(Encoding.UTF8.GetBytes("{ estragado")));

        var s = Sessao(a);
        s.Aplicar(new DefinirCampo(Id(s, 2), "providencia", "Texto do analista."));
        var json = Veredito(a, s).ParaJson().ToJsonString();
        Assert.DoesNotContain("0001/2099", json, StringComparison.Ordinal);
        Assert.DoesNotContain("FULANO", json, StringComparison.Ordinal);

        static string c(ConteudoPacote p) => VereditoDoAnalista.ChaveDoRelatorio(p.Recebido);
    }

    [Fact]
    public void corte_do_texto_nao_parte_palavra()
    {
        Assert.Equal("curto", VereditoDoAnalista.Cortar("  curto \n", 400));
        var longo = string.Join(" ", Enumerable.Repeat("palavra", 100));
        var cortado = VereditoDoAnalista.Cortar(longo, 400);
        Assert.True(cortado.Length <= 400);
        Assert.EndsWith("palavra", cortado, StringComparison.Ordinal);
        Assert.Equal(400, VereditoDoAnalista.Cortar(new string('x', 900), 400).Length);   // sem espaço para cortar: corta no limite
    }

    // ---------- armazém ----------

    [Fact]
    public void NomesCurtosDasDuasCapasEIdsLivresNaoEntramNasLicoes()
    {
        var c = Relatorio(ids: ["OF-1000/2099", "OF-AFAST", "GT-ANA-LUZ", "G07-1", null, "OF-COTAS"]);
        var dados = JsonFiel.Ler(c.Recebido);
        dados["capa"]!["requerente"] = "ANA LUZ";
        c = c with { Recebido = JsonFiel.Escrever(dados) };
        var s = Sessao(c);
        s.Aplicar(new DefinirCampo(TabelasRevisao.ProtocoloCapa, "requerente", "Nome Inventado"));
        s.Aplicar(new DefinirCampo(Id(s, 2), "providencia", "Conferir com Ana."));
        s.Aplicar(new DefinirCampo(Id(s, 6), "providencia", "Conferir com Nome Inventado."));
        var v = Veredito(c, s);
        Assert.Null(v.Itens[0].Id);
        Assert.Null(v.Itens[0].IdOriginal);
        Assert.Null(v.Itens[2].IdOriginal);
        Assert.Null(v.Itens[1].TextoDaProvidencia);
        Assert.Null(v.Itens[5].TextoDaProvidencia);
        using var raiz = Ambiente.PastaDeTeste("licoes-privadas");
        ArmazemDeVereditos.Gravar(raiz, v with { Itens = [..v.Itens, Item("OF-NOME-INVENTADO", ItemDoVeredito.Mantido)] });
        Assert.True(LicoesDoAnalista.Entregar(raiz, raiz, Agora));
        var texto = File.ReadAllText(Path.Combine(raiz, LicoesDoAnalista.NomeDoArquivo));
        Assert.DoesNotMatch(@"(?i)\bAna\b", texto);
        Assert.DoesNotContain("Inventado", texto, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("1000/2099", texto);
        Assert.Contains("OF-AFAST", texto);
    }

    [Fact]
    public void ChaveDoProcessoPreservaMilharesEIdentificadoresComBarras()
    {
        static string? Chave(string valor) => VereditoDoAnalista.ChaveDoProcesso(
            Encoding.UTF8.GetBytes(new JsonObject { ["capa"] = new JsonObject { ["processo"] = valor } }.ToJsonString()));
        Assert.NotNull(Chave("12.345/2099"));
        Assert.Equal(Chave("12345/2099"), Chave("12.345/2099"));
        Assert.NotEqual(Chave("345/2099"), Chave("12.345/2099"));
        Assert.NotNull(Chave("AB/33/2099"));
        Assert.NotEqual(Chave("33/2099"), Chave("AB/33/2099"));
        Assert.Null(Chave("1/2099 e 2/2099"));
        Assert.Null(Chave("12.34/2099"));
    }

    [Fact]
    public void VereditoAtrasadoPreservaRevisaoMaisRecenteEMesclaSoDespacho()
    {
        using var raiz = Ambiente.PastaDeTeste("veredito-atrasado");
        var c = Relatorio();
        var s = Sessao(c);
        var despacho = Veredito(c, s, despacho: new ExigenciasDoDespacho("Correcao", new HashSet<string> { Id(s, 2) }));
        s.Aplicar(new Excluir(Id(s, 3)));
        var atual = Veredito(c, s, em: Agora.AddTicks(2));
        ArmazemDeVereditos.Gravar(raiz, atual);
        ArmazemDeVereditos.Gravar(raiz, despacho);
        ArmazemDeVereditos.Gravar(raiz, despacho with { Em = Agora.AddDays(-1), Despacho = null });
        var gravado = Assert.Single(ArmazemDeVereditos.Ler(raiz));
        Assert.Equal(atual.Em, gravado.Em);
        Assert.Equal(ItemDoVeredito.Removido, gravado.Itens[2].Destino);
        Assert.True(gravado.Itens[1].NoDespacho);
        Assert.Equal(despacho.Despacho, gravado.Despacho);
    }

    [Fact]
    public void reemitir_substitui_o_veredito_do_mesmo_relatorio()
    {
        using var pasta = Ambiente.PastaDeTeste("aprendizado-armazem");
        var c = Relatorio();
        var s = Sessao(c);
        s.Aplicar(new Excluir(Id(s, 3)));
        ArmazemDeVereditos.Gravar(pasta.Caminho, Veredito(c, s));
        s.Aplicar(new Excluir(Id(s, 6)));
        ArmazemDeVereditos.Gravar(pasta.Caminho, Veredito(c, s, em: Agora.AddHours(1)));
        var outro = Relatorio("0002/2099");
        ArmazemDeVereditos.Gravar(pasta.Caminho, Veredito(outro, Sessao(outro), em: Agora.AddHours(-1)));

        var arquivos = Directory.GetFiles(ArmazemDeVereditos.Pasta(pasta.Caminho));
        Assert.Equal(2, arquivos.Length);   // um por relatório; nada de temporário para trás
        Assert.All(arquivos, a => Assert.EndsWith(".json", a, StringComparison.Ordinal));
        Assert.StartsWith(Path.Combine(pasta.Caminho, "aprendizado", "vereditos"), arquivos[0], StringComparison.OrdinalIgnoreCase);
        var bytes = File.ReadAllBytes(arquivos[0]);
        Assert.False(bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()));
        Assert.Equal(VereditoDoRelatorio.Esquema, JsonNode.Parse(bytes)!["esquema"]!.GetValue<string>());

        var lidos = ArmazemDeVereditos.Ler(pasta.Caminho);
        Assert.Equal(2, lidos.Count);
        Assert.Equal(Agora.AddHours(-1), lidos[0].Em);   // do mais antigo para o mais recente
        var ultimo = lidos[1];
        Assert.Equal(Agora.AddHours(1), ultimo.Em);
        Assert.Equal(2, ultimo.Itens.Count(i => i.Destino == ItemDoVeredito.Removido));
        Assert.Equal(Veredito(c, s, em: Agora.AddHours(1)).ParaJson().ToJsonString(), ultimo.ParaJson().ToJsonString());   // ida e volta sem perda
    }

    [Fact]
    public void exportar_o_relatorio_depois_do_despacho_nao_apaga_o_que_a_emissao_registrou()
    {
        using var pasta = Ambiente.PastaDeTeste("aprendizado-despacho");
        var c = Relatorio();
        var s = Sessao(c);
        string id2 = Id(s, 2), id4 = Id(s, 4);
        ArmazemDeVereditos.Gravar(pasta.Caminho, Veredito(c, s, null, new ExigenciasDoDespacho("Correcao", new HashSet<string> { id2, id4 })));

        s.Aplicar(new Excluir(id4));
        var gravado = ArmazemDeVereditos.Gravar(pasta.Caminho, Veredito(c, s, em: Agora.AddDays(1)));

        Assert.Equal(new DespachoDoVeredito("Correcao", Agora), gravado.Despacho);
        Assert.Equal(VereditoDoRelatorio.DoRelatorio, gravado.Origem);
        Assert.True(gravado.Itens[1].NoDespacho);
        Assert.False(gravado.Itens[3].NoDespacho);   // retirado depois: deixa de contar
        Assert.Equal(ItemDoVeredito.Removido, gravado.Itens[3].Destino);
        var lido = Assert.Single(ArmazemDeVereditos.Ler(pasta.Caminho));
        Assert.Equal(gravado.ParaJson().ToJsonString(), lido.ParaJson().ToJsonString());
    }

    [Fact]
    public void arquivo_estragado_ou_de_outro_esquema_fica_de_fora_e_apagar_limpa_tudo()
    {
        using var pasta = Ambiente.PastaDeTeste("aprendizado-estragado");
        Assert.Empty(ArmazemDeVereditos.Ler(pasta.Caminho));   // sem a pasta
        Assert.Equal(0, ArmazemDeVereditos.Apagar(pasta.Caminho));
        var c = Relatorio();
        var v = ArmazemDeVereditos.Gravar(pasta.Caminho, Veredito(c, Sessao(c)));
        var dir = ArmazemDeVereditos.Pasta(pasta.Caminho);
        File.WriteAllText(Path.Combine(dir, new string('a', 64) + ".json"), "{ estragado");
        var outro = v.ParaJson();
        outro["esquema"] = "pmvni.veredito.v2";
        outro["relatorio"] = new string('b', 64);
        File.WriteAllText(Path.Combine(dir, new string('b', 64) + ".json"), outro.ToJsonString());
        File.WriteAllText(Path.Combine(dir, "anotacoes.json"), "{}");

        Assert.Equal(v.Relatorio, Assert.Single(ArmazemDeVereditos.Ler(pasta.Caminho)).Relatorio);
        Assert.Null(ArmazemDeVereditos.LerUm(pasta.Caminho, "..\\fora"));
        Assert.Throws<ArgumentException>(() => ArmazemDeVereditos.Gravar(pasta.Caminho, v with { Relatorio = "..\\fora" }));

        ArmazemDeVereditos.DefinirUsarLicoes(pasta.Caminho, false);
        Assert.Equal(4, ArmazemDeVereditos.Apagar(pasta.Caminho));
        Assert.Empty(ArmazemDeVereditos.Ler(pasta.Caminho));
        Assert.Empty(Directory.GetFiles(dir));
        Assert.False(ArmazemDeVereditos.UsarLicoes(pasta.Caminho));   // apagar o aprendizado não mexe na preferência
    }

    [Fact]
    public void captura_anterior_a_exclusao_nao_recria_o_aprendizado()
    {
        using var pasta = Ambiente.PastaDeTeste("aprendizado-pendente");
        var c = Relatorio();
        var v = Veredito(c, Sessao(c));
        var raiz = pasta.Caminho;
        var geracao = ArmazemDeVereditos.Geracao(raiz);
        Action pendente = () => Assert.False(ArmazemDeVereditos.GravarSeAtual(raiz, v, geracao));
        ArmazemDeVereditos.DefinirUsarLicoes(raiz, false);
        ArmazemDeVereditos.Apagar(raiz);
        pendente();
        Assert.Empty(ArmazemDeVereditos.Ler(raiz));
        Assert.True(ArmazemDeVereditos.GravarSeAtual(raiz, v, ArmazemDeVereditos.Geracao(raiz)));
        pendente();
        Assert.Single(ArmazemDeVereditos.Ler(raiz));
        Assert.False(ArmazemDeVereditos.UsarLicoes(raiz));
    }

    [Fact]
    public void usar_as_licoes_vem_ligado_e_guarda_a_escolha()
    {
        using var pasta = Ambiente.PastaDeTeste("aprendizado-preferencia");
        Assert.True(ArmazemDeVereditos.UsarLicoes(pasta.Caminho));
        ArmazemDeVereditos.DefinirUsarLicoes(pasta.Caminho, false);
        Assert.False(ArmazemDeVereditos.UsarLicoes(pasta.Caminho));
        ArmazemDeVereditos.DefinirUsarLicoes(pasta.Caminho, true);
        Assert.True(ArmazemDeVereditos.UsarLicoes(pasta.Caminho));
        File.WriteAllText(Path.Combine(pasta.Caminho, "aprendizado", "preferencias.json"), "{ estragado");
        Assert.False(ArmazemDeVereditos.UsarLicoes(pasta.Caminho));
    }

    // ---------- lições (contrato com o kit) ----------

    static ItemDoVeredito Item(string? id, string destino, int? grupo = null, int? secao = null, bool reclassificado = false, bool noDespacho = false,
        string? redacao = null, string? idOriginal = null) => new()
    {
        Item = "it_" + Guid.NewGuid().ToString("N"), Id = id, IdOriginal = idOriginal ?? id, Titulo = id is null ? "" : "Título de " + id,
        Grupo = grupo, Secao = secao, Destino = destino, Reclassificado = reclassificado, NoDespacho = noDespacho,
        Providencia = redacao is null ? ItemDoVeredito.Original : ItemDoVeredito.AMao, TextoDaProvidencia = redacao,
        CamposAlterados = redacao is null ? [] : ["providencia"],
    };

    static VereditoDoRelatorio Rel(int n, IEnumerable<ItemDoVeredito> itens, params ItemAcrescentado[] acrescentados) => new()
    {
        Relatorio = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("relatorio-" + n))), Em = Agora.AddDays(n),
        Itens = itens.ToList(), Acrescentados = acrescentados,
    };

    static VereditoDoRelatorio[] TresRelatorios() =>
    [
        Rel(1,
            [
                Item("OF-AFAST", ItemDoVeredito.Removido, 7, 10),
                Item("OF-TITULARIDADE", ItemDoVeredito.Mantido, 1, 1, noDespacho: true),
                Item(null, ItemDoVeredito.Removido, 7),
            ],
            new ItemAcrescentado("Falta o projeto de drenagem", "Apresentar o projeto.", "NAO_ATENDE", 7, 10, ItemAcrescentado.DoAnalista)),
        Rel(2,
            [
                Item("OF-AFAST", ItemDoVeredito.Editado, 7, 10, reclassificado: true, noDespacho: true, redacao: "Redação antiga do analista."),
                // O mesmo id duas vezes no relatório (o kit separou com -G09): conta uma vez, como editado.
                Item("OF-AFAST", ItemDoVeredito.Removido, 9, 14, idOriginal: "OF-AFAST-G09"),
                Item("OF-TITULARIDADE", ItemDoVeredito.Mantido, 1, 1),
            ],
            new ItemAcrescentado("  FALTA o  projeto de DRENAGEM ", "Apresentar o projeto de drenagem pluvial.", "NAO_ATENDE", null, null, ItemAcrescentado.DoAnalista),
            new ItemAcrescentado("Falta a ART", "", "NAO_COMPROVADO", null, null, ItemAcrescentado.DoAnalista)),
        Rel(3,
            [
                Item("OF-AFAST", ItemDoVeredito.Editado, 7, 10, redacao: "Redação mais recente do analista."),
                Item("GT-FAIXA-DOMINIO", ItemDoVeredito.Removido),
            ]),
    ];

    [Fact]
    public void licoes_somam_por_id_e_seguem_o_contrato()
    {
        var r = LicoesDoAnalista.Resumir(TresRelatorios());

        Assert.Equal((3, 8, 2, 2, 4, 1), (r.Relatorios, r.Gerados, r.Mantidos, r.Editados, r.Removidos, r.SemIdentificacao));
        Assert.Equal(0.5, r.Aproveitamento);
        Assert.Equal(["OF-AFAST", "OF-TITULARIDADE", "GT-FAIXA-DOMINIO"], r.Itens.Select(i => i.Id));   // mais relatórios primeiro, depois o id
        Assert.All(r.Itens, i => Assert.Equal(i.Relatorios, i.Mantidos + i.Editados + i.Removidos));
        Assert.Equal(new LicaoDoItem("OF-AFAST", 7, 10, 3, 0, 2, 1, 1, 1, "Redação mais recente do analista.", "Título de OF-AFAST"), r.Itens[0]);
        Assert.Equal(new LicaoDoItem("OF-TITULARIDADE", 1, 1, 2, 2, 0, 0, 0, 1, null, "Título de OF-TITULARIDADE"), r.Itens[1]);
        Assert.Equal((null, null, 1, 1), (r.Itens[2].Grupo, r.Itens[2].Secao, r.Itens[2].Relatorios, r.Itens[2].Removidos));
        Assert.Equal(
            [
                new LicaoAcrescentada(7, 10, "FALTA o projeto de DRENAGEM", "Apresentar o projeto de drenagem pluvial.", 2),
                new LicaoAcrescentada(null, null, "Falta a ART", "", 1),
            ], r.Acrescentados);

        var bytes = LicoesDoAnalista.Json(r, new DateTimeOffset(2099, 12, 21, 12, 0, 0, TimeSpan.FromHours(-3)))!;
        Assert.False(bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()));
        var j = JsonNode.Parse(bytes)!.AsObject();
        Assert.Equal(["esquema", "gerado_em", "relatorios", "itens", "acrescentados"], j.Select(p => p.Key));
        Assert.Equal("pmvni.licoes.v1", j["esquema"]!.GetValue<string>());
        Assert.Equal("2099-12-21T15:00:00Z", j["gerado_em"]!.GetValue<string>());
        Assert.Equal(3, j["relatorios"]!.GetValue<int>());
        var itens = j["itens"]!.AsArray();
        Assert.Equal(
            """{"id":"OF-AFAST","grupo":null,"secao":10,"relatorios":3,"mantidos":0,"editados":2,"removidos":1,"reclassificados":1,"no_despacho":1,"redacao_do_analista":"Redação mais recente do analista."}""",
            itens[0]!.ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.False(itens[1]!.AsObject().ContainsKey("redacao_do_analista"));   // opcional: só quando o analista escreveu à mão
        Assert.Equal("""{"id":"GT-FAIXA-DOMINIO","grupo":null,"secao":null,"relatorios":1,"mantidos":0,"editados":0,"removidos":1,"reclassificados":0,"no_despacho":0}""",
            itens[2]!.ToJsonString());
        Assert.Equal(["grupo", "secao", "titulo", "providencia", "relatorios"], j["acrescentados"]![0]!.AsObject().Select(p => p.Key));
        Assert.Equal(2, j["acrescentados"]![0]!["relatorios"]!.GetValue<int>());
        Assert.Null(j["acrescentados"]![1]!["grupo"]);
    }

    [Fact]
    public void licoes_limitam_a_quantidade_e_o_tamanho_dos_textos()
    {
        var longo = string.Join(" ", Enumerable.Repeat("providência", 80));
        var itens = Enumerable.Range(0, 230).Select(n => Item($"OF-{n:000}", ItemDoVeredito.Editado, redacao: longo)).ToList();
        var acrescentados = Enumerable.Range(0, 70).Select(n => new ItemAcrescentado($"Título {n:00} " + longo, longo, "NAO_ATENDE", null, null, ItemAcrescentado.DoAnalista)).ToArray();
        var r = LicoesDoAnalista.Resumir([Rel(1, itens, acrescentados)]);
        Assert.Equal(230, r.Itens.Count);   // o resumo da tela tem tudo; o corte é só no arquivo

        var j = JsonNode.Parse(LicoesDoAnalista.Json(r, Agora)!)!;
        Assert.True(LicoesDoAnalista.Json(r, Agora)!.Length < 1_000_000);   // acima de 1 MB o kit ignora o arquivo
        Assert.Equal(200, j["itens"]!.AsArray().Count);
        Assert.Equal(60, j["acrescentados"]!.AsArray().Count);
        Assert.All(j["itens"]!.AsArray(), i => Assert.InRange(i!["redacao_do_analista"]!.GetValue<string>().Length, 1, 400));
        Assert.All(j["acrescentados"]!.AsArray(), a =>
        {
            Assert.InRange(a!["titulo"]!.GetValue<string>().Length, 1, 160);
            Assert.InRange(a["providencia"]!.GetValue<string>().Length, 1, 400);
            Assert.EndsWith("providência", a["providencia"]!.GetValue<string>(), StringComparison.Ordinal);   // sem partir palavra
        });
    }

    [Fact]
    public void sem_veredito_nao_ha_licoes_e_o_veredito_mais_recente_do_relatorio_vence()
    {
        Assert.Null(LicoesDoAnalista.Json(LicoesDoAnalista.Resumir([]), Agora));
        var antigo = Rel(1, [Item("OF-AFAST", ItemDoVeredito.Removido)]);
        var novo = antigo with { Em = Agora.AddDays(9), Itens = [Item("OF-AFAST", ItemDoVeredito.Mantido)] };
        var r = LicoesDoAnalista.Resumir([novo, antigo]);
        Assert.Equal((1, 1, 1, 0), (r.Relatorios, r.Gerados, r.Mantidos, r.Removidos));
        Assert.Equal("falta o projeto de drenagem", LicoesDoAnalista.TituloNormalizado("  FALTA o  projeto de\tDRENAGEM "));
        Assert.Equal("vao de iluminacao", LicoesDoAnalista.TituloNormalizado("Vão de Iluminação"));
    }

    [Fact]
    public void do_relatorio_revisto_ate_o_arquivo_de_licoes_na_copia_do_plugin()
    {
        using var pasta = Ambiente.PastaDeTeste("aprendizado-entrega");
        var raiz = Path.Combine(pasta.Caminho, "dados");
        var references = Path.Combine(pasta.Caminho, "execucao", "plugin", "skills", "analise-claude", "references");
        var arquivo = Path.Combine(references, LicoesDoAnalista.NomeDoArquivo);
        Directory.CreateDirectory(raiz);

        Assert.False(LicoesDoAnalista.Entregar(raiz, references, Agora));   // sem veredito: o arquivo não é escrito
        Assert.False(File.Exists(arquivo));

        var c = Relatorio();
        var s = Sessao(c);
        s.Aplicar(new DefinirCampo(Id(s, 2), "providencia", "Apresentar a cota do afastamento lateral."));
        s.Aplicar(new Excluir(Id(s, 3)));
        ArmazemDeVereditos.Gravar(raiz, Veredito(c, s, Contexto, new ExigenciasDoDespacho("Correcao", new HashSet<string> { Id(s, 2) })));
        var c2 = Relatorio("0002/2099", ["OF-TITULARIDADE", "OF-AFAST", "GT-FAIXA-DOMINIO", null, null, null]);
        var s2 = Sessao(c2);
        s2.Aplicar(new Excluir(Id(s2, 3)));
        ArmazemDeVereditos.Gravar(raiz, Veredito(c2, s2, em: Agora.AddDays(1)));

        Assert.True(LicoesDoAnalista.Entregar(raiz, references, Agora));
        var j = JsonNode.Parse(File.ReadAllBytes(arquivo))!;
        Assert.Equal(2, j["relatorios"]!.GetValue<int>());
        Assert.Equal(["GT-FAIXA-DOMINIO", "OF-AFAST", "OF-TITULARIDADE", "OF-GABARITO"], j["itens"]!.AsArray().Select(i => i!["id"]!.GetValue<string>()));
        var afast = j["itens"]![1]!;   // OF-AFAST-G07 num relatório e OF-AFAST no outro: um id só
        Assert.Equal((2, 1, 1, 0, 1), (afast["relatorios"]!.GetValue<int>(), afast["mantidos"]!.GetValue<int>(), afast["editados"]!.GetValue<int>(),
            afast["removidos"]!.GetValue<int>(), afast["no_despacho"]!.GetValue<int>()));
        Assert.Null(afast["grupo"]);   // o kit usa o grupo dono do catálogo; quem emitiu com -G07 pode só ter citado a ocorrência
        Assert.Null(afast["secao"]);
        Assert.Equal("Apresentar a cota do afastamento lateral.", afast["redacao_do_analista"]!.GetValue<string>());
        Assert.Equal(2, j["itens"]![0]!["removidos"]!.GetValue<int>());
        Assert.Single(Directory.GetFiles(references));   // sem temporário para trás

        // Desligado em Ajustes: a próxima execução não recebe o arquivo (e o que houver sai).
        ArmazemDeVereditos.DefinirUsarLicoes(raiz, false);
        Assert.False(LicoesDoAnalista.Entregar(raiz, references, Agora));
        Assert.False(File.Exists(arquivo));
    }

    [Fact]
    public void toda_entrada_das_licoes_respeita_os_invariantes_que_o_kit_exige()
    {
        // O kit descarta em silêncio a entrada que violar: relatorios >= 1; mantidos + editados + removidos == relatorios;
        // reclassificados <= editados; contagens inteiras >= 0. Aqui, 40 relatórios sorteados (semente fixa), com ids repetidos no relatório.
        var sorteio = new Random(20261221);
        string?[] ids = ["OF-A", "OF-B", "OF-C-G04", "OF-C", "GT-D", "GT-D-G02-2", "G05-1", "livre-1", null, "OF-E-G11"];
        string[] destinos = [ItemDoVeredito.Mantido, ItemDoVeredito.Editado, ItemDoVeredito.Removido];
        var vereditos = Enumerable.Range(1, 40).Select(n => Rel(n, Enumerable.Range(0, sorteio.Next(0, 14)).Select(_ =>
        {
            var bruto = ids[sorteio.Next(ids.Length)];
            var destino = destinos[sorteio.Next(3)];
            return Item(VereditoDoAnalista.IdNormalizado(bruto), destino, sorteio.Next(3) == 0 ? null : sorteio.Next(1, 16), sorteio.Next(3) == 0 ? null : sorteio.Next(1, 29),
                reclassificado: sorteio.Next(2) == 0, noDespacho: sorteio.Next(2) == 0, redacao: sorteio.Next(4) == 0 ? "Redação fictícia." : null, idOriginal: bruto);
        }).ToList())).ToList();

        var bytes = LicoesDoAnalista.Json(LicoesDoAnalista.Resumir(vereditos), Agora)!;
        var j = JsonNode.Parse(bytes)!;

        Assert.True(bytes.Length < 1_000_000);
        Assert.Equal(40, j["relatorios"]!.GetValue<int>());
        var itens = j["itens"]!.AsArray();
        Assert.Equal(["GT-D", "OF-A", "OF-B", "OF-C", "OF-E"], itens.Select(i => i!["id"]!.GetValue<string>()).Order(StringComparer.Ordinal));   // só os do catálogo, sem sufixo
        Assert.All(itens, i =>
        {
            int N(string campo) => i![campo]!.GetValue<int>();   // GetValue<int> recusa número que não é inteiro
            Assert.True(N("relatorios") >= 1);
            Assert.Equal(N("relatorios"), N("mantidos") + N("editados") + N("removidos"));
            Assert.True(N("mantidos") >= 0 && N("editados") >= 0 && N("removidos") >= 0 && N("reclassificados") >= 0 && N("no_despacho") >= 0);
            Assert.True(N("reclassificados") <= N("editados"));
            Assert.True(N("no_despacho") <= N("relatorios"));
            Assert.Null(i!["grupo"]);
            Assert.True(i["secao"] is null || i["secao"]!.GetValue<int>() is >= 1 and <= 28);
        });
        var ordem = itens.Select(i => (Relatorios: i!["relatorios"]!.GetValue<int>(), Id: i["id"]!.GetValue<string>())).ToList();
        Assert.Equal(ordem.OrderByDescending(x => x.Relatorios).ThenBy(x => x.Id, StringComparer.Ordinal), ordem);
    }

    // ---------- dados pessoais e do processo ficam de fora ----------

    // O CPF de exemplo é montado aqui: o repositório é público e não guarda nada com cara de CPF, nem fictício.
    [Fact]
    public void texto_com_cpf_nao_e_publicavel()
    {
        var texto = "Conforme o CPF " + string.Join(".", "123", "456", "789") + "-09 informado.";
        Assert.True(DadosSensiveis.Tem(texto));
        Assert.Null(DadosSensiveis.Publicavel(texto));
        Assert.Null(DadosSensiveis.Publicavel(texto.Replace("-", "")));
        Assert.Null(DadosSensiveis.Publicavel(texto.Replace('.', ' ').Replace('-', ' ')));
    }

    [Theory]
    [InlineData("Empresa de CNPJ 12.345.678/0001-90.")]
    [InlineData("Juntar ao processo 1234/2099 a planta corrigida.")]
    [InlineData("Ver o despacho 15/2098.")]
    [InlineData("Atender ao protocolo nº 55.")]
    [InlineData("Apresentar a matrícula nº 12.345 atualizada.")]
    [InlineData("Corrigir a inscrição imobiliária 01.02.003.0004.")]
    [InlineData("Corrigir o recuo para a Rua das Flores Inventadas.")]
    [InlineData("Cotar a testada na Av. Exemplo.")]
    [InlineData("Unificar o Lote 12 da quadra 5.")]
    [InlineData("Solicitado pelo Sr. Fulano de Tal.")]
    [InlineData("Solicitado pelo requerente FICTÍCIO TESTALFA.")]
    [InlineData("Conferir requerente: TESTALFA TESTBETA.")]
    [InlineData("Conferir responsável técnico TESTALFA TESTBETA.")]
    [InlineData("Conferir o proc. 000000.")]
    [InlineData("Conferir o processo nº: 000000.")]
    [InlineData("Conferir o registro CAU A000000-0.")]
    [InlineData("Conferir o registro CREA-ES 000000.")]
    [InlineData("Conferir a responsabilidade ART nº 000000.")]
    [InlineData("Conferir a testada na rua testalfa, 000.")]
    [InlineData("Assinatura da proprietária Beltrana Fictícia.")]
    [InlineData("Enviar para fulano@exemplo.com.")]
    [InlineData("Imóvel no CEP 12345-678.")]
    public void texto_com_dado_pessoal_ou_do_processo_nao_e_publicavel(string texto)
    {
        Assert.True(DadosSensiveis.Tem(texto));
        Assert.Null(DadosSensiveis.Publicavel(texto));
        Assert.NotNull(CentralDeConhecimento.Validar("OF-COTAS", "leitura", texto));
    }

    [Theory]
    [InlineData("Apresentar a cota do afastamento lateral, conforme a LC nº 70/1990, art. 102.")]
    [InlineData("Atender ao Decreto 1.234/2020 e à Lei Complementar n. 5/2001.")]
    [InlineData("Indicar a largura da rua e do passeio na implantação.")]
    [InlineData("Apresentar a matrícula atualizada do imóvel.")]
    [InlineData("Atender à NBR 9050:2020, item 6.3.")]
    [InlineData("Apresentar a ART conforme o Art 102 da lei municipal.")]
    [InlineData("Verificar a assinatura do responsável técnico na ART.")]
    [InlineData("Demarcar 2 vagas de 2,40 m x 5,00 m e corrigir o quadro de áreas: 123,45 m² no térreo.")]
    [InlineData("O requerente deve apresentar a planta na escala 1/2000.")]
    public void texto_tecnico_e_citacao_de_norma_continuam_publicaveis(string texto)
    {
        Assert.False(DadosSensiveis.Tem(texto));
        Assert.Equal(texto, DadosSensiveis.Publicavel(texto));
    }

    [Fact]
    public void redacao_e_titulo_com_dado_do_proprio_processo_nao_sao_guardados_mas_a_contagem_vale()
    {
        // A capa fictícia: requerente "FULANO DE EXEMPLO (FICTICIO)", processo 0001/2099, Rua das Palmeiras Imaginárias.
        var c = Relatorio();
        var termos = DadosSensiveis.TermosDoProcesso(c.Recebido);
        Assert.Contains("fulano", termos);
        Assert.Contains("palmeiras", termos);
        Assert.DoesNotContain("exemplo", termos);   // palavra comum não identifica ninguém
        Assert.True(DadosSensiveis.Tem("Conforme pedido por FULANO.", termos));
        Assert.False(DadosSensiveis.Tem("Conforme pedido por FULANO."));
        Assert.Empty(DadosSensiveis.TermosDoProcesso(Encoding.UTF8.GetBytes("{ estragado")));

        var s = Sessao(c);
        string id2 = Id(s, 2), id4 = Id(s, 4), id6 = Id(s, 6), comNome = NovoId(), limpo = NovoId();
        s.Aplicar(new DefinirCampo(id2, "providencia", "Corrigir conforme pedido por Fulano."));
        s.Aplicar(new DefinirCampo(id4, "providencia", "Cotar o recuo frontal na implantação."));
        s.Aplicar(new DefinirCampo(id6, "providencia", "Cotar o recuo para a via das palmeiras imaginárias."));
        s.Aplicar(new CriarItem(comNome));
        s.Aplicar(new DefinirCampo(comNome, "titulo", "Faltou a assinatura de Fulano"));
        s.Aplicar(new CriarItem(limpo));
        s.Aplicar(new DefinirCampo(limpo, "titulo", "Falta a cota de nível"));
        s.Aplicar(new DefinirCampo(limpo, "providencia", "Juntar ao processo 0001/2099 a planta cotada."));

        // Pelo pacote, como o App chama: os termos do processo vêm da capa do próprio relatório.
        var v = VereditoDoAnalista.Calcular(c with { Projeto = s.Projeto, Historico = s.HistoricoCompleto.ToList() }, Agora);

        Assert.Equal((ItemDoVeredito.Editado, ItemDoVeredito.AMao, (string?)null), (v.Itens[1].Destino, v.Itens[1].Providencia, v.Itens[1].TextoDaProvidencia));
        Assert.Equal("Cotar o recuo frontal na implantação.", v.Itens[3].TextoDaProvidencia);
        Assert.Equal((ItemDoVeredito.Editado, (string?)null), (v.Itens[5].Destino, v.Itens[5].TextoDaProvidencia));
        Assert.Equal(["", "Falta a cota de nível"], v.Acrescentados.Select(a => a.Titulo));   // os dois contam; um ficou sem o título
        Assert.All(v.Acrescentados, a => Assert.Equal("", a.Providencia));
        var gravado = v.ParaJson().ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        foreach (var dado in new[] { "fulano", "palmeiras", "0001/2099" })
            Assert.DoesNotContain(dado, gravado, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, VereditoDoRelatorio.DeJson(v.ParaJson())!.Acrescentados.Count);

        var r = LicoesDoAnalista.Resumir([v]);
        Assert.Equal((6, 3), (r.Gerados, r.Editados));   // a contagem continua valendo
        Assert.Null(r.Itens.Single(i => i.Id == "OF-AFAST").RedacaoDoAnalista);
        Assert.Equal(new LicaoAcrescentada(null, null, "Falta a cota de nível", "", 1), Assert.Single(r.Acrescentados));
        var licoes = Encoding.UTF8.GetString(LicoesDoAnalista.Json(r, Agora)!) + RevisaoDoAprendizado.Markdown(r, Agora);
        foreach (var dado in new[] { "fulano", "palmeiras", "0001/2099" })
            Assert.DoesNotContain(dado, licoes, StringComparison.OrdinalIgnoreCase);

        // Veredito escrito à mão (ou por versão sem o filtro): o resumo filtra de novo o que for reconhecível.
        var sujo = Rel(9, [Item("OF-X", ItemDoVeredito.Editado, redacao: "Juntar ao processo 77/2098.")],
            new ItemAcrescentado("Falta o projeto da Rua Inventada", "x", "NAO_ATENDE", null, null, ItemAcrescentado.DoAnalista));
        var filtrado = LicoesDoAnalista.Resumir([sujo]);
        Assert.Null(Assert.Single(filtrado.Itens).RedacaoDoAnalista);
        Assert.Equal(1, filtrado.Itens[0].Editados);
        Assert.Empty(filtrado.Acrescentados);
    }

    // ---------- arquivo de revisão ----------

    [Fact]
    public void arquivo_de_revisao_lista_os_candidatos_sem_dado_de_processo()
    {
        var r = LicoesDoAnalista.Resumir(TresRelatorios());
        var md = RevisaoDoAprendizado.Markdown(r, Agora);

        Assert.StartsWith("# Aprendizado do analista: revisão", md, StringComparison.Ordinal);
        Assert.Contains("apenas as revisões locais", md, StringComparison.Ordinal);
        Assert.Contains("- Relatórios considerados: 3", md, StringComparison.Ordinal);
        Assert.Contains("- Itens gerados pela IA: 8", md, StringComparison.Ordinal);
        Assert.Contains("- Aproveitamento (mantidos + editados): 50%", md, StringComparison.Ordinal);
        Assert.Contains("## Itens editados com frequência", md, StringComparison.Ordinal);
        Assert.Contains("| Título de OF-AFAST (OF-AFAST) | 7 | 10 | 3 | 2 | 1 |", md, StringComparison.Ordinal);
        Assert.Contains("- **FALTA o projeto de DRENAGEM** (2 relatórios; grupo 7, seção 10)", md, StringComparison.Ordinal);
        Assert.Contains("  - Redação mais recente do analista.", md, StringComparison.Ordinal);
        Assert.DoesNotContain("relatorio-", md, StringComparison.Ordinal);
        // Retirados o mesmo número de vezes: primeiro o que saiu em maior parte dos relatórios em que apareceu.
        Assert.Equal(["GT-FAIXA-DOMINIO", "OF-AFAST"], RevisaoDoAprendizado.MaisRetirados(r).Select(i => i.Id));
        Assert.Equal("GT-FAIXA-DOMINIO", Assert.Single(RevisaoDoAprendizado.MaisRetirados(r, 1)).Id);

        // Retirado em metade ou mais dos relatórios (com pelo menos dois) entra na tabela dos mais retirados.
        var retirado = LicoesDoAnalista.Resumir([Rel(1, [Item("OF-X", ItemDoVeredito.Removido)]), Rel(2, [Item("OF-X", ItemDoVeredito.Removido)])]);
        Assert.Contains("| Título de OF-X (OF-X) | — | — | 2 | 2 | 0 | 0 | 0 |", RevisaoDoAprendizado.Markdown(retirado, Agora), StringComparison.Ordinal);
        Assert.Equal("—", RevisaoDoAprendizado.Percentual(null));
    }

    // ---------- gabarito ----------

    [Fact]
    public void gabarito_confere_a_nova_analise_com_o_veredito_anterior_do_mesmo_processo()
    {
        var anterior = Relatorio();
        var s = Sessao(anterior);
        s.Aplicar(new DefinirCampo(Id(s, 2), "providencia", "Editado."));   // OF-AFAST aproveitado
        s.Aplicar(new Excluir(Id(s, 3)));                                    // GT-FAIXA-DOMINIO retirado
        s.Aplicar(new Excluir(Id(s, 6)));                                    // OF-GABARITO retirado
        var veredito = Veredito(anterior, s);
        var nova = Relatorio("0001/2099", ["OF-AFAST-G08", "GT-FAIXA-DOMINIO", "OF-NOVO", "G03-2", null, "OF-NOVO-G02"]);

        var g = GabaritoDoAnalista.Comparar(veredito, GabaritoDoAnalista.IdsDosDados(nova.Recebido));

        Assert.Equal(2, g.Aproveitados);   // OF-TITULARIDADE e OF-AFAST (os sem id fixo não entram)
        Assert.Equal(["OF-AFAST"], g.AproveitadosQueVieram);
        Assert.Equal(["OF-TITULARIDADE"], g.AproveitadosAusentes);
        Assert.Equal(2, g.Retirados);
        Assert.Equal(["GT-FAIXA-DOMINIO"], g.RetiradosQueVoltaram);
        Assert.Equal(["OF-NOVO"], g.Novos);
        Assert.Equal("Dos 2 itens que você aproveitou na análise anterior, a nova trouxe 1; dos 2 itens que você retirou, 1 voltou; 1 item é novo.", g.Texto);

        // O veredito anterior é o mais recente de OUTRO relatório do mesmo processo.
        var deOutroProcesso = Relatorio("0002/2099");
        var vOutro = Veredito(deOutroProcesso, Sessao(deOutroProcesso), em: Agora.AddDays(3));
        var todos = new[] { veredito, vOutro };
        var chaveNova = VereditoDoAnalista.ChaveDoRelatorio(nova.Recebido);
        Assert.Same(veredito, GabaritoDoAnalista.AnteriorDoProcesso(todos, VereditoDoAnalista.ChaveDoProcesso(nova.Recebido), chaveNova));
        Assert.Null(GabaritoDoAnalista.AnteriorDoProcesso(todos, veredito.Processo, veredito.Relatorio));   // o próprio relatório não é reanálise
        Assert.Null(GabaritoDoAnalista.AnteriorDoProcesso(todos, null, chaveNova));
        Assert.Empty(GabaritoDoAnalista.IdsDosDados(Encoding.UTF8.GetBytes("{ estragado")));
    }

    // ---------- textos do bloco dos Ajustes ----------

    [Fact]
    public void bloco_dos_ajustes_diz_os_numeros_em_frases()
    {
        Assert.Equal(Pmvni.App.TextosDoAprendizado.SemRegistro, Pmvni.App.TextosDoAprendizado.Resumo(LicoesDoAnalista.Resumir([])));
        Assert.Null(Pmvni.App.TextosDoAprendizado.Retirados(LicoesDoAnalista.Resumir([])));
        Assert.Null(Pmvni.App.TextosDoAprendizado.Acrescentados(LicoesDoAnalista.Resumir([])));

        var r = LicoesDoAnalista.Resumir(TresRelatorios());
        Assert.Equal("3 relatórios considerados. A IA gerou 8 itens: 2 mantidos, 2 editados e 4 retirados. " +
            "Aproveitamento: 50% dos itens gerados ficaram no relatório.", Pmvni.App.TextosDoAprendizado.Resumo(r));
        Assert.Equal(string.Join(Environment.NewLine,
            "O que você mais retira:",
            "• Título de GT-FAIXA-DOMINIO: retirado em 1 de 1 relatório",
            "• Título de OF-AFAST: retirado em 1 de 3 relatórios"), Pmvni.App.TextosDoAprendizado.Retirados(r));
        Assert.Equal(string.Join(Environment.NewLine,
            "O que você costuma acrescentar:",
            "• FALTA o projeto de DRENAGEM: em 2 relatórios",
            "• Falta a ART: em 1 relatório"), Pmvni.App.TextosDoAprendizado.Acrescentados(r));

        var um = LicoesDoAnalista.Resumir([Rel(1, [Item("OF-X", ItemDoVeredito.Mantido)])]);
        Assert.Equal("1 relatório considerado. A IA gerou 1 item: 1 mantido, 0 editados e 0 retirados. " +
            "Aproveitamento: 100% dos itens gerados ficaram no relatório.", Pmvni.App.TextosDoAprendizado.Resumo(um));

        // A lista é curta, e título comprido é abreviado.
        var muitos = LicoesDoAnalista.Resumir([Rel(1, Enumerable.Range(0, 9).Select(n => Item($"OF-{n}", ItemDoVeredito.Removido)),
            new ItemAcrescentado(string.Join(" ", Enumerable.Repeat("palavra", 40)), "", "NAO_ATENDE", null, null, ItemAcrescentado.DoAnalista))]);
        Assert.Equal(1 + Pmvni.App.TextosDoAprendizado.Linhas, Pmvni.App.TextosDoAprendizado.Retirados(muitos)!.Split(Environment.NewLine).Length);
        Assert.Matches(@"^• (palavra ){10}palavra…: em 1 relatório$", Pmvni.App.TextosDoAprendizado.Acrescentados(muitos)!.Split(Environment.NewLine)[1]);

        var g = new ResultadoDoGabarito(2, ["OF-A"], ["OF-B"], 1, [], ["OF-C", "OF-D"]);
        Assert.Equal("Relatório aberto, nova análise de um processo já revisto. Dos 2 itens que você aproveitou na análise anterior, a nova trouxe 1; " +
            "dos 1 item que você retirou, 0 voltaram; 2 itens são novos.", Pmvni.App.TextosDoAprendizado.Gabarito(g));
    }

    // ---------- o que o App grava no histórico ----------

    [Theory]
    [InlineData("MainWindow.Revisao.cs", VereditoDoAnalista.LoteAjustadoPelaIa)]
    [InlineData("MainWindow.Revisao.cs", VereditoDoAnalista.LoteRevistoPelaIa)]
    [InlineData("MainWindow.CadIaAssistente.cs", VereditoDoAnalista.LoteDoCad)]
    public void descricoes_dos_lotes_sao_as_que_o_app_grava(string arquivo, string descricao)
    {
        var fonte = File.ReadAllText(Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App", arquivo));
        Assert.Contains("\"" + descricao + "\"", fonte, StringComparison.Ordinal);
    }
}
