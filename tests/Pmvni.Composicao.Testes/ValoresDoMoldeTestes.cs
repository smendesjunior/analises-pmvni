using System.Numerics;
using System.Text.Json;
using Pmvni.Composicao.Figuras;
using Pmvni.Composicao.Kit;
using Xunit;

namespace Pmvni.Composicao.Testes;

public sealed class ValoresDoMoldeTestes
{
    [Theory]
    [InlineData(" +𝟙_２ ", "12")]
    [InlineData("-٠_٧", "-7")]
    [InlineData("1__2", null)]
    [InlineData("_3", null)]
    [InlineData("³", null)]
    [InlineData("4_", null)]
    public void Identificador_numerico_do_molde_segue_a_conversao_decimal_do_kit(string valor, string? esperado)
    {
        var molde = Molde.Compilar("{{ id|n2 }}");
        string Renderizar() => molde.Renderizar(new Dictionary<string, object?> { ["id"] = valor }, Molde.FiltrosBasicos);
        if (esperado is null) Assert.Throws<MoldeErro>(Renderizar);
        else Assert.Equal(esperado, Renderizar());
    }

    [Fact]
    public void Conversoes_do_molde_preservam_acentos_numeros_e_listas_aninhadas()
    {
        Assert.Equal("i\u0307 ο\u0301ς", PythonTexto.Minusculas("İ Ο\u0301Σ"));
        Assert.Equal("ασ\u0301α", PythonTexto.Minusculas("ΑΣ\u0301Α"));
        Assert.Equal("STRASSE", PythonTexto.Maiusculas("Straße"));
        var lista = new object?[] { null, new Seguro("'"), 1.25f, 23.125m, BigInteger.Pow(10, 21), "\t\r\n\u0001\u0085\ue000\U000f0000" };
        var mapa = new Dictionary<string, object?> { ["notas"] = lista };
        Assert.Equal("{'notas': [None, \"'\", 1.25, 23.125, 1000000000000000000000, '\\t\\r\\n\\x01\\x85\\ue000\\U000f0000']}", PythonTexto.Repr(mapa));
        Assert.Equal(BigInteger.One, PythonTexto.ParaInteiro(true));
        Assert.Equal(new BigInteger(-3), PythonTexto.ParaInteiro(-3.75m));
        Assert.Equal(new BigInteger(19), PythonTexto.ParaInteiro(19.5f));
        Assert.Throws<MoldeErro>(() => PythonTexto.ParaInteiro(double.NaN));
        Assert.Throws<MoldeErro>(() => PythonTexto.ParaInteiro(double.PositiveInfinity));
        Assert.Throws<MoldeErro>(() => PythonTexto.ParaInteiro(null));
        Assert.Throws<MoldeErro>(() => PythonTexto.ParaInteiro(lista));
    }

    [Fact]
    public void Localizacao_recuperada_do_pdf_valida_recorte_e_forma_pares_com_dados_preenchidos()
    {
        var local = (Dictionary<string, object?>)JsonModelo.Ler("""
            {"origem_grafica":"relatorio_pdf","observacoes":"  Solo  ",
             "obs_mapa":{"x_pct":20,"y_pct":99,"largura_pct":80,"linhas":[{"texto":"Linha","fonte":"Portal"}]},
             "grupos_bci":[{"titulo":"Vazio","dados":[{"valor":"on"}]},
              {"titulo":"Terreno","dados":[{"valor":"123"},{"valor":"Sem preenchimento"},{"valor":"Rua A"},{"valor":"27 m²"}]}]}
            """)!;
        var result = Localizacao.Agrupar(local);
        Assert.Equal("""["Solo"]""", JsonSerializer.Serialize(result["observacoes"]));
        Assert.Equal(true, result["legenda_na_imagem"]);
        Assert.Equal("[]", JsonSerializer.Serialize(result["legenda"]));
        var blocos = JsonSerializer.SerializeToElement(result["grupos_bci"]);
        Assert.Equal(1, blocos.GetArrayLength());
        Assert.Equal("Terreno", blocos[0].GetProperty("titulo").GetString());
        var pares = blocos[0].GetProperty("pares");
        Assert.Equal("Rua A", pares[0][1].GetProperty("valor").GetString());
        Assert.Single(pares[1].EnumerateArray());
        Assert.Equal("27 m²", pares[1][0].GetProperty("valor").GetString());
        var obs = (Dictionary<string, object?>)local["obs_mapa"]!;
        obs["largura_pct"] = 81L;
        Assert.Throws<MoldeErro>(() => Localizacao.Agrupar(local));
        obs["largura_pct"] = 80L;
        obs["linhas"] = JsonModelo.Ler("""[{"texto":"Linha","fonte":" "}]""");
        Assert.Throws<MoldeErro>(() => Localizacao.Agrupar(local));
    }

    [Fact]
    public void Figura_conserva_o_formato_e_as_dimensoes_ao_compor_gif_e_jpeg()
    {
        byte[] gif = [.. "GIF89a"u8, 64, 0, 32, 0];
        byte[] jpg = [0xff, 0xd8, 0xff, 0xe0, 0, 4, 0, 0, 0xff, 0xc2, 0, 11, 8, 0, 32, 0, 64, 1, 1, 0x11, 0, 0xff, 0xd9];
        foreach (var (b, mime) in new[] { (gif, "gif"), (jpg, "jpeg") })
        {
            Assert.Equal((64, 32), TamanhoImagem.Ler(b));
            Assert.Contains("data:image/" + mime + ";base64," + Convert.ToBase64String(b), SvgFigura.Compor(b, []));
        }
        Assert.Null(TamanhoImagem.Ler(jpg[..9]));
        Assert.Null(TamanhoImagem.Ler(gif[..8]));
        Assert.Throws<InvalidOperationException>(() => SvgFigura.Compor([], []));
    }
}
