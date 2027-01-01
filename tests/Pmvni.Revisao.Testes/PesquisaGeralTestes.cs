using System.Xml.Linq;
using Pmvni.App;
using Pmvni.Legislacao;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Pesquisa geral da barra de título (2026-11-17): catálogo (funções, ajustes, processos, arquivos, leis, planilha) e comparação
/// sem acento e sem caixa, por começo de palavra, com igual &gt; começa com &gt; contém e limites por grupo e no total.</summary>
public class PesquisaGeralTestes
{
    static readonly OpcaoAjusteTela[] OpcoesFicticias =
    [
        new(CategoriasAjustes.Geral, "", "Aparência", "", EhGrupo: true),
        new(CategoriasAjustes.Geral, "Aparência", "Tema", "Muda só a janela do editor."),
        new(CategoriasAjustes.Pastas, "Base QGIS", "Pasta dos arquivos QGIS", "A pasta com os arquivos da base."),
        new(CategoriasAjustes.Relatorios, "Gravação", "Salvamento automático", "O relatório é gravado sozinho."),
    ];

    static IReadOnlyList<ItemPesquisaGeral> Catalogo() => [.. PesquisaGeral.Funcoes(), .. PesquisaGeral.Ajustes(OpcoesFicticias)];

    static IReadOnlyList<ItemPesquisaGeral> Achados(string termo, IEnumerable<ItemPesquisaGeral> itens) =>
        PesquisaGeral.Pesquisar(termo, itens).SelectMany(g => g.Itens).ToList();

    [Fact]
    public void filtro_local_do_acervo_nao_abre_a_lista_geral_ao_sincronizar_o_termo()
    {
        Assert.True(PesquisaGeral.TemPesquisaPropria(Modulo.Processos));
        Assert.False(PesquisaGeral.PodeSugerir("15004", caixaComFoco: false));
        Assert.True(PesquisaGeral.PodeSugerir("15004", caixaComFoco: true));
        Assert.False(PesquisaGeral.PodeSugerir("   ", caixaComFoco: true));
    }

    [Fact]
    public void despachos_usa_a_pesquisa_geral_sem_reservar_enter_para_a_lista_oculta()
    {
        Assert.False(PesquisaGeral.TemPesquisaPropria(Modulo.Despachos));
        Assert.True(PesquisaGeral.TemPesquisaPropria(Modulo.Relatorios));
        Assert.True(PesquisaGeral.TemPesquisaPropria(Modulo.Legislacao));
        Assert.True(PesquisaGeral.TemPesquisaPropria(Modulo.Acompanhamento));
        var arquivos = PesquisaGeral.DeArquivos([(Path.Combine("DESPACHO 01", "Correção.docx"), null)]);
        Assert.Equal(TipoResultadoGeral.Despacho, Assert.Single(Achados("correcao", arquivos)).Tipo);
    }

    [Fact]
    public void pesquisa_por_gemini_encontra_o_comando_do_modulo()
    {
        var funcoes = PesquisaGeral.Funcoes();
        var pagina = Assert.Single(Achados("gemini", funcoes), i => i.Tipo == TipoResultadoGeral.Modulo && i.Modulo == Modulo.Gemini);
        Assert.Equal("Gemini", pagina.Titulo);
        var comando = Assert.IsType<string>(pagina.Dado);
        Assert.Equal("modulo.gemini", comando);
        Assert.Equal(Modulo.Gemini, Modulos.DoComando(comando));
    }

    [Fact]
    public void gemini_preserva_os_destinos_dos_comandos_compartilhados_na_busca()
    {
        var funcoes = PesquisaGeral.Funcoes();
        Assert.Equal(Modulo.Relatorios, Assert.Single(funcoes, i => i.Dado as string == ComandosApp.ArquivoImprimir).Modulo);
        Assert.Equal(Modulo.Essencial, Assert.Single(funcoes, i => i.Dado as string == ComandosApp.SiteVoltar).Modulo);
    }

    [Fact]
    public void pesquisa_inclui_as_abas_reais_do_email_e_preserva_a_prioridade_de_imprimir()
    {
        var itens = PesquisaGeral.Funcoes();
        foreach (var comando in Faixas.Comandos(GlifosDoCorreio.Faixa("")).Where(c => c.Id.StartsWith("correio.", StringComparison.Ordinal)))
            Assert.Equal(Modulo.Correio, Assert.Single(itens, i => i.Dado as string == comando.Id).Modulo);
        Assert.Equal("correio.etiquetas", Achados("etiquetas", itens)[0].Dado);
        Assert.Equal("correio.pesquisaAvancada", Achados("busca avancada", itens)[0].Dado);
        Assert.Equal(ComandosApp.ArquivoImprimir, Achados("imprimir", itens)[0].Dado);
        Assert.Contains("Ctrl+K", Assert.Single(itens, i => i.Dado as string == ComandosApp.CorreioPesquisar).Onde);
    }

