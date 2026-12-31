using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public sealed class VinculoEmissaoTestes : IDisposable
{
    readonly PastaTeste pasta = new(Directory.CreateTempSubdirectory("pmvni-vinculo-").FullName);
    readonly ModeloDespacho modelo = new(TipoDespacho.Correcao, "teste", "teste", "", "", 1, "");
    readonly TextosFixos textos = new(TipoDespacho.Correcao, "", "", []);
    readonly RascunhoDespacho rascunho;
    readonly OrigemDespacho origem;
    readonly EtapaDespacho etapa;
    readonly Preparacao preparado;

    public VinculoEmissaoTestes()
    {
        var processo = new Processo(pasta, "1000 - 2099 - TESTE", 1000, 2099, "TESTE");
        etapa = Etapas.Nova(pasta, new DateOnly(2099, 3, 10));
        rascunho = ConteudoDespacho.MontarEmBranco(modelo.Tipo, new(modelo.Tipo, "Teste", "Grupo", 1, []),
            etapa.Data, processo.Protocolo!, "TESTE");
        rascunho.AdicionarExigencia("Teste", "", "Grupo");
        var arquivo = Path.Combine(pasta, "origem.rpmvni");
        File.WriteAllText(arquivo, "versão sintética");
        origem = new(processo, arquivo, EstadoDisco.Ler(arquivo).Sha256, "", 0, "teste", []);
        preparado = new(Path.Combine(pasta, "temporario"), [1, 2], [3, 4], 1, [], null, null, []);
    }

    Entrega Gravar(Action<Entrega, JsonObject>? antesDoPdf = null, Action<string>? antesDeMover = null)
    {
        using var sorteio = RandomNumberGenerator.Create();
        return EmissaoDespacho.Gravar(preparado with { AntesDeGravarPdf = antesDoPdf }, rascunho, rascunho.Congelar(textos),
            modelo, textos, etapa, origem, [1], null, new("teste", () => DateTimeOffset.UnixEpoch, sorteio), antesDeMover);
    }

    [Fact]
    public void Protocolo_editado_nao_pode_trocar_o_processo()
    {
        rascunho.DefinirCabecalho("protocolo", "2000/2099");
        Assert.Throws<InvalidOperationException>(() => Gravar());
        Assert.False(Directory.Exists(etapa.Pasta));
        ConteudoDespacho.ExigirProtocolo(origem.Processo, "01000 - 2099", null);
        ConteudoDespacho.ExigirProtocolo(new("", "Sem processo", null, null, null), "Ofício 14", null);
        Assert.Throws<InvalidOperationException>(() => ConteudoDespacho.ExigirProtocolo(
            new("", "", null, 2099, "") { Identificador = "1000A" }, "1000B/2099", null));
        rascunho.DefinirCabecalho("protocolo", "1000/2099");
        Assert.Equal(1000, (int)ReciboDespacho.Ler(Gravar().Recibo)["processo"]!["numero"]!);
    }

    [Fact]
    public void Mudanca_da_fonte_bloqueia_preparo_e_entrega_sem_perder_edicoes()
    {
        rascunho.DefinirCabecalho("assunto", "Editado");
        File.WriteAllText(origem.CaminhoPacote, "outro conteúdo");
        Assert.Throws<RelatorioDoDespachoMudouException>(() => EmissaoDespacho.Preparar(rascunho.Congelar(textos), modelo,
            preparado.PastaTrabalho, new ConversorAusente(), null, default, null, new(origem.CaminhoPacote, origem.Sha256Pacote)));
        Assert.Throws<RelatorioDoDespachoMudouException>(() => Gravar());
        Assert.False(Directory.Exists(etapa.Pasta));
        Assert.Equal("Editado", rascunho.Assunto);
        File.Delete(origem.CaminhoPacote);
        Assert.Throws<RelatorioDoDespachoMudouException>(() => Gravar());
    }

    [Theory]
    [InlineData("1º de abril de 2099")]
    [InlineData("01/04/2099")]
    [InlineData("2099-04-01")]
    public void Recupera_a_data_impressa_e_o_mesmo_qr_com_recibo_verificado(string texto)
    {
        rascunho.DefinirCabecalho("data", texto);
        var chave = new byte[32];
        var url = RegistroProjeto.NovaUrlDespacho();
        var hash = RegistroModelos.Sha(preparado.Pdf!);
        var pendencia = Path.Combine(pasta, "teste.bin");
        var entrega = Gravar((e, recibo) =>
        {
            Assert.False(File.Exists(e.Pdf));
            var data = DespachoPendente.DataEmissao(recibo);
            var item = new DespachoPendente(url, hash, Path.GetFileName(e.Pdf!), data, "Analista de São João", false,
                null, pasta, null, null, DestinoArquivoImap.Despacho(null, null, e.Pasta, "1000/2099", "Teste", data));
            item.CompletarRecibo(recibo, chave);
            item.Gravar(pendencia, bytes => bytes);
        }, nome =>
        {
            if (nome.EndsWith(".PDF")) Assert.True(File.Exists(pendencia));
        });
        var local = JsonSerializer.Deserialize<DespachoPendente>(File.ReadAllBytes(pendencia))!;
        Assert.Equal(new DateOnly(2099, 4, 1), local.Data);
        var recibo = ReciboDespacho.Ler(entrega.Recibo);
        Assert.Equal("2099-03-10", (string?)recibo["etapa"]!["data"]);
        var recuperado = DespachoPendente.DoRecibo(recibo, url, hash, chave);
        Assert.Equal(local.Data, recuperado.Data);
        Assert.Equal(local.Url, recuperado.Url);
        Assert.Equal(local.Destino!.Pasta, recuperado.Destino!.Pasta);
        Assert.False(recuperado.Assinado);
        Assert.Throws<InvalidDataException>(() => DespachoPendente.DoRecibo(recibo, url, new string('a', 64), chave));
        recibo["pdf"]!["registro_qr"]!["dados"]!["Assinado"] = true;
        Assert.Throws<InvalidDataException>(() => DespachoPendente.DoRecibo(recibo, url, hash, chave));
        recibo["etapa"]!.AsObject().Remove("data_emissao");
        Assert.Throws<InvalidDataException>(() => DespachoPendente.DataEmissao(recibo));
    }

    [Fact]
    public void Data_inexistente_ou_incompleta_nao_e_emitida()
    {
        rascunho.DefinirCabecalho("data", "31 de fevereiro de 2099");
        Assert.Throws<DespachoIncompletoException>(() => rascunho.Congelar(textos));
        rascunho.DefinirCabecalho("data", "12/03");
        Assert.Throws<DespachoIncompletoException>(() => rascunho.Congelar(textos));
    }

    [Fact]
    public void Falha_na_protecao_ou_na_troca_da_pendencia_preserva_a_anterior_e_impede_entrega()
    {
        var caminho = Path.Combine(pasta, "pendente.bin");
        var d = new DespachoPendente("", "", "", etapa.Data, "", false, null, "", null, null);
        File.WriteAllText(caminho, "anterior");
        Assert.Throws<CryptographicException>(() => Gravar((_, _) => d.Gravar(caminho, _ => throw new CryptographicException())));
        Assert.False(Directory.Exists(etapa.Pasta));
        using (File.OpenRead(caminho))
        {
            var erro = Record.Exception(() => Gravar((_, _) => d.Gravar(caminho, b => b)));
            Assert.True(erro is IOException or UnauthorizedAccessException, erro?.ToString());
        }
        Assert.Equal("anterior", File.ReadAllText(caminho));
        Assert.Empty(Directory.GetFiles(pasta, "*.tmp"));
        Assert.False(Directory.Exists(etapa.Pasta));
    }

    [Fact]
    public void Falha_parcial_lista_o_arquivo_preservado()
    {
        string? docx = null;
        var erro = Assert.Throws<IOException>(() => Gravar(antesDeMover: nome =>
        {
            if (nome.EndsWith(".DOCX")) docx = nome;
            if (!nome.EndsWith(".PDF")) return;
            File.WriteAllText(docx!, "edição externa");
            throw new IOException("interrompido");
        }));
        var mensagem = MensagensDeErro.Traduzir(erro);
        Assert.Contains(Path.GetFileName(docx!), mensagem);
        Assert.DoesNotContain("Nada desta gravação", mensagem);
        Assert.Equal("edição externa", File.ReadAllText(docx!));
    }

    public void Dispose() => pasta.Dispose();
}
