using System.Text.Json;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class AtualizacaoKitPorCompilacaoTestes : IDisposable
{
    const string Compilacao = "20261228120000";
    readonly string raiz = Directory.CreateTempSubdirectory("pmvni-kit-entrega-").FullName;
    readonly ComponentesDaEntrega plugins = new("1.0.1", "1.0.2", "1.0.3");
    readonly OrigensDoKit origens;
    string Fonte => Path.Combine(raiz, "fonte");
    string Controle => Path.Combine(raiz, "controle");
    string RegistroClaude => Path.Combine(origens.PastaClaude!, "plugins", "installed_plugins.json");
    int chamadas;

    public AtualizacaoKitPorCompilacaoTestes()
    {
        origens = new(Path.Combine(raiz, "codex"), Path.Combine(raiz, "claude"), Path.Combine(raiz, "PMVNI"), Path.Combine(raiz, "KIT"));
        Gravar(Path.Combine(origens.PastaPmvni, "instalacao.json"),
            new { modo_kit = "copia", fonte = Fonte, kit_root = origens.PastaKitPadrao });
        foreach (var pasta in new[] { Fonte, origens.PastaKitPadrao })
        {
            var d = Path.Combine(pasta, "01 - PLUGINS", "plugins");
            Gravar(Path.Combine(d, "analise-chatgpt", ".codex-plugin", "plugin.json"), new { version = plugins.ChatGpt });
            Gravar(Path.Combine(d, "analise-claude", ".claude-plugin", "plugin.json"), new { version = plugins.Claude });
            Gravar(Path.Combine(d, "analise-antigravity", "plugin.json"), new { version = plugins.Antigravity });
        }
        Directory.CreateDirectory(Path.Combine(origens.CodexHome, "plugins", "cache", "pmvni-kit", "analise-chatgpt", plugins.ChatGpt));
        InstalarClaude();
    }

    static void Gravar(string arquivo, object valor)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
        File.WriteAllText(arquivo, JsonSerializer.Serialize(valor));
    }

    void InstalarClaude() => Gravar(RegistroClaude,
        new { plugins = new Dictionary<string, object> { ["analise-claude@pmvni-local"] = new { version = plugins.Claude } } });

    Task Sincronizar(string compilacao = Compilacao, Action? instalar = null) =>
        ComponentesDoKit.SincronizarEntregaAsync(origens, Controle, compilacao, plugins, pasta =>
        {
            Assert.Equal(origens.PastaKitPadrao, pasta);
            chamadas++;
            instalar?.Invoke();
            return Task.CompletedTask;
        });

    [Fact]
    public async Task Ao_reabrir_a_9_1_com_plugins_em_dia_atualiza_uma_vez_por_compilacao()
    {
        async Task Conferir(string compilacao)
        {
            var m = new ManifestoAtualizacao("9.1.0", compilacao, new string('A', 64), 1234567, null, null) { Componentes = plugins };
            var estado = await RegrasAtualizacao.AplicarEntregaAsync(m, compilacao, "9.1", "", "",
                _ => Sincronizar(m.Compilacao), e => Assert.Fail(e.Message));
            Assert.Equal(EtapaAtualizacao.EmDia, estado.Etapa);
        }
        await Conferir(Compilacao);
        await Conferir(Compilacao);
        Assert.Equal(1, chamadas);
        await Conferir("20261228120100");
        await Conferir("20261228120100");
        Assert.Equal(2, chamadas);
    }

    [Fact]
    public async Task Fonte_inacessivel_adiamento_e_pendencias_nao_confirmam_o_kit()
    {
        Directory.Move(Fonte, Fonte + "-offline");
        await Assert.ThrowsAsync<InvalidDataException>(() => Sincronizar());
        Assert.Equal(0, chamadas);
        Directory.Move(Fonte + "-offline", Fonte);
        foreach (var codigo in new[] { "4", "10", "41" })
            await Assert.ThrowsAsync<InvalidDataException>(() => Sincronizar(instalar: () =>
                throw new InvalidDataException(ComponentesDoKit.TextoDoCodigo(codigo))));
        await Sincronizar();
        Directory.Move(Fonte, Fonte + "-offline");
        await Sincronizar();
        Assert.Equal(4, chamadas);
    }

    [Fact]
    public async Task Confere_o_resultado_e_repara_plugins_mesmo_apos_confirmar_a_compilacao()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => Sincronizar(instalar: () => File.Delete(RegistroClaude)));
        InstalarClaude();
        await Sincronizar();
        File.Delete(RegistroClaude);
        await Sincronizar(instalar: InstalarClaude);
        await Sincronizar();
        Assert.Equal(3, chamadas);
    }

    [Fact]
    public async Task Repara_manifesto_do_kit_local_mesmo_com_recibo_valido_e_plugins_instalados()
    {
        await Sincronizar();
        Assert.Equal(1, chamadas);
        var manifesto = Path.Combine(origens.PastaKitPadrao, "01 - PLUGINS", "plugins", "analise-chatgpt", ".codex-plugin", "plugin.json");
        File.Delete(manifesto);
        await Sincronizar(instalar: () => Gravar(manifesto, new { version = plugins.ChatGpt }));
        Assert.Equal(2, chamadas);
        Directory.Move(Fonte, Fonte + "-offline");
        await Sincronizar();
        Assert.Equal(2, chamadas);
    }

    [Fact]
    public async Task Outra_janela_nao_repete_a_atualizacao_em_andamento()
    {
        var fim = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inicio = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var primeira = ComponentesDoKit.SincronizarEntregaAsync(origens, Controle, Compilacao, plugins, _ =>
        {
            inicio.SetResult();
            return fim.Task;
        });
        try
        {
            await inicio.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Assert.ThrowsAnyAsync<IOException>(() => Sincronizar());
        }
        finally { fim.SetResult(); await primeira; }
        await Sincronizar();
        Assert.Equal(0, chamadas);
    }

    public void Dispose() => Directory.Delete(raiz, true);
}
