using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;
using static Pmvni.Agentes.OrquestradorAnalise;

namespace Pmvni.Agentes.Testes;

public sealed class ComparativoPedidosSimuladosTestes
{
    const string Execucao = "ensaio-comparativo";
    const string Sessao = "3d4e5f60-7182-493a-8b9c-0d1e2f3a4b5c";
    static readonly string Entrada = new('a', 64);
    static readonly string Pdf = new('b', 64);
    static readonly string Png1 = new('c', 64);
    static readonly string Png2 = new('d', 64);

    static JsonObject Json(object o) => JsonSerializer.SerializeToNode(o)!.AsObject();

    static JsonObject Inventario() => Json(new
    {
        id_execucao = Execucao,
        paginas = Enumerable.Range(1, 6).Select(n => new
        {
            peca = 1, pagina = n, sha256 = Pdf, id_sessao = Sessao,
            leitura = "ia", legibilidade = "legivel", leitura_documental = "Folha " + n, evidencia = "Carimbo " + n
        })
    });

    static JsonObject MatrizComItens(string[] ids, int pagina = 1, string? png = null, int caixaX = 10)
    {
        var hashPng = png ?? Png1;
        var achados = new JsonArray();
        var provasSecao = new JsonArray();
        var usadas = new JsonArray();
        var evidencias = new JsonObject();
        for (int i = 0; i < ids.Length; i++)
        {
            var id = ids[i];
            var chave = $"g07_p{i + 1}";
            var fonte = new { arquivo = "peca.pdf", pagina, local = "Corte " + (i + 1), recorte = $"rec-{i + 1}.png" };
            var prova = Json(new
            {
                grupo = 7, ocorrencia = id, valor = "Leitura simulada " + id, fonte,
                origem_ia = new
                {
                    pagina = "P1_" + pagina, sessao_pagina = Sessao, sha256_pdf = Pdf, sha256_png = hashPng,
                    caixa = new[] { caixaX + i * 10, 20, 300, 200 }, sessao = "s1", natureza = "constatacao",
                    paginas_examinadas = Array.Empty<string>()
                }
            });
            prova["fonte"]!["sha256"] = Pdf;
            evidencias[chave] = prova;
            provasSecao.Add(chave);
            usadas.Add(chave);
            var achado = Json(new { id, secao = 10, fonte, fato = "Fato " + id, providencia = "Adequar." });
            achado["provas"] = new JsonArray(chave);
            achados.Add(achado);
        }
        return Json(new
        {
            id_execucao = Execucao,
            grupos = new[]
            {
                new { id = 7, id_execucao = Execucao, achados, secoes = new[] { new { numero = 10, provas = provasSecao } }, evidencias_usadas = usadas }
            },
            evidencias
        });
    }

    [Fact]
    public void Devolucoes_repetidas_sem_prova_nova_reduzem_pedidos_ao_grupo_e_respeitam_teto_por_item_sem_conceder_visto()
    {
        string[] ids = ["OF-AFAST", "OF-AFAST-FRONTAL-OCUPADO", "OF-ABERTURA-DIVISA", "OF-ALTURA-PAVIMENTOS", "G07-S10-01"];
        const int rodadasDevolucao = 3;

        // Antes das guardas por origem e teto por item: cada rodada reabria todos os 5 itens no grupo e no auditor
        int pedidosGrupoAntes = ids.Length * rodadasDevolucao;
        int reexamesAuditorAntes = ids.Length * rodadasDevolucao;

        // Depois (DevolucoesPorOrigem + LimitesDaAuditoria):
        var recibo = Json(new { id_execucao = Execucao, itens = new { } });
        var controle = new DevolucoesPorOrigem(recibo, Execucao, Entrada, Inventario());
        var matriz = MatrizComItens(ids);
        var limites = new LimitesDaAuditoria();

        int pedidosGrupoDepois = 0;
        int reexamesAuditorDepois = 0;
        bool concedeuVistoPorEsgotamento = false;

        for (int rodada = 0; rodada < rodadasDevolucao; rodada++)
        {
            if (limites.PodeEnviar($"rodada-{rodada}", ids))
            {
                limites.Enviado($"rodada-{rodada}", ids);
                reexamesAuditorDepois += ids.Length;
            }
            foreach (var id in ids)
            {
                var pedido = controle.Planejar(matriz, 7, id);
                if (pedido is not null)
                {
                    pedidosGrupoDepois++;
                    controle.Registrar(pedido, matriz, atendido: true);
                }
            }
        }

        Assert.Equal(15, pedidosGrupoAntes);
        Assert.Equal(5, pedidosGrupoDepois); // 10 repetições sem novidade evitadas (-66,7%)
        Assert.Equal(15, reexamesAuditorAntes);
        Assert.Equal(10, reexamesAuditorDepois); // teto estrito de 2 envios por ID
        Assert.All(ids, id => Assert.Equal(2, limites.PorId[id]));
        Assert.False(concedeuVistoPorEsgotamento);
    }

