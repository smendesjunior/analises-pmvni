namespace Pmvni.Correio.Testes;

public sealed class PastasDeAnalistasTestes
{
    static Conta ContaDe(string id) => new(id, id + "@laboratorio.invalid",
        new("imap.laboratorio.invalid", 993, id), new("smtp.laboratorio.invalid", 465, id));

    static readonly Conta A = ContaDe("a");
    static readonly Conta B = ContaDe("b");
    static readonly Etiqueta Azul = new("a", "resp-azul", "Núcleo Azul", "#123456", TipoEtiqueta.Responsavel);
    static readonly PastaRemota Origem = new("PROCESSOS NÚCLEO AZUL", UidValidity: 5);
    static Preferencias Opcoes => new() { Contas = [A, B] };

    [Theory]
    [InlineData("PROCESSOS NÚCLEO AZUL", '/', "")]
    [InlineData("Processo nucleo azul", '/', "")]
    [InlineData("INBOX/processos Nu\u0301cleo Azul", '/', "")]
    [InlineData("INBOX.PROCESSOS NUCLEO AZUL", '.', "INBOX.")]
    [InlineData("Correio/Particular/Processos Núcleo Azul", '/', "Correio/Particular/")]
    [InlineData("processos=20n=c3=9acleo=20azul", '/', "")]
    public void ExigeNomeIntegralEDevolveCaminhosEChavesOriginais(string nome, char separador, string prefixo)
    {
        var pasta = new PastaRemota(nome, Delimitador: separador) { PrefixoRaiz = prefixo };
        var par = Assert.Single(PastasDeAnalistas.Identificar(Opcoes, A, [pasta], [Azul]));
        Assert.Same(pasta, par.Pasta);
        Assert.Same(Azul, par.Etiqueta);
    }

    [Fact]
    public void ConsideraCatalogoDeApresentacaoSemMisturarContasNemSubstituirChaveLegada()
    {
        const string chave = "processos=20n=c3=9acleo=20azul";
        var mensagem = new Resumo(new("a", "INBOX", 10, 5), "Teste", A.Endereco, DateTimeOffset.UnixEpoch)
            { Etiquetas = [chave] };
        var outra = Azul with { ContaId = "b", Nome = "Processos Núcleo Azul", Chave = "resp-b" };
        var opcoes = Opcoes with
        {
            Etiquetas = [outra],
            ReferenciasEtiquetas = [new("a", "Núcleo Azul", "#123456"), new("b", "Núcleo Azul", "#654321")]
        };
        var catalogo = opcoes.Catalogo("a", [mensagem]).Concat(opcoes.Catalogo("b", [mensagem])).ToArray();
        var a = Assert.Single(PastasDeAnalistas.Identificar(opcoes, A, [Origem], catalogo));
        var b = Assert.Single(PastasDeAnalistas.Identificar(opcoes, B, [Origem], catalogo));
        Assert.Equal(chave, a.Etiqueta.Chave);
        Assert.Equal("#123456", a.Etiqueta.Cor);
        Assert.Equal(outra, b.Etiqueta);
        Assert.Empty(PastasDeAnalistas.Identificar(opcoes, B, [Origem], [Azul]));
        Assert.Equal(chave, Assert.Single(mensagem.Etiquetas));
    }

    [Theory]
    [InlineData("Núcleo Azul")]
    [InlineData("Processos Núcleo")]
    [InlineData("Processos Núcleo Azul II")]
    [InlineData("PROCESSOS NUCLEO-AZUL")]
    [InlineData("PROCESSOS NUCLEO  AZUL")]
    [InlineData("PROCESSOS  NUCLEO AZUL")]
    [InlineData("PROCESSOS NUCLEO AZUL ")]
    [InlineData("PROCESSOS NUCLEO\u200b AZUL")]
    [InlineData("Processos=20N=C3=BAcleo=20Azul=XY")]
    [InlineData("Arquivo/PROCESSOS NÚCLEO AZUL")]
    [InlineData("INBOX/Equipe/PROCESSOS NÚCLEO AZUL")]
    [InlineData("INBOX//PROCESSOS NÚCLEO AZUL")]
    [InlineData("Equipe=2FProcessos=20Nucleo=20Azul")]
    public void NaoUsaAproximacoesNemFolhasDeCaminhos(string nome)
    {
        Assert.Empty(PastasDeAnalistas.Identificar(Opcoes, A, [new(nome)], [Azul]));
    }

