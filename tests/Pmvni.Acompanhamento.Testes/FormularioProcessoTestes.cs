using Xunit;

namespace Pmvni.Acompanhamento.Testes;

/// <summary>O formulário "Editar processo" (2026-12-06): menus, datas, textos e o que mudou, com ida e volta na planilha fictícia.</summary>
public sealed class FormularioProcessoTestes : IDisposable
{
    readonly string pasta = Path.Combine(Path.GetTempPath(), "pmvni-form-" + Guid.NewGuid().ToString("N"));
    readonly string arquivo;
    static readonly DateTime Hoje = new(2026, 12, 6);

    public FormularioProcessoTestes()
    {
        Directory.CreateDirectory(pasta);
        arquivo = Path.Combine(pasta, "acompanhamento.xlsx");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Amostras", "acompanhamento-ficticio.xlsx"), arquivo);
    }

    public void Dispose() { try { Directory.Delete(pasta, true); } catch (IOException) { } }

    // ---------- seções ----------

    [Fact]
    public void Campos_ficam_nas_secoes_na_ordem_do_formulario()
    {
        var p = LeitorPlanilha.Ler(arquivo);
        // A planilha não tem a inscrição: o campo aparece assim mesmo (a coluna é criada ao gravar o primeiro valor).
        Assert.Equal(["Processo", "Nº", "Requerente", "Inscrição imobiliária", "Local", "Profissional"], FormularioProcesso.Campos(p, SecaoFormulario.Identificacao).Select(FormularioProcesso.Rotulo));
        Assert.Equal(["Status", "Prioridade", "Aprovação", "Data inicial", "Recebido", "Atualização"], FormularioProcesso.Campos(p, SecaoFormulario.Andamento).Select(FormularioProcesso.Rotulo));
        Assert.Equal(["Observação"], FormularioProcesso.Campos(p, SecaoFormulario.Observacao).Select(FormularioProcesso.Rotulo));
        // "Coluna1" (título automático do Excel) tem marcas "x": fica em Outras colunas, como marcador. Dias (calculada) não aparece.
        var outras = FormularioProcesso.Campos(p, SecaoFormulario.Outras);
        Assert.Equal(["Coluna1"], outras.Select(FormularioProcesso.Rotulo));
        Assert.True(FormularioProcesso.EhMarcador(p, outras[0]));
        Assert.Equal("x", FormularioProcesso.MarcaDe(p, outras[0]));
        Assert.False(FormularioProcesso.EhMarcador(p, p.Coluna(ChaveColuna.Observacao)!));
    }

    [Fact]
    public void Coluna_automatica_vazia_fica_de_fora()
    {
        var p = LeitorPlanilha.Ler(arquivo);
        var col = p.Colunas.Single(c => c.Titulo == "Coluna1");
        var alteracoes = p.Linhas.Where(l => !l.Celula(col.Indice).EhVazia)
            .Select(l => new Alteracao(l.Linha, l.Processo, new Dictionary<int, ValorNovo> { [col.Indice] = ValorNovo.Vazio })).ToList();
        GravadorPlanilha.Gravar(arquivo, alteracoes, Path.Combine(pasta, "copias"));
        Assert.Empty(FormularioProcesso.Campos(LeitorPlanilha.Ler(arquivo), SecaoFormulario.Outras));
    }

    [Fact]
    public void Marcador_preserva_a_marca_da_linha_quando_a_coluna_mistura_sim_e_x()
    {
        var p = LeitorPlanilha.Ler(arquivo);
        var col = p.Colunas.Single(c => c.Titulo == "Coluna1");
        var antes = new ValorNovo(Texto: "sim");
        var marca = FormularioProcesso.MarcaDe(p, col, antes.Texto);
        var marcado = FormularioProcesso.ValorDoMarcador(true, marca);
        Assert.Empty(FormularioProcesso.Mudancas([(col, antes, marcado)], false, p.Coluna(ChaveColuna.Atualizacao), true, Hoje));
        Assert.True(FormularioProcesso.ValorDoMarcador(false, marca).EhVazio);
        Assert.Equal("x", FormularioProcesso.MarcaDe(p, col, ""));
    }

