using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Os textos da janela do índice (docs/esbocos-janela/2-indice.png): o chip do "No projeto" (confere ou difere da conta), o do
/// limite ("98,8 ≥ 10 · atende"), o veredito manual ("aceito: …" com a etiqueta Manual) e os textos reescritos pelas caixas.</summary>
public class VereditoDaLinhaTestes
{
    const string Taxa = "44.474,88 m² ÷ 45.000,00 m² × 100 = 98,8%";

    [Fact]
    public void limite_atendido_pelo_calculo()
    {
        var chip = VereditoDaLinha.DoLimite(Taxa, "98,8%", "≥ 10%", null);
        Assert.Equal(new ChipDeVeredito("98,8 ≥ 10 · atende", TomDoChip.Atende, false), chip);
        Assert.Equal("pelo cálculo: atende o limite", VereditoDaLinha.PeloCalculo(Taxa, "98,8%", "≥ 10%"));
        Assert.Equal("98,8%", VereditoDaLinha.Resultado(Taxa));
    }

    [Fact]
    public void limite_nao_atendido_pelo_calculo()
    {
        const string calculo = "300,00 ÷ 360,00 × 100 = 83,3%";
        var chip = VereditoDaLinha.DoLimite(calculo, "83,3%", "≤ 80%", null);
        Assert.Equal(new ChipDeVeredito("83,3 ≤ 80 · não atende", TomDoChip.NaoAtende, false), chip);
        Assert.Equal("pelo cálculo: não atende o limite", VereditoDaLinha.PeloCalculo(calculo, "83,3%", "≤ 80%"));
    }

    [Fact]
    public void sem_conta_compara_o_valor_declarado()
    {
        var chip = VereditoDaLinha.DoLimite("Conforme quadro de áreas", "2,80 m", "≥ 3,00 m", null);
        Assert.Equal(new ChipDeVeredito("2,80 ≥ 3,00 · não atende", TomDoChip.NaoAtende, false), chip);
        Assert.Null(VereditoDaLinha.DoProjeto("Conforme quadro de áreas", "2,80 m", null));
        Assert.Null(VereditoDaLinha.DoLimite("Conforme quadro de áreas", "2,80 m", "conforme a zona", null));
    }

    [Fact]
    public void limites_estritos_nao_viram_inclusivos_ao_editar()
    {
        foreach (var sinal in new[] { "<", ">" })
        {
            var limite = sinal + " 3 m";
            Assert.Null(LimiteEditavel.De(limite));
            Assert.Equal(new ChipDeVeredito("3 " + sinal + " 3 · não atende", TomDoChip.NaoAtende, false),
                VereditoDaLinha.DoLimite(null, "3 m", limite, null));
        }
        foreach (var sinal in new[] { "≤", "≥" })
        {
            var limite = sinal + " 3 m";
            Assert.Equal(limite, LimiteEditavel.De(limite)!.Texto());
            Assert.Equal(new ChipDeVeredito("3 " + sinal + " 3 · atende", TomDoChip.Atende, false),
                VereditoDaLinha.DoLimite(null, "3 m", limite, null));
        }
    }

    [Fact]
    public void projeto_que_difere_da_conta()
    {
        var chip = VereditoDaLinha.DoProjeto(Taxa, "98,74%", null);
        Assert.Equal(new ChipDeVeredito("difere 0,06 pp", TomDoChip.Difere, false), chip);
        Assert.True(VereditoDaLinha.Difere(Taxa, "98,74%"));
        Assert.Equal(new ChipDeVeredito("confere com o cálculo", TomDoChip.Atende, false), VereditoDaLinha.DoProjeto(Taxa, "98,8%", null));
    }

