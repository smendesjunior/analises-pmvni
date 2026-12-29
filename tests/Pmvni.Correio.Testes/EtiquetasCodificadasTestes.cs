using System.Text.Json;

namespace Pmvni.Correio.Testes;

public sealed class EtiquetasCodificadasTestes
{
    const string ChaveLegada = "processos=20n=c3=9acleo=20azul";

    static Resumo Mensagem(string chave = ChaveLegada, string conta = "a") =>
        new(new(conta, "INBOX", 71, 22), "Exemplo", "teste@laboratorio.invalid", DateTimeOffset.UnixEpoch)
        { Etiquetas = [chave], MessageId = "msg@laboratorio.invalid" };

    static Etiqueta Cartao(Preferencias opcoes, Resumo mensagem) =>
        Assert.Single(Assert.Single(Assert.Single(Conversas.Agrupar([mensagem], opcoes.Etiquetas,
            referencias: opcoes.ReferenciasEtiquetas)).Cartoes).Marcas).Etiqueta;

    [Theory]
    [InlineData(ChaveLegada, "PROCESSOS NÚCLEO AZUL", TipoEtiqueta.Responsavel)]
    [InlineData("processos=20n=c3=bacleo=20azul", "processos núcleo azul", TipoEtiqueta.Responsavel)]
    [InlineData("Processos=20=C3=81rea=20TI", "Processos Área TI", TipoEtiqueta.Responsavel)]
    [InlineData("Categoria=20n=C3=9Acleo", "Categoria nÚcleo", TipoEtiqueta.Categoria)]
    [InlineData("PROCESSOS=20N=C3=9ACLEO=20AZUL", "PROCESSOS NÚCLEO AZUL", TipoEtiqueta.Responsavel)]
    [InlineData("Aprova=C3=A7=C3=A3o=20t=C3=A9cnica", "Aprovação técnica", TipoEtiqueta.Categoria)]
    [InlineData("Equipe=20Norte", "Equipe Norte", TipoEtiqueta.Categoria)]
    public void ExibeUtf8SemTrocarIdentificadores(string chave, string nome, TipoEtiqueta tipo)
    {
        var mensagem = Mensagem(chave);
        var opcoes = new Preferencias();
        var exibida = Cartao(opcoes, mensagem);
        Assert.Equal(nome, exibida.Nome);
        Assert.Equal(chave, exibida.Chave);
        Assert.Equal(tipo, exibida.Tipo);
        Assert.Equal(exibida, Assert.Single(opcoes.Catalogo("a", [mensagem])));
        Assert.Equal(chave, Assert.Single(mensagem.Etiquetas));
        Assert.Equal(new Chave("a", "INBOX", 71, 22), mensagem.Chave);
        Assert.Empty(opcoes.Etiquetas);
    }

    [Fact]
    public void FlagsTecnicosNaoViramEtiquetasDiretasOuHerdadasMesmoComCadastroAntigo()
    {
        string[] flags = ["$FORWARDED", "$mdnsent", "$Junk", "$NotJunk", "JUNK", "NonJunk", "notJunk", "$Phishing", @"\Answered"];
        var indevida = new Etiqueta("a", "$Forwarded", "$Forwarded", "#123456", TipoEtiqueta.Categoria) { ImportadaImap = true };
        var opcoes = new Preferencias { Etiquetas = [indevida] };
        var recebida = Mensagem() with { Etiquetas = [ChaveLegada, .. flags] };
        var resposta = Mensagem() with
        {
            Chave = new("a", "Sent", 71, 39), MessageId = "resposta@laboratorio.invalid",
            Referencias = [recebida.MessageId], Etiquetas = []
        };
        var conversa = Assert.Single(Conversas.Agrupar([recebida, resposta], opcoes.Etiquetas));
        Assert.Equal(2, conversa.Cartoes.Count);
        foreach (var cartao in conversa.Cartoes)
        {
            var unica = Assert.Single(cartao.Marcas);
            Assert.Equal(ChaveLegada, unica.Etiqueta.Chave);
            Assert.Equal(cartao.Mensagem.Chave == resposta.Chave, unica.Herdada);
        }
        Assert.Empty(opcoes.Catalogo("a", []));
        Assert.Equal(ChaveLegada, Assert.Single(opcoes.Catalogo("a", [recebida, resposta], flags)).Chave);
        var antiga = new AcaoRapida("a", "Antiga", ["$Forwarded"]);
        Assert.Null(antiga.Preparar(opcoes, recebida, [], flags));
        var selecionar = new AcaoRapida("a", "Equipe", [ChaveLegada]);
        var alteracao = Assert.IsType<Alteracao>(selecionar.Preparar(opcoes, recebida, [], flags));
        Assert.Equal(ChaveLegada, Assert.Single(alteracao.Adicionar!));
        Assert.Empty(alteracao.Remover!);
        Assert.Equal(flags, recebida.Etiquetas.Skip(1));
        Assert.Same(indevida, Assert.Single(opcoes.Etiquetas));
    }

