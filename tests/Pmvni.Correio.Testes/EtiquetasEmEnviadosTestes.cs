using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Testes;

public class EtiquetasEmEnviadosTestes
{
    static Resumo Mensagem(string pasta, uint uid, string id) => new(new("a", pasta, 4, uid),
        "Processo 1234/2026", "equipe@teste.invalid", DateTimeOffset.UnixEpoch.AddMinutes(uid))
        { MessageId = id };

    static async Task<ResultadoPesquisa> Contexto(ServidorEmMemoria servidor, PastaRemota[] pastas, params Resumo[] envios)
    {
        List<Resumo> itens = [];
        List<string> avisos = [];
        await foreach (var lote in ConsultaDeEtiquetas.ContextoDosEnviosAsync(servidor, pastas, envios, default))
        {
            itens.AddRange(lote.Itens);
            avisos.AddRange(lote.Avisos);
        }
        return new(itens, avisos);
    }

    [Fact]
    public async Task RespostaMostraEtiquetasDoOriginalSemAbrirConversaNemAlterarEnvio()
    {
        var original = Mensagem("INBOX", 1, "raiz") with { Etiquetas = ["equipe"] };
        var outro = Mensagem("INBOX", 2, "outro") with { Etiquetas = ["indevida"] };
        var enviada = Mensagem("Sent", 3, "envio") with { EmRespostaA = "<raiz>" };
        var explicita = Mensagem("Sent", 4, "segunda") with { Referencias = ["raiz"], Etiquetas = ["local"] };
        await using var servidor = new ServidorEmMemoria
        {
            Consultar = (pasta, consulta, _, _) => pasta == "INBOX" ? new([original, outro], false, 4) :
                throw new InvalidOperationException()
        };
        var contexto = await Contexto(servidor, [new("INBOX", FuncaoPasta.Entrada), new("Spam", FuncaoPasta.Spam)],
            enviada, explicita);
        Assert.Empty(contexto.Avisos);
        Assert.Equal(original, Assert.Single(contexto.Itens));
        Assert.Contains("raiz", Assert.Single(servidor.Consultas).Referencias!);
        var conversa = Assert.Single(Conversas.Agrupar(contexto.Itens.Append(enviada).Append(explicita),
            [new("a", "equipe", "Equipe", "#216646", TipoEtiqueta.Responsavel),
             new("a", "local", "Local", "#226646", TipoEtiqueta.Responsavel)]));
        var marca = Assert.Single(conversa.Cartoes[1].Marcas, m => m.Etiqueta.Chave == "equipe");
        Assert.True(marca.Herdada);
        Assert.False(Assert.Single(conversa.Cartoes[2].Marcas).Herdada);
        Assert.Empty(enviada.Etiquetas);
        Assert.Equal(0, servidor.Alteracoes);
    }

    [Fact]
    public async Task RecuperaVinculoIndiretoEIgnoraResultadoDeOutraConta()
    {
        var enviada = Mensagem("Sent", 4, "resposta") with { EmRespostaA = "anterior" };
        var anterior = Mensagem("INBOX", 3, "anterior") with { EmRespostaA = "raiz" };
        var original = Mensagem("Arquivo", 1, "raiz") with { Etiquetas = ["valida"] };
        var intrusa = Mensagem("Outra", 2, "anterior") with { Chave = new("b", "Outra", 4, 2), Etiquetas = ["indevida"] };
        await using var servidor = new ServidorEmMemoria
        {
            Consultar = (pasta, consulta, _, _) => pasta switch
            {
                "INBOX" => new([anterior], false, 4),
                "Outra" => new([intrusa], false, 4),
                _ => new(consulta.Referencias!.Contains("raiz") ? [original] : [], false, 4)
            }
        };
        var contexto = await Contexto(servidor, [new("INBOX"), new("Outra"), new("Arquivo")], enviada);
        Assert.Single(contexto.Avisos);
        Assert.Equal([anterior, original], contexto.Itens);
        var cartao = Assert.Single(Conversas.Agrupar(contexto.Itens.Append(enviada), [])).Ultima;
        Assert.Equal("valida", Assert.Single(cartao.Marcas).Etiqueta.Chave);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Contexto(servidor, [new("Outra")], intrusa));
    }

    [Fact]
    public async Task GmailConsultaAPaginaEmLoteEmTodasAsMensagens()
    {
        var lote = Enumerable.Range(1, Buscador.PorPagina).Select(n =>
            Mensagem("Sent", (uint)n, "envio" + n) with { GmailThreadId = (ulong)n }).ToArray();
        var origem = Mensagem("Todas", 11, "outra-id") with { GmailThreadId = 2, Etiquetas = ["analista"] };
        await using var servidor = new ServidorEmMemoria
        {
            Consultar = (pasta, _, _, _) => pasta == "Todas" ? new([origem], false, 4) : throw new IOException()
        };
        var contexto = await Contexto(servidor, [new("INBOX"), new("Todas", FuncaoPasta.Todas) { Gmail = true }], lote);
        Assert.Empty(contexto.Avisos);
        Assert.Equal(origem, Assert.Single(contexto.Itens));
        var consulta = Assert.Single(servidor.Consultas);
        Assert.Equal(Buscador.PorPagina, consulta.ConversasGmail!.Length);
        Assert.NotNull(CorreioMailKit.Consulta(consulta, true));
        Assert.Throws<InvalidOperationException>(() => CorreioMailKit.Consulta(consulta, false));
    }
}
