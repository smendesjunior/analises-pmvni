using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

/// <summary>2026-12-07: a IA resume o despacho montado a partir do relatório (<see cref="IaDespacho.PromptResumo"/>); o pedido leva só as
/// pendências incluídas, e a resposta inválida ou vazia não apaga nada (fica o despacho determinístico).</summary>
public sealed class ResumoIaTestes
{
    static readonly EtapaDespacho Etapa = new("DESPACHO 03 - 2099-03-10", "DESPACHO 03 - 2099-03-10", 3, new DateOnly(2099, 3, 10), true);

    static RascunhoDespacho Rascunho()
    {
        var c = RelatorioFicticio.Curto();
        return ConteudoDespacho.Montar(TipoDespacho.Correcao, c.Projeto, ConteudoDespachoTestes.Info(TipoDespacho.Correcao), Etapa);
    }

    [Fact]
    public void prompt_do_resumo_tem_as_regras_e_so_as_pendencias_incluidas()
    {
        var r = Rascunho();
        Assert.True(r.Pendencias.Count >= 2);
        var fora = r.Pendencias[0];
        r.Marcar(fora.ItemId, false);
        var prompt = IaDespacho.PromptResumo(r);

        Assert.Contains("RESUMIDA", prompt, StringComparison.Ordinal);
        Assert.Contains("imperativo institucional", prompt, StringComparison.Ordinal);
        Assert.Contains("Agrupe as exigências por assunto", prompt, StringComparison.Ordinal);
        Assert.Contains("Nunca invente lei", prompt, StringComparison.Ordinal);
        Assert.Contains("APENAS um resumo do relatório", prompt, StringComparison.Ordinal);
        Assert.Contains("sem transcrever nem explicar", prompt, StringComparison.Ordinal);
        Assert.Contains("nem itens que atendem", prompt, StringComparison.Ordinal);
        Assert.Contains("Não repita o texto técnico", prompt, StringComparison.Ordinal);
        Assert.Contains("\"exigencias\"", prompt, StringComparison.Ordinal);
        foreach (var p in r.Pendencias.Where(p => p.Incluida)) Assert.Contains(p.Texto, prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(fora.Texto, prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void resposta_resumida_troca_as_exigencias_e_a_invalida_ou_vazia_nao_apaga_nada()
    {
        var r = Rascunho();
        var ids = r.Pendencias.Select(p => p.ItemId).ToList();
        var temFundamento = r.Pendencias.Any(p => p.Fundamento.Length > 0);

        // Inválida (sem a lista) e vazia: null, e nada muda no rascunho.
        Assert.Null(IaDespacho.LerResumo("Não consegui.", r));
        Assert.Null(IaDespacho.LerResumo("""{"exigencias": []}""", r));
        Assert.Null(IaDespacho.LerResumo("""{"exigencias": [{"grupo": "X", "texto": "   "}]}""", r));
        Assert.Null(IaDespacho.LerResumo("""{"exigencias": [{"texto":"Primeira exigência."},{"texto":4}]}""", r));
        Assert.Null(IaDespacho.Ler("""{"exigencias": [{"texto":"Primeira exigência."},null]}"""));
        Assert.Equal(ids, r.Pendencias.Select(p => p.ItemId));

        var novas = IaDespacho.LerResumo("""
            Segue:
            ```json
            {"exigencias": [
              {"grupo": "titularidade e documentação", "texto": "Apresentar a matrícula atualizada do imóvel.", "fundamento": "LC 70/1990, art. 12"},
              {"grupo": "Índices urbanísticos", "texto": "Corrigir o quadro de áreas.", "fundamento": ""}
            ]}
            ```
            """, r)!;
        Assert.Equal(2, novas.Count);
        Assert.Equal("TITULARIDADE E DOCUMENTAÇÃO", novas[0].Grupo);
        Assert.Equal("ÍNDICES URBANÍSTICOS", novas[1].Grupo);
        // Fundamento só se algum item incluído tinha fundamento (senão foi inventado).
        Assert.Equal(temFundamento ? "LC 70/1990, art. 12" : "", novas[0].Fundamento);

        r.SubstituirExigencias(novas);
        r.DefinirResumoIa(true);
        Assert.Equal(["Apresentar a matrícula atualizada do imóvel.", "Corrigir o quadro de áreas."], r.Pendencias.Where(p => p.Incluida).Select(p => p.Texto));
        Assert.Equal(ids.Order(), r.ItensSubstituidos.Order());
        Assert.StartsWith(ids.Count + " itens pendentes do relatório viraram 2 exigências em 2 assuntos.", FluxoNovoDespacho.Resumido(r, ids.Count), StringComparison.Ordinal);
    }
}
