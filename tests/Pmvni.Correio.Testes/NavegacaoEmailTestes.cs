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
        a.Expandidas.Add(Primeira);
        b.Deslocamento = 96;
        b.Recolhidas.Add(Segunda);
        Assert.Equal(2, n.Abas.Count);
        Assert.Same(a, n.Abrir(Mensagem(Primeira)));
        Assert.Equal(254, a.Deslocamento);
        Assert.Equal(96, b.Deslocamento);
        Assert.Empty(a.Recolhidas);
        Assert.Empty(b.Expandidas);
        Assert.NotSame(a, n.Abrir(Mensagem(Primeira, individual: true)));
        Assert.Equal(3, n.Abas.Count);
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
