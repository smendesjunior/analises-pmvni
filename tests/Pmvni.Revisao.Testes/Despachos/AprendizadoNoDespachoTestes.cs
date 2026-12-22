using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

/// <summary>2026-12-21 (aprendizado do analista): quais itens do relatório viraram exigência no despacho emitido. O rascunho distingue a
/// exigência que a IA reescreveu (segue no despacho) da que o analista excluiu da folha (não segue).</summary>
public sealed class AprendizadoNoDespachoTestes
{
    static readonly DateOnly Hoje = new(2099, 3, 10);
    static readonly EtapaDespacho Etapa = new("DESPACHO 03 - 2099-03-10", "DESPACHO 03 - 2099-03-10", 3, Hoje, true);

    static RascunhoDespacho Correcao(Projeto p) =>
        ConteudoDespacho.Montar(TipoDespacho.Correcao, p, ConteudoDespachoTestes.Info(TipoDespacho.Correcao), Etapa);

    /// <summary>O curto do corpus com mais dois itens pendentes: cinco itens, quatro exigências.</summary>
    static SessaoRevisao Sessao()
    {
        var d = JsonFiel.Ler(RelatorioFicticio.CurtoJson());
        var itens = d["itens"]!.AsArray();
        foreach (var titulo in new[] { "Item de teste 004: vaga de garagem", "Item de teste 005: altura da edificação" })
        {
            var o = (JsonObject)itens[2]!.DeepClone();
            o["titulo"] = titulo;
            itens.Add(o);
        }
        var c = Importador.Importar(JsonFiel.Escrever(d), Ambiente.Corpus("curto.json"), Pmvni.Composicao.ModeloOficial.Carregar(), Ambiente.Contexto());
        return new SessaoRevisao(c.Projeto, c.Historico, Ambiente.Contexto());
    }

    [Fact]
    public void exigencia_reescrita_pela_ia_segue_no_despacho_e_a_excluida_ou_desmarcada_nao()
    {
        var s = Sessao();
        var r = Correcao(s.Projeto);
        var ids = r.Pendencias.Select(p => p.ItemId).ToList();
        Assert.Equal(4, ids.Count);
        Assert.Equal(ids.Order(), VereditoDoAnalista.DoRascunho(r).Itens.Order());   // todas marcadas e ligadas aos itens
        Assert.Equal("Correcao", VereditoDoAnalista.DoRascunho(r).Tipo);

        r.Marcar(ids[0], false);                 // desmarcada: fica ligada ao item, mas fora do despacho
        r.ExcluirExigencia(ids[1]);              // excluída da folha pelo analista
        var manual = r.AdicionarExigencia("Escrita à mão.");
        Assert.Equal([ids[1]], r.ExigenciasExcluidas);
        var antes = r.Salvar();
        r.SubstituirExigencias([("GERAL", "Corrigir os dois pontos apontados.", "LC 70/1990")]);   // a IA resume as incluídas (ids[2] e ids[3])
        r.DefinirResumoIa(true);

        var exigencias = VereditoDoAnalista.DoRascunho(r);
        Assert.Equal(new[] { ids[2], ids[3] }.Order(), exigencias.Itens.Order());
        Assert.DoesNotContain(manual, exigencias.Itens);

        // O rascunho guardado em disco e a recuperação mantêm a distinção.
        var estado = r.Salvar();
        var volta = RascunhoDespacho.Estado.DeJson(JsonNode.Parse(estado.ParaJson().ToJsonString())!.AsObject());
        Assert.True(volta.Igual(estado));
        var recuperado = ConteudoDespacho.MontarEmBranco(TipoDespacho.Correcao, ConteudoDespachoTestes.Info(TipoDespacho.Correcao), Etapa.Data, "", "");
        recuperado.Restaurar(volta);
        Assert.Equal([ids[1]], recuperado.ExigenciasExcluidas);
        Assert.Equal(exigencias.Itens.Order(), VereditoDoAnalista.DoRascunho(recuperado).Itens.Order());

        // Remontado a partir do relatório (troca de etapa): continua valendo.
        var remontado = Correcao(s.Projeto);
        remontado.CopiarResumoIa(r);
        Assert.Equal([ids[1]], remontado.ExigenciasExcluidas);
        Assert.DoesNotContain(ids[1], VereditoDoAnalista.DoRascunho(remontado).Itens);

        // Rascunho gravado antes desta versão (sem a lista): lê como nenhuma excluída.
        var antigo = estado.ParaJson();
        antigo.Remove("excluidas");
        Assert.False(RascunhoDespacho.Estado.DeJson(antigo).Igual(estado));
        var lido = ConteudoDespacho.MontarEmBranco(TipoDespacho.Correcao, ConteudoDespachoTestes.Info(TipoDespacho.Correcao), Etapa.Data, "", "");
        lido.Restaurar(RascunhoDespacho.Estado.DeJson(antigo));
        Assert.Empty(lido.ExigenciasExcluidas);

        // Desfazer a exclusão: a exigência volta e deixa de constar como excluída.
        r.Restaurar(antes);
        Assert.Equal([ids[1]], r.ExigenciasExcluidas);   // "antes" é a foto de depois da exclusão
        var s2 = Sessao();
        var r2 = Correcao(s2.Projeto);
        var foto = r2.Salvar();
        var primeiro = r2.Pendencias[0].ItemId;
        r2.ExcluirExigencia(primeiro);
        Assert.False(r2.Salvar().Igual(foto));
        r2.Restaurar(foto);
        Assert.Empty(r2.ExigenciasExcluidas);
        Assert.Contains(primeiro, VereditoDoAnalista.DoRascunho(r2).Itens);
    }

    [Fact]
    public void veredito_da_emissao_usa_as_exigencias_do_rascunho()
    {
        var s = Sessao();
        var r = Correcao(s.Projeto);
        var ids = r.Pendencias.Select(p => p.ItemId).ToList();
        r.ExcluirExigencia(ids[3]);
        r.SubstituirExigencias([("GERAL", "Resumo das exigências.", "")]);

        var v = VereditoDoAnalista.Calcular(s.Projeto, s.HistoricoCompleto, new string('a', 64), null, new DateTimeOffset(2099, 3, 10, 12, 0, 0, TimeSpan.Zero),
            null, VereditoDoAnalista.DoRascunho(r));

        // O item 1 atende (não é exigência); os itens 2, 3 e 4 foram resumidos pela IA; o 5 teve a exigência excluída.
        Assert.Equal([false, true, true, true, false], v.Itens.Select(i => i.NoDespacho));
        Assert.Equal(VereditoDoRelatorio.DoDespacho, v.Origem);
        Assert.Equal("Correcao", v.Despacho!.Tipo);
        Assert.False(v.TemEdicao);   // levar ao despacho não é editar o relatório
    }
}
