using System.IO.Compression;
using System.Xml.Linq;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public class FormularioDespachoTestes
{
    [Theory]
    [InlineData("Prancha", "Prancha.")]
    [InlineData("Prancha.", "Prancha.")]
    [InlineData("Prancha...", "Prancha...")]
    public void ponto_separado_do_campo_completa_o_texto_sem_duplicar(string valor, string esperado)
    {
        var formulario = new FormularioDespacho(DocxFicticio.Criar("Material: [Texto]**."));
        var valores = formulario.Campos.ToDictionary(c => c, c => c == "Texto" ? valor : "Exemplo");
        var documento = PreenchimentoDocx.LerDocumento(formulario.Preencher(valores));
        Assert.Equal("Material: " + esperado, PreenchimentoDocx.Texto(documento.Descendants(PreenchimentoDocx.W + "p").First()));
    }

    [Theory]
    [InlineData("Segundo")]
    [InlineData("Segundo.")]
    public void ponto_separado_do_campo_fica_no_ultimo_paragrafo_formatado(string fim)
    {
        var formulario = new FormularioDespacho(DocxFicticio.Criar("Material: [Texto]**."));
        var rico = TextoRico.DeTexto("Primeiro\n" + fim);
        var valores = formulario.Campos.ToDictionary(c => c, c => c == "Texto" ? rico.TextoPlano : "Exemplo");
        var documento = PreenchimentoDocx.LerDocumento(formulario.Preencher(valores, new Dictionary<string, TextoRico> { ["Texto"] = rico }));
        var paragrafos = documento.Descendants(PreenchimentoDocx.W + "p").Take(2).Select(PreenchimentoDocx.Texto);
        Assert.Equal(new[] { "Material: Primeiro", "Segundo." }, paragrafos);
    }

    [Fact]
    public void ponto_separado_do_campo_nao_aparece_antes_de_tabela_final()
    {
        var formulario = new FormularioDespacho(DocxFicticio.Criar("[Texto]**."));
        var rico = new TextoRico([new([new("Itens")]), ParagrafoRico.DeTabela([[[new TrechoRico("Prancha")]]])]);
        var valores = formulario.Campos.ToDictionary(c => c, c => c == "Texto" ? rico.TextoPlano : "Exemplo");
        var documento = PreenchimentoDocx.LerDocumento(formulario.Preencher(valores, new Dictionary<string, TextoRico> { ["Texto"] = rico }));
        var w = PreenchimentoDocx.W;
        var corpo = documento.Root!.Element(w + "body")!;
        Assert.Equal("Itens", PreenchimentoDocx.Texto(corpo.Elements().First()));
        Assert.Equal("Prancha", PreenchimentoDocx.Texto(Assert.Single(corpo.Elements(w + "tbl"))));
    }

    [Theory]
    [InlineData(TipoDespacho.Entrega)]
    [InlineData(TipoDespacho.Devolucao)]
    [InlineData(TipoDespacho.Generico)]
    public void CamposDaPreviaGeramDocumentoConferido(TipoDespacho tipo)
    {
        var kit = Ambiente.ExigirKit();
        var modelos = FormularioDespacho.IncluirModelos(RegistroModelos.Ler(kit), kit);
        var modelo = modelos.Modelos.Single(m => m.Tipo == tipo);
        var bytes = File.ReadAllBytes(modelo.Caminho);
        var info = PreenchimentoDocx.LerModelo(bytes, tipo);
        var textos = new TextosFixos(tipo, modelo.CaminhoRelativo, modelo.Sha256, []);
        var r = ConteudoDespacho.MontarEmBranco(tipo, info, new DateOnly(2099, 3, 10), "1000/2099", "Exemplo");
        Assert.NotEmpty(r.Faltando());
        // Os campos do modelo; os parágrafos só de texto fixo (títulos, avisos) têm a chave do texto deles (2026-12-06).
        var campos = ConteudoDespacho.Previa(info, r, textos).SelectMany(p => p.TrechosOuTexto)
            .Where(t => t.Chave != null && !t.Chave.StartsWith("corpo:form", StringComparison.Ordinal) && ConteudoDespacho.IndiceDoTexto(t.Chave) is null).ToList();
        Assert.Equal(info.Formulario!.Campos.Count, campos.Count);
        foreach (var c in campos.Where(t => t.Faltando != null))
            Assert.True(ConteudoDespacho.AplicarEdicao(r, c.Chave!, c.Chave == "formulario:Texto" ? "Linha um\nLinha dois" : "Valor fictício"));
        Assert.Empty(r.Faltando());
        var final = r.Congelar(textos);
        var documento = PreenchimentoDocx.Preencher(bytes, final);
        Assert.Empty(ValidacaoDespacho.Comparar(FormularioDespacho.ComFecho(bytes), documento));
        Assert.Empty(ValidacaoDespacho.Conteudo(FormularioDespacho.ComFecho(bytes), documento, final));
    }

    [Theory]
    [InlineData("RETIRADA DE PROCESSOS E PROJETOS", 7)]
    [InlineData("DEVOLUÇÃO DE PROCESSOS E PROJETOS", 7)] // sem [Responsável] e [Cargo]: o fecho é o padrão, com o profissional dos Ajustes
    [InlineData("USO GERAL", 6)] // 5 do modelo + a Data do fecho padrão
    public void EmiteModeloComCamposPreenchidos(string tipo, int quantidade)
    {
        var caminho = Path.Combine(Ambiente.ExigirKit(), "02 - MODELOS DE DOCUMENTOS", "DESPACHO", $"MODELO DESPACHO {tipo}.docx");
        var modelo = new FormularioDespacho(File.ReadAllBytes(caminho));
        Assert.Equal(quantidade, modelo.Campos.Count);
        Assert.Throws<ArgumentException>(() => modelo.Preencher(new Dictionary<string, string>()));
        var valores = modelo.Campos.ToDictionary(c => c, c => "Exemplo & " + c + "\nSegunda linha");
        using var pacote = new ZipArchive(new MemoryStream(modelo.Preencher(valores)));
        using var entrada = pacote.GetEntry("word/document.xml")!.Open();
        var xml = XDocument.Load(entrada);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var texto = string.Concat(xml.Descendants(w + "t").Select(t => t.Value));
        foreach (var campo in modelo.Campos)
        {
            Assert.Contains("Exemplo & " + campo, texto);
            Assert.DoesNotContain("[" + campo + "]", texto);
        }
        // A segunda linha de cada campo: quebra de linha no meio de uma frase, parágrafo próprio quando o campo é o parágrafo inteiro.
        Assert.Equal(quantidade, System.Text.RegularExpressions.Regex.Matches(texto, "Segunda linha").Count);
        var paragrafos = xml.Descendants(w + "p").Select(p => string.Concat(p.Descendants(w + "t").Select(t => t.Value))).ToList();
        Assert.Equal(quantidade, xml.Descendants(w + "br").Count() + paragrafos.Count(p => p == "Segunda linha"));
    }
}
