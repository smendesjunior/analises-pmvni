using PdfSharp.Drawing;
using PdfSharp.Pdf;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public class LeitorDadosPranchaTestes
{
    static byte[] Prancha(params string[][] paginas)
    {
        AssinaturaPdf.PrepararFontes();
        using var doc = new PdfDocument();
        doc.Info.Author = "Autor do arquivo";
        var fonte = new XFont("Verdana", 11, XFontStyleEx.Regular);
        foreach (var linhas in paginas)
        {
            using var grafico = XGraphics.FromPdfPage(doc.AddPage());
            for (var i = 0; i < linhas.Length; i++)
                grafico.DrawString(linhas[i], fonte, XBrushes.Black, new XPoint(30, 50 + i * 18));
        }
        using var memoria = new MemoryStream();
        doc.Save(memoria);
        return memoria.ToArray();
    }

    [Fact]
    public void barra_entre_colunas_nao_repete_o_profissional_no_requerente()
    {
        var pdf = Prancha(["PROFISSIONAL: | REQUERENTE:", "Ana Maria"]);
        var dados = LeitorDadosPrancha.Ler(pdf);
        Assert.Equal("Ana Maria", dados.Profissional);
        Assert.Empty(dados.Requerente);
    }

    [Fact]
    public void conflito_de_peticao_nao_herda_numero_da_pasta()
    {
        var pdf = Prancha(["Petição: 123/2026"], ["Processo: 124/2026"]);
        var dados = LeitorDadosPrancha.Ler(pdf, out var revisar);
        Assert.True(revisar);
        var conflito = App.PranchaAprovacao.ResolverPeticao(dados.Peticao, revisar, "999/2026");
        Assert.Empty(conflito.Peticao);
        Assert.NotNull(conflito.Aviso);
        var divergente = App.PranchaAprovacao.ResolverPeticao("123/2026", false, "999/2026");
        Assert.Empty(divergente.Peticao);
        Assert.Contains("123/2026", divergente.Aviso);
        Assert.Equal("999/2026", App.PranchaAprovacao.ResolverPeticao("", false, "999/2026").Peticao);
    }

    [Fact]
    public void Le_campos_rotulados_sem_copiar_documentos_ou_dados_da_assinatura()
    {
        var pdf = Prancha(["Petição nº: 001AB-2026", "Responsável técnico: João da Silva - CREA ES 0000",
            $"Proprietária: Flora de Souza (CPF: {CpfFicticio.Formatado})", "Assinado digitalmente por Outra Pessoa"]);
        var dados = LeitorDadosPrancha.Ler(pdf);
        Assert.Equal(("001AB/2026", "João da Silva", "Flora de Souza"), dados);
    }

    [Fact]
    public void Le_valores_abaixo_do_rotulo_e_repeticoes_coerentes()
    {
        var pdf = Prancha(["PROTOCOLO:", "123/2026", "AUTOR DO PROJETO", "Ana Maria", "REQUERENTE:", "Casa Azul Ltda"],
            ["Processo: 123-2026", "Profissional: ANA MARIA", "Requerente: Casa Azul Ltda - CNPJ 00.000.000/0000-00"]);
        Assert.Equal(("123/2026", "Ana Maria", "Casa Azul Ltda"), LeitorDadosPrancha.Ler(pdf));
    }

    [Fact]
    public void Deixa_em_branco_apenas_campos_conflitantes_entre_folhas()
    {
        var pdf = Prancha(["Petição: 123/2026", "Profissional: Ana Maria", "Requerente: Casa Azul"],
            ["Petição: 124/2026", "Responsável técnico: Rui Silva", "Proprietário: Casa Azul"]);
        Assert.Equal(("", "", "Casa Azul"), LeitorDadosPrancha.Ler(pdf));
    }

    [Fact]
    public void Ignora_titular_metadados_datas_e_dados_sem_rotulo()
    {
        var pdf = Prancha(["Titular do certificado: Outra Pessoa", "Assinado digitalmente por Ana Maria",
            "Analista técnico: Rui Silva", "Petição: 01/01/2026", "Requerente: CPF 00000000000", "123/2026"]);
        Assert.Equal(("", "", ""), LeitorDadosPrancha.Ler(pdf));
        Assert.Equal(("", "", ""), LeitorDadosPrancha.Ler([1, 2, 3]));
    }

    [Fact]
    public void Nao_expoe_cpf_com_pontuacao() =>
        Assert.Empty(LeitorDadosPrancha.NomeSeguro($"CPF {CpfFicticio.Formatado}"));

    [Theory]
    [InlineData("Ana Maria:00000000000")]
    [InlineData("Ana Maria e Rui Silva")]
    [InlineData("Assinado digitalmente por Ana Maria")]
    [InlineData("Não informado")]
    public void Nao_expoe_numeros_nem_nomes_duvidosos(string valor) =>
        Assert.Empty(LeitorDadosPrancha.NomeSeguro(valor));
}