    [Fact]
    public void manual_aparece_no_chip_que_decide()
    {
        // Difere da conta: o veredito manual fica no "No projeto"; o limite mostra só a comparação.
        Assert.Equal(new ChipDeVeredito("aceito: difere 0,06 pp", TomDoChip.Atende, true), VereditoDaLinha.DoProjeto(Taxa, "98,74%", Veredito.Aceitar));
        Assert.False(VereditoDaLinha.DoLimite(Taxa, "98,74%", "≥ 10%", Veredito.Aceitar)!.Manual);
        // Confere com a conta: o veredito manual fica no limite.
        Assert.Equal(new ChipDeVeredito("não atende: 98,8 ≥ 10 · atende", TomDoChip.NaoAtende, true),
            VereditoDaLinha.DoLimite(Taxa, "98,8%", "≥ 10%", Veredito.NaoAtende));
        Assert.Equal(new ChipDeVeredito("divergente: 98,8 ≥ 10 · atende", TomDoChip.Difere, true),
            VereditoDaLinha.DoLimite(Taxa, "98,8%", "≥ 10%", Veredito.Divergente));
        Assert.False(VereditoDaLinha.DoLimite(Taxa, "98,8%", "≥ 10%", Veredito.Automatico)!.Manual);
        Assert.Equal("Divergência aceita manualmente", VereditoDaLinha.Rodape(Veredito.Aceitar));
        Assert.Null(VereditoDaLinha.Rodape(null));
    }

    [Fact]
    public void menu_do_veredito_na_ordem_do_desenho()
    {
        Assert.Equal(new[] { "Automático (pelo cálculo)", "Aceitar mesmo assim", "Marcar como divergente", "Marcar como não atende" },
            VereditoDaLinha.Opcoes.Select(VereditoDaLinha.RotuloDoMenu));
    }

    [Fact]
    public void escolha_pendente_vai_e_volta()
    {
        var t = VereditoDaLinha.Pendente(Veredito.Aceitar, "Arredondamento | quadro");
        Assert.Equal((Veredito.Aceitar, "Arredondamento | quadro"), VereditoDaLinha.LerPendente(t));
        Assert.Null(VereditoDaLinha.LerPendente("texto qualquer"));
        Assert.Null(VereditoDaLinha.LerPendente(null));
    }

    [Theory]
    [InlineData("98,74 %", 98.8, 1, "98,8 %")]
    [InlineData("72 m2", 80, 0, "80 m2")]
    [InlineData("cotado 2,80 m (prancha)", 3.1, 2, "cotado 3,10 m (prancha)")]
    [InlineData("1.234,56 m²", 2345.6, 2, "2.345,60 m²")]
    public void trocar_valor_muda_so_o_numero(string texto, double valor, int casas, string esperado) =>
        Assert.Equal(esperado, VereditoDaLinha.TrocarValor(texto, (decimal)valor, casas));

    [Fact]
    public void trocar_valor_sem_um_numero_so_devolve_null()
    {
        Assert.Null(VereditoDaLinha.TrocarValor("entre 1 e 2 m", 3m, 0));
        Assert.Null(VereditoDaLinha.TrocarValor("sem número", 3m, 0));
    }

    [Theory]
    [InlineData("≥ 10% (PDM, Anexo VI)", "≤ 20% (PDM, Anexo VI)")]
    [InlineData("mínimo 10%", "máximo 20%")]
    [InlineData("≥ 10 m2", "≤ 20%")]
    public void limite_reescrito_mantem_o_que_vem_depois(string gravado, string esperado) =>
        Assert.Equal(esperado, VereditoDaLinha.TextoDoLimite(gravado, new LimiteEditavel(SentidoDoLimite.NoMaximo, 20m, "%")));

    [Theory]
    [InlineData("Mínimo exigido: 10% da área", "Máximo exigido: 20% da área")]
    [InlineData("Art. 5: mínimo de 10%", "Art. 5: máximo de 20%")]
    [InlineData("≥ 10% (Lei 123/2020)", "≤ 20% (Lei 123/2020)")]
    [InlineData("PDM, art. 12: no mínimo 10% do lote", "PDM, art. 12: no máximo 20% do lote")]
    public void limite_reescrito_mantem_o_que_vem_antes(string gravado, string esperado) =>
        Assert.Equal(esperado, VereditoDaLinha.TextoDoLimite(gravado, new LimiteEditavel(SentidoDoLimite.NoMaximo, 20m, "%")));

    // 5.2.1: o limite escrito em palavras acompanha o sentido escolhido no menu (antes saía "Mínimo exigido: ≤ 20%").
    [Theory]
    [InlineData("mínimo de 10% (PDM)", "máximo de 20% (PDM)")]
    [InlineData("MÍNIMO 10%", "MÁXIMO 20%")]
    [InlineData("Mín. 10%", "Máx. 20%")]
    [InlineData("pelo menos 10%", "até 20%")]
    [InlineData("a partir de 10%", "até 20%")]
    [InlineData("Mínimo exigido: ≥ 10%", "Máximo exigido: ≤ 20%")]
    [InlineData("Área mínima: 10%", "Área máxima: 20%")]
    public void limite_em_palavras_vira_maximo(string gravado, string esperado) =>
        Assert.Equal(esperado, VereditoDaLinha.TextoDoLimite(gravado, new LimiteEditavel(SentidoDoLimite.NoMaximo, 20m, "%")));

