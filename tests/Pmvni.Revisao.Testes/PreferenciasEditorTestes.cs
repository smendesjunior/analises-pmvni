using System.Text.Json.Nodes;
using System.Xml.Linq;
using Pmvni.Agentes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class PreferenciasEditorTestes
{
    static JsonObject Arquivo(JsonObject opcoes) => new()
    {
        ["formato"] = "pmvni.editor.preferencias", ["versao"] = 1, ["preferencias"] = opcoes
    };

    static Task<bool> Confirmar(string _) => Task.FromResult(true);

    [Fact]
    public void exportacao_exclui_identidade_credenciais_caminhos_historico_e_textos_livres()
    {
        const string privado = "NAO-EXPORTAR";
        var a = new Ajustes
        {
            ProfissionalNome = privado, ProfissionalMatricula = privado, ProfissionalProfissao = privado,
            ProfissionalRegistro = privado, PedidoPadrao = privado, PastaProcessos = privado, PastaKit = privado,
            PastaQgis = privado, PastaQgisRede = privado, PastaAlfrescoRede = privado, PastaAlfrescoAlternativa = privado,
            Soffice = privado, PlanilhaAcompanhamento = privado, PlanilhaAba = privado, CorreioUltimaSubpasta = privado,
            AcompanhamentoClassificacao = privado, ModeloCad = "chatgpt:" + privado, ModeloPdf = "claude:" + privado,
            PreviaWhatsApp = false, RotaCodex = "codex-lb", IaRevisaoFonte = "openai_api"
        };
        a.AdicionarRecente(privado);
        a.DefinirAssinatura("arquivo", privado);
        a.AssinaturaLembrarSenha = true;
        a.Agentes[Provedor.ChatGpt].Executavel = privado;
        a.Agentes[Provedor.ChatGpt].AvisoVersao = Ajustes.VersaoAviso;
        a.IaModelos[FonteIa.Codex] = new(privado, "high");
        a.ExecucoesChatGpt.Add(new(privado, privado));
        a.AbaPorModulo[Modulo.Cad] = privado;
        a.AcompanhamentoColunasExibidas.Add(privado);
        a.VisorCores[privado] = "#aabbcc";
        a.LeisFavoritas.Add(privado);
        var arquivo = a.ExportarPreferencias();
        Assert.DoesNotContain(privado, arquivo.ToJsonString());
        var opcoes = arquivo["preferencias"]!.AsObject();
        foreach (var chave in new[] { "agentes", "profissional_nome", "assinatura_origem", "assinatura_lembrar_senha",
            "recentes", "previa_whatsapp", "rota_codex", "ia_revisao_fonte", "ia_modelos", "modelo_cad", "modelo_pdf" })
            Assert.False(opcoes.ContainsKey(chave));
    }

    [Fact]
    public async Task ida_e_volta_das_opcoes_muda_so_o_que_foi_exibido_e_confirmado()
    {
        using var pasta = Ambiente.PastaDeTeste("preferencias-editor");
        var origem = new Ajustes
        {
            Tema = "escuro", AbrirEm = "Cad", LembrarJanela = true, AnteciparSites = true, IniciarCorreio = false,
            IniciarWhatsApp = false, VisualWhatsApp = false, FaixaRotulos = "icones", TrilhoExpandido = true,
            AvisosLayout = "faixas", ZoomInicial = "largura", ListaSecoes = "confortavel", LembrarPaineis = true,
            MicaAlt = false, Animacoes = false, Transparencia = false, Vidro = 68, Desfoque = 17,
            MarcasRevisao = false, IntervaloAutosaveS = 60, RecuperacaoDias = 90, RecentesMax = 20,
            ProcessosOrdem = "data", ArquivosExibicao = "miniaturas", ArquivosAgrupar = "tipo", ArquivosOrdenar = "data",
            ArquivosDecrescente = true, DespachosAgrupar = "processo", DespachosOrdem = "antigos", DespachoAbrirPdf = true,
            MostrarCertificadoDespacho = false, MostrarCertificadoCarimbo = false, AcompanhamentoDetectar = false,
            AcompanhamentoResumo = false, LegislacaoEscopo = "todas", PluginDaAnalise = "claude",
            ModeloCad = "chatgpt:gpt-6.1-terra#high", ModeloPdf = "antigravity:gemini-4-neon-high",
            ConfirmarCancelar = false, ConfirmarFechar = false, AtualizarAutomaticamente = false
        };
        var caminho = Path.Combine(pasta, Ajustes.NomePreferencias);
        var exportado = origem.ExportarPreferencias();
        Ajustes.GravarPreferencias(caminho, exportado);
        var lido = Ajustes.LerPreferencias(caminho);
        Assert.Equal(1, lido["versao"]!.GetValue<int>());
        Assert.True(JsonNode.DeepEquals(lido, exportado));
        var perfil = Path.Combine(pasta, Ajustes.NomeArquivo);
        File.WriteAllText(perfil, """{"opcao_futura":42,"profissional_nome":"Pessoa local","previa_whatsapp":false}""");
        var atual = Ajustes.Carregar(pasta);
        atual.AdicionarRecente("local.rpmvni");
        atual.DefinirAssinatura("arquivo", "local.pfx");
        atual.AssinaturaLembrarSenha = true;
        atual.PastaProcessos = "pasta-local";
        atual.Agentes[Provedor.Claude].Executavel = "local.exe";
        atual.PedidoPadrao = "Pedido local";
        atual.ExecucoesChatGpt.Add(new("processo", "registro"));
        atual.Salvar(pasta);
        var antes = File.ReadAllBytes(perfil);
        var plano = atual.PrepararImportacao(lido);
        Assert.True(plano.AoReabrir);
        Assert.Equal(41, plano.Quantidade);
        Assert.Contains("Transparência do vidro", plano.Resumo);
        Assert.Contains("Desfoque", plano.Resumo);
        Assert.Contains("Acompanhar o Windows → Escuro", plano.Resumo);
        Assert.Contains("reabrir", plano.Resumo);
        Assert.DoesNotContain("local", plano.Resumo);
        Assert.True(await plano.AplicarAsync(pasta, resumo =>
        {
            Assert.Equal(plano.Resumo, resumo);
            Assert.Equal("sistema", atual.Tema);
            Assert.Equal(antes, File.ReadAllBytes(perfil));
            lido["preferencias"]!["tema"] = "claro"; // a confirmação não relê o arquivo
            return Task.FromResult(true);
        }));
        foreach (var a in new[] { atual, Ajustes.Carregar(pasta) })
        {
            Assert.True(JsonNode.DeepEquals(exportado, a.ExportarPreferencias()));
            Assert.Equal("Pessoa local", a.ProfissionalNome);
            Assert.Equal("local.pfx", a.AssinaturaArquivo);
            Assert.True(a.AssinaturaLembrarSenha);
            Assert.Equal("local.exe", a.Agentes[Provedor.Claude].Executavel);
            Assert.Equal("pasta-local", a.PastaProcessos);
            Assert.Equal("Pedido local", a.PedidoPadrao);
            Assert.Equal("local.rpmvni", Assert.Single(a.Recentes));
            Assert.Equal("registro", Assert.Single(a.ExecucoesChatGpt).Registro);
            Assert.False(a.PreviaWhatsApp);
        }
        Assert.Equal(42, JsonNode.Parse(File.ReadAllText(perfil))!["opcao_futura"]!.GetValue<int>());
    }

    [Fact]
    public async Task cancelar_ou_nao_ter_mudancas_nao_altera_o_perfil_nem_a_memoria()
    {
        using var pasta = Ambiente.PastaDeTeste("preferencias-cancelar");
        var atual = Ajustes.Carregar(pasta);
        atual.Tema = "claro";
        atual.Salvar(pasta);
        var perfil = Path.Combine(pasta, Ajustes.NomeArquivo);
        var antes = File.ReadAllBytes(perfil);
        var plano = atual.PrepararImportacao(Arquivo(new JsonObject { ["tema"] = "escuro" }));
        Assert.False(plano.AoReabrir);
        Assert.False(await plano.AplicarAsync(pasta, _ => Task.FromResult(false)));
        var igual = atual.PrepararImportacao(atual.ExportarPreferencias());
        Assert.Equal(0, igual.Quantidade);
        Assert.False(await igual.AplicarAsync(pasta, _ => throw new Exception("Não há nada para confirmar.")));
        Assert.Equal("claro", atual.Tema);
        Assert.Equal(antes, File.ReadAllBytes(perfil));
    }

    [Theory]
    [InlineData("""{"formato":"pmvni.editor.preferencias","versao":2,"preferencias":{"tema":"escuro"}}""")]
    [InlineData("""{"formato":"outro","versao":1,"preferencias":{"tema":"escuro"}}""")]
    [InlineData("""{"formato":"pmvni.editor.preferencias","versao":1,"preferencias":{},"extra":true}""")]
    [InlineData("""{"tema":"escuro","agentes":{}}""")]
    public void rejeita_outros_formatos_e_o_perfil_bruto(string json) =>
        Assert.Throws<InvalidDataException>(() => new Ajustes().PrepararImportacao(JsonNode.Parse(json)!.AsObject()));

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"tema":"escuro","agentes":{"claude":{"executavel":"local.exe"}}}""")]
    [InlineData("""{"tema":"escuro","soffice":"outro.exe"}""")]
    [InlineData("""{"tema":"escuro","pasta_kit":"outra"}""")]
    [InlineData("""{"tema":"escuro","pedido_padrao":"texto"}""")]
    [InlineData("""{"tema":"escuro","previa_whatsapp":true}""")]
    [InlineData("""{"tema":"escuro","campo_futuro":1}""")]
    [InlineData("""{"tema":"escuro","modelo_cad":"chatgpt:fora-do-catalogo"}""")]
    [InlineData("""{"tema":"escuro","intervalo_autosave_s":17}""")]
    [InlineData("""{"tema":"escuro","intervalo_autosave_s":30.0}""")]
    [InlineData("""{"tema":"escuro","iniciar_whatsapp":"true"}""")]
    [InlineData("""{"tema":"escuro","arquivos_agrupar":null}""")]
    [InlineData("""{"tema":"escuro","zoom_inicial":"400"}""")]
    public void um_unico_campo_invalido_impede_toda_a_importacao(string json)
    {
        var atual = new Ajustes();
        Assert.Throws<InvalidDataException>(() => atual.PrepararImportacao(Arquivo(JsonNode.Parse(json)!.AsObject())));
        Assert.Equal("sistema", atual.Tema);
    }

    [Fact]
    public void recusa_json_quebrado_repetido_ou_grande_e_protege_o_nome_do_perfil()
    {
        using var pasta = Ambiente.PastaDeTeste("preferencias-json");
        var caminho = Path.Combine(pasta, Ajustes.NomeArquivo);
        foreach (var texto in new[] { "{", "[]", """{"preferencias":{"tema":"escuro","tema":"claro"}}""", new string(' ', 65537) })
        {
            File.WriteAllText(caminho, texto);
            Assert.Throws<InvalidDataException>(() => Ajustes.LerPreferencias(caminho));
        }
        Assert.Throws<InvalidDataException>(() => Ajustes.GravarPreferencias(caminho, new Ajustes().ExportarPreferencias()));
        Assert.Equal(65537, File.ReadAllText(caminho).Length);
    }

    [Fact]
    public async Task falha_de_gravacao_ou_perfil_provisorio_nao_muda_os_ajustes()
    {
        using var pasta = Ambiente.PastaDeTeste("preferencias-falha");
        var atual = new Ajustes { Tema = "claro" };
        var arquivo = Arquivo(new JsonObject { ["tema"] = "escuro" });
        var somenteLeitura = new Ajustes { SomenteLeitura = true };
        Assert.Throws<InvalidDataException>(() => somenteLeitura.PrepararImportacao(arquivo));
        Assert.Throws<InvalidDataException>(() => somenteLeitura.ExportarPreferencias());
        var obstaculo = Path.Combine(pasta, "arquivo");
        File.WriteAllText(obstaculo, "intacto");
        await Assert.ThrowsAnyAsync<IOException>(() => atual.PrepararImportacao(arquivo).AplicarAsync(obstaculo, Confirmar));
        Assert.Equal("claro", atual.Tema);
        Assert.Equal("intacto", File.ReadAllText(obstaculo));
    }

    [Fact]
    public async Task limite_menor_nao_trunca_a_lista_e_campos_ausentes_nao_voltam_ao_padrao()
    {
        using var pasta = Ambiente.PastaDeTeste("preferencias-recentes");
        var atual = new Ajustes { RecentesMax = 20, ZoomInicial = "pagina" };
        for (int i = 0; i < 12; i++) atual.AdicionarRecente($"arquivo-{i}");
        atual.Salvar(pasta);
        var plano = atual.PrepararImportacao(Arquivo(new JsonObject { ["recentes_max"] = 5, ["tema"] = "escuro" }));
        Assert.Contains("preservar a lista", plano.Resumo);
        Assert.Equal(1, plano.Quantidade);
        Assert.True(await plano.AplicarAsync(pasta, Confirmar));
        var relido = Ajustes.Carregar(pasta);
        Assert.Equal("escuro", relido.Tema);
        Assert.Equal("pagina", relido.ZoomInicial);
        Assert.Equal(20, relido.RecentesMax);
        Assert.Equal(12, relido.Recentes.Count);
    }

    [Fact]
    public async Task combina_campos_independentes_e_recusa_conflitos_entre_janelas()
    {
        using var pasta = Ambiente.PastaDeTeste("preferencias-janelas");
        var atual = Ajustes.Carregar(pasta);
        var outra = Ajustes.Carregar(pasta);
        var plano = atual.PrepararImportacao(Arquivo(new JsonObject { ["tema"] = "escuro" }));
        outra.PastaKit = "de-outra-janela";
        outra.Salvar(pasta);
        Assert.True(await plano.AplicarAsync(pasta, Confirmar));
        Assert.Equal("de-outra-janela", Ajustes.Carregar(pasta).PastaKit);
        outra.Tema = "claro";
        outra.Salvar(pasta);
        var conflito = atual.PrepararImportacao(Arquivo(new JsonObject { ["tema"] = "sistema" }));
        await Assert.ThrowsAsync<InvalidDataException>(() => conflito.AplicarAsync(pasta, Confirmar));
        Assert.Equal("escuro", atual.Tema);
        Assert.Equal("claro", Ajustes.Carregar(pasta).Tema);
    }

    [Fact]
    public async Task novas_aberturas_em_duas_janelas_nao_podem_ser_descartadas_pela_importacao()
    {
        using var pasta = Ambiente.PastaDeTeste("preferencias-janelas-recentes");
        var atual = Ajustes.Carregar(pasta);
        for (var i = 0; i < 4; i++) atual.AdicionarRecente("documento-" + i);
        atual.Salvar(pasta);
        var outra = Ajustes.Carregar(pasta);
        atual.AdicionarRecente("primeira");
        var plano = atual.PrepararImportacao(Arquivo(new JsonObject { ["recentes_max"] = 5, ["tema"] = "escuro" }));
        outra.AdicionarRecente("segunda");
        outra.Salvar(pasta);
        await Assert.ThrowsAsync<InvalidDataException>(() => plano.AplicarAsync(pasta, Confirmar));
        Assert.Equal("sistema", atual.Tema);
        Assert.Equal(10, atual.RecentesMax);
        atual.Salvar(pasta);
        Assert.Equal(6, Ajustes.Carregar(pasta).Recentes.Count);
    }

    [Fact]
    public async Task uma_gravacao_de_navegacao_anterior_nao_desfaz_a_importacao()
    {
        using var pasta = Ambiente.PastaDeTeste("preferencias-navegacao");
        var atual = Ajustes.Carregar(pasta);
        atual.Modulo = Modulo.Cad;
        var navegacao = atual.SalvarNavegacaoAsync(pasta);
        var plano = atual.PrepararImportacao(Arquivo(new JsonObject { ["tema"] = "claro" }));
        Assert.True(await plano.AplicarAsync(pasta, Confirmar));
        await navegacao;
        var relido = Ajustes.Carregar(pasta);
        Assert.Equal("claro", relido.Tema);
        Assert.Equal(Modulo.Cad, relido.Modulo);
    }

    [Fact]
    public async Task nao_substitui_um_perfil_que_ficou_ilegivel_apos_a_previa()
    {
        using var pasta = Ambiente.PastaDeTeste("preferencias-perfil-ilegivel");
        var atual = Ajustes.Carregar(pasta);
        var plano = atual.PrepararImportacao(Arquivo(new JsonObject { ["tema"] = "escuro" }));
        var perfil = Path.Combine(pasta, Ajustes.NomeArquivo);
        File.WriteAllText(perfil, "{");
        await Assert.ThrowsAsync<InvalidDataException>(() => plano.AplicarAsync(pasta, Confirmar));
        Assert.Equal("{", File.ReadAllText(perfil));
        Assert.Equal("sistema", atual.Tema);
    }

    [Fact]
    public void sistema_oferece_os_dois_comandos_com_rotulos_e_glifos_do_motor()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XNamespace local = "using:Pmvni.App";
        var pagina = XDocument.Load(Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App", "Paginas", "PaginaAjustes.xaml"));
        var sistema = pagina.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "CategoriaSobre");
        foreach (var acao in new[] { "Exportar", "Importar" })
        {
            var botao = Assert.Single(sistema.Descendants(), e => (string?)e.Attribute(x + "Name") == "Botao" + acao + "Preferencias");
            Assert.Equal(acao + " preferências", (string?)botao.Attribute("AutomationProperties.Name"));
            Assert.Equal("{x:Bind local:Glifos." + acao + "}", (string?)botao.Attribute(local + "IconeDeAcao.Glifo"));
            Assert.Single(botao.Ancestors(local + "LinhaComAcoes"));
        }
    }
}
