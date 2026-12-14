using Xunit;

namespace Pmvni.Imoveis.Testes;

public class FontesDoRelatorioTestes
{
    static Dictionary<string, Dictionary<string, string>> Ficha() => new()
    {
        [DadosBci.AbaCadastro] = new()
        {
            ["GPI - TrbContribuinteCadastro.inscricaoMunicipal"] = BaseFicticia.Lote4,
            ["GPI - Rótulo - Nome"] = "NOME TESTE",
            ["GPI - Rótulo - Logradouro"] = "Rua das Acácias",
            ["GPI - TrbContribuinteCadastro.numeroLogradouro"] = "122",
            ["GPI - TrbContribuinteCadastro.complementoLogradouro"] = "BLOCO B"
        },
        ["9 - TERRENO"] = new() { ["9.25 - OCUPAÇÃO"] = "CONSTRUÍDO" },
        ["13 - DIMENSÕES"] = new() { ["13.65 - ÁREA DO TERRENO"] = "240,00" }
    };

    [Fact]
    public void ficha_confirmada_precisa_de_inscricao_igual_abas_legiveis_e_consulta_bem_sucedida()
    {
        var dados = Ficha();
        Assert.Null(DadosBci.FalhaDaLeitura(dados, BaseFicticia.Lote4, null));
        Assert.Equal("Consulta interrompida", DadosBci.FalhaDaLeitura(dados, BaseFicticia.Lote4, "Consulta interrompida"));
        Assert.NotNull(DadosBci.FalhaDaLeitura(dados, BaseFicticia.Lote5, null));
        dados.Remove(DadosBci.AbaCadastro);
        Assert.NotNull(DadosBci.FalhaDaLeitura(dados, BaseFicticia.Lote4, null));
        dados = Ficha();
        dados["11 - SERVIÇOS"] = new() { ["Consulta"] = DadosBci.AbaSemCampos };
        Assert.Contains("11 - SERVIÇOS", DadosBci.FalhaDaLeitura(dados, BaseFicticia.Lote4, null));
        dados["11 - SERVIÇOS"] = new() { ["11.01 - ÁGUA"] = "Sem preenchimento" };
        Assert.Null(DadosBci.FalhaDaLeitura(dados, BaseFicticia.Lote4, null));
    }

    [Fact]
    public void confere_inscricao_do_boletim_sem_aceitar_anterior_ou_mencao_no_memorial()
    {
        var texto = $"Inscrição : {BaseFicticia.Lote4}\nInscrição Anterior: {BaseFicticia.Lote5}\nMEMORIAL\n{BaseFicticia.Lote6}";
        Assert.True(DadosBci.BoletimConfere(texto, BaseFicticia.Lote4));
        Assert.True(DadosBci.BoletimConfere("Cadastro" + texto, BaseFicticia.Lote4));
        Assert.True(DadosBci.BoletimConfere($"Inscricao Municipal: {Inscricoes.Formatar(BaseFicticia.Lote4)}", BaseFicticia.Lote4));
        Assert.False(DadosBci.BoletimConfere(texto, BaseFicticia.Lote5));
        Assert.False(DadosBci.BoletimConfere(texto, BaseFicticia.Lote6));
        Assert.False(DadosBci.BoletimConfere($"Inscrição anterior: {BaseFicticia.Lote4}", BaseFicticia.Lote4));
    }

    [Fact]
    public void inscricao_do_pdf_nao_aceita_duplicata_divergente_memorial_ou_digitos_extras()
    {
        var chave = BaseFicticia.Lote4;
        var texto = $"Inscrição: {chave}";
        Assert.True(DadosBci.BoletimConfere("Inscrição Imobiliária :  01 . 02 . 003 . 0004 - 001", chave));
        Assert.True(DadosBci.BoletimConfere($"{texto}\nMEMORIAL\nInscrição: {BaseFicticia.Lote5}", chave));
        Assert.False(DadosBci.BoletimConfere($"MEMORIAL\n{texto}", chave));
        Assert.False(DadosBci.BoletimConfere($"{texto}\nInscrição Municipal: {BaseFicticia.Lote5}", chave));
        Assert.False(DadosBci.BoletimConfere(texto + "2", chave));
        Assert.False(DadosBci.BoletimConfere(texto + "/2", chave));
        Assert.False(DadosBci.BoletimConfere(texto + "XX", chave));
        Assert.False(DadosBci.BoletimConfere(texto + "/A", chave));
        Assert.False(DadosBci.PaginaDoBoletimConfere(texto + "XX", chave, exigirInscricao: false));
        Assert.True(DadosBci.PaginaDoBoletimConfere($"Inscrição Anterior: {BaseFicticia.Lote5}", chave, exigirInscricao: false));
    }

