using Pmvni.Acompanhamento;
using Xunit;

namespace Pmvni.Acompanhamento.Testes;

public sealed class IndiceAlfrescoTestes : IDisposable
{
    private readonly string raiz = Directory.CreateTempSubdirectory("alfresco-").FullName;

    private string Arquivo(params string[] partes)
    {
        var relativo = Path.Combine(partes);
        var arquivo = Path.Combine(raiz, relativo);
        Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
        File.WriteAllBytes(arquivo, []);
        return relativo;
    }

    private static Alvara Linha(string protocolo, int aba = 2013) =>
        new(aba, "Pessoa", protocolo, "", "", "", "");

    [Theory]
    [InlineData("33.746/2024", 2024, 33746, 2024)]
    [InlineData("33746/24", 2024, 33746, 2024)]
    [InlineData("33746", 2014, 33746, 2014)]
    [InlineData("33746/2018", 2019, 33746, 2018)]
    [InlineData("2024", 2024, 0, 0)]
    [InlineData("33746/23", 2024, 0, 0)]
    public void Identifica_protocolo_e_ano_para_consulta_nas_fontes(string texto, int aba, int numero, int ano)
    {
        var chave = IndiceAlfresco.IdentificarProtocolo(Linha(texto, aba));
        if (numero == 0) Assert.Null(chave);
        else Assert.Equal((numero, ano), chave!.Value);
    }

    [Fact]
    public void ReconheceAnoExplicitoMesmoEmOutraAbaENormalizaSeparadoresDoAcervo()
    {
        var esperado = Arquivo("2005", "Sem capa", "11.175_2005-combinado.pdf.pdf");
        var espacos = Arquivo("2015", "Requerimento 142 2015-combinado.PDF");
        var simples = Arquivo("2013", "Sem capa", "Protocolo 77.pdf");
        var indice = IndiceAlfresco.Criar(raiz);
        Assert.Equal([esperado], indice.Localizar(Linha("´011.175/2005")));
        Assert.Equal([espacos], indice.Localizar(Linha("142/2015")));
        Assert.Equal([simples], indice.Localizar(Linha("77")));
        Assert.Empty(indice.Localizar(Linha("77/2012")));
    }

    [Fact]
    public void RetornaTodosOsCandidatosSemEscolherEntrePartesEOMesmoArquivoPodeConterDoisProtocolos()
    {
        var conjunto = Arquivo("2012", "Requerimento 3951-2012 - Requerimento 3368-2013.pdf");
        var parte = Arquivo("2013", "Sem Capas", "003368_2013 (1).pdf");
        Arquivo("2013", "003368_2013.jpg");
        var indice = IndiceAlfresco.Criar(raiz);
        Assert.Equal([conjunto], indice.Localizar(Linha("3951/2012")));
        Assert.Equal([conjunto, parte], indice.Localizar(Linha("3368/2013")));
        Assert.Empty(indice.Localizar(Linha("3368/2012")));
        Assert.Empty(indice.Localizar(Linha("1/2013")));
    }

    [Fact]
    public void IgnoraLinhasSemProtocoloSeguro()
    {
        Arquivo("1980", "1980_1980.pdf");
        Arquivo("2013", "Requerimento 77-2013.pdf");
        var indice = IndiceAlfresco.Criar(raiz);
        Assert.Empty(indice.Localizar(Linha("1980", 1980)));
        Assert.Empty(indice.Localizar(Linha("630 A 636")));
        Assert.Empty(indice.Localizar(Linha("Ofício 77/2013")));
        Assert.Empty(indice.Localizar(Linha("77/14")));
        Assert.Empty(indice.Localizar(Linha("")));
    }

    [Fact]
    public void PermiteCancelarAntesDeLerAPasta()
    {
        Assert.Throws<OperationCanceledException>(() => IndiceAlfresco.Criar(raiz, new CancellationToken(true)));
    }

    public void Dispose() => Directory.Delete(raiz, recursive: true);
}
