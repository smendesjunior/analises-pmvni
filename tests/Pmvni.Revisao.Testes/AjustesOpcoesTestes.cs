using System.Text.Json.Nodes;
using Pmvni.Agentes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>As opções novas dos Ajustes (auditoria da interface, §3.3): padrão igual ao comportamento de antes, ida e volta pelo
/// ajustes.json, valor fora da lista volta ao padrão, arquivo antigo (sem as chaves novas) lido sem perda e "Restaurar os ajustes"
/// sem tocar em recentes, agentes nem análises em andamento.</summary>
public class AjustesOpcoesTestes
{
    [Theory]
    [InlineData("8.0.1.0", "largura", "100")]
    [InlineData("8.0.1.0", "pagina", "pagina")]
    [InlineData("8.0.2.0", "largura", "largura")]
    [InlineData("8.1.0.0", "pagina", "pagina")]
    public void zoom_inicial_migra_o_padrao_antigo_e_conserva_as_novas_escolhas(string versao, string zoom, string esperado)
    {
        using var pasta = Ambiente.PastaDeTeste("zoom-inicial");
        File.WriteAllText(Path.Combine(pasta, Ajustes.NomeArquivo),
            new JsonObject { ["versao_gravada"] = versao, ["zoom_inicial"] = zoom }.ToJsonString());
        var ajustes = Ajustes.Carregar(pasta);
        Assert.Equal(esperado, ajustes.ZoomInicial);
        ajustes.Salvar(pasta);
        Assert.Equal(esperado, Ajustes.Carregar(pasta).ZoomInicial);
        ajustes.ZoomInicial = "largura";
        ajustes.Salvar(pasta);
        Assert.Equal("largura", Ajustes.Carregar(pasta).ZoomInicial);
    }