    [Fact]
    public void pesquisa_apenas_localiza_acoes_sobre_mensagens_e_pastas()
    {
        var itens = PesquisaGeral.Funcoes();
        foreach (var id in new[] { ComandosApp.CorreioExcluir, ComandosApp.CorreioArquivar,
            "correio.mover", "correio.lida", "correio.spam", "correio.etiquetas", "correio.novapasta" })
        {
            Assert.True(PesquisaGeral.ApenasLocalizarNoCorreio(id));
            Assert.StartsWith("Localizar na faixa · ", Assert.Single(itens, i => i.Dado as string == id).Onde);
        }
        Assert.True(PesquisaGeral.ApenasLocalizarNoCorreio("correio.comandoFuturo"));
        foreach (var id in new[] { ComandosApp.CorreioPesquisar, ComandosApp.CorreioNovo, ComandosApp.CorreioAtualizar,
            ComandosApp.CorreioAjustes, "correio.pesquisaAvancada", ComandosApp.ArquivoImprimir })
            Assert.False(PesquisaGeral.ApenasLocalizarNoCorreio(id));
    }

    [Theory]
    [InlineData("Ctrl+S", ComandosApp.ArquivoSalvar)]
    [InlineData("ctrl + p", ComandosApp.ArquivoImprimir)]
    [InlineData("Ctrl+K", ComandosApp.CorreioPesquisar)]
    [InlineData("Ctrl+F", ComandosApp.CorreioPesquisar)]
    [InlineData("Ctrl+5", ComandosApp.ModuloAjustes)]
    [InlineData("Ctrl++", ComandosApp.ExibirMais)]
    [InlineData("Ctrl+-", ComandosApp.ExibirMenos)]
    [InlineData("Ctrl+−", ComandosApp.ExibirMenos)]
    public void prioriza_o_atalho_inteiro_antes_de_palavras_que_contem_a_letra(string termo, string id)
    {
        var itens = Achados(termo, PesquisaGeral.Funcoes());
        Assert.Contains(itens, i => i.Dado as string == id && PesquisaGeral.Pontuar(i, termo) == 1000);
        Assert.Equal(1000, PesquisaGeral.Pontuar(itens[0], termo));
        if (termo == "Ctrl+S") Assert.Equal(ComandosApp.ArquivoSalvar, itens[0].Dado);
    }

    [Fact]
    public void limite_do_grupo_nao_esconde_atalhos_compartilhados_de_abrir()
    {
        var itens = Achados("Ctrl+O", PesquisaGeral.Funcoes());
        foreach (var id in new[] { ComandosApp.ArquivoAbrir, ComandosApp.DespachosAbrir, ComandosApp.PdfAbrir,
            ComandosApp.CadAbrir, ComandosApp.ProcessosAbrirArquivo, ComandosApp.ProcessosAbrirRelatorio })
            Assert.Contains(itens, i => i.Dado as string == id && PesquisaGeral.Pontuar(i, "Ctrl+O") == 1000);
    }

    [Fact]
    public void normaliza_sem_acento_e_sem_caixa_e_separa_palavras()
    {
        Assert.Equal("relatorios e revisao", PesquisaGeral.Normalizar("Relatórios e Revisão"));
        Assert.Equal(["processo", "15004", "2026"], PesquisaGeral.Palavras(PesquisaGeral.Normalizar("Processo 15004/2026")));
        Assert.Empty(PesquisaGeral.Palavras(""));
    }

    [Fact]
    public void pesquisa_repara_pares_incompletos_sem_perder_o_restante_do_texto()
    {
        Assert.Equal("a�🤝�i", PesquisaGeral.Normalizar("Á\ud800🤝\udc00Í"));
        var arquivo = new ItemPesquisaGeral(TipoResultadoGeral.Documento, "Relatório \udc00 📝", "", "", "doc");
        Assert.Equal(arquivo, Assert.Single(Achados("relatorio\ud800", [arquivo])));
    }

    [Fact]
    public void termo_curto_nao_acha_nada()
    {
        Assert.Empty(PesquisaGeral.Pesquisar("", Catalogo()));
        Assert.NotEmpty(PesquisaGeral.Pesquisar("t", Catalogo()));
        Assert.Empty(PesquisaGeral.Pesquisar("  ", Catalogo()));
    }

    [Fact]
    public void ordem_igual_comeca_palavras_contem()
    {
        ItemPesquisaGeral I(string titulo, string onde = "", params string[] palavras) =>
            new(TipoResultadoGeral.Funcao, titulo, onde, "", "k:" + titulo, palavras);
        Assert.Equal(1000, PesquisaGeral.Pontuar(I("Tema"), "tema"));
        Assert.Equal(900, PesquisaGeral.Pontuar(I("Temas do app"), "tema"));
        Assert.Equal(800, PesquisaGeral.Pontuar(I("Salvamento automático"), "salv auto"));
        Assert.Equal(750, PesquisaGeral.Pontuar(I("Pasta do kit"), "kit"));
        Assert.Equal(500, PesquisaGeral.Pontuar(I("Rótulos", "Ajustes › Aparência"), "aparencia"));
        Assert.Equal(400, PesquisaGeral.Pontuar(I("Subtema"), "tema"));
        Assert.Equal(200, PesquisaGeral.Pontuar(I("Abc", "", "xyztemaxyz"), "tema"));
        Assert.Equal(0, PesquisaGeral.Pontuar(I("Zoom"), "tema"));
        // Sem acento e sem caixa nos dois lados.
        Assert.Equal(1000, PesquisaGeral.Pontuar(I("Legislação"), "LEGISLACAO"));
    }