    [Fact]
    public void ProtegePastasEspeciaisNaoInscritasCompartilhadasEAlheiasAoEspacoPessoal()
    {
        foreach (var funcao in Enum.GetValues<FuncaoPasta>().Where(f => f != FuncaoPasta.Comum))
            Assert.Empty(PastasDeAnalistas.Identificar(Opcoes, A, [Origem with { Funcao = funcao }], [Azul]));
        foreach (var pasta in new[]
        {
            Origem with { Assinada = false }, Origem with { Selecionavel = false },
            Origem with { Compartilhada = true }, Origem with { PrefixoRaiz = "Pessoal/" },
            Origem with { Nome = "INBOX/" + Origem.Nome, PrefixoRaiz = "Pessoal/" },
            Origem with { Delimitador = '\0' }, Origem with { PrefixoRaiz = "INBOX.", Delimitador = '/' }
        })
            Assert.Empty(PastasDeAnalistas.Identificar(Opcoes, A, [pasta], [Azul]));
    }

    [Fact]
    public void VetaContasAusentesInativasDuplicadasOuReconfiguradas()
    {
        foreach (var opcoes in new[]
        {
            Opcoes with { Contas = [B] }, Opcoes with { Contas = [A, A] },
            Opcoes with { Contas = [A with { Ativa = false }] },
            Opcoes with { Contas = [A with { Endereco = B.Endereco }] },
            Opcoes with { Contas = [A with { Imap = B.Imap }] }
        })
            Assert.Empty(PastasDeAnalistas.Identificar(opcoes, A, [Origem], [Azul]));
        Assert.Empty(PastasDeAnalistas.Identificar(Opcoes, A with { Ativa = false }, [Origem], [Azul]));
    }

    [Fact]
    public void VetaGmailPeloHostPelaContaOuPelaSessao()
    {
        foreach (var host in new[] { "imap.gmail.com", "IMAP.GOOGLEMAIL.COM." })
        {
            var google = A with { Imap = A.Imap with { Host = host } };
            Assert.Empty(PastasDeAnalistas.Identificar(Opcoes with { Contas = [google] }, google, [Origem], [Azul]));
        }
        Assert.Empty(PastasDeAnalistas.Identificar(Opcoes with { ContasGmail = ["a"] }, A, [Origem], [Azul]));
        Assert.Empty(PastasDeAnalistas.Identificar(Opcoes, A, [Origem, new("INBOX") { Gmail = true }], [Azul]));
        Assert.Single(PastasDeAnalistas.Identificar(Opcoes with { ContasGmail = ["b"] }, A, [Origem], [Azul]));
    }

    [Fact]
    public void RejeitaCategoriasChavesInvalidasOuReservadasEMarcadoresGmail()
    {
        foreach (var etiqueta in new[]
        {
            Azul with { Tipo = TipoEtiqueta.Categoria }, Azul with { MarcadorGmail = true },
            Azul with { Nome = "Diretório/Núcleo Azul" }, Azul with { Chave = "resp azul" },
            Azul with { Chave = @"\Draft" }, Azul with { Chave = "$Forwarded" }, Azul with { Chave = "nonJunk" }
        })
            Assert.Empty(PastasDeAnalistas.Identificar(Opcoes, A, [Origem], [etiqueta]));
    }

