using MimeKit;
using Pmvni.Correio.Testes.Migracao;
using Pmvni.Correio.Transporte;
namespace Pmvni.Correio.Testes.Transporte;

public sealed class RevalidacaoEntregaTestes
{
    static MimeMessage Mensagem(string assunto, string texto = "Corpo de prova")
    {
        var m = new MimeMessage
        {
            Subject = assunto,
            Date = DateTimeOffset.Now,
            MessageId = "auditoria@laboratorio.invalid",
            Body = new TextPart("plain") { Text = texto }
        };
        m.From.Add(MailboxAddress.Parse("ana@laboratorio.invalid"));
        m.To.Add(MailboxAddress.Parse("bia@laboratorio.invalid"));
        return m;
    }

    [ComServidor]
    public async Task RecusaDeUmDestinatarioComQuedaAposDataPermiteConferirDemais()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        await using var destino = lab.Sessao(1);
        var cofre = new CofreCorreio(Path.Combine(lab.Raiz, "cofre"));
        var e = new Entrega(cofre, _ => remoto);
        using var m = Mensagem("INDEFINIDO");
        m.Cc.Add(MailboxAddress.Parse("recusado@laboratorio.invalid"));
        var draft = await e.SalvarRascunhoAsync("0", m, null, 1, default);
        Assert.Equal(EstadoEnvio.AConfirmar, (await e.EnviarAsync("0", m, draft, null, default)).Estado);
        var r = new Entrega(cofre, _ => remoto);
        var p = Assert.Single(await r.PendentesAsync("0", default));
        Assert.Equal(AceiteSmtp.Incerto, p.Aceite);
        Assert.Equal("recusado@laboratorio.invalid", Assert.Single(p.Recusados));
        Assert.NotNull(await destino.ProcurarMessageIdAsync("INBOX", p.Id, default));
        Assert.Equal(EstadoEnvio.AConfirmar, (await r.ReconciliarAsync("0", p.Id, true, default)).Estado);
        Assert.Null(await remoto.ProcurarMessageIdAsync("Sent", p.Id, default));
        Assert.True((await remoto.ResumoAsync(draft, default)).Rascunho);
        await Assert.ThrowsAsync<InvalidOperationException>(() => r.ConfirmarRecebimentoAsync("0", p.Id, default));
        var manual = await r.ConfirmarRecebimentoAsync("0", p.Id, default, confirmarNaoRecusados: true);
        Assert.Equal(EstadoEnvio.Parcial, manual.Estado);
        var parcial = Assert.Single(await r.PendentesAsync("0", default));
        Assert.True(parcial.CopiaConfirmada);
        Assert.Equal(AceiteSmtp.Parcial, parcial.Aceite);
        Assert.Equal("recusado@laboratorio.invalid", Assert.Single(parcial.Recusados));
        Assert.True((await remoto.ResumoAsync(draft, default)).Rascunho);
        await r.ResolverAposRevisaoAsync("0", p.Id, default);
        Assert.Empty(await r.PendentesAsync("0", default));
        Assert.Equal(1, (await lab.EstatisticasAsync())["submissoes"]);
    }

    [ComServidor]
    public Task TrocaDeResponsavelImapRevalidaTudo() => TrocaDeResponsavelValidaAsDuasPartesNoMesmoFetchFinal("");

    [ComServidor]
    public Task TrocaDeResponsavelGmailRevalidaTudo() => TrocaDeResponsavelValidaAsDuasPartesNoMesmoFetchFinal("--gmail");

    static async Task TrocaDeResponsavelValidaAsDuasPartesNoMesmoFetchFinal(string modo)
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync(modo);
        await using var remoto = lab.Sessao();
        var m = (await remoto.PaginaAsync("INBOX", null, 1, default)).Itens[0];
        var antes = await remoto.AlterarAsync(m.Chave, new(Adicionar: ["anterior-lab"]), default);
        Assert.Contains("anterior-lab", antes.Etiquetas);
        await lab.ControlarAsync("alterar-responsavel");
        var op = new Operacoes(_ => remoto);
        var balanco = await op.AlterarAsync([antes], new(Adicionar: ["novo-lab"], Remover: ["anterior-lab"]), default);
        await using var outra = lab.Sessao();
        var atual = await outra.ResumoAsync(m.Chave, default);
        Assert.Equal(1, (await lab.EstatisticasAsync())["interferencias"]);
        Assert.DoesNotContain("anterior-lab", atual.Etiquetas);
        Assert.DoesNotContain("novo-lab", atual.Etiquetas);
        Assert.True(balanco.Confirmadas.Count == 0 && balanco.Falhas.Count == 1 && balanco.Retornos.Count == 0,
            $"Servidor sem ambas as marcas, aplicativo informou {balanco.Confirmadas.Count} sucesso(s), {balanco.Falhas.Count} falha(s), {balanco.Retornos.Count} desfazer.");
    }

    [ComServidor]
    public async Task NaoDescartaUltimaRecuperacaoSeCopiaTemCorpoEAnexosDiferentes()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        var cofre = new CofreCorreio(Path.Combine(lab.Raiz, "cofre"));
        var e = new Entrega(cofre, _ => remoto);
        using var m = Mensagem("Parecer", "Versão definitiva assinada");
        var corpo = new BodyBuilder { TextBody = "Versão definitiva assinada" };
        corpo.Attachments.Add("parecer-definitivo.pdf", new byte[4300]);
        m.Body = corpo.ToMessageBody();
        var draft = await e.SalvarRascunhoAsync("0", m, null, 1, default);
        await lab.ControlarAsync("falhar-copia");
        Assert.Equal(EstadoEnvio.CopiaPendente, (await e.EnviarAsync("0", m, draft, null, default)).Estado);
        using var obsoleta = Mensagem(m.Subject!, "Sem o anexo, texto anterior.");
        obsoleta.Date = m.Date;
        var errada = await remoto.AnexarAsync("Sent", obsoleta, false, default);
        Assert.NotNull(errada);
        Assert.Empty((await remoto.ResumoAsync(errada.Value, default)).Anexos);
        var r = new Entrega(cofre, _ => remoto);
        await Assert.ThrowsAsync<InvalidOperationException>(() => r.ReconciliarAsync("0", m.MessageId!, true, default));
        Assert.True((await r.PendentesAsync("0", default)).Count == 1, "Aceitou a cópia sem o anexo, apagou a pendência.");
        Assert.True((await remoto.ResumoAsync(draft, default)).Rascunho);
        using var copia = await r.LerPendenteAsync("0", m.MessageId!, default);
        Assert.Single(copia!.Attachments);
        Assert.Equal(1, (await lab.EstatisticasAsync())["submissoes"]);
    }

    [ComServidor]
    public async Task MigracaoNaoAplicaMarcasAOutraMensagemQueApareceEntreAsDuasBuscas()
    {
        using var perfil = new PerfilSintetico();
        perfil.Gravar("item-lab.eml", "From: ana@laboratorio.invalid\r\nTo: bia@laboratorio.invalid\r\nSubject: Analise\r\n" +
            "Date: Sun, 20 Dec 2026 11:10:00 -0300\r\nX-Mozilla-Status: 0006\r\nX-Mozilla-Keys: Prioridade\r\n" +
            "Message-ID: <colisao@laboratorio.invalid>\r\n\r\nversao a recuperar\r\n");
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        var remoto = lab.Sessao();
        await using var central = new CentralCorreio(new(Path.Combine(perfil.Raiz, "Nativo")), (_, _) => remoto);
        var migrador = perfil.Migrador;
        var item = Assert.Single((await migrador.ImportarAsync(central, null, default)).Pendentes);
        var conta = remoto.Conta;
        await central.SalvarContaAsync(conta, new("teste", "teste"), default);
        var pasta = Assert.Single(await central.PastasAsync(conta.Id, default), p => p.Funcao == FuncaoPasta.Enviados);
        await lab.ControlarAsync("colisao-em-enviados");
        var resultado = await migrador.RecuperarLocalAsync(central, item, conta, pasta, default);
        await using var outra = lab.Sessao();
        var original = (await outra.ProcurarMessageIdAsync("Sent", "colisao@laboratorio.invalid", default))!.Value;
        var resumo = await outra.ResumoAsync(original, default);
        var n = await lab.EstatisticasAsync();
        Assert.Equal(1, n["colisaoEnviados"]);
        Assert.Equal(0, n.GetValueOrDefault("submissoes"));
        Assert.Equal(0, n.GetValueOrDefault("APPEND"));
        Assert.False(resumo.Estrela || resumo.Respondida || resumo.Etiquetas.Contains("Prioridade"),
            "A migração alterou flags de uma cópia alheia preexistente.");
        Assert.True(resultado.Conferir);
        Assert.Null(resultado.Chave);
        var revisada = await migrador.RecuperarLocalAsync(central, item, conta, pasta, default);
        Assert.True(revisada.Conferir);
        Assert.Null(revisada.Chave);
        Assert.Equal(0, (await lab.EstatisticasAsync()).GetValueOrDefault("APPEND"));
    }

    [ComServidor]
    public Task AnexoAlteradoMesmoTamanhoMantemCopiaSegura() => ConferirRecodificacaoAsync("pdf");

    [ComServidor]
    public Task TextoAlteradoMesmoTamanhoMantemCopiaSegura() => ConferirRecodificacaoAsync("texto");

    [ComServidor]
    public Task CorpoEquivalenteComOutrasCodificacoesECabecalhosAceito() => ConferirRecodificacaoAsync("equivalente");

    static async Task ConferirRecodificacaoAsync(string modo)
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        await using var outra = lab.Sessao();
        var cofre = new CofreCorreio(Path.Combine(lab.Raiz, "cofre"));
        var entrega = new Entrega(cofre, _ => remoto);
        static MimeEntity Corpo(bool mudou, string modo)
        {
            var bytes = Enumerable.Repeat((byte)65, 5401).ToArray();
            if (mudou && modo == "pdf") bytes[123] = 66;
            var texto = "Olá! Órgão e aprovação\n" + (mudou && modo == "texto" ? "Pendente  B" : "Pendente  A");
            var p = new TextPart("plain") { Text = texto };
            if (mudou) p.SetText(System.Text.Encoding.Latin1, texto.ReplaceLineEndings("\r\n"));
            p.ContentTransferEncoding = mudou ? ContentEncoding.Base64 : ContentEncoding.QuotedPrintable;
            var pdf = new MimePart("application", "pdf")
            {
                Content = new MimeContent(new MemoryStream(bytes)),
                ContentTransferEncoding = mudou ? ContentEncoding.QuotedPrintable : ContentEncoding.Base64,
                ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
                FileName = "relatório.pdf"
            };
            return new Multipart("mixed") { p, pdf };
        }
        using var m = Mensagem("Processo de exemplo");
        m.Body = Corpo(false, modo);
        m.Bcc.Add(MailboxAddress.Parse("oculto@laboratorio.invalid"));
        var rascunho = await entrega.SalvarRascunhoAsync("0", m, null, 1, default);
        await lab.ControlarAsync("falhar-copia");
        Assert.Equal(EstadoEnvio.CopiaPendente, (await entrega.EnviarAsync("0", m, rascunho, null, default)).Estado);
        using var transformada = Mensagem(m.Subject!);
        transformada.Body = Corpo(true, modo);
        transformada.Headers.Add("Received", "by teste.laboratorio.invalid");
        transformada.Date = m.Date.AddSeconds(11);
        transformada.To.Clear();
        transformada.To.Add(MailboxAddress.Parse("Bia <bia@laboratorio.invalid>"));
        await outra.AnexarAsync("Sent", transformada, false, default);
        var retomar = new Entrega(cofre, _ => outra);
        if (modo == "equivalente")
        {
            Assert.Equal(EstadoEnvio.Concluido, (await retomar.ReconciliarAsync("0", m.MessageId!, false, default)).Estado);
            Assert.Empty(await retomar.PendentesAsync("0", default));
        }
        else
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => retomar.ReconciliarAsync("0", m.MessageId!, true, default));
            await Assert.ThrowsAsync<InvalidOperationException>(() => retomar.ReconciliarAsync("0", m.MessageId!, false, default));
            Assert.Single(await retomar.PendentesAsync("0", default));
            Assert.True((await remoto.ResumoAsync(rascunho, default)).Rascunho);
        }
        Assert.Single((await outra.BuscarAsync("Sent", new(MessageId: m.MessageId), null, 10, default)).Itens);
        var contadores = await lab.EstatisticasAsync();
        Assert.Equal(1, contadores["submissoes"]);
        Assert.Equal(3, contadores["APPEND"]);
    }
}
