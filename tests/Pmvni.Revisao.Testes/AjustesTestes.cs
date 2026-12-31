using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Pmvni.Agentes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Ajustes locais do app (<c>&lt;dados&gt;\ajustes.json</c>, Tarefa 8): lembram módulo e aba; arquivo corrompido volta ao padrão.</summary>
public class AjustesTestes
{
    [Fact]
    public void perfil_visual_conserva_valores_extremos_e_restaura_vidro_integral()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-vidro");
        var caminho = Path.Combine(pasta, Ajustes.NomeArquivo);
        File.WriteAllText(caminho, """{"tema":"escuro","vidro":101,"desfoque":-1,"animacoes":"não"}""");
        var a = Ajustes.Carregar(pasta);
        Assert.Equal("escuro", a.Tema);
        Assert.Equal((true, true, true, 100, 10), (a.MicaAlt, a.Animacoes, a.Transparencia, a.Vidro, a.Desfoque));
        a.MicaAlt = a.Animacoes = a.Transparencia = false;
        a.Vidro = 0;
        a.Desfoque = 48;
        a.Salvar(pasta);
        var b = Ajustes.Carregar(pasta);
        Assert.Equal((false, false, false, 0, 48), (b.MicaAlt, b.Animacoes, b.Transparencia, b.Vidro, b.Desfoque));
        b.RestaurarPadrao();
        Assert.Equal((true, true, true, 100, 10), (b.MicaAlt, b.Animacoes, b.Transparencia, b.Vidro, b.Desfoque));
    }

    [Fact]
    public void captura_com_perfil_proprio_nao_herda_processos_nem_bases_da_estacao()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-captura");
        string raiz = pasta;
        var a = Ajustes.Carregar(raiz);
        a.IsolarFontesDeTeste(raiz);
        Assert.Equal(Path.Combine(raiz, "processos"), a.PastaProcessosEfetiva);
        Assert.Equal(Path.Combine(raiz, "qgis"), a.PastasQgis.Rede);
        Assert.Equal(a.PastasQgis.Rede, a.PastasQgis.Alternativa);
        Assert.Equal(Path.Combine(raiz, "alfresco"), a.PastasAlfresco.Rede);
        Assert.Equal(a.PastasAlfresco.Rede, a.PastasAlfresco.Alternativa);
        Assert.Equal(Ajustes.PastaProcessosPadrao, Ajustes.Carregar(raiz).PastaProcessosEfetiva);
    }

    [Fact]
    public async Task navegacao_rapida_grava_so_o_estado_mais_recente_e_respeita_gravacao_imediata()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-navegacao");
        var a = Ajustes.Carregar(pasta);
        a.Modulo = Modulo.Ajustes;
        var primeira = a.SalvarNavegacaoAsync(pasta);
        Assert.True(a.NavegacaoPendente);
        a.Modulo = Modulo.Processos;
        var segunda = a.SalvarNavegacaoAsync(pasta);
        Assert.False(await primeira);
        Assert.True(await segunda);
        Assert.False(a.NavegacaoPendente);
        Assert.Equal(Modulo.Processos, Ajustes.Carregar(pasta).Modulo);
        a.Modulo = Modulo.Imoveis;
        var antiga = a.SalvarNavegacaoAsync(pasta);
        a.Tema = "claro";
        a.Modulo = Modulo.Relatorios;
        a.Salvar(pasta);
        Assert.False(await antiga);
        var final = Ajustes.Carregar(pasta);
        Assert.Equal(Modulo.Relatorios, final.Modulo);
        Assert.Equal("claro", final.Tema);
        Assert.False(a.NavegacaoPendente);
    }

    [Fact]
    public async Task ajuste_pendente_usa_uma_copia_e_nao_devolve_uma_opcao_antes_da_restauracao()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-copia");
        var a = Ajustes.Carregar(pasta);
        a.Tema = "escuro";
        a.Modulo = Modulo.Ajustes;
        var tarefa = a.SalvarNavegacaoAsync(pasta);
        a.Tema = "claro";
        Assert.True(await tarefa);
        Assert.Equal("escuro", Ajustes.Carregar(pasta).Tema);
        var cancelada = a.SalvarNavegacaoAsync(pasta);
        a.Salvar(pasta, restaurar: true);
        Assert.False(await cancelada);
        Assert.Equal("sistema", Ajustes.Carregar(pasta).Tema);
        Assert.Equal("sistema", a.Tema);
    }

    [Fact]
    public void trocar_de_modulo_em_outra_janela_preserva_as_preferencias_alteradas_na_primeira()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-janelas");
        new Ajustes { Tema = "claro" }.Salvar(pasta);
        var a = Ajustes.Carregar(pasta);
        var b = Ajustes.Carregar(pasta);
        a.Tema = "escuro";
        a.PastaQgis = @"D:\mapas-ficticios";
        a.Salvar(pasta);
        b.Modulo = Modulo.Ajustes;
        b.Salvar(pasta);
        b.LargurasPaineis["lista"] = 325;
        b.Salvar(pasta);
        a.MarcasRevisao = !a.MarcasRevisao;
        a.Salvar(pasta);
        var reaberto = Ajustes.Carregar(pasta);
        Assert.Equal("escuro", reaberto.Tema);
        Assert.Equal(a.PastaQgis, reaberto.PastaQgis);
        Assert.Equal(Modulo.Ajustes, reaberto.Modulo);
        Assert.Equal(a.MarcasRevisao, reaberto.MarcasRevisao);
        Assert.Equal(325, reaberto.LargurasPaineis["lista"]);
    }

    [Fact]
    public async Task gravacoes_simultaneas_preservam_alteracoes_em_opcoes_diferentes()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-simultaneos");
        var a = Ajustes.Carregar(pasta);
        var b = Ajustes.Carregar(pasta);
        a.Tema = "escuro";
        b.Modulo = Modulo.Ajustes;
        await Task.WhenAll(Task.Run(() => a.Salvar(pasta)), Task.Run(() => b.Salvar(pasta)));
        var reaberto = Ajustes.Carregar(pasta);
        Assert.Equal("escuro", reaberto.Tema);
        Assert.Equal(Modulo.Ajustes, reaberto.Modulo);
        Assert.Empty(Directory.GetFiles(pasta, "*.tmp"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task janelas_preservam_abas_larguras_e_agentes_distintos_na_mesma_opcao(bool inverter)
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-mapas");
        var inicial = new Ajustes();
        inicial.LargurasPaineis["removido"] = 230;
        inicial.Salvar(pasta);
        var a = Ajustes.Carregar(pasta);
        var b = Ajustes.Carregar(pasta);
        a.AbaPorModulo[Modulo.Relatorios] = "Arquivo";
        a.LargurasPaineis.Remove("removido");
        a.LargurasPaineis["lateral"] = 320;
        a.Agentes[Provedor.ChatGpt].Executavel = "a.exe";
        b.AbaPorModulo[Modulo.Ajustes] = "Ajuda";
        b.LargurasPaineis["propriedades"] = 400;
        b.Agentes[Provedor.Claude].Executavel = "b.exe";
        b.Agentes[Provedor.ChatGpt].AvisoVersao = Ajustes.VersaoAviso;
        b.Agentes[Provedor.ChatGpt].AvisoEm = DateTimeOffset.UnixEpoch;
        (inverter ? b : a).Salvar(pasta);
        Assert.True(await (inverter ? a : b).SalvarNavegacaoAsync(pasta));

        var reaberto = Ajustes.Carregar(pasta);
        Assert.Equal("Arquivo", reaberto.AbaPorModulo[Modulo.Relatorios]);
        Assert.Equal("Ajuda", reaberto.AbaPorModulo[Modulo.Ajustes]);
        Assert.DoesNotContain("removido", reaberto.LargurasPaineis.Keys);
        Assert.Equal(320, reaberto.LargurasPaineis["lateral"]);
        Assert.Equal(400, reaberto.LargurasPaineis["propriedades"]);
        Assert.Equal("a.exe", reaberto.Agentes[Provedor.ChatGpt].Executavel);
        Assert.True(reaberto.Agentes[Provedor.ChatGpt].AvisoAceito);
        Assert.Equal(DateTimeOffset.UnixEpoch, reaberto.Agentes[Provedor.ChatGpt].AvisoEm);
        Assert.Equal("b.exe", reaberto.Agentes[Provedor.Claude].Executavel);
    }

    [Fact]
    public void janelas_combinam_registros_sem_ressuscitar_analise_concluida()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-execucoes");
        var a = Ajustes.Carregar(pasta);
        var b = Ajustes.Carregar(pasta);
        a.ExecucoesChatGpt.Add(new("processo A", "A"));
        b.ExecucoesChatGpt.Add(new("processo B", "B"));
        a.Salvar(pasta);
        b.Salvar(pasta);
        var c = Ajustes.Carregar(pasta);
        Assert.Equal(["A", "B"], c.ExecucoesChatGpt.Select(e => e.Registro).Order());
        a.ExecucoesChatGpt.Clear();
        a.Salvar(pasta);
        c.ExecucoesChatGpt.Add(new("processo C", "C"));
        c.Salvar(pasta);
        Assert.Equal(["B", "C"], Ajustes.Carregar(pasta).ExecucoesChatGpt.Select(e => e.Registro).Order());
    }

    [Fact]
    public void limpar_descarta_abertura_anterior_ainda_na_fila_de_outra_janela()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-fila");
        var a = Ajustes.Carregar(pasta);
        var b = Ajustes.Carregar(pasta);
        b.AdicionarRecente("antes");
        a.LimparRecentes();
        a.Salvar(pasta);
        b.Salvar(pasta);
        Assert.Empty(Ajustes.Carregar(pasta).Recentes);
        b.AdicionarRecente("depois");
        b.Salvar(pasta);
        Assert.Equal(["depois"], Ajustes.Carregar(pasta).Recentes);
    }

    [Fact]
    public void limpeza_gravada_com_atraso_mantem_abertura_posterior()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-fila-inversa");
        var a = Ajustes.Carregar(pasta);
        var b = Ajustes.Carregar(pasta);
        b.AdicionarRecente("antes");
        a.LimparRecentes();
        b.AdicionarRecente("depois");
        b.Salvar(pasta);
        a.Salvar(pasta);
        Assert.Equal(["depois"], Ajustes.Carregar(pasta).Recentes);
    }

    [Fact]
    public void arquivo_e_aba_nao_se_misturam_em_duas_janelas()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-par");
        var a = new Ajustes { PlanilhaAcompanhamento = "A.xlsx", PlanilhaAba = "Obras" };
        a.Salvar(pasta);
        var b = Ajustes.Carregar(pasta);
        a.PlanilhaAcompanhamento = "B.xlsx";
        a.Salvar(pasta);
        b.PlanilhaAba = "Projetos";
        Assert.ThrowsAny<IOException>(() => b.Salvar(pasta));
        var lido = Ajustes.Carregar(pasta);
        Assert.Equal(("B.xlsx", "Obras"), (lido.PlanilhaAcompanhamento, lido.PlanilhaAba));
    }

    [Fact]
    public async Task limpar_recentes_nao_traz_arquivos_de_volta_ao_salvar_em_outra_janela()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-recentes-limpos");
        var a = new Ajustes();
        a.AdicionarRecente("antigo");
        a.AdicionarRecente("reabrir");
        a.Salvar(pasta);
        var b = Ajustes.Carregar(pasta);
        a.LimparRecentes();
        a.Salvar(pasta);
        b.AdicionarRecente("novo");
        Assert.True(await b.SalvarNavegacaoAsync(pasta));
        Assert.Equal(["novo"], Ajustes.Carregar(pasta).Recentes);
        a.LimparRecentes();
        a.Salvar(pasta);
        Assert.Empty(Ajustes.Carregar(pasta).Recentes);
        b.AdicionarRecente("reabrir");
        b.Salvar(pasta);
        Assert.Equal(["reabrir"], Ajustes.Carregar(pasta).Recentes);
    }

    [Fact]
    public async Task aberturas_simultaneas_preservam_os_recentes_e_respeitam_a_ordem_e_o_limite()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-recentes-janelas");
        var inicial = new Ajustes { RecentesMax = 5 };
        foreach (var nome in new[] { "a", "b", "c", "d" }) inicial.AdicionarRecente(nome);
        inicial.Salvar(pasta);
        var a = Ajustes.Carregar(pasta);
        var b = Ajustes.Carregar(pasta);
        a.AdicionarRecente("e");
        b.AdicionarRecente("f");
        await Task.WhenAll(Task.Run(() => a.Salvar(pasta)), Task.Run(() => b.Salvar(pasta)));
        var lista = Ajustes.Carregar(pasta).Recentes;
        Assert.Equal(["e", "f"], lista.Take(2).Order());
        Assert.Equal(["d", "c", "b"], lista.Skip(2));
        // Reabrir o mesmo item que já está no topo local ainda conta como um novo acesso.
        b.AdicionarRecente("f");
        b.Salvar(pasta);
        Assert.Equal(["f", "e", "d", "c", "b"], Ajustes.Carregar(pasta).Recentes);
    }

    [Fact]
    public void trilho_inicia_recolhido_e_lembra_a_escolha_ate_restaurar()
    {
        using var pasta = Ambiente.PastaDeTeste("trilho-expandido");
        var ajustes = Ajustes.Carregar(pasta);
        Assert.False(ajustes.TrilhoExpandido);
        ajustes.TrilhoExpandido = true;
        ajustes.Salvar(pasta);
        var reaberto = Ajustes.Carregar(pasta);
        Assert.True(reaberto.TrilhoExpandido);
        reaberto.RestaurarPadrao();
        Assert.False(reaberto.TrilhoExpandido);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void classificacao_da_planilha_persiste_ao_reabrir(bool decrescente)
    {
        using var pasta = Ambiente.PastaDeTeste("classificacao-planilha");
        var ajustes = new Ajustes { AcompanhamentoClassificacao = "DiasSemAtualizacao", AcompanhamentoDecrescente = decrescente };
        ajustes.Salvar(pasta);
        var reaberto = Ajustes.Carregar(pasta);
        Assert.Equal("DiasSemAtualizacao", reaberto.AcompanhamentoClassificacao);
        Assert.Equal(decrescente, reaberto.AcompanhamentoDecrescente);
    }

    [Fact]
    public void ordem_antiga_so_complementa_o_padrao_ate_o_usuario_reorganizar_as_colunas()
    {
        using var pasta = Ambiente.PastaDeTeste("ordem-colunas");
        File.WriteAllText(Path.Combine(pasta, "ajustes.json"), """
            {
              "acompanhamento_colunas_ordem": ["local", "status", "processo", "prioridade"],
              "acompanhamento_colunas_ocultas": ["prioridade"],
              "acompanhamento_larguras": { "status": 204 },
              "acompanhamento_classificacao": "DiasSemAtualizacao",
              "acompanhamento_decrescente": true
            }
            """);
        var a = Ajustes.Carregar(pasta);
        a.Salvar(pasta);
        a = Ajustes.Carregar(pasta);
        Assert.False(a.AcompanhamentoOrdemPersonalizada);
        Assert.Equal(["local", "status", "processo", "prioridade"], a.AcompanhamentoColunasOrdem);

        a.DefinirOrdemAcompanhamento(["status", "processo", "local"]);
        a.Salvar(pasta);
        a = Ajustes.Carregar(pasta);
        Assert.True(a.AcompanhamentoOrdemPersonalizada);
        Assert.Equal(["status", "processo", "local", "prioridade"], a.AcompanhamentoColunasOrdem);
        a.DefinirOrdemAcompanhamento([]);
        Assert.False(a.AcompanhamentoOrdemPersonalizada);
        Assert.Empty(a.AcompanhamentoColunasOrdem);
        Assert.Equal(["prioridade"], a.AcompanhamentoColunasOcultas);
        Assert.Equal(204, a.AcompanhamentoLarguras["status"]);
        Assert.Equal("DiasSemAtualizacao", a.AcompanhamentoClassificacao);
        Assert.True(a.AcompanhamentoDecrescente);
    }

    [Fact]
    public void ajustes_lembram_modulo_e_aba()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes");
        var a = Ajustes.Carregar(pasta);
        Assert.Equal(Modulo.Relatorios, a.Modulo);
        Assert.Equal("sistema", a.Tema);
        Assert.Equal(30, a.IntervaloAutosaveS);
        Assert.True(a.MarcasRevisao);
        Assert.Empty(a.Recentes);

        a.Modulo = Modulo.Ajustes;
        a.AbaPorModulo[Modulo.Relatorios] = "Ajuda";
        a.AbaPorModulo[Modulo.Ajustes] = "Arquivo";
        a.Tema = "escuro";
        a.IntervaloAutosaveS = 60;
        a.MarcasRevisao = false;
        a.Recentes.Add(@"C:\x\a.rpmvni");
        a.PastaProcessos = @"C:\processos";
        a.PastaQgis = @"C:\base qgis";
        a.LeisFavoritas.AddRange(["lg_1", "lg_2"]);
        a.Salvar(pasta);
        Assert.Equal(@"C:\base qgis", Ajustes.Carregar(pasta).PastaQgis);
        Assert.Equal(new[] { "lg_1", "lg_2" }, Ajustes.Carregar(pasta).LeisFavoritas);

        Assert.True(File.Exists(Path.Combine(pasta, "ajustes.json")));
        Assert.Empty(Directory.GetFiles(pasta, "*.tmp"));
        var b = Ajustes.Carregar(pasta);
        Assert.Equal(Modulo.Ajustes, b.Modulo);
        Assert.Equal("Ajuda", b.AbaPorModulo[Modulo.Relatorios]);
        Assert.Equal("Arquivo", b.AbaPorModulo[Modulo.Ajustes]);
        Assert.Equal("escuro", b.Tema);
        Assert.Equal(60, b.IntervaloAutosaveS);
        Assert.False(b.MarcasRevisao);
        Assert.Equal(new[] { @"C:\x\a.rpmvni" }, b.Recentes);
        Assert.Equal(@"C:\processos", b.PastaProcessos);
    }

    [Fact]
    public void ajustes_corrompidos_voltam_ao_padrao_e_guardam_o_arquivo()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-corrompidos");
        var arquivo = Path.Combine(pasta, "ajustes.json");
        File.WriteAllText(arquivo, "{ \"modulo\": \"Relatorios\", ");

        var a = Ajustes.Carregar(pasta);

        Assert.Equal(Modulo.Relatorios, a.Modulo);
        Assert.Equal(30, a.IntervaloAutosaveS);
        Assert.False(File.Exists(arquivo));
        var guardado = Path.Combine(pasta, "ajustes.corrompido.json");
        Assert.Equal("{ \"modulo\": \"Relatorios\", ", File.ReadAllText(guardado));
    }

    [Theory]
    [InlineData("""{"tema":"escuro","tema":"claro"}""")]
    [InlineData("""{"agentes":{"claude":{},"claude":{}}}""")]
    [InlineData("""{"tema":"\uD800"}""")]
    public void json_ambiguo_ou_com_texto_invalido_e_guardado_sem_impedir_a_abertura(string conteudo)
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-json-invalido");
        var arquivo = Path.Combine(pasta, Ajustes.NomeArquivo);
        File.WriteAllText(arquivo, conteudo);

        var ajustes = Ajustes.Carregar(pasta);

        Assert.Equal("sistema", ajustes.Tema);
        Assert.Equal(conteudo, File.ReadAllText(Path.Combine(pasta, "ajustes.corrompido.json")));
        ajustes.Salvar(pasta);
        Assert.Equal("sistema", Ajustes.Carregar(pasta).Tema);
    }

    [Fact]
    public void gravacao_guarda_json_danificado_depois_da_abertura_sem_substituir_copia_existente()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-danificados");
        var ajustes = Ajustes.Carregar(pasta);
        File.WriteAllText(Path.Combine(pasta, "ajustes.corrompido.json"), "primeiro");
        File.WriteAllText(Path.Combine(pasta, Ajustes.NomeArquivo), "segundo");
        ajustes.Tema = "claro";
        ajustes.Salvar(pasta);

        Assert.Equal("primeiro", File.ReadAllText(Path.Combine(pasta, "ajustes.corrompido.json")));
        Assert.Equal("segundo", File.ReadAllText(Path.Combine(pasta, "ajustes.corrompido_2.json")));
        Assert.Equal("claro", Ajustes.Carregar(pasta).Tema);
    }

    [Fact]
    public void migracao_preserva_o_modelo_antigo_e_as_chaves_futuras_sem_regravar_chaves_aposentadas()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-migracao");
        var arquivo = Path.Combine(pasta, Ajustes.NomeArquivo);
        const string anterior = """
            {"ia_ajuste_modelo":"gpt-6.1-sol","ia_ajuste_esforco":"high","processos_pastas":["a"],
             "opcao_futura":{"nomes":["abc",123]},"versao_gravada":"0.4"}
            """;
        File.WriteAllText(arquivo, anterior);
        var ajustes = Ajustes.Carregar(pasta);
        ajustes.Salvar(pasta);
        var reaberto = Ajustes.Carregar(pasta);
        Assert.Equal(new ModeloEscolhido("gpt-6.1-sol", "high"), reaberto.IaModelos[FonteIa.Codex]);
        reaberto.Salvar(pasta);

        var salvo = JsonNode.Parse(File.ReadAllText(arquivo))!.AsObject();
        Assert.False(salvo.ContainsKey("ia_ajuste_modelo"));
        Assert.False(salvo.ContainsKey("ia_ajuste_esforco"));
        Assert.False(salvo.ContainsKey("processos_pastas"));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(anterior)!["opcao_futura"], salvo["opcao_futura"]));
        Assert.Equal(anterior, File.ReadAllText(Path.Combine(pasta, "ajustes.anterior.json")));
    }

    [Fact]
    public void valores_fora_do_permitido_voltam_ao_padrao()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-invalidos");
        File.WriteAllText(Path.Combine(pasta, "ajustes.json"),
            "{\"modulo\":\"Inexistente\",\"tema\":\"roxo\",\"intervalo_autosave_s\":7,\"aba_por_modulo\":{\"Nada\":\"x\",\"Relatorios\":\"Exibir\"}}");

        var a = Ajustes.Carregar(pasta);

        Assert.Equal(Modulo.Relatorios, a.Modulo);
        Assert.Equal("sistema", a.Tema);
        Assert.Equal(30, a.IntervaloAutosaveS);
        Assert.Equal("Exibir", Assert.Single(a.AbaPorModulo).Value);
    }

    [Fact]
    public void pasta_de_processos_efetiva_usa_o_padrao_do_usuario_ate_escolherem_outra()
    {
        var padrao = Path.Combine(Environment.GetEnvironmentVariable("OneDriveConsumer") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive"), "PMVNI", "SIDNEY JUNIOR", "PROCESSOS");
        var a = new Ajustes();
        Assert.Null(a.PastaProcessos);
        Assert.Equal(padrao, a.PastaProcessosEfetiva);
        Assert.Equal(padrao, Ajustes.PastaProcessosPadrao);

        a.PastaProcessos = "   ";
        Assert.Equal(padrao, a.PastaProcessosEfetiva);

        a.PastaProcessos = @"C:\outra\pasta";
        Assert.Equal(@"C:\outra\pasta", a.PastaProcessosEfetiva);

        // Voltar ao padrão é pôr null; o arquivo guarda a escolha e o padrão não é gravado como se fosse escolha.
        using var pasta = Ambiente.PastaDeTeste("ajustes-pasta-processos");
        new Ajustes().Salvar(pasta);
        Assert.Null(Ajustes.Carregar(pasta).PastaProcessos);
        Assert.Equal(padrao, Ajustes.Carregar(pasta).PastaProcessosEfetiva);
    }

    [Fact]
    public void ajustes_antigo_com_pasta_de_legislacao_e_lido_sem_erro_e_a_chave_e_ignorada()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-legislacao-antiga");
        File.WriteAllText(Path.Combine(pasta, "ajustes.json"),
            "{\"modulo\":\"Processos\",\"tema\":\"escuro\",\"pasta_legislacao\":\"C:\\\\legislacao\",\"pasta_processos\":\"C:\\\\processos\"}");

        var a = Ajustes.Carregar(pasta);

        Assert.Equal(Modulo.Processos, a.Modulo);
        Assert.Equal("escuro", a.Tema);
        Assert.Equal(@"C:\processos", a.PastaProcessos);
        Assert.False(File.Exists(Path.Combine(pasta, "ajustes.corrompido.json")));
        // A chave velha não volta ao arquivo na próxima gravação.
        a.Salvar(pasta);
        Assert.DoesNotContain("pasta_legislacao", File.ReadAllText(Path.Combine(pasta, "ajustes.json")), StringComparison.Ordinal);
    }

    [Fact]
    public void recentes_no_maximo_10_sem_repetir()
    {
        var a = new Ajustes();
        for (var i = 1; i <= 12; i++) a.AdicionarRecente(@"C:\x\r" + i + ".rpmvni");
        Assert.Equal(10, a.Recentes.Count);
        Assert.Equal(@"C:\x\r12.rpmvni", a.Recentes[0]);
        Assert.Equal(@"C:\x\r3.rpmvni", a.Recentes[^1]); // r1 e r2 saíram

        // Repetir (ignorando maiúsculas) leva ao topo, sem duplicar, e guarda o caminho como foi aberto agora.
        a.AdicionarRecente(@"C:\X\R5.RPMVNI");
        Assert.Equal(10, a.Recentes.Count);
        Assert.Equal(@"C:\X\R5.RPMVNI", a.Recentes[0]);
        Assert.Single(a.Recentes, r => string.Equals(r, @"C:\x\r5.rpmvni", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(@"C:\x\r12.rpmvni", a.Recentes[1]);

        // Caminho vazio não entra; os recentes sobrevivem ao salvar e carregar.
        a.AdicionarRecente("  ");
        Assert.Equal(10, a.Recentes.Count);
        using var pasta = Ambiente.PastaDeTeste("recentes-salvar");
        a.Salvar(pasta);
        Assert.Equal(a.Recentes, Ajustes.Carregar(pasta).Recentes);
    }

    [Fact]
    public void carregar_recentes_remove_repetidos_antes_de_aplicar_o_limite()
    {
        using var pasta = Ambiente.PastaDeTeste("recentes-duplicados");
        File.WriteAllText(Path.Combine(pasta, Ajustes.NomeArquivo),
            """{"recentes_max":5,"recentes":["a","A","b","b","c","d","e","f"]}""");

        var ajustes = Ajustes.Carregar(pasta);
        Assert.Equal(new[] { "a", "b", "c", "d", "e" }, ajustes.Recentes);
        ajustes.Salvar(pasta);
        Assert.Equal(ajustes.Recentes, Ajustes.Carregar(pasta).Recentes);
    }

    [Theory]
    [InlineData(-1L, 0L)]
    [InlineData(long.MaxValue, 0L)]
    [InlineData(638700000000000000L, 638700000000000000L)]
    public void carregar_ignora_instante_invalido_da_limpeza_de_recentes(long gravado, long esperado)
    {
        using var pasta = Ambiente.PastaDeTeste("recentes-limpeza");
        File.WriteAllText(Path.Combine(pasta, Ajustes.NomeArquivo),
            new JsonObject { ["recentes_limpos_utc"] = gravado }.ToJsonString());

        Assert.Equal(esperado, Ajustes.Carregar(pasta).RecentesLimposEmUtc);
    }

    [Fact]
    public void recentes_somem_quando_o_arquivo_some()
    {
        using var pasta = Ambiente.PastaDeTeste("recentes-somem");
        string Criar(string nome) { var c = Path.Combine(pasta, nome); File.WriteAllText(c, "x"); return c; }
        var a1 = Criar("a.rpmvni");
        var b = Criar("b.rpmvni");
        var c = Criar("c.rpmvni");
        var a = new Ajustes();
        a.AdicionarRecente(a1);
        a.AdicionarRecente(b);
        a.AdicionarRecente(c);
        Assert.Equal(new[] { c, b, a1 }, a.RecentesExistentes());

        File.Delete(b);

        Assert.Equal(new[] { c, a1 }, a.RecentesExistentes());
        // Nada é desabilitado nem alterado: a lista guardada continua como está (um arquivo numa unidade offline pode voltar).
        Assert.Equal(3, a.Recentes.Count);
    }
}

/// <summary>A pasta do kit PMVNI nos Ajustes (Tarefa 16): mexe em <c>PMVNI_KIT_RAIZ</c>, então roda sem paralelismo.</summary>
[Collection("Ambiente")]
public class AjustesKitTestes
{
    [Fact]
    public void ajustes_guardam_a_pasta_do_kit()
    {
        var padrao = Path.Combine(Environment.GetEnvironmentVariable("OneDriveConsumer") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive"), "PMVNI", "SIDNEY JUNIOR",
            "KIT DE TREINAMENTO DE IA (PMVNI)");
        var antes = Environment.GetEnvironmentVariable("PMVNI_KIT_RAIZ");
        var dados = Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR");
        var temporaria = Directory.CreateTempSubdirectory("ajustes-kit-");
        try
        {
            Environment.SetEnvironmentVariable("PMVNI_DADOS_DIR", temporaria.FullName);
            Assert.Equal(padrao, Ajustes.PastaKitPadrao);
            var config = Path.Combine(temporaria.FullName, "instalacao.json");
            File.WriteAllText(config, """{"kit_root":"D:\\kit-sintetico"}""");
            Assert.Equal(@"D:\kit-sintetico", Ajustes.PastaKitPadrao);
            File.Delete(config);
            Environment.SetEnvironmentVariable("PMVNI_KIT_RAIZ", null);
            var a = new Ajustes();
            Assert.Null(a.PastaKit);
            Assert.Equal(padrao, a.PastaKitEfetiva);
            a.PastaKit = "  ";
            Assert.Equal(padrao, a.PastaKitEfetiva);
            a.PastaKit = @"C:\outro\kit";
            Assert.Equal(@"C:\outro\kit", a.PastaKitEfetiva);

            // PMVNI_KIT_RAIZ (testes, roteiro) vence a escolha dos Ajustes, que vence o padrão.
            Environment.SetEnvironmentVariable("PMVNI_KIT_RAIZ", @"C:\kit-dos-testes");
            Assert.Equal(@"C:\kit-dos-testes", a.PastaKitEfetiva);
            Environment.SetEnvironmentVariable("PMVNI_KIT_RAIZ", "");
            Assert.Equal(@"C:\outro\kit", a.PastaKitEfetiva);

            using var pasta = Ambiente.PastaDeTeste("ajustes-pasta-kit");
            a.Salvar(pasta);
            Assert.Equal(@"C:\outro\kit", Ajustes.Carregar(pasta).PastaKit);
            new Ajustes().Salvar(pasta);
            Assert.Null(Ajustes.Carregar(pasta).PastaKit);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PMVNI_KIT_RAIZ", antes);
            Environment.SetEnvironmentVariable("PMVNI_DADOS_DIR", dados);
            File.Delete(Path.Combine(temporaria.FullName, "instalacao.json"));
            temporaria.Delete();
        }
    }

    [Fact]
    public async Task leitura_repete_apos_bloqueio_temporario_sem_perder_o_perfil()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-leitura");
        new Ajustes { Tema = "escuro" }.Salvar(pasta);
        using var preso = new FileStream(Path.Combine(pasta, Ajustes.NomeArquivo), FileMode.Open, FileAccess.Read, FileShare.None);
        var soltar = Task.Run(() => { Thread.Sleep(100); preso.Dispose(); });
        var ajustes = Ajustes.Carregar(pasta);
        await soltar;
        Assert.Equal("escuro", ajustes.Tema);
    }

    [Fact]
    public async Task salvar_resiste_a_arquivo_preso_por_um_instante()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-preso");
        var arquivo = Path.Combine(pasta, Ajustes.NomeArquivo);
        const string anterior = """{"versao_gravada":"0.1","chave_futura":17}""";
        File.WriteAllText(arquivo, anterior);
        using var preso = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.None);
        var soltar = Task.Run(() => { Thread.Sleep(100); preso.Dispose(); });
        new Ajustes { Tema = "escuro" }.Salvar(pasta);
        await soltar;
        Assert.Empty(Directory.GetFiles(pasta, "*.tmp"));
        Assert.Equal("escuro", Ajustes.Carregar(pasta).Tema);
        Assert.Equal(17, JsonNode.Parse(File.ReadAllText(arquivo))!["chave_futura"]!.GetValue<int>());
        Assert.Equal(anterior, File.ReadAllText(Path.Combine(pasta, "ajustes.anterior.json")));
    }

    [Fact]
    public void falha_na_troca_mantem_o_original_e_limpa_so_o_temporario_desta_gravacao()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-troca");
        new Ajustes { Tema = "claro" }.Salvar(pasta);
        var arquivo = Path.Combine(pasta, Ajustes.NomeArquivo);
        var outro = arquivo + ".tmp";
        File.WriteAllText(outro, "outra gravação");
        using (var preso = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var erro = Record.Exception(() => new Ajustes { Tema = "escuro" }.Salvar(pasta));
            Assert.True(erro is IOException or UnauthorizedAccessException, erro?.Message);
        }

        Assert.Equal("claro", Ajustes.Carregar(pasta).Tema);
        Assert.Equal("outra gravação", File.ReadAllText(outro));
        Assert.Single(Directory.GetFiles(pasta, "*.tmp"));
    }

    [Fact]
    public void ajustes_dos_agentes()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-agentes");

        // Padrão: os dois agentes existem, na conta, sem programa escolhido e sem aviso aceito.
        var a = Ajustes.Carregar(pasta);
        Assert.Equal(3, a.Agentes.Count);
        foreach (var p in Enum.GetValues<Provedor>())
        {
            Assert.Equal(ModoAcesso.Conta, a.Agentes[p].Modo);
            Assert.Null(a.Agentes[p].Executavel);
            Assert.Null(a.Agentes[p].AvisoVersao);
            Assert.Null(a.Agentes[p].AvisoEm);
            Assert.False(a.Agentes[p].AvisoAceito);
        }

        // Salvar e carregar: modo, programa e aviso; o horário volta em UTC, em segundos.
        var aceite = new DateTimeOffset(2026, 11, 15, 13, 45, 7, TimeSpan.Zero);
        a.Agentes[Provedor.ChatGpt].Modo = ModoAcesso.Chave;
        a.Agentes[Provedor.ChatGpt].Executavel = @"C:\Programas\codex.exe";
        a.Agentes[Provedor.ChatGpt].AvisoVersao = Ajustes.VersaoAviso;
        a.Agentes[Provedor.ChatGpt].AvisoEm = aceite;
        a.Agentes[Provedor.Claude].Executavel = @"C:\Python\python.exe";
        a.Salvar(pasta);

        var texto = File.ReadAllText(Path.Combine(pasta, "ajustes.json"));
        var j = JsonNode.Parse(texto)!;
        Assert.Equal("chave", (string?)j["agentes"]!["chatgpt"]!["modo"]);
        Assert.Equal("conta", (string?)j["agentes"]!["claude"]!["modo"]);
        Assert.Equal("2026-11-15T13:45:07Z", (string?)j["agentes"]!["chatgpt"]!["aviso_em"]);
        var b = Ajustes.Carregar(pasta);
        Assert.Equal(ModoAcesso.Chave, b.Agentes[Provedor.ChatGpt].Modo);
        Assert.Equal(@"C:\Programas\codex.exe", b.Agentes[Provedor.ChatGpt].Executavel);
        Assert.Equal(Ajustes.VersaoAviso, b.Agentes[Provedor.ChatGpt].AvisoVersao);
        Assert.Equal(aceite, b.Agentes[Provedor.ChatGpt].AvisoEm);
        Assert.True(b.Agentes[Provedor.ChatGpt].AvisoAceito);
        Assert.Equal(ModoAcesso.Conta, b.Agentes[Provedor.Claude].Modo);
        Assert.Equal(@"C:\Python\python.exe", b.Agentes[Provedor.Claude].Executavel);
        Assert.False(b.Agentes[Provedor.Claude].AvisoAceito);

        // Só os agentes do editor vão para o arquivo (a rota Gemini saiu; o Antigravity guarda o aviso de primeiro uso) e nenhum leva perfil de chave.
        Assert.Equal(["antigravity", "chatgpt", "claude"], j["agentes"]!.AsObject().Select(k => k.Key).Order());
        Assert.False(j["agentes"]!["chatgpt"]!.AsObject().ContainsKey("perfil_api"));

        // Aviso de uma versão anterior pede o aceite de novo.
        b.Agentes[Provedor.ChatGpt].AvisoVersao = Ajustes.VersaoAviso - 1;
        Assert.False(b.Agentes[Provedor.ChatGpt].AvisoAceito);

        // Valor inválido volta ao padrão (modo desconhecido, executável vazio, aviso de outro tipo); o resto do arquivo vale.
        File.WriteAllText(Path.Combine(pasta, "ajustes.json"),
            "{ \"tema\": \"escuro\", \"agentes\": { \"chatgpt\": { \"modo\": \"x\", \"executavel\": \"  \", \"aviso_versao\": \"um\", \"aviso_em\": \"ontem\" }, \"claude\": 7 } }");
        var c = Ajustes.Carregar(pasta);
        Assert.Equal("escuro", c.Tema);
        foreach (var p in Enum.GetValues<Provedor>())
        {
            Assert.Equal(ModoAcesso.Conta, c.Agentes[p].Modo);
            Assert.Null(c.Agentes[p].Executavel);
            Assert.Null(c.Agentes[p].AvisoVersao);
            Assert.Null(c.Agentes[p].AvisoEm);
        }

        // O arquivo nunca leva a chave: nem um campo "chave" nem a chave falsa (UTF-8, UTF-16 ou base64), mesmo com a chave guardada no cofre.
        var chaveFalsa = "chave-falsa-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        CofreChaves.Guardar(pasta, Provedor.ChatGpt, chaveFalsa);
        var d = Ajustes.Carregar(pasta);
        d.Agentes[Provedor.ChatGpt].Modo = ModoAcesso.Chave;
        d.Salvar(pasta);
        var bytes = File.ReadAllBytes(Path.Combine(pasta, "ajustes.json"));
        var texto2 = Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain("\"chave\":", texto2);
        Assert.DoesNotContain(chaveFalsa, texto2);
        Assert.DoesNotContain(chaveFalsa, Encoding.Unicode.GetString(bytes));
        Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes(chaveFalsa)), texto2);
        Assert.Empty(Directory.GetFiles(pasta, "*.tmp"));
    }

    /// <summary>Os ajustes gravados no tempo do fluxo antigo de análise (<c>tests/corpus/fluxo-antigo/ajustes.json</c>): a lista <c>execucoes_claude</c>
    /// é ignorada sem exceção, nada mais se perde, e a próxima gravação já sai sem ela.</summary>
    [Fact]
    public void ajustes_do_fluxo_antigo_sao_lidos_sem_perder_os_outros()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-fluxo-antigo");
        File.Copy(Path.Combine(Ambiente.PastaTestes, "corpus", "fluxo-antigo", "ajustes.json"), Path.Combine(pasta, Ajustes.NomeArquivo));
        var a = Ajustes.Carregar(pasta);
        Assert.Equal("claude", a.PluginDaAnalise);
        Assert.Equal(new[] { @"C:\relatorios\um.rpmvni" }, a.Recentes);
        Assert.Equal(new[] { new ExecucaoClaudePendente(@"C:\p\0002 - 2099 - Y", @"C:\p\0002 - 2099 - Y\.pmvni-ai\editor\2099-01-02_100000-chatgpt") }, a.ExecucoesChatGpt);
        Assert.Equal(ModoAcesso.Conta, a.Agentes[Provedor.ChatGpt].Modo);
        Assert.Equal(3, a.Agentes[Provedor.ChatGpt].AvisoVersao);
        Assert.Equal(ModoAcesso.Chave, a.Agentes[Provedor.Claude].Modo);

        a.Salvar(pasta);
        var j = JsonNode.Parse(File.ReadAllText(Path.Combine(pasta, Ajustes.NomeArquivo)))!;
        Assert.Null(j["execucoes_claude"]);
        Assert.Single(j["execucoes_chatgpt"]!.AsArray());
        var b = Ajustes.Carregar(pasta);
        Assert.Equal(a.Recentes, b.Recentes);
        Assert.Equal(a.ExecucoesChatGpt, b.ExecucoesChatGpt);
        Assert.Equal("claude", b.PluginDaAnalise);
    }
}
