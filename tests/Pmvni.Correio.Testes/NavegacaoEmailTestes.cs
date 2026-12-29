using Pmvni.App;
using Pmvni.Correio;

namespace Pmvni.Correio.Testes;

public sealed class NavegacaoEmailTestes
{
    static readonly Chave Primeira = new("ana", "INBOX", 3, 10);
    static readonly Chave Segunda = new("bia", "INBOX", 3, 10);
    static AbaEmail Mensagem(Chave chave, AbaEmail? origem = null, bool individual = false) =>
        new(TipoAbaEmail.Mensagem, "Mesmo assunto", chave.ContaId, chave.Pasta, chave, Individual: individual)
        { Origem = origem };
    static AbaEmail Consulta(AlcancePesquisa alcance) =>
        new(TipoAbaEmail.Pesquisa, "Pesquisa", "ana", "INBOX", Termo: "processo:3210/2026", Alcance: alcance);

    static Etiqueta Rotulo(string conta, string chave) =>
        new(conta, chave, "Equipe", "#D37B35", TipoEtiqueta.Responsavel);

    [Fact]
    public void CatalogoIncluiEtiquetasAnunciadasSemMensagensEMantemPrioridadeLocal()
    {
        const string antiga = "Processos=20=C3=81rea=20TI";
        var local = Rotulo("ana", "azul");
        var opcoes = new Preferencias { Etiquetas = [local, Rotulo("bia", antiga)], ContasGmail = ["bia"] };
        var lista = opcoes.Catalogo("ana", [], [antiga, "AZUL", antiga, "$Junk", "Junk", "NonJunk", "\\Seen"]).ToArray();
        Assert.Equal(2, lista.Length);
        Assert.Contains(local, lista);
        var extra = Assert.Single(lista, e => e.Chave == antiga);
        Assert.Equal("Processos Área TI", extra.Nome);
        Assert.Equal("ana", extra.ContaId);
        Assert.Equal(TipoEtiqueta.Responsavel, extra.Tipo);
        Assert.DoesNotContain(opcoes.Catalogo("bia", [], ["outra"]), e => e.Chave == "outra");
        Assert.Single(opcoes.Catalogo("ana", []));
    }

