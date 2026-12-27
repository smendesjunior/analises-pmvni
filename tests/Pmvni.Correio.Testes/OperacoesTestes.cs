namespace Pmvni.Correio.Testes;

public class OperacoesTestes
{
    readonly ServidorEmMemoria servidor = new();

    Resumo Colocar(uint uid, string conta = "a")
    {
        var chave = new Chave(conta, "INBOX", 4, uid);
        var item = new Resumo(chave, "Objeto " + uid, "equipe@teste.invalid", DateTimeOffset.UtcNow)
            { MessageId = uid + "@teste.invalid", ModSeq = 10, Etiquetas = ["original"] };
        servidor.Itens.Add(chave, (item, ""));
        return item;
    }

    [Fact]
    public void AtalhoUsaCatalogoDaListaEDaEntradaESubstituiSomenteResponsaveisExplicitos()
    {
        var alvo = Colocar(20) with { Etiquetas = ["processos=20ana", "urgente"] };
        var outra = Colocar(21) with { Etiquetas = ["arquivar"] };
        var acao = new AcaoRapida("a", "Repassar", ["processos=20bia", "Revisar", "arquivar"]);
        var alteracao = acao.Preparar(new(), alvo, [outra], ["PROCESSOS=20BIA", "revisar"]);
        Assert.NotNull(alteracao);
        Assert.Equal(acao.Etiquetas, alteracao.Adicionar);
        Assert.Equal(["processos=20ana"], alteracao.Remover ?? []);
        var categoria = acao with { Etiquetas = ["Revisar"] };
        Assert.Empty(categoria.Preparar(new(), alvo, [], ["revisar"])!.Remover!);
    }

    [Fact]
    public void AtalhoNaoAceitaMarcaDeOutraContaOuGrafiaDiferenteNoGmail()
    {
        var alvo = Colocar(20) with { MarcadoresGmail = true };
        var outra = Colocar(20, "b") with { Etiquetas = ["Equipe/A"] };
        var acao = new AcaoRapida("a", "Equipe", ["Equipe/A"]);
        var opcoes = new Preferencias { ContasGmail = ["a"] };
        Assert.Null(acao.Preparar(opcoes, alvo, [outra], []));
        Assert.Null(acao.Preparar(opcoes, outra, [], []));
        Assert.Null(acao.Preparar(opcoes, alvo with { Etiquetas = ["Equipe/a"] }, [], []));
        Assert.NotNull(acao.Preparar(opcoes, alvo with { Etiquetas = ["Equipe/A"] }, [], []));
    }

    [Fact]
    public async Task AcaoDeResultadoConfereOcorrenciaExataMesmoComMudancaDeSelecao()
    {
        var primeiro = Colocar(20);
        var segundo = Colocar(21);
        var op = new Operacoes(_ => servidor);
        var balanco = await op.AlterarAsync([segundo, segundo], new(Estrela: true), default);
        Assert.Single(balanco.Confirmadas);
        Assert.Equal(1, servidor.Alteracoes);
        Assert.False(servidor.Itens[primeiro.Chave].Resumo.Estrela);
        Assert.True(servidor.Itens[segundo.Chave].Resumo.Estrela);
        servidor.Itens[primeiro.Chave] = (primeiro with { MessageId = segundo.MessageId }, "");
        var excluida = await op.ExcluirAsync([primeiro], default);
        Assert.Equal(primeiro.Chave, Assert.Single(excluida.Falhas));
        Assert.Empty(excluida.Removidas);
        Assert.Equal(2, servidor.Itens.Count);
    }

    [Fact]
    public async Task AlteracaoDeTerceirosSoImpedeAsMarcasEmConflitoEReverteApenasOQueMudou()
    {
        var primeiro = Colocar(20);
        var segundo = Colocar(21);
        var op = new Operacoes(_ => servidor);
        await servidor.AlterarAsync(primeiro.Chave, new(Adicionar: ["outra"]), default);
        await servidor.AlterarAsync(segundo.Chave, new(Adicionar: ["prioridade"]), default);
        var alteradas = await op.AlterarAsync([primeiro, segundo], new(Adicionar: ["prioridade"], Remover: ["original"]), default);
        Assert.Equal(segundo.Chave, Assert.Single(alteradas.Falhas));
        Assert.Equal(primeiro.Chave, Assert.Single(alteradas.Confirmadas).Chave);
        await servidor.AlterarAsync(primeiro.Chave, new(Lida: true), default);
        var desfeita = Assert.Single((await op.DesfazerAsync(alteradas.Retornos, default)).Confirmadas);
        Assert.True(desfeita.Lida);
        Assert.Equal(["original", "outra"], desfeita.Etiquetas.Order());
        Assert.Contains("prioridade", servidor.Itens[segundo.Chave].Resumo.Etiquetas);
    }