    [Fact]
    public void painel_de_outra_aba_nao_faz_a_ficha_parecer_completa()
    {
        var dados = Ficha();
        dados["11 - SERVIÇOS"] = new() { ["9.25 - OCUPAÇÃO"] = "CONSTRUÍDO" };
        Assert.Contains("11 - SERVIÇOS", DadosBci.FalhaDaLeitura(dados, BaseFicticia.Lote4, null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void fontes_registram_hora_original_da_ficha_e_disponibilidade_da_base_sqlink(bool comSqLink)
    {
        var pasta = BaseFicticia.Criar();
        try
        {
            if (comSqLink) BaseFicticia.IncluirViaEmDoisTrechos(pasta);
            var b = BaseQgis.Carregar(pasta);
            var a = b.Analisar(Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4)));
            var data = new DateTime(2026, 12, 12, 7, 30, 0, DateTimeKind.Local);
            var html = RelatorioHtml.Gerar(b, a, null, DateTimeOffset.Now, bci: Ficha(), leituraBciUtc: data.ToUniversalTime());
            Assert.Contains("Ficha do Contribuinte lida em 12/12/2026 07:30", html);
            Assert.DoesNotContain("larg_via", html);
            Assert.Equal(comSqLink, b.Mobilidade.TemDadosViarios);
            Assert.Contains(comSqLink ? "Largura da via" : "Dados de vias e calçadas indisponíveis", html);
        }
        finally { Directory.Delete(pasta, true); }
    }

    [Fact]
    public void boletim_confirmado_completa_lacunas_sem_trocar_endereco_do_imovel_pelo_do_proprietario()
    {
        var boletim = new Dictionary<string, string>
        {
            ["INFORMAÇÕES SOBRE O PROPRIETÁRIO"] = "Contribuinte :   PESSOA DO BOLETIM\nEndereço : RUA DE CORRESPONDÊNCIA\nBairro: OUTRO",
            ["INFORMAÇÕES DA INSCRIÇÃO"] = "Estado Do Cadastro : Ativo   Data Do Cadastro : 12/12/2026\nEndereço : RUA DO IMÓVEL    Inscrição Anterior: 999\nNúmero: 122   Complemento: BLOCO B\nBairro:  CENTRO   Cidade: EXEMPLO"
        };
        var dados = Ficha();
        dados[DadosBci.AbaCadastro] = new() { ["GPI - TrbContribuinteCadastro.inscricaoMunicipal"] = BaseFicticia.Lote4 };
        DadosBci.CompletarComBoletim(dados, boletim);
        var linhas = DadosBci.Linhas(dados).ToDictionary(l => l.Rotulo, l => l.Valor);
        Assert.Equal("(BCI) PESSOA DO BOLETIM", linhas["Contribuinte"]);
        Assert.Equal("(BCI) RUA DO IMÓVEL, 122, BLOCO B", linhas["Endereço"]);
        Assert.Equal("(BCI) CENTRO", linhas["Bairro"]);
        Assert.Equal("(BCI) Ativo", linhas["Situação"]);
        dados = Ficha();
        DadosBci.CompletarComBoletim(dados, boletim);
        Assert.Contains(DadosBci.Linhas(dados), l => l is { Rotulo: "Contribuinte", Valor: "(BCI) NOME TESTE" });
    }

    [Fact]
    public void dados_do_boletim_nao_alteram_ficha_do_cache_e_o_complemento_do_gpi_entra_no_endereco()
    {
        var original = Ficha();
        var copia = DadosBci.CopiarParaRelatorio(original);
        copia["9 - TERRENO"]["9.25 - OCUPAÇÃO"] = "OUTRO";
        Assert.Equal("CONSTRUÍDO", original["9 - TERRENO"]["9.25 - OCUPAÇÃO"]);
        Assert.Contains(DadosBci.Linhas(copia), l => l is { Rotulo: "Endereço", Valor: "(BCI) Rua das Acácias, 122, BLOCO B" });
    }
}
