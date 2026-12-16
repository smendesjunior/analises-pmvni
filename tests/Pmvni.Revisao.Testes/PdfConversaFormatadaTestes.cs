using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class PdfConversaFormatadaTestes
{
    [Fact]
    public void Distingue_rotulos_e_valores_sem_copiar_os_asteriscos_da_resposta()
    {
        var resposta = PdfConversaFormatada.Ler(
            "**Revisão necessária:** a planta informa **18 degraus e 330 cm**.\r\n\r\n**Evidência:** imagem A.");
        Assert.Equal("Revisão necessária: a planta informa 18 degraus e 330 cm.\n\nEvidência: imagem A.", resposta.Texto);
        Assert.Equal(2, resposta.Linhas.Count);
        Assert.Equal(["Revisão necessária:", "18 degraus e 330 cm"],
            resposta.Linhas[0].Trechos.Where(t => t.Negrito).Select(t => t.Texto));
        Assert.True(resposta.Linhas[1].Separada);
    }

    [Fact]
    public void Titulos_e_listas_preservam_numeros_e_ordem_na_lateral_e_na_copia()
    {
        var resposta = PdfConversaFormatada.Ler(
            "## Conferência\n- **Piso** de 28 cm\n* Largura *a confirmar*\n\n3. Ver corte B\n4) Conferir vão");
        Assert.True(resposta.Linhas[0].Titulo);
        Assert.Equal(["", "• ", "• ", "3. ", "4) "], resposta.Linhas.Select(l => l.Marcador));
        Assert.Contains(resposta.Linhas[2].Trechos, t => t.Italico && t.Texto == "a confirmar");
        Assert.Equal("Conferência\n• Piso de 28 cm\n• Largura a confirmar\n\n3. Ver corte B\n4) Conferir vão", resposta.Texto);
    }

    [Theory]
    [InlineData("2 * 3 * 5 = 30 m³ e 2*3*5")]
    [InlineData("Laje_B_02 · 3.50 m · -0,15 m")]
    [InlineData("**Marca sem par")]
    [InlineData("<img src='arquivo'> [anexo](file:///teste)")]
    public void Nao_converte_contas_nomes_html_ou_marca_incompleta(string texto)
    {
        var resposta = PdfConversaFormatada.Ler(texto);
        Assert.Equal(texto, resposta.Texto);
        Assert.All(Assert.Single(resposta.Linhas).Trechos, t => Assert.True(t.Simples));
    }
}