    [Fact]
    public async Task MovimentoUsaNovoUidERejeitaDesfazerDepoisDeMudancaRemota()
    {
        var op = new Operacoes(_ => servidor);
        var primeira = Colocar(10);
        var segunda = Colocar(11);
        var balanco = await op.MoverAsync([primeira, segunda], "Archives", false, default);
        Assert.Equal(2, balanco.Retornos.Count);
        Assert.Equal(2, balanco.Removidas.Count);
        var movida = balanco.Confirmadas.Last();
        await servidor.AlterarAsync(movida.Chave, new(Estrela: true), default);
        var volta = await op.DesfazerAsync(balanco.Retornos, default);
        Assert.Equal(movida.Chave, Assert.Single(volta.Falhas));
        var nova = Assert.Single(volta.Confirmadas);
        Assert.Equal("INBOX", nova.Chave.Pasta);
        Assert.NotEqual(primeira.Chave.Uid, nova.Chave.Uid);
        Assert.Equal(primeira.MessageId, nova.MessageId);
        Assert.True(servidor.Itens[movida.Chave].Resumo.Estrela);
        Assert.Equal(3, servidor.Movimentos);
    }

    [Fact]
    public async Task CopiarMantemOrigemEIgnoraContaDiferenteSemOferecerExclusaoParaDesfazer()
    {
        var primeira = Colocar(10);
        var outra = Colocar(10, "b");
        var op = new Operacoes(_ => servidor);
        var balanco = await op.MoverAsync([primeira, outra], "Sent", true, default);
        Assert.Single(balanco.Confirmadas);
        Assert.Equal(outra.Chave, Assert.Single(balanco.Falhas));
        Assert.Empty(balanco.Retornos);
        Assert.Empty(balanco.Removidas);
        Assert.Equal(3, servidor.Itens.Count);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task DestinoSemUidOuComUidDeOutroItemNaoConfirmaNemOfereceDesfazer(bool copiar, bool semUid)
    {
        var original = Colocar(30);
        var alheia = original with { Chave = new("a", "Sent", 4, 332), Bytes = original.Bytes + 1 };
        servidor.Itens[alheia.Chave] = (alheia, "Outro conteúdo");
        servidor.RespostaMovimento = _ => semUid ? null : alheia.Chave;
        var op = new Operacoes(_ => servidor);
        var resposta = await op.MoverAsync([original], "Sent", copiar, default);
        Assert.Empty(resposta.Confirmadas);
        Assert.Empty(resposta.Retornos);
        Assert.Equal(original.Chave, Assert.Single(resposta.Falhas));
        Assert.NotNull(resposta.Aviso);
        Assert.Equal(copiar, servidor.Itens.ContainsKey(original.Chave));
        Assert.Equal(alheia, servidor.Itens[alheia.Chave].Resumo);
        Assert.Equal(1, servidor.Movimentos);
    }

    [Fact]
    public async Task DesfazerSemConfirmacaoDoDestinoNaoAssumeQueOutroItemFoiRestaurado()
    {
        var op = new Operacoes(_ => servidor);
        var original = Colocar(41);
        var outra = Colocar(42);
        var movimento = await op.MoverAsync([original], "Sent", false, default);
        servidor.RespostaMovimento = _ => outra.Chave;
        var desfeita = await op.DesfazerAsync(movimento.Retornos, default);
        Assert.Empty(desfeita.Confirmadas);
        Assert.Equal(Assert.Single(movimento.Confirmadas).Chave, Assert.Single(desfeita.Falhas));
        Assert.Equal(2, servidor.Movimentos);
        Assert.NotNull(desfeita.Aviso);
        Assert.Equal(outra, servidor.Itens[outra.Chave].Resumo);
    }

    [Fact]
    public async Task CanceladoAntesDeIniciarNaoAlteraServidor()
    {
        var op = new Operacoes(_ => servidor);
        var balanco = await op.ExcluirAsync([Colocar(5)], new CancellationToken(true));
        Assert.True(balanco.Interrompida);
        Assert.Single(servidor.Itens);
    }
}