    [Fact]
    public void Marcador_marca_desmarca_grava_e_rele()
    {
        var p = LeitorPlanilha.Ler(arquivo);
        var col = p.Colunas.Single(c => c.Titulo == "Coluna1");
        var marcada = p.Linhas.First(l => FormularioProcesso.Marcado(l.Celula(col.Indice).Texto));
        var livre = p.Linhas.First(l => !FormularioProcesso.Marcado(l.Celula(col.Indice).Texto));
        var marca = FormularioProcesso.MarcaDe(p, col);
        // Sem mexer: nada muda. Desmarcar uma e marcar a outra.
        Assert.Empty(FormularioProcesso.Mudancas([(col, FormularioProcesso.ValorAtual(p, marcada, col), FormularioProcesso.ValorDoMarcador(true, marca))], novo: false));
        var tira = FormularioProcesso.Mudancas([(col, FormularioProcesso.ValorAtual(p, marcada, col), FormularioProcesso.ValorDoMarcador(false, marca))], novo: false);
        var poe = FormularioProcesso.Mudancas([(col, FormularioProcesso.ValorAtual(p, livre, col), FormularioProcesso.ValorDoMarcador(true, marca))], novo: false);
        GravadorPlanilha.Gravar(arquivo, [new Alteracao(marcada.Linha, marcada.Processo, tira), new Alteracao(livre.Linha, livre.Processo, poe)], Path.Combine(pasta, "copias"));
        var r = LeitorPlanilha.Ler(arquivo);
        Assert.False(FormularioProcesso.Marcado(r.Linhas.Single(l => l.Linha == marcada.Linha).Celula(col.Indice).Texto));
        Assert.Equal("x", r.Linhas.Single(l => l.Linha == livre.Linha).Celula(col.Indice).Texto);
        Assert.True(FormularioProcesso.EhMarcador(r, col));
    }

    // ---------- menus ----------

    [Fact]
    public void Processo_em_lista_ou_em_celula_numerica_valida_o_numero_selecionado()
    {
        var menu = FormularioProcesso.Menu(["00123/ 2026"], null);
        Assert.Equal("00123/2026", FormularioProcesso.NumeroDoProcesso(FormularioProcesso.ValorDoMenu(menu[1])));
        Assert.Empty(FormularioProcesso.NumeroDoProcesso(FormularioProcesso.ValorDoMenu(menu[0])));
        Assert.Equal("123", FormularioProcesso.NumeroDoProcesso(new ValorNovo(Numero: 123)));
    }

    [Fact]
    public void Menu_tem_em_branco_as_opcoes_e_o_valor_fora_da_lista()
    {
        string[] opcoes = ["APROVADO", "NÃO APROVADO"];
        var menu = FormularioProcesso.Menu(opcoes, "");
        Assert.Equal(["(em branco)", "APROVADO", "NÃO APROVADO"], menu.Select(m => m.Rotulo));
        Assert.Equal(0, FormularioProcesso.IndiceNoMenu(menu, ""));
        Assert.True(menu[0].Vazio);

        // Valor da planilha fora da validação: fica no fim, marcado, e é o escolhido.
        var fora = FormularioProcesso.Menu(opcoes, "Em recurso");
        Assert.Equal(4, fora.Count);
        Assert.Equal(new ItemMenu("Em recurso", "Em recurso (fora da lista)", true), fora[^1]);
        Assert.Equal(3, FormularioProcesso.IndiceNoMenu(fora, "Em recurso"));
        Assert.Equal(new ValorNovo(Texto: "Em recurso"), FormularioProcesso.ValorDoMenu(fora[3]));
    }

