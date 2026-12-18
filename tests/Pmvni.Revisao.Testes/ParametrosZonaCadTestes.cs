using System.Text.Json;
using Pmvni.App.Cad;
using Pmvni.Composicao.Web;
using Xunit;

namespace Pmvni.Revisao.Testes;

[Collection("Ambiente")]
public class ParametrosZonaCadTestes : IDisposable
{
    readonly PastaTeste pasta = Ambiente.PastaDeTeste("zonas");
    readonly string? anterior = Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente);
    string Arquivo => Path.Combine(pasta, "cad", "parametros-zonas.json");

    public ParametrosZonaCadTestes() => Environment.SetEnvironmentVariable(PastaDados.VariavelAmbiente, pasta.Caminho);
    public void Dispose()
    {
        Environment.SetEnvironmentVariable(PastaDados.VariavelAmbiente, anterior);
        pasta.Dispose();
    }

    static ParametrosDaZona Confirmacao(string zona, double valor) =>
        ParametrosZonaCad.DaConfirmacao(zona, null, null, JsonSerializer.SerializeToElement(new[] { new { chave = "to_max", valor } }));

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("""{"Z1":null}""")]
    [InlineData("""{"Z1":{"zona":"Z2","itens":[]}}""")]
    public void salvar_nao_apaga_arquivo_ilegivel_ou_de_zona_trocada(string conteudo)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Arquivo)!);
        File.WriteAllText(Arquivo, conteudo);
        Assert.ThrowsAny<IOException>(() => ParametrosZonaCad.Guardar(Confirmacao("Z3", 5)));
        Assert.Equal(conteudo, File.ReadAllText(Arquivo));
    }

    [Fact]
    public void manter_zonas_e_temporarios_de_terceiros_ao_confirmar()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Arquivo)!);
        File.WriteAllText(Arquivo + ".tmp", "não substituir");
        Parallel.For(1, 10, n => ParametrosZonaCad.Guardar(Confirmacao($"Z-{n}", n)));
        for (var n = 1; n < 10; n++)
        {
            var p = ParametrosZonaCad.Confirmados($"z {n}");
            Assert.NotNull(p);
            Assert.Equal(n, Assert.Single(p.Itens, x => x.Chave == "to_max").Valor);
        }
        Assert.Equal("não substituir", File.ReadAllText(Arquivo + ".tmp"));
    }

    [Theory]
    [InlineData(111)]
    [InlineData(-1)]
    public void nao_guarda_como_campo_vazio_o_limite_fora_da_faixa(double valor) =>
        Assert.Throws<InvalidOperationException>(() => Confirmacao("Z1", valor));

    [Fact]
    public void janela_antiga_nao_substitui_confirmacao_mais_nova_da_mesma_zona()
    {
        var primeira = ParametrosZonaCad.Guardar(Confirmacao("Z-1", 15));
        var antiga = ParametrosZonaCad.Confirmados("Z1")!;
        var segunda = ParametrosZonaCad.Guardar(Confirmacao("z 1", 42), primeira.Revisao);
        Assert.NotEqual(primeira.Revisao, segunda.Revisao);
        Assert.Throws<IOException>(() => ParametrosZonaCad.Guardar(Confirmacao("Z1", 60), antiga.Revisao));
        Assert.Equal(42, ParametrosZonaCad.Confirmados("Z1")!.Itens.Single(i => i.Chave == "to_max").Valor);
    }

    [Fact]
    public void resposta_incompleta_nao_apaga_confirmacao()
    {
        Assert.Throws<InvalidOperationException>(() => ParametrosZonaCad.DaConfirmacao("Z1", null, null, default));
        Assert.Throws<InvalidOperationException>(() => ParametrosZonaCad.DaConfirmacao("Z1", null, null,
            JsonSerializer.SerializeToElement(new[] { new { chave = "to_max", valor = 12 }, new { chave = "to_max", valor = 44 } })));
    }
}