    [Fact]
    public void ajuste_tema_vem_primeiro_e_leva_a_aparencia()
    {
        var grupos = PesquisaGeral.Pesquisar("tema", Catalogo());
        Assert.Equal("Configurações", grupos[0].Nome);
        var primeiro = grupos[0].Itens[0];
        Assert.Equal("Tema", primeiro.Titulo);
        Assert.Equal("Ajustes › Geral › Aparência", primeiro.Onde);
        var opcao = Assert.IsType<OpcaoAjusteTela>(primeiro.Dado);
        Assert.Equal(CategoriasAjustes.Geral, opcao.Categoria);
        // Os itens do menu Exibir › Tema também aparecem, como funções.
        Assert.Contains(grupos.Single(g => g.Nome == "Funções").Itens, i => i.Titulo.StartsWith("Tema › ", StringComparison.Ordinal));
    }

    [Fact]
    public void categorias_dos_ajustes_entram_mesmo_sem_a_tela()
    {
        var itens = PesquisaGeral.Ajustes([]);
        Assert.Equal(CategoriasAjustes.Menu.Count, itens.Count);
        var fontes = Achados("fontes de dados", itens).First();
        Assert.Equal("Pastas e fontes de dados", fontes.Titulo);
        Assert.Equal("Ajustes", fontes.Onde);
        // A frase de ajuda também casa ("planilha" está na ajuda de Pastas e fontes de dados).
        Assert.Contains(Achados("planilha", itens), i => i.Titulo == "Pastas e fontes de dados");
        // Modelos tem entrada própria no menu.
        Assert.Equal("Ajustes", itens.Single(i => i.Titulo == "Modelos da análise").Onde);
    }

    [Fact]
    public void grupos_e_campos_da_pagina_real_preservam_destinos_distintos_na_busca()
    {
        var pagina = XDocument.Load(Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App", "Paginas", "PaginaAjustes.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XNamespace local = "using:Pmvni.App";
        var categorias = pagina.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "Paginas");
        var lista = new List<OpcaoAjusteTela>();
        foreach (var painel in categorias.Elements())
        {
            var opcoes = new OpcoesCategoriaAjustes(CategoriasAjustes.De((string?)painel.Attribute("Tag")), lista);
            foreach (var e in painel.Descendants())
            {
                if (e.Ancestors().Any(p => p.Name.LocalName == "Expander")) continue;
                var estilo = (string?)e.Attribute("Style");
                if (e.Attribute("Text") is { } texto)
                {
                    if (estilo == $"{{StaticResource {OpcoesCategoriaAjustes.EstiloGrupo}}}") opcoes.Grupo(texto.Value, e);
                    if (estilo == $"{{StaticResource {OpcoesCategoriaAjustes.EstiloTitulo}}}") opcoes.Linha(texto.Value, e);
                }
                var rotulo = e.Name.LocalName switch
                {
                    "CheckBox" => e.Attribute("Content"),
                    "Button" when !e.AncestorsAndSelf().TakeWhile(p => p != painel).Any(p => (string?)p.Attribute("Visibility") == "Collapsed")
                        => e.Attribute(local + "Dicas.Titulo") ?? e.Attribute("Content") ?? e.Attribute("AutomationProperties.Name"),
                    _ => e.Attribute("Header"),
                };
                if (rotulo is not null) opcoes.Campo(rotulo.Value, (string?)e.Attribute("AutomationProperties.Name"), e);
            }
        }
        var itens = PesquisaGeral.Ajustes(lista);
        Assert.Equal("Ajustes › Geral › Aparência", Achados("tema", itens).First().Onde);
        Assert.Equal("Ajustes › Legislação", Achados("leis anexadas", itens).First().Onde);
        Assert.Equal("Ajustes › Legislação › Pesquisa no leitor", Achados("pesquisar em", itens).First().Onde);
        Assert.Single(Achados("arquivos recentes", itens), i => i.Titulo == "Arquivos recentes");
        foreach (var termo in new[] { "pasta prioritaria", "pasta alternativa" })
        {
            var pastas = Achados(termo, itens);
            Assert.Contains(pastas, i => i.Onde.EndsWith("Base QGIS", StringComparison.Ordinal));
            Assert.Contains(pastas, i => i.Onde.Contains("Alfresco", StringComparison.Ordinal));
        }

        XElement Alvo(string termo) => Assert.IsType<XElement>(Assert.IsType<OpcaoAjusteTela>(Achados(termo, itens).First().Dado).Alvo);
        Assert.Equal("NivelPaginaCad", (string?)Alvo("esforco cad").Attribute(x + "Name"));
        Assert.Equal("NivelPaginaPdf", (string?)Alvo("esforco pdf").Attribute(x + "Name"));
        Assert.Equal("SalvarPreDefinicao", (string?)Alvo("salvar atual").Attribute(x + "Name"));
        Assert.Equal("BotaoAtualizarTodosComponentes", (string?)Alvo("atualizar tudo").Attribute(x + "Name"));
        Assert.Equal("BotaoVerificarQgis", (string?)Alvo("verificar qgis").Attribute(x + "Name"));
        Assert.Equal("BotaoVerificarQgis", (string?)Alvo("verificar acesso qgis").Attribute(x + "Name"));
        Assert.Equal("BotaoCriarCertificado", (string?)Alvo("criar certificado").Attribute(x + "Name"));
        Assert.DoesNotContain(itens, i => i.Dado is OpcaoAjusteTela { Alvo: XElement e }
            && (string?)e.Attribute(x + "Name") is "BotaoCancelarLegislacao" or "BotaoReiniciarAtualizacao");
        Assert.Equal("CaixaProfissionalMatricula", (string?)Alvo("matricula").Attribute(x + "Name"));
        Assert.Equal("ExibirNoCarimbo", (string?)Alvo("assinatura carimbo").Attribute(x + "Name"));
        Assert.Equal("Expander", Alvo("perfil do libreoffice").Name.LocalName);
    }

