using System.Text.Json;
using System.Text.Json.Nodes;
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
        ComponentesDoKit.SincronizarEntregaAsync(origens, Controle, compilacao, plugins, (pasta, fonte) =>
        {
            Assert.Equal(origens.PastaKitPadrao, pasta);
            Assert.Equal(Fonte, fonte);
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
        var primeira = ComponentesDoKit.SincronizarEntregaAsync(origens, Controle, Compilacao, plugins, (_, _) =>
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Copia_sem_origem_independente_consulta_a_Engenharia_mesmo_com_registro_antigo_do_Codex(bool semFonte)
    {
        var copia = Path.Combine(origens.PastaPmvni, "KIT");
        Gravar(Path.Combine(origens.PastaPmvni, "instalacao.json"),
            new { modo_kit = "copia", kit_root = copia, fonte = semFonte ? null : Path.Combine(origens.PastaPmvni, "kit") + "\\" });
        Gravar(Path.Combine(origens.CodexHome, "pmvni-kit.json"), new { kit_root = copia, fonte = copia });
        Gravar(Path.Combine(copia, "01 - PLUGINS", "plugins", "analise-chatgpt", ".codex-plugin", "plugin.json"),
            new { version = "1.1.26" });
        var (fonte, local) = ComponentesDoKit.FonteDoKit(origens);
        Assert.Equal(copia, local);
        Assert.Equal(@"\\srv-fileserver.PMVNI.PREF\pmvni\Obras\Engenharia\KIT DE TREINAMENTO DE IA (PMVNI)", fonte);
    }

    [Theory]
    [InlineData("local")]
    [InlineData("espelho")]
    public void Mestre_preserva_a_propria_origem(string modo)
    {
        Gravar(Path.Combine(origens.PastaPmvni, "instalacao.json"),
            new { modo_kit = modo, kit_root = Fonte, fonte = Fonte });
        Assert.Equal((Fonte, Fonte), ComponentesDoKit.FonteDoKit(origens));
    }

    [Fact]
    public async Task Rele_a_pasta_corrigida_pelo_instalador_antes_de_confirmar_a_entrega()
    {
        var registro = Path.Combine(origens.PastaPmvni, "instalacao.json");
        Gravar(registro, new { modo_kit = "copia", fonte = Fonte, kit_root = Path.Combine(raiz, "antiga") });
        await ComponentesDoKit.SincronizarEntregaAsync(origens, Controle, Compilacao, plugins, (_, _) =>
        {
            Gravar(registro, new { modo_kit = "copia", fonte = Fonte, kit_root = origens.PastaKitPadrao });
            return Task.CompletedTask;
        });
        await Sincronizar();
        Assert.Equal(0, chamadas);
    }

    [Fact]
    public void Uma_terceira_pasta_nos_registros_exige_conferir_o_kit_completo()
    {
        var plugin = new LinhaComponente(ComponentesDoKit.AnaliseChatGpt, "1.1.26", "1.1.26",
            SituacaoComponente.EmDia, "", false);
        var leitura = new LeituraDoKit([plugin], Fonte, true, origens.PastaKitPadrao, "");
        JsonArray divergencias = [new JsonObject { ["raiz"] = origens.PastaKitPadrao }];
        var antiga = Path.Combine(raiz, "antiga");
        var reparar = ComponentesDoKit.ConferirFontes(plugin, divergencias, leitura, antiga);
        Assert.Contains(antiga, reparar.Detalhe);
        Assert.Contains(origens.PastaKitPadrao, reparar.Detalhe);
        Assert.True(reparar.SoPeloTodos);
        Assert.False(ComponentesDoKit.ConferirFontes(plugin, divergencias, leitura, Fonte).SoPeloTodos);
        Assert.True(ComponentesDoKit.ConferirFontes(plugin, [], leitura with { CopiaSemFonte = true }, Fonte).SoPeloTodos);
    }

    [Theory]
    [InlineData(SituacaoComponente.Ausente)]
    [InlineData(SituacaoComponente.NaoVerificado)]
    public void Reparo_precisa_reencontrar_o_plugin_atualizado(SituacaoComponente estado)
    {
        var plugin = new LinhaComponente(ComponentesDoKit.AnaliseChatGpt, "1.1.26", "1.1.30",
            SituacaoComponente.AtualizacaoDisponivel, "", false);
        var pedido = ComponentesDoKit.ConferirFontes(plugin, [new JsonObject { ["raiz"] = origens.PastaKitPadrao }]);
        var leitura = new LeituraDoKit([plugin with { Situacao = estado }], Fonte, true, origens.PastaKitPadrao, "");
        Assert.Equal("10", ComponentesDoKit.CodigoAposConferencia("0", pedido, leitura));
    }

    [Fact]
    public void Reparo_nao_confirma_sucesso_se_o_plugin_continua_na_versao_antiga()
    {
        var plugin = new LinhaComponente(ComponentesDoKit.AnaliseChatGpt, "1.1.26", "1.1.30",
            SituacaoComponente.AtualizacaoDisponivel, "", false);
        var pedido = ComponentesDoKit.ConferirFontes(plugin, [new JsonObject { ["raiz"] = origens.PastaKitPadrao }]);
        var leitura = new LeituraDoKit([plugin], Fonte, true, origens.PastaKitPadrao, "");
        Assert.Equal("10", ComponentesDoKit.CodigoAposConferencia("0", pedido, leitura));
        Assert.Equal("10", ComponentesDoKit.CodigoAposConferencia("0", null, leitura));
    }

    [Fact]
    public async Task Divergencia_de_fontes_com_plugin_em_dia_atualiza_o_indice_e_a_legislacao()
    {
        var plugin = new LinhaComponente(ComponentesDoKit.AnaliseChatGpt, "1.1.26", "1.1.26", SituacaoComponente.EmDia, "", false);
        var divergencias = new JsonArray(new JsonObject { ["raiz"] = origens.PastaKitPadrao });
        var reparar = ComponentesDoKit.ConferirFontes(plugin, divergencias);
        Assert.True(reparar.FontesDivergentes);
        Assert.Contains(origens.PastaKitPadrao, reparar.Detalhe);
        Assert.False(reparar.SoPeloTodos);
        File.WriteAllText(Path.Combine(raiz, "atualizar-kit.ps1"), "# simulado");
        var aberturas = new List<System.Diagnostics.ProcessStartInfo>();
        await ComponentesDoKit.AtualizarAsync(reparar, [], raiz, origens.PastaKitPadrao, aberturas.Add,
            pastaPmvni: origens.PastaPmvni, fonte: Fonte);
        var argumentos = Assert.Single(aberturas).ArgumentList;
        Assert.Contains("-Modulo", argumentos);
        Assert.Contains("modelos", argumentos);
        Assert.DoesNotContain("-SomentePlugin", argumentos);
        var leitura = new LeituraDoKit([reparar], Fonte, true, origens.PastaKitPadrao, "");
        Assert.Equal("10", ComponentesDoKit.CodigoAposConferencia("0", reparar, leitura));
        Assert.Equal("10", ComponentesDoKit.CodigoAposConferencia("0", null, leitura));
        Assert.Equal("41", ComponentesDoKit.CodigoAposConferencia("41", reparar, leitura));
        var conferido = ComponentesDoKit.ConferirFontes(plugin, []);
        Assert.Same(plugin, conferido);
        Assert.Equal("0", ComponentesDoKit.CodigoAposConferencia("0", reparar, leitura with { Linhas = [conferido] }));
        Assert.True(ComponentesDoKit.ConferirFontes(plugin with { Situacao = SituacaoComponente.AtualizacaoDisponivel },
            divergencias).SoPeloTodos);
    }

    [Theory]
    [InlineData(@"Z:\")]
    [InlineData(@"Z:\Engenharia\")]
    [InlineData(@"O:\")]
    [InlineData(@"\\srv-fileserver\PMVNI\Obras\Engenharia\")]
    public async Task Fonte_da_engenharia_sem_unidade_mapeada_so_tenta_enderecos_oficiais(string prefixo)
    {
        const string kit = "KIT DE TREINAMENTO DE IA (PMVNI)";
        const string nome = @"\\srv-fileserver.PMVNI.PREF\pmvni\Obras\Engenharia\" + kit;
        const string ip = @"\\172.16.100.210\pmvni\Obras\Engenharia\" + kit;
        const string motor = @"\00 - INDICE DO KIT\instalador.ps1";
        var acessos = new List<string>();
        var origem = await ComponentesDoKit.FontePublicadaAsync(prefixo + kit, p =>
        {
            acessos.Add(p);
            return p == ip + motor;
        });
        Assert.Equal(new[] { nome + motor, ip + motor }, acessos);
        Assert.Equal(ip, origem);
        Assert.Equal(nome, await ComponentesDoKit.FontePublicadaAsync(prefixo + kit, _ => true));
        Assert.Null(await ComponentesDoKit.FontePublicadaAsync(prefixo + kit, _ => false));
        Assert.Equal(Fonte, await ComponentesDoKit.FontePublicadaAsync(Fonte, _ => throw new Exception()));
        File.WriteAllText(Path.Combine(raiz, "atualizar-kit.ps1"), "# simulado");
        var automatico = ComponentesDoKit.InicioAutomatico([], raiz, origens.PastaKitPadrao, origens.PastaPmvni, out _, origem);
        Assert.NotNull(automatico);
        var avulsos = new List<System.Diagnostics.ProcessStartInfo>();
        ComponentesDoKit.IniciarAtualizacao("analise-chatgpt", [], raiz, origens.PastaKitPadrao, avulsos.Add, fonte: origem);
        foreach (var chamada in new[] { automatico, Assert.Single(avulsos) })
        {
            Assert.Contains("-ServidorKit", chamada.ArgumentList);
            Assert.Contains("IP", chamada.ArgumentList);
        }
    }

    [Fact]
    public async Task Versao_incompativel_na_fonte_nao_executa_o_instalador()
    {
        Gravar(Path.Combine(Fonte, "01 - PLUGINS", "plugins", "analise-chatgpt", ".codex-plugin", "plugin.json"), new { version = "0.0.1" });
        await Assert.ThrowsAsync<InvalidDataException>(() => Sincronizar());
        Assert.Equal(0, chamadas);
    }

    public void Dispose() => Directory.Delete(raiz, true);
}