    [Theory]
    [InlineData("MÉDIA", 2)]
    [InlineData("média", 2)]
    [InlineData("Media", 2)]
    [InlineData(" ALTA ", 3)]
    [InlineData("", 0)]
    public void Valor_da_planilha_acha_a_opcao_sem_caixa_e_sem_acento(string valor, int indice)
    {
        var menu = FormularioProcesso.Menu(["BAIXA", "MÉDIA", "ALTA"], valor);
        Assert.Equal(4, menu.Count); // nenhum "fora da lista": a opção existe
        Assert.Equal(indice, FormularioProcesso.IndiceNoMenu(menu, valor));
    }

    [Fact]
    public void Opcao_grava_o_texto_da_lista_e_em_branco_apaga()
    {
        var menu = FormularioProcesso.Menu(["Em análise", "Despachado"], "");
        Assert.Equal(new ValorNovo(Texto: "Em análise"), FormularioProcesso.ValorDoMenu(menu[1])); // sem forçar maiúsculas
        Assert.True(FormularioProcesso.ValorDoMenu(menu[0]).EhVazio);
        Assert.True(FormularioProcesso.ValorDoMenu(null).EhVazio);
    }

    [Fact]
    public void Menu_sem_opcoes_repetidas_nem_vazias()
    {
        var menu = FormularioProcesso.Menu(["ALTA", "", "Alta", "BAIXA"], null);
        Assert.Equal(["(em branco)", "ALTA", "BAIXA"], menu.Select(m => m.Rotulo));
    }

    [Fact]
    public void Mesma_opcao_em_outra_caixa_nao_conta_como_mudanca()
    {
        var p = LeitorPlanilha.Ler(arquivo);
        var status = p.Coluna(ChaveColuna.Status)!;
        var menu = FormularioProcesso.Menu(status.Opcoes, "Enviado ao requerente");
        var escolhido = FormularioProcesso.ValorDoMenu(menu[FormularioProcesso.IndiceNoMenu(menu, "Enviado ao requerente")]);
        var m = FormularioProcesso.Mudancas([(status, new ValorNovo(Texto: "Enviado ao requerente"), escolhido)], novo: false);
        Assert.Empty(m);
    }

    // ---------- datas ----------

    [Theory]
    [InlineData("05/11/2026", 2026, 11, 5)]
    [InlineData("5/11/2026", 2026, 11, 5)]
    [InlineData("5/11/26", 2026, 11, 5)]
    [InlineData("05-11-2026", 2026, 11, 5)]
    [InlineData("05.11.2026", 2026, 11, 5)]
    [InlineData("05112026", 2026, 11, 5)]
    [InlineData("051126", 2026, 11, 5)]
    [InlineData("5/11", 2026, 11, 5)]
    [InlineData(" 5 / 11 / 2026 ", 2026, 11, 5)]
    [InlineData("2026-11-05", 2026, 11, 5)]
    [InlineData("hoje", 2026, 12, 6)]
    [InlineData("Hoje", 2026, 12, 6)]
    public void Le_data_digitada_em_varios_formatos(string texto, int ano, int mes, int dia)
    {
        Assert.Equal(new DataDigitada(true, new DateTime(ano, mes, dia)), FormularioProcesso.LerData(texto, Hoje));
    }