    [Fact]
    public void acoes_rapidas_e_modulos_tem_destino_titulo_e_icone_no_catalogo()
    {
        var catalogo = PesquisaGeral.Funcoes();
        foreach (var id in new[] { ComandosApp.ArquivoAbrir, ComandosApp.CorreioNovo,
            ComandosApp.DespachosNovoGenerico, ComandosApp.ProcessosNovo, ComandosApp.PdfAbrir })
        {
            var acao = Assert.Single(catalogo, i => i.Tipo == TipoResultadoGeral.Funcao && i.Dado as string == id);
            Assert.NotNull(acao.Modulo);
            Assert.False(string.IsNullOrWhiteSpace(acao.Titulo), id);
            Assert.False(string.IsNullOrWhiteSpace(acao.Glifo), id);
        }
        foreach (var modulo in Faixas.Disponiveis)
        {
            var item = Assert.Single(catalogo, i => i.Tipo == TipoResultadoGeral.Modulo && i.Modulo == modulo);
            Assert.Equal(Modulos.Comando(modulo), item.Dado);
            Assert.Equal(Modulos.Rotulo(modulo), item.Titulo);
            Assert.Equal(Modulos.Glifo(modulo), item.Glifo);
        }
    }

    [Fact]
    public void funcoes_trazem_os_comandos_das_faixas_e_os_modulos()
    {
        var funcoes = PesquisaGeral.Funcoes();
        // Um item por id: comandos repetidos em vários módulos (Abrir, Atalhos de teclado) entram uma vez.
        Assert.Equal(funcoes.Count, funcoes.Select(f => f.Chave).Distinct().Count());
        foreach (var m in Faixas.Disponiveis) Assert.Contains(funcoes, f => f.Tipo == TipoResultadoGeral.Modulo && f.Modulo == m);
        // Todo comando sem itens de menu de toda faixa tem item (os menus entram pelos itens; os dinâmicos, como Recentes, ficam de fora).
        var ids = funcoes.Where(f => f.Tipo == TipoResultadoGeral.Funcao).Select(f => (string)f.Dado!).ToHashSet();
        foreach (var m in Faixas.Disponiveis)
            foreach (var c in Faixas.Comandos(Faixas.Para(m)).Where(c => c.Tipo != TipoComando.Menu))
                Assert.Contains(c.Id, ids);
        Assert.DoesNotContain(ComandosApp.ArquivoRecentes, ids);
        foreach (var id in new[] { ComandosApp.SiteVoltar, ComandosApp.WhatsAppExtensoes })
        {
            var item = funcoes.Single(f => f.Dado as string == id);
            Assert.DoesNotContain(" › ", item.Onde, StringComparison.Ordinal);
        }
        foreach (var id in new[] { ComandosApp.ArquivoAbrir, ComandosApp.ArquivoImportar })
            Assert.Equal(Modulo.Relatorios, funcoes.Single(f => f.Dado as string == id).Modulo);
        // "Correção" do menu Novo despacho: o título mostra o caminho do menu.
        var correcao = funcoes.Single(f => (f.Dado as string) == ComandosApp.DespachosNovoCorrecao);
        Assert.Equal("Novo despacho › Correção", correcao.Titulo);
        Assert.StartsWith("Comando · ", correcao.Onde, StringComparison.Ordinal);
        // O atalho aparece no "onde".
        Assert.Contains("Ctrl+S", funcoes.Single(f => (f.Dado as string) == ComandosApp.ArquivoSalvar).Onde, StringComparison.Ordinal);
    }

