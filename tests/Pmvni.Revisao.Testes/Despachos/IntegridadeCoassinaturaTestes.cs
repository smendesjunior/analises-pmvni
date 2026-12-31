using PdfSharp.Pdf;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public sealed class IntegridadeCoassinaturaTestes
{
    // Objetos em memória. Nenhum certificado, chave, PDF assinado ou conexão é necessário.
    static PdfDocument Documento(int campos)
    {
        var doc = new PdfDocument();
        var pagina = doc.AddPage();
        pagina.Contents.AppendContent().CreateStream("q Q"u8.ToArray());
        doc.Info.Elements.SetString("/PMVNIProjeto", "fictício");
        var formulario = new PdfDictionary(doc);
        var lista = new PdfArray(doc);
        for (int i = 0; i < campos; i++)
        {
            var campo = new PdfDictionary(doc);
            var valor = new PdfDictionary(doc);
            valor.Elements.SetName("/Type", "/Sig");
            campo.Elements.SetName("/FT", "/Sig");
            campo.Elements["/V"] = valor;
            lista.Elements.Add(campo);
        }
        formulario.Elements["/Fields"] = lista;
        doc.Internals.Catalog.Elements["/AcroForm"] = formulario;
        return doc;
    }

    [Theory]
    [InlineData("pagina")]
    [InlineData("conteudo")]
    [InlineData("anexo")]
    [InlineData("identificacao")]
    [InlineData("formulario")]
    public void Verifica_o_conteudo_das_duas_vias(string mudanca)
    {
        using var original = Documento(1);
        using var segunda = Documento(2);
        IntegridadeCoassinatura.Conferir(original, segunda);
        switch (mudanca)
        {
            case "pagina": segunda.Pages[0].Rotate = 90; break;
            case "conteudo": segunda.Pages[0].Contents.AppendContent().CreateStream("q Q"u8.ToArray()); break;
            case "anexo": segunda.Internals.Catalog.Elements["/AF"] = new PdfArray(segunda); break;
            case "identificacao": segunda.Info.Elements.SetString("/PMVNIProjeto", "outro"); break;
            case "formulario": segunda.Internals.Catalog.Elements.GetDictionary("/AcroForm")!.Elements.SetBoolean("/NeedAppearances", true); break;
        }
        Assert.Throws<InvalidDataException>(() => IntegridadeCoassinatura.Conferir(original, segunda));
    }
}
