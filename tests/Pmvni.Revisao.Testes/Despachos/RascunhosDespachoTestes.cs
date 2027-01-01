using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public sealed class RascunhosDespachoTestes : IDisposable
{
    readonly string raiz = Path.Combine(Path.GetTempPath(), "rascunhos-" + Guid.NewGuid().ToString("N"));
    const string Pasta = @"C:\Processos\2099\0001 - 2099 - TESTE";
    const string Outra = @"C:\Documentos\Despachos sem processo";
    const string Pacote = Pasta + @"\base.rpmvni";
    static readonly DateTimeOffset Hoje = new(2099, 2, 1, 11, 30, 0, TimeSpan.FromHours(-3));
    const TipoDespacho Tipo = TipoDespacho.Correcao;

    static RascunhoDespacho Novo(TipoDespacho tipo = Tipo) => ConteudoDespacho.MontarEmBranco(tipo,
        new InfoModelo(tipo, "Assunto", "GRUPO", 0, []), new DateOnly(2099, 2, 1), "0001/2099", "Teste");

    [Fact]
    public void lista_pela_ultima_edicao_e_descarta_so_o_tipo_e_processo_escolhidos()
    {
        Assert.Empty(RascunhosGuardados.Listar(raiz).Itens);
        var r = Novo();
        r.AdicionarExigencia("Apresentar planta.");
        Assert.True(RascunhosGuardados.Gravar(raiz, Pasta, Tipo, r, Pacote, Hoje));
        Assert.True(RascunhosGuardados.Gravar(raiz, Outra, Tipo, r, null, Hoje.AddMinutes(1)));
        var a = Novo(TipoDespacho.Aprovacao);
        a.DefinirArea("15");
        Assert.True(RascunhosGuardados.Gravar(raiz, Pasta, a.Tipo, a, null, Hoje.AddMinutes(-1)));
        var lista = RascunhosGuardados.Listar(raiz);
        Assert.Empty(lista.Avisos);
        Assert.Equal(3, lista.Itens.Count);
        Assert.Equal(Outra, lista.Itens[0].PastaProcesso);
        Assert.Null(lista.Itens[0].Relatorio);
        var escolhido = lista.Itens[1];
        Assert.Equal(Pacote, escolhido.Relatorio);
        Assert.Equal("0001/2099", escolhido.Protocolo);
        Assert.Equal("Teste", escolhido.Requerente);
        Assert.True(RascunhosGuardados.Descartar(raiz, escolhido));
        Assert.Null(RascunhosGuardados.Ler(raiz, Pasta, Tipo));
        Assert.True(RascunhosGuardados.Ler(raiz, Outra, Tipo)!.Estado.Igual(r.Salvar()));
        Assert.True(RascunhosGuardados.Ler(raiz, Pasta, a.Tipo)!.Estado.Igual(a.Salvar()));
    }

    [Fact]
    public void retomar_usa_a_pasta_exata_e_a_base_escolhida_inclusive_quando_nao_ha_relatorio()
    {
        var p = new Processo(Directory.CreateDirectory(Path.Combine(raiz, "origem")).FullName, "Origem", 1, 2099, "Teste");
        var avulsa = Directory.CreateDirectory(Path.Combine(raiz, "sem processo")).FullName;
        var outro = p with { Pasta = Directory.CreateDirectory(Path.Combine(raiz, "outra")).FullName };
        var hoje = new DateOnly(2099, 2, 1);
        var ficha = new FichaRascunho(p.Pasta, Tipo, Hoje, Pacote, "0001/2099", "Teste", "");
        var sugerida = FluxoNovoDespacho.Retomar(ficha, [outro, p], avulsa, hoje);
        Assert.Equal(p, sugerida.Processo);
        Assert.Equal(Pacote, sugerida.Pacote);
        Assert.Null(FluxoNovoDespacho.Retomar(ficha, [outro], avulsa, hoje).Processo);
        Assert.Null(FluxoNovoDespacho.Retomar(ficha with { Relatorio = null }, [p], avulsa, hoje).Pacote);
        var livre = FluxoNovoDespacho.Retomar(ficha with { PastaProcesso = avulsa, Relatorio = null }, [], avulsa, hoje);
        Assert.Equal(avulsa, livre.Processo!.Pasta);
        Assert.Null(livre.Pacote);
    }

    [Fact]
    public void arquivo_com_marca_utf8_e_relatorio_vazio_volta_sem_base()
    {
        var r = Novo();
        r.AdicionarExigencia("Área da edificação.");
        Assert.True(RascunhosGuardados.Gravar(raiz, Pasta, Tipo, r, null, Hoje));
        var arquivo = RascunhosGuardados.Caminho(raiz, Pasta, Tipo);
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(arquivo))!;
        json["relatorio"] = "";
        File.WriteAllText(arquivo, json.ToJsonString(), new System.Text.UTF8Encoding(true));
        var salvo = RascunhosGuardados.Ler(raiz, Pasta, Tipo);
        Assert.NotNull(salvo);
        Assert.Null(salvo.Relatorio);
        Assert.True(salvo.Estado.Igual(r.Salvar()));
        Assert.True(RascunhosGuardados.Descartar(raiz, salvo.Ficha));
    }

    [Fact]
    public void arquivo_trocado_ou_danificado_nao_se_passa_por_outro_nem_impede_a_listagem()
    {
        Assert.True(RascunhosGuardados.Gravar(raiz, Pasta, Tipo, Novo(), null, Hoje));
        var certo = RascunhosGuardados.Caminho(raiz, Pasta, Tipo);
        var trocado = RascunhosGuardados.Caminho(raiz, Outra, Tipo);
        File.Copy(certo, trocado);
        File.WriteAllText(RascunhosGuardados.Caminho(raiz, Outra, TipoDespacho.Entrega), "{");
        File.WriteAllText(certo + ".tmp", "{}");
        var itens = RascunhosGuardados.Listar(raiz);
        Assert.Equal(Pasta, Assert.Single(itens.Itens).PastaProcesso);
        Assert.Null(RascunhosGuardados.Ler(raiz, Outra, Tipo));
        Assert.Equal(2, itens.Avisos.Count);
        Assert.True(File.Exists(trocado));
    }

    [Fact]
    public void abrir_e_fechar_sem_editar_preserva_a_data_e_nao_ressuscita_um_descarte()
    {
        var r = Novo();
        var gravacao = new SalvamentoRascunho(Pasta, Tipo, null);
        Assert.True(gravacao.Salvar(raiz, r, null, Hoje));
        Assert.Empty(RascunhosGuardados.Listar(raiz).Itens);
        r.DefinirCabecalho("assunto", "Alteração manual");
        Assert.True(gravacao.Salvar(raiz, r, null, Hoje));
        var guardado = RascunhosGuardados.Ler(raiz, Pasta, Tipo)!;
        var reaberto = new SalvamentoRascunho(Pasta, Tipo, guardado);
        reaberto.Reconhecer(r, null);
        Assert.True(reaberto.Salvar(raiz, r, null, Hoje.AddDays(1)));
        var ficha = Assert.Single(RascunhosGuardados.Listar(raiz).Itens);
        Assert.Equal(Hoje, ficha.GravadoEm);
        Assert.True(RascunhosGuardados.Descartar(raiz, ficha));
        Assert.False(reaberto.Salvar(raiz, r, null, Hoje.AddDays(2)));
        Assert.Empty(RascunhosGuardados.Listar(raiz).Itens);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Sem_nova_edicao_confere_revisao_e_preserva_alteracao_externa(bool excluir)
    {
        var r = Novo();
        r.DefinirCabecalho("assunto", "Antes");
        var editor = new SalvamentoRascunho(Pasta, Tipo, null);
        Assert.True(editor.Salvar(raiz, r, null, Hoje));
        var destino = RascunhosGuardados.Caminho(raiz, Pasta, Tipo);
        if (excluir) File.Delete(destino);
        else File.WriteAllText(destino, "externo");
        Assert.False(editor.Salvar(raiz, r, null, Hoje));
        Assert.Equal(excluir ? null : "externo", File.Exists(destino) ? File.ReadAllText(destino) : null);
        Assert.Equal(excluir, editor.RecuperarAusente(raiz, r, null, Hoje));
        if (excluir) Assert.True(RascunhosGuardados.Ler(raiz, Pasta, Tipo)!.Estado.Igual(r.Salvar()));
        else Assert.Equal("externo", File.ReadAllText(destino));
    }

    [Theory]
    [InlineData(true, false, true, false, true, false)]
    [InlineData(false, true, true, false, true, true)]
    [InlineData(false, false, true, false, false, false)]
    [InlineData(false, false, false, false, true, false)]
    [InlineData(false, false, false, true, false, true)]
    public async Task Saida_pela_fila_ou_imediata_exige_salvar_ou_descarte_confirmado(
        bool gravando, bool preparando, bool salvar, bool descartar, bool disco, bool podeSair)
    {
        var salvou = false;
        var confirmou = false;
        var saiu = await SaidaDespacho.ResolverAsync(gravando, preparando, avulso: true,
            () => Task.FromResult(salvar ? DecisaoDespacho.Salvar : descartar ? DecisaoDespacho.Descartar : DecisaoDespacho.Continuar),
            () => Task.FromResult(salvou = disco),
            () => Task.FromResult(confirmou = descartar));
        Assert.Equal(podeSair, saiu);
        Assert.Equal(!gravando && salvar && disco, salvou);
        Assert.Equal(descartar, confirmou);
    }

    [Fact]
    public void outra_janela_mudou_o_texto_com_mesma_data_e_tamanho_preserva_a_versao_nova()
    {
        var r = Novo();
        r.DefinirCabecalho("assunto", "Antes");
        var editor = new SalvamentoRascunho(Pasta, Tipo, null);
        Assert.True(editor.Salvar(raiz, r, Pacote, Hoje));
        var ficha = Assert.Single(RascunhosGuardados.Listar(raiz).Itens);
        r.DefinirCabecalho("assunto", "Outro");
        Assert.True(RascunhosGuardados.Gravar(raiz, Pasta, Tipo, r, Pacote, Hoje));
        Assert.False(RascunhosGuardados.Descartar(raiz, ficha));
        Assert.False(editor.Salvar(raiz, r, Pacote, Hoje.AddHours(1)));
        Assert.False(editor.Apagar(raiz));
        Assert.True(RascunhosGuardados.Ler(raiz, Pasta, Tipo)!.Estado.Igual(r.Salvar()));
    }

    [Fact]
    public void falha_de_disco_preserva_o_original_e_tenta_novamente_ao_sair()
    {
        var r = Novo();
        r.DefinirCabecalho("assunto", "Inicial");
        var editor = new SalvamentoRascunho(Pasta, Tipo, null);
        Assert.True(editor.Salvar(raiz, r, null, Hoje));
        var inicial = r.Salvar();
        r.DefinirCabecalho("assunto", "Segunda edição");
        var caminho = RascunhosGuardados.Caminho(raiz, Pasta, Tipo);
        using (File.Open(caminho, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(editor.Salvar(raiz, r, null, Hoje));
            Assert.False(editor.Apagar(raiz));
        }
        Assert.True(RascunhosGuardados.Ler(raiz, Pasta, Tipo)!.Estado.Igual(inicial));
        Assert.True(editor.Salvar(raiz, r, null, Hoje));
        Assert.True(RascunhosGuardados.Ler(raiz, Pasta, Tipo)!.Estado.Igual(r.Salvar()));
        // Desfazer até o estado original retira apenas a cópia deste despacho.
        r.Restaurar(Novo().Salvar());
        Assert.True(editor.Salvar(raiz, r, null, Hoje));
        Assert.Empty(Directory.GetFiles(raiz));
    }

    [Fact]
    public void caminho_na_raiz_do_disco_preserva_separador_e_coincide_com_barra_final()
    {
        var raizDisco = Path.GetPathRoot(raiz)!; // ex.: "C:\"
        Assert.Equal(
            RascunhosGuardados.Caminho(raiz, raizDisco, Tipo),
            RascunhosGuardados.Caminho(raiz, raizDisco + Path.DirectorySeparatorChar, Tipo));
        var limpo = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raizDisco));
        Assert.EndsWith(Path.DirectorySeparatorChar.ToString(), limpo, StringComparison.Ordinal);
        Assert.Equal(Path.Combine(raizDisco, "DESPACHO.DOCX"), Path.Combine(limpo, "DESPACHO.DOCX"));
    }

    public void Dispose()
    {
        if (Directory.Exists(raiz)) Directory.Delete(raiz, true);
    }
}
