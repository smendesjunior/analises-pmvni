using System.Xml.Linq;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Menu dos Ajustes por categorias, com Sistema no rodapé.</summary>
public class CategoriasAjustesTestes
{
    [Fact]
    public void categorias_na_ordem_do_desenho()
    {
        Assert.Equal(new[] { "Geral", "Profissional e assinatura", "Pastas e fontes de dados", "Relatórios e revisão", "Módulos", "Legislação", "E-mail", "Inteligência artificial", "Modelos da análise", "Kit PMVNI", "Sistema" },
            CategoriasAjustes.Menu.Select(c => c.Titulo));
        Assert.Null(CategoriasAjustes.De(CategoriasAjustes.Modelos).Pai);
        Assert.Equal(CategoriasAjustes.Ia, CategoriasAjustes.Menu[CategoriasAjustes.Menu.ToList().FindIndex(c => c.Tag == CategoriasAjustes.Modelos) - 1].Tag);
        Assert.Equal(CategoriasAjustes.Menu.Count, CategoriasAjustes.Menu.Select(c => c.Tag).Distinct().Count());
        Assert.Equal(new[] { CategoriasAjustes.Sobre }, CategoriasAjustes.Menu.Where(c => c.Rodape).Select(c => c.Tag));
        Assert.Equal(CategoriasAjustes.Sobre, CategoriasAjustes.Menu[^1].Tag);
        Assert.All(CategoriasAjustes.Menu, c =>
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Ajuda));
            Assert.Single(c.Glifo);
            Assert.InRange(c.Glifo[0], (char)0xE000, (char)0xF8FF);
        });
    }

    [Fact]
    public void todas_as_categorias_seguem_a_faixa_e_usam_a_largura_entre_os_recuos()
    {
        var pagina = XDocument.Load(Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App", "Paginas", "PaginaAjustes.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement Nome(string nome) => pagina.Descendants().Single(e => (string?)e.Attribute(x + "Name") == nome);
        var menu = Nome("Menu");
        Assert.Equal("{StaticResource PmvniRecuoPaginaModulo}", (string?)menu.Parent!.Attribute("Padding"));
        var rolagem = Nome("Rolagem");
        Assert.Equal("Stretch", (string?)rolagem.Attribute("HorizontalContentAlignment"));
        Assert.Equal("Disabled", (string?)rolagem.Attribute("HorizontalScrollMode"));
        // A margem do conteúdo fica dentro da área rolável e não corta as sombras.
        Assert.Null(rolagem.Attribute("Padding"));
        var conteudo = Assert.Single(rolagem.Elements());
        var recurso = (string)conteudo.Attribute("Margin")!;
        Assert.StartsWith("{StaticResource ", recurso);
        var motor = XDocument.Load(Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App", "Interface", "Motor.xaml"));
        var recuos = motor.Root!.Elements().Single(e => (string?)e.Attribute(x + "Key") == recurso[16..^1]).Value.Split(',');
        Assert.Equal(4, recuos.Length);
        Assert.Equal(recuos[0], recuos[2]);
        Assert.Equal(recurso, (string?)Nome("AreaPreferenciasCorreio").Attribute("Margin"));
        var grupos = Nome("Paginas");
        Assert.All(grupos.AncestorsAndSelf().TakeWhile(e => e != rolagem), painel =>
        {
            Assert.Null(painel.Attribute("MaxWidth"));
            Assert.DoesNotContain(painel.Elements().Where(p => p.Name.LocalName == "Grid.ColumnDefinitions")
                .Elements(), coluna => coluna.Attribute("MaxWidth") != null);
        });
    }

    [Fact]
    public void categorias_do_menu_abrem_as_paginas_corretas_e_legislacao_reune_pesquisa_e_anexos()
    {
        var pagina = XDocument.Load(Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App", "Paginas", "PaginaAjustes.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var paginas = pagina.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "Paginas");
        // As preferências do e-mail usam uma área própria, fora da rolagem das outras categorias.
        Assert.Equal(CategoriasAjustes.Menu.Where(c => c.Tag != CategoriasAjustes.Correio).Select(c => c.Tag),
            paginas.Elements().Select(p => (string?)p.Attribute("Tag")));
        Assert.Equal(Glifos.Livro, CategoriasAjustes.De("legislacao").Glifo);
        var legislacao = paginas.Elements().Single(p => (string?)p.Attribute("Tag") == CategoriasAjustes.Legislacao);
        foreach (var nome in new[] { "CaixaEscopo", "SecaoLegislacao", "BotaoAnexarLegislacao", "ListaAnexos" })
            Assert.Single(legislacao.Descendants(), e => (string?)e.Attribute(x + "Name") == nome);
    }

    [Fact]
    public void linhas_de_acoes_preservam_o_texto_e_um_unico_grupo()
    {
        var pagina = XDocument.Load(Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App", "Paginas", "PaginaAjustes.xaml"));
        XNamespace local = "using:Pmvni.App";
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var linhas = pagina.Descendants(local + "LinhaComAcoes").ToList();
        Assert.NotEmpty(linhas);
        Assert.All(linhas, linha => Assert.Equal(2, linha.Elements().Count()));
        // A pasta de processos fica em Pastas e fontes de dados; a do kit, em Kit PMVNI: um cartão em cada, com os mesmos três botões.
        var cartoes = new[] { "CartoesDasPastas", "CartoesDoKit" }.Select(nome => Assert.Single(pagina.Descendants(local + "PainelCartoesAjustes"),
            painel => (string?)painel.Attribute(x + "Name") == nome)).ToList();
        Assert.All(cartoes, c => Assert.Single(c.Elements()));
        foreach (var cartao in cartoes.SelectMany(c => c.Elements()))
        {
            var linha = Assert.Single(cartao.Descendants(local + "LinhaComAcoes"));
            var grupo = linha.Elements().Last();
            Assert.Equal("8", (string?)grupo.Attribute("Spacing"));
            Assert.Equal(new[] { "Alterar…", "Abrir", "Padrão" },
                grupo.Elements().Select(botao => (string?)botao.Attribute("Content")));
        }
    }

    [Fact]
    public void acoes_e_campos_dos_ajustes_se_adaptam_a_largura_do_cartao()
    {
        string Pasta(string nome) => Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App", nome);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        XNamespace local = "using:Pmvni.App";
        var pagina = XDocument.Load(Path.Combine(Pasta("Paginas"), "PaginaAjustes.xaml"));
        XElement Campo(string nome) => pagina.Descendants().Single(e => (string?)e.Attribute(x + "Name") == nome);
        var resumo = Assert.Single(Campo("BarraKit").Ancestors(local + "LinhaComAcoes"));
        Assert.Equal(new[] { "BotaoVerificarComponentes", "BotaoAtualizarTodosComponentes" },
            resumo.Elements().Last().Elements().Select(b => (string?)b.Attribute(x + "Name")));
        Assert.Equal("Bottom", (string?)Campo("BotaoAbrirRecuperacao").Attribute("VerticalAlignment"));
        var pedido = Campo("CaixaPedidoPadrao");
        Assert.Null(pedido.Attribute("Width"));
        Assert.Equal(local + "GradeAdaptavel", pedido.Parent!.Name);
        Assert.Equal("Collapsed", (string?)Campo("AvisoDeGravacao").Attribute("Visibility"));

        var agente = XDocument.Load(Path.Combine(Pasta("Controles"), "CartaoAgente.xaml"));
        var chave = agente.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "CaixaChave");
        Assert.Null(chave.Attribute("MinWidth"));
        Assert.Single(chave.Parent!.Elements(local + "PainelQuebra"));
    }

    [Fact]
    public void pdf_e_cad_tem_cartoes_responsivos_com_seletores_independentes()
    {
        var pagina = XDocument.Load(Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App", "Paginas", "PaginaAjustes.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var categoria = pagina.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "CategoriaModelos");
        var grade = Assert.Single(categoria.Elements(), e => e.Name.LocalName == "GradeAdaptavel");
        Assert.Equal("2", (string?)grade.Attribute("MaxColunas"));
        var cartoes = grade.Elements().ToList();
        Assert.Equal(2, cartoes.Count);
        foreach (var tipo in new[] { "Pdf", "Cad" })
        {
            var nome = tipo.ToUpperInvariant();
            var cartao = Assert.Single(cartoes, c => c.Descendants().Any(e => (string?)e.Attribute("Text") == "Página " + nome));
            Assert.Equal("{StaticResource PmvniAjusteGrupo}", (string?)cartao.Attribute("Style"));
            var seletores = cartao.Descendants().Where(e => e.Name.LocalName == "ComboBox").ToList();
            Assert.Equal(new[] { "ModeloPagina" + tipo, "NivelPagina" + tipo }, seletores.Select(e => (string?)e.Attribute(x + "Name")));
            Assert.Equal(new[] { "Modelo", "Esforço" }, seletores.Select(e => (string?)e.Attribute("Header")));
            Assert.All(seletores, e => Assert.EndsWith(nome, (string?)e.Attribute("AutomationProperties.Name")));
        }
        Assert.Single(categoria.Elements(), e => (string?)e.Attribute(x + "Name") == "EstadoModelosPrancha");
    }

    [Fact]
    public void realce_dos_seletores_respeita_o_raio_interno_e_a_divisoria()
    {
        var pagina = XDocument.Load(Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App", "Paginas", "SeletoresPerfilPlugin.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var grupo = pagina.Root!.Elements().Single(e => e.Name.LocalName == "Border");
        var motor = XDocument.Load(Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App", "Interface", "Motor.xaml"));
        Assert.Equal("{StaticResource PmvniRaioCartao}", grupo.Attribute("CornerRadius")!.Value);
        var raio = (int)motor.Root!.Elements().Single(e => (string?)e.Attribute(x + "Key") == "PmvniRaioCartao") - int.Parse(grupo.Attribute("Padding")!.Value);
        Assert.True(raio > 0);
        var botoes = grupo.Descendants().Where(e => e.Name.LocalName == "Button").ToList();
        Assert.Equal(new[] { "EscolherModelo", "EscolherNivel" }, botoes.Select(e => (string?)e.Attribute(x + "Name")));
        var formas = XDocument.Load(Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App", "Interface", "FormasDoMotor.xaml"));
        var recursos = formas.Descendants().Where(e => e.Name.LocalName == "CornerRadius")
            .ToDictionary(e => $"{{StaticResource {e.Attribute(x + "Key")!.Value}}}", e => e.Value);
        Assert.Equal(new[] { $"{raio},{raio},0,0", $"0,0,{raio},{raio}" }, botoes.Select(e => recursos[e.Attribute("CornerRadius")!.Value]));
    }

    [Fact]
    public void etiqueta_desconhecida_leva_a_geral()
    {
        Assert.Equal(CategoriasAjustes.Modulos, CategoriasAjustes.De("modulos").Tag);
        Assert.Equal(CategoriasAjustes.Legislacao, CategoriasAjustes.De("legislacao").Tag);
        Assert.Equal(CategoriasAjustes.Geral, CategoriasAjustes.De("aparencia").Tag);
        Assert.Equal(CategoriasAjustes.Geral, CategoriasAjustes.De("nada").Tag);
        Assert.Equal(CategoriasAjustes.Geral, CategoriasAjustes.De(null).Tag);
    }
}
