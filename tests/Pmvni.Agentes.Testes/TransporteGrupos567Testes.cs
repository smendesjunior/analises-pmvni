using System.Net;
using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Pmvni.Revisao;
using Xunit;
using Formulario = Pmvni.Agentes.OrquestradorAnalise.FormularioPorSecao;

namespace Pmvni.Agentes.Testes;

public sealed class TransporteGrupos567Testes
{
    const string Execucao = "ensaio-g567";
    const string Sessao = "9b7c4a12-3310-4f2e-9a81-52c0d11ef045";
    const string PecaProposta = "peca-proposta-comercial.pdf";
    const string PecaAnterior = "peca-anterior-2012.pdf";
    static readonly string HashProposta = new('a', 64);
    static readonly string HashAnterior = new('b', 64);
    static readonly string HashPngImplantacao = new('c', 64);
    static readonly string HashPngCortes = new('d', 64);
    static readonly string HashPngAnterior = new('e', 64);

    static JsonArray CatalogoG567() => JsonNode.Parse("""
        [
          {"id":"OF-SITUACAO","grupo_dono":5,"secoes":[6],"titulo":"Planta de situação e cotas de divisas","roteiro":"Confira norte, escala e divisas."},
          {"id":"OF-COTAS","grupo_dono":5,"secoes":[7],"titulo":"Cotas encadeadas, cortes e fachadas","roteiro":"Some parciais e confronte com a cota geral."},
          {"id":"OF-COMPATIBILIZACAO","grupo_dono":5,"secoes":[25],"titulo":"Compatibilização entre plantas, cortes, fachadas e cobertura","roteiro":"Confronte plantas, Corte AA, Corte BB e cobertura."},
          {"id":"OF-QUADRO-AREAS","grupo_dono":6,"secoes":[8],"titulo":"Quadro de áreas","roteiro":"Some áreas por pavimento e intervenções."},
          {"id":"OF-PERMEABILIDADE","grupo_dono":6,"secoes":[9],"titulo":"Taxa de permeabilidade","roteiro":"Confronte mancha permeável e quadro."},
          {"id":"OF-TO-CA","grupo_dono":6,"secoes":[9],"titulo":"Taxa de ocupação e coeficiente de aproveitamento","roteiro":"Recalcule TO e CA."},
          {"id":"OF-AFAST","grupo_dono":7,"secoes":[10],"titulo":"Afastamentos de frente, fundos e laterais","roteiro":"Confira afastamentos em cada pavimento."},
          {"id":"OF-AFAST-FRONTAL-OCUPADO","grupo_dono":7,"secoes":[10],"titulo":"Elementos no afastamento frontal","roteiro":"Verifique avanços e rampas na faixa frontal."},
          {"id":"OF-ABERTURA-DIVISA","grupo_dono":7,"secoes":[10],"titulo":"Aberturas próximas às divisas","roteiro":"Meça vãos laterais, posteriores e reentrâncias."},
          {"id":"OF-ALTURA-PAVIMENTOS","grupo_dono":7,"secoes":[11],"titulo":"Altura, níveis e contagem de pavimentos","roteiro":"Confronte níveis da testada e cadeias verticais nos cortes AA e BB."}
        ]
        """)!.AsArray();

    static JsonObject Prova(string tema, string arquivo, int numeroPeca, int pagina, string versao,
        string classe, string local, string valor, string recorte = "", string? hashPng = null)
    {
        var shaPdf = numeroPeca == 1 ? HashProposta : HashAnterior;
        var origem = new JsonObject
        {
            ["pagina"] = $"P{numeroPeca}_{pagina}",
            ["versao"] = versao,
            ["classe"] = classe,
            ["natureza"] = "constatacao",
            ["paginas_examinadas"] = new JsonArray(),
            ["sessao"] = Sessao,
            ["sessao_pagina"] = Sessao,
            ["sha256_pdf"] = shaPdf
        };
        if (!string.IsNullOrEmpty(recorte) && hashPng is not null)
        {
            origem["sha256_png"] = hashPng;
            origem["caixa"] = new JsonArray(50, 60, 420, 320);
        }
        return new JsonObject
        {
            [tema.StartsWith("OF-", StringComparison.Ordinal) ? "ocorrencia" : "tema_secao"] = tema,
            ["tipo"] = "documental",
            ["valor"] = valor,
            ["fonte"] = new JsonObject
            {
                ["arquivo"] = arquivo,
                ["pagina"] = pagina,
                ["local"] = local,
                ["recorte"] = recorte
            },
            ["origem_ia"] = origem
        };
    }

    static JsonObject ItemSecao(string id, int secao, string situacao, string titulo, string fato,
        string criterio, string evidencia, string verificacao, string providencia, string baseLegal,
        string referencia, string conferir, string fonteCurta, params string[] provasCurtas)
    {
        var o = new JsonObject
        {
            ["id"] = id,
            ["secao"] = secao,
            ["titulo"] = titulo,
            ["situacao"] = situacao,
            ["criterio"] = criterio,
            ["fato"] = fato,
            ["evidencia"] = evidencia,
            ["providencia"] = providencia,
            ["verificacao"] = verificacao,
            ["conferir"] = conferir,
            ["base_legal"] = baseLegal,
            ["referencia"] = referencia,
            ["fonte"] = fonteCurta
        };
        if (provasCurtas.Length > 0)
            o["provas"] = new JsonArray(provasCurtas.Select(p => (JsonNode)p).ToArray());
        return o;
    }

    static (JsonObject Inventario, JsonArray Pecas) InventarioBase()
    {
        var paginas = new JsonArray(
            new JsonObject { ["peca"] = 1, ["pagina"] = 1, ["leitura"] = "ia", ["sha256"] = HashProposta, ["categoria"] = "projetos" },
            new JsonObject { ["peca"] = 1, ["pagina"] = 2, ["leitura"] = "ia", ["sha256"] = HashProposta, ["categoria"] = "projetos" },
            new JsonObject { ["peca"] = 5, ["pagina"] = 8, ["leitura"] = "ia", ["sha256"] = HashAnterior, ["categoria"] = "projetos" }
        );
        // Ajuste numero_peca consistente com a posição (peças 1 e 2 no inventário enxuto de 2 anexos: P1 = proposta, P2 = anterior 2012)
        paginas[2]!["peca"] = 2;
        var inv = new JsonObject { ["id_execucao"] = Execucao, ["paginas"] = paginas };
        var pecas = new JsonArray(
            new JsonObject { ["peca"] = PecaProposta, ["numero_peca"] = 1, ["pagina"] = 1, ["sha256"] = HashProposta, ["vistas"] = new JsonArray(), ["quadros"] = new JsonArray(), ["prancha"] = "Prancha 01/02 Proposta" },
            new JsonObject { ["peca"] = PecaProposta, ["numero_peca"] = 1, ["pagina"] = 2, ["sha256"] = HashProposta, ["vistas"] = new JsonArray(), ["quadros"] = new JsonArray(), ["prancha"] = "Prancha 02/02 Cortes AA e BB" },
            new JsonObject { ["peca"] = PecaAnterior, ["numero_peca"] = 2, ["pagina"] = 8, ["sha256"] = HashAnterior, ["vistas"] = new JsonArray(), ["quadros"] = new JsonArray(), ["prancha"] = "Prancha Residencial Aprovada 03/2012" }
        );
        return (inv, pecas);
    }

