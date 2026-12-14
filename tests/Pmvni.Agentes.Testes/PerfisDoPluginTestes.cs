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

    [Fact]
    public void predefinicao_guarda_todos_os_perfis_sem_mudar_as_escolhas_ativas()
    {
        using var pasta = Ambiente.PastaDeTeste("predefinicao-salva");
        var perfis = Enumerable.Range(1, 15).ToDictionary(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture), _ => Padrao);
        perfis["8"] = Outro;
        perfis["auditoria"] = new("gpt-6.3-astra", "high");
        PerfisDoPlugin.Escolher(pasta, "2", Outro, Padrao);
        PerfisDoPlugin.SalvarPreDefinicao(pasta, Provedor.ChatGpt, perfis);
        var salva = PerfisDoPlugin.LerPreDefinicao(pasta, Provedor.ChatGpt);
        Assert.Equal(16, salva.Count);
        foreach (var (etapa, perfil) in perfis) Assert.Equal(perfil, salva[etapa]);
        Assert.Empty(PerfisDoPlugin.LerPreDefinicao(pasta, Provedor.Claude));
        Assert.Empty(PerfisDoPlugin.LerPreDefinicao(pasta, Provedor.Antigravity));
        Assert.Equal("2", Assert.Single(PerfisDoPlugin.Ler(pasta)).Key);
        var padroes = perfis.Keys.ToDictionary(e => e, _ => Padrao);
        PerfisDoPlugin.EscolherTodos(pasta, salva, padroes, Provedor.ChatGpt);
        var ativas = PerfisDoPlugin.Ler(pasta);
        foreach (var (etapa, perfil) in perfis) Assert.Equal(perfil, ativas.GetValueOrDefault(etapa, padroes[etapa]));
        perfis["1"] = Outro;
        PerfisDoPlugin.SalvarPreDefinicao(pasta, Provedor.ChatGpt, perfis);
        perfis.Remove("auditoria");
        Assert.Throws<InvalidDataException>(() => PerfisDoPlugin.SalvarPreDefinicao(pasta, Provedor.ChatGpt, perfis));
        var revisada = PerfisDoPlugin.LerPreDefinicao(pasta, Provedor.ChatGpt);
        Assert.Equal(Outro, revisada["1"]);
        Assert.Equal(salva["auditoria"], revisada["auditoria"]);
        Assert.Empty(Directory.GetFiles(pasta, "*.tmp"));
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
