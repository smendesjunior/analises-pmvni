using System.IO.Compression;
using System.Text;
using Pmvni.Correio.Composicao;
using Pmvni.Correio.Testes.Composicao;

namespace Pmvni.Correio.Testes.Migracao;

public sealed class CartoesMigradosTestes
{
    const string Dados = """
        {"versao":1,"cartoes":[{"arquivo":"01.png","nome":"Pessoa Fictícia","cargo":"Equipe A"}],
         "rodape":["Setor de teste","equipe@exemplo.invalid"]}
        """;

    static MemoryStream Montar(string indice, string texto, string imagem = "assinaturas/01.png", bool extra = false)
    {
        var resultado = new MemoryStream();
        using (var zip = new ZipArchive(resultado, ZipArchiveMode.Create, true))
        {
            using (var recurso = zip.CreateEntry(indice).Open()) recurso.Write(Encoding.UTF8.GetBytes(texto));
            using (var recurso = zip.CreateEntry(imagem).Open()) recurso.Write(LaboratorioComposicao.Pixel);
            if (extra) zip.CreateEntry("invalido.js");
        }
        resultado.Position = 0;
        return resultado;
    }

    [Fact]
    public async Task NaoExecutaRegraComChaveImapForaDoCatalogoGmailMesmoAntesDeListarPastas()
    {
        using var pasta = new Temporarios();
        var remoto = new ServidorEmMemoria();
        var chave = new Chave(remoto.Conta.Id, "INBOX", 4, 2);
        var mensagem = new Resumo(chave, "Parecer", "teste@exemplo.invalid", DateTimeOffset.UtcNow) { GmailMessageId = 77 };
        remoto.Itens.Add(chave, (mensagem, "Teste"));
        remoto.Vigia = (avisar, ct) =>
        {
            avisar(new(0, 4, 2));
            avisar(new(1, 4, 3));
            return Task.Delay(Timeout.Infinite, ct);
        };
        var chegada = new TaskCompletionSource<Chegada>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var central = new CentralCorreio(new(pasta.Pasta), (_, _) => remoto);
        await central.AlterarAsync(p => p with
        {
            Contas = [remoto.Conta],
            Etiquetas = [new Etiqueta(chave.ContaId, "$label1", "Revisar", "#ABCDEF", TipoEtiqueta.Categoria)
                { ImportadaImap = true }],
            Regras = [new(chave.ContaId, "Regra com chave antiga", "", "", "Parecer", "Sent", "$label1", true)]
        });
        central.Chegou += msg => chegada.TrySetResult(msg);
        await central.IniciarAsync(default);
        var recebida = (await chegada.Task.WaitAsync(TimeSpan.FromSeconds(10))).Mensagem;
        Assert.False(recebida.Lida);
        Assert.Empty(recebida.Etiquetas);
        Assert.Equal(0, remoto.Movimentos);
        Assert.Equal(0, remoto.Alteracoes);
    }

    [Fact]
    public async Task PacoteDeDadosTemSomenteJsonEPngSemCaminhosExternosOuDuplicatas()
    {
        using var ensaio = new PerfilSintetico();
        await using var central = ensaio.Abrir();
        foreach (var pacote in new[] { Montar("assinaturas.json", Dados, extra: true),
            Montar("assinaturas.json", Dados, "../01.png"), Montar("assinaturas.json", Dados.Replace("01.png", "../01.png")),
            Montar("assinaturas.json", Dados.Replace("\"versao\":1", "\"versao\":3")), Montar("api.js", Dados) })
        {
            using (pacote) await Assert.ThrowsAsync<InvalidDataException>(() =>
                CartoesInstitucionais.ImportarPacoteAsync(central.Cofre, pacote, default));
        }
        Assert.Empty(await CartoesInstitucionais.ListarAsync(central.Cofre, default));
        using var correto = Montar("assinaturas.json", Dados);
        Assert.Equal(1, await CartoesInstitucionais.ImportarPacoteAsync(central.Cofre, correto, default));
        correto.Position = 0;
        Assert.Equal(0, await CartoesInstitucionais.ImportarPacoteAsync(central.Cofre, correto, default));
        var cartao = Assert.Single(await CartoesInstitucionais.ListarAsync(central.Cofre, default));
        Assert.Equal("Pessoa Fictícia\nEquipe A\nSetor de teste\nequipe@exemplo.invalid", cartao.Descricao);
    }
}
