using System.Text.Json;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class EvidenciasPdfTestes
{
    const string Imagem = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

    [Fact]
    public void Anexos_homonimos_preservam_ordem_sem_expor_pastas_ou_duplicar_o_mesmo_arquivo()
    {
        var nomes = EvidenciasPdf.RotularAnexos(
            ["pasta-a/Memorial.pdf", "pasta-b/memorial.pdf", "pasta-a/Memorial.pdf", "pasta-c/Planta.pdf"],
            ["Memorial.pdf"]);
        Assert.Equal(new[] { "Memorial.pdf (2)", "memorial.pdf (3)", "Planta.pdf" }, nomes.Select(p => p.Nome));
        Assert.Equal("pasta-b/memorial.pdf", nomes[1].Caminho);
    }

    static JsonElement Regiao(string tipo = "Distância", int pagina = 1, string? arquivo = null) =>
        JsonSerializer.SerializeToElement(new { page = pagina, reference = arquivo, kind = tipo, pts = new[] { new[] { 1, 2 }, new[] { 1, 30 } } });

    [Fact]
    public void Historico_preserva_as_regioes_sem_reter_o_documento_com_as_imagens_da_captura()
    {
        var mensagem = JsonSerializer.Serialize(new { refs = new[] { Regiao(), Regiao("Página", 2, "anexo") }, data = new[] { Imagem, Imagem } });
        using var recebido = JsonDocument.Parse(mensagem);
        var captura = recebido.RootElement.Clone();
        var originais = captura.GetProperty("refs");

        var historico = EvidenciasPdf.RegioesDaCaptura(captura);

        Assert.Equal(2, historico.Length);
        for (var i = 0; i < historico.Length; i++)
        {
            Assert.True(JsonElement.DeepEquals(originais[i], historico[i]));
            // Equals distingue a mesma posição no mesmo documento, mesmo quando o conteúdo é idêntico.
            Assert.NotEqual(originais[i], historico[i]);
        }
    }

    [Theory]
    [InlineData("Somente seleção")]
    [InlineData("Seleção e entorno")]
    public void Pagina_restaurada_nao_substitui_recorte(string alcance)
    {
        Assert.Throws<InvalidOperationException>(() => EvidenciasPdf.Conferir(alcance, [Regiao("Página")], [Imagem], false));
        Assert.Throws<InvalidOperationException>(() => EvidenciasPdf.Conferir(alcance, [Regiao(), Regiao("Página")], [Imagem, Imagem], false));
        Assert.Single(EvidenciasPdf.Conferir(alcance, [Regiao()], [Imagem], false));
    }

    [Fact]
    public void Pagina_e_contexto_mas_nao_e_o_segundo_elemento_da_comparacao()
    {
        JsonElement[] refs = [Regiao(), Regiao("Página")];
        Assert.Single(EvidenciasPdf.Conferir("Prancha atual", refs, [Imagem, Imagem], false));
        Assert.Throws<InvalidOperationException>(() => EvidenciasPdf.Conferir("Prancha atual", refs, [Imagem, Imagem], true));
    }

    [Fact]
    public void A_e_B_distinguem_pranchas_e_referencias_com_as_mesmas_coordenadas()
    {
        Assert.Throws<InvalidOperationException>(() => EvidenciasPdf.Conferir("Automático", [Regiao(), Regiao()], [Imagem, Imagem], true));
        foreach (var b in new[] { Regiao(pagina: 2), Regiao(arquivo: "outra") })
            Assert.Equal(2, EvidenciasPdf.Conferir("Automático", [Regiao(), b], [Imagem, Imagem], true).Length);
    }

    [Fact]
    public void Captura_incompleta_ou_invalida_interrompe_o_envio()
    {
        foreach (var imagens in new string[][] { [], [""], ["data:,"], [Imagem, Imagem] })
            Assert.Throws<InvalidOperationException>(() => EvidenciasPdf.Conferir("Automático", [Regiao()], imagens, false));
        foreach (var regiao in new[] { Regiao(pagina: 0), Regiao(""), JsonSerializer.SerializeToElement(new { kind = "Linha", page = 1, pts = new[] { 1, 2 } }) })
            Assert.Throws<InvalidOperationException>(() => EvidenciasPdf.Conferir("Automático", [regiao], [Imagem], false));
    }
}
