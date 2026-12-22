using System.Text.Json;
using Pmvni.Imoveis.Testes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class ConducaoDoPlanoTestes
{
    [Theory]
    [InlineData("gpt-6.1-terra", true)]
    [InlineData("gpt-6.2-sol", true)]
    [InlineData("gpt-6.3-astra", false)]
    [InlineData("gpt-6.2-sol-teste", false)]
    [InlineData("outro", false)]
    public void Conducao_so_para_copia_compativel_e_plano_completo(string modelo, bool usar)
    {
        using var pasta = Ambiente.PastaDeTeste("fluxo-dirigido");
        string plano = JsonSerializer.Serialize(Enumerable.Range(1,15).Select(id => new { id, modelo }));
        var scripts = Directory.CreateDirectory(Path.Combine(pasta, "scripts"));
        foreach (string nome in new[] { "etapas", "conferir-grupo", "conferir-lote" })
        {
            Assert.Empty(OrquestradorAnalise.ConducaoDoPlano(pasta, plano));
            File.WriteAllText(Path.Combine(scripts.FullName, nome + ".mjs"), "// teste");
        }
        string guia = OrquestradorAnalise.ConducaoDoPlano(pasta, plano);
        Assert.Equal(usar, guia.Length > 0);
        if (usar)
        {
            foreach (string cmd in new[] { "etapas.mjs", "conferir-grupo.mjs", "conferir-lote.mjs", "15", "28", "oito" })
                Assert.Contains(cmd, guia);
        }
        foreach (string parcial in new[] { "[]", "x", "[1]", "{}", plano.Replace("\"id\":15,", "\"id\":1,") })
            Assert.Empty(OrquestradorAnalise.ConducaoDoPlano(pasta, parcial));
    }
}