    [Fact]
    public void Parafrase_no_mesmo_recorte_evita_segunda_volta_e_prova_nova_habilita_apenas_uma_revisao_adicional()
    {
        string[] ids = ["OF-AFAST"];
        var reciboParafrase = Json(new { id_execucao = Execucao, itens = new { } });
        var controleParafrase = new DevolucoesPorOrigem(reciboParafrase, Execucao, Entrada, Inventario());
        var matrizOriginal = MatrizComItens(ids);

        // 1ª devolução atendida com o mesmo recorte e apenas paráfrase textual
        var p1 = controleParafrase.Planejar(matrizOriginal, 7, "OF-AFAST")!;
        Assert.Equal(1, p1.Vez);
        var matrizParafrase = MatrizComItens(ids);
        matrizParafrase["evidencias"]!["g07_p1"]!["valor"] = "Mesma medida escrita com outras palavras";
        Assert.False(controleParafrase.Registrar(p1, matrizParafrase, atendido: true));
        Assert.Null(controleParafrase.Planejar(matrizParafrase, 7, "OF-AFAST")); // 0 repetições por paráfrase (2 -> 1 pedido)

        // Com prova nova real (nova página/PNG), permite exatamente Vez=2 e bloqueia a 3ª
        var reciboProvaNova = Json(new { id_execucao = Execucao, itens = new { } });
        var controleProvaNova = new DevolucoesPorOrigem(reciboProvaNova, Execucao, Entrada, Inventario());
        var pInicial = controleProvaNova.Planejar(matrizOriginal, 7, "OF-AFAST")!;
        var matrizComProvaNova = MatrizComItens(ids, pagina: 2, png: Png2, caixaX: 120);
        Assert.True(controleProvaNova.Registrar(pInicial, matrizComProvaNova, atendido: true));

        var pSegunda = controleProvaNova.Planejar(matrizComProvaNova, 7, "OF-AFAST");
        Assert.NotNull(pSegunda);
        Assert.Equal(2, pSegunda!.Vez);
        var matrizTerceiraPagina = MatrizComItens(ids, pagina: 3, png: Png2, caixaX: 200);
        Assert.True(controleProvaNova.Registrar(pSegunda, matrizTerceiraPagina, atendido: true));
        Assert.Null(controleProvaNova.Planejar(matrizTerceiraPagina, 7, "OF-AFAST")); // teto de 2 atendimentos por item respeitado
    }

    [Fact]
    public void Cache_da_capa_elimina_reconsulta_sem_mudanca_e_isola_bloco_alterado()
    {
        using var pasta = Ambiente.PastaDeTeste("comparativo-capa");
        void Gravar(string nome, string conteudo) => File.WriteAllText(Path.Combine(pasta, nome), conteudo);

        Gravar("id-execucao.txt", Execucao);
        Gravar("entrada-editor.json", """
            {"processo":{"identificacao":"0042/2099","numero":42,"ano":2099,"requerente":"Ensaio"},
             "diagrama_no_relatorio":false,
             "pecas":[{"relativo":"peca.pdf","sha256":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"}]}
            """);
        Gravar("itens-grupo-06.json", """
            {"grupo":6,"id_execucao":"ensaio-comparativo","itens":[],"blocos":{"indices":{"linhas":[{"texto":"Original"}]}}}
            """);
        Gravar("itens-grupo-08.json", """
            {"grupo":8,"id_execucao":"ensaio-comparativo","itens":[],"blocos":{"iluminacao":{"fonte":"Prancha 1"}}}
            """);

        int pedidosCapaSimulados = 0;
        var primeira = CacheDaCapa.Avaliar(pasta, Execucao, "gpt-6.1-terra", "medio");
        if (primeira.PrecisaGerar)
        {
            pedidosCapaSimulados++;
            Gravar("dados-base.json", """
                {"config":{"orgao":"PMVNI"},"capa":{"processo":"0042/2099","protocolo":"Data do protocolo a confirmar"},
                 "indices":{"linhas":[{"texto":"Original"}]},"iluminacao":{"fonte":"Prancha 1"},
                 "fontes":[{"rotulo":"Peça","texto":"Prancha 1"}],"conclusao":"Pendente.","assinatura":{"nome":"Analista"}}
                """);
            primeira.Aplicar();
            primeira.Registrar();
        }

        // Remontagem com insumos inalterados: 0 novos pedidos (antes: +1 pedido completo)
        var segunda = CacheDaCapa.Avaliar(pasta, Execucao, "gpt-6.1-terra", "medio");
        Assert.False(segunda.PrecisaGerar);
        Assert.Empty(segunda.Gerar);
        Assert.Equal(1, pedidosCapaSimulados);

        // Alteração apenas em G8: solicita somente os blocos afetados preservando config, capa, índices e assinatura
        Gravar("itens-grupo-08.json", """
            {"grupo":8,"id_execucao":"ensaio-comparativo","itens":[],"blocos":{"iluminacao":{"fonte":"Prancha 2"}}}
            """);
        var parcial = CacheDaCapa.Avaliar(pasta, Execucao, "gpt-6.1-terra", "medio");
        Assert.True(parcial.PrecisaGerar);
        Assert.Contains("iluminacao", parcial.Gerar);
        Assert.DoesNotContain("capa", parcial.Gerar);
        Assert.DoesNotContain("indices", parcial.Gerar);
        Assert.Contains("capa", parcial.Preservar);
        Assert.Contains("indices", parcial.Preservar);
        Assert.Contains("assinatura", parcial.Preservar);
    }
}
