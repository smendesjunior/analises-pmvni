using Xunit;

namespace Pmvni.Agentes.Testes;

public class PerfisDoPluginTestes
{
    static readonly PerfilDoPlugin Padrao = new("gpt-6.1-terra", "low");
    static readonly PerfilDoPlugin Outro = new("gpt-6.1-sol", "medium");

    [Fact]
    public void lote_atualiza_grupos_e_auditoria_preservando_outras_etapas_e_provedores()
    {
        using var pasta = Ambiente.PastaDeTeste("perfis-lote");
        var etapas = Enumerable.Range(1, 15).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Append(PerfisDoPlugin.Auditoria).ToArray();
        var padroes = etapas.ToDictionary(e => e, _ => Padrao);
        var perfis = etapas.ToDictionary(e => e, _ => Outro);
        perfis["1"] = Padrao;
        perfis[PerfisDoPlugin.Auditoria] = Outro with { Esforco = "high" };
        PerfisDoPlugin.Escolher(pasta, "1", Outro, Padrao);
        PerfisDoPlugin.Escolher(pasta, "outra", Outro, Padrao);
        var claude = new PerfilDoPlugin("claude-sonnet-5-5", "medium");
        PerfisDoPlugin.Escolher(pasta, "1", claude, new("claude-opus-5-5", "high"), Provedor.Claude);

        PerfisDoPlugin.EscolherTodos(pasta, perfis, padroes, Provedor.ChatGpt);

        var escolhas = PerfisDoPlugin.Ler(pasta);
        Assert.DoesNotContain("1", escolhas.Keys);
        foreach (var etapa in etapas.Skip(1)) Assert.Equal(perfis[etapa], escolhas[etapa]);
        Assert.Equal(Outro, escolhas["outra"]);
        Assert.Equal(claude, Assert.Single(PerfisDoPlugin.Ler(pasta, Provedor.Claude)).Value);
        Assert.Empty(PerfisDoPlugin.Ler(pasta, Provedor.Antigravity));
        Assert.Empty(Directory.GetFiles(pasta, "*.tmp"));

        PerfisDoPlugin.EscolherTodos(pasta, padroes, padroes, Provedor.ChatGpt);
        Assert.Equal("outra", Assert.Single(PerfisDoPlugin.Ler(pasta)).Key);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void erro_na_ultima_etapa_nao_grava_as_anteriores(bool semPadrao)
    {
        using var pasta = Ambiente.PastaDeTeste("perfis-lote-invalido");
        PerfisDoPlugin.Escolher(pasta, "1", Outro, Padrao);
        var arquivo = Assert.Single(Directory.GetFiles(pasta, "*.json"));
        var original = File.ReadAllBytes(arquivo);
        var perfis = new Dictionary<string, PerfilDoPlugin> { ["1"] = Padrao, ["2"] = Outro, ["3"] = Outro };
        var padroes = perfis.Keys.ToDictionary(k => k, _ => Padrao);
        if (semPadrao) padroes.Remove("3");
        else perfis["3"] = Outro with { Esforco = "  " };

        Assert.Throws<InvalidDataException>(() => PerfisDoPlugin.EscolherTodos(pasta, perfis, padroes, Provedor.ChatGpt));
        Assert.Equal(original, File.ReadAllBytes(arquivo));
        Assert.Empty(Directory.GetFiles(pasta, "*.tmp"));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("""{"1":null}""")]
    [InlineData("""{"1":{"Modelo":"abc"}}""")]
    [InlineData("""{"1":{"Esforco":"low"}}""")]
    [InlineData("""{"1":{"Modelo":"  ","Esforco":"low"}}""")]
    [InlineData("""{"1":{"Modelo":42,"Esforco":"low"}}""")]
    [InlineData("""{"1":{"Modelo":"abc","Esforco":"low"},"1":{"Modelo":"def","Esforco":"medium"}}""")]
    public void perfil_local_invalido_gera_erro_tratavel_sem_sobrescrever_o_arquivo(string conteudo)
    {
        using var pasta = Ambiente.PastaDeTeste("perfis-corrompidos");
        var arquivo = Path.Combine(pasta, "perfis-do-plugin.local.json");
        File.WriteAllText(arquivo, conteudo);

        Assert.Throws<InvalidDataException>(() => PerfisDoPlugin.Ler(pasta));
        Assert.Throws<InvalidDataException>(() => PerfisDoPlugin.Escolher(pasta, "2", Outro, Padrao));
        Assert.Equal(conteudo, File.ReadAllText(arquivo));
        Assert.Empty(Directory.GetFiles(pasta, "*.tmp"));
    }
}