    /// <summary>2026-12-06: Emitir projeto aprovado saiu da aba Arquivo de Relatórios para um cartão de Começar. A busca de funções continua
    /// achando o comando (e o Comparar projetos, que só existe no cartão), no módulo Relatórios.</summary>
    [Fact]
    public void cartoes_da_tela_inicial_entram_na_busca_e_emitir_aprovado_saiu_da_faixa()
    {
        foreach (var m in Faixas.Disponiveis)
            Assert.DoesNotContain(Faixas.Comandos(Faixas.Para(m)), c => c.Id is ComandosApp.EmitirProcessoAprovado or ComandosApp.ProjetosAprovados);
        var itens = PesquisaGeral.Funcoes();
        foreach (var id in new[] { ComandosApp.EmitirProcessoAprovado, ComandosApp.ProjetosAprovados, ComandosApp.RelatoriosComparar })
        {
            var item = itens.Single(f => (f.Dado as string) == id);
            Assert.Equal(TipoResultadoGeral.Funcao, item.Tipo);
            Assert.Equal(Modulo.Relatorios, item.Modulo);
            Assert.Equal("Comando · Relatórios › Começar", item.Onde);
        }
        Assert.Contains(Achados("emitir aprovado", itens), i => (i.Dado as string) == ComandosApp.EmitirProcessoAprovado);
        Assert.Contains(Achados("processo aprovado", itens), i => (i.Dado as string) == ComandosApp.EmitirProcessoAprovado);
        var arquivo = itens.Single(i => (i.Dado as string) == ComandosApp.ProjetosAprovados);
        Assert.Equal("Processos aprovados", arquivo.Titulo);
        foreach (var termo in new[] { "processos aprovados", "processos no e-mail", "processos no email", "projetos aprovados", "despachos", "despachos no e-mail", "pasta imap" })
            Assert.Contains(arquivo, Achados(termo, itens));
        Assert.Contains(Achados("comparar projetos", itens), i => (i.Dado as string) == ComandosApp.RelatoriosComparar);
    }

    [Fact]
    public void modulo_acha_pelo_nome_e_por_sinonimo()
    {
        var itens = PesquisaGeral.Funcoes();
        var resultados = Achados("legislacao", Catalogo());
        var leg = resultados[0];
        Assert.Equal(TipoResultadoGeral.Modulo, leg.Tipo);
        Assert.Equal(Modulo.Legislacao, leg.Modulo);
        Assert.Contains(resultados, i => i.Dado is OpcaoAjusteTela { Categoria: CategoriasAjustes.Legislacao });
        Assert.Contains(Achados("configurações", itens), i => i.Tipo == TipoResultadoGeral.Modulo && i.Modulo == Modulo.Ajustes);
    }

    [Fact]
    public void processos_por_numero_ano_e_requerente_sem_acento()
    {
        var p1 = new Processo(@"C:\P\2026\15004 - 2026 - FULANO DE TAL", "15004 - 2026 - FULANO DE TAL", 15004, 2026, "FULANO DE TAL");
        var p2 = new Processo(@"C:\P\2026\0007 - 2026 - JOSÉ CICLANO", "0007 - 2026 - JOSÉ CICLANO", 7, 2026, "JOSÉ CICLANO");
        var itens = PesquisaGeral.DeProcessos([p1, p2]);
        Assert.Equal("Processo 15004/2026", itens[0].Onde);
        Assert.Same(p1, Achados("15004", itens).Single().Dado);
        Assert.Same(p1, Achados("15004/2026", itens).Single().Dado);
        Assert.Same(p2, Achados("jose", itens).Single().Dado);
        Assert.Same(p2, Achados("0007", itens).Single().Dado); // o número com zeros, como no nome da pasta
        Assert.Equal(2, Achados("2026", itens).Count);
    }

    [Fact]
    public void protocolo_codificado_distingue_homonimos_e_arquivos_sem_exibir_o_codigo_interno()
    {
        using var raiz = Ambiente.PastaDeTeste("pesquisa-identificador");
        var a = CriacaoProcesso.Criar(raiz, "AB/42-X", 2026, "Pessoa Teste").Processo;
        var b = CriacaoProcesso.Criar(raiz, "CD/32-Z", 2026, "Pessoa Teste").Processo;
        var processos = Processos.Listar(raiz, default).Itens;
        var itens = PesquisaGeral.DeProcessos(processos);
        Assert.Equal(2, Achados("pessoa teste", itens).Select(i => i.NomeAcessivel).Distinct().Count());
        foreach (var p in new[] { a, b })
        {
            var item = Assert.Single(Achados(p.Protocolo!, itens));
            Assert.Equal(p.Pasta, Assert.IsType<Processo>(item.Dado).Pasta);
            Assert.Equal("Processo " + p.Protocolo, item.Onde);
            Assert.Same(item, Assert.Single(Achados(p.Identificador![..5].ToLowerInvariant(), itens)));
            var caminho = Path.Combine(p.Pasta, "Documento.pdf");
            var arquivo = Assert.Single(Achados(p.Protocolo!, PesquisaGeral.DeArquivos([(caminho, p)])));
            Assert.Equal(caminho, arquivo.Dado);
            Assert.Contains(p.Protocolo!, arquivo.Onde);
        }
        File.Delete(Path.Combine(a.Pasta, CriacaoProcesso.ArquivoIdentificador));
        var semMarcador = Processos.DaPasta(a.Pasta);
        Assert.Null(PesquisaGeral.NumeroDoProcesso(semMarcador));
        var semId = PesquisaGeral.DeProcessos([semMarcador]).Concat(
            PesquisaGeral.DeArquivos([(Path.Combine(a.Pasta, "Documento.pdf"), semMarcador)])).ToList();
        Assert.Empty(Achados(a.Protocolo!, semId));
        Assert.Empty(Achados("PMVNI-ID", semId));
        Assert.All(semId, i => Assert.DoesNotContain("PMVNI-ID", i.NomeAcessivel));
    }