    [Theory]
    [InlineData("máximo de 20%", "mínimo de 10%")]
    [InlineData("no máximo 20% do lote", "no mínimo 10% do lote")]
    [InlineData("até 20%", "pelo menos 10%")]
    [InlineData("Máximo permitido: 20%", "Mínimo permitido: 10%")]
    [InlineData("≤ 20%", "≥ 10%")]
    public void limite_em_palavras_vira_minimo(string gravado, string esperado) =>
        Assert.Equal(esperado, VereditoDaLinha.TextoDoLimite(gravado, new LimiteEditavel(SentidoDoLimite.NoMinimo, 10m, "%")));

    [Theory]
    [InlineData("mínimo de 10%", "mínimo de 15%")]
    [InlineData("Mínimo exigido: 10% da área", "Mínimo exigido: 15% da área")]
    [InlineData("pelo menos 10%", "pelo menos 15%")]
    public void mesmo_sentido_mantem_as_palavras(string gravado, string esperado) =>
        Assert.Equal(esperado, VereditoDaLinha.TextoDoLimite(gravado, new LimiteEditavel(SentidoDoLimite.NoMinimo, 15m, "%")));

    // Revisão 5.2.1 (I1): "mín"/"máx"/"min"/"max" sem ponto, com a caixa e o ponto preservados.
    [Theory]
    [InlineData("mín 10%", "máx 20%")]
    [InlineData("min 10%", "max 20%")]
    [InlineData("Mín: 10%", "Máx: 20%")]
    [InlineData("MIN. 10%", "MAX. 20%")]
    public void abreviacao_sem_ponto_vira_maximo(string gravado, string esperado) =>
        Assert.Equal(esperado, VereditoDaLinha.TextoDoLimite(gravado, new LimiteEditavel(SentidoDoLimite.NoMaximo, 20m, "%")));

    [Theory]
    [InlineData("máx 30%", "mín 15%")]
    [InlineData("max 30%", "min 15%")]
    public void abreviacao_sem_ponto_vira_minimo(string gravado, string esperado) =>
        Assert.Equal(esperado, VereditoDaLinha.TextoDoLimite(gravado, new LimiteEditavel(SentidoDoLimite.NoMinimo, 15m, "%")));

    // Revisão 5.2.1 (M2): mínimo/máximo do texto antes que não diz o sentido do limite (longe da medida) fica como está.
    [Theory]
    [InlineData("Requisitos mínimos (Art. 5): ≥ 10%", "Requisitos mínimos (Art. 5): ≤ 20%")]
    [InlineData("Requisitos mínimos (Art. 5): 10%", "Requisitos mínimos (Art. 5): ≤ 20%")]
    [InlineData("Área mínima: 10%", "Área máxima: 20%")]
    [InlineData("Mínimo exigido: 10% da área", "Máximo exigido: 20% da área")]
    public void so_o_minimo_junto_da_medida_troca(string gravado, string esperado) =>
        Assert.Equal(esperado, VereditoDaLinha.TextoDoLimite(gravado, new LimiteEditavel(SentidoDoLimite.NoMaximo, 20m, "%")));

    // Revisão 5.2.1 (M3): "até 2030:" (um ano, um rótulo) não é a medida; a medida é a que vem depois.
    [Theory]
    [InlineData("Válido até 2030: mínimo de 10%", SentidoDoLimite.NoMinimo, 15, "Válido até 2030: mínimo de 15%")]
    [InlineData("Válido até 2030: mínimo de 10%", SentidoDoLimite.NoMaximo, 20, "Válido até 2030: máximo de 20%")]
    [InlineData("A partir de 2027, no mínimo 10%", SentidoDoLimite.NoMaximo, 20, "A partir de 2027, no máximo 20%")]
    public void ano_ou_rotulo_depois_de_ate_nao_e_a_medida(string gravado, SentidoDoLimite sentido, int valor, string esperado) =>
        Assert.Equal(esperado, VereditoDaLinha.TextoDoLimite(gravado, new LimiteEditavel(sentido, valor, "%")));

