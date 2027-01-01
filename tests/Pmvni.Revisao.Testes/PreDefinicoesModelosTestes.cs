using Pmvni.Agentes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class PreDefinicoesModelosTestes
{
    [Fact]
    public void Mesmo_o_padrao_salvo_exige_nivel_compativel_com_catalogo_confirmado()
    {
        var padrao = Etapas.ToDictionary(e => e, e => ("gpt-6.2-sol", "ultra"));
        Assert.NotNull(PreDefinicoesModelos.Impedimento(padrao, Codex, padrao));
        Assert.Null(PreDefinicoesModelos.Impedimento(padrao, [], padrao));
    }

    [Fact]
    public void ReservaNaoRebaixaAstraAoAbrirAjustes()
    {
        var reserva = CatalogoIa.Reserva(FonteIa.Codex).Modelos;
        var atuais = Etapas.ToDictionary(e => e, e => ("gpt-6.3-astra", PreDefinicoesModelos.NivelDaEtapa(e)));
        Assert.Equal("astra", PreDefinicoesModelos.Identificar(atuais, reserva, false));
    }

    static readonly string[] Etapas = [.. Enumerable.Range(1, 15).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)), "auditoria"];
    static readonly string[] Todos = ["low", "medium", "high", "xhigh", "max"];

    static readonly IReadOnlyList<ModeloIa> Codex =
    [
        new("gpt-6.2-astra", "GPT-6.2 Astra", Todos, "low"),
        new("gpt-6.2-sol", "GPT-6.2 Sol", Todos, "low"),
        new("gpt-6.1-sol", "GPT-6.1 Sol", Todos, "medium"),
        new("gpt-6.1-terra", "GPT-6.1 Terra", Todos, "low"),
        new("gpt-6-astra", "GPT-6 Astra", Todos, "low"),
        new("gpt-5.6-terra", "GPT-5.6 Terra", Todos, "medium"),
    ];

    static readonly IReadOnlyList<ModeloIa> Claude =
    [
        new("claude-opus-5-5", "Opus 5.5", Todos, "medium"),
        new("claude-opus-5-1", "Opus 5.1", Todos, "medium"),
        new("claude-fable-5-2", "Fable 5.2", ["medium", "high", "max"], "medium"),
        new("claude-sonnet-5-5", "Sonnet 5.5", Todos, "medium"),
        new("claude-haiku-5-5", "Haiku 5.5", ["low", "medium"], "low"),
    ];

    [Fact]
    public void OsDoisProvedoresTemTresPreDefinicoesComAAtualPrimeiro()
    {
        Assert.Equal(["terra", "sol", "astra"], PreDefinicoesModelos.Do(claude: false).Select(p => p.Id));
        Assert.Equal(["sonnet", "opus", "fable"], PreDefinicoesModelos.Do(claude: true).Select(p => p.Id));
        Assert.All(PreDefinicoesModelos.Do(false).Concat(PreDefinicoesModelos.Do(true)), p => Assert.True(char.IsUpper(p.Nome[0]) && char.IsUpper(p.Descricao[0])));
    }

    [Fact]
    public void AntigravityTemCarbonHydrogenENeonComNiveisDoAgy()
    {
        var gemini = CatalogoIa.ModelosAntigravity;
        Assert.Equal(["carbon", "hydrogen", "neon"], PreDefinicoesModelos.Do(Pmvni.Agentes.Provedor.Antigravity).Select(p => p.Id));
        Assert.Equal("gemini-4-carbon", PreDefinicoesModelos.MaisNovo(["gemini-3-carbon", "gemini-4-carbon", "gemini-4-neon"], "carbon", Pmvni.Agentes.Provedor.Antigravity));
        Assert.Equal("gemini-4.5-carbon", PreDefinicoesModelos.MaisNovo(["gemini-4-carbon", "gemini-4.5-carbon"], "carbon", Pmvni.Agentes.Provedor.Antigravity));
        var carbon = PreDefinicoesModelos.Perfis(PreDefinicoesModelos.Do(Pmvni.Agentes.Provedor.Antigravity)[0], gemini, Etapas, Pmvni.Agentes.Provedor.Antigravity)!;
        Assert.Equal(("gemini-4-carbon", "low"), carbon["1"]);
        Assert.Equal(("gemini-4-carbon", "medium"), carbon["7"]);
        Assert.Equal(("gemini-4-carbon", "high"), carbon["auditoria"]);
        Assert.Equal("carbon", PreDefinicoesModelos.Identificar(carbon, gemini, Pmvni.Agentes.Provedor.Antigravity));
    }

    [Fact]
    public void CadaPreDefinicaoUsaOModeloMaisNovoDaFamilia()
    {
        var sol = PreDefinicoesModelos.Perfis(PreDefinicoesModelos.Do(false)[1], Codex, Etapas, claude: false)!;
        Assert.All(sol.Values, p => Assert.Equal("gpt-6.2-sol", p.Modelo));
        var terra = PreDefinicoesModelos.Perfis(PreDefinicoesModelos.Do(false)[0], Codex, Etapas, claude: false)!;
        Assert.All(terra.Values, p => Assert.Equal("gpt-6.1-terra", p.Modelo));
        var opus = PreDefinicoesModelos.Perfis(PreDefinicoesModelos.Do(true)[1], Claude, Etapas, claude: true)!;
        Assert.All(opus.Values, p => Assert.Equal("claude-opus-5-5", p.Modelo));
        Assert.Equal("claude-opus-6", PreDefinicoesModelos.MaisNovo(["claude-opus-5-5", "claude-opus-6", "claude-sonnet-7"], "opus", claude: true));
        Assert.Equal("claude-sonnet-5-10", PreDefinicoesModelos.MaisNovo(["claude-sonnet-5-9", "claude-sonnet-5-10"], "sonnet", claude: true));
    }

    [Fact]
    public void ANivelSegueADistribuicaoAtualEOQueOModeloAceita()
    {
        var astra = PreDefinicoesModelos.Perfis(PreDefinicoesModelos.Do(false)[2], Codex, Etapas, claude: false)!;
        Assert.Equal("low", astra["1"].Esforco);
        Assert.Equal("low", astra["2"].Esforco);
        Assert.Equal("medium", astra["3"].Esforco);
        Assert.Equal("medium", astra["15"].Esforco);
        Assert.Equal("high", astra["auditoria"].Esforco);
        // O Fable desta lista não tem "low": os grupos 1 e 2 ficam com o mais próximo.
        var fable = PreDefinicoesModelos.Perfis(PreDefinicoesModelos.Do(true)[2], Claude, Etapas, claude: true)!;
        Assert.Equal("medium", fable["1"].Esforco);
        Assert.Equal("high", fable["auditoria"].Esforco);
        Assert.Equal("high", PreDefinicoesModelos.NivelProximo("xhigh", ["low", "high"]));
        Assert.Equal("max", PreDefinicoesModelos.NivelProximo("xhigh", ["medium", "max"])); // empate: o mais alto
        Assert.Equal("medium", PreDefinicoesModelos.NivelProximo("medium", []));
    }

    [Fact]
    public void FamiliaAusenteDeixaAPreDefinicaoIndisponivel()
    {
        IReadOnlyList<ModeloIa> soCincoSeis = [new("gpt-5.6-terra", "GPT-5.6 Terra", Todos, "medium"), new("gpt-5.6-sol", "GPT-5.6 Sol", Todos, "medium")];
        Assert.Null(PreDefinicoesModelos.Perfis(PreDefinicoesModelos.Do(false)[2], soCincoSeis, Etapas, claude: false));
        Assert.NotNull(PreDefinicoesModelos.Perfis(PreDefinicoesModelos.Do(false)[0], soCincoSeis, Etapas, claude: false));
    }

    [Fact]
    public void AstraAtualConfereTodasAsEtapasInclusiveEsforcoEAuditoria()
    {
        ModeloIa[] catalogo = [new("gpt-6.3-astra", "GPT-6.3 Astra", Todos, "medium"), .. Codex];
        var perfis = Etapas.ToDictionary(e => e, e => ("gpt-6.3-astra", e switch
        {
            "1" or "2" => "low", "auditoria" => "high", _ => "medium",
        }));
        string Identificar() => PreDefinicoesModelos.Identificar(perfis, catalogo, Provedor.ChatGpt);
        Assert.Equal("astra", Identificar());
        foreach (var etapa in Etapas)
        {
            var original = perfis[etapa];
            perfis[etapa] = ("gpt-6.2-astra", original.Item2);
            Assert.Equal(PreDefinicoesModelos.Personalizada, Identificar());
            perfis[etapa] = (original.Item1, "max");
            Assert.Equal(PreDefinicoesModelos.Personalizada, Identificar());
            perfis.Remove(etapa);
            Assert.Equal(PreDefinicoesModelos.Personalizada, Identificar());
            perfis[etapa] = original;
            Assert.Equal("astra", Identificar());
        }
    }

    [Fact]
    public void PlanoMistoESalvaConferemChavesVersaoENivelSemSubstituirModelo()
    {
        var padrao = Etapas.ToDictionary(e => e, e => (e is "1" or "2" ? "claude-sonnet-5-5" : "claude-opus-5-5", "medium"));
        var salva = padrao.ToDictionary(p => p.Key, p => p.Value);
        salva["auditoria"] = ("claude-opus-5-1", "high");
        string Identificar(Dictionary<string, (string, string)> atual) => PreDefinicoesModelos.Identificar(atual, Claude, Provedor.Claude, padrao, salva);
        Assert.Equal(PreDefinicoesModelos.Padrao, Identificar(padrao));
        Assert.Equal(PreDefinicoesModelos.Salva, Identificar(salva));
        Assert.Null(PreDefinicoesModelos.Impedimento(salva, Claude, padrao));
        var copia = salva.ToDictionary(p => p.Key, p => p.Value);
        copia["auditoria"] = ("claude-opus-5-5", "high");
        Assert.Equal(PreDefinicoesModelos.Personalizada, Identificar(copia));
        copia["auditoria"] = ("claude-haiku-5-5", "high");
        Assert.NotNull(PreDefinicoesModelos.Impedimento(copia, Claude, padrao));
        copia["auditoria"] = ("claude-opus-5-0", "high");
        Assert.NotNull(PreDefinicoesModelos.Impedimento(copia, Claude, padrao));
        copia.Remove("auditoria");
        copia["16"] = ("claude-opus-5-5", "high");
        Assert.NotNull(PreDefinicoesModelos.Impedimento(copia, Claude, padrao));
        Assert.Equal(PreDefinicoesModelos.Personalizada, Identificar(copia));
    }

    [Fact]
    public void AsEscolhasDeAgoraIdentificamAPreDefinicaoOuPersonalizada()
    {
        var sonnet = PreDefinicoesModelos.Perfis(PreDefinicoesModelos.Do(true)[0], Claude, Etapas, claude: true)!;
        var atuais = sonnet.ToDictionary(p => p.Key, p => p.Value);
        Assert.Equal("sonnet", PreDefinicoesModelos.Identificar(atuais, Claude, claude: true));
        atuais["7"] = ("claude-opus-5-5", "medium"); // mexeu num grupo à mão
        Assert.Equal(PreDefinicoesModelos.Personalizada, PreDefinicoesModelos.Identificar(atuais, Claude, claude: true));
        var terra = PreDefinicoesModelos.Perfis(PreDefinicoesModelos.Do(false)[0], Codex, Etapas, claude: false)!;
        Assert.Equal("terra", PreDefinicoesModelos.Identificar(terra, Codex, claude: false));
        Assert.Equal(PreDefinicoesModelos.Personalizada, PreDefinicoesModelos.Identificar(new Dictionary<string, (string, string)>(), Codex, claude: false));
    }
}
