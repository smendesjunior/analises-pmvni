using System.Text.Json;
using Pmvni.App.Cad;
using Pmvni.Composicao.Web;
using Xunit;

namespace Pmvni.Revisao.Testes;

[Collection("Ambiente")]
public class ParametrosZonaCadTestes : IDisposable
{
    static ParametrosDaZona? Extrair(string fonte, string chave, double valor, string evidencia, int trecho = 1)
    {
        var contexto = JsonSerializer.SerializeToNode(new { zona = "Z1", trechos = new[]
        {
            new { lei = "Tabela fictícia", pagina = 3, texto = fonte },
            new { lei = "Outra tabela", pagina = 12, texto = "Z1. Altura máxima 45 m." }
        }})!;
        var proposta = new Dictionary<string, object> { [chave] = new { valor, trecho, evidencia,
            citacao = "Artigo inventado", observacao = "Exceção inventada" } };
        return ParametrosZonaCad.DaIa("Z1", JsonSerializer.Serialize(new { parametros = proposta }), "Teste", contexto);
    }

    [Theory]
    [InlineData("Z1. Artigo 60. Taxa de ocupação máxima 70%", "to_max", 60, "Artigo 60", 1)]
    [InlineData("Z1. Taxa de ocupação máxima 70%", "to_max", 70, "Taxa de ocupação máxima 70%", 2)]
    [InlineData("Z1. Taxa de ocupação máxima 70%", "to_max", 70, "Taxa de permeabilidade 70%", 1)]
    [InlineData("Z1. Taxa de ocupação máxima 70%", "tp_min", 70, "Taxa de ocupação máxima 70%", 1)]
    [InlineData("Z1. Taxa de ocupação 75%. Z2. Taxa de ocupação 70%", "to_max", 70, "Z2. Taxa de ocupação 70%", 1)]
    [InlineData("Z1. Taxa de ocupação máxima 70%", "to_max", 70.00001, "Taxa de ocupação máxima 70%", 1)]
    [InlineData("Z1. Taxa de ocupação máxima 70%", "to_max", 70, "", 1)]
    [InlineData("Z1. Coeficiente de aproveitamento 2,5%", "ca_max", 2.5, "Coeficiente de aproveitamento 2,5%", 1)]
    [InlineData("Z1. Taxa de ocupação 45 m²", "to_max", 45, "Taxa de ocupação 45 m²", 1)]
    [InlineData("Z1. Taxa de ocupação 45 m²", "to_max", 45, "Taxa de ocupação 45", 1)]
    [InlineData("Z1. Área do lote 150 m². Testada mínima 7 m", "lote_min", 7, "lote 150 m². Testada mínima 7 m", 1)]
    [InlineData("Z1. Testada mínima do lote 7 m", "lote_min", 7, "Testada mínima do lote 7 m", 1)]
    [InlineData("Z1. Taxa de ocupação 25. Taxa de permeabilidade 75.", "tp_min", 75, "Taxa de permeabilidade 75", 1)]
    [InlineData("Z1. Altura máxima da edificação 160 cm.", "altura_max", 160, "Altura máxima da edificação 160", 1)]
    [InlineData("Z1. Altura máxima da edificação 160 cm.", "altura_max", 160, "Altura máxima da edificação 160 cm", 1)]
    [InlineData("Z1. Altura mínima do muro 2 m.", "altura_max", 2, "Altura mínima do muro 2 m", 1)]
    [InlineData("Z1. Taxa de ocupação mínima 25%.", "to_max", 25, "Taxa de ocupação mínima 25%", 1)]
    [InlineData("Z1. Taxa de permeabilidade máxima 25%.", "tp_min", 25, "Taxa de permeabilidade máxima 25%", 1)]
    [InlineData("Z1. Afastamento frontal 1,5 m", "afast_frontal", 1, "Afastamento frontal 1", 1)]
    [InlineData("Z1. Afastamento frontal 1 m", "afast_frontal", 1, "Afastamento frontal 1 m", 99)]
    public void sugestao_de_zona_nao_usa_numero_de_artigo_ou_de_outro_parametro(string texto, string chave,
        double valor, string evidencia, int trecho) => Assert.Null(Extrair(texto, chave, valor, evidencia, trecho));

    [Theory]
    [InlineData("Taxa de ocupação máxima de 70%", "to_max", 70)]
    [InlineData("C.A. 1,85", "ca_max", 1.85)]
    [InlineData("Taxa de permeabilidade mínima de 20 %", "tp_min", 20)]
    [InlineData("Afastamento frontal de 2,50 m", "afast_frontal", 2.5)]
    [InlineData("Afastamento lateral 1,50 m", "afast_lateral", 1.5)]
    [InlineData("Afastamento de fundos 1,75 m", "afast_fundos", 1.75)]
    [InlineData("Gabarito de 3 pavimentos", "gabarito", 3)]
    [InlineData("Altura máxima 18 m", "altura_max", 18)]
    [InlineData("Área mínima do lote 1.250 m²", "lote_min", 1250)]
    [InlineData("Testada mínima 12 m", "testada_min", 12)]
    public void sugestao_de_zona_vincula_campo_ao_texto_enviado_e_pagina(string evidencia, string chave, double valor)
    {
        var zona = Extrair("Z1. " + evidencia + ".", chave, valor, evidencia);
        Assert.NotNull(zona);
        var item = Assert.Single(zona.Itens, x => x.Valor is not null);
        Assert.Equal(valor, item.Valor);
        Assert.Equal(evidencia, item.Texto);
        Assert.Contains("Tabela fictícia", item.Dispositivo);
        Assert.Contains("3", item.Dispositivo);
        Assert.DoesNotContain("inventad", item.Dispositivo + item.Observacao);
        Assert.DoesNotContain("Outra tabela", zona.Fonte);
    }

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
    public void cancelamento_interrompe_pesquisa_na_mesma_lei()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => ConferenciaAutomaticaCad.ContextoZona("Z1",
            [("Tabela de exemplo", new[] { "Z1. Taxa de ocupação e permeabilidade 50%" })], cts.Token));
    }

    [Fact]
    public async Task preserva_as_zonas_quando_outro_leitor_bloqueia_a_troca_por_um_instante()
    {
        if (!OperatingSystem.IsWindows()) return;
        ParametrosZonaCad.Guardar(Confirmacao("Z-1", 1));
        Task gravar;
        using (var leitor = new FileStream(Arquivo, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var iniciou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            gravar = Task.Run(() =>
            {
                iniciou.SetResult();
                ParametrosZonaCad.Guardar(Confirmacao("Z-2", 2));
            });
            await iniciou.Task;
            await Task.Delay(55);
        }
        await gravar;
        Assert.NotNull(ParametrosZonaCad.Confirmados("Z-1"));
        Assert.NotNull(ParametrosZonaCad.Confirmados("Z-2"));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(Arquivo)!, Path.GetFileName(Arquivo) + ".*.tmp"));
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
