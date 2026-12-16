using System.Text.Json;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class EmissaoBciTestes
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task espera_comando_pronto_e_so_repete_clique_sem_envio(bool enviado)
    {
        var clicks = 0;
        var leituras = 0;
        var consultas = 0;
        var tempo = 0L;
        Task<JsonElement> Operar(string op, CancellationToken ct)
        {
            object resultado = op switch
            {
                "prepararBoletim" => new { ok = true, pronto = ++consultas > 1 },
                "emitir" => new { ok = true, enviado = ++clicks > 1 || enviado },
                "pdf" => new { ok = true, pronto = ++leituras == 4, enviado = clicks > 1 || enviado },
                _ => throw new InvalidOperationException(op)
            };
            return Task.FromResult(JsonSerializer.SerializeToElement(resultado));
        }
        var resposta = await EmissaoBci.AguardarAsync(Operar, default, () => tempo, _ => { tempo += 1700; return Task.CompletedTask; });
        Assert.True(resposta.GetProperty("pronto").GetBoolean());
        Assert.Equal(enviado ? 1 : 2, clicks);
        Assert.True(consultas >= 2);
    }

    [Fact]
    public async Task rejeita_ficha_errada_sem_clicar()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => EmissaoBci.AguardarAsync((op, _) =>
        {
            Assert.Equal("prepararBoletim", op);
            return Task.FromResult(JsonSerializer.SerializeToElement(new { ok = false, erro = "inscricao" }));
        }, default));
    }

    [Fact]
    public async Task nao_repete_emissao_que_o_gpi_ja_recebeu_durante_o_clique()
    {
        int cliques = 0, consultas = 0;
        long tempo = 0;
        await Assert.ThrowsAsync<TimeoutException>(() => EmissaoBci.AguardarAsync((op, _) =>
        {
            if (op == "emitir") cliques++;
            if (op == "pdf") consultas++;
            return Task.FromResult(JsonSerializer.SerializeToElement(new { ok = true, pronto = op == "prepararBoletim", enviado = op == "pdf" }));
        }, default, () => tempo, _ => { tempo += 4000; return Task.CompletedTask; }));
        Assert.Equal(1, cliques);
        Assert.True(consultas >= 2);
    }
}