    [Fact]
    public void MarcadorLiteralDoGmailEChavesPersonalizadasComCifraoContinuamVisiveis()
    {
        var gmail = new Preferencias { ContasGmail = ["a"] };
        var literal = Mensagem("$Forwarded") with { GmailThreadId = 10 };
        Assert.Equal("$Forwarded", Cartao(gmail, literal).Nome);
        Assert.Equal("$Forwarded", Assert.Single(gmail.Catalogo("a", [literal])).Nome);
        var comum = Mensagem("$urgente");
        Assert.Equal("$urgente", Cartao(new(), comum).Nome);
        Assert.Equal("$urgente", Assert.Single(new Preferencias().Catalogo("a", [comum])).Nome);
    }

    [Fact]
    public void CategoriasPadraoNaoReaparecemNoCatalogoPorFlagsOuAnuncios()
    {
        string[] nomes = ["Importante", "Trabalho", "Pessoal", "Pendente", "Mais tarde"];
        var padrao = nomes.Select((nome, i) => new Etiqueta("a", $"$label{i + 1}", nome, "#123456", TipoEtiqueta.Categoria)).ToArray();
        var opcoes = new Preferencias { Etiquetas = padrao };
        var mensagens = padrao.Select(e => Mensagem(e.Chave)).ToArray();
        var anunciadas = padrao.Select(e => e.Chave.ToUpperInvariant()).ToArray();
        Assert.Empty(opcoes.Catalogo("a", mensagens, anunciadas));
        Assert.Equal(padrao[0].Chave, Assert.Single(mensagens[0].Etiquetas));
        var alterada = padrao[0] with { Nome = "Projeto especial" };
        opcoes = opcoes with { Etiquetas = [alterada, .. padrao.Skip(1)] };
        Assert.Equal(alterada.Nome, Assert.Single(opcoes.Catalogo("a", mensagens, anunciadas)).Nome);
    }

    [Theory]
    [InlineData("urgente")]
    [InlineData("$label1")]
    [InlineData("Área Sul")]
    [InlineData("nome%20comum")]
    [InlineData("ano=2026")]
    [InlineData("prioridade=42")]
    [InlineData("equipe=20azul=XY")]
    [InlineData("equipe=20azul=")]
    [InlineData("equipe=20azul=A")]
    [InlineData("equipe=C3")]
    [InlineData("equipe=FF=FE")]
    [InlineData("equipe=20azul=0A")]
    [InlineData("equipe=20azul=C2=85")]
    [InlineData("equipe=20azul=E2=80=AE")]
    [InlineData("equipe=20azul=EF=BF=BD")]
    public void ChaveLiteralOuAmbiguaPermaneceIntacta(string chave)
    {
        Assert.Equal(chave, Cartao(new(), Mensagem(chave)).Nome);
    }

    [Fact]
    public void CatalogoHerdadoGanhaDaSugestaoERespeitaContaECor()
    {
        var origem = new Etiqueta("a", "codigo", "Processos Núcleo Azul", "#A1B2C3", TipoEtiqueta.Responsavel, 9)
            { ImportadaImap = true };
        var opcoes = new Preferencias
        {
            Etiquetas = [origem, origem with { ContaId = "b", Cor = "#FF00FF" }],
            ReferenciasEtiquetas = [new("a", "Núcleo Azul", "#000000"), new("c", "Núcleo Azul", "#FFEE11")]
        };
        var exibida = Cartao(opcoes, Mensagem());
        Assert.Equal(origem.Nome, exibida.Nome);
        Assert.Equal(origem.Cor, exibida.Cor);
        Assert.Equal(origem.Ordem, exibida.Ordem);
        Assert.Equal(ChaveLegada, exibida.Chave);
        var avulsa = Cartao(opcoes, Mensagem(conta: "c"));
        Assert.Equal("processos Núcleo Azul", avulsa.Nome);
        Assert.Equal("#FFEE11", avulsa.Cor);
        var semReferencia = Cartao(opcoes, Mensagem(conta: "d"));
        Assert.Equal(OrigemCorEtiqueta.Automatica, semReferencia.OrigemCor);
        Assert.Equal(PaletaEtiquetasEmail.Automatica(ChaveLegada, false), semReferencia.Cor);
    }