    [Fact]
    public void marcador_reservado_na_raiz_nao_consume_limite_nem_vira_documento()
    {
        using var raiz = Ambiente.PastaDeTeste("pesquisa-marcador");
        var p = CriacaoProcesso.Criar(raiz, "PRO/99", 2026, "Teste").Processo;
        var marcador = Path.Combine(p.Pasta, CriacaoProcesso.ArquivoIdentificador.ToLowerInvariant());
        var doc = Path.Combine(p.Pasta, "PMVNI-IDENTIFICADOR.txt");
        var outro = Path.Combine(p.Pasta, "DOCUMENTOS", CriacaoProcesso.ArquivoIdentificador);
        File.WriteAllText(doc, "artificial");
        File.WriteAllText(outro, "artificial");
        var avisos = new List<string>();
        var arquivos = PesquisaGeral.ArquivosDosProcessos([p], limite: 2, avisar: avisos.Add);
        Assert.Empty(avisos);
        Assert.Equal(2, arquivos.Count);
        Assert.Contains(arquivos, a => a.Caminho == doc);
        Assert.Contains(arquivos, a => a.Caminho == outro);
        var json = Path.Combine(p.Pasta, "dados.json");
        Assert.Equal(json, Assert.Single(PesquisaGeral.DeArquivos([(marcador, p), (json, p)])).Dado);
    }

    [Fact]
    public void arquivos_relatorio_e_despacho()
    {
        var p = new Processo(@"C:\P\2026\15004 - 2026 - FULANO", "15004 - 2026 - FULANO", 15004, 2026, "FULANO");
        var etapa = Path.Combine(p.Pasta, "DESPACHO 01 - 2026-01-15");
        var itens = PesquisaGeral.DeArquivos(
        [
            (Path.Combine(etapa, "Relatorio_15004_2026.rpmvni"), p),
            (Path.Combine(etapa, "DESPACHO_CORRECAO_15004_2026.docx"), p),
        ]);
        Assert.Equal(TipoResultadoGeral.Relatorio, itens[0].Tipo);
        Assert.Equal("Relatório · Processo 15004/2026", itens[0].Onde);
        Assert.Equal(TipoResultadoGeral.Despacho, itens[1].Tipo);
        Assert.Equal("Despacho · Processo 15004/2026 · DESPACHO 01 - 2026-01-15", itens[1].Onde);
        var correcao = Achados("despacho correcao", itens);
        Assert.Equal(itens[1].Chave, correcao[0].Chave);
        // Os dois ficam no grupo Arquivos.
        Assert.Equal(["Arquivos"], PesquisaGeral.Pesquisar("15004", itens).Select(g => g.Nome));
    }

    [Fact]
    public void varredura_respeita_limite_na_raiz_e_ignora_temporarios_em_despachos()
    {
        using var pasta = Ambiente.PastaDeTeste("pesquisa-geral");
        var processo = new Processo(pasta.Caminho, "um processo", 123, 2026, "TESTE");
        foreach (var arquivo in new[] { "um.pdf", "dois.doc", "tres.dwg", "~$quatro.docx" })
            File.WriteAllText(Path.Combine(pasta, arquivo), "");
        var etapa = Directory.CreateDirectory(Path.Combine(pasta, "DESPACHO 01"));
        File.WriteAllText(Path.Combine(etapa.FullName, "~$rascunho.docx"), "");
        File.WriteAllText(Path.Combine(etapa.FullName, "original.docx"), "");
        var arquivos = PesquisaGeral.ArquivosDosProcessos([processo]);
        Assert.Equal(4, arquivos.Count);
        Assert.Contains(arquivos, a => Path.GetFileName(a.Caminho) == "original.docx");
        Assert.DoesNotContain(arquivos, a => Path.GetFileName(a.Caminho).StartsWith("~$"));
        var avisos = new List<string>();
        Assert.Single(PesquisaGeral.ArquivosDosProcessos([processo], limite: 1, avisar: avisos.Add));
        Assert.Single(avisos);
        avisos.Clear();
        Assert.Equal(4, PesquisaGeral.ArquivosDosProcessos([processo], limite: 4, avisar: avisos.Add).Count);
        Assert.Empty(avisos);
        Assert.Empty(PesquisaGeral.ArquivosDosProcessos([processo], limite: 0));
        Assert.Throws<OperationCanceledException>(() =>
            PesquisaGeral.ArquivosDosProcessos([processo], new CancellationToken(canceled: true)));
    }