    [Fact]
    public void VetaHomonimosMesmoComOutraGrafiaOuPastaNaoInscritaSemAfetarOsDemais()
    {
        var verde = Azul with { Chave = "resp-verde", Nome = "Processos Núcleo Verde" };
        var pastaVerde = new PastaRemota("Processos Núcleo Verde");
        var segunda = new PastaRemota("INBOX/Processo nucleo azul", Assinada: false);
        var unica = Assert.Single(PastasDeAnalistas.Identificar(Opcoes, A, [Origem, segunda, pastaVerde], [Azul, verde]));
        Assert.Equal(new PastaDeAnalista(pastaVerde, verde), unica);
        Assert.Empty(PastasDeAnalistas.Identificar(Opcoes, A, [segunda, Origem], [Azul]));
        Assert.Empty(PastasDeAnalistas.Identificar(Opcoes, A, [Origem, Origem], [Azul]));
        Assert.Empty(PastasDeAnalistas.Identificar(Opcoes, A, [Origem],
            [Azul, Azul with { Chave = "resp-outra", Nome = "PROCESSOS NUCLEO AZUL" }]));
        Assert.Empty(PastasDeAnalistas.Identificar(Opcoes, A, [Origem],
            [Azul, verde with { Chave = "RESP-AZUL" }]));
    }

    [Fact]
    public void UmaChaveDuplicadaNasPreferenciasPermaneceAmbiguaMesmoAposMontarCatalogo()
    {
        var repetida = Azul with { Chave = "RESP-AZUL", Nome = "Núcleo Verde" };
        var opcoes = Opcoes with { Etiquetas = [Azul, repetida] };
        var catalogo = opcoes.Catalogo("a", []).ToArray();
        Assert.Single(catalogo);
        Assert.Empty(PastasDeAnalistas.Identificar(opcoes, A, [Origem], catalogo));
        opcoes = opcoes with { Etiquetas = [Azul, repetida with { ContaId = "b" }] };
        Assert.Single(PastasDeAnalistas.Identificar(opcoes, A, [Origem], opcoes.Catalogo("a", [])));
    }

    [Fact]
    public void ProtegeDescendentesIndependenteDaInscricaoOuDaExistenciaDoPaiIntermediario()
    {
        var pasta = new PastaRemota("INBOX.Processos Núcleo Azul", Delimitador: '.') { PrefixoRaiz = "INBOX." };
        var neta = new PastaRemota(pasta.Nome + ".Ano.2026", Delimitador: '.', Assinada: false, Selecionavel: false);
        Assert.Empty(PastasDeAnalistas.Identificar(Opcoes, A, [pasta, neta], [Azul]));
        Assert.Single(PastasDeAnalistas.Identificar(Opcoes, A, [pasta, neta with { Nome = pasta.Nome + "ada" }], [Azul]));
    }

    [Fact]
    public void ProtegeDestinosDaContaIdentidadeERegrasInclusivePausadasSemConfundirContas()
    {
        var destino = new Dictionary<FuncaoPasta, string> { [FuncaoPasta.Modelos] = Origem.Nome.ToLowerInvariant() };
        var vinculada = new VinculoIdentidade("a", A.Endereco, null, destino, true, false, false, false);
        var regra = new RegraLocal("a", "Teste", "", "", "", Origem.Nome, null);
        Assert.Empty(PastasDeAnalistas.Identificar(Opcoes with { Contas = [A with { Pastas = destino }] }, A, [Origem], [Azul]));
        Assert.Empty(PastasDeAnalistas.Identificar(Opcoes, A with { Pastas = destino }, [Origem], [Azul]));
        Assert.Empty(PastasDeAnalistas.Identificar(Opcoes with { VinculosIdentidades = [vinculada] }, A, [Origem], [Azul]));
        Assert.Empty(PastasDeAnalistas.Identificar(Opcoes with { Regras = [regra] }, A, [Origem], [Azul]));
        Assert.Empty(PastasDeAnalistas.Identificar(Opcoes with
            { Regras = [regra with { Ativa = false, Pasta = Origem.Nome + "/Pendente/Revisar" }] }, A, [Origem], [Azul]));
        Assert.Single(PastasDeAnalistas.Identificar(Opcoes with
        {
            Regras = [regra with { ContaId = "b" }], VinculosIdentidades = [vinculada with { ContaId = "b" }]
        }, A, [Origem], [Azul]));
    }
}
