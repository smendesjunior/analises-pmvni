using Pmvni.App;
using Pmvni.Imoveis;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class LeitorBoletimBciTestes
{
    const string Inscricao = "01020390001001";
    const string Outra = "01020390001002";
    const string Aba = "13 - DIMENSOES DA UNIDADE";
    const string Terreno = "13.65 - AREA DO TERRENO";
    const string Unidade = "13.66 - AREA DA UNIDADE";

    static Dictionary<string, Dictionary<string, string>> Ficha() => new()
    {
        [DadosBci.AbaCadastro] = new() { ["GPI - TrbContribuinteCadastro.inscricaoMunicipal"] = Inscricao },
        [Aba] = new() { [Terreno] = "240,00", [Unidade] = "Sem preenchimento" }
    };

    static byte[] Pdf(string inscricao = "01.02.039.0001.001", bool somenteAbas = false, bool semSecoes = false)
    {
        using var doc = new PdfDocumentBuilder();
        var fonte = doc.AddStandard14Font(Standard14Font.Helvetica);
        var p = doc.AddPage(600, 840);
        void T(string texto, int x, int y) => p.AddText(texto, 10, new PdfPoint(x, y), fonte);
        // O PDF é desenhado por colunas. O valor da inscrição não vem logo após o rótulo no fluxo interno.
        T("Inscricao Municipal :", 35, 760);
        T("Inscricao Anterior :", 35, 740);
        T(Outra, 190, 740);
        T(inscricao, 190, 760);
        if (semSecoes) return doc.Build();
        if (!somenteAbas)
        {
            T("INFORMACOES DA INSCRICAO", 35, 700);
            T("Bairro:", 35, 680);
            T("CENTRO", 185, 680);
            T("INFORMACOES SOBRE O PROPRIETARIO", 35, 660);
            T("Bairro: OUTRO", 35, 640);
        }
        T(Aba, 35, 600);
        T("AREA DO TERRENO : 241,00", 35, 580);
        T("13.66 - AREA DA UNIDADE : 51,60", 320, 580);
        return doc.Build();
    }

    static byte[] PdfComPaginas(params string[][] paginas)
    {
        using var doc = new PdfDocumentBuilder();
        var fonte = doc.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var linhas in paginas)
        {
            var p = doc.AddPage(600, 840);
            for (var i = 0; i < linhas.Length; i++)
                p.AddText(linhas[i], 10, new PdfPoint(35, 760 - 20 * i), fonte);
        }
        return doc.Build();
    }

    [Fact]
    public void inscricao_divergente_no_fim_recusa_o_pdf_inteiro_antes_de_completar_a_ficha()
    {
        var pdf = PdfComPaginas(
            [$"Inscricao Municipal: {Inscricao}", Aba, "AREA DA UNIDADE : 51,60"],
            ["MEMORIAL", "Historico do cadastro"],
            ["INFORMACOES DA INSCRICAO", $"Inscricao Municipal: {Outra}", "Bairro: OUTRO"]);
        Assert.False(LeitorBoletimBci.ConferirInscricao(pdf, Inscricao));
        var dados = Ficha();
        Assert.Throws<BciIncompletoException>(() => LeitorBoletimBci.Completar(pdf, Inscricao, dados));
        Assert.Equal("Sem preenchimento", dados[Aba][Unidade]);
        Assert.DoesNotContain("GPI - Rótulo - Bairro", dados[DadosBci.AbaCadastro].Keys);
    }

    [Fact]
    public void permite_continuacoes_e_preserva_inscricao_citada_no_memorial_sem_confundi_la_com_cadastro()
    {
        var pdf = PdfComPaginas(
            [$"Inscricao Municipal: {Inscricao}", Aba],
            ["AREA DA UNIDADE : 51,60", "MEMORIAL:"],
            [$"Inscricao Municipal: {Outra}", "INFORMACOES DA INSCRICAO", $"Inscricao Municipal: {Inscricao}"]);
        Assert.True(LeitorBoletimBci.ConferirInscricao(pdf, Inscricao));
        var dados = Ficha();
        var secoes = LeitorBoletimBci.Completar(pdf, Inscricao, dados);
        Assert.Equal("51,60", dados[Aba][Unidade]);
        Assert.Contains(Outra, secoes["MEMORIAL"]);
    }

    [Theory]
    [InlineData("AREA DA UNIDADE ANTERIOR : 80,00")]
    [InlineData("13.66 - AREA DA UNIDADE ANTERIOR: 80,00")]
    public void rotulo_mais_longo_nao_preenche_o_campo_de_mesmo_inicio(string outroCampo)
    {
        var pdf = PdfComPaginas(
            [$"Inscricao Municipal: {Inscricao}", Aba, outroCampo, "AREA DA UNIDADE : 51,60"]);
        var dados = Ficha();
        LeitorBoletimBci.Completar(pdf, Inscricao, dados);
        Assert.Equal("51,60", dados[Aba][Unidade]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void impressao_em_colunas_confere_a_inscricao_atual_e_preenche_apenas_lacunas(bool somenteAbas)
    {
        var pdf = Pdf(somenteAbas: somenteAbas);
        Assert.True(LeitorBoletimBci.ConferirInscricao(pdf, Inscricao));
        Assert.False(LeitorBoletimBci.ConferirInscricao(pdf, Outra));
        var dados = Ficha();
        var secoes = LeitorBoletimBci.Completar(pdf, Inscricao, dados);
        Assert.Equal("240,00", dados[Aba][Terreno]);
        Assert.Equal("51,60", dados[Aba][Unidade]);
        if (somenteAbas) Assert.Empty(secoes);
        else Assert.Equal("CENTRO", dados[DadosBci.AbaCadastro]["GPI - Rótulo - Bairro"]);
    }

    [Fact]
    public void falha_antes_de_aproveitar_dados_de_outro_imovel_ou_pdf_corrompido()
    {
        Assert.False(LeitorBoletimBci.ConferirInscricao([1, 2, 3], Inscricao));
        var dados = Ficha();
        Assert.Throws<BciIncompletoException>(() => LeitorBoletimBci.Completar(Pdf(Outra), Inscricao, dados));
        Assert.Equal("Sem preenchimento", dados[Aba][Unidade]);
        Assert.Throws<BciIncompletoException>(() => LeitorBoletimBci.Completar(Pdf(semSecoes: true), Inscricao, dados));
    }

    [Fact]
    public void pdf_valido_nao_autoriza_cadastro_ausente_divergente_ou_aba_nao_lida()
    {
        var pdf = Pdf();
        var dados = Ficha();
        dados.Remove(DadosBci.AbaCadastro);
        Assert.Throws<BciIncompletoException>(() => LeitorBoletimBci.Completar(pdf, Inscricao, dados));
        dados = Ficha();
        dados[DadosBci.AbaCadastro]["TrbContribuinteCadastro.inscricaoMunicipal"] = Outra;
        Assert.Throws<BciIncompletoException>(() => LeitorBoletimBci.Completar(pdf, Inscricao, dados));
        dados = Ficha();
        dados[Aba] = new() { ["Consulta"] = DadosBci.AbaSemCampos };
        Assert.Throws<BciIncompletoException>(() => LeitorBoletimBci.Completar(pdf, Inscricao, dados));
    }
}