    [Fact]
    public void documentos_das_pastas_do_processo_entram_como_arquivos()
    {
        var p = new Processo(@"C:\P\2026\15004 - 2026 - FULANO", "15004 - 2026 - FULANO", 15004, 2026, "FULANO");
        var itens = PesquisaGeral.DeArquivos(
        [
            (Path.Combine(p.Pasta, "DOCUMENTOS", "Matrícula 1234.pdf"), p),
            (Path.Combine(p.Pasta, "Requerimento.pdf"), p),
        ]);
        Assert.All(itens, i => Assert.Equal(TipoResultadoGeral.Documento, i.Tipo));
        Assert.Equal("Documento · Processo 15004/2026 · DOCUMENTOS", itens[0].Onde);
        Assert.Equal("Documento · Processo 15004/2026", itens[1].Onde);
        Assert.Equal("Arquivos", itens[0].Categoria);
        Assert.Equal(itens[0].Chave, Achados("matricula", itens).Single().Chave);
    }

    [Fact]
    public void seis_categorias_na_ordem_pedida()
    {
        Assert.Equal(["Arquivos", "Processos", "Legislação", "Configurações", "Funções", "Módulos"], PesquisaGeral.Categorias);
        Assert.Equal("Módulos", PesquisaGeral.NomeDoGrupo(TipoResultadoGeral.Modulo));
        Assert.Equal("Funções", PesquisaGeral.NomeDoGrupo(TipoResultadoGeral.Funcao));
        Assert.Equal("Processos", PesquisaGeral.NomeDoGrupo(TipoResultadoGeral.Acompanhamento));
        Assert.Equal("Legislação", PesquisaGeral.NomeDoGrupo(TipoResultadoGeral.TrechoDeLei));
        Assert.Equal("Configurações", PesquisaGeral.NomeDoGrupo(TipoResultadoGeral.Ajuste));
        // Empate de pontos: Arquivos > Processos > Legislação > Configurações > Funções > Módulos.
        var itens = new[] { TipoResultadoGeral.Modulo, TipoResultadoGeral.Funcao, TipoResultadoGeral.Ajuste, TipoResultadoGeral.Lei, TipoResultadoGeral.Processo, TipoResultadoGeral.Relatorio }
            .Select((t, i) => new ItemPesquisaGeral(t, "Beta " + i, "", "", "b" + i)).ToList();
        Assert.Equal(PesquisaGeral.Categorias, PesquisaGeral.Pesquisar("beta", itens).Select(g => g.Nome));
    }

    [Fact]
    public void destaque_do_termo_sem_acento_e_sem_caixa()
    {
        var t = PesquisaGeral.Destacar("Pasta da Legislação", "legislacao");
        Assert.Equal([("Pasta da ", false), ("Legislação", true)], t);
        Assert.Equal("Pasta da Legislação", string.Concat(t.Select(x => x.Texto)));
        var dois = PesquisaGeral.Destacar("Salvamento automático", "salv AUTO");
        Assert.Equal([("Salv", true), ("amento ", false), ("auto", true), ("mático", false)], dois);
        Assert.Equal([("Zoom", false)], PesquisaGeral.Destacar("Zoom", "tema"));
        Assert.Equal([("Zoom", false)], PesquisaGeral.Destacar("Zoom", ""));
    }

    [Fact]
    public void cada_acao_rapida_depende_do_proprio_modelo()
    {
        var acoes = PesquisaGeral.AcoesRapidasPara(Modulo.Despachos, disponivel: t => t == TipoDespacho.Correcao);
        Assert.Contains(acoes, a => a.Id == ComandosApp.DespachosNovoCorrecao);
        Assert.DoesNotContain(acoes, a => a.Id == ComandosApp.DespachosNovoGenerico);
        Assert.DoesNotContain(acoes, a => a.Id == ComandosApp.DespachosNovoAprovacao);
    }

    [Fact]
    public void relatorio_em_recentes_continua_localizavel_pelo_processo()
    {
        var p = new Processo(@"C:\P\pasta", "pasta", 123, 2026, "Experimento Marfim");
        var caminho = Path.Combine(p.Pasta, "Memorial.rpmvni");
        var itens = PesquisaGeral.DeRecentes([caminho]).Concat(PesquisaGeral.DeArquivos([(caminho, p)])).ToList();
        foreach (var termo in new[] { "Marfim", "123/2026", "recente", "Memorial", "recente marfim" })
            Assert.Equal(caminho, Assert.Single(Achados(termo, itens)).Dado);
    }

    [Fact]
    public void duplicados_ficam_com_o_primeiro()
    {
        var caminho = @"C:\P\2026\x\DESPACHO 01 - 2026-01-01\D.docx";
        var a = PesquisaGeral.DeArquivos([(caminho, null)]);
        var b = PesquisaGeral.DeArquivos([(caminho.ToLowerInvariant(), null)]);
        Assert.Single(Achados("docx", [.. a, .. b]));
    }

