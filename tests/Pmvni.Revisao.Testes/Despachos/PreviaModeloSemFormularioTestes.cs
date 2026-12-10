using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public sealed class PreviaModeloSemFormularioTestes
{
    static readonly DateOnly Hoje = new(2099, 5, 9);

    static InfoModelo Modelo(TipoDespacho tipo)
    {
        var papeis = new List<(PapelParagrafo Papel, string Texto)>
        {
            (PapelParagrafo.Fixo, "DADOS GERAIS"), (PapelParagrafo.Protocolo, ""), (PapelParagrafo.Requerente, ""),
            (PapelParagrafo.Assunto, ""), (PapelParagrafo.Destinatario, "AO SETOR:")
        };
        if (tipo == TipoDespacho.Correcao) papeis.Add((PapelParagrafo.Grupo, "ITENS"));
        papeis.AddRange([(PapelParagrafo.Vaga, ""), (PapelParagrafo.Data, "Município, " + PreenchimentoDocx.MarcaData),
            (PapelParagrafo.LinhaAssinatura, "___"), (PapelParagrafo.Fixo, "Setor técnico")]);
        return new InfoModelo(tipo, "Teste", "ITENS", 1, papeis.Select(p => new ParagrafoModelo(p.Texto, false, "", p.Papel)).ToList());
    }

    [Fact]
    public void Previa_de_correcao_restaura_edicoes_e_mostra_exigencias_ocultas_sem_numero()
    {
        var info = Modelo(TipoDespacho.Correcao);
        var tx = new TextosFixos(info.Tipo, "", "", [new("fechamento", "Fica encerrada a análise.")]);
        var r = new RascunhoDespacho(info.Tipo, "19/2099", "Requerente A", "Assunto A", Hoje,
        [
            new() { ItemId = "a", Numero = 2, Grupo = "PROJETO", GrupoOriginal = "PROJETO", Texto = "Medir.", TextoOriginal = "Medir.",
                Fundamento = "Art. 2", FundamentoOriginal = "Art. 2", Situacao = "NAO_ATENDE" },
            new() { ItemId = "b", Numero = 3, Incluida = false }
        ]);
        foreach (var campo in new[] { "cabecalho:protocolo", "cabecalho:assunto", "cabecalho:requerente", "cabecalho:data",
            "cabecalho:destinatario", "exigencia:a:grupo", "exigencia:a:texto", "exigencia:a:fundamento" })
        {
            Assert.True(ConteudoDespacho.AplicarEdicao(r, campo, "Editado"));
            Assert.True(r.CampoAlterado(campo));
            r.RestaurarCampo(campo);
            Assert.False(r.CampoAlterado(campo));
        }
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(r, "grupo:PROJETO", TextoRicoMarkdown.Ler("**COTAS**")));
        Assert.True(r.CampoAlterado("grupo:COTAS"));
        r.RestaurarCampo("grupo:COTAS");
        Assert.Equal("PROJETO", r.Pendencias[0].Grupo);

        var fora = GruposDespacho.Titulo("PROJETO");
        r.DefinirGrupoVisivel(fora, false);
        r.DefinirGrupoVisivel(GruposDespacho.Cabecalho, false);
        r.DefinirGrupoVisivel(GruposDespacho.Paragrafo("fechamento"), false);
        var tela = ConteudoDespacho.Previa(info, r, tx, true);
        Assert.True(Assert.Single(tela, p => p.Grupo == "exigencia:a").Oculto);
        Assert.DoesNotContain("01.", Assert.Single(tela, p => p.Grupo == "exigencia:a").Texto);
        Assert.Contains(tela, p => p.Grupo == "exigencia:b" && p.Faltando == null && p.Oculto);
        Assert.Contains(tela, p => p.Faltando == ConteudoDespacho.FaltaExigencia);
        Assert.All(tela.Where(p => p.Grupo == GruposDespacho.Cabecalho), p => Assert.True(p.Oculto));

        r.DefinirGrupoVisivel(fora, true);
        var final = ConteudoDespacho.Previa(info, r, tx);
        Assert.DoesNotContain(final, p => p.Grupo is "cabecalho" or "exigencia:b" or "paragrafo:fechamento");
        Assert.Equal("01. Medir (Art. 2).", Assert.Single(final, p => p.Grupo == "exigencia:a").Texto);
        Assert.Equal("Setor técnico", final[^1].Texto);
        Assert.Equal(EstiloPrevia.Assinatura, final[^1].Estilo);
    }

    [Fact]
    public void Nova_exigencia_entra_depois_da_atual_e_herda_seu_grupo()
    {
        var info = Modelo(TipoDespacho.Correcao);
        var r = ConteudoDespacho.MontarEmBranco(info.Tipo, info, Hoje, "", "");
        var primeira = r.AdicionarExigencia("Primeira", grupo: "PROJETO");
        var antiga = r.AdicionarExigencia("Existente", grupo: "PROJETO");
        var outro = r.AdicionarExigencia("Separada", grupo: "DOCUMENTOS");
        var segunda = r.AdicionarExigencia(depoisDe: primeira);
        var terceira = r.AdicionarExigencia(depoisDe: segunda);
        Assert.Equal(new[] { primeira, segunda, terceira, antiga, outro }, r.Pendencias.Select(p => p.ItemId));
        Assert.All(r.Pendencias.Take(4), p => Assert.Equal("PROJETO", p.Grupo));
        var previa = ConteudoDespacho.Previa(info, r, new TextosFixos(info.Tipo, "", "", []));
        Assert.StartsWith("02.", previa.Single(p => p.Grupo == GruposDespacho.Exigencia(segunda)).Texto);
        Assert.StartsWith("03.", previa.Single(p => p.Grupo == GruposDespacho.Exigencia(terceira)).Texto);
    }

    [Fact]
    public void Aprovacao_edita_cada_lacuna_e_preserva_tabela_e_paragrafos_no_congelamento()
    {
        var info = Modelo(TipoDespacho.Aprovacao);
        var tx = new TextosFixos(info.Tipo, "", "", [new("obra", "Pedido de {intervencao} com {area} m².")]);
        var r = ConteudoDespacho.MontarEmBranco(info.Tipo, info, Hoje, "19/2099", "Requerente A");
        var grupo = GruposDespacho.Paragrafo("obra");
        ParagrafoPrevia Paragrafo() => ConteudoDespacho.Previa(info, r, tx).Single(p => p.Grupo == grupo);
        Assert.Equal(2, Paragrafo().TrechosOuTexto.Count(t => t.Faltando is not null));
        Assert.True(ConteudoDespacho.AplicarEdicao(r, ConteudoDespacho.ChaveArea, "28,00"));
        Assert.True(ConteudoDespacho.AplicarEdicao(r, ConteudoDespacho.ChaveIntervencao, "obra nova e reforma manual"));
        Assert.Equal("Pedido de obra nova e reforma manual com 28,00 m².", Paragrafo().Texto);
        var campo = Paragrafo().TrechosOuTexto.First().Chave!;
        var rico = TextoRicoMarkdown.Ler("**Pedido**\n| A | B |\n| --- | --- |\n| 1 | 2 |\n- Detalhe");
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(r, campo, rico));
        var congelado = r.Congelar(tx);
        var resultado = Assert.Single(congelado.CorpoRico!)!;
        Assert.Contains(resultado.Paragrafos[0].Trechos, t => t.Texto == "Pedido" && t.Negrito);
        Assert.Equal(2, resultado.Paragrafos.Single(p => p.Tabela != null).Tabela!.Count);
        var item = Assert.Single(resultado.Paragrafos, p => p.Lista == ListaRica.Marcadores);
        Assert.Equal("Detalhe obra nova e reforma manual com 28,00 m².", item.Texto);
        r.RestaurarCampo(campo);
        Assert.Null(r.Congelar(tx).CorpoRico);
        r.DefinirGrupoVisivel(grupo, false);
        Assert.DoesNotContain(ConteudoDespacho.Previa(info, r, tx), p => p.Grupo == grupo);
        Assert.True(ConteudoDespacho.Previa(info, r, tx, true).Single(p => p.Grupo == grupo).Oculto);
    }
}