    [Fact]
    public void DistingueAutomaticasEmPastasFiltrosEAoHerdarSemGravarPreferencias()
    {
        var opcoes = new Preferencias();
        var origem = Mensagem();
        var outra = Mensagem("processos=20n=c3=9acleo=20verde");
        var resposta = origem with { Chave = origem.Chave with { Uid = 77 }, Etiquetas = [],
            MessageId = "resposta@laboratorio.invalid", EmRespostaA = origem.MessageId };
        var grupo = Assert.Single(Conversas.Agrupar([origem, resposta], []));
        var herdada = Assert.Single(grupo.Cartoes.Single(c => c.Mensagem == resposta).Marcas);
        Assert.True(herdada.Herdada);
        var direta = Cartao(opcoes, origem);
        Assert.Equal(direta, herdada.Etiqueta);
        Assert.NotEqual(direta.Cor, Cartao(opcoes, outra).Cor);
        Assert.Equal(direta.Cor, Cartao(opcoes, Mensagem(ChaveLegada.ToUpperInvariant())).Cor);
        Assert.Equal(direta.Cor, opcoes.Catalogo("a", [outra, origem]).Single(e => e.Chave == ChaveLegada).Cor);
        Assert.Empty(opcoes.Etiquetas);
        Assert.Empty(resposta.Etiquetas);
    }

    [Fact]
    public void CorLocalPreservaChaveNomeBrutoOrdemOrigemEContaMesmoAoEscolherAzulAntigo()
    {
        var antiga = new Etiqueta("a", ChaveLegada, ChaveLegada, "#537E9C", TipoEtiqueta.Categoria, 14)
            { ImportadaImap = true, OrdemOriginal = "000A" };
        var outra = antiga with { ContaId = "b" };
        var inicial = new Preferencias { Etiquetas = [antiga, outra] };
        var exibida = Cartao(inicial, Mensagem());
        Assert.Equal(OrigemCorEtiqueta.Automatica, exibida.OrigemCor);
        Assert.Equal(TipoEtiqueta.Responsavel, exibida.Tipo);
        Assert.NotEqual(antiga.Cor, exibida.Cor);
        var novas = inicial.SalvarEtiqueta(exibida with { Chave = ChaveLegada.ToUpperInvariant(), Cor = "#537E9C" }, somenteCor: true);
        var restauradas = JsonSerializer.Deserialize<Preferencias>(JsonSerializer.Serialize(novas))!;
        Assert.Equal(antiga with { OrigemCor = OrigemCorEtiqueta.Local }, restauradas.Etiquetas[0]);
        Assert.Equal(outra, restauradas.Etiquetas[1]);
        var atual = Cartao(restauradas, Mensagem());
        Assert.Equal(exibida with { Cor = "#537E9C", OrigemCor = OrigemCorEtiqueta.Local }, atual);
        Assert.Equal(atual, Assert.Single(restauradas.Catalogo("a", [Mensagem()])));
        Assert.Equal(antiga, inicial.Etiquetas[0]);
    }

    [Fact]
    public void CorDeReferenciaPrevaleceSobreAutomaticaMasNuncaSobreUmaEscolhaExplicita()
    {
        var importada = Etiqueta.Desconhecida("a", ChaveLegada) with { Nome = ChaveLegada, ImportadaImap = true };
        var opcoes = new Preferencias
        {
            Etiquetas = [importada],
            ReferenciasEtiquetas = [new("a", "Núcleo Azul", "#660044")]
        };
        Assert.Equal("#660044", Cartao(opcoes, Mensagem()).Cor);
        var azul = importada with { Cor = "#537E9C", OrigemCor = OrigemCorEtiqueta.Importada };
        Assert.Equal(azul.Cor, Cartao(opcoes with { Etiquetas = [azul] }, Mensagem()).Cor);
    }