    [Theory]
    [InlineData("31/02/2026")]
    [InlineData("32/01/2026")]
    [InlineData("abc")]
    [InlineData("5/11/1800")]
    [InlineData("1234")]
    public void Recusa_texto_que_nao_e_data(string texto)
    {
        Assert.False(FormularioProcesso.LerData(texto, Hoje).Valida);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Data_vazia_e_valida_e_apaga(string? texto)
    {
        Assert.Equal(new DataDigitada(true, null), FormularioProcesso.LerData(texto, Hoje));
        Assert.True(FormularioProcesso.ValorDaData(new DateTime(2026, 9, 4), null).EhVazio);
    }

    [Fact]
    public void Data_no_mesmo_dia_guarda_a_hora_original()
    {
        var original = new DateTime(2026, 9, 4, 15, 2, 0);
        Assert.Equal(new ValorNovo(Data: original), FormularioProcesso.ValorDaData(original, new DateTime(2026, 9, 4)));
        Assert.Equal(new ValorNovo(Data: new DateTime(2026, 9, 5)), FormularioProcesso.ValorDaData(original, new DateTime(2026, 9, 5)));
        Assert.Equal("04/09/2026", FormularioProcesso.TextoData(original));
        Assert.Equal("", FormularioProcesso.TextoData(null));
    }

    // ---------- textos ----------

    [Fact]
    public void Observacao_em_varias_linhas_grava_com_quebra_do_excel()
    {
        Assert.Equal(new ValorNovo(Texto: "LINHA 1\nLINHA 2"), FormularioProcesso.ValorDeTexto("linha 1\rlinha 2  ", maiusculas: true));
        Assert.Equal("A\rB", FormularioProcesso.TextoParaCaixa("A\nB"));
        Assert.True(FormularioProcesso.MesmoValor(new ValorNovo(Texto: "A\r\nB"), new ValorNovo(Texto: "A\nB"), semCaixa: false));
    }

    [Theory]
    [InlineData("18", 18.0, null)]
    [InlineData("12,5", 12.5, null)]
    [InlineData("18-A", null, "18-A")]
    public void Numero_vira_numero_e_outro_texto_fica_texto(string texto, double? numero, string? comoTexto)
    {
        Assert.Equal(new ValorNovo(Texto: comoTexto, Numero: numero), FormularioProcesso.ValorDeNumero(texto));
    }

    // ---------- mudanças ----------

    [Theory]
    [InlineData(ChaveColuna.Requerente, "JOAO", "João", "JOÃO")]
    [InlineData(ChaveColuna.Local, "RUA SAO JOSE", "Rua São José", "RUA SÃO JOSÉ")]
    [InlineData(ChaveColuna.Profissional, "JOSE", "José", "JOSÉ")]
    [InlineData(ChaveColuna.Observacao, "ITEM A ITEM B", "Item A\r\rItem B", "ITEM A\n\nITEM B")]
    public void Edicao_de_acento_ou_quebra_de_linha_em_texto_livre_grava_e_reabre(ChaveColuna chave, string inicial, string digitado, string esperado)
    {
        var p = LeitorPlanilha.Ler(arquivo);
        var c = p.Coluna(chave)!;
        var l = p.Linhas[0];
        var antes = new ValorNovo(Texto: inicial);
        GravadorPlanilha.Gravar(arquivo, [new(l.Linha, l.Processo, new Dictionary<int, ValorNovo> { [c.Indice] = antes })]);
        var agora = FormularioProcesso.ValorDaCaixa(c, antes, inicial, digitado);
        var mudancas = FormularioProcesso.Mudancas([(c, antes, agora)], novo: false);
        GravadorPlanilha.Gravar(arquivo, FormularioProcesso.AlteracoesParaGravar(l, mudancas, []));
        Assert.Equal(esperado, LeitorPlanilha.Ler(arquivo).Linhas[0].Celula(c.Indice).Texto);
    }

    [Fact]
    public void Campos_intactos_mantem_texto_e_tipo_ao_editar_outro_campo()
    {
        var p = LeitorPlanilha.Ler(arquivo);
        var numero = p.Coluna(ChaveColuna.Numero)!;
        var inscricao = FormularioProcesso.ColunaDeInscricaoNova(p)!;
        var local = p.Coluna(ChaveColuna.Local)!;
        var obs = p.Coluna(ChaveColuna.Observacao)!;
        var valores = FormularioProcesso.Mudancas([
            (numero, new ValorNovo(Texto: "001"), FormularioProcesso.ValorDaCaixa(numero, new ValorNovo(Texto: "001"), "001", "001")),
            (inscricao, new ValorNovo(Texto: "01011180077001"), FormularioProcesso.ValorDaCaixa(inscricao, new ValorNovo(Texto: "01011180077001"), "01011180077001", "01011180077001")),
            (local, new ValorNovo(Texto: "Rua\nCasa"), FormularioProcesso.ValorDaCaixa(local, new ValorNovo(Texto: "Rua\nCasa"), "Rua\rCasa", "Rua\rCasa")),
            (obs, ValorNovo.Vazio, FormularioProcesso.ValorDaCaixa(obs, ValorNovo.Vazio, "", "mudou"))
        ], novo: false);
        Assert.Equal([obs.Indice], valores.Keys);
        Assert.Equal("MUDOU", valores[obs.Indice].Texto);
        Assert.Equal(new ValorNovo(Numero: 2), FormularioProcesso.ValorDaCaixa(numero, ValorNovo.Vazio, "", "2"));
        Assert.Equal("01.01.118.0077.001", FormularioProcesso.ValorDaCaixa(inscricao, ValorNovo.Vazio, "", "01011180077001").Texto);
    }

    [Theory]
    [InlineData(ChaveColuna.Processo, "00123", "00123")]
    [InlineData(ChaveColuna.Inscricao, "01011180077001", "01.01.118.0077.001")]
    public void Identificadores_novos_preservam_zeros_mesmo_em_coluna_numerica(ChaveColuna chave, string texto, string esperado)
    {
        var c = new Coluna { Indice = 0, Titulo = chave.ToString(), Chave = chave, Tipo = TipoColuna.Numero };
        Assert.Equal(new ValorNovo(Texto: esperado), FormularioProcesso.ValorDaCaixa(c, ValorNovo.Vazio, "", texto));
    }

    [Fact]
    public void Sem_mudanca_nada_a_gravar_e_atualizacao_nao_muda()
    {
        var p = LeitorPlanilha.Ler(arquivo);
        var l = p.Linhas[0];
        var campos = p.Colunas.Where(c => c.Tipo != TipoColuna.Calculada).Select(c => (c, FormularioProcesso.ValorAtual(p, l, c), FormularioProcesso.ValorAtual(p, l, c)));
        Assert.Empty(FormularioProcesso.Mudancas(campos, novo: false, p.Coluna(ChaveColuna.Atualizacao), atualizacaoHoje: true, Hoje));
    }

    [Fact]
    public void Mudanca_marca_atualizacao_hoje_so_com_a_opcao_e_sem_data_escolhida()
    {
        var p = LeitorPlanilha.Ler(arquivo);
        var status = p.Coluna(ChaveColuna.Status)!;
        var at = p.Coluna(ChaveColuna.Atualizacao)!;
        var antesAt = new ValorNovo(Data: new DateTime(2026, 8, 18));
        (Coluna, ValorNovo, ValorNovo)[] soStatus = [(status, new ValorNovo(Texto: "EM ANÁLISE"), new ValorNovo(Texto: "DESPACHADO")), (at, antesAt, antesAt)];

        var com = FormularioProcesso.Mudancas(soStatus, novo: false, at, atualizacaoHoje: true, Hoje);
        Assert.Equal(new ValorNovo(Data: Hoje), com[at.Indice]);
        var sem = FormularioProcesso.Mudancas(soStatus, novo: false, at, atualizacaoHoje: false, Hoje);
        Assert.False(sem.ContainsKey(at.Indice));
        // A data escolhida no formulário vale mais que "hoje".
        var escolhida = new ValorNovo(Data: new DateTime(2026, 11, 30));
        var manual = FormularioProcesso.Mudancas([soStatus[0], (at, antesAt, escolhida)], novo: false, at, atualizacaoHoje: true, Hoje);
        Assert.Equal(escolhida, manual[at.Indice]);
    }

    [Fact]
    public void Processo_novo_grava_so_o_que_foi_preenchido()
    {
        var p = LeitorPlanilha.Ler(arquivo);
        var proc = p.Coluna(ChaveColuna.Processo)!;
        var obs = p.Coluna(ChaveColuna.Observacao)!;
        var m = FormularioProcesso.Mudancas([(proc, ValorNovo.Vazio, new ValorNovo(Texto: "123/2026")), (obs, ValorNovo.Vazio, ValorNovo.Vazio)], novo: true);
        Assert.Equal([proc.Indice], m.Keys);
        Assert.Equal("AGUARDANDO ANÁLISE", FormularioProcesso.ValorInicialNovo(p.Coluna(ChaveColuna.Status)!));
        Assert.Equal("BAIXA", FormularioProcesso.ValorInicialNovo(p.Coluna(ChaveColuna.Prioridade)!));
    }

    // ---------- ida e volta na planilha ----------

    [Fact]
    public void Menus_datas_e_observacao_gravam_e_voltam_iguais()
    {
        var p = LeitorPlanilha.Ler(arquivo);
        var l = p.Linhas.First(x => x.Aprovacao.Length == 0 && x.Data(ChaveColuna.Recebido) is null);
        Coluna C(ChaveColuna k) => p.Coluna(k)!;
        ValorNovo Antes(ChaveColuna k) => FormularioProcesso.ValorAtual(p, l, C(k));
        var aprov = FormularioProcesso.Menu(C(ChaveColuna.Aprovacao).Opcoes, l.Aprovacao);
        var prio = FormularioProcesso.Menu(C(ChaveColuna.Prioridade).Opcoes, l.Texto(ChaveColuna.Prioridade));
        var campos = new List<(Coluna, ValorNovo, ValorNovo)>
        {
            (C(ChaveColuna.Aprovacao), Antes(ChaveColuna.Aprovacao), FormularioProcesso.ValorDoMenu(aprov[FormularioProcesso.IndiceNoMenu(aprov, "NÃO APROVADO")])),
            (C(ChaveColuna.Prioridade), Antes(ChaveColuna.Prioridade), FormularioProcesso.ValorDoMenu(prio[FormularioProcesso.IndiceNoMenu(prio, "MÉDIA")])),
            (C(ChaveColuna.Recebido), Antes(ChaveColuna.Recebido), FormularioProcesso.ValorDaData(null, FormularioProcesso.LerData("5/11/26", Hoje).Data)),
            (C(ChaveColuna.Observacao), Antes(ChaveColuna.Observacao), FormularioProcesso.ValorDeTexto("enviado em 05/11/2026\rcorreção 01", true)),
        };
        var m = FormularioProcesso.Mudancas(campos, novo: false, C(ChaveColuna.Atualizacao), atualizacaoHoje: true, Hoje);
        GravadorPlanilha.Gravar(arquivo, [new Alteracao(l.Linha, l.Processo, m)], Path.Combine(pasta, "copias"));

        var relida = LeitorPlanilha.Ler(arquivo);
        var r = relida.Linhas.Single(x => x.Linha == l.Linha);
        Assert.Equal("NÃO APROVADO", r.Aprovacao);
        Assert.Equal("MÉDIA", r.Texto(ChaveColuna.Prioridade));
        Assert.Equal(new DateTime(2026, 11, 5), r.Data(ChaveColuna.Recebido));
        Assert.Equal(Hoje, r.Data(ChaveColuna.Atualizacao));
        Assert.Equal("ENVIADO EM 05/11/2026\nCORREÇÃO 01", r.Texto(ChaveColuna.Observacao));
        // Reaberto, o formulário mostra as mesmas escolhas e nada a gravar.
        var aprov2 = FormularioProcesso.Menu(relida.Coluna(ChaveColuna.Aprovacao)!.Opcoes, r.Aprovacao);
        Assert.Equal("NÃO APROVADO", aprov2[FormularioProcesso.IndiceNoMenu(aprov2, r.Aprovacao)].Rotulo);
        Assert.DoesNotContain(aprov2, i => i.ForaDaLista);
        var iguais = relida.Colunas.Where(c => c.Tipo != TipoColuna.Calculada).Select(c => (c, FormularioProcesso.ValorAtual(relida, r, c), FormularioProcesso.ValorAtual(relida, r, c)));
        Assert.Empty(FormularioProcesso.Mudancas(iguais, novo: false));
    }

    [Fact]
    public void Limpar_data_e_escolher_em_branco_apagam_a_celula()
    {
        var p = LeitorPlanilha.Ler(arquivo);
        var l = p.Linhas.First(x => x.Data(ChaveColuna.DataInicial) is not null && x.Status.Length > 0);
        var di = p.Coluna(ChaveColuna.DataInicial)!;
        var st = p.Coluna(ChaveColuna.Status)!;
        var menu = FormularioProcesso.Menu(st.Opcoes, l.Status);
        var m = FormularioProcesso.Mudancas(
            [(di, FormularioProcesso.ValorAtual(p, l, di), FormularioProcesso.ValorDaData(l.Data(ChaveColuna.DataInicial), FormularioProcesso.LerData("", Hoje).Data)),
             (st, FormularioProcesso.ValorAtual(p, l, st), FormularioProcesso.ValorDoMenu(menu[0]))], novo: false);
        Assert.Equal(2, m.Count);
        GravadorPlanilha.Gravar(arquivo, [new Alteracao(l.Linha, l.Processo, m)], Path.Combine(pasta, "copias"));
        var r = LeitorPlanilha.Ler(arquivo).Linhas.Single(x => x.Linha == l.Linha);
        Assert.Null(r.Data(ChaveColuna.DataInicial));
        Assert.Equal("", r.Status);
    }

    // ---------- inscrição imobiliária ----------

    [Fact]
    public void Inscricao_cria_a_coluna_na_planilha_grava_e_rele()
    {
        var p = LeitorPlanilha.Ler(arquivo);
        Assert.Null(p.Coluna(ChaveColuna.Inscricao));
        var nova = FormularioProcesso.ColunaDeInscricaoNova(p)!;
        Assert.Equal(p.Colunas.Max(c => c.Indice) + 1, nova.Indice);
        var l = p.Linhas[0];
        var antes = FormularioProcesso.ValorAtual(p, l, nova);
        Assert.True(antes.EhVazio);
        // Sem valor: nada muda e nenhuma coluna é criada.
        Assert.Empty(FormularioProcesso.Mudancas([(nova, antes, FormularioProcesso.ValorDeTexto("", false))], novo: false));
        var m = FormularioProcesso.Mudancas([(nova, antes, FormularioProcesso.ValorDeTexto(DadosDoProcesso.InscricaoParaPlanilha("01011180077001"), false))], novo: false);
        Assert.Equal(FormularioProcesso.TituloInscricao, FormularioProcesso.NovaColunaPara(p, m));
        GravadorPlanilha.Gravar(arquivo, [new Alteracao(l.Linha, l.Processo, m)], Path.Combine(pasta, "copias"), novaColuna: FormularioProcesso.NovaColunaPara(p, m));

        var r = LeitorPlanilha.Ler(arquivo);
        var col = r.Coluna(ChaveColuna.Inscricao);
        Assert.NotNull(col);
        Assert.Equal(nova.Indice, col!.Indice);
        Assert.Equal("01.01.118.0077.001", r.TextoDe(r.Linhas.Single(x => x.Linha == l.Linha), col));
        Assert.Equal(p.Linhas.Count, r.Linhas.Count);
        Assert.Null(FormularioProcesso.ColunaDeInscricaoNova(r));
        // As outras colunas continuam no lugar, com os mesmos valores.
        foreach (var c in p.Colunas) Assert.Equal(c.Titulo, r.Colunas.Single(x => x.Indice == c.Indice).Titulo);
        Assert.Equal(p.TextoDe(l, p.Coluna(ChaveColuna.Requerente)!), r.TextoDe(r.Linhas.Single(x => x.Linha == l.Linha), r.Coluna(ChaveColuna.Requerente)!));

        // Gravar de novo pedindo a coluna não cria outra.
        var l2 = r.Linhas[1];
        GravadorPlanilha.Gravar(arquivo, [new Alteracao(l2.Linha, l2.Processo, new Dictionary<int, ValorNovo> { [col.Indice] = new(Texto: "02.03.004.0005.006") })],
            Path.Combine(pasta, "copias"), novaColuna: FormularioProcesso.TituloInscricao);
        var r2 = LeitorPlanilha.Ler(arquivo);
        Assert.Single(r2.Colunas, c => c.Chave == ChaveColuna.Inscricao);
        Assert.Equal(r.Colunas.Count, r2.Colunas.Count);
        Assert.Equal("02.03.004.0005.006", r2.TextoDe(r2.Linhas.Single(x => x.Linha == l2.Linha), r2.Coluna(ChaveColuna.Inscricao)!));
    }

    [Theory]
    [InlineData("Inscrição", ChaveColuna.Inscricao)]
    [InlineData("INSCRIÇÃO IMOBILIÁRIA", ChaveColuna.Inscricao)]
    [InlineData("Inscrição municipal", ChaveColuna.Inscricao)]
    [InlineData("Insc. imobiliária", ChaveColuna.Inscricao)]
    public void Titulo_da_coluna_da_inscricao_e_reconhecido(string titulo, ChaveColuna chave) => Assert.Equal(chave, Planilha.ChaveDe(titulo));

    [Theory]
    [InlineData("INSCRIÇÃO IMOBILIÁRIA: 01.01.118.0077.001", "01011180077001")]
    [InlineData("Inscrição Imobiliária\r\n01011180077001", "01011180077001")]
    [InlineData("INSC. 02 03 004 0005 006 - LOTE 5", "02030040005006")]
    [InlineData("PROPRIETÁRIO: FULANO\nCPF 12345678901\nTEL 27999998888", null)] // números longos sem o rótulo não valem
    [InlineData("INSCRIÇÃO: A CONFIRMAR", null)]
    public void Inscricao_no_texto_do_carimbo(string texto, string? esperado) =>
        Assert.Equal(esperado, DadosDoProcesso.InscricaoNoTexto(texto));

    [Theory]
    [InlineData("BCI - FULANO DE TAL - 01011180077002.PDF", "01011180077002")]
    [InlineData("bci 02030040005006.pdf", "02030040005006")]
    [InlineData("PLANTA BAIXA 01011180077002.pdf", null)]
    [InlineData("BCI - FULANO.pdf", null)]
    public void Inscricao_do_nome_do_bci(string nome, string? esperado) => Assert.Equal(esperado, DadosDoProcesso.InscricaoDoBci(nome));

    [Fact]
    public void Inscricao_do_relatorio_vem_da_localizacao()
    {
        var json = """
            { "capa": { "quadros": [ { "titulo": "Localização", "destaque": "Rua Exemplo, 10", "apoio": "Lote 2" },
                                      { "titulo": "Autoria indicada", "destaque": "Fulana de Tal", "apoio": "Prancha 01" } ] },
              "localizacao": { "dados": [ { "rotulo": "Inscrição imobiliária", "valor": "01.01.118.0077.001" }, { "rotulo": "Lote", "valor": "2" } ] } }
            """u8;
        var d = DadosDoProcesso.DaCapa(json, "relatório x.json");
        Assert.Equal("Rua Exemplo, 10", d.Local);
        Assert.Equal("Fulana de Tal", d.Autor);
        Assert.Equal("01011180077001", d.Inscricao);
        Assert.Equal("relatório x.json", d.FonteInscricao);
        Assert.True(d.Completa);
        // Completar: o que falta vem da outra, o que já tem fica.
        var so = new Descoberta(null, null, "Outro Autor", "prancha", "99999999999999", "bci").Completar(d);
        Assert.Equal("Outro Autor", so.Autor);
        Assert.Equal("99999999999999", so.Inscricao);
        Assert.Equal("Rua Exemplo, 10", so.Local);
    }

    [Theory]
    [InlineData("01011180077001", "01.01.118.0077.001")]
    [InlineData("01.01.118.0077.001", "01.01.118.0077.001")]
    [InlineData("0101118077001", "0101118077001")] // 13 algarismos: fica como veio
    public void Inscricao_para_a_planilha(string entrada, string esperado) => Assert.Equal(esperado, DadosDoProcesso.InscricaoParaPlanilha(entrada));
}
