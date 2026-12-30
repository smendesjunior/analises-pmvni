using System.Text;
using MimeKit;
using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Testes.Transporte;

public sealed class CatalogoImapTestes
{
    const string Primeiro = """{"Versao":1,"Itens":[{"Chave":"norte","Nome":"Área Norte","Cor":"#123456"}]}""";
    const string Segundo = """{"Versao":1,"Itens":[{"Chave":"sul","Nome":"Sul","Cor":"#37485A"}]}""";

    static string? Ler(MimeMessage mensagem)
    {
        using var bytes = new MemoryStream();
        mensagem.WriteTo(bytes);
        bytes.Position = 0;
        return CorreioMailKit.DecodificarRegistro(bytes);
    }

    [Fact]
    public void LimiteEhEmUtf8ENaoEmCaracteres()
    {
        var exato = Primeiro.PadRight(32 * 1024 - (Encoding.UTF8.GetByteCount(Primeiro) - Primeiro.Length));
        using var mensagem = CorreioMailKit.RegistroCatalogo(exato);
        Assert.Equal(exato, Ler(mensagem));
        Assert.Empty(mensagem.To);
        Assert.Empty(mensagem.Cc);
        Assert.Empty(mensagem.Bcc);
        Assert.Throws<ArgumentException>(() => CorreioMailKit.RegistroCatalogo(exato + " "));
        Assert.Throws<ArgumentException>(() => CorreioMailKit.RegistroCatalogo("""{"Versao":2}"""));
        Assert.Throws<ArgumentException>(() => CorreioMailKit.RegistroCatalogo("""{"Versao":2,"Versao":1}"""));
        Assert.Throws<ArgumentException>(() => CorreioMailKit.RegistroCatalogo("texto"));
    }

    [Fact]
    public void RecusaMensagemRecebidaOuMeraCoincidenciaDeAssunto()
    {
        using var mensagem = CorreioMailKit.RegistroCatalogo(Primeiro);
        mensagem.Headers.Add(HeaderId.Received, "from mail.laboratorio.invalid");
        Assert.Null(Ler(mensagem));
        mensagem.Headers.Remove(HeaderId.Received);
        mensagem.To.Add(new MailboxAddress("", "bia@laboratorio.invalid"));
        Assert.Null(Ler(mensagem));
        mensagem.To.Clear();
        mensagem.Body = new TextPart("plain") { Text = Primeiro };
        Assert.Null(Ler(mensagem));
    }

    [ComServidor]
    public Task DuasSessoesDaContaCompartilhamApenasORegistroNovo() => DuasSessoes("--incremental");

    [ComServidor]
    public Task PastaFicaNoNamespacePessoalDoUsuario() => DuasSessoes("--espacos", "INBOX.");

    [ComServidor]
    public Task ServidorSemUidPlusNaoRepeteAppend() => DuasSessoes("--minimo");

