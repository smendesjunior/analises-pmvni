using System.Reflection;
using System.Text.RegularExpressions;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Atalhos de teclado (Tarefa 9): um mapa só (tecla canônica → comando) para a janela e para as teclas que a página repassa.</summary>
public class AtalhosTestes
{
    /// <summary>As teclas que a página repassa ao host: o <c>Set</c> ATALHOS de <c>web/paginador/src/edicao.ts</c>, lido do arquivo.</summary>
    private static IReadOnlyList<string> TeclasDaPonte()
    {
        var arquivo = Path.Combine(Path.GetDirectoryName(Ambiente.PastaTestes)!, "web", "paginador", "src", "edicao.ts");
        var m = Regex.Match(File.ReadAllText(arquivo), @"const ATALHOS[^=]*=\s*new Set\(\[(.*?)\]\)", RegexOptions.Singleline);
        Assert.True(m.Success, "edicao.ts não tem mais o Set ATALHOS.");
        return Regex.Matches(m.Groups[1].Value, "'([^']+)'").Select(x => x.Groups[1].Value).ToList();
    }

    private static HashSet<string> IdsConhecidos() =>
        typeof(ComandosApp).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(c => c.IsLiteral && c.FieldType == typeof(string))
            .Select(c => (string)c.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);

    [Fact]
    public void cabecalho_e_mensagens_das_folhas_so_valem_enquanto_elas_estao_na_tela()
    {
        foreach (var modulo in Faixas.Disponiveis)
        {
            Assert.Equal(modulo == Modulo.Relatorios, ComandosApp.NaTelaDasFolhas(modulo, novoRelatorioAberto: false));
            Assert.False(ComandosApp.NaTelaDasFolhas(modulo, novoRelatorioAberto: true));
        }
    }

    [Fact]
    public void formulario_e_monitor_nao_tomam_teclas_dos_campos_nem_atuam_sobre_o_arquivo_oculto()
    {
        var mapa = Atalhos.MapaDe(Modulo.Relatorios, novoRelatorioAberto: true);
        Assert.Equal(6, mapa.Count);
        Assert.Equal(ComandosApp.PesquisaFocar, Atalhos.Comando("Ctrl+K", Modulo.Relatorios, true));
        foreach (var tecla in new[] { "Ctrl+F", "Ctrl+1", "Ctrl+2", "Ctrl+3", "Ctrl+4", "Ctrl+5" })
            Assert.Equal(Atalhos.Comando(tecla), mapa[tecla]);
        foreach (var tecla in new[] { "Ctrl+S", "Ctrl+Shift+S", "Ctrl+P", "Ctrl+E", "Ctrl+I", "Ctrl+O", "Delete", "Ctrl+Z", "F2", "F6" })
        {
            Assert.Null(Atalhos.Comando(tecla, Modulo.Relatorios, true));
            Assert.NotNull(Atalhos.Comando(tecla, Modulo.Relatorios, false));
        }
        foreach (var modulo in Faixas.Disponiveis.Where(m => m != Modulo.Relatorios))
            Assert.Same(Atalhos.MapaDe(modulo), Atalhos.MapaDe(modulo, novoRelatorioAberto: true));
        foreach (var id in new[] { ComandosApp.ArquivoSalvar, ComandosApp.ArquivoSalvarComo, ComandosApp.ArquivoDescartar,
            ComandosApp.ArquivoExportarPdf, ComandosApp.ArquivoFechar, ComandosApp.EditarDesfazer, ComandosApp.InicioExcluirRestaurar })
            Assert.True(ComandosApp.RequerFolhasVisiveis(id), id);
        foreach (var id in new[] { ComandosApp.ArquivoAbrir, ComandosApp.ArquivoImportar, ComandosApp.ArquivoRecentes, ComandosApp.RelatoriosNovo })
            Assert.False(ComandosApp.RequerFolhasVisiveis(id), id);
    }