    // Nova revisão 5.2.1 (N1): conectores e qualificadores curtos entre a palavra e a medida ("mínima de", "exigida pelo PDM:").
    [Theory]
    [InlineData("Área mínima de 10%", SentidoDoLimite.NoMaximo, "20", "Área máxima de 20%")]
    [InlineData("mínima de 10%", SentidoDoLimite.NoMaximo, "20", "máxima de 20%")]
    [InlineData("Taxa de permeabilidade mínima de 10% da área do lote", SentidoDoLimite.NoMaximo, "20", "Taxa de permeabilidade máxima de 20% da área do lote")]
    [InlineData("Taxa de ocupação máxima de 60%", SentidoDoLimite.NoMinimo, "20", "Taxa de ocupação mínima de 20%")]
    [InlineData("Área mínima exigida pelo PDM: 10%", SentidoDoLimite.NoMaximo, "20", "Área máxima exigida pelo PDM: 20%")]
    [InlineData("Requisitos mínimos (Art. 5): 10%", SentidoDoLimite.NoMaximo, "20", "Requisitos mínimos (Art. 5): ≤ 20%")]
    public void palavra_com_conector_antes_da_medida_troca(string gravado, SentidoDoLimite sentido, string valor, string esperado) =>
        Assert.Equal(esperado, VereditoDaLinha.TextoDoLimite(gravado, new LimiteEditavel(sentido, decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture), "%")));

    // Revisão 5.2.1 (P1): uma unidade fora da lista (a palavra depois do número, que o leitor do critério toma como unidade) sai uma vez só.
    [Theory]
    [InlineData("máximo de 2 pisos", "pisos", "mínimo de 3 pisos")]
    [InlineData("máximo de 2 pavtos (PDM)", "pav", "mínimo de 3 pavtos (PDM)")]
    [InlineData("máximo de 2 ml", "ml", "mínimo de 3 ml")]
    public void unidade_fora_da_lista_nao_sai_duas_vezes(string gravado, string unidade, string esperado)
    {
        Assert.Equal(unidade, LimiteEditavel.De(gravado)?.Unidade);
        var novo = new LimiteEditavel(SentidoDoLimite.NoMinimo, 3m, unidade);
        var texto = VereditoDaLinha.TextoDoLimite(gravado, novo);
        Assert.Equal(esperado, texto);
        Assert.Equal(novo, LimiteEditavel.De(texto));
    }

    // Nova revisão 5.2.1 (N2): medida sem unidade seguida de ";" ou "," continua sendo a medida, e o texto se lê de novo no sentido novo.
    [Theory]
    [InlineData("máximo de 1,5; ver Anexo VI", "mínimo de 2,0; ver Anexo VI", true)]
    [InlineData("no máximo 1,5, conforme o PDM", "no mínimo 2,0, conforme o PDM", true)]
    [InlineData("Art. 5: máximo de 1,5; ver item 3", "Art. 5: mínimo de 2,0; ver item 3", false)]
    public void medida_sem_unidade_com_pontuacao_depois(string gravado, string esperado, bool legivel)
    {
        var novo = new LimiteEditavel(SentidoDoLimite.NoMinimo, 2.0m, "");
        var texto = VereditoDaLinha.TextoDoLimite(gravado, novo);
        Assert.Equal(esperado, texto);
        if (legivel) Assert.Equal(novo, LimiteEditavel.De(texto));
    }

    // Nova revisão 5.2.1 (N4): sem comparação junto e com vários números, só vale o número na unidade do limite (uma palavra
    // qualquer depois do número não é unidade).
    [Theory]
    [InlineData("Lote de 360 m², taxa: 10", "≤ 20%")]
    [InlineData("Art. 5 da Lei: 10%", "Art. 5 da Lei: ≤ 20%")]
    [InlineData("Art. 5 da Lei: 10 por cento", "≤ 20%")]
    public void varios_numeros_so_o_da_unidade_do_limite(string gravado, string esperado) =>
        Assert.Equal(esperado, VereditoDaLinha.TextoDoLimite(gravado, new LimiteEditavel(SentidoDoLimite.NoMaximo, 20m, "%")));

    [Theory]
    // Palavras que não têm par seguro: a comparação inteira é reescrita com o símbolo; o resto do texto fica.
    [InlineData("não inferior a 10% (PDM)", "≤ 20% (PDM)")]
    [InlineData("Art. 5: igual ou superior a 10%", "Art. 5: ≤ 20%")]
    [InlineData("Entre o mínimo e o máximo: 10%", "Entre o mínimo e o máximo: ≤ 20%")]
    // Revisão 5.2.1 (M1): com mínimo e máximo antes e a comparação em símbolo, sai um símbolo só.
    [InlineData("Entre o mínimo e o máximo: ≥ 10%", "Entre o mínimo e o máximo: ≤ 20%")]
    public void comparacao_sem_par_seguro_e_reescrita_inteira(string gravado, string esperado) =>
        Assert.Equal(esperado, VereditoDaLinha.TextoDoLimite(gravado, new LimiteEditavel(SentidoDoLimite.NoMaximo, 20m, "%")));

    [Theory]
    [InlineData("mínimo de 10%")]
    [InlineData("no mínimo 10%")]
    [InlineData("pelo menos 10%")]
    [InlineData("até 30%")]
    [InlineData("máx. 30%")]
    [InlineData("≥ 10% (PDM)")]
    // Revisão 5.2.1 (I1): as formas sem ponto que o leitor aceita também trocam (antes "mín 10%" virava "mín 20%" num máximo).
    [InlineData("mín 10%")]
    [InlineData("min 10%")]
    [InlineData("máx 30%")]
    [InlineData("max 30%")]
    [InlineData("MÍN. 10%")]
    public void o_limite_reescrito_se_le_de_novo_com_o_sentido_novo(string gravado)
    {
        foreach (var novo in new[] { new LimiteEditavel(SentidoDoLimite.NoMaximo, 20m, "%"), new LimiteEditavel(SentidoDoLimite.NoMinimo, 15m, "%") })
            Assert.Equal(novo, LimiteEditavel.De(VereditoDaLinha.TextoDoLimite(gravado, novo)));
    }

    [Fact]
    public void orientacao_do_texto_depende_do_grupo()
    {
        Assert.Equal("Indicar o que observar na figura.", OrientacaoDosCampos.Para("texto"));
        Assert.Equal("Indicar o que corrigir e citar o número do item entre parênteses.", OrientacaoDosCampos.Para("texto", "indices/02"));
        Assert.Equal("Explicar em uma frase o que o índice mede.", OrientacaoDosCampos.Para("descricao", "indices/02"));
        Assert.StartsWith("Digitar os números do quadro de áreas e escolher a operação", OrientacaoDosCampos.DaConta("calculo"));
        Assert.StartsWith("Escolher a comparação e informar o limite da zona segundo o Anexo VI do PDM", OrientacaoDosCampos.DaConta("limite"));
    }

    [Fact]
    public void numero_ilegivel_continua_pendente_mas_sem_texto_para_aplicar()
    {
        // Correção da revisão: a caixa ficou vazia depois de uma edição válida; o ✓ não pode aplicar o texto antigo.
        var p = new EdicoesPendentes();
        p.Digitado("calculo", "126,40 ÷ 2 × 100 = 6320,0%", "126,40 ÷ 250,00 × 100 = 50,6%");
        p.Ilegivel("calculo");
        Assert.True(p.Pendente("calculo"));
        Assert.True(p.EhIlegivel("calculo"));
        Assert.Equal(1, p.Quantidade);
        Assert.Null(p.Texto("calculo"));
        Assert.Empty(p.Todas());
        Assert.Equal(new[] { "calculo" }, p.Ilegiveis());

        p.Digitado("calculo", "126,40 ÷ 200,00 × 100 = 63,2%", "126,40 ÷ 250,00 × 100 = 50,6%");   // voltou a ler
        Assert.False(p.EhIlegivel("calculo"));
        Assert.Equal("126,40 ÷ 200,00 × 100 = 63,2%", p.Texto("calculo"));

        p.Ilegivel("projeto");   // sem pendência antes: passa a contar
        Assert.Equal(2, p.Quantidade);
        p.Digitado("projeto", "50,6%", "50,6%");   // Esc: voltou ao gravado
        Assert.False(p.Pendente("projeto"));
        p.Ilegivel("limite");
        p.Validado("limite");
        Assert.False(p.Pendente("limite"));
        p.Ilegivel("limite");
        p.Limpar();
        Assert.Equal(0, p.Quantidade);
        Assert.Empty(p.Ilegiveis());
    }
}
