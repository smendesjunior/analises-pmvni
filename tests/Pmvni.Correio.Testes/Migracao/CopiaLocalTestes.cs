using Pmvni.Correio.Migracao;
using Pmvni.Correio.Testes.Transporte;

namespace Pmvni.Correio.Testes.Migracao;

public sealed class CopiaLocalTestes
{
    static string Mensagem(string? id, string de = "ana@exemplo.invalid") =>
        $"From: {de}\r\nTo: destino@exemplo.invalid\r\nSubject: Copia de teste\r\n" +
        "Date: Sun, 20 Dec 2026 11:10:00 -0300\r\nX-Mozilla-Status: 0006\r\nX-Mozilla-Keys: Prioridade\r\n" +
        (id == null ? "" : $"Message-ID: <{id}@exemplo.invalid>\r\n") + "\r\nconteudo\r\n";

    static CentralCorreio Abrir(PerfilSintetico perfil, Func<Conta, ICorreioRemoto> fabrica) =>
        new(new CofreCorreio(Path.Combine(perfil.Raiz, "Nativo")), (conta, _) => fabrica(conta));

    [Fact]
    public async Task NaoTransfereEntreContasNemRepeteOperacaoConcorrenteOuConfirmadaAposReabertura()
    {
        using var perfil = new PerfilSintetico();
        perfil.Preencher();
        perfil.Gravar("Mail/Local Folders/Sent/cur/local", Mensagem("confirmada"));
        var originais = perfil.Resumo(perfil.Perfil);
        var migrador = perfil.Migrador;
        var remoto = new ServidorEmMemoria();
        var outra = new ServidorEmMemoria();
        ICorreioRemoto Criar(Conta conta)
        {
            var servidor = conta.Id == "outra" ? outra : remoto;
            servidor.Conta = conta;
            return servidor;
        }
        var enviados = new PastaRemota("Sent", FuncaoPasta.Enviados);
        await using (var central = Abrir(perfil, Criar))
        {
            var item = Assert.Single((await migrador.ImportarAsync(central, null, default)).Pendentes);
            var inativa = Assert.Single(central.Opcoes.Contas);
            Assert.False(item.Permite(inativa));
            var conta = inativa with { Ativa = true };
            var outraConta = conta with { Id = "outra", Endereco = "bia@exemplo.invalid", Identidades = [] };
            await central.SalvarContaAsync(conta, new("teste", "teste"), default);
            await central.SalvarContaAsync(outraConta, new("teste", "teste"), default);
            Assert.False(item.Permite(outraConta));
            Assert.True(item.Permite(conta));
            Assert.Equal("Prioridade", item.Etiquetas);
            Assert.Equal("ana@exemplo.invalid", item.Remetente);
            Assert.NotNull(item.Data);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                migrador.RecuperarLocalAsync(central, item, outraConta, enviados, default));
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                migrador.RecuperarLocalAsync(central, item with { ContaSugerida = null }, outraConta, enviados, default));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                migrador.RecuperarLocalAsync(central, item, conta, enviados with { Funcao = FuncaoPasta.Comum }, default));
            Assert.Empty(remoto.Itens);
            Assert.Empty(outra.Itens);
            var resultados = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
                migrador.RecuperarLocalAsync(central, item, conta, enviados, default)));
            Assert.All(resultados, resultado => Assert.False(resultado.Conferir));
            Assert.Equal(resultados[0].Chave, resultados[1].Chave);
            var copia = Assert.Single(remoto.Itens).Value.Resumo;
            Assert.True(copia.Estrela);
            Assert.True(copia.Respondida);
            Assert.Equal("Prioridade", Assert.Single(copia.Etiquetas));
            Assert.Equal(1, remoto.Alteracoes);
            Assert.Equal(0, remoto.Submissoes);
            await remoto.AlterarAsync(copia.Chave, new(Estrela: false), default);
        }
        await using var reaberta = Abrir(perfil, Criar);
        await reaberta.IniciarAsync(default);
        var anterior = Assert.Single((await migrador.UltimoAsync(reaberta, default))!.Pendentes);
        var consulta = await migrador.DestinoAnteriorAsync(reaberta, anterior, default);
        Assert.True(consulta?.Confirmada);
        Assert.Equal("Sent", consulta!.Pasta);
        var ativa = reaberta.Opcoes.Contas.Single(c => c.Id == anterior.ContaSugerida);
        var resultado = await migrador.RecuperarLocalAsync(reaberta, anterior, ativa, enviados, default);
        Assert.NotNull(resultado.Chave);
        Assert.False(Assert.Single(remoto.Itens).Value.Resumo.Estrela);
        Assert.Equal(2, remoto.Alteracoes);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            migrador.RecuperarLocalAsync(reaberta, anterior, ativa, new("INBOX", FuncaoPasta.Entrada), default));
        await migrador.RestaurarAsync(reaberta, default);
        Assert.Single(remoto.Itens);
        Assert.Empty(outra.Itens);
        Assert.Equal(originais, perfil.Resumo(perfil.Perfil));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("perdida")]
    public async Task QuedaDepoisDaCopiaNaoRepeteAppendMesmoSemIdentificador(string? id)
    {
        using var perfil = new PerfilSintetico();
        perfil.Gravar("selecionada.eml", Mensagem(id));
        var migrador = perfil.Migrador;
        var remoto = new ServidorEmMemoria { PerderConfirmacao = true };
        await using var central = Abrir(perfil, _ => remoto);
        var item = Assert.Single((await migrador.ImportarAsync(central, null, default)).Pendentes);
        var conta = remoto.Conta;
        await central.SalvarContaAsync(conta, new("teste", "teste"), default);
        var pasta = new PastaRemota("Sent", FuncaoPasta.Enviados);
        var perdida = await migrador.RecuperarLocalAsync(central, item, conta, pasta, default);
        Assert.True(perdida.Conferir);
        Assert.Null(perdida.Chave);
        Assert.False((await migrador.DestinoAnteriorAsync(central, item, default))?.Confirmada);
        Assert.Single(remoto.Itens);
        remoto.PerderConfirmacao = false;
        var resultado = await migrador.RecuperarLocalAsync(central, item, conta, pasta, default);
        Assert.Equal(id != null, resultado.Chave.HasValue);
        Assert.True(resultado.Conferir);
        Assert.Single(remoto.Itens);
        Assert.Equal(0, remoto.Alteracoes);
        Assert.Equal(0, remoto.Submissoes);
        using var eml = new MemoryStream();
        await migrador.SalvarLocalAsync(item, eml, default);
        Assert.Equal(Mensagem(id), System.Text.Encoding.UTF8.GetString(eml.ToArray()));
    }

    [ComServidor]
    public async Task RecusaSinalizadaLiberaNovaTentativaEListaGmailAtualizaCatalogoSemEnviarSmtp()
    {
        using var perfil = new PerfilSintetico();
        perfil.Gravar("selecionada.eml", Mensagem("recusada", "ana@laboratorio.invalid"));
        await using var lab = await ServidorDeEnsaio.CriarAsync("--gmail");
        var remoto = lab.Sessao();
        await using var central = Abrir(perfil, _ => remoto);
        var migrador = perfil.Migrador;
        var item = Assert.Single((await migrador.ImportarAsync(central, null, default)).Pendentes);
        var conta = remoto.Conta;
        await central.SalvarContaAsync(conta, new("teste", "teste"), default);
        await remoto.CriarPastaAsync(null, "Prioridade", default);
        var pastas = await central.PastasAsync(conta.Id, default);
        Assert.Contains(central.Opcoes.Etiquetas, e => e.MarcadorGmail && e.Chave == "Prioridade");
        var destino = Assert.Single(pastas, p => p.Funcao == FuncaoPasta.Enviados);
        await lab.ControlarAsync("falhar-copia");
        var recusada = await migrador.RecuperarLocalAsync(central, item, conta, destino, default);
        Assert.True(recusada.Conferir);
        Assert.Null(recusada.Chave);
        Assert.Contains("recusou", recusada.Mensagem);
        Assert.Null(await migrador.DestinoAnteriorAsync(central, item, default));
        var resultado = await migrador.RecuperarLocalAsync(central, item, conta, destino, default);
        Assert.False(resultado.Conferir, resultado.Mensagem);
        var repetida = await migrador.RecuperarLocalAsync(central, item, conta, destino, default);
        Assert.Equal(resultado.Chave, repetida.Chave);
        var contadores = await lab.EstatisticasAsync();
        Assert.Equal(2, contadores["APPEND"]);
        Assert.Equal(0, contadores.GetValueOrDefault("submissoes"));
        await using var outra = lab.Sessao();
        var lida = await outra.ResumoAsync(resultado.Chave!.Value, default);
        Assert.False(lida.Lida);
        Assert.True(lida.Estrela);
        Assert.True(lida.Respondida);
        Assert.Contains("Prioridade", lida.Etiquetas);
    }
}
