using Pmvni.Kit;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class InstaladorNativoTestes
{
    [Fact]
    public void Duplo_clique_e_automacao_separam_janela_de_segundo_plano()
    {
        Assert.False(new Pedido([]).Silencioso);
        Assert.False(new Pedido(["atualizar"]).Silencioso);
        Assert.True(new Pedido(["atualizar", "--eventos", "com espaços.jsonl"]).Silencioso);
        Assert.False(new Pedido(["atualizar", "--eventos", "com espaços.jsonl", "--janela"]).Silencioso);
        Assert.True(new Pedido(["--NAO-INTERATIVO", "atualizar"]).Silencioso);
        Assert.True(new Pedido(["instalar", "--sim", "--sem-pausa"]).Silencioso);
    }

    [Fact]
    public void Caminhos_e_modos_independem_da_ordem()
    {
        var p = new Pedido(["--fonte", "atualizar", "instalar", "--processos=C:\\Obras & projetos"]);
        Assert.Equal("instalar", p.Modo);
        Assert.Equal(@"C:\Obras & projetos", p.Valor("processos"));
        Assert.Equal("ajuda", new Pedido(["/?"]).Modo);
        Assert.Equal("auditar", new Pedido(["--janela", "AUDITAR"]).Modo);
    }

    [Fact]
    public void Ensaio_nao_le_configuracao_real()
    {
        var p = new Pedido(["--teste-raiz", "isolado"]);
        Assert.Equal(Path.Combine("isolado", "home", "Documentos", "PMVNI", "instalacao.json"), p.Configuracao);
    }
}
