using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Pmvni.Imoveis.Testes;

public class DadosImovelAlfrescoTestes
{
    [Fact]
    public void InscricaoSoPreencheEnderecoCadastralQuandoAsUnidadesConcordam()
    {
        var pasta = BaseFicticia.Criar();
        try
        {
            var arquivo = Path.Combine(pasta, "BASE_CADASTRAL_AUXILIAR", "Base_Cadastral_Auxiliar.sqlite");
            using (var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                { DataSource = arquivo, Pooling = false }.ToString()))
            {
                db.Open();
                using var gravar = db.CreateCommand();
                gravar.CommandText = "UPDATE cadastro_imobiliario SET inscricao_municipal='01020030004002' WHERE linha_fonte=2";
                gravar.ExecuteNonQuery();
            }
            var cadastro = Cadastro.Carregar(arquivo);
            Assert.Equal("RUA DAS ACACIAS, 120, CENTRO", cadastro.EnderecoDaInscricao("01.02.003.0004.001"));
            Assert.Null(cadastro.EnderecoDaInscricao("01.02.003.0004"));
            Assert.Null(cadastro.EnderecoDaInscricao("99.99.999.9999"));
        }
        finally { Directory.Delete(pasta, true); }
    }

    [Fact]
    public void CampoDeLocalizacaoERequerimentoPadraoIdentificamSomenteEnderecoDaObra()
    {
        var dados = DadosImovelAlfresco.Extrair("""
            residente na Rua da Prefeitura, 22, bairro Sul.
            requer aprovação, medindo 85 m², localizado Rua das Palmeiras,
            bairro Norte, sendo o referido lote cadastrado sob número
            LOCALIZAÇÃO DO IMÓVEL:
            Rua das Palmeiras, Bairro Norte
            """);
        Assert.Equal("Rua das Palmeiras, Bairro Norte", Assert.Single(dados.Enderecos));
    }

    [Fact]
    public void ExtraiLocalizacaoDaObraEChaveAntigaSemIncluirDomicilioOuTimbre()
    {
        var dados = DadosImovelAlfresco.Extrair("""
            PREFEITURA MUNICIPAL
            AV. DO MUNICÍPIO, 100
            INTERESSADO : Pessoa
            ENDEREÇO : Rua do Mercado, 500
            ATIVIDADE : Execução de Obra Residencial
            Obra situada na Rua da Escola, Bairro Norte
            INSCRIÇÕES :
            CADASTRO
            ECONÔMICO : 02.3.041.0123
            CADASTRO FÍSICO (CPF) : [omitido]
            """);
        Assert.Equal("Rua da Escola, Bairro Norte", Assert.Single(dados.Enderecos));
        Assert.Equal("02.03.041.0123", Assert.Single(dados.Inscricoes));
    }

    [Fact]
    public void DemarcacaoIdentificaEmpreendimentoSemAtribuirSedeDoInteressado()
    {
        var dados = DadosImovelAlfresco.Extrair("""
            INTERESSADO: Empresa
            ENDEREÇO: Av. Central, 200
            ATIVIDADE: Demarcação de Lotes e Abertura de Ruas.
            Abertura de Ruas do Loteamento Horizonte, localizado na sede deste Município
            """);
        Assert.Equal("Loteamento Horizonte", Assert.Single(dados.Enderecos));
        Assert.Equal("Loteamento Horizonte", Assert.Single(dados.Loteamentos));
        Assert.Empty(dados.Inscricoes);
    }

    [Fact]
    public void LoteamentoNoEnderecoDaObraNaoIdentificaPerimetroInteiro()
    {
        var dados = DadosImovelAlfresco.Extrair("ENDEREÇO DA OBRA : Loteamento Horizonte\nATIVIDADE : Execução");
        Assert.Equal("Loteamento Horizonte", Assert.Single(dados.Enderecos));
        Assert.Empty(dados.Loteamentos);
    }

    [Fact]
    public void ComplementoExigeMesmoDocumentoEMesmaVersaoDoTexto()
    {
        var pasta = Directory.CreateTempSubdirectory();
        try
        {
            const string texto = "formulário\nilegível";
            Directory.CreateDirectory(Path.Combine(pasta.FullName, "1999"));
            var documento = Path.Combine(pasta.FullName, "1999", "documento.pdf");
            File.WriteAllText(documento, "arquivo sintético");
            var hashPdf = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(documento)));
            var registro = new { Sha256Pdf = hashPdf, Relativo = "1999/documento.pdf", Sha256Texto = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(texto))),
                Enderecos = new[] { "Rua da Escola" }, Inscricoes = Array.Empty<string>(), Loteamentos = Array.Empty<string>(), TerrenosCandidatos = new[] { "02.03.041.0123" } };
            File.WriteAllText(Path.Combine(pasta.FullName, ComplementoImovelAlfresco.NomeArquivo), JsonSerializer.Serialize(new[] { registro }));
            var complemento = ComplementoImovelAlfresco.Carregar(pasta.FullName);
            var revisado = complemento.Extrair(@"1999\documento.pdf", texto.Replace("\n", "\r\n"));
            Assert.Equal("Rua da Escola", Assert.Single(revisado.Enderecos));
            Assert.Equal("02.03.041.0123", Assert.Single(revisado.TerrenosCandidatos));
            Assert.Empty(revisado.Inscricoes);
            Assert.Single(complemento.Extrair("1999/documento.pdf", texto + " novo").Enderecos);
            File.AppendAllText(documento, " versão alterada");
            Assert.Empty(complemento.Extrair("1999/documento.pdf", texto + " novo").Enderecos);
            Assert.Empty(complemento.Extrair("2000/documento.pdf", texto).Enderecos);
        }
        finally { pasta.Delete(true); }
    }
}