    [Fact]
    public void perfil_antigo_conserva_os_avisos_e_deixa_sites_sob_demanda()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-memoria");
        var arquivo = Path.Combine(pasta, Ajustes.NomeArquivo);
        File.WriteAllText(arquivo, """{"abrir_em":"Gpi","previa_whatsapp":false}""");
        var ajustes = Ajustes.Carregar(pasta);
        ajustes.Salvar(pasta);
        var salvo = JsonNode.Parse(File.ReadAllText(arquivo))!;
        Assert.False(salvo["antecipar_sites"]?.GetValue<bool>());
        Assert.True(salvo["iniciar_correio"]?.GetValue<bool>());
        Assert.True(salvo["iniciar_whatsapp"]?.GetValue<bool>());
        Assert.False(ajustes.PreviaWhatsApp);
        Assert.Equal(Modulo.Gpi, ajustes.ModuloAoAbrir());
    }

    [Theory]
    [InlineData("Correio", false, true)]
    [InlineData("WhatsApp", true, false)]
    [InlineData("Alvaras", false, false)]
    public void opcoes_de_segundo_plano_sao_independentes_do_modulo_inicial(string inicio, bool correio, bool whatsApp)
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-segundo-plano");
        var arquivo = Path.Combine(pasta, Ajustes.NomeArquivo);
        File.WriteAllText(arquivo, new JsonObject
        {
            ["abrir_em"] = inicio, ["antecipar_sites"] = true,
            ["iniciar_correio"] = correio, ["iniciar_whatsapp"] = whatsApp
        }.ToJsonString());
        var ajustes = Ajustes.Carregar(pasta);
        Assert.Equal(inicio, ajustes.ModuloAoAbrir().ToString());
        Assert.True(ajustes.AnteciparSites);
        Assert.Equal(correio, ajustes.IniciarCorreio);
        Assert.Equal(whatsApp, ajustes.IniciarWhatsApp);
        ajustes.Salvar(pasta);
        var relido = Ajustes.Carregar(pasta);
        Assert.True(relido.AnteciparSites);
        Assert.Equal(correio, relido.IniciarCorreio);
        Assert.Equal(whatsApp, relido.IniciarWhatsApp);
        ajustes.Salvar(pasta, restaurar: true);
        var salvo = JsonNode.Parse(File.ReadAllText(arquivo))!;
        Assert.False(salvo["antecipar_sites"]?.GetValue<bool>());
        Assert.True(salvo["iniciar_correio"]?.GetValue<bool>());
        Assert.True(salvo["iniciar_whatsapp"]?.GetValue<bool>());
    }

    [Fact]
    public void cada_modulo_de_trabalho_pode_ser_escolhido_como_inicial()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-inicio");
        Assert.Equal("ultimo", Ajustes.OpcoesAbrirEm[0]);
        Assert.DoesNotContain(nameof(Modulo.Ajustes), Ajustes.OpcoesAbrirEm);
        foreach (var modulo in Faixas.Disponiveis.Where(m => m != Modulo.Ajustes))
        {
            var inicio = modulo.ToString();
            Assert.Contains(inicio, Ajustes.OpcoesAbrirEm);
            new Ajustes { AbrirEm = inicio }.Salvar(pasta);
            Assert.Equal(modulo, Ajustes.Carregar(pasta).ModuloAoAbrir());
        }
    }

    [Fact]
    public void restaurar_preserva_todos_os_recentes_mesmo_quando_excedem_dez()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-restaurar-recentes");
        var a = new Ajustes { RecentesMax = 20 };
        for (int i = 0; i < 15; i++) a.AdicionarRecente($"relatorio-{i}.rpmvni");
        var anteriores = a.Recentes.ToArray();
        a.Salvar(pasta, restaurar: true);
        var b = Ajustes.Carregar(pasta);
        Assert.Equal(anteriores, b.Recentes);
        Assert.Equal(20, b.RecentesMax);
    }

    [Fact]
    public void falha_de_leitura_nao_autoriza_substituir_o_perfil_por_padroes()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-protegidos");
        new Ajustes { Tema = "escuro" }.Salvar(pasta);
        var provisoria = new Ajustes { SomenteLeitura = true };
        Assert.Throws<IOException>(() => provisoria.Salvar(pasta));
        Assert.Throws<IOException>(() => provisoria.Salvar(pasta, restaurar: true));
        Assert.Equal("escuro", Ajustes.Carregar(pasta).Tema);
    }

    [Fact]
    public void restauracao_so_muda_as_preferencias_apos_gravar()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-restaurar");
        var a = new Ajustes { Tema = "escuro", PluginDaAnalise = "claude", ProfissionalNome = "Teste", PastaKit = @"C:\kit" };
        a.DefinirAssinatura("arquivo", @"C:\teste.pfx");
        a.Salvar(pasta);
        var arquivo = Path.Combine(pasta, Ajustes.NomeArquivo);
        using (File.Open(arquivo, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.True(Record.Exception(() => a.Salvar(pasta, restaurar: true)) is IOException or UnauthorizedAccessException);
        Assert.Equal("escuro", a.Tema);
        Assert.True(a.AssinaturaConfigurada);
        Assert.Equal("claude", Ajustes.Carregar(pasta).PluginDaAnalise);
        a.Salvar(pasta, restaurar: true);
        foreach (var b in new[] { a, Ajustes.Carregar(pasta) })
        {
            Assert.Equal("sistema", b.Tema);
            Assert.False(b.AssinaturaConfigurada);
            Assert.Null(b.PastaKit);
            Assert.Equal("chatgpt", b.PluginDaAnalise);
            Assert.Equal("Teste", b.ProfissionalNome);
        }
    }

    [Fact]
    public void padroes_iguais_ao_comportamento_de_antes()
    {
        var a = new Ajustes();
        Assert.Equal("ultimo", a.AbrirEm);
        Assert.False(a.LembrarJanela);
        Assert.Null(a.Janela);
        Assert.Equal(10, a.RecentesMax);
        Assert.Equal("automatico", a.FaixaRotulos);
        Assert.Equal("indicador", a.AvisosLayout);
        Assert.Equal("100", a.ZoomInicial);
        Assert.False(a.LembrarPaineis);
        Assert.True(a.PainelLateral);
        Assert.True(a.PainelPropriedades);
        Assert.Equal(30, a.RecuperacaoDias);
        Assert.Equal("numero", a.ProcessosOrdem);
        Assert.Equal("data", a.DespachosAgrupar);
        Assert.Equal("recentes", a.DespachosOrdem);
        Assert.Equal("lista", a.ArquivosExibicao);
        Assert.Equal("etapa", a.ArquivosAgrupar);
        Assert.Equal("nome", a.ArquivosOrdenar);
        Assert.False(a.ArquivosDecrescente);
        Assert.Null(a.Soffice);
        Assert.False(a.DespachoAbrirPdf);
        Assert.Equal("lei", a.LegislacaoEscopo);
        Assert.Equal("", a.PedidoPadrao);
        Assert.True(a.ConfirmarCancelar);
        Assert.True(a.ConfirmarFechar);
        // "Último usado" abre no módulo lembrado.
        a.Modulo = Modulo.Processos;
        Assert.Equal(Modulo.Processos, a.ModuloAoAbrir());
    }

    [Fact]
    public void opcoes_novas_vao_e_voltam_pelo_arquivo()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-opcoes");
        var a = new Ajustes
        {
            AbrirEm = "Legislacao", LembrarJanela = true, Janela = new JanelaGuardada(10, 20, 1200, 800, true), RecentesMax = 5,
            FaixaRotulos = "icones", AvisosLayout = "faixas", ZoomInicial = "100", LembrarPaineis = true, PainelLateral = false,
            PainelPropriedades = false, RecuperacaoDias = 90, ProcessosOrdem = "requerente", DespachosAgrupar = "processo",
            DespachosOrdem = "antigos", Soffice = @"C:\LibreOffice\program\soffice.exe", DespachoAbrirPdf = true, LegislacaoEscopo = "todas",
            PedidoPadrao = "Conferir recuos e taxa de ocupação.", ConfirmarCancelar = false, ConfirmarFechar = false,
            ArquivosExibicao = "miniaturas", ArquivosAgrupar = "data", ArquivosOrdenar = "tipo", ArquivosDecrescente = true,
        };
        a.Salvar(pasta);
        var j = JsonNode.Parse(File.ReadAllText(Path.Combine(pasta, "ajustes.json")))!.AsObject();
        foreach (var chave in new[] { "abrir_em", "lembrar_janela", "janela", "recentes_max", "faixa_rotulos", "avisos_layout", "zoom_inicial",
                     "lembrar_paineis", "paineis", "recuperacao_dias", "processos_ordem", "despachos_agrupar", "despachos_ordem",
                     "soffice", "despacho_abrir_pdf", "legislacao_escopo", "pedido_padrao", "confirmar_cancelar", "confirmar_fechar",
                     "arquivos_exibicao", "arquivos_agrupar", "arquivos_ordenar", "arquivos_decrescente" })
            Assert.True(j.ContainsKey(chave), chave);
        // Obsoletos (reorganização dos Ajustes, 2026-11-23): não são mais gravados.
        foreach (var chave in new[] { "processos_pastas", "ia_ajuste_modelo", "ia_ajuste_esforco" })
            Assert.False(j.ContainsKey(chave), chave);

        var b = Ajustes.Carregar(pasta);
        Assert.Equal("Legislacao", b.AbrirEm);
        Assert.Equal(Modulo.Legislacao, b.ModuloAoAbrir());
        Assert.True(b.LembrarJanela);
        Assert.Equal(new JanelaGuardada(10, 20, 1200, 800, true), b.Janela);
        Assert.Equal(5, b.RecentesMax);
        Assert.Equal("icones", b.FaixaRotulos);
        Assert.Equal("faixas", b.AvisosLayout);
        Assert.Equal("100", b.ZoomInicial);
        Assert.True(b.LembrarPaineis);
        Assert.False(b.PainelLateral);
        Assert.False(b.PainelPropriedades);
        Assert.Equal(90, b.RecuperacaoDias);
        Assert.Equal("requerente", b.ProcessosOrdem);
        Assert.Equal("processo", b.DespachosAgrupar);
        Assert.Equal("antigos", b.DespachosOrdem);
        Assert.Equal(@"C:\LibreOffice\program\soffice.exe", b.Soffice);
        Assert.True(b.DespachoAbrirPdf);
        Assert.Equal("todas", b.LegislacaoEscopo);
        Assert.Equal("Conferir recuos e taxa de ocupação.", b.PedidoPadrao);
        Assert.False(b.ConfirmarCancelar);
        Assert.False(b.ConfirmarFechar);
        Assert.Equal("miniaturas", b.ArquivosExibicao);
        Assert.Equal("data", b.ArquivosAgrupar);
        Assert.Equal("tipo", b.ArquivosOrdenar);
        Assert.True(b.ArquivosDecrescente);
        // "Restaurar os ajustes" volta a página do processo para a lista por etapa.
        b.RestaurarPadrao();
        Assert.Equal("lista", b.ArquivosExibicao);
        Assert.Equal("etapa", b.ArquivosAgrupar);
        Assert.Equal("nome", b.ArquivosOrdenar);
        Assert.False(b.ArquivosDecrescente);
    }

    [Fact]
    public void valores_fora_da_lista_voltam_ao_padrao()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-opcoes-invalidas");
        File.WriteAllText(Path.Combine(pasta, "ajustes.json"), """
            { "abrir_em": "Ajustes", "lembrar_janela": "sim", "janela": { "x": 0, "y": 0, "l": 50, "a": 9000000, "max": false },
              "recentes_max": 7, "faixa_rotulos": "grande", "avisos_layout": "popup", "zoom_inicial": "200", "lembrar_paineis": 1,
              "paineis": { "lateral": "não" }, "recuperacao_dias": 365, "processos_ordem": "tamanho", "processos_pastas": null,
              "despachos_agrupar": "mes", "despachos_ordem": "aleatorio", "soffice": "   ", "despacho_abrir_pdf": "x",
              "legislacao_escopo": "kit", "pedido_padrao": 42, "confirmar_cancelar": "talvez", "confirmar_fechar": [],
              "arquivos_exibicao": "detalhes", "arquivos_agrupar": "cor", "arquivos_ordenar": 3, "arquivos_decrescente": "sim" }
            """);
        var a = Ajustes.Carregar(pasta);
        var p = new Ajustes();
        Assert.Equal(p.AbrirEm, a.AbrirEm);
        Assert.Equal(p.LembrarJanela, a.LembrarJanela);
        Assert.Null(a.Janela);
        Assert.Equal(p.RecentesMax, a.RecentesMax);
        Assert.Equal(p.FaixaRotulos, a.FaixaRotulos);
        Assert.Equal(p.AvisosLayout, a.AvisosLayout);
        Assert.Equal(p.ZoomInicial, a.ZoomInicial);
        Assert.Equal(p.LembrarPaineis, a.LembrarPaineis);
        Assert.Equal(p.PainelLateral, a.PainelLateral);
        Assert.Equal(p.RecuperacaoDias, a.RecuperacaoDias);
        Assert.Equal(p.ProcessosOrdem, a.ProcessosOrdem);
        Assert.Equal(p.DespachosAgrupar, a.DespachosAgrupar);
        Assert.Equal(p.DespachosOrdem, a.DespachosOrdem);
        Assert.Null(a.Soffice);
        Assert.Equal(p.DespachoAbrirPdf, a.DespachoAbrirPdf);
        Assert.Equal(p.LegislacaoEscopo, a.LegislacaoEscopo);
        Assert.Equal("", a.PedidoPadrao);
        Assert.True(a.ConfirmarCancelar);
        Assert.True(a.ConfirmarFechar);
        Assert.Equal(p.ArquivosExibicao, a.ArquivosExibicao);
        Assert.Equal(p.ArquivosAgrupar, a.ArquivosAgrupar);
        Assert.Equal(p.ArquivosOrdenar, a.ArquivosOrdenar);
        Assert.False(a.ArquivosDecrescente);
    }

    [Fact]
    public void arquivo_antigo_sem_as_chaves_novas_e_lido_sem_perda()
    {
        // O ajustes.json da Etapa 2 antes desta rodada: as chaves de sempre, nenhuma das novas.
        using var pasta = Ambiente.PastaDeTeste("ajustes-antigo");
        var recentes = Enumerable.Range(1, 10).Select(i => $@"C:\r\{i}.rpmvni").ToArray();
        File.WriteAllText(Path.Combine(pasta, "ajustes.json"), new JsonObject
        {
            ["modulo"] = "Despachos", ["aba_por_modulo"] = new JsonObject { ["Relatorios"] = "Revisão" }, ["tema"] = "escuro",
            ["intervalo_autosave_s"] = 60, ["marcas_revisao"] = false,
            ["recentes"] = new JsonArray(recentes.Select(r => (JsonNode)r).ToArray()),
            ["pasta_processos"] = @"C:\proc", ["pasta_kit"] = @"C:\kit",
            ["agentes"] = new JsonObject { ["chatgpt"] = new JsonObject { ["modo"] = "chave", ["aviso_versao"] = 1 } },
            ["execucoes_claude"] = new JsonArray(new JsonObject { ["processo"] = @"C:\p", ["registro"] = @"C:\p\r" }),   // do fluxo antigo: ignorada
        }.ToJsonString());
        var a = Ajustes.Carregar(pasta);
        Assert.Equal(Modulo.Despachos, a.Modulo);
        Assert.Equal(Modulo.Despachos, a.ModuloAoAbrir());
        Assert.Equal("Revisão", a.AbaPorModulo[Modulo.Relatorios]);
        Assert.Equal("escuro", a.Tema);
        Assert.Equal(60, a.IntervaloAutosaveS);
        Assert.False(a.MarcasRevisao);
        Assert.Equal(recentes, a.Recentes);
        Assert.Equal(@"C:\proc", a.PastaProcessos);
        Assert.Equal(@"C:\kit", a.PastaKit);
        Assert.Equal(ModoAcesso.Chave, a.Agentes[Provedor.ChatGpt].Modo);
        // As novas no padrão; regravar mantém tudo o que veio (menos a lista do fluxo antigo de análise).
        Assert.Equal(new Ajustes().ZoomInicial, a.ZoomInicial);
        a.Salvar(pasta);
        var b = Ajustes.Carregar(pasta);
        Assert.Equal(recentes, b.Recentes);
        Assert.Equal("escuro", b.Tema);
        Assert.Equal(@"C:\kit", b.PastaKit);
        Assert.Equal(ModoAcesso.Chave, b.Agentes[Provedor.ChatGpt].Modo);
        Assert.Null(System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(pasta, "ajustes.json")))!["execucoes_claude"]);
    }

    [Fact]
    public void recentes_seguem_o_maximo_escolhido_e_a_lista_se_limpa()
    {
        var a = new Ajustes { RecentesMax = 20 };
        for (var i = 0; i < 25; i++) a.AdicionarRecente($@"C:\r\{i}.rpmvni");
        Assert.Equal(20, a.Recentes.Count);
        Assert.Equal(@"C:\r\24.rpmvni", a.Recentes[0]);
        a.RecentesMax = 5;
        Assert.Equal(5, a.Recentes.Count);
        Assert.Equal(@"C:\r\24.rpmvni", a.Recentes[0]);
        a.LimparRecentes();
        Assert.Empty(a.Recentes);
        Assert.Throws<ArgumentOutOfRangeException>(() => a.RecentesMax = 7);
        Assert.Equal(new[] { 5, 10, 20 }, Ajustes.OpcoesRecentes);
    }

    [Fact]
    public void restaurar_os_ajustes_nao_toca_em_recentes_agentes_nem_analises()
    {
        var a = new Ajustes
        {
            Tema = "escuro", IntervaloAutosaveS = 120, MarcasRevisao = false, PastaProcessos = @"C:\p", PastaKit = @"C:\k", AbrirEm = "Processos",
            ZoomInicial = "pagina", AvisosLayout = "faixas", RecuperacaoDias = 7, PedidoPadrao = "x", ConfirmarFechar = false, LembrarJanela = true,
            Janela = new JanelaGuardada(1, 2, 900, 700, false), Soffice = @"C:\so.exe", RecentesMax = 20,
        };
        a.Recentes.Add(@"C:\a.rpmvni");
        a.Agentes[Provedor.Claude].Modo = ModoAcesso.Chave;
        a.Agentes[Provedor.Claude].AvisoVersao = 1;
        a.ExecucoesChatGpt.Add(new ExecucaoClaudePendente(@"C:\p", @"C:\p\r"));
        a.Modulo = Modulo.Legislacao;

        a.RestaurarPadrao();

        var p = new Ajustes();
        Assert.Equal(p.Tema, a.Tema);
        Assert.Equal(p.IntervaloAutosaveS, a.IntervaloAutosaveS);
        Assert.Equal(p.MarcasRevisao, a.MarcasRevisao);
        Assert.Null(a.PastaProcessos);
        Assert.Null(a.PastaKit);
        Assert.Equal(p.AbrirEm, a.AbrirEm);
        Assert.Equal(p.ZoomInicial, a.ZoomInicial);
        Assert.Equal(p.AvisosLayout, a.AvisosLayout);
        Assert.Equal(p.RecuperacaoDias, a.RecuperacaoDias);
        Assert.Equal("", a.PedidoPadrao);
        Assert.True(a.ConfirmarFechar);
        Assert.False(a.LembrarJanela);
        Assert.Null(a.Janela);
        Assert.Null(a.Soffice);
        Assert.Equal(10, a.RecentesMax);
        // Preservados.
        Assert.Equal(new[] { @"C:\a.rpmvni" }, a.Recentes);
        Assert.Equal(ModoAcesso.Chave, a.Agentes[Provedor.Claude].Modo);
        Assert.Equal(1, a.Agentes[Provedor.Claude].AvisoVersao);
        Assert.Single(a.ExecucoesChatGpt);
        Assert.Equal(Modulo.Legislacao, a.Modulo);
    }

    [Fact]
    public void pedido_padrao_ate_2000_caracteres()
    {
        var a = new Ajustes { PedidoPadrao = new string('x', 2500) };
        Assert.Equal(2000, a.PedidoPadrao.Length);
        Assert.Equal(2000, Ajustes.MaxPedidoPadrao);
    }

    [Fact]
    public void janela_guardada_so_vale_com_tamanho_plausivel()
    {
        Assert.True(new JanelaGuardada(0, 0, 900, 600, false).Valida);
        Assert.False(new JanelaGuardada(0, 0, 100, 600, false).Valida);
        Assert.False(new JanelaGuardada(0, 0, 900, 50000, false).Valida);
    }
}