    [Fact]
    public void leis_trechos_e_planilha()
    {
        var lei = new Anexo("id1", "sha", "Código de Obras", Esfera.Municipal, "LEI 1234.pdf", 10, 3, [], DateTimeOffset.Now, null);
        var leis = PesquisaGeral.DeLeis([lei]);
        Assert.Equal("Lei · " + Esferas.Rotulo(Esfera.Municipal), leis[0].Onde);
        Assert.Equal("id1", Achados("codigo obras", leis).Single().Dado);
        Assert.Equal("id1", Achados("1234", leis).Single().Dado); // pelo nome do arquivo

        var trechos = PesquisaGeral.DeTrechos([new ResultadoPesquisa("id1", 2, "O afastamento mínimo é de 1,50 m.", 1)],
            new Dictionary<string, Anexo> { ["id1"] = lei }, "afastamento");
        var t = Assert.Single(Achados("qualquer coisa", trechos));
        Assert.Equal("Código de Obras · p. 2", t.Onde);
        Assert.Equal(new TrechoAchado(new ResultadoPesquisa("id1", 2, "O afastamento mínimo é de 1,50 m.", 1), "afastamento"), t.Dado);

        var planilha = PesquisaGeral.DeAcompanhamento([new ProcessoAcompanhado("19490/ 2026", "MARIA", "EM ANÁLISE", "19490/2026"), new ProcessoAcompanhado("", "", "", "")]);
        var linha = Assert.Single(planilha);
        Assert.Equal("Acompanhamento · EM ANÁLISE", linha.Onde);
        Assert.Equal("19490/2026", Achados("19490", planilha).Single().Dado);
        Assert.Single(Achados("em analise", planilha));
    }

    [Fact]
    public void limite_por_grupo_e_total_e_ordem_dos_grupos()
    {
        var muitos = Enumerable.Range(0, 50).Select(i =>
            new ItemPesquisaGeral(i % 2 == 0 ? TipoResultadoGeral.Ajuste : TipoResultadoGeral.Processo, $"Alfa {i}", "", "", "x" + i)).ToList();
        var grupos = PesquisaGeral.Pesquisar("alfa", muitos);
        Assert.All(grupos, g => Assert.True(g.Itens.Count <= PesquisaGeral.PorGrupo));
        Assert.True(grupos.Sum(g => g.Itens.Count) <= PesquisaGeral.Total);
        // Empate de pontos: a ordem fixa (Processos antes de Configurações); com um igual ao termo, o grupo dele vem primeiro.
        Assert.Equal(["Processos", "Configurações"], grupos.Select(g => g.Nome));
        muitos.Add(new ItemPesquisaGeral(TipoResultadoGeral.Ajuste, "Alfa", "", "", "igual"));
        Assert.Equal("Configurações", PesquisaGeral.Pesquisar("alfa", muitos)[0].Nome);
        Assert.Equal("Alfa", PesquisaGeral.Pesquisar("alfa", muitos)[0].Itens[0].Titulo);
        Assert.Equal(30, PesquisaGeral.Pesquisar("alfa", muitos, porGrupo: 100).Sum(g => g.Itens.Count));
    }

    [Fact]
    public void cancelamento_interrompe()
    {
        var itens = Enumerable.Range(0, 2000).Select(i => new ItemPesquisaGeral(TipoResultadoGeral.Ajuste, $"Item {i}", "", "", "c" + i)).ToList();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => PesquisaGeral.Pesquisar("item", itens, cts.Token));
    }

    [Fact]
    public void acoes_rapidas_se_adaptam_ao_modulo_aberto_e_aparencia_entra_no_catalogo()
    {
        var correio = PesquisaGeral.AcoesRapidasPara(Modulo.Correio);
        Assert.Equal(ComandosApp.CorreioNovo, correio[0].Id);
        Assert.Contains(correio, a => a.Id == ComandosApp.CorreioAtualizar);

        var relatorioVazio = PesquisaGeral.AcoesRapidasPara(Modulo.Relatorios, relatorioAberto: false);
        Assert.Equal(ComandosApp.RelatoriosNovo, relatorioVazio[0].Id);
        Assert.Contains(relatorioVazio, a => a.Id == ComandosApp.EmitirProcessoAprovado);

        var relatorioAberto = PesquisaGeral.AcoesRapidasPara(Modulo.Relatorios, relatorioAberto: true);
        Assert.Equal(ComandosApp.ArquivoSalvar, relatorioAberto[0].Id);
        Assert.Contains(relatorioAberto, a => a.Id == ComandosApp.ArquivoExportarPdf);

        var despachos = PesquisaGeral.AcoesRapidasPara(Modulo.Despachos);
        Assert.Contains(despachos, a => a.Id == ComandosApp.DespachosNovoCorrecao);
        Assert.Contains(despachos, a => a.Id == ComandosApp.DespachosGerarPdf);

        var pdf = PesquisaGeral.AcoesRapidasPara(Modulo.Pdf);
        Assert.Equal(ComandosApp.PdfAbrir, pdf[0].Id);

        var cad = PesquisaGeral.AcoesRapidasPara(Modulo.Cad);
        Assert.Equal(ComandosApp.CadAbrir, cad[0].Id);

        var funcoes = PesquisaGeral.Funcoes();
        Assert.Contains(Achados("desfoque", funcoes), i => i.Dado as string == PesquisaGeral.ComandoAparencia);
        Assert.Contains(Achados("acrilico", funcoes), i => i.Dado as string == PesquisaGeral.ComandoAparencia);
    }
}