    [Fact]
    public void GmailRespeitaCaminhoECaixaEAEscolhaPersisteAposAtualizarMarcadores()
    {
        PastaRemota[] pastas = [new("Equipe/A") { Gmail = true }, new("Equipe/a") { Gmail = true }];
        var inicial = new Preferencias().ComMarcadores("a", pastas);
        var maior = inicial.Etiquetas.Single(e => e.Chave == "Equipe/A");
        var menor = inicial.Etiquetas.Single(e => e.Chave == "Equipe/a");
        var atual = inicial.SalvarEtiqueta(maior with { Cor = "#537E9C" }, somenteCor: true);
        var ausente = atual.ComMarcadores("a", [pastas[1]]);
        Assert.False(ausente.Etiquetas.Single(e => e.Chave == maior.Chave).MarcadorGmail);
        var recarregada = ausente.ComMarcadores("a", pastas);
        Assert.Equal(maior with { Cor = "#537E9C", OrigemCor = OrigemCorEtiqueta.Local },
            recarregada.Catalogo("a", []).Single(e => e.Chave == maior.Chave));
        Assert.Equal(menor, recarregada.Etiquetas.Single(e => e.Chave == menor.Chave));
        Assert.Same(recarregada, recarregada.ComMarcadores("a", pastas));
    }

    [Fact]
    public void AoCriarSugereCoresLivresSemSubstituirUmaEscolhaRepetida()
    {
        var atual = new Preferencias();
        foreach (var (nome, cor) in PaletaEtiquetasEmail.Paleta)
        {
            Assert.Equal(cor, PaletaEtiquetasEmail.Sugerir(atual.Etiquetas));
            atual = atual.SalvarEtiqueta(new("a", nome, nome, cor, TipoEtiqueta.Categoria));
        }
        var repetida = atual.Etiquetas[0] with { Chave = "outra" };
        Assert.Equal(repetida, atual.SalvarEtiqueta(repetida).Etiquetas[^1]);
        Assert.Throws<ArgumentException>(() => atual.SalvarEtiqueta(repetida with { Cor = "#12??45" }));
    }

    [Fact]
    public void PreservaNomePersonalizadoEProjetaSomenteNomeBrutoNaImportacao()
    {
        var personalizada = new Etiqueta("a", ChaveLegada, "Texto=20escolhido", "#123456", TipoEtiqueta.Categoria, 1);
        var antiga = personalizada with { ContaId = "b", Nome = ChaveLegada, ImportadaImap = true };
        var opcoes = new Preferencias { Etiquetas = [personalizada, antiga] };
        var original = JsonSerializer.Serialize(opcoes);
        Assert.Equal(personalizada, Cartao(opcoes, Mensagem()));
        var mensagem = Mensagem(conta: "b");
        var exibida = Assert.Single(opcoes.Catalogo("b", [mensagem]));
        Assert.Equal("PROCESSOS NÚCLEO AZUL", exibida.Nome);
        Assert.Equal(antiga.Cor, exibida.Cor);
        Assert.Equal(antiga.Chave, exibida.Chave);
        Assert.Equal(exibida, Cartao(opcoes, mensagem));
        Assert.Equal(original, JsonSerializer.Serialize(opcoes));
    }

    [Fact]
    public void GmailPreservaMarcadorLiteralMesmoEmFormatoDeKeyword()
    {
        var opcoes = new Preferencias().ComMarcadores("a", [new(ChaveLegada) { Gmail = true }]);
        var mensagem = Mensagem() with { GmailMessageId = 123 };
        Assert.Equal(ChaveLegada, Assert.Single(opcoes.Etiquetas).Nome);
        Assert.Equal(ChaveLegada, Assert.Single(opcoes.Catalogo("a", [mensagem])).Nome);
        Assert.Equal(ChaveLegada, Cartao(opcoes, mensagem).Nome);
        Assert.Equal(ChaveLegada, Cartao(new(), mensagem).Nome);
        Assert.Equal(ChaveLegada, Assert.Single(new Preferencias().Catalogo("a", [mensagem])).Nome);
    }
}