    static JsonObject RoteiroDoGrupo(int grupo, int[] secoes, bool incluirIndices = false)
    {
        var arr = new JsonArray(secoes.Select(n => (JsonNode)new JsonObject { ["numero"] = n }).ToArray());
        var blocos = new JsonObject();
        if (incluirIndices) blocos["indices"] = new JsonObject();
        return new JsonObject
        {
            ["id_execucao"] = Execucao,
            ["arquivos"] = new JsonObject
            {
                [$"grupo-{grupo:00}.json"] = new JsonObject { ["id_execucao"] = Execucao, ["id"] = grupo, ["secoes"] = arr },
                [$"itens-grupo-{grupo:00}.json"] = new JsonObject { ["id_execucao"] = Execucao, ["grupo"] = grupo, ["blocos"] = blocos }
            }
        };
    }

    [Fact]
    public async Task Preserva_dados_e_ressalvas_de_G5_G6_e_G7_da_resposta_gravada_ate_matriz_itens_tabela_e_pacote()
    {
        var catalogo = CatalogoG567();
        var (inventario, pecas) = InventarioBase();

        // ---------------- GRUPO 5 (Seções 6, 7 e 25) ----------------
        var provasG5 = new JsonObject
        {
            ["g05_a_sit_prop"] = Prova("OF-SITUACAO", PecaProposta, 1, 1, "proposta", "implantacao",
                "Implantação e situação · escala 1:200",
                "Lote 13, vizinhos lotes 12 e 14, testada 12,00 m para Rua 1, divisas laterais 7,45 + 14,55 + 3,00 = 25,00 m, escala numérica 1:200 sem escala gráfica.",
                @"C:\cache-ensaio\recorte-imp.png", HashPngImplantacao),
            ["g05_b_sit_ant"] = Prova("OF-SITUACAO", PecaAnterior, 2, 8, "anterior", "situacao",
                "Situação residencial anterior de 03/2012",
                "Peça anterior aprovada em 03/2012 indica lote 13 com 12,00 x 25,00 m, sem confirmar norte magnético da proposta atual."),
            ["g05_c_cotas_prop"] = Prova("OF-COTAS", PecaProposta, 1, 2, "proposta", "corte",
                "Planta do térreo (1:100) e Cortes AA e BB (1:100)",
                "Extremos frontais 0,25 + 11,50 + 0,25 = 12,00 m; Corte AA vertical 1,00 + 1,10 + 0,70 = 2,80 m; Corte BB vertical 2,65 + 2,95 = 5,60 m; quadro básico de esquadrias J1 1,50x1,10, J2 2,00x0,60, P1 0,90x2,10.",
                @"C:\cache-ensaio\recorte-cortes.png", HashPngCortes),
            ["g05_d_comp_prop"] = Prova("OF-COMPATIBILIZACAO", PecaProposta, 1, 2, "proposta", "corte",
                "Confronto Planta do Térreo x Corte AA x Corte BB",
                "Na proposta comercial, Corte AA e Corte BB interrompem a representação acima da laje +4,05 m do 2º pavimento."),
            ["g05_e_comp_ant"] = Prova("OF-COMPATIBILIZACAO", PecaAnterior, 2, 8, "anterior", "corte",
                "Prancha residencial anterior 03/2012 · cobertura e cortes AA/BB",
                "Na peça anterior de 03/2012 há 2,80 m adicionais até a laje de cobertura (+6,85 m), ausentes nos cortes da proposta.",
                @"C:\cache-ensaio\recorte-ant2012.png", HashPngAnterior)
        };

        int[] secoesG5 = [6, 7, 25];
        var respG5 = new Dictionary<int, JsonObject>();

        var f6 = new Formulario(5, 6, secoesG5, catalogo, provasG5, respG5);
        Assert.Contains("proposta implantacao", f6.Fontes);
        Assert.Contains("anterior situacao", f6.Fontes);
        respG5[6] = f6.Decodificar(new JsonObject
        {
            ["por_secao"] = new JsonObject
            {
                ["6"] = new JsonObject
                {
                    ["numero"] = 6, ["exame"] = "com_lacunas", ["estado"] = "ANALISADO",
                    ["evidencia"] = "Peça 1, p. 1 (proposta, escala 1:200) confrontada com Peça 2, p. 8 (anterior 03/2012).",
                    ["lacunas"] = new JsonArray("Implantação proposta sem escala gráfica identificável e sem indicação expressa do norte magnético."),
                    ["provas"] = new JsonArray("E1", "E2")
                }
            },
            ["por_ocorrencia"] = new JsonObject
            {
                ["OF-SITUACAO"] = ItemSecao("OF-SITUACAO", 6, "NAO_COMPROVADO",
                    "Planta de situação, escala e cotas de divisas",
                    "Lote 13, confrontantes lotes 12 e 14, testada 12,00 m na Rua 1 e divisas laterais 7,45 + 14,55 + 3,00 = 25,00 m em escala 1:200, sem escala gráfica.",
                    "LC 70/1990, art. 10, I e § 1º.",
                    "Peça 1, p. 1 (proposta comercial) e Peça 2, p. 8 (prancha residencial anterior de 03/2012).",
                    "A implantação proposta cota testada de 12,00 m e divisas laterais de 25,00 m (7,45 + 14,55 + 3,00 m) para o lote 13 entre os lotes 12 e 14, em escala numérica 1:200, mas omite escala gráfica e confirmação do norte magnético; a peça anterior de 03/2012 não supre a prancha atual.",
                    "Incluir escala gráfica, norte magnético e cotas completas das quatro divisas conforme matrícula.",
                    "LC 70/1990, art. 10, I e § 1º",
                    "Peça 1, p. 1 (implantação 1:200) e Peça 2, p. 8 (03/2012)",
                    "Manter ressalva até confrontar divisas com certidão de matrícula atualizada.",
                    "E1", "E1", "E2")
            },
            ["conclusoes"] = new JsonArray()
        });

        var f7 = new Formulario(5, 7, secoesG5, catalogo, provasG5, respG5);
        respG5[7] = f7.Decodificar(new JsonObject
        {
            ["por_secao"] = new JsonObject
            {
                ["7"] = new JsonObject
                {
                    ["numero"] = 7, ["exame"] = "com_lacunas", ["estado"] = "ANALISADO",
                    ["evidencia"] = "Cadeias horizontais do térreo (1:100) e verticais dos Cortes AA e BB na Peça 1, p. 1 e p. 2.",
                    ["lacunas"] = new JsonArray("Cotas verticais superiores acima do 2º pavimento interrompidas nos Cortes AA e BB."),
                    ["provas"] = new JsonArray("E1")
                }
            },
            ["por_ocorrencia"] = new JsonObject
            {
                ["OF-COTAS"] = ItemSecao("OF-COTAS", 7, "DIVERGENCIA_INTERNA",
                    "Cotas encadeadas, extremos e Cortes AA e BB",
                    "Extremos da largura 0,25 + 11,50 + 0,25 = 12,00 m; Corte AA 1,00 + 1,10 + 0,70 = 2,80 m; Corte BB 2,65 + 2,95 = 5,60 m com interrupção superior.",
                    "LC 70/1990, art. 10, II, III e V.",
                    "Peça 1, p. 1 e p. 2 (Planta do Térreo em 1:100, Corte AA e Corte BB).",
                    "Na Planta do Térreo (escala 1:100), as cadeias entre extremos das divisas fecham 0,25 + 11,50 + 0,25 = 12,00 m na testada e 7,45 + 14,55 + 3,00 = 25,00 m na profundidade; no Corte AA a cadeia vertical soma 1,00 + 1,10 + 0,70 = 2,80 m e no Corte BB soma 2,65 + 2,95 = 5,60 m do subsolo ao 2º pavimento, interrompendo o trecho superior.",
                    "Completar as cadeias verticais encadeadas nos Cortes AA e BB até a cobertura.",
                    "LC 70/1990, art. 10, II, III e V",
                    "Peça 1, p. 1 e p. 2 (Térreo 1:100, Corte AA e Corte BB)",
                    "Conferir fechamento vertical da cobertura após complementação dos Cortes AA e BB.",
                    "E1", "E1")
            },
            ["conclusoes"] = new JsonArray()
        });

        var f25 = new Formulario(5, 25, secoesG5, catalogo, provasG5, respG5);
        respG5[25] = f25.Decodificar(new JsonObject
        {
            ["por_secao"] = new JsonObject
            {
                ["25"] = new JsonObject
                {
                    ["numero"] = 25, ["exame"] = "com_lacunas", ["estado"] = "ANALISADO",
                    ["evidencia"] = "Confronto entre proposta comercial (Peça 1, p. 2) e prancha residencial anterior de 03/2012 (Peça 2, p. 8).",
                    ["lacunas"] = new JsonArray("Planta de cobertura própria da proposta comercial ausente; cobertura vista apenas na peça anterior de 03/2012."),
                    ["provas"] = new JsonArray("E1", "E2")
                }
            },
            ["por_ocorrencia"] = new JsonObject
            {
                ["OF-COMPATIBILIZACAO"] = ItemSecao("OF-COMPATIBILIZACAO", 25, "NAO_ATENDE",
                    "Compatibilização entre plantas, Corte AA, Corte BB e cobertura",
                    "Proposta comercial omite cobertura e interrompe Corte AA e Corte BB em +4,05 m, enquanto a peça residencial anterior de 03/2012 vai até +6,85 m.",
                    "LC 70/1990, art. 10.",
                    "Peça 1, p. 2 (proposta comercial) versus Peça 2, p. 8 (projeto residencial anterior de 03/2012).",
                    "Distinção obrigatória entre versões: a proposta comercial atual (Peça 1, p. 1–2) representa subsolo, térreo comercial e projeção do 2º pavimento com Cortes AA e BB truncados em +4,05 m, ao passo que a peça anterior aprovada em 03/2012 (Peça 2, p. 8, uso residencial) traz cobertura e cota +6,85 m.",
                    "Compatibilizar plantas, Corte AA, Corte BB, fachada e planta de cobertura na própria proposta atual.",
                    "LC 70/1990, art. 10",
                    "Peça 1, p. 2 (proposta) e Peça 2, p. 8 (anterior 03/2012)",
                    "",
                    "E1", "E1", "E2")
            },
            ["conclusoes"] = new JsonArray()
        });

        var saidaSinteseG5 = JsonNode.Parse("""
            {
              "pranchas": [
                {
                  "peca": "P1",
                  "pagina": 1,
                  "vistas": [
                    {
                      "nome": "Implantação (escala 1:200) e Planta do Térreo Comercial (escala 1:100)",
                      "recorte": "R1",
                      "cotas": ["12,00", "25,00", "7,45", "14,55", "3,00", "0,25", "11,50", "0,25"],
                      "niveis": ["0,00", "+1,00", "+1,25", "-1,55"],
                      "areas": ["Loja 96,17 m²", "Hall 18,30 m²", "Copa 7,72 m²", "Subtotal 122,19 m²", "Rampa 22,80 m²", "Permeável 85,67 m²"],
                      "rotulos": ["Lote 13", "Vizinhos 12 e 14", "Rua 1", "Subsolo", "Térreo"]
                    }
                  ],
                  "quadros": {
                    "areas": ["Subsolo: 179,02 m²", "Térreo: 140,23 m²", "2º pavimento: 168,20 m²", "Total: 487,45 m²"],
                    "esquadrias": ["J1: 1,50 x 1,10 m (3 un., loja)", "J2: 2,00 x 0,60 m (banheiro)", "P1: 0,90 x 2,10 m (acesso)"]
                  },
                  "lacunas": ["Sem escala gráfica na implantação 1:200."]
                },
                {
                  "peca": "P1",
                  "pagina": 2,
                  "vistas": [
                    {
                      "nome": "Corte AA e Corte BB (proposta comercial, escala 1:100)",
                      "recorte": "R2",
                      "cotas": ["1,00", "1,10", "0,70", "2,80", "2,65", "2,95", "5,60"],
                      "niveis": ["-1,55", "+1,25", "+4,05"],
                      "areas": [],
                      "rotulos": ["Subsolo (garagem)", "Térreo comercial", "2º pavimento"]
                    }
                  ],
                  "quadros": { "areas": [], "esquadrias": [] },
                  "lacunas": ["Representação superior interrompida acima de +4,05 m nos Cortes AA e BB."]
                },
                {
                  "peca": "P2",
                  "pagina": 8,
                  "vistas": [
                    {
                      "nome": "Prancha residencial anterior aprovada em 03/2012 (2º pavimento, cobertura e Cortes AA/BB)",
                      "recorte": "R3",
                      "cotas": ["2,80", "5,60"],
                      "niveis": ["+4,05", "+6,85"],
                      "areas": ["Total aprovado 2012: 487,45 m²"],
                      "rotulos": ["Peça anterior 03/2012", "2º pavimento residencial", "Cobertura"]
                    }
                  ],
                  "quadros": { "areas": ["Aprovado 03/2012: 487,45 m²"], "esquadrias": [] },
                  "lacunas": ["Cotas pequenas na cobertura anterior impedem apurar projeção atual."]
                }
              ],
              "dimension_chains": [
                {
                  "location": "Peça 1, p. 1, Implantação, alinhamento frontal entre divisas dos lotes 12 e 14",
                  "alignment": "Largura frontal extrema esquerda-direita (recuo 0,25 + corpo 11,50 + recuo 0,25)",
                  "unit": "m",
                  "status": "VERIFICADO",
                  "result": "Parciais entre divisas laterais fecham exatamente com a testada de 12,00 m.",
                  "evidence": ["Peça 1, p. 1, implantação escala 1:200"],
                  "partials": [0.25, 11.5, 0.25],
                  "overall": 12.0,
                  "difference": 0.0
                },
                {
                  "location": "Peça 1, p. 1, Implantação, divisa lateral direita da testada aos fundos",
                  "alignment": "Profundidade extrema frente-fundos (recuo frontal 3,00 + edificação 14,55 + fundos 7,45)",
                  "unit": "m",
                  "status": "VERIFICADO",
                  "result": "Soma das parcelas longitudinais igual à divisa lateral de 25,00 m.",
                  "evidence": ["Peça 1, p. 1, implantação"],
                  "partials": [3.0, 14.55, 7.45],
                  "overall": 25.0,
                  "difference": 0.0
                },
                {
                  "location": "Peça 1, p. 2, Corte AA e Corte BB, eixo vertical do subsolo ao 2º pavimento",
                  "alignment": "Cadeia vertical Corte AA (1,00 + 1,10 + 0,70 = 2,80 m no térreo) e Corte BB (2,65 + 2,95 = 5,60 m)",
                  "unit": "m",
                  "status": "VERIFICADO",
                  "result": "Alturas entre -1,55 m (subsolo), +1,25 m (térreo) e +4,05 m (2º pavimento) conferem 5,60 m.",
                  "evidence": ["Peça 1, p. 2, Corte AA e Corte BB"],
                  "partials": [2.65, 2.95],
                  "overall": 5.6,
                  "difference": 0.0
                },
                {
                  "location": "Peça 1, p. 2, Corte AA e Corte BB acima do 2º pavimento até a cobertura",
                  "alignment": "Cota vertical total proposta até a cobertura (referência anterior 03/2012 na Peça 2, p. 8: +6,85 m)",
                  "unit": "m",
                  "status": "NÃO VERIFICÁVEL",
                  "result": "Cortes AA e BB da proposta comercial interrompem o desenho acima de +4,05 m; peça anterior de 03/2012 não substitui a proposta.",
                  "evidence": ["Peça 1, p. 2, Cortes AA e BB", "Peça 2, p. 8, prancha anterior 03/2012"],
                  "partials": [],
                  "overall": null,
                  "difference": null
                }
              ]
            }
            """)!.AsObject();

        var sinteseG5 = (await OrquestradorAnalise.SintetizarSecoesAsync(
            5, RoteiroDoGrupo(5, secoesG5), inventario, pecas, provasG5, respG5, "",
            (_, _) => Task.FromResult(saidaSinteseG5), CancellationToken.None))!;
        var arqG5 = RespostaDoGrupo.DecodificarSessao(
            5, Execucao, RespostaDeSecao.Reunir(5, catalogo, secoesG5, respG5, sinteseG5), catalogo, secoesG5, porSecao: true);

        // ---------------- GRUPO 6 (Seções 8 e 9) ----------------
        var provasG6 = new JsonObject
        {
            ["g06_a_areas_prop"] = Prova("OF-QUADRO-AREAS", PecaProposta, 1, 1, "proposta", "quadro",
                "Quadro de áreas e Planta do Térreo",
                "Subsolo 179,02 m² + Térreo 140,23 m² + 2º pavimento 168,20 m² = 487,45 m²; no térreo: loja 96,17 + hall 18,30 + copa 7,72 = 122,19 m² (copa medida 2,40x3,05 = 7,32 m²) e rampa 22,80 m²."),
            ["g06_b_areas_ant"] = Prova("OF-QUADRO-AREAS", PecaAnterior, 2, 8, "anterior", "quadro",
                "Quadro aprovado na prancha residencial de 03/2012",
                "Licença residencial de 30/03/2012 com total de 487,45 m²; quadro da proposta comercial não separa área existente, a reformar e a regularizar."),
            ["g06_c_perm_prop"] = Prova("OF-PERMEABILIDADE", PecaProposta, 1, 1, "proposta", "implantacao",
                "Implantação · mancha permeável nos fundos",
                "Mancha permeável nos fundos 11,50 x 7,45 = 85,675 m² (declarado 85,67 m², TP = 28,55% declarada e 28,56% recalculada sobre 300,00 m²)."),
            ["g06_d_toca_prop"] = Prova("OF-TO-CA", PecaProposta, 1, 1, "proposta", "quadro",
                "Quadro de índices da proposta",
                "Lote 300,00 m², projeção declarada 168,20 m², TO declarada 56,06% (recalculada 56,07%), CA bruto 487,45 / 300 = 1,62."),
            ["g06_e_toca_ant"] = Prova("OF-TO-CA", PecaAnterior, 2, 8, "anterior", "planta",
                "Cobertura na peça residencial anterior 03/2012",
                "Planta de cobertura da peça anterior de 03/2012 mostra beirais sem cotas legíveis para atestar projeção da proposta atual.")
        };

        int[] secoesG6 = [8, 9];
        var respG6 = new Dictionary<int, JsonObject>();
        var f8 = new Formulario(6, 8, secoesG6, catalogo, provasG6, respG6);
        respG6[8] = f8.Decodificar(new JsonObject
        {
            ["por_secao"] = new JsonObject
            {
                ["8"] = new JsonObject
                {
                    ["numero"] = 8, ["exame"] = "com_lacunas", ["estado"] = "ANALISADO",
                    ["evidencia"] = "Quadro de áreas da Peça 1, p. 1 confrontado com as áreas parciais do térreo e a Peça 2, p. 8 (03/2012).",
                    ["lacunas"] = new JsonArray("Quadro de áreas sem discriminação entre área existente aprovada em 03/2012 e intervenção comercial proposta."),
                    ["provas"] = new JsonArray("E1", "E2")
                }
            },
            ["por_ocorrencia"] = new JsonObject
            {
                ["OF-QUADRO-AREAS"] = ItemSecao("OF-QUADRO-AREAS", 8, "DIVERGENCIA_INTERNA",
                    "Quadro de áreas por pavimento e áreas parciais da intervenção",
                    "Total 179,02 (subsolo) + 140,23 (térreo) + 168,20 (2º pavimento) = 487,45 m²; parciais do térreo 96,17 + 18,30 + 7,72 = 122,19 m² (copa cotada 7,32 m²) e rampa 22,80 m².",
                    "LC 70/1990, art. 10, § 2º, e PDM, arts. 67 e 68.",
                    "Peça 1, p. 1 (proposta comercial) e Peça 2, p. 8 (prancha residencial anterior de 03/2012).",
                    "O quadro soma 179,02 m² (subsolo), 140,23 m² (térreo) e 168,20 m² (2º pavimento) = 487,45 m², repetindo o total residencial aprovado em 03/2012 (Peça 2, p. 8) sem separar existente e alteração comercial; no térreo, loja (96,17 m²), hall (18,30 m²) e copa (7,72 m², mas 2,40 x 3,05 = 7,32 m²) somam 122,19 m², além da rampa de 22,80 m².",
                    "Discriminar por pavimento as áreas existentes licenciadas em 03/2012 e as áreas objeto de mudança de uso/reforma, retificando a área parcial da copa.",
                    "LC 70/1990, art. 10, § 2º; PDM, arts. 67 e 68",
                    "Peça 1, p. 1 e Peça 2, p. 8",
                    "Confirmar eventual dedução da rampa (22,80 m²) no cômputo do subsolo e do CA.",
                    "E1", "E1", "E2")
            },
            ["conclusoes"] = new JsonArray()
        });

        var f9 = new Formulario(6, 9, secoesG6, catalogo, provasG6, respG6);
        respG6[9] = f9.Decodificar(new JsonObject
        {
            ["por_secao"] = new JsonObject
            {
                ["9"] = new JsonObject
                {
                    ["numero"] = 9, ["exame"] = "com_lacunas", ["estado"] = "ANALISADO",
                    ["evidencia"] = "Índices urbanísticos na Peça 1, p. 1 e cobertura anterior na Peça 2, p. 8.",
                    ["lacunas"] = new JsonArray("Projeção real da cobertura e enquadramento territorial de ZCC-2 pendentes de confirmação."),
                    ["provas"] = new JsonArray("E1", "E2", "E3")
                }
            },
            ["por_ocorrencia"] = new JsonObject
            {
                ["OF-PERMEABILIDADE"] = ItemSecao("OF-PERMEABILIDADE", 9, "NAO_COMPROVADO",
                    "Taxa de permeabilidade e mancha permeável",
                    "Mancha nos fundos de 85,67 m² (11,50 x 7,45 = 85,675 m²), TP declarada 28,55% (28,56% recalculada) para mínimo preliminar de 10% em ZCC-2.",
                    "PDM, art. 67, II, e, e Anexo VI.",
                    "Peça 1, p. 1 (implantação proposta).",
                    "A mancha permeável cotada nos fundos (11,50 x 7,45 m = 85,67 m²) corresponde a 28,56% do lote de 300,00 m² (declarado 28,55%), mas depende da confirmação de ausência de sobreposição da cobertura e da natureza permeável do solo.",
                    "Demonstrar em planta de cobertura proposta e especificação de piso que os 85,67 m² permanecem livres de projeção coberta.",
                    "PDM, art. 67, II, e, e Anexo VI",
                    "Peça 1, p. 1",
                    "Ressalva mantida: confirmar zona ZCC-2 e projeção de beirais sobre os fundos.",
                    "E1", "E1"),
                ["OF-TO-CA"] = ItemSecao("OF-TO-CA", 9, "NAO_COMPROVADO",
                    "Taxa de ocupação e coeficiente de aproveitamento",
                    "Projeção declarada 168,20 m² em lote de 300,00 m² (TO 56,06% declarada / 56,07% recalculada) e área total 487,45 m² (CA 1,62).",
                    "PDM, arts. 67 e 68 e Anexo VI.",
                    "Peça 1, p. 1 (quadro da proposta) e Peça 2, p. 8 (cobertura anterior 03/2012).",
                    "Com 168,20 m² sobre 300,00 m², obtém-se TO de 56,07% (declarado 56,06%, truncado) e CA bruto de 487,45 ÷ 300,00 = 1,62; contudo, a cobertura só consta na peça anterior de 03/2012 sem cotas legíveis de beiral, mantendo a ressalva sobre a projeção efetiva.",
                    "Apresentar planta de cobertura cotada da proposta atual e memória das áreas computáveis no CA.",
                    "PDM, arts. 67 e 68 e Anexo VI",
                    "Peça 1, p. 1 e Peça 2, p. 8",
                    "Conferir limite da zona após validação territorial.",
                    "E2", "E2", "E3")
            },
            ["conclusoes"] = new JsonArray()
        });

        var saidaSinteseG6 = JsonNode.Parse("""
            {
              "indices": {
                "zona": "ZCC-2 (a confirmar)",
                "observacao": "Limites de ZCC-2 condicionados à confirmação territorial; peça anterior de 03/2012 não supre cobertura da proposta.",
                "sem_calculo": null,
                "declaracoes": [
                  { "rotulo": "Área do lote", "valor": "300,00 m² (12,00 x 25,00 m)", "fonte": "Peça 1, p. 1, quadro e implantação" },
                  { "rotulo": "Áreas por pavimento", "valor": "Subsolo 179,02 m²; Térreo 140,23 m² (parciais 122,19 m²); 2º pav. 168,20 m²; Total 487,45 m²", "fonte": "Peça 1, p. 1" }
                ],
                "linhas": [
                  { "icone": "plot", "nome": "Área do terreno", "descricao": "Dimensão e regularidade do lote 13", "calculo": "12,00 m × 25,00 m = 300,00 m²", "projeto": "300,00 m²", "limite": "Mín. 300,00 m² (a confirmar)", "situacao": "PENDENTE", "texto": "Lote 13 entre lotes 12 e 14; falta confrontar matrícula atualizada." },
                  { "icone": "to", "nome": "Taxa de ocupação (TO)", "descricao": "Projeção sobre o lote", "calculo": "168,20 m² ÷ 300,00 m² × 100 = 56,07%", "projeto": "56,06%", "limite": "Até 75% (ZCC-2 condicionada)", "situacao": "PENDENTE", "texto": "Diferença de truncamento (56,06% vs 56,07%) e falta cobertura proposta." },
                  { "icone": "ca", "nome": "Coeficiente de aproveitamento (CA)", "descricao": "Área construída sobre o terreno", "calculo": "487,45 m² ÷ 300,00 m² = 1,62", "projeto": "1,62", "limite": "Até 4,00 (ZCC-2 condicionada)", "situacao": "PENDENTE", "texto": "Total de 487,45 m² sem separar área existente de 2012 e intervenção." },
                  { "icone": "tp", "nome": "Taxa de permeabilidade (TP)", "descricao": "Mancha permeável nos fundos", "calculo": "85,67 m² ÷ 300,00 m² × 100 = 28,56%", "projeto": "28,55%", "limite": "Mín. 10% (ZCC-2 condicionada)", "situacao": "PENDENTE", "texto": "Arredondamento 28,55% vs 28,56%; confirmar ausência de beiral sobre os fundos." },
                  { "icone": "pav", "nome": "Pavimentos e altura", "descricao": "Subsolo, térreo (+1,25 m) e 2º pavimento", "calculo": "Média testada +0,50 m; piso +1,25 m (+0,75 m); Cortes AA/BB 5,60 m", "projeto": "Subsolo + 2 pav.", "limite": "Até 7 pav. / 23,50 m (a confirmar)", "situacao": "PENDENTE", "texto": "Cortes AA e BB truncados em +4,05 m; peça anterior 2012 ia a +6,85 m." },
                  { "icone": "afa", "nome": "Afastamentos", "descricao": "Frente, laterais e fundos", "calculo": "Frente 1,50 m / 3,00 m; laterais 0,25 m; fundos 7,45 m", "projeto": "1,50 m frontal", "limite": "Frente mín. 3,00 m; divisa c/ vão 1,50 m", "situacao": "NAO_ATENDE", "texto": "Avanço frontal a 1,50 m e vãos na reentrância lateral a confirmar." }
                ]
              }
            }
            """)!.AsObject();

        var sinteseG6 = (await OrquestradorAnalise.SintetizarSecoesAsync(
            6, RoteiroDoGrupo(6, secoesG6, incluirIndices: true), inventario, pecas, provasG6, respG6, "",
            (_, _) => Task.FromResult(saidaSinteseG6), CancellationToken.None))!;
        var arqG6 = RespostaDoGrupo.DecodificarSessao(
            6, Execucao, RespostaDeSecao.Reunir(6, catalogo, secoesG6, respG6, sinteseG6), catalogo, secoesG6, porSecao: true);

        // ---------------- GRUPO 7 (Seções 10 e 11) ----------------
        var provasG7 = new JsonObject
        {
            ["g07_a_afast"] = Prova("OF-AFAST", PecaProposta, 1, 1, "proposta", "implantacao",
                "Implantação · cotas às divisas",
                "Frente 1,50 m na projeção avançada e 3,00 m no corpo central; laterais 0,25 + 11,50 + 0,25 = 12,00 m; fundos 7,45 m."),
            ["g07_b_frontal"] = Prova("OF-AFAST-FRONTAL-OCUPADO", PecaProposta, 1, 2, "proposta", "corte",
                "Planta do Térreo e Corte BB · faixa frontal",
                "Avanço superior de 3,00 - 1,50 = 1,50 m (50% da faixa), rampa pedestre 8,33% (+1,00 a +1,25 m em 3,00 m) e laje no Corte BB."),
            ["g07_c_divisa_prop"] = Prova("OF-ABERTURA-DIVISA", PecaProposta, 1, 2, "proposta", "corte",
                "Térreo e Corte AA · aberturas posteriores",
                "Três janelas 1,50 x 1,10 m da loja e janela 2,00 x 0,60 m do banheiro nos fundos; Corte AA confirma cadeia 1,00 + 1,10 + 0,70 = 2,80 m."),
            ["g07_d_divisa_ant"] = Prova("OF-ABERTURA-DIVISA", PecaAnterior, 2, 8, "anterior", "planta",
                "2º pavimento e Corte AA anterior de 03/2012",
                "Planta do 2º pavimento e Corte AA residencial de 03/2012 mostram vãos de quarto e banheiro na reentrância esquerda sem cota conclusiva à divisa (lateral de 0,25 m no corpo)."),
            ["g07_e_altura_prop"] = Prova("OF-ALTURA-PAVIMENTOS", PecaProposta, 1, 2, "proposta", "corte",
                "Corte AA, Corte BB e níveis da testada na implantação",
                "Extremos da testada 0,00 e +1,00 m (média +0,50 m; laje a +1,25 m fica 0,75 m acima da média); Corte AA de -1,55 a +1,25 m = 2,80 m até +4,05 m (5,60 m); Corte BB 2,65 + 2,95 = 5,60 m."),
            ["g07_f_altura_ant"] = Prova("OF-ALTURA-PAVIMENTOS", PecaAnterior, 2, 8, "anterior", "corte",
                "Cortes AA e BB da peça residencial anterior 03/2012",
                "Cortes AA e BB de 03/2012 acrescentam 2,80 m do 2º pavimento à laje de cobertura (+6,85 m).")
        };

        int[] secoesG7 = [10, 11];
        var respG7 = new Dictionary<int, JsonObject>();
        var f10 = new Formulario(7, 10, secoesG7, catalogo, provasG7, respG7);
        respG7[10] = f10.Decodificar(new JsonObject
        {
            ["por_secao"] = new JsonObject
            {
                ["10"] = new JsonObject
                {
                    ["numero"] = 10, ["exame"] = "com_lacunas", ["estado"] = "ANALISADO",
                    ["evidencia"] = "Implantação e térreo (Peça 1, p. 1), Cortes AA/BB (Peça 1, p. 2) e 2º pavimento anterior (Peça 2, p. 8).",
                    ["lacunas"] = new JsonArray("Distância exata dos vãos da reentrância esquerda no 2º pavimento até a divisa lateral não cotada de forma legível."),
                    ["provas"] = new JsonArray("E1", "E2", "E3", "E4")
                }
            },
            ["por_ocorrencia"] = new JsonObject
            {
                ["OF-AFAST"] = ItemSecao("OF-AFAST", 10, "NAO_ATENDE",
                    "Afastamentos frontal, laterais e de fundos por pavimento",
                    "Projeção avançada a 1,50 m do alinhamento frontal (corpo central a 3,00 m), laterais de 0,25 m (0,25 + 11,50 + 0,25 = 12,00 m) e fundos de 7,45 m.",
                    "PDM, Anexo VI e art. 68; LC 70/1990, art. 77.",
                    "Peça 1, p. 1 (implantação proposta).",
                    "No subsolo e no térreo comercial, as laterais guardam 0,25 m às divisas dos lotes 12 e 14, os fundos têm 7,45 m e a frente apresenta 3,00 m no trecho central reduzidos a 1,50 m sob as projeções avançadas, exigindo comprovação das condições de balanço e de parede cega nas divisas.",
                    "Cotar os afastamentos às divisas em todos os pavimentos (subsolo, térreo, 2º pavimento e cobertura) e adequar ao mínimo de 3,00 m frontais.",
                    "PDM, Anexo VI e art. 68; LC 70/1990, art. 77",
                    "Peça 1, p. 1",
                    "Ressalva mantida quanto à cobertura ausente na proposta.",
                    "E1", "E1"),
                ["OF-AFAST-FRONTAL-OCUPADO"] = ItemSecao("OF-AFAST-FRONTAL-OCUPADO", 10, "NAO_COMPROVADO",
                    "Elementos e projeções no afastamento frontal (Corte BB)",
                    "Avanço de 1,50 m (50% de 3,00 m), rampa pedestre a 8,33% (+1,00 a +1,25 m) e rampa veicular interna a 18,34%, vista no Corte BB.",
                    "PDM, art. 68, II e III.",
                    "Peça 1, p. 1 e p. 2 (Planta do Térreo e Corte BB).",
                    "O Corte BB da proposta (Peça 1, p. 2) mostra a laje do 2º pavimento avançando 1,50 m sobre a faixa frontal de 3,00 m diante do hall e da rampa de 8,33%, sem cotar explicitamente o balanço livre nem demonstrar condição descoberta dos acessos.",
                    "Cotar em planta e no Corte BB o balanço livre das varandas (máx. 50%) e comprovar ausência de vedação ou pilar na faixa frontal.",
                    "PDM, art. 68, II, III e §§ 1º e 3º",
                    "Peça 1, p. 1 e p. 2 (Corte BB)",
                    "",
                    "E2", "E2"),
                ["OF-ABERTURA-DIVISA"] = ItemSecao("OF-ABERTURA-DIVISA", 10, "NAO_COMPROVADO",
                    "Aberturas próximas às divisas e reentrância lateral (Corte AA)",
                    "Janelas posteriores no térreo (a 7,45 m) com cadeia 1,00 + 1,10 + 0,70 = 2,80 m no Corte AA; no 2º pavimento anterior de 03/2012 há vãos na reentrância esquerda próxima à lateral de 0,25 m.",
                    "LC 70/1990, arts. 77 e 88; Código Civil, art. 1.301.",
                    "Peça 1, p. 1–2 (Corte AA da proposta) e Peça 2, p. 8 (2º pavimento e Corte AA residencial de 03/2012).",
                    "No térreo proposto as janelas posteriores distam 7,45 m da divisa de fundos (Corte AA: 1,00 + 1,10 + 0,70 = 2,80 m), porém a prancha residencial anterior de 03/2012 (Peça 2, p. 8) exibe vãos de quarto e banheiro na reentrância esquerda sem cota legível que comprove 1,50 m até a divisa com o lote 12.",
                    "Apresentar planta cotada do 2º pavimento na proposta atual comprovando distância mínima de 1,50 m entre qualquer abertura e as divisas laterais.",
                    "LC 70/1990, arts. 77 e 88; Código Civil, art. 1.301",
                    "Peça 1, p. 2 (Corte AA) e Peça 2, p. 8 (03/2012)",
                    "Manter ressalva: peça residencial de 2012 não comprova inexistência ou recuo legal dos vãos superiores atuais.",
                    "E3", "E3", "E4")
            },
            ["conclusoes"] = new JsonArray()
        });

        var f11 = new Formulario(7, 11, secoesG7, catalogo, provasG7, respG7);
        respG7[11] = f11.Decodificar(new JsonObject
        {
            ["por_secao"] = new JsonObject
            {
                ["11"] = new JsonObject
                {
                    ["numero"] = 11, ["exame"] = "com_lacunas", ["estado"] = "ANALISADO",
                    ["evidencia"] = "Níveis da testada e cadeias verticais no Corte AA e no Corte BB (Peça 1, p. 2 e Peça 2, p. 8).",
                    ["lacunas"] = new JsonArray("Altura total até a cobertura não cotada nos Cortes AA e BB da proposta comercial."),
                    ["provas"] = new JsonArray("E1", "E2")
                }
            },
            ["por_ocorrencia"] = new JsonObject
            {
                ["OF-ALTURA-PAVIMENTOS"] = ItemSecao("OF-ALTURA-PAVIMENTOS", 11, "NAO_COMPROVADO",
                    "Altura total, enquadramento do subsolo e pavimentos nos Cortes AA e BB",
                    "Extremos da testada 0,00 m e +1,00 m (média +0,50 m; laje do térreo a +1,25 m = +0,75 m acima da média); Corte AA (-1,55 a +1,25 = 2,80 m; +4,05 m; soma 5,60 m) e Corte BB (2,65 + 2,95 = 5,60 m).",
                    "PDM, arts. 67 e 73 e Anexo VI.",
                    "Peça 1, p. 1–2 (Implantação, Corte AA e Corte BB da proposta) e Peça 2, p. 8 (Cortes AA e BB anteriores de 03/2012).",
                    "A garagem no subsolo (-1,55 m) tem laje superior em +1,25 m, ficando 0,75 m acima da média condicional +0,50 m dos extremos 0,00 e +1,00 m da testada; nos Cortes AA e BB da proposta a soma vertical de 5,60 m (2,80 + 2,80 m no AA e 2,65 + 2,95 m no BB) para em +4,05 m, enquanto os Cortes AA e BB anteriores de 03/2012 indicam mais 2,80 m até +6,85 m na cobertura.",
                    "Confirmar os níveis nos extremos da testada e completar a altura total até a cobertura nos Cortes AA e BB da proposta.",
                    "PDM, arts. 67 e 73 e Anexo VI",
                    "Peça 1, p. 1–2 (Cortes AA e BB) e Peça 2, p. 8 (03/2012)",
                    "Ressalva do subsolo e do gabarito depende dos níveis extremos da testada e do fechamento superior dos cortes.",
                    "E1", "E1", "E2")
            },
            ["conclusoes"] = new JsonArray()
        });

        int chamadasSinteseG7 = 0;
        var sinteseG7 = await OrquestradorAnalise.SintetizarSecoesAsync(
            7, RoteiroDoGrupo(7, secoesG7), inventario, pecas, provasG7, respG7, "",
            (_, _) => { chamadasSinteseG7++; return Task.FromResult(new JsonObject()); }, CancellationToken.None);
        Assert.Null(sinteseG7);
        Assert.Equal(0, chamadasSinteseG7);

        var arqG7 = RespostaDoGrupo.DecodificarSessao(
            7, Execucao, RespostaDeSecao.Reunir(7, catalogo, secoesG7, respG7, null), catalogo, secoesG7, porSecao: true);

        // ---------------- VERIFICAÇÕES DE TRANSPORTE (MATRIZ, FICHAS, AUXILIAR, TABELA E PACOTE) ----------------
        var transcricao = arqG5["transcricao-pranchas.json"].AsObject();
        Assert.Equal(Execucao, (string?)transcricao["id_execucao"]);
        var pranchas = transcricao["pranchas"]!.AsArray();
        Assert.Equal(3, pranchas.Count);
        Assert.Equal(PecaProposta, (string?)pranchas[0]!["peca"]);
        Assert.Equal(@"C:\cache-ensaio\recorte-imp.png", (string?)pranchas[0]!["vistas"]![0]!["recorte"]);
        Assert.Equal(PecaAnterior, (string?)pranchas[2]!["peca"]);

        // Esquadrias no básico preservadas na transcrição de G5 sem exigir cálculos de G8
        var esquadriasBasicas = pranchas[0]!["quadros"]!["esquadrias"]!.AsArray().Select(x => (string)x!).ToArray();
        Assert.Equal(3, esquadriasBasicas.Length);
        Assert.Contains(esquadriasBasicas, e => e.Contains("J1: 1,50 x 1,10 m", StringComparison.Ordinal));
        Assert.Contains(esquadriasBasicas, e => e.Contains("J2: 2,00 x 0,60 m", StringComparison.Ordinal));
        Assert.Contains(esquadriasBasicas, e => e.Contains("P1: 0,90 x 2,10 m", StringComparison.Ordinal));
        Assert.False(arqG5["grupo-05.json"].AsObject().ContainsKey("opening_calculations"));

        // Cadeias de cotas (extremos, parciais, geral, diferença e NÃO VERIFICÁVEL)
        var chains = arqG5["grupo-05.json"]["dimension_chains"]!.AsArray();
        Assert.Equal(4, chains.Count);
        Assert.Equal("VERIFICADO", (string?)chains[0]!["status"]);
        Assert.Equal(12.0m, decimal.Parse(chains[0]!["overall"]!.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("NÃO VERIFICÁVEL", (string?)chains[3]!["status"]);
        Assert.Null(chains[3]!["overall"]);

        // Tabela de 6 índices de G6 intacta
        var indicesG6 = arqG6["itens-grupo-06.json"]["blocos"]!["indices"]!.AsObject();
        Assert.Equal("ZCC-2 (a confirmar)", (string?)indicesG6["zona"]);
        Assert.Equal(new[] { "plot", "to", "ca", "tp", "pav", "afa" },
            indicesG6["linhas"]!.AsArray().Select(l => (string)l!["icone"]!).ToArray());

        // Todos os 10 itens obrigatórios de G5 (3), G6 (3) e G7 (4) presentes com fontes, provas e ressalvas intactas
        var todosAchados = arqG5["grupo-05.json"]["achados"]!.AsArray()
            .Concat(arqG6["grupo-06.json"]["achados"]!.AsArray())
            .Concat(arqG7["grupo-07.json"]["achados"]!.AsArray())
            .OfType<JsonObject>().ToArray();
        Assert.Equal(10, todosAchados.Length);
        Assert.Contains(todosAchados, a => (string?)a["id"] == "OF-COMPATIBILIZACAO" && a["provas"]!.AsArray().Count == 2);
        Assert.Contains(todosAchados, a => (string?)a["id"] == "OF-ABERTURA-DIVISA" && a["provas"]!.AsArray().Count == 2);
        Assert.Contains(todosAchados, a => (string?)a["id"] == "OF-ALTURA-PAVIMENTOS" && a["provas"]!.AsArray().Count == 2);

        var todosItens = arqG5["itens-grupo-05.json"]["itens"]!.AsArray()
            .Concat(arqG6["itens-grupo-06.json"]["itens"]!.AsArray())
            .Concat(arqG7["itens-grupo-07.json"]["itens"]!.AsArray())
            .OfType<JsonObject>().Select(i => i.DeepClone().AsObject()).ToArray();
        Assert.Equal(10, todosItens.Length);

        // Emissão e reabertura do pacote .rpmvni com os itens e a tabela de índices de G5, G6 e G7
        using var pasta = Ambiente.PastaDeTeste("g567-pacote");
        var caminhoDados = Path.Combine(pasta, "dados.json");
        var dados = JsonFiel.Ler(File.ReadAllBytes(Ambiente.Corpus("curto.json")));
        dados["indices"] = indicesG6.DeepClone();
        dados["itens"] = new JsonArray(todosItens.Select(i =>
        {
            var publico = new JsonObject
            {
                ["id"] = i["id"]!.DeepClone(),
                ["titulo"] = i["titulo"]!.DeepClone(),
                ["situacao"] = i["situacao"]!.DeepClone(),
                ["verificacao"] = i["verificacao"]!.DeepClone(),
                ["providencia"] = i["providencia"]!.DeepClone(),
                ["base_legal"] = i["base_legal"]!.DeepClone(),
                ["referencia"] = i["referencia"]!.DeepClone()
            };
            if (!string.IsNullOrWhiteSpace((string?)i["conferir"]))
                publico["conferir"] = i["conferir"]!.DeepClone();
            return (JsonNode)publico;
        }).ToArray());

        var modelo = ModeloOficial.Carregar();
        var conteudo = Importador.Importar(JsonFiel.Escrever(dados), caminhoDados, modelo, ContextoUsuario.Atual());
        var pacote = Path.Combine(pasta, "transporte-g567.rpmvni");
        Pacote.Gravar(pacote, conteudo, null);
        var reaberto = Pacote.Ler(pacote, completarMapa: false).Conteudo;
        Assert.Empty(ConferenciaRevisao.Erros(reaberto.Projeto));

        var efetivo = DadosEfetivos.Gerar(reaberto.Projeto, apresentarContaNominal: true);
        var render = RelatorioRenderer.Renderizar(efetivo.Json, caminhoDados,
            new OpcoesRender(false, false, ImagensSoNaPasta: true, EditarTextos: true), modelo);
        Assert.True(render.Ok, string.Join(" ", render.Erros));
        var html = WebUtility.HtmlDecode(render.Html);

        // Conferência explícita de cada requisito do transporte G5, G6 e G7 no relatório reaberto
        foreach (var esperado in new[]
        {
            "Corte AA", "Corte BB",                                   // cortes AA/BB
            "0,25 + 11,50 + 0,25 = 12,00 m", "7,45 + 14,55 + 3,00",   // extremos e parciais das cotas
            "1,00 + 1,10 + 0,70 = 2,80 m", "2,65 + 2,95 = 5,60 m",    // cadeias verticais
            "subsolo", "térreo", "2º pavimento", "cobertura",         // identificação dos pavimentos
            "179,02 m²", "140,23 m²", "168,20 m²", "487,45 m²",       // áreas por pavimento
            "96,17 m²", "18,30 m²", "7,72 m²", "122,19 m²", "22,80 m²", "85,67 m²", // áreas parciais
            "56,06%", "56,07%", "1,62", "28,55%", "28,56%",           // índices e arredondamento/truncamento
            "+0,50 m", "+1,25 m", "0,75 m",                           // cálculo condicional do subsolo
            "1:200", "1:100", "escala gráfica",                       // escalas e ressalva
            "lote 13", "lotes 12 e 14", "reentrância esquerda",       // divisas e confrontantes
            "03/2012", "proposta comercial",                          // distinção peça anterior x proposta
            "ZCC-2 (a confirmar)"                                     // manutenção da ressalva na tabela
        })
        {
            Assert.Contains(esperado, html, StringComparison.OrdinalIgnoreCase);
        }

        // Ressalvas internas (conferir) preservadas em Projeto.Itens no pacote reaberto e omitidas da impressão pública
        var ressalvasInternas = reaberto.Projeto.Itens
            .Select(i => i.Outros["conferir"]?.ToString())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToArray();
        Assert.Contains(ressalvasInternas, s => s!.Contains("Manter ressalva", StringComparison.Ordinal));
        Assert.Contains(ressalvasInternas, s => s!.Contains("Confirmar eventual dedução da rampa (22,80 m²)", StringComparison.Ordinal));
        var jsonImpresso = System.Text.Encoding.UTF8.GetString(efetivo.Json);
        Assert.DoesNotContain("Manter ressalva", jsonImpresso, StringComparison.Ordinal);
    }
}
