using System.Xml.Linq;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public class IntegridadeFormularioTestes
{
    [Fact]
    public void campo_fragmentado_por_formatacao_tem_o_mesmo_valor_na_previa_e_no_docx()
    {
        var docx = DocxFicticio.Criar("Nome [Reque**rente] ao setor.", "USO **GERAL", "INSIRA AQUI **O TEXTO DO DESPACHO");
        var formulario = new FormularioDespacho(docx);
        Assert.Equal(["Requerente", "Título", "Texto", "Data"], formulario.Campos);
        var valores = formulario.Campos.ToDictionary(c => c, c => "Exemplo " + c);
        var preenchido = formulario.Preencher(valores);
        var w = PreenchimentoDocx.W;
        var paragrafos = PreenchimentoDocx.LerDocumento(preenchido).Descendants(w + "p").Select(PreenchimentoDocx.Texto).ToArray();
        Assert.Equal("Nome Exemplo Requerente ao setor.", paragrafos[0]);
        Assert.Equal("Exemplo Título", paragrafos[1]);
        Assert.Equal("Exemplo Texto", paragrafos[2]);
    }

    [Fact]
    public void paragrafo_multilinha_nao_repete_o_identificador_do_word()
    {
        var formulario = new FormularioDespacho(DocxFicticio.Criar("INSIRA AQUI O TEXTO DO DESPACHO"));
        var valores = formulario.Campos.ToDictionary(c => c, c => c == "Texto" ? "Primeiro\nSegundo\nTerceiro" : "Exemplo");
        var xml = PreenchimentoDocx.LerDocumento(formulario.Preencher(valores));
        XNamespace w14 = "http://schemas.microsoft.com/office/word/2010/wordml";
        var ids = xml.Descendants(PreenchimentoDocx.W + "p").Attributes(w14 + "paraId").Select(a => a.Value).ToList();
        Assert.Single(ids);
        Assert.Contains("Segundo", xml.Root!.Value);
    }
}