    [Fact]
    public void EtiquetasComMesmoNomeNaoMisturamChavesContasOuOutrasAbas()
    {
        var n = new NavegacaoEmail { ContaId = "ana" };
        var etiqueta = Rotulo("ana", "equipe-1");
        var primeira = n.Abrir(AbaEmail.DaEtiqueta(etiqueta, "Equipe"));
        var segunda = n.Abrir(AbaEmail.DaEtiqueta(Rotulo("ana", "equipe-2"), "Equipe"));
        var outra = n.Abrir(AbaEmail.DaEtiqueta(Rotulo("bia", "equipe-1"), "Equipe"));
        var livre = n.Abrir(Consulta(AlcancePesquisa.Conta) with { Termo = "etiqueta:Equipe" });
        var processos = n.Abrir(Consulta(AlcancePesquisa.Todas) with { Termo = "processo:*", MeusProcessos = true });
        n.MemorizarLista(primeira, 284, 75);
        var leitura = n.Abrir(Mensagem(Primeira, primeira));
        Assert.Same(primeira, n.OrigemAberta(leitura));
        Assert.Same(primeira, n.Abrir(AbaEmail.DaEtiqueta(etiqueta, "Novo nome")));
        Assert.Equal("Novo nome", primeira.Titulo);
        Assert.Equal("Equipe", segunda.Titulo);
        Assert.Equal("Equipe", outra.Titulo);
        Assert.Equal(284, primeira.Lista!.Posicao);
        Assert.Equal(6, n.Abas.Count);
        var p = new Preferencias { AnalistasDosProcessos = [new("bia", "equipe-1")] };
        Assert.Null(primeira.Consulta(p).Analistas);
        Assert.Equal(new EtiquetaAnalista("ana", "equipe-1"), primeira.Consulta(p).EtiquetaExata);
        Assert.NotEqual(primeira.Consulta(p), segunda.Consulta(p));
        Assert.Equal(AlcancePesquisa.Conta, outra.Alcance);
        Assert.Equal("bia", outra.ContaId);
        Assert.Equal("Equipe", livre.Consulta(p).Etiqueta);
        Assert.Null(livre.Consulta(p).EtiquetaExata);
        Assert.Same(p.AnalistasDosProcessos, processos.Consulta(p).Analistas);
        Assert.Null(processos.Consulta(p).EtiquetaExata);
        Assert.True(n.EtiquetasRecolhidas.Add("ana"));
        Assert.DoesNotContain("bia", n.EtiquetasRecolhidas);
        Assert.Empty(n.Recolhidas);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChaveLiteralRespeitaComparadorDaContaEIgnoraOperadoresNoNome(bool gmail)
    {
        var etiqueta = Rotulo("ana", "Equipe") with { Nome = "desde:31/02/2026", Tipo = TipoEtiqueta.Categoria };
        var aba = new NavegacaoEmail().Abrir(AbaEmail.DaEtiqueta(etiqueta, etiqueta.Nome));
        var consulta = aba.Consulta(new());
        var mensagem = new Resumo(Primeira, "Sem número", "autor@teste.invalid", DateTimeOffset.UnixEpoch)
            { MarcadoresGmail = gmail };
        bool Aceita(string id, string chave) => consulta.Aceita(new(mensagem, [],
            [new Marca(etiqueta with { ContaId = id, Chave = chave }, false)]));
        Assert.True(Aceita("ana", "Equipe"));
        Assert.Equal(!gmail, Aceita("ana", "equipe"));
        Assert.False(Aceita("ana", "Equipe/Arquivo"));
        Assert.False(Aceita("bia", "Equipe"));
        Assert.False(consulta.Aceita(new(mensagem, [], [])));
        Assert.Equal(consulta, aba.Consulta(new()));
        Assert.Null(consulta.Remota.Texto);
        Assert.Null(consulta.Processo);
    }

    [Fact]
    public async Task EtiquetaDaLateralBuscaMarcaAntigaEHerancaNaMesmaContaSemExigirProcesso()
    {
        await using var servidor = new ServidorEmMemoria();
        await using var outra = new ServidorEmMemoria { Conta = servidor.Conta with { Id = "b" } };
        var etiqueta = Rotulo("a", "equipe-1");
        var homonima = Rotulo("a", "equipe-2");
        var opcoes = new Preferencias { Etiquetas = [etiqueta, homonima], AnalistasDosProcessos = [new("b", "equipe-1")] };
        var consulta = AbaEmail.DaEtiqueta(etiqueta, "Equipe").Consulta(opcoes);
        for (uint i = 1; i <= 100; i++)
        {
            var m = new Resumo(new("a", "INBOX", 4, i), "Conversa", "autor@teste.invalid", DateTimeOffset.UnixEpoch.AddMinutes(i))
            {
                MessageId = $"{i}@teste.invalid",
                Referencias = i >= 99 ? ["1@teste.invalid"] : [],
                Etiquetas = i == 1 ? ["equipe-1"] : i == 99 ? ["equipe-2"] : []
            };
            servidor.Itens.Add(m.Chave, (m, ""));
        }
        var inicio = await Buscador.BuscarAsync([outra, servidor], consulta, null, default);
        Assert.True(inicio.HerancaLimitada);
        Assert.Equal(["equipe-1"], servidor.Consultas.First().ChavesEtiquetas ?? []);
        Assert.All(inicio.Proximas, p => Assert.Equal("a", p.ContaId));
        var proxima = await Buscador.BuscarAsync([outra, servidor], consulta, null, default, inicio.Proximas);
        Assert.Empty(proxima.Proximas);
        Assert.Empty(outra.Consultas);
        var visiveis = Conversas.Agrupar(inicio.Itens.Concat(proxima.Itens), opcoes.Etiquetas)
            .SelectMany(c => c.Cartoes).Where(consulta.Aceita).OrderBy(c => c.Mensagem.Chave.Uid).ToArray();
        Assert.Equal([1u, 100u], visiveis.Select(c => c.Mensagem.Chave.Uid));
        Assert.True(Assert.Single(visiveis[1].Marcas, m => m.Etiqueta.Chave == "equipe-1").Herdada);
        Assert.True(Assert.Single(visiveis[1].Marcas, m => m.Etiqueta.Chave == "equipe-2").Herdada);
        Assert.Equal(0, servidor.Alteracoes);
        Assert.Equal(0, servidor.Movimentos);
        Assert.Equal(100, servidor.Itens.Count);
    }

    [Theory]
    [InlineData("desde:31/02/2026")]
    [InlineData("desde:02/12/2026 até:01/12/2026")]
    public void ConsultaInvalidaNaoDeixaAbaQueFalharaNaProximaAbertura(string termo)
    {
        var n = new NavegacaoEmail { ContaId = "ana", Alcance = AlcancePesquisa.Conta };
        var leitura = n.Abrir(Mensagem(Primeira));
        var invalida = Consulta(AlcancePesquisa.Todas) with { Termo = termo };
        Assert.Throws<FormatException>(() => n.Abrir(invalida));
        Assert.Same(leitura, Assert.Single(n.Abas));
        Assert.Equal(AlcancePesquisa.Conta, n.Alcance);
    }

    [Fact]
    public void FecharAbaAnteriorNaoInterrompeAberturaEFecharAPendenteDescartaRespostaTardia()
    {
        var n = new NavegacaoEmail();
        var anterior = n.Abrir(Mensagem(Primeira));
        var pendente = n.Abrir(Mensagem(Segunda));
        Assert.False(n.FecharAba(anterior, anterior, pendente));
        Assert.Same(pendente, Assert.Single(n.Abas));
        Assert.True(n.FecharAba(pendente, anterior, pendente));
        var reaberta = n.Abrir(Mensagem(Segunda));
        Assert.False(n.Aberta(pendente));
        Assert.False(n.FecharAba(pendente, reaberta, null));
        Assert.Same(reaberta, Assert.Single(n.Abas));
    }

    [Fact]
    public void MesmoAssuntoEUidsIguaisDeDuasContasTemLeiturasIndependentes()
    {
        var n = new NavegacaoEmail();
        var a = n.Abrir(Mensagem(Primeira));
        var b = n.Abrir(Mensagem(Segunda));
        a.Deslocamento = 254;
        Assert.True(a.Expandida(Primeira));
        b.Deslocamento = 96;
        b.DefinirExpansao(Segunda, false);
        Assert.Equal(2, n.Abas.Count);
        Assert.Same(a, n.Abrir(Mensagem(Primeira)));
        Assert.Equal(254, a.Deslocamento);
        Assert.Equal(96, b.Deslocamento);
        Assert.True(a.Expandida(Primeira));
        Assert.False(b.Expandida(Segunda));
        Assert.NotSame(a, n.Abrir(Mensagem(Primeira, individual: true)));
        Assert.Equal(3, n.Abas.Count);
    }

    [Fact]
    public void ConversaLongaAbreInteiraEApenasRecolhimentosManuaisPersistemNaAba()
    {
        var n = new NavegacaoEmail();
        var aba = n.Abrir(Mensagem(Primeira));
        var chaves = Enumerable.Range(1, 110).Select(i => new Chave("ana", "INBOX", 3, (uint)i)).ToArray();
        Assert.All(chaves, chave => Assert.True(aba.Expandida(chave)));
        aba.DefinirExpansao(chaves[0], false);
        aba.DefinirExpansao(chaves[1], false);
        aba.DefinirExpansao(chaves[0], true);
        var retomada = n.Abrir(Mensagem(Primeira));
        Assert.True(retomada.Expandida(chaves[0]));
        Assert.False(retomada.Expandida(chaves[1]));
        Assert.True(retomada.Expandida(chaves[^1]));
        retomada.ExpandirTodas();
        Assert.All(chaves, chave => Assert.True(aba.Expandida(chave)));
    }

    [Fact]
    public void ContaDaMensagemEDoAnexoNaoSubstituiAContaDaLista()
    {
        var n = new NavegacaoEmail { ContaId = "ana", ListaUnificada = true };
        var busca = n.Abrir(Consulta(AlcancePesquisa.Todas));
        var leitura = n.Abrir(Mensagem(Segunda, busca));
        var anexo = n.Abrir(new(TipoAbaEmail.Anexo, "croqui.png", "bia", "INBOX", Segunda, "1") { Origem = leitura });
        Assert.Equal("bia", n.ContaDaAba(leitura));
        Assert.Equal("bia", n.ContaDaAba(anexo));
        Assert.Equal("ana", n.ContaDaAba(busca));
        Assert.Equal("ana", n.ContaDaAba(null));
        Assert.True(n.ListaUnificada);
        Assert.Equal("ana", n.ContaId);
    }

    [Fact]
    public void VoltaDaSegundaContaMantemPastaPrincipalOrdemFiltroEPosicao()
    {
        var filtro = new FiltroRapido(ComAnexos: true);
        var n = new NavegacaoEmail { ContaId = "ana", ListaUnificada = true, Selecionada = Segunda,
            Filtro = filtro, AntigasPrimeiro = true };
        var ordem = new OrdenacaoListaEmail(OrdemMensagens.Assunto, true, 2);
        n.MemorizarLista(null, 593.5, 150, ordem);
        var a = n.Abrir(Mensagem(Segunda) with { Lista = n.UltimaPasta });
        n.Selecionada = Primeira;
        n.Filtro = new();
        n.AntigasPrimeiro = false;
        n.MemorizarLista(null, 0, 75);
        var estado = Assert.IsType<EstadoListaEmail>(a.Lista);
        Assert.True(n.MesmaPasta(estado));
        n.RestaurarLista(estado);
        Assert.Equal("ana", n.ContaId);
        Assert.True(n.ListaUnificada);
        Assert.Equal(filtro, n.Filtro);
        Assert.True(n.AntigasPrimeiro);
        Assert.Equal(Segunda, n.Selecionada);
        Assert.Equal(150, estado.Carregadas);
        Assert.Equal(593.5, estado.Posicao);
        Assert.Equal(ordem, estado.Ordenacao);
    }

    [Theory]
    [InlineData("bia", "INBOX", false)]
    [InlineData("ana", "Enviados", false)]
    [InlineData("ana", "INBOX", true)]
    public void NaoRestauraSelecaoDeOutroPerfilPastaOuEscopo(string conta, string pasta, bool unificada)
    {
        var n = new NavegacaoEmail { ContaId = "ana", Selecionada = Primeira, Filtro = new(Estrela: true) };
        var estado = n.CapturarLista(750, 75);
        n.ContaId = conta;
        n.Pasta = pasta;
        n.ListaUnificada = unificada;
        n.Selecionada = null;
        n.Filtro = new();
        Assert.False(n.MesmaPasta(estado));
        n.RestaurarLista(estado);
        Assert.Null(n.Selecionada);
        Assert.Equal(new FiltroRapido(), n.Filtro);
    }

    [Fact]
    public void RetornoDoAnexoIgnoraAbasFechadasSemTrocarDeConsulta()
    {
        var n = new NavegacaoEmail { ContaId = "ana" };
        var uma = n.Abrir(Consulta(AlcancePesquisa.Conta));
        var todas = n.Abrir(Consulta(AlcancePesquisa.Todas));
        n.MemorizarLista(uma, 286, 75);
        n.MemorizarLista(todas, 940, 150);
        var a = n.Abrir(Mensagem(Primeira, uma));
        var anexo = n.Abrir(new(TipoAbaEmail.Anexo, "croqui.png", "ana", "INBOX", Primeira, "2") { Origem = a });
        Assert.Same(a, n.OrigemAberta(anexo));
        Assert.Same(uma, n.OrigemAberta(a));
        n.Abas.Remove(a);
        Assert.Same(uma, n.OrigemAberta(anexo));
        Assert.Equal(286, uma.Lista!.Posicao);
        Assert.Equal(940, todas.Lista!.Posicao);
        n.Abas.Remove(uma);
        n.Abrir(Consulta(AlcancePesquisa.Conta));
        Assert.Null(n.OrigemAberta(anexo));
    }

    [Fact]
    public void ReabrirAMesmaOcorrenciaAtualizaORetornoSemPerderALeitura()
    {
        var n = new NavegacaoEmail { ContaId = "ana" };
        var a = n.Abrir(Mensagem(Primeira) with { Lista = n.CapturarLista(55, 75) });
        a.Deslocamento = 842;
        var consulta = n.Abrir(Consulta(AlcancePesquisa.Todas));
        var b = n.Abrir(Mensagem(Primeira, consulta) with { Lista = n.CapturarLista(941, 150) });
        Assert.Same(a, b);
        Assert.Same(consulta, n.OrigemAberta(b));
        Assert.Equal(941, b.Lista!.Posicao);
        Assert.Equal(842, b.Deslocamento);
        Assert.Equal(2, n.Abas.Count);
    }
}
