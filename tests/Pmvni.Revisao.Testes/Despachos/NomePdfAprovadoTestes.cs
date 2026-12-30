using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public class NomePdfAprovadoTestes
{
    [Theory]
    [InlineData("12345/2026", "2026-12-30", "Nome do Requerente",
        "12345-2026 - 2026-12-30 - Nome do Requerente.pdf")]
    [InlineData(" 00123 / 2026 ", " 2024-02-29 ", "  João\t  D'Ávila \n &   Irmãos  ",
        "00123-2026 - 2024-02-29 - João D'Ávila & Irmãos.pdf")]
    [InlineData(" 21\\2025 ", "2025-04-11", " <Ana> : \"Vitória\" / José\\Lima | ?* ",
        "21-2025 - 2025-04-11 - Ana Vitória José Lima.pdf")]
    [InlineData("354-2025", null, "Maria", "354-2025 - Data não informada - Maria.pdf")]
    [InlineData(null, "2026-02-29", null,
        "Processo não informado - Data não informada - Requerente não informado.pdf")]
    [InlineData("../*?", " ", "\u202E\t...",
        "Processo não informado - Data não informada - Requerente não informado.pdf")]
    [InlineData(null, "2026-12-30", "  ", "Processo não informado - 2026-12-30 - Requerente não informado.pdf")]
    public void MontaNomeComOsDadosDisponiveis(string? processo, string? data, string? requerente, string esperado)
    {
        Assert.Equal(esperado, NomePdfAprovado.Montar(processo, data, requerente));
    }

    [Fact]
    public void LimitaCamposLongosSemPerderDataExtensaoOuCortarParUnicode()
    {
        var nome = NomePdfAprovado.Montar(new string('1', 300), "2026-12-30", new string('Á', 159) + "𐐀 Silva");
        Assert.InRange(nome.Length, 1, 255);
        Assert.EndsWith(" - 2026-12-30 - " + new string('Á', 159) + ".pdf", nome);
    }
}
