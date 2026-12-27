using Xunit;

namespace Pmvni.Revisao.Testes;

public class PeticaoDaPranchaTestes
{
    [Theory]
    [InlineData(@"C:\2026-11-23\Prancha A.pdf", null)]
    [InlineData(@"C:\2026-11-23\123-2026 - X\Folha.pdf", "123/2026")]
    [InlineData(@"C:\externo\Prancha A.pdf", null)]
    [InlineData(@"C:\externo\PROC. 123 - 2026 - X\PROJETO\INICIAL\Folha 1.pdf", "123/2026")]
    [InlineData(@"C:\externo\321-2025 - X.pdf", "321/2025")]
    [InlineData(@"C:\acervo-9012-copia\Prancha A.pdf", null)]
    [InlineData(@"C:\acervo-9012-copia\123-2026 - X\Folha.pdf", "123/2026")]
    [InlineData(@"C:\acervo-1899-copia\321-2025 - X.pdf", "321/2025")]
    [InlineData(@"C:\321-2025 - X\123-2026 - Y\Folha.pdf", null)]
    [InlineData(@"C:\externo\123-2026 - X\321-2025 - Y.pdf", null)]
    public void Usa_somente_a_identidade_da_prancha(string caminho, string? esperado) =>
        Assert.Equal(esperado, PeticaoDaPrancha.Identificar(caminho));
}
