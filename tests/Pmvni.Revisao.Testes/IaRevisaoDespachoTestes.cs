using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class IaRevisaoDespachoTestes
{
    static readonly ParagrafoPrevia[] Folha =
    [
        new("Protocolo 001/2099", EstiloPrevia.Rotulo, null, "cabecalho:protocolo", "001/2099"),
        new("As medida estão em 2,50 m.", EstiloPrevia.Corpo, null, "texto:3", "As medida estão em 2,50 m."),
        new("Revisar o último item.", EstiloPrevia.Corpo, null, "texto:6", "Revisar o último item."),
        new("Dado excluído", EstiloPrevia.Corpo, null, "texto:8", "Dado excluído") { Oculto = true }
    ];
    static readonly IReadOnlyList<IaDespacho.CampoDaPrevia> Campos = IaDespacho.CamposDaPrevia(Folha);

    [Fact]
    public void Cada_opcao_le_o_documento_inteiro_e_preserva_o_escopo()
    {
        var reescrever = IaRevisaoDespacho.Prompt(RevisaoDespacho.Reescrever, Folha, Campos);
        var revisar = IaRevisaoDespacho.Prompt(RevisaoDespacho.Revisar, Folha, Campos);
        Assert.Contains("mais conciso, profissional e de fácil entendimento", reescrever);
        Assert.Contains("Não retire nenhuma informação", reescrever);
        Assert.Contains("sem alterar a escrita ou o significado", revisar);
        Assert.DoesNotContain("mais conciso", revisar);
        Assert.Contains("Não reescreva nada.", revisar);
        Assert.Contains("\"correcoes\"", revisar);
        Assert.DoesNotContain("\"campos\"", revisar);
        foreach (var pedido in new[] { reescrever, revisar })
        {
            Assert.Contains("Protocolo 001/2099", pedido);
            Assert.DoesNotContain("cabecalho:protocolo", pedido);
            Assert.Contains("texto:3", pedido);
            Assert.Contains("texto:6", pedido);
            Assert.DoesNotContain("texto:8", pedido);
            Assert.Contains("inconsistencias", pedido);
        }
    }

    [Fact]
    public void Revisar_recusa_parafrase_que_reescrever_aceita()
    {
        const string resposta = """{"campos":{"texto:6":"Confira o item final."},"inconsistencias":[]}""";
        Assert.NotNull(IaDespacho.LerEdicao(resposta, TipoDespacho.Correcao, Campos, RevisaoDespacho.Reescrever));
        Assert.Null(IaDespacho.LerEdicao(resposta, TipoDespacho.Correcao, Campos, RevisaoDespacho.Revisar));
    }

    static IaDespacho.EdicaoDoDespacho? Tentar(string original, string antes, string depois, RevisaoDespacho modo)
    {
        var campo = new IaDespacho.CampoDaPrevia("texto:3", "Trecho", null, original, null);
        var resposta = modo == RevisaoDespacho.Reescrever
            ? System.Text.Json.JsonSerializer.Serialize(new
            {
                campos = new Dictionary<string, string> { [campo.Chave] = original.Replace(antes, depois, StringComparison.Ordinal) },
                inconsistencias = Array.Empty<string>()
            })
            : System.Text.Json.JsonSerializer.Serialize(new
            {
                correcoes = new[] { new { chave = campo.Chave, antes, depois, ocorrencia = 1, motivo = "Conferência simulada" } },
                inconsistencias = Array.Empty<string>()
            });
        return IaDespacho.LerEdicao(resposta, TipoDespacho.Generico, [campo], modo);
    }

    [Theory]
    [InlineData("deferido", "indeferido")]
    [InlineData("regular", "irregular")]
    [InlineData("adequado", "inadequado")]
    [InlineData("admissível", "inadmissível")]
    [InlineData("válido", "inválido")]
    [InlineData("legal", "ilegal")]
    [InlineData("viável", "inviável")]
    [InlineData("permitido", "proibido")]
    [InlineData("aprovado", "reprovado")]
    [InlineData("necessária", "desnecessária")]
    [InlineData("mínimo", "máximo")]
    [InlineData("maior", "menor")]
    [InlineData("pode", "deve")]
    [InlineData("não", "sim")]
    [InlineData("sem", "com")]
    [InlineData("70%", "75%")]
    [InlineData("dez", "doze")]
    [InlineData("vinte", "trinta")]
    [InlineData("dias úteis", "dias corridos")]
    [InlineData("dia", "ano")]
    [InlineData("horas", "semanas")]
    [InlineData("leste", "oeste")]
    [InlineData("norte", "sul")]
    [InlineData("nordeste", "noroeste")]
    [InlineData("sudeste", "sudoeste")]
    [InlineData("esquerda", "direita")]
    [InlineData("frente", "fundos")]
    public void Impede_inversoes_nos_dois_sentidos_e_nas_duas_modalidades(string a, string b)
    {
        foreach (var modo in Enum.GetValues<RevisaoDespacho>())
        {
            Assert.Null(Tentar($"Parecer {a}.", a, b, modo));
            Assert.Null(Tentar($"Parecer {b}.", b, a, modo));
        }
    }

    [Theory]
    [InlineData("solúvel", "insolúvel")]
    [InlineData("provável", "improvável")]
    [InlineData("lógico", "ilógico")]
    [InlineData("reversível", "irreversível")]
    public void Revisar_bloqueia_prefixo_negativo_mesmo_fora_dos_termos_de_decisao(string a, string b)
    {
        Assert.Null(Tentar(a, a, b, RevisaoDespacho.Revisar));
        Assert.Null(Tentar(b, b, a, RevisaoDespacho.Revisar));
    }

    [Theory]
    [InlineData("Não é permitido ocupar 70% do lote.", "É permitido ocupar 70% do lote.")]
    [InlineData("O lote 1 não atende. O lote 2 atende.", "O lote 1 atende. O lote 2 não atende.")]
    [InlineData("O lote 1 é regular.\nO lote 2 é irregular.", "O lote 1 é irregular.\nO lote 2 é regular.")]
    [InlineData("Altura ≤ 12 m.", "Altura ≥ 12 m.")]
    [InlineData("Apresentar em 30 dias úteis.", "Apresentar em 30 dias corridos.")]
    [InlineData("Apresentar em 30 dias úteis.", "Apresentar em 30 meses.")]
    [InlineData("Prazo de cinco dias úteis.", "Prazo de cinco dias.")]
    [InlineData("Art. 34, inciso IV.", "Art. 34, inciso VI.")]
    [InlineData("Anexo VI", "Anexo V")]
    [InlineData("Anexo VI", "Anexo VII")]
    public void Reescrever_nao_pode_remover_acrescentar_ou_deslocar_restricao(string a, string b)
    {
        Assert.Null(Tentar(a, a, b, RevisaoDespacho.Reescrever));
        Assert.Null(Tentar(b, b, a, RevisaoDespacho.Reescrever));
    }

    [Fact]
    public void Verbo_vi_nao_e_numeral_romano()
    {
        Assert.NotNull(Tentar("Eu vi o Anexo VI.", "Eu vi", "Consultei", RevisaoDespacho.Reescrever));
    }

    [Theory]
    [InlineData("48 h")]
    [InlineData("48hr")]
    [InlineData("48 hrs")]
    public void Reescrever_nao_troca_horas_por_minutos_em_celula(string prazo)
    {
        var tabela = new TextoRico([ParagrafoRico.DeTabela([[[new TrechoRico("Prazo")], [new TrechoRico(prazo)]]])]);
        var campo = new IaDespacho.CampoDaPrevia("texto:3", "Tabela", null, TextoRicoMarkdown.Escrever(tabela), tabela);
        const string resposta = """{"campos":{"texto:3":"| Prazo | 48 min |"},"inconsistencias":[]}""";
        Assert.Null(IaDespacho.LerEdicao(resposta, TipoDespacho.Generico, [campo], RevisaoDespacho.Reescrever));
        Assert.NotNull(IaDespacho.LerEdicao(resposta.Replace("48 min", "48 horas"), TipoDespacho.Generico, [campo], RevisaoDespacho.Reescrever));
    }

    [Theory]
    [InlineData("Prazo de ~~10~~ 30 dias.", "Prazo de 10 ~~30~~ dias.")]
    [InlineData("Prazo de **10** 30 dias.", "Prazo de 10 **30** dias.")]
    [InlineData("Conferir ~~planta~~ corte.", "Conferir ~~fachada~~ corte.")]
    public void Reescrever_preserva_o_texto_tachado_e_valores_por_trecho(string antes, string depois)
    {
        var campo = new IaDespacho.CampoDaPrevia("texto:3", "Texto", null, antes, TextoRicoMarkdown.Ler(antes));
        var resposta = System.Text.Json.JsonSerializer.Serialize(new
        {
            campos = new Dictionary<string, string> { [campo.Chave] = depois }, inconsistencias = Array.Empty<string>()
        });
        Assert.Null(IaDespacho.LerEdicao(resposta, TipoDespacho.Generico, [campo], RevisaoDespacho.Reescrever));
    }

    [Fact]
    public void Reescrever_nao_pode_transferir_negacao_entre_celulas()
    {
        var tabela = new TextoRico([ParagrafoRico.DeTabela([[[new TrechoRico("Não atende")], [new TrechoRico("Atende")]]])]);
        var campo = new IaDespacho.CampoDaPrevia("texto:3", "Tabela", null, TextoRicoMarkdown.Escrever(tabela), tabela);
        const string resposta = """{"campos":{"texto:3":"| Atende | Não atende |"},"inconsistencias":[]}""";
        Assert.Null(IaDespacho.LerEdicao(resposta, TipoDespacho.Generico, [campo], RevisaoDespacho.Reescrever));
    }

    [Theory]
    [InlineData("Nao é permitido ocupar 70% do lote.", "Nao", "Não")]
    [InlineData("Os pedidos foram indeferido.", "indeferido", "indeferidos")]
    [InlineData("O alvará é valido.", "valido", "válido")]
    [InlineData("O pedido é admissivel.", "admissivel", "admissível")]
    [InlineData("Confira a largua do lote.", "largua", "largura")]
    [InlineData("As alternativas são viável.", "viável", "viáveis")]
    [InlineData("As alternativas são possível.", "possível", "possíveis")]
    [InlineData("Os lotes irregulares não pode ser ocupados.", "pode", "podem")]
    public void Preserva_correcoes_de_acentuacao_e_concordancia(string original, string antes, string depois)
    {
        foreach (var modo in Enum.GetValues<RevisaoDespacho>())
            Assert.NotNull(Tentar(original, antes, depois, modo));
    }

    [Fact]
    public void Revisar_troca_so_a_ocorrencia_justificada_e_conserva_o_restante()
    {
        var texto = "A medida de Ana e as **medida** do lote de 2,50 m.";
        var campo = new IaDespacho.CampoDaPrevia("texto:3", "Corpo", null, texto, TextoRicoMarkdown.Ler(texto));
        const string resposta = """
            {"correcoes":[{"chave":"texto:3","antes":"medida","depois":"medidas","ocorrencia":2,"motivo":"Concordância nominal"}],
             "inconsistencias":["Verificar a largura."]}
            """;
        var edicao = IaDespacho.LerEdicao(resposta, TipoDespacho.Generico, [campo], RevisaoDespacho.Revisar);
        Assert.NotNull(edicao);
        Assert.Equal("A medida de Ana e as **medidas** do lote de 2,50 m.", edicao.Campos["texto:3"]);
        Assert.Contains("Concordância nominal", Assert.Single(edicao.Correcoes));
        Assert.Equal("Verificar a largura.", Assert.Single(edicao.Inconsistencias));
        Assert.Null(IaDespacho.LerEdicao(resposta.Replace("Concordância nominal", ""), TipoDespacho.Generico, [campo], RevisaoDespacho.Revisar));
    }

    [Theory]
    [InlineData("medida", "dimensão")]
    [InlineData("medida", "medida efetiva")]
    [InlineData("a medida", "a indicação")]
    [InlineData("João", "Joao")]
    [InlineData("2", "3")]
    [InlineData("não", "sim")]
    [InlineData("inexistente", "inexistentes")]
    public void Revisar_recusa_troca_de_palavra_nome_numero_ou_sentido(string antes, string depois)
    {
        const string texto = "João não informou a medida de 2 m.";
        var campo = new IaDespacho.CampoDaPrevia("texto:3", "Trecho", null, texto, null);
        var resposta = System.Text.Json.JsonSerializer.Serialize(new
        {
            correcoes = new[] { new { chave = "texto:3", antes, depois, ocorrencia = 1, motivo = "Troca simulada" } },
            inconsistencias = Array.Empty<string>()
        });
        Assert.Null(IaDespacho.LerEdicao(resposta, TipoDespacho.Generico, [campo], RevisaoDespacho.Revisar));
    }

    [Theory]
    [InlineData("""{"campos":{"texto:3":""},"inconsistencias":[]}""")]
    [InlineData("""{"campos":{"texto:3":"As medidas estão em 2,05 m."},"inconsistencias":[]}""")]
    [InlineData("""{"campos":{"texto:3":"As medidas estão em 2,50 m²."},"inconsistencias":[]}""")]
    [InlineData("""{"campos":{"texto:3":"As medidas estão em 2,50 m."},"exigencias":[],"inconsistencias":[]}""")]
    [InlineData("""{"campos":{"texto:8":"Outro texto."},"inconsistencias":[]}""")]
    [InlineData("""{"campos":{"cabecalho:protocolo":"003/2099"},"inconsistencias":[]}""")]
    [InlineData("""{"campos":{"texto:6":"Excluir"},"inconsistencias":[false]}""")]
    [InlineData("""{"campos":{"texto:6":"Separar\nlinhas."},"inconsistencias":[]}""")]
    [InlineData("""{"campos":{"texto:6":"."},"inconsistencias":[]}""")]
    [InlineData("""{"campos":{"texto:6":"**Inventar destaque**"},"inconsistencias":[]}""")]
    public void Recusa_alteracoes_estruturais_numericas_ou_fora_da_redacao(string resposta)
    {
        Assert.Null(IaDespacho.LerEdicao(resposta, TipoDespacho.Correcao, Campos, RevisaoDespacho.Reescrever));
    }

    [Fact]
    public void Preserva_enfase_e_recusa_perda_de_estilo_e_troca_de_valor_entre_celulas()
    {
        var original = new TextoRico([new ParagrafoRico([new("As medida", Negrito: true, Fonte: "Cambria")])]);
        var campos = new[] { new IaDespacho.CampoDaPrevia("texto:3", "Texto", null, TextoRicoMarkdown.Escrever(original), original) };
        var edicao = IaDespacho.LerEdicao("""{"campos":{"texto:3":"**As medidas**"},"inconsistencias":[]}""", TipoDespacho.Generico, campos, RevisaoDespacho.Reescrever);
        Assert.NotNull(edicao);
        Assert.Null(IaDespacho.LerEdicao("""{"campos":{"texto:3":"As medidas"},"inconsistencias":[]}""", TipoDespacho.Generico, campos, RevisaoDespacho.Reescrever));
        var r = new RascunhoDespacho(TipoDespacho.Generico, "", "", "", new DateOnly(2099, 1, 1), []);
        IaDespacho.AplicarEdicao(r, edicao, campos);
        var final = Assert.Single(Assert.Single(r.Rico("texto:3", "As medidas")!.Paragrafos).Trechos);
        Assert.True(final.Negrito);
        Assert.Equal("Cambria", final.Fonte);
        var tabela = new TextoRico([ParagrafoRico.DeTabela([[[new TrechoRico("Área")], [new TrechoRico("2 m²")]]])]);
        campos[0] = campos[0] with { Rico = tabela, Texto = TextoRicoMarkdown.Escrever(tabela) };
        Assert.Null(IaDespacho.LerEdicao("""{"campos":{"texto:3":"| Área 2 m² | livre |"},"inconsistencias":[]}""", TipoDespacho.Generico, campos, RevisaoDespacho.Reescrever));
    }

    [Fact]
    public void Alertas_nao_entram_no_documento_e_o_historico_restaura_toda_a_edicao()
    {
        const string resposta = """
            {"campos":{"texto:3":"As medidas estão em 2,50 m.","texto:6":"Confira o último item."},"inconsistencias":["Conferir divergência entre cotas."]}
            """;
        var r = new RascunhoDespacho(TipoDespacho.Correcao, "001/2099", "Exemplo", "Teste", new DateOnly(2099, 1, 1), []);
        foreach (var campo in Campos) ConteudoDespacho.AplicarEdicao(r, campo.Chave, campo.Texto);
        var antes = r.Salvar();
        var edicao = IaDespacho.LerEdicao(resposta, r.Tipo, Campos, RevisaoDespacho.Reescrever);
        Assert.NotNull(edicao);
        Assert.Equal("Conferir divergência entre cotas.", Assert.Single(edicao.Inconsistencias));
        IaDespacho.AplicarEdicao(r, edicao, Campos);
        Assert.Equal("As medidas estão em 2,50 m.", r.TextoDoModelo(3));
        Assert.Equal("Confira o último item.", r.TextoDoModelo(6));
        Assert.Equal("001/2099", r.Protocolo);
        Assert.False(antes.Igual(r.Salvar()));
        r.Restaurar(antes);
        Assert.True(antes.Igual(r.Salvar()));
        var semMudancas = IaDespacho.LerEdicao("""{"campos":{},"inconsistencias":["Verificar o prazo."]}""", r.Tipo, Campos, RevisaoDespacho.Reescrever);
        Assert.NotNull(semMudancas);
        Assert.Empty(semMudancas.Campos);
        Assert.Equal("Verificar o prazo.", Assert.Single(semMudancas.Inconsistencias));
    }
}