    [ComServidor]
    public async Task EstacaoNovaObtemResponsavelDaContaSemEdicaoLocalNemPaginaAberta()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--incremental");
        await using var origem = lab.Sessao();
        var outra = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var ct = prazo.Token;
        var etiqueta = new Etiqueta("pc1", "equipeazul", "PROCESSOS JÚNIOR", "#2563EB", TipoEtiqueta.Responsavel);
        await CatalogoCompartilhado.SincronizarAsync(CatalogoCompartilhado.Editar(new(), etiqueta), "pc1", origem, ct);
        await using var central = new CentralCorreio(new(Path.Combine(lab.Raiz, "Novo")), (_, _) => outra);
        await central.SalvarContaAsync(outra.Conta, new("teste", "teste"), ct);
        while (central.Opcoes.Etiquetas.Length == 0) await Task.Delay(50, ct);
        var recebida = Assert.Single(central.Opcoes.Etiquetas, e => e.Chave == etiqueta.Chave);
        Assert.Equal(outra.Conta.Id, recebida.ContaId);
        Assert.Equal(etiqueta.Nome, recebida.Nome);
        Assert.Equal(etiqueta.Cor, recebida.Cor);
        Assert.Equal(etiqueta.Tipo, recebida.Tipo);
        Assert.Equal(1, (await lab.EstatisticasAsync())["APPEND"]);
        var original = Assert.Single((await outra.PaginaAsync("INBOX", null, 1, ct)).Itens);
        await origem.AlterarAsync(original.Chave, new(Adicionar: [etiqueta.Chave]), ct);
        var marcada = Assert.Single((await AtualizacaoDaLista.ConferirAsync(outra, [original], ct)).Confirmadas);
        Assert.Contains(recebida.Chave, marcada.Etiquetas);
        await origem.AlterarAsync(original.Chave, new(Remover: [etiqueta.Chave]), ct);
        var limpa = Assert.Single((await AtualizacaoDaLista.ConferirAsync(outra, [marcada], ct)).Confirmadas);
        Assert.DoesNotContain(recebida.Chave, limpa.Etiquetas);
    }

    [ComServidor]
    public async Task ContaJaConectadaPublicaCorSemAbrirPaginaDeEmail()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--incremental");
        var pc1 = lab.Sessao();
        await using var pc2 = lab.Sessao();
        await using var central = new CentralCorreio(new(Path.Combine(lab.Raiz, "Nativo")), (_, _) => pc1)
            { IntervaloCatalogo = TimeSpan.FromMilliseconds(500) };
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = prazo.Token;
        await central.SalvarContaAsync(pc1.Conta, new("teste", "teste"), ct);
        while (central.EstadoAtual(pc1.Conta.Id)?.Aviso.Online != true) await Task.Delay(50, ct);
        var cor = new Etiqueta(pc1.Conta.Id, "dono", "Equipe", "#008660", TipoEtiqueta.Responsavel);
        await central.AlterarAsync(p => CatalogoCompartilhado.Editar(p, cor), ct);
        while ((await lab.EstatisticasAsync()).GetValueOrDefault("APPEND") == 0) await Task.Delay(50, ct);
        var segunda = await CatalogoCompartilhado.SincronizarAsync(new(), "caixa", pc2, ct);
        Assert.Equal(cor.Cor, Assert.Single(segunda.Etiquetas).Cor);
        segunda = CatalogoCompartilhado.Editar(segunda, segunda.Etiquetas[0] with { Cor = "#454545" }, somenteCor: true);
        await CatalogoCompartilhado.SincronizarAsync(segunda, "caixa", pc2, ct);
        // Nenhuma ação local, nova mensagem ou reabertura da caixa no primeiro PC.
        while (central.Opcoes.Etiquetas[0].Cor != "#454545") await Task.Delay(50, ct);
        var dados = await lab.EstatisticasAsync();
        Assert.Equal(2, dados["APPEND"]);
        foreach (var comando in new[] { "STORE", "COPY", "MOVE", "DELETE", "EXPUNGE", "SUBSCRIBE", "incompativeis" })
            Assert.Equal(0, dados.GetValueOrDefault(comando));
    }

    [ComServidor]
    public async Task MetadadosEditadosEmUmaEstacaoChegamNaOutraPelaMesmaCaixa()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--incremental");
        await using var pc1 = lab.Sessao();
        await using var pc2 = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = prazo.Token;
        var casa = new Preferencias { Contas = [pc1.Conta with { Id = "casa" }] };
        var trabalho = new Preferencias { Contas = [pc2.Conta with { Id = "trabalho" }] };
        var etiqueta = new Etiqueta("casa", "Equipe=20Norte", "Área Norte", "#2563EB", TipoEtiqueta.Responsavel, 8);
        casa = CatalogoCompartilhado.Editar(casa, etiqueta);
        casa = await CatalogoCompartilhado.SincronizarAsync(casa, "casa", pc1, ct);
        trabalho = await CatalogoCompartilhado.SincronizarAsync(trabalho, "trabalho", pc2, ct);
        var recebida = Assert.Single(trabalho.Etiquetas);
        Assert.Equal("trabalho", recebida.ContaId);
        Assert.Equal(etiqueta.Nome, recebida.Nome);
        Assert.Equal(etiqueta.Tipo, recebida.Tipo);
        Assert.Equal(etiqueta.Ordem, recebida.Ordem);
        trabalho = CatalogoCompartilhado.Editar(trabalho, recebida with { Cor = "#CD333C" }, somenteCor: true);
        trabalho = await CatalogoCompartilhado.SincronizarAsync(trabalho, "trabalho", pc2, ct);
        casa = await CatalogoCompartilhado.SincronizarAsync(casa, "casa", pc1, ct);
        Assert.Equal("#CD333C", Assert.Single(casa.Etiquetas).Cor);
        Assert.Empty(casa.EdicoesEtiquetas);
        Assert.Empty(trabalho.EdicoesEtiquetas);
        Assert.Equal(2, (await lab.EstatisticasAsync())["APPEND"]);
    }

    static async Task DuasSessoes(string modo, string prefixo = "")
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync(modo);
        await using var pc1 = lab.Sessao();
        await using var pc2 = lab.Sessao();
        await using var outra = lab.Sessao(1);
        ICatalogoRemoto a = pc1, b = pc2, c = outra;
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ct = prazo.Token;
        var nome = prefixo + CorreioMailKit.NomeCatalogo;
        var pastas = (await pc2.PastasAsync(ct)).Select(p => p.Nome).ToArray();
        Assert.Empty(await b.LerCatalogoAsync(ct));
        Assert.DoesNotContain(await pc2.PastasAsync(ct), p => p.Nome == nome);
        await a.AcrescentarCatalogoAsync(Primeiro, ct);
        Assert.Equal(Primeiro, Assert.Single(await a.LerCatalogoAsync(ct)));
        Assert.Equal(Primeiro, Assert.Single(await b.LerCatalogoAsync(ct)));
        Assert.Equal(pastas, (await pc2.PastasAsync(ct)).Select(p => p.Nome));
        Assert.Empty(await c.LerCatalogoAsync(ct));
        var antes = await lab.EstatisticasAsync();
        Assert.Equal(Primeiro, Assert.Single(await b.LerCatalogoAsync(ct)));
        var semMudanca = await lab.EstatisticasAsync();
        Assert.Equal(antes["FETCH"], semMudanca["FETCH"]);
        await a.AcrescentarCatalogoAsync(Segundo, ct);
        Assert.Equal([Primeiro, Segundo], await b.LerCatalogoAsync(ct));
        var depois = await lab.EstatisticasAsync();
        Assert.Equal(1, depois["corpos"] - semMudanca["corpos"]);
        Assert.Equal(2, depois["APPEND"]);
        foreach (var comando in new[] { "STORE", "COPY", "MOVE", "DELETE", "EXPUNGE", "SUBSCRIBE", "incompativeis" })
            Assert.Equal(0, depois.GetValueOrDefault(comando));
        Assert.Empty((await pc2.BuscarAsync(nome, new ConsultaRemota(), null, 1, ct)).Itens);
        Assert.Empty(await pc2.NaoLidasDaPastaAsync(nome, null, ct));
        await lab.ControlarAsync("uidvalidity", pasta: nome);
        Assert.Equal([Primeiro, Segundo], await b.LerCatalogoAsync(ct));
        Assert.Equal(2, (await lab.EstatisticasAsync())["corpos"] - depois["corpos"]);
    }

    [ComServidor]
    public async Task PastaComEmailDoUsuarioContinuaVisivelEIntacta()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var conta = lab.Sessao();
        ICatalogoRemoto catalogo = conta;
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = prazo.Token;
        const string nome = CorreioMailKit.NomeCatalogo;
        await conta.CriarPastaAsync(null, nome, ct);
        Assert.Contains(await conta.PastasAsync(ct), p => p.Nome == nome);
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalogo.AcrescentarCatalogoAsync(Primeiro, ct));
        await lab.ControlarAsync("receber", pasta: nome);
        Assert.Empty(await catalogo.LerCatalogoAsync(ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalogo.AcrescentarCatalogoAsync(Primeiro, ct));
        Assert.Contains(await conta.PastasAsync(ct), p => p.Nome == nome);
        Assert.Single((await conta.BuscarAsync(nome, new ConsultaRemota(), null, 1, ct)).Itens);
        var dados = await lab.EstatisticasAsync();
        Assert.Equal(0, dados.GetValueOrDefault("APPEND"));
        Assert.Equal(0, dados.GetValueOrDefault("corpos"));
    }

    [ComServidor]
    public async Task GmailIdentificaDuplicataConfirmadaSemOcultarMensagensComuns()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--gmail");
        await using var conta = lab.Sessao();
        ICatalogoRemoto catalogo = conta;
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = prazo.Token;
        const string nome = CorreioMailKit.NomeCatalogo;
        using var registro = CorreioMailKit.RegistroCatalogo(Primeiro);
        await conta.CriarPastaAsync(null, nome, ct);
        await conta.AnexarAsync(nome, registro, false, ct);
        // O simulador usa o mesmo X-GM-MSGID para cópias de um mesmo Message-ID.
        await lab.ControlarAsync("receber", pasta: "Archives");
        await conta.AnexarAsync("Archives", registro, false, ct);
        Assert.Equal(Primeiro, Assert.Single(await catalogo.LerCatalogoAsync(ct)));
        Assert.DoesNotContain(await conta.PastasAsync(ct), p => p.Nome == nome);
        var pagina = Assert.Single((await conta.PaginaAsync("Archives", null, 1, ct)).Itens);
        Assert.NotEqual(nome, pagina.Assunto);
        var busca = Assert.Single((await conta.BuscarAsync("Archives", new ConsultaRemota(), null, 1, ct)).Itens);
        Assert.Equal(pagina.Chave, busca.Chave);
        var auxiliar = ConsultaEmSegundoPlano.Para(conta);
        var pesquisa = await auxiliar.BuscarAsync("Archives", new ConsultaRemota(), null, 1, ct);
        Assert.Equal(pagina.Chave, Assert.Single(pesquisa.Itens).Chave);
        await lab.ControlarAsync("receber", pasta: nome);
        Assert.Contains(await conta.PastasAsync(ct), p => p.Nome == nome);
        Assert.Single((await conta.PaginaAsync(nome, null, 10, ct)).Itens);
        Assert.Single((await conta.BuscarAsync(nome, new ConsultaRemota(), null, 10, ct)).Itens);
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalogo.AcrescentarCatalogoAsync(Segundo, ct));
    }
}
