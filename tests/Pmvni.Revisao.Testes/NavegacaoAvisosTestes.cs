using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class NavegacaoAvisosTestes
{
    sealed record Aviso(string Titulo, int Gravidade = 0);
    static NavegacaoAvisos<Aviso> Criar() => new(a => a.Gravidade);

    [Fact]
    public void sem_aviso_ou_com_apenas_um_nao_reserva_navegacao()
    {
        var n = Criar();
        n.Mover(1);
        Assert.Null(n.Atual);
        Assert.False(n.TemVarios);
        Assert.Empty(n.Contador);
        var aviso = new Aviso("Consulta à IA cancelada");
        n.Atualizar([aviso]);
        n.Mover(-1);
        Assert.Same(aviso, n.Atual);
        Assert.False(n.TemVarios);
        Assert.Empty(n.Contador);
        n.Atualizar([]);
        Assert.Null(n.Atual);
    }

    [Fact]
    public void as_duas_setas_percorrem_os_avisos_sem_fechar_nenhum()
    {
        var n = Criar();
        var consulta = new Aviso("Consulta à IA cancelada");
        var incompleto = new Aviso("Relatório incompleto", 1);
        n.Atualizar([consulta, incompleto]);
        Assert.Same(incompleto, n.Atual);
        Assert.Equal("1 de 2", n.Contador);
        n.Mover(-1);
        Assert.Same(consulta, n.Atual);
        Assert.Equal("2 de 2", n.Contador);
        n.Mover(1);
        Assert.Same(incompleto, n.Atual);
        n.Mover(1);
        Assert.Same(consulta, n.Atual);
    }

    [Fact]
    public void fechar_aviso_lateral_nao_muda_o_atual_e_fechar_o_atual_avanca()
    {
        var n = Criar();
        var a = new Aviso("A");
        var b = new Aviso("B");
        var c = new Aviso("C");
        var d = new Aviso("D");
        n.Atualizar([a, b, c, d]);
        n.Mover(1);
        n.Atualizar([b, c, d]);
        Assert.Same(b, n.Atual);
        Assert.Equal("1 de 3", n.Contador);
        n.Atualizar([c, d]);
        Assert.Same(c, n.Atual);
        n.Mover(1);
        n.Atualizar([c]);
        Assert.Same(c, n.Atual);
        Assert.False(n.TemVarios);
    }

    [Fact]
    public void somente_uma_novidade_mais_grave_interrompe_a_leitura()
    {
        var n = Criar();
        var a = new Aviso("Rascunho", 1);
        var b = new Aviso("Consulta");
        var c = new Aviso("Envio");
        var erro = new Aviso("Conflito", 2);
        n.Atualizar([a, b]);
        n.Mover(1);
        n.Atualizar([a, b, c], c);
        Assert.Same(b, n.Atual);
        n.Atualizar([a, b, c, erro], erro);
        Assert.Same(erro, n.Atual);
        Assert.Equal("1 de 4", n.Contador);
        n.Mover(1);
        n.Atualizar([a, b, c, erro]);
        Assert.Same(a, n.Atual);
    }

    [Fact]
    public void areas_independentes_e_mensagens_homonimas_mantem_a_identidade()
    {
        var pagina = Criar();
        var lateral = Criar();
        var a = new Aviso("Revisar");
        var b = new Aviso("Revisar");
        pagina.Atualizar([a, b]);
        lateral.Atualizar([a, b]);
        pagina.Mover(1);
        pagina.Atualizar([a, b]);
        Assert.Same(b, pagina.Atual);
        Assert.Same(a, lateral.Atual);
        pagina.Atualizar([]);
        pagina.Atualizar([a, b]);
        Assert.Same(a, pagina.Atual);
    }
}