    [Fact]
    public void atalhos_sao_as_22_teclas_da_ponte()
    {
        var ponte = TeclasDaPonte();
        Assert.Equal(22, ponte.Count);
        Assert.Equal(ponte.Order(StringComparer.Ordinal), Atalhos.Mapa.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(ComandosApp.ArquivoAbrir, Atalhos.Comando("Ctrl+O"));
        Assert.Equal(ComandosApp.InicioExcluirRestaurar, Atalhos.Comando("Delete"));
        Assert.Equal(ComandosApp.InicioItemProximo, Atalhos.Comando("Alt+ArrowDown"));
        Assert.Equal(ComandosApp.PesquisaFocar, Atalhos.Comando("Ctrl+F"));
        Assert.Equal(ComandosApp.ArquivoImprimir, Atalhos.Comando("Ctrl+P"));
        Assert.Null(Atalhos.Comando("Ctrl+Shift+P"));
        Assert.Null(Atalhos.Comando("ctrl+o"));
    }

    [Fact]
    public void todo_atalho_aponta_para_comando_conhecido()
    {
        var conhecidos = IdsConhecidos();
        Assert.All(Atalhos.Mapa.Values, id => Assert.Contains(id, conhecidos));
        Assert.Equal(Atalhos.Mapa.Count, Atalhos.Mapa.Values.Distinct(StringComparer.Ordinal).Count());
        foreach (var (tecla, id) in Atalhos.Mapa) Assert.Equal(tecla, Atalhos.Tecla(id));
        Assert.Null(Atalhos.Tecla(ComandosApp.ArquivoFechar));
    }

    [Fact]
    public void relatorios_abre_em_pagina_inicial()
    {
        var f = Faixas.Para(Modulo.Relatorios);
        Assert.Equal(new[] { "Página Inicial", "Arquivo", "Revisão", "Figuras", "Exibir", "Ajuda" }, f.Abas.Select(a => a.Nome));
        Assert.Equal("Página Inicial", f.Abas[f.AbaPadrao].Nome);
        Assert.Equal("Página Inicial", f.Abas[Faixas.IndiceDaAba(f, "aba que não existe mais")].Nome);
    }

    /// <summary>As teclas que o leitor da legislação repassa ao host: o <c>Set</c> ATALHOS de <c>web/paginador/src/legislacao/leitor.ts</c>.</summary>
    private static IReadOnlyList<string> TeclasDoLeitor()
    {
        var arquivo = Path.Combine(Path.GetDirectoryName(Ambiente.PastaTestes)!, "web", "paginador", "src", "legislacao", "leitor.ts");
        var m = Regex.Match(File.ReadAllText(arquivo), @"const ATALHOS[^=]*=\s*new Set\(\[(.*?)\]\)", RegexOptions.Singleline);
        Assert.True(m.Success, "leitor.ts não tem mais o Set ATALHOS.");
        return Regex.Matches(m.Groups[1].Value, "'([^']+)'").Select(x => x.Groups[1].Value).ToList();
    }

    [Fact]
    public void atalhos_da_legislacao_sao_os_do_leitor()
    {
        var leitor = TeclasDoLeitor();
        Assert.Equal(16, leitor.Count);
        Assert.Equal(leitor.Order(StringComparer.Ordinal), Atalhos.MapaLegislacao.Keys.Order(StringComparer.Ordinal));
        var faixa = Faixas.Comandos(Faixas.Para(Modulo.Legislacao)).Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        Assert.All(Atalhos.MapaLegislacao.Values, id => Assert.True(faixa.Contains(id) || id == ComandosApp.PesquisaFocar || Modulos.DoComando(id) is not null, id));
        Assert.Equal(Atalhos.MapaLegislacao.Count, Atalhos.MapaLegislacao.Values.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal("Ctrl+Shift+C", Atalhos.Tecla(ComandosApp.LegislacaoCopiarCitacao, Modulo.Legislacao));
        Assert.Equal("F3", Atalhos.Tecla(ComandosApp.LegislacaoOcorrenciaProxima, Modulo.Legislacao));
    }

    [Fact]
    public void atalhos_do_relatorio_nao_mudam()
    {
        Assert.Equal(22, Atalhos.Mapa.Count);
        Assert.Equal(ComandosApp.ExibirLargura, Atalhos.Comando("Ctrl+0", Modulo.Relatorios));
        Assert.Equal(ComandosApp.LegislacaoAjustarLargura, Atalhos.Comando("Ctrl+0", Modulo.Legislacao));
        Assert.Equal(ComandosApp.InicioItemProximo, Atalhos.Comando("Alt+ArrowDown", Modulo.Relatorios));
        Assert.Equal(ComandosApp.LegislacaoPaginaProxima, Atalhos.Comando("Alt+ArrowDown", Modulo.Legislacao));
        Assert.Null(Atalhos.Comando("Ctrl+C", Modulo.Relatorios));
        Assert.Null(Atalhos.Comando("Delete", Modulo.Legislacao));
        Assert.Equal(ComandosApp.PesquisaFocar, Atalhos.Comando("Ctrl+F", Modulo.Despachos));
    }

    [Fact]
    public void atalhos_da_janela_e_dicas_correspondem_ao_modulo_visivel()
    {
        var conhecidos = IdsConhecidos();
        conhecidos.UnionWith(CatalogoPdf.Acoes.Keys);
        var registradas = Atalhos.TeclasDaJanela.ToHashSet();
        Assert.Equal(Atalhos.TeclasDaJanela.Count(), registradas.Count);
        Assert.Contains("Ctrl+K", registradas);
        Assert.Contains("F11", registradas);
        foreach (var modulo in Faixas.Disponiveis)
        {
            var mapa = Atalhos.MapaDe(modulo);
            Assert.Equal(ComandosApp.PesquisaFocar, Atalhos.Comando("Ctrl+K", modulo));
            Assert.Equal(ComandosApp.PesquisaFocar, Atalhos.Comando("Ctrl+F", modulo));
            foreach (var (tecla, id) in mapa)
            {
                Assert.Contains(tecla, registradas);
                Assert.Contains(id, conhecidos);
                Assert.Equal(tecla, Atalhos.Tecla(id, modulo));
                Assert.True(modulo == Modulo.Relatorios || !ComandosApp.SoNoModuloRelatorios(id), $"{modulo} capturou {tecla} para {id}");
            }
            foreach (var id in conhecidos)
                if (Atalhos.Tecla(id, modulo) is { } tecla)
                    Assert.Equal(id, Atalhos.Comando(tecla, modulo));
            if (!ComandosImpressao.Modulos.Contains(modulo) && modulo != Modulo.Imoveis)
                Assert.Null(Atalhos.Comando("Ctrl+P", modulo));
        }
    }

    [Theory]
    [InlineData(TipoLinhaDetalhe.Relatorio, ComandosApp.ProcessosAbrirRelatorio)]
    [InlineData(TipoLinhaDetalhe.Analise, ComandosApp.ProcessosAbrirRelatorio)]
    [InlineData(TipoLinhaDetalhe.Arquivo, ComandosApp.ProcessosAbrirArquivo)]
    [InlineData(TipoLinhaDetalhe.ArquivoDeDespacho, ComandosApp.ProcessosAbrirArquivo)]
    public void processos_ctrl_o_segue_a_entrada_como_o_duplo_clique(TipoLinhaDetalhe tipo, string esperado)
    {
        Assert.Equal(esperado, Atalhos.AbrirEntrada(tipo));
        Assert.Equal(esperado, Atalhos.Comando("Ctrl+O", Modulo.Processos, entrada: tipo));
        Assert.Equal(esperado, Atalhos.MapaDe(Modulo.Processos, novoRelatorioAberto: true, entrada: tipo)["Ctrl+O"]);
        Assert.Equal("Ctrl+O", DicasComandos.Atalho(esperado, Modulo.Processos));
        Assert.Equal(ComandosApp.ProcessosImportarAnalise, Atalhos.Comando("Ctrl+I", Modulo.Processos, entrada: tipo));
        Assert.Equal(ComandosApp.ArquivoAbrir, Atalhos.Comando("Ctrl+O", Modulo.Relatorios, entrada: tipo));
    }

    [Fact]
    public void encaixe_e_ortogonal_do_cad_nao_interferem_na_busca_de_leis()
    {
        Assert.Equal(ComandosApp.CadEditarEncaixe, Atalhos.Comando("F3", Modulo.Cad));
        Assert.Equal(ComandosApp.CadEditarOrtogonal, Atalhos.Comando("F8", Modulo.Cad));
        Assert.Equal(ComandosApp.LegislacaoOcorrenciaProxima, Atalhos.Comando("F3", Modulo.Legislacao));
        Assert.Equal(ComandosApp.LegislacaoOcorrenciaAnterior, Atalhos.Comando("Shift+F3", Modulo.Legislacao));
        Assert.Null(Atalhos.Comando("Shift+F3", Modulo.Cad));
        foreach (var modulo in Faixas.Disponiveis.Where(m => m != Modulo.Cad))
            Assert.Null(Atalhos.Comando("F8", modulo));
    }

    [Fact]
    public void tela_cheia_aparece_na_ajuda_na_dica_e_na_pesquisa_somente_no_pdf()
    {
        var id = CatalogoPdf.Acoes.Single(p => p.Value.Nome == "Tela cheia").Key;
        Assert.Equal(id, Atalhos.MapaDe(Modulo.Pdf)["F11"]);
        Assert.Equal("F11", DicasComandos.Atalho(id, Modulo.Pdf));
        Assert.Equal(id, PesquisaGeral.Pesquisar("F11", PesquisaGeral.Funcoes())[0].Itens[0].Dado);
        foreach (var modulo in Faixas.Disponiveis.Where(m => m != Modulo.Pdf))
            Assert.Null(Atalhos.Comando("F11", modulo));
    }

    [Fact]
    public void pdf_e_cad_so_abrem_os_proprios_documentos()
    {
        foreach (var (modulo, abrir) in new[] { (Modulo.Pdf, ComandosApp.PdfAbrir), (Modulo.Cad, ComandosApp.CadAbrir) })
        {
            Assert.Equal(abrir, Atalhos.Comando("Ctrl+O", modulo));
            Assert.Null(Atalhos.Tecla(ComandosApp.ArquivoAbrir, modulo));
            Assert.Null(Atalhos.Tecla(ComandosApp.ArquivoSalvar, modulo));
        }
        Assert.Null(Atalhos.Comando("Delete", Modulo.Pdf));
        Assert.Equal(ComandosApp.CadEditarExcluir, Atalhos.Comando("Delete", Modulo.Cad));
        Assert.Equal(ComandosApp.CadSalvar, Atalhos.Comando("Ctrl+Shift+S", Modulo.Cad));
    }

    [Fact]
    public void ctrl_p_imprime_em_todo_modulo_com_documento()
    {
        // Imprimir (2026-11-17): Ctrl+P é o Imprimir do módulo; em Imóveis, o Imprimir do relatório do imóvel.
        foreach (var m in ComandosImpressao.Modulos)
        {
            Assert.Equal(ComandosApp.ArquivoImprimir, Atalhos.Comando("Ctrl+P", m));
            Assert.Equal("Ctrl+P", Atalhos.Tecla(ComandosApp.ArquivoImprimir, m));
        }
        Assert.Equal(ComandosApp.ImoveisImprimir, Atalhos.Comando("Ctrl+P", Modulo.Imoveis));
        Assert.Equal("Ctrl+P", Atalhos.Tecla(ComandosApp.ImoveisImprimir, Modulo.Imoveis));
        Assert.Null(Atalhos.Tecla(ComandosApp.ArquivoImprimir, Modulo.Imoveis));
        // 2026-11-28 (UI-10): Ctrl+E em Imóveis é o Salvar PDF… do relatório do imóvel (antes exportava o relatório escondido).
        Assert.Equal(ComandosApp.ImoveisSalvarPdf, Atalhos.Comando("Ctrl+E", Modulo.Imoveis));
        Assert.Equal("Ctrl+E", Atalhos.Tecla(ComandosApp.ImoveisSalvarPdf, Modulo.Imoveis));
        Assert.Null(Atalhos.Tecla(ComandosApp.ArquivoExportarPdf, Modulo.Imoveis));
        // O resto do mapa de Imóveis é o de sempre.
        Assert.Equal(Atalhos.Mapa.Keys.Order(StringComparer.Ordinal), Atalhos.MapaImoveis.Keys.Order(StringComparer.Ordinal));
        Assert.All(Atalhos.MapaImoveis.Where(p => p.Key is not ("Ctrl+P" or "Ctrl+E")), p => Assert.Equal(Atalhos.Mapa[p.Key], p.Value));
        Assert.Equal(ComandosApp.ArquivoImprimir, Atalhos.Comando("Ctrl+P", Modulo.Legislacao));
    }
}
